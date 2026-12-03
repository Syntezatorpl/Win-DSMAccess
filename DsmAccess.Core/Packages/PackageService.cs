using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.Packages;

/// <summary>
/// Package Center. Every request is a GET except the SPK upload; mutations are never replayed.
/// Long operations use a 900 s timeout.
/// </summary>
public sealed class PackageService
{
    public static readonly DsmApi PackageApi = new("SYNO.Core.Package", 2);
    public static readonly DsmApi PackageV1Api = new("SYNO.Core.Package", 1);
    public static readonly DsmApi ServerApi = new("SYNO.Core.Package.Server", 2);
    public static readonly DsmApi ControlApi = new("SYNO.Core.Package.Control", 1);
    public static readonly DsmApi UninstallationApi = new("SYNO.Core.Package.Uninstallation", 1);
    public static readonly DsmApi SettingApi = new("SYNO.Core.Package.Setting", 1);
    public static readonly DsmApi FeedApi = new("SYNO.Core.Package.Feed", 1);
    public static readonly DsmApi InstallationApi = new("SYNO.Core.Package.Installation", 1);
    public static readonly DsmApi InstallationCheckApi = new("SYNO.Core.Package.Installation", 2);
    public static readonly DsmApi DownloadApi = new("SYNO.Core.Package.Installation.Download", 1);
    public static readonly DsmApi EntryRequestApi = new("SYNO.Entry.Request", 1);
    public static readonly DsmApi EulaApi = new("SYNO.Core.Package.Eula", 1);

    public static readonly TimeSpan LongTimeout = TimeSpan.FromSeconds(900);

    private static readonly string[] InstalledAdditional =
    [
        "status", "installed_info", "startable", "ctl_uninstall", "is_uninstall_pages", "dsm_apps", "description", "maintainer",
        "distributor", "beta", "updated_at", "url", "autoupdate", "silent_upgrade",
    ];

    private static readonly string[] UploadAdditional =
    [
        "description", "maintainer", "distributor", "startable", "dsm_apps", "status", "install_reboot", "install_type",
        "install_on_cold_storage", "break_pkgs", "replace_pkgs",
    ];

    private readonly DsmTransport _transport;

    public PackageService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    /// <summary>Polling interval of the download status (1200 ms in production).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(1200);

    /// <summary>Maximum number of status polls (900 in production, about 18 minutes).</summary>
    public int PollLimit { get; init; } = 900;

    /// <summary>Packages being staged by this program, per NAS (process-wide by default; tests may isolate it).</summary>
    internal PackageStagingRegistry Staging { get; init; } = PackageStagingRegistry.Shared;

    // ---------------------------------------------------------------- capabilities

    public PackageCenterCapabilities GetCapabilities()
    {
        var caps = _transport.Capabilities;
        var package = caps.Supports(PackageApi);
        var server = caps.Supports(ServerApi);
        var installation = caps.Supports(InstallationApi);
        var entry = caps.Supports(EntryRequestApi);
        var pipeline = package && installation && caps.Supports(DownloadApi) && entry;
        return new PackageCenterCapabilities(
            package,
            server,
            pipeline && server,
            package && installation && entry,
            pipeline && server,
            pipeline && server,
            caps.Supports(ControlApi),
            caps.Supports(UninstallationApi),
            caps.Supports(FeedApi),
            caps.Supports(SettingApi));
    }

    // ---------------------------------------------------------------- installed packages

    public async Task<IReadOnlyList<PackageInfo>> ListInstalledAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["additional"] = DsmParameter.FromJson(InstalledAdditional) };
        using var envelope = await _transport.ReadAsync(PackageApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "packages").Select(PackageInfo.Parse).OfType<PackageInfo>()
            .OrderBy(p => p.DisplayName, NaturalComparer.Instance).ToList();
    }

    public Task SetRunningAsync(string packageId, bool running, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ControlApi, running ? "start" : "stop", new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.String(packageId) },
            timeout: LongTimeout, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- uninstall

    /// <summary>
    /// First step of an uninstall (a read; nothing is changed): finds out what the package asks. A package that advertises uninstall
    /// pages, or whose flag DSM did not give, has its questions read and validated; an unreadable or unsupported wizard throws
    /// <see cref="PackageCenterException"/> and the uninstall cannot go on. Only a package that
    /// genuinely asks nothing yields a plan without a wizard.
    /// </summary>
    public async Task<UninstallPlan> PrepareUninstallAsync(PackageInfo package, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        PackageUninstallWizard? wizard = null;
        if (package.HasUninstallPages)
        {
            wizard = await GetUninstallWizardAsync(package.Id, cancellationToken).ConfigureAwait(false);
        }
        else if (package.UninstallPagesUnknown)
        {
            // DSM gave no readable flag: not known to be free of questions, so look; a package that has none simply has no value.
            wizard = PackageUninstallWizard.Decode(await ReadUninstallPagesAsync(package.Id, cancellationToken).ConfigureAwait(false));
        }

        return new UninstallPlan(package.Id, package.DsmApps, wizard);
    }

    /// <summary>
    /// Reads the uninstall questions of a package that advertises them (DSM serves them only inside the full listing, so the package is
    /// picked out by id). Null means DSM stated that there are no questions (an empty list); a missing, unreadable or unsupported wizard
    /// throws <see cref="PackageCenterException"/> (see <see cref="PackageUninstallWizard.Decode"/>).
    /// </summary>
    public async Task<PackageUninstallWizard?> GetUninstallWizardAsync(string packageId, CancellationToken cancellationToken = default) =>
        PackageUninstallWizard.Decode(await ReadUninstallPagesAsync(packageId, cancellationToken).ConfigureAwait(false), expected: true);

    private async Task<string?> ReadUninstallPagesAsync(string packageId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["additional"] = DsmParameter.FromJson(new[] { "uninstall_pages" }) };
        using var envelope = await _transport.ReadAsync(PackageApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var matches = Jx.Array(envelope.RequireData(), "packages").Select(PackageInfo.Parse).OfType<PackageInfo>()
            .Where(p => p.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase)).Take(2).ToList();
        return matches.Count switch
        {
            1 => matches[0].UninstallPagesRaw,
            0 => throw new DsmException(DsmErrorKind.InvalidResponse, "Package not found in the listing."),
            _ => throw new DsmException(DsmErrorKind.InvalidResponse, "Package id is ambiguous in the listing."),
        };
    }

    /// <summary>
    /// Uninstalls a package. The only way in is an <see cref="UninstallApproval"/>, which a validated <see cref="UninstallPlan"/> alone
    /// creates: every question was read, every single-choice group has exactly one chosen option, and the answers sent are the ones
    /// approved. Single attempt (a mutation is never replayed).
    /// </summary>
    public Task UninstallAsync(UninstallApproval approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return UninstallAsync(approval.PackageId, approval.DsmApps, approval.ExtraValues, cancellationToken);
    }

    /// <summary>
    /// The request itself. <paramref name="dsmApps"/> is passed back exactly as listed (otherwise desktop entries stay behind);
    /// non-empty answers travel as a JSON <em>string</em> in <c>extra_values</c> (DSM 7.4 rejects an object with code 120).
    /// Internal because it does not validate answers; callers outside the assembly go through <see cref="UninstallApproval"/>.
    /// </summary>
    internal Task UninstallAsync(string packageId, string dsmApps, IReadOnlyDictionary<string, bool>? answers, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["id"] = DsmParameter.String(packageId),
            ["dsm_apps"] = DsmParameter.String(dsmApps),
        };
        if (answers is { Count: > 0 })
        {
            var json = new JsonObject();
            foreach (var (key, value) in answers)
            {
                json[key] = value;
            }

            parameters["extra_values"] = DsmParameter.String(Jx.ToJson(json));
        }

        return _transport.PerformAsync(UninstallationApi, "uninstall", parameters, timeout: LongTimeout, cancellationToken: cancellationToken);
    }
    // ---------------------------------------------------------------- settings

    public async Task<PackageSettings> GetSettingsAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(SettingApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return PackageSettings.Parse(envelope.RequireData());
    }

    /// <summary>
    /// Saves the six settings fields. The per-package lists are sent only in package-by-package mode and only when a selection is given;
    /// <c>update_channel</c> is written as "beta" or "stable" (a string, although it is read as a boolean).
    /// </summary>
    public Task SetSettingsAsync(PackageSettings settings, PackageAutoUpdateSelection? selection, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["enable_autoupdate"] = DsmParameter.Boolean(settings.EnableAutoUpdate),
            ["autoupdateall"] = DsmParameter.Boolean(settings.AutoUpdateAll),
            ["autoupdateimportant"] = DsmParameter.Boolean(settings.AutoUpdateImportant),
            ["enable_dsm"] = DsmParameter.Boolean(settings.NotifyDsm),
            ["enable_email"] = DsmParameter.Boolean(settings.NotifyEmail),
            ["update_channel"] = DsmParameter.String(settings.BetaChannel ? "beta" : "stable"),
        };
        if (settings.Mode == AutoUpdateMode.Custom && selection is not null)
        {
            parameters["packages"] = DsmParameter.FromJson(selection.Latest);
            parameters["packages_important"] = DsmParameter.FromJson(selection.Important);
        }

        return _transport.PerformAsync(SettingApi, "set", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>Rebuilds both lists from every package's current choice, replacing the one being changed (sending only one would clear the rest).</summary>
    public static PackageAutoUpdateSelection BuildSelection(IEnumerable<PackageInfo> packages, string? changingId = null, AutoUpdateChoice changeTo = AutoUpdateChoice.None)
    {
        var latest = new List<string>();
        var important = new List<string>();
        foreach (var p in packages)
        {
            var choice = changingId is not null && p.Id.Equals(changingId, StringComparison.OrdinalIgnoreCase)
                ? changeTo
                : p.AutoUpdate ? AutoUpdateChoice.Latest : p.AutoUpdateImportant ? AutoUpdateChoice.Important : AutoUpdateChoice.None;
            if (choice == AutoUpdateChoice.Latest)
            {
                latest.Add(p.Id);
            }
            else if (choice == AutoUpdateChoice.Important)
            {
                important.Add(p.Id);
            }
        }

        return new PackageAutoUpdateSelection(latest, important);
    }

    /// <summary>
    /// Changes one package's choice: reads the settings and the installed packages again, switches to package-by-package mode and sends both
    /// lists rebuilt from that fresh read, not from <paramref name="packages"/>, the caller's possibly stale list, which would erase choices
    /// another administrator made since. <paramref name="packages"/> is what the user saw: when the target's own choice on the
    /// NAS is no longer the one shown there, nothing is sent (<see cref="DsmErrorKind.ConcurrentChange"/>). A package whose flags are present but
    /// unreadable refuses the change (<see cref="DsmErrorKind.Decoding"/>): its choice cannot be rewritten without guessing.
    /// </summary>
    public async Task SetPackageAutoUpdateAsync(IReadOnlyList<PackageInfo> packages, string packageId, AutoUpdateChoice choice, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(packages);
        var settings = (await GetSettingsAsync(cancellationToken).ConfigureAwait(false)).WithMode(AutoUpdateMode.Custom);
        var installed = await ReadAutoUpdateChoicesAsync(cancellationToken).ConfigureAwait(false);
        var targets = installed.Where(p => p.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase)).ToList();
        if (targets.Count != 1)
        {
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The package is no longer installed as it was listed.") { Detail = packageId };
        }

        if (packages.FirstOrDefault(p => p.Id.Equals(packageId, StringComparison.OrdinalIgnoreCase)) is { } seen && seen.AutoUpdateChoice != targets[0].AutoUpdateChoice)
        {
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The package's automatic update was changed on the NAS since it was listed.") { Detail = packageId };
        }

        await SetSettingsAsync(settings, BuildSelection(installed, packageId, choice), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Saves a change made in the settings window: reads the settings again and sends nothing when they are no longer the ones the
    /// window showed (<paramref name="baseline"/>; <see cref="DsmErrorKind.ConcurrentChange"/> names the changed fields). In package-by-package
    /// mode the per-package lists are rebuilt from a fresh read of the installed packages, never from a snapshot taken when the window opened.
    /// </summary>
    public async Task SaveSettingsAsync(PackageSettings baseline, PackageSettings updated, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(updated);
        var current = await GetSettingsAsync(cancellationToken).ConfigureAwait(false);
        if (current != baseline)
        {
            var changed = new List<string>();
            void Check(string field, bool differs)
            {
                if (differs)
                {
                    changed.Add(field);
                }
            }

            Check("enable_autoupdate", current.EnableAutoUpdate != baseline.EnableAutoUpdate);
            Check("autoupdateall", current.AutoUpdateAll != baseline.AutoUpdateAll);
            Check("autoupdateimportant", current.AutoUpdateImportant != baseline.AutoUpdateImportant);
            Check("enable_dsm", current.NotifyDsm != baseline.NotifyDsm);
            Check("enable_email", current.NotifyEmail != baseline.NotifyEmail);
            Check("update_channel", current.BetaChannel != baseline.BetaChannel);
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The Package Center settings changed on the NAS since they were read.") { Detail = string.Join(", ", changed) };
        }

        var selection = updated.Mode == AutoUpdateMode.Custom ? BuildSelection(await ReadAutoUpdateChoicesAsync(cancellationToken).ConfigureAwait(false)) : null;
        await SetSettingsAsync(updated, selection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The installed packages, refused when any reports a per-package automatic-update flag that cannot be read (it is about to be rewritten).</summary>
    private async Task<IReadOnlyList<PackageInfo>> ReadAutoUpdateChoicesAsync(CancellationToken cancellationToken)
    {
        var installed = await ListInstalledAsync(cancellationToken).ConfigureAwait(false);
        if (installed.FirstOrDefault(p => p.UnreadableAutoUpdateFields.Count > 0) is { } unreadable)
        {
            throw new DsmException(DsmErrorKind.Decoding, $"The automatic update flags of {unreadable.Id} cannot be read.") { Detail = unreadable.UnreadableAutoUpdateFields[0] };
        }

        return installed;
    }

    // ---------------------------------------------------------------- package sources

    public static bool IsValidSource(string name, string feed) =>
        !string.IsNullOrWhiteSpace(name)
        && Uri.TryCreate(feed.Trim(), UriKind.Absolute, out var uri)
        && uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)
        && !string.IsNullOrEmpty(uri.Host);

    public async Task<IReadOnlyList<PackageSource>> ListSourcesAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(FeedApi, "list", cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        if (data.ValueKind != JsonValueKind.Object || !data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            throw new DsmException(DsmErrorKind.Decoding, "Missing 'items'.");
        }

        return items.EnumerateArray()
            .Select(i => (Name: Flex.String(i, "name"), Feed: Flex.String(i, "feed")))
            .Where(i => i.Feed is not null)
            .Select(i => new PackageSource(i.Name ?? string.Empty, i.Feed!))
            .OrderBy(s => s.Name, NaturalComparer.Instance).ToList();
    }

    public Task AddSourceAsync(string name, string feed, CancellationToken cancellationToken = default)
    {
        RequireValidSource(name, feed);
        var list = new JsonObject { ["name"] = name.Trim(), ["feed"] = feed.Trim() };
        return _transport.PerformAsync(FeedApi, "add", ListParameter(list), cancellationToken: cancellationToken);
    }

    public Task EditSourceAsync(string name, string feed, string originalFeed, CancellationToken cancellationToken = default)
    {
        RequireValidSource(name, feed);
        if (string.IsNullOrWhiteSpace(originalFeed))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Missing original feed.");
        }

        var list = new JsonObject { ["name"] = name.Trim(), ["feed"] = feed.Trim(), ["orifeed"] = originalFeed.Trim() };
        return _transport.PerformAsync(FeedApi, "set", ListParameter(list), cancellationToken: cancellationToken);
    }

    public Task DeleteSourcesAsync(IReadOnlyList<string> feeds, CancellationToken cancellationToken = default)
    {
        if (feeds.Count == 0 || feeds.Any(string.IsNullOrWhiteSpace))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Nothing to delete.");
        }

        var array = new JsonArray(feeds.Select(f => (JsonNode?)JsonValue.Create(f.Trim())).ToArray());
        return _transport.PerformAsync(FeedApi, "delete", ListParameter(array), cancellationToken: cancellationToken);
    }

    private static void RequireValidSource(string name, string feed)
    {
        if (!IsValidSource(name, feed))
        {
            throw new PackageCenterException(PackageIssue.InvalidSource);
        }
    }

    private static Dictionary<string, DsmParameter> ListParameter(JsonNode node) =>
        new() { ["list"] = DsmParameter.RawJson(Jx.ToJson(node)) };

    // ---------------------------------------------------------------- catalog

    /// <summary>
    /// Reads the Synology listing, then the community listing. A failing community call keeps the Synology entries and is reported
    /// in <see cref="PackageCatalog.CommunityFailure"/>. Invalid entries are dropped silently; duplicates collapse (last wins).
    /// </summary>
    public async Task<PackageCatalog> GetCatalogAsync(bool forceRefresh, CancellationToken cancellationToken = default)
    {
        var synology = await ReadServerListAsync(forceRefresh, loadOthers: false, cancellationToken).ConfigureAwait(false);
        (IReadOnlyList<PackageUpdate> Entries, IReadOnlyList<PackageCategory> Categories) community = ([], []);
        string? failure = null;
        try
        {
            community = await ReadServerListAsync(forceRefresh, loadOthers: true, cancellationToken).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Kind != DsmErrorKind.Cancelled)
        {
            failure = ex.Message;
        }

        var merged = new Dictionary<string, PackageUpdate>(StringComparer.Ordinal);
        foreach (var entry in synology.Entries.Concat(community.Entries))
        {
            merged[entry.Key] = entry;
        }

        var ordered = merged.Values
            .OrderBy(e => e.DisplayName, NaturalComparer.Instance)
            .ThenBy(e => e.Version, NaturalComparer.Instance)
            .ToList();
        return new PackageCatalog(ordered, synology.Categories, failure);
    }

    private async Task<(IReadOnlyList<PackageUpdate> Entries, IReadOnlyList<PackageCategory> Categories)> ReadServerListAsync(
        bool forceRefresh, bool loadOthers, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["blforcerefresh"] = DsmParameter.Boolean(forceRefresh),
            ["blloadothers"] = DsmParameter.Boolean(loadOthers),
        };
        using var envelope = await _transport.ReadAsync(ServerApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var entries = Jx.Array(data, "packages").Concat(Jx.Array(data, "beta_packages")).Select(PackageUpdate.Parse).OfType<PackageUpdate>().ToList();
        var categories = Jx.Array(data, "categories")
            .Select(c => (Id: Flex.String(c, "id")?.Trim(), Name: Flex.String(c, "dname")?.Trim()))
            .Where(c => !string.IsNullOrEmpty(c.Id) && !string.IsNullOrEmpty(c.Name))
            .Select(c => new PackageCategory(c.Id!, c.Name!)).ToList();
        return (entries, categories);
    }

    // ---------------------------------------------------------------- catalog installation

    /// <summary>
    /// Plans and runs an operation on one package in one call, for a caller that has shown and approved exactly that package (an entry of
    /// "Update all"). A plan that needs other packages is refused with <see cref="PackageIssue.DependenciesNeedReview"/> before anything is
    /// changed: those packages must be shown first (<see cref="PlanInstallationAsync"/>, <see cref="PackageInstallPlan.Approve"/>).
    /// </summary>
    public async Task InstallFromCatalogAsync(
        PackageUpdate package,
        CatalogOperation operation,
        bool runsAfterInstall,
        IProgress<PackageOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var plan = await PlanInstallationAsync(package, operation, cancellationToken).ConfigureAwait(false);
        if (plan.HasDependencies)
        {
            throw new PackageCenterException(PackageIssue.DependenciesNeedReview, package.DisplayName);
        }

        await ExecutePlanAsync(plan.Approve(runsAfterInstall), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// First half of an operation (reads only; nothing is installed): validates the selected entry, asks DSM which packages the operation needs
    /// (<c>get_queue</c>, decoded strictly), reads the installed packages, and binds every queued package to exactly one catalog entry
    /// (dependencies first, the target last) with the action DSM will be asked to perform. The returned plan is immutable; the UI shows all of
    /// it and approves it. Refusals are <see cref="PackageCenterException"/>s; nothing is guessed.
    /// </summary>
    public async Task<PackageInstallPlan> PlanInstallationAsync(
        PackageUpdate package, CatalogOperation operation = CatalogOperation.Install, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(package);
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        if (string.IsNullOrWhiteSpace(package.PackageId) || package.FileSize <= 0 || package.PackageType < 0
            || !PackageUpdate.IsValidChecksum(package.Checksum)
            || !package.DownloadUrl.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(package.DownloadUrl.Host))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Unsafe package metadata.");
        }

        if (package.Requirements.RequiresInteractiveInstaller)
        {
            throw new PackageCenterException(PackageIssue.RequiresDsmWizard, package.PackageId);
        }

        await FeasibilityCheckAsync(package.PackageId, cancellationToken).ConfigureAwait(false);
        var queue = await GetQueueAsync(package, cancellationToken).ConfigureAwait(false);
        PlanResolver.CheckQueue(queue, package);

        // The installed state of this moment (not the window's older list): actions, downgrades and installed dependencies are judged on it.
        var installed = await ReadInstalledByIdAsync(cancellationToken).ConfigureAwait(false);
        var target = PlanResolver.TargetNode(package, operation, installed.GetValueOrDefault(package.PackageId));
        if (queue.Entries.Count == 1)
        {
            return new PackageInstallPlan(_transport.Endpoint, [target]);
        }

        // Only when DSM queued other packages: the catalog is read again and must still offer the approved target as approved.
        var catalog = await ReadCatalogForPlanAsync(cancellationToken).ConfigureAwait(false);
        PlanResolver.CheckTargetStillOffered(package, catalog);
        var steps = new List<PackagePlanNode>();
        foreach (var entry in queue.Entries.Take(queue.Entries.Count - 1))
        {
            steps.Add(PlanResolver.DependencyNode(entry, catalog, installed.GetValueOrDefault(entry.Package)));
        }

        steps.Add(target);
        return new PackageInstallPlan(_transport.Endpoint, steps);
    }

    /// <summary>
    /// Second half: runs exactly the approved plan, step by step, each request built from that step's values only. Every package of the plan is
    /// reserved in this process first (a second operation on one of them is refused before anything is sent). A step that stops the plan
    /// raises <see cref="PackagePlanException"/> (installed, interrupted and not started steps); a cancellation before any step was installed
    /// stays a plain cancellation. Mutations are single attempts and are never repeated.
    /// </summary>
    public async Task ExecutePlanAsync(
        PackageInstallApproval approval,
        IProgress<PackageOperationProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var plan = approval.Plan;
        if (!plan.Endpoint.Equals(_transport.Endpoint))
        {
            // A plan describes one NAS's queue, packages and catalog; on another NAS it would install something nobody looked at.
            throw new ArgumentException("The plan was made for another NAS.", nameof(approval));
        }

        using var reservation = Staging.TryReserve(_transport.Endpoint, plan.Steps.Select(s => s.PackageId), out var busy)
            ?? throw new PackageCenterException(PackageIssue.PackageBusy, plan.Steps.First(s => s.PackageId.Equals(busy, StringComparison.OrdinalIgnoreCase)).DisplayName);
        if (approval.SignatureWaiver is { } waiver && !waiver.TryUse())
        {
            // A consent to skip the signature check covers one operation; a second run needs a new consent (nothing was sent).
            throw new InvalidOperationException("This signature waiver was already used; ask for a new consent.");
        }

        var completed = new List<PackagePlanNode>();
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var node = plan.Steps[i];
            var tracker = new StepTracker();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                await InstallNodeAsync(
                    node, node.IsTarget ? approval.RunsAfterInstall : true, approval.SignatureCheckFor(node), i + 1, plan.Steps.Count, tracker, progress, cancellationToken)
                    .ConfigureAwait(false);
                completed.Add(node);
            }
            catch (Exception ex) when (ex is DsmException or PackageCenterException or OperationCanceledException)
            {
                var cancelled = DsmException.IsCancellation(ex);
                if (cancelled && completed.Count == 0)
                {
                    throw;
                }

                throw new PackagePlanException(plan, completed.ToList(), node, StateAfter(tracker.Phase, ex), cancelled, ex)
                {
                    RefusedByInstallation = tracker.Phase == StepPhase.Finalizing && FinalizeAnswered(ex),
                };
            }
        }
    }

    private enum StepPhase { Preparing, Starting, Downloading, Verifying, Finalizing }

    /// <summary>How far the current step got; decides what a failure means for the NAS.</summary>
    private sealed class StepTracker
    {
        public StepPhase Phase { get; set; } = StepPhase.Preparing;
    }

    private static PackageStepState StateAfter(StepPhase phase, Exception ex) => phase switch
    {
        StepPhase.Preparing => DsmException.IsCancellation(ex) ? PackageStepState.NotStarted : PackageStepState.NotInstalled,
        StepPhase.Starting => DsmException.ProvesNotApplied(ex) ? PackageStepState.NotInstalled : PackageStepState.OutcomeUnknown,
        StepPhase.Downloading => ex is PackageCenterException { Issue: PackageIssue.DownloadFailed } ? PackageStepState.NotInstalled : PackageStepState.TrackingStopped,
        StepPhase.Verifying => PackageStepState.NotInstalled,
        _ => FinalizeAnswered(ex) ? PackageStepState.NotInstalled : PackageStepState.OutcomeUnknown,
    };

    /// <summary>DSM answered the compound installation with an error code: it ran and stopped, so its outcome is known (not installed).</summary>
    private static bool FinalizeAnswered(Exception ex) => ex is DsmException { OutcomeUnknown: false, Code: not null };

    private async Task FeasibilityCheckAsync(string packageId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["type"] = DsmParameter.String("install_check"),
            ["packages"] = DsmParameter.FromJson(new[] { packageId }),
        };
        // Only the success flag matters; DSM may answer without a "data" member.
        using var envelope = await _transport.SendAsync(
            PackageV1Api, "feasibility_check", parameters, policy: DsmRequestPolicy.Idempotent, cancellationToken: cancellationToken).ConfigureAwait(false);
        envelope.RequireSuccess();
    }

    /// <summary>The request is unchanged (measured: always <c>operation:"install"</c>, also for an upgrade or repair); the answer is read strictly.</summary>
    private async Task<InstallQueue> GetQueueAsync(PackageUpdate package, CancellationToken cancellationToken)
    {
        var request = new JsonArray(new JsonObject
        {
            ["pkg"] = package.PackageId,
            ["operation"] = "install",
            ["version"] = package.Version,
            ["beta"] = package.IsBeta,
        });
        var parameters = new Dictionary<string, DsmParameter> { ["pkgs"] = DsmParameter.RawJson(Jx.ToJson(request)) };
        using var envelope = await _transport.ReadAsync(InstallationApi, "get_queue", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return InstallQueueReader.Read(envelope.RequireData());
    }

    private async Task<Dictionary<string, PackageInfo>> ReadInstalledByIdAsync(CancellationToken cancellationToken)
    {
        var byId = new Dictionary<string, PackageInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var package in await ListInstalledAsync(cancellationToken).ConfigureAwait(false))
        {
            if (!byId.TryAdd(package.Id, package))
            {
                throw new DsmException(DsmErrorKind.InvalidResponse, "Package id is ambiguous in the listing.");
            }
        }

        return byId;
    }

    /// <summary>
    /// Both listings, unmerged: every distinct entry (same key with another checksum or size is another entry). A package source that cannot be
    /// read makes the candidates unknown, so the plan is refused (<see cref="PackageIssue.CatalogIncomplete"/>) instead of resolving without it.
    /// </summary>
    private async Task<IReadOnlyList<PackageUpdate>> ReadCatalogForPlanAsync(CancellationToken cancellationToken)
    {
        var synology = await ReadServerListAsync(forceRefresh: false, loadOthers: false, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<PackageUpdate> community;
        try
        {
            community = (await ReadServerListAsync(forceRefresh: false, loadOthers: true, cancellationToken).ConfigureAwait(false)).Entries;
        }
        catch (DsmException ex) when (ex.Kind is not (DsmErrorKind.Cancelled or DsmErrorKind.SessionExpired))
        {
            throw new PackageCenterException(PackageIssue.CatalogIncomplete);
        }

        return synology.Entries.Concat(community).DistinctBy(e => e.IdentityKey).ToList();
    }

    private async Task InstallNodeAsync(
        PackagePlanNode node,
        bool runsAfterInstall,
        SignatureCheck signature,
        int step,
        int stepCount,
        StepTracker tracker,
        IProgress<PackageOperationProgress>? progress,
        CancellationToken cancellationToken)
    {
        var package = node.Entry;
        if (_transport.Capabilities.Supports(EulaApi))
        {
            var eulaParameters = new Dictionary<string, DsmParameter> { ["package"] = DsmParameter.String(package.PackageId) };
            using var eula = await _transport.ReadAsync(EulaApi, "check", eulaParameters, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (Flex.Bool(eula.RequireData(), "has_eula") == true)
            {
                throw new PackageCenterException(PackageIssue.EulaRequired, package.PackageId);
            }
        }

        var req = package.Requirements;
        var check = new Dictionary<string, DsmParameter>
        {
            ["depsers"] = DsmParameter.RawJson(req.DependencyServers is null ? "\"\"" : Jx.ToJson(req.DependencyServers)),
            ["deppkgs"] = DsmParameter.RawJson(Jx.ToJson(req.DependencyPackages)),
            ["conflictpkgs"] = DsmParameter.RawJson(Jx.ToJson(req.Conflicting)),
            ["breakpkgs"] = DsmParameter.RawJson(Jx.ToJson(req.Breaking)),
            ["replacepkgs"] = DsmParameter.RawJson(Jx.ToJson(req.Replacement)),
            ["ver"] = DsmParameter.String(node.Version),
            ["size"] = DsmParameter.Integer(node.FileSize),
            ["id"] = DsmParameter.String(node.PackageId),
            ["blupgrade"] = DsmParameter.Boolean(node.DownloadOperation == "upgrade"),
            ["install_type"] = DsmParameter.String(req.InstallType),
            ["install_on_cold_storage"] = DsmParameter.RawJson(req.InstallOnColdStorage is null ? "\"\"" : Jx.ToJson(req.InstallOnColdStorage)),
            ["blCheckDep"] = DsmParameter.Boolean(false),
        };
        using (var checkEnvelope = await _transport.SendAsync(
            InstallationCheckApi, "check", check, policy: DsmRequestPolicy.Idempotent, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            checkEnvelope.RequireSuccess();
        }

        var start = new Dictionary<string, DsmParameter>
        {
            ["name"] = DsmParameter.String(node.PackageId),
            ["is_syno"] = DsmParameter.Boolean(node.Origin == PackageOrigin.Synology),
            ["beta"] = DsmParameter.Boolean(node.IsBeta),
            ["url"] = DsmParameter.String(node.DownloadUrl.AbsoluteUri),
            ["checksum"] = DsmParameter.String(node.Checksum),
            ["filesize"] = DsmParameter.Integer(node.FileSize),
            ["type"] = DsmParameter.Integer(node.PackageType),
            ["blqinst"] = DsmParameter.Boolean(false),
            ["operation"] = DsmParameter.String(node.DownloadOperation),
        };
        string taskId;
        tracker.Phase = StepPhase.Starting;
        using (var envelope = await _transport.SendAsync(
            InstallationApi, node.Method, start, policy: DsmRequestPolicy.SingleAttempt, timeout: LongTimeout, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            var data = envelope.RequireData();
            taskId = Jx.NonBlank(Flex.String(data, "taskid")?.Trim()) ?? Jx.NonBlank(Flex.String(data, "task_id")?.Trim())
                ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task id.") { OutcomeUnknown = true };
        }

        tracker.Phase = StepPhase.Downloading;
        await WaitForDownloadAsync(taskId, package, step, stepCount, progress, cancellationToken).ConfigureAwait(false);

        // DSM names the staged file by package id only (@SYNOPKG_DOWNLOAD_<id>), shared by every client: it is installed only when it is
        // provably the approved step, and a file that is not (or cannot be shown to be) is neither installed nor deleted.
        tracker.Phase = StepPhase.Verifying;
        var metadata = await ReadDownloadMetadataAsync(package.PackageId, cancellationToken).ConfigureAwait(false);
        VerifyPrepared(metadata, node);
        var filename = metadata.Filename;

        tracker.Phase = StepPhase.Finalizing;
        var ended = false;
        try
        {
            // The check_codesign flag comes from the approval only (requested unless a separate consent waived it for this
            // community step); force keeps the measured value of the catalog path and never depends on the signature policy.
            await FinalizeAsync(
                metadata, node.Method, node.PackageType, checkDependencies: false, checkCodesign: InstallFlags.CheckCodesign(signature),
                force: InstallFlags.CatalogForce, runsAfterInstall, path: filename, taskId: null, cancellationToken).ConfigureAwait(false);
            ended = true;
        }
        catch (Exception ex) when (FinalizeAnswered(ex))
        {
            ended = true;
            throw;
        }
        finally
        {
            // Only after an answer that shows the installation ended (success or a DSM error): while the outcome is unknown DSM may still be
            // installing from this file, so it is left in place.
            if (ended)
            {
                await TryAsync(
                    () => _transport.PerformAsync(
                        InstallationApi, "delete", new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.String(filename) }, cancellationToken: CancellationToken.None))
                    .ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// The file DSM prepared must be the approved step: same id, exactly the approved version (a missing version cannot be checked and is
    /// refused), no licence or wizard the catalog entry did not have, and an installation state that fits the action (measured: "non_installed"
    /// before an installation, "installed" before an upgrade). The measured answer carries no checksum or size to compare.
    /// </summary>
    private static void VerifyPrepared(Metadata metadata, PackagePlanNode node)
    {
        if (!metadata.Id.Equals(node.PackageId, StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageCenterException(PackageIssue.DownloadMismatch, node.DisplayName)
            {
                Planned = node.Version,
                Found = string.IsNullOrWhiteSpace(metadata.Version) ? metadata.Id : metadata.Id + " " + metadata.Version,
            };
        }

        if (!PlanResolver.SameVersion(metadata.Version, node.Version))
        {
            throw new PackageCenterException(PackageIssue.DownloadMismatch, node.DisplayName) { Planned = node.Version, Found = Jx.NonBlank(metadata.Version) };
        }

        if (metadata.RequiresInteractiveInstaller)
        {
            throw new PackageCenterException(PackageIssue.RequiresDsmWizard, node.PackageId);
        }

        if (metadata.Status is { } status && !string.IsNullOrWhiteSpace(status))
        {
            var notInstalled = status.Trim().Equals("non_installed", StringComparison.OrdinalIgnoreCase);
            if (notInstalled != (node.Action == CatalogOperation.Install))
            {
                throw new PackageCenterException(PackageIssue.TargetStateChanged, node.DisplayName) { Planned = node.Version, Found = node.InstalledVersion };
            }
        }
    }

    private async Task WaitForDownloadAsync(
        string taskId, PackageUpdate package, int step, int stepCount, IProgress<PackageOperationProgress>? progress, CancellationToken cancellationToken)
    {
        for (var i = 0; i < PollLimit; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var parameters = new Dictionary<string, DsmParameter> { ["task_id"] = DsmParameter.String(taskId) };
            bool finished;
            bool? success;
            using (var envelope = await _transport.ReadAsync(InstallationApi, "status", parameters, cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var data = envelope.RequireData();
                finished = Flex.Bool(data, "finished") ?? false;
                success = Flex.Bool(data, "success");
            }

            progress?.Report(new PackageOperationProgress(taskId, i + 1, finished, package.DisplayName, step, stepCount));
            if (finished)
            {
                if (success == false)
                {
                    throw new PackageCenterException(PackageIssue.DownloadFailed, package.PackageId);
                }

                return;
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }

        throw new PackageCenterException(PackageIssue.InstallTimeout, package.PackageId);
    }

    internal sealed record Metadata(
        string TaskId, string Filename, string Id, string? Name, string? Version, string? Status, string InstallType, bool InstallOnColdStorage,
        JsonNode? Breaking, JsonNode? Replacement, bool HasLicense, bool HasInstallPages)
    {
        public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;
        public bool RequiresInteractiveInstaller => HasLicense || HasInstallPages;
        public bool IsAlreadyInstalled => Status is not null && !Status.Equals("non_installed", StringComparison.OrdinalIgnoreCase);
    }

    private static Metadata ParseMetadata(JsonElement data)
    {
        var id = Jx.NonBlank(Flex.String(data, "id")) ?? throw new DsmException(DsmErrorKind.Decoding, "Missing package id.");
        var additional = Jx.Object(data, "additional") ?? default;
        return new Metadata(
            Flex.String(data, "task_id") ?? Flex.String(data, "taskid") ?? string.Empty,
            Flex.String(data, "filename") ?? string.Empty,
            id,
            Flex.String(data, "name"),
            Flex.String(data, "version"),
            Flex.String(data, "status") ?? Flex.String(additional, "status"),
            Flex.String(data, "install_type") ?? string.Empty,
            Flex.Bool(data, "install_on_cold_storage") ?? false,
            Jx.Clone(Jx.Prop(data, "break_pkgs") ?? Jx.Prop(data, "breakpkgs")),
            Jx.Clone(Jx.Prop(data, "replace_pkgs") ?? Jx.Prop(data, "replacepkgs")),
            Jx.HasContent(Jx.Prop(data, "licence")),
            Jx.HasContent(Jx.Prop(data, "install_pages")));
    }

    /// <summary>
    /// Reads the staged download of a package. The task id is DSM's shared name <c>@SYNOPKG_DOWNLOAD_&lt;id&gt;</c> (measured), not the id of the
    /// download this program started, so the answer may describe another client's download of the same package; the caller verifies it.
    /// </summary>
    private async Task<Metadata> ReadDownloadMetadataAsync(string packageId, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["taskid"] = DsmParameter.String("@SYNOPKG_DOWNLOAD_" + packageId) };
        using var envelope = await _transport.SendAsync(
            DownloadApi, "check", parameters, policy: DsmRequestPolicy.Idempotent, timeout: LongTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
        var metadata = ParseMetadata(envelope.RequireData());
        if (string.IsNullOrWhiteSpace(metadata.Filename))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "The downloaded package has no file name.");
        }

        return metadata with { Filename = metadata.Filename.Trim() };
    }

    /// <summary>The 3-step compound request: environment check, install/upgrade, status read.</summary>
    private async Task FinalizeAsync(
        Metadata metadata,
        string method,
        int packageType,
        bool checkDependencies,
        bool checkCodesign,
        bool force,
        bool runsAfterInstall,
        string? path,
        string? taskId,
        CancellationToken cancellationToken)
    {
        var install = new JsonObject
        {
            ["api"] = "SYNO.Core.Package.Installation",
            ["method"] = method,
            ["version"] = 1,
            ["extra_values"] = "{}",
            ["type"] = packageType,
            ["check_codesign"] = checkCodesign,
            ["force"] = force,
            ["installrunpackage"] = runsAfterInstall,
        };
        if (path is not null)
        {
            install["path"] = path;
        }
        else
        {
            install["task_id"] = taskId;
        }

        var compound = new JsonArray(
            new JsonObject
            {
                ["api"] = "SYNO.Core.Package.Installation",
                ["method"] = "check",
                ["version"] = 2,
                ["id"] = metadata.Id,
                ["install_type"] = metadata.InstallType,
                ["install_on_cold_storage"] = metadata.InstallOnColdStorage,
                ["breakpkgs"] = metadata.Breaking?.DeepClone(),
                ["blCheckDep"] = checkDependencies,
                ["replacepkgs"] = metadata.Replacement?.DeepClone(),
            },
            install,
            new JsonObject
            {
                ["api"] = "SYNO.Core.Package",
                ["method"] = "get",
                ["version"] = 1,
                ["id"] = metadata.Id,
                ["additional"] = new JsonArray("status", "dsm_apps"),
            });
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["stop_when_error"] = DsmParameter.Boolean(true),
            ["mode"] = DsmParameter.String("sequential"),
            ["compound"] = DsmParameter.RawJson(Jx.ToJson(compound)),
        };
        using var envelope = await _transport.SendAsync(
            EntryRequestApi, "request", parameters, policy: DsmRequestPolicy.SingleAttempt, timeout: LongTimeout, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var results = Jx.Array(data, "result").ToList();
        var hasFail = Flex.Bool(data, "has_fail") ?? false;
        if (!hasFail && results.Count == 3 && results.All(r => Flex.Bool(r, "success") == true))
        {
            return;
        }

        var failed = results.FirstOrDefault(r => Flex.Bool(r, "success") != true);
        // Sequential with stop_when_error: at most one sub-request fails, the later ones never run.
        if (failed.ValueKind == JsonValueKind.Object && Jx.Object(failed, "error") is { } error && Flex.Int(error, "code") is { } code)
        {
            // A sub-request that reports 106/107/119 ends the session like a top-level code (one expiry coordinator).
            _transport.ObserveNestedSessionEnd(envelope, code);
            throw DsmEnvelope.MapError(new DsmErrorBody(code, null));
        }

        throw new DsmException(DsmErrorKind.InvalidResponse, "The compound request failed.");
    }

    // ---------------------------------------------------------------- update of several packages

    /// <summary>
    /// Updates the given packages one after another, each bound to exactly the entry the caller showed. For every package the plan is made
    /// at its turn (so it sees the NAS as the earlier updates left it); an update that needs other packages is not run (<see
    /// cref="PackageBatchState.NeedsReview"/>, nothing sent), because a batch cannot show them for approval. A failure is recorded and the next
    /// package follows; a cancellation stops at once and the rest is reported as not started. Nothing is retried.
    /// </summary>
    public async Task<PackageBatchResult> UpdateEachAsync(
        IReadOnlyList<PackageUpdate> updates, IProgress<PackageBatchProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(updates);
        var results = new List<PackageBatchItemResult>();
        PackageBatchResult Stop(int from, PackageBatchItemResult? current)
        {
            if (current is not null)
            {
                results.Add(current);
            }

            results.AddRange(updates.Skip(from).Select(u => new PackageBatchItemResult(u, PackageBatchState.NotStarted, null)));
            return new PackageBatchResult(results, WasCancelled: true);
        }

        for (var i = 0; i < updates.Count; i++)
        {
            var update = updates[i];
            if (cancellationToken.IsCancellationRequested)
            {
                return Stop(i, null);
            }

            var index = i + 1;
            progress?.Report(new PackageBatchProgress(index, updates.Count, update, null));
            PackageInstallPlan plan;
            try
            {
                plan = await PlanInstallationAsync(update, CatalogOperation.Upgrade, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return Stop(i, null);
            }
            catch (Exception ex) when (ex is DsmException or PackageCenterException)
            {
                results.Add(new PackageBatchItemResult(update, PackageBatchState.Failed, ex));
                continue;
            }

            if (plan.HasDependencies)
            {
                results.Add(new PackageBatchItemResult(update, PackageBatchState.NeedsReview, new PackageCenterException(PackageIssue.DependenciesNeedReview, update.DisplayName)));
                continue;
            }

            try
            {
                var step = progress is null ? null : new RelayProgress<PackageOperationProgress>(p => progress.Report(new PackageBatchProgress(index, updates.Count, update, p)));
                await ExecutePlanAsync(plan.Approve(runsAfterInstall: true), step, cancellationToken).ConfigureAwait(false);
                results.Add(new PackageBatchItemResult(update, PackageBatchState.Updated, null));
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return Stop(i + 1, new PackageBatchItemResult(update, PackageBatchState.Cancelled, ex));
            }
            catch (PackagePlanException ex) when (ex.WasCancelled)
            {
                return Stop(i + 1, new PackageBatchItemResult(update, PackageBatchState.Cancelled, ex));
            }
            catch (Exception ex) when (ex is DsmException or PackageCenterException or PackagePlanException)
            {
                results.Add(new PackageBatchItemResult(update, PackageBatchState.Failed, ex));
            }
        }

        return new PackageBatchResult(results, WasCancelled: false);
    }

    private sealed class RelayProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }

    // ---------------------------------------------------------------- manual SPK

    /// <summary>
    /// Uploads a local .spk and installs it with DSM's signature check requested (<c>check_codesign=true</c>). Returns the display name
    /// of the installed package. A package with a licence or install pages is cleaned up and refused. Installing without the check needs the
    /// separate consent of <see cref="UploadManualAsync"/> + <see cref="ManualPackagePlan.WaiveSignatureCheck"/>.
    /// </summary>
    public async Task<string> InstallManualAsync(
        string spkPath, IProgress<TransferProgress>? uploadProgress = null, CancellationToken cancellationToken = default)
    {
        var plan = await UploadManualAsync(spkPath, uploadProgress, cancellationToken).ConfigureAwait(false);
        return await InstallUploadedAsync(plan.Approve(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// First half of a manual installation: uploads the file and returns what DSM read from it, without installing anything. A package
    /// with a licence or install pages is cleaned up and refused here. The plan must then be installed (<see cref="InstallUploadedAsync"/>) or
    /// discarded (<see cref="DiscardUploadAsync"/>).
    /// </summary>
    public async Task<ManualPackagePlan> UploadManualAsync(
        string spkPath, IProgress<TransferProgress>? uploadProgress = null, CancellationToken cancellationToken = default)
    {
        var info = new FileInfo(spkPath);
        if (!info.Exists || info.Length <= 0 || !string.Equals(info.Extension, ".spk", StringComparison.OrdinalIgnoreCase))
        {
            throw new PackageCenterException(PackageIssue.InvalidSpk);
        }

        var fields = new Dictionary<string, string> { ["additional"] = Jx.ToJson(new JsonArray(UploadAdditional.Select(a => (JsonNode?)JsonValue.Create(a)).ToArray())) };
        Metadata metadata;
        using (var envelope = await _transport.UploadFileForDataAsync(InstallationApi, fields, spkPath, info.Name, uploadProgress, LongTimeout, cancellationToken).ConfigureAwait(false))
        {
            metadata = ParseMetadata(envelope.RequireData());
        }

        var taskId = metadata.TaskId.Trim();
        if (taskId.Length == 0)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Missing upload task id.");
        }

        if (metadata.RequiresInteractiveInstaller)
        {
            // Nothing is installing from this upload: removing it is safe and it is ours (the task id came back to our upload).
            await CleanUploadAsync(taskId).ConfigureAwait(false);
            throw new PackageCenterException(PackageIssue.RequiresDsmWizard, metadata.DisplayName);
        }

        return new ManualPackagePlan(_transport.Endpoint, info.FullName, info.Length, metadata with { TaskId = taskId });
    }

    /// <summary>
    /// Second half: installs the uploaded file exactly as approved, once. <c>check_codesign</c> is true unless the approval carries the separate
    /// waiver of this file; <c>force</c> keeps the measured value of this path (false). The uploaded file is removed when nothing can be
    /// installing from it any more: after a refusal before the installation request, or after DSM answered that request (success or an error
    /// code). After a lost, cancelled or unreadable answer DSM may still be installing from it, so it is left in place (the same rule as for a staged download).
    /// </summary>
    public async Task<string> InstallUploadedAsync(ManualInstallApproval approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var plan = approval.Plan;
        if (!plan.Endpoint.Equals(_transport.Endpoint))
        {
            throw new ArgumentException("The file was uploaded to another NAS.", nameof(approval));
        }

        if (!plan.TryClose())
        {
            throw new InvalidOperationException("This uploaded file was already installed or discarded.");
        }

        var metadata = plan.Metadata;
        var sent = false;
        var ended = false;
        try
        {
            await FeasibilityCheckAsync(metadata.Id, cancellationToken).ConfigureAwait(false);
            sent = true;
            await FinalizeAsync(
                metadata, metadata.IsAlreadyInstalled ? "upgrade" : "install", packageType: 0, checkDependencies: true,
                checkCodesign: InstallFlags.CheckCodesign(approval.Signature), force: InstallFlags.ManualForce, runsAfterInstall: true, path: null,
                taskId: plan.TaskId, cancellationToken).ConfigureAwait(false);
            ended = true;
            return metadata.DisplayName;
        }
        catch (Exception ex) when (sent && FinalizeAnswered(ex))
        {
            ended = true;
            plan.RefusedByInstallation = true;
            throw;
        }
        finally
        {
            if (!sent || ended)
            {
                await CleanUploadAsync(plan.TaskId).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Removes an uploaded file that will not be installed (the user declined), once. Returns true when DSM confirmed the removal; false when
    /// it could not be confirmed (best effort). Nothing is installed.
    /// </summary>
    public async Task<bool> DiscardUploadAsync(ManualPackagePlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (!plan.Endpoint.Equals(_transport.Endpoint))
        {
            throw new ArgumentException("The file was uploaded to another NAS.", nameof(plan));
        }

        return plan.TryClose() && await CleanUploadAsync(plan.TaskId).ConfigureAwait(false);
    }

    private Task<bool> CleanUploadAsync(string taskId) =>
        TryAsync(
            () => _transport.PerformAsync(
                InstallationApi, "clean", new Dictionary<string, DsmParameter> { ["task_id"] = DsmParameter.String(taskId) }, cancellationToken: CancellationToken.None));

    private static async Task<bool> TryAsync(Func<Task> action)
    {
        try
        {
            await action().ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is DsmException or HttpRequestException or TaskCanceledException)
        {
            // Cleanup is best effort: DSM may already have removed the file.
            return false;
        }
    }
}
