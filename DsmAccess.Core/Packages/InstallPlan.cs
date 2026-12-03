using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Packages;

/// <summary>How the exact version of a plan step was fixed.</summary>
public enum PlanVersionSource
{
    /// <summary>The target: the catalog entry the user selected, unchanged.</summary>
    Selected,

    /// <summary>DSM's installation queue named this exact version.</summary>
    NamedByDsm,

    /// <summary>
    /// DSM named no version (DSM 7.4-90075 sends only <c>pkg</c>, <c>beta</c>, <c>volume</c>): the catalog offers exactly one entry of this
    /// package for the channel DSM named. DSM's own minimum version (<c>deppkgs</c>) is not interpreted (its format is not measured).
    /// </summary>
    OnlyCatalogEntry,
}

/// <summary>
/// One step of an installation plan: the exact catalog entry (id, version, channel, origin and download address, checksum, size,
/// type) and the action DSM is asked to perform with it. Immutable; created only by <see cref="PackageService.PlanInstallationAsync"/>.
/// The requests for this step are built from these values only, so what a confirmation shows is what is sent.
/// </summary>
public sealed class PackagePlanNode
{
    internal PackagePlanNode(PackageUpdate entry, CatalogOperation action, bool isTarget, string? installedVersion, PlanVersionSource versionSource)
    {
        Entry = entry;
        Action = action;
        IsTarget = isTarget;
        InstalledVersion = installedVersion;
        VersionSource = versionSource;
    }

    /// <summary>The catalog entry exactly as approved (its raw requirements go back to DSM in the environment check).</summary>
    public PackageUpdate Entry { get; }

    public string PackageId => Entry.PackageId;

    public string DisplayName => Entry.DisplayName;

    public string Version => Entry.Version;

    /// <summary>The channel: true for a beta version.</summary>
    public bool IsBeta => Entry.IsBeta;

    public PackageOrigin Origin => Entry.Origin;

    /// <summary>Address DSM downloads the file from; its host names the feed (Synology or a third-party source).</summary>
    public Uri DownloadUrl => Entry.DownloadUrl;

    /// <summary>Lower-case MD5 that DSM receives with the download (a transfer check, not an authenticity proof).</summary>
    public string Checksum => Entry.Checksum;

    public long FileSize => Entry.FileSize;

    public int PackageType => Entry.PackageType;

    /// <summary>What DSM is asked to do: install (every dependency), upgrade or repair (the target only).</summary>
    public CatalogOperation Action { get; }

    /// <summary>The package the user selected (always the last step).</summary>
    public bool IsTarget { get; }

    /// <summary>The installed version read from the NAS when the plan was made (null when the package is not installed).</summary>
    public string? InstalledVersion { get; }

    public PlanVersionSource VersionSource { get; }

    /// <summary>The <c>method</c> of the start request and of the compound installation step.</summary>
    internal string Method => Action == CatalogOperation.Install ? "install" : "upgrade";

    /// <summary>The <c>operation</c> of the download start and the <c>blupgrade</c> flag of the environment check.</summary>
    internal string DownloadOperation => Action is CatalogOperation.Upgrade or CatalogOperation.RepairWithNewerVersion ? "upgrade" : "install";
}

/// <summary>
/// An immutable installation plan: every package DSM's queue requires, resolved to one exact catalog entry each, in DSM's order
/// (dependencies first, the selected package last). It is made before the user is asked, shown completely, and turned into the only
/// argument <see cref="PackageService.ExecutePlanAsync"/> accepts by <see cref="Approve"/>.
/// </summary>
public sealed class PackageInstallPlan
{
    internal PackageInstallPlan(DsmEndpoint endpoint, IEnumerable<PackagePlanNode> steps)
    {
        Endpoint = endpoint;
        Steps = Array.AsReadOnly(steps.ToArray());
        if (Steps.Count == 0 || !Steps[^1].IsTarget || Steps.Take(Steps.Count - 1).Any(s => s.IsTarget))
        {
            throw new ArgumentException("A plan ends with its target and holds it once.", nameof(steps));
        }
    }

    /// <summary>The NAS whose queue, installed state and catalog the plan was made from; it runs against that NAS only.</summary>
    public DsmEndpoint Endpoint { get; }

    /// <summary>Every step, in installation order.</summary>
    public IReadOnlyList<PackagePlanNode> Steps { get; }

    public PackagePlanNode Target => Steps[^1];

    public IEnumerable<PackagePlanNode> Dependencies => Steps.Take(Steps.Count - 1);

    public bool HasDependencies => Steps.Count > 1;

    /// <summary>
    /// The steps whose signature check a separate consent may waive: the community steps. A Synology step is always installed with the
    /// check requested.
    /// </summary>
    public IReadOnlyList<PackagePlanNode> WaivableSteps => Steps.Where(s => s.Origin == PackageOrigin.Community).ToList();

    public bool CanWaiveSignatureCheck => Steps.Any(s => s.Origin == PackageOrigin.Community);

    /// <summary>
    /// The separate, per-operation consent that DSM installs the community steps of this plan without its code-signature check. It is
    /// only an object: nothing is waived until it is passed to <see cref="Approve"/> and that approval runs once.
    /// </summary>
    public PackageSignatureWaiver WaiveSignatureCheck() =>
        CanWaiveSignatureCheck
            ? new PackageSignatureWaiver(this, WaivableSteps)
            : throw new InvalidOperationException("Every step of this plan is a Synology package; its signature check cannot be waived.");

    /// <summary>
    /// The user's approval of exactly this plan. <paramref name="runsAfterInstall"/> is the "install without starting" choice, which exists for a
    /// new installation only: an update or repair restarts the package, as its confirmation says, so it must be true there. Dependencies are
    /// always started. Without <paramref name="signatureWaiver"/> (the default) DSM is asked to check the signature of every
    /// step; a waiver must belong to this plan.
    /// </summary>
    public PackageInstallApproval Approve(bool runsAfterInstall, PackageSignatureWaiver? signatureWaiver = null)
    {
        if (Target.Action != CatalogOperation.Install && !runsAfterInstall)
        {
            throw new ArgumentException("Only a new installation can be approved without starting the package.", nameof(runsAfterInstall));
        }

        if (signatureWaiver is not null && !ReferenceEquals(signatureWaiver.Plan, this))
        {
            throw new ArgumentException("The signature waiver was given for another plan.", nameof(signatureWaiver));
        }

        return new PackageInstallApproval(this, runsAfterInstall, signatureWaiver);
    }
}

/// <summary>The only argument of <see cref="PackageService.ExecutePlanAsync"/>; created by <see cref="PackageInstallPlan.Approve"/> alone.</summary>
public sealed class PackageInstallApproval
{
    internal PackageInstallApproval(PackageInstallPlan plan, bool runsAfterInstall, PackageSignatureWaiver? signatureWaiver)
    {
        Plan = plan;
        RunsAfterInstall = runsAfterInstall;
        SignatureWaiver = signatureWaiver;
    }

    public PackageInstallPlan Plan { get; }

    /// <summary><c>installrunpackage</c> of the target; every dependency is started.</summary>
    public bool RunsAfterInstall { get; }

    /// <summary>The separate consent to skip the signature check of the plan's community steps, or null (the check is requested for every step).</summary>
    public PackageSignatureWaiver? SignatureWaiver { get; }

    /// <summary>What DSM is asked about this step's signature (<c>check_codesign</c>); the only source of that flag.</summary>
    public SignatureCheck SignatureCheckFor(PackagePlanNode node) =>
        SignatureWaiver is { } waiver && waiver.Covers(node) ? SignatureCheck.Waived : SignatureCheck.Requested;
}

/// <summary>Where one step of a plan stands after the plan stopped.</summary>
public enum PackageStepState
{
    /// <summary>DSM confirmed the installation of this step.</summary>
    Installed,

    /// <summary>Nothing was sent for this step.</summary>
    NotStarted,

    /// <summary>The step ended without an installation: DSM refused it, or this program refused before the installation itself.</summary>
    NotInstalled,

    /// <summary>A request that may change the NAS (download start or installation) was sent and its answer is missing; nothing was repeated.</summary>
    OutcomeUnknown,

    /// <summary>The download was started on the NAS and following it stopped (cancellation, time limit, unreadable status); DSM may go on.</summary>
    TrackingStopped,
}

/// <summary>
/// A plan that stopped after it had begun: which steps DSM installed, the step that stopped it and how, and the steps never started.
/// There is no transaction and no rollback: installed steps stay installed. The cause is the inner exception. A cancellation before any
/// step was installed is not wrapped (it stays a plain cancellation).
/// </summary>
public sealed class PackagePlanException : Exception
{
    internal PackagePlanException(
        PackageInstallPlan plan, IReadOnlyList<PackagePlanNode> completed, PackagePlanNode interrupted, PackageStepState state, bool wasCancelled, Exception cause)
        : base($"The installation plan stopped at {interrupted.PackageId} {interrupted.Version} ({state}) after {completed.Count} installed step(s).", cause)
    {
        Plan = plan;
        Completed = completed;
        Interrupted = interrupted;
        InterruptedState = state;
        WasCancelled = wasCancelled;
        NotStarted = plan.Steps.SkipWhile(s => !ReferenceEquals(s, interrupted)).Skip(1).ToList();
    }

    public PackageInstallPlan Plan { get; }

    /// <summary>Steps DSM confirmed as installed, in order.</summary>
    public IReadOnlyList<PackagePlanNode> Completed { get; }

    /// <summary>The step during which the plan stopped.</summary>
    public PackagePlanNode Interrupted { get; }

    public PackageStepState InterruptedState { get; }

    /// <summary>Steps after the interrupted one; nothing was sent for them.</summary>
    public IReadOnlyList<PackagePlanNode> NotStarted { get; }

    /// <summary>The user stopped the plan (tracking stopped in the app).</summary>
    public bool WasCancelled { get; }

    /// <summary>
    /// DSM answered the installation step of the interrupted package itself with an error code. What the code means is DSM's (a missing
    /// signature is one possibility; which codes mean it is not measured).
    /// </summary>
    public bool RefusedByInstallation { get; init; }
}

// ---------------------------------------------------------------- update of several packages

public enum PackageBatchState
{
    /// <summary>DSM confirmed the update.</summary>
    Updated,

    /// <summary>The update was refused or failed; the error says how far it got (a <see cref="PackagePlanException"/> after the start).</summary>
    Failed,

    /// <summary>The update needs other packages, which a batch does not install; nothing was sent for it (update it on its own).</summary>
    NeedsReview,

    /// <summary>The user stopped the batch during this update; DSM may finish the download or installation.</summary>
    Cancelled,

    /// <summary>Nothing was sent for this update.</summary>
    NotStarted,
}

public sealed record PackageBatchItemResult(PackageUpdate Update, PackageBatchState State, Exception? Error);

/// <summary>What happened to each package of an update of several packages, in the order given.</summary>
public sealed record PackageBatchResult(IReadOnlyList<PackageBatchItemResult> Items, bool WasCancelled)
{
    public int UpdatedCount => Items.Count(i => i.State == PackageBatchState.Updated);
}

/// <summary>Progress of an update of several packages: which package (1-based) and, while it runs, its download status checks.</summary>
public sealed record PackageBatchProgress(int Index, int Count, PackageUpdate Update, PackageOperationProgress? Step);

// ---------------------------------------------------------------- repair target

/// <summary>Which exact catalog entry a repair uses.</summary>
public static class PackageTargets
{
    /// <summary>
    /// The entry and operation of a repair, or null when no exact official entry exists. With a newer official version (<paramref name="update"/>,
    /// which the caller computed and shows) the repair installs that version. Otherwise it reinstalls the same version: only a Synology entry whose
    /// version equals the installed one exactly and whose channel equals the installed channel; several such entries (different addresses or
    /// checksums) are ambiguous and give null. Never "the first official entry of that id".
    /// </summary>
    public static (PackageUpdate Entry, CatalogOperation Operation)? ForRepair(PackageInfo installed, IEnumerable<PackageUpdate> catalog, PackageUpdate? update)
    {
        ArgumentNullException.ThrowIfNull(installed);
        ArgumentNullException.ThrowIfNull(catalog);
        if (update is not null)
        {
            return update.Origin == PackageOrigin.Synology && update.PackageId.Equals(installed.Id, StringComparison.OrdinalIgnoreCase)
                && installed.Version is { } current && PackageVersion.IsNewer(update.Version, current)
                ? (update, CatalogOperation.RepairWithNewerVersion)
                : null;
        }

        if (string.IsNullOrWhiteSpace(installed.Version))
        {
            return null;
        }

        var same = catalog
            .Where(e => e.Origin == PackageOrigin.Synology && e.PackageId.Equals(installed.Id, StringComparison.OrdinalIgnoreCase)
                && PlanResolver.SameVersion(e.Version, installed.Version) && e.IsBeta == installed.IsBeta)
            .DistinctBy(e => e.IdentityKey)
            .Take(2)
            .ToList();
        return same.Count == 1 ? (same[0], CatalogOperation.RepairSameVersion) : null;
    }
}

// ---------------------------------------------------------------- queue decoding and resolution (internal)

/// <summary>One decoded entry of <c>get_queue</c>: only measured fields.</summary>
internal sealed record QueueEntry(string Package, bool? Beta, string? Version);

internal sealed record InstallQueue(bool HasProblems, IReadOnlyList<QueueEntry> Entries);

/// <summary>
/// Strict reader of DSM's installation queue. Measured (DSM 7.4-90075, macOS reference): entries with
/// <c>pkg</c>, <c>beta</c>, <c>volume</c>; read as optional because the reference model and fixtures carry them: <c>operation</c> and
/// <c>version</c>. Problem lists are arrays. Anything else that could carry an instruction (a container under an unknown name, a field of the
/// wrong type, an operation other than "install") refuses the plan; unknown scalars are ignored (they cannot hold further operations).
/// </summary>
internal static class InstallQueueReader
{
    private static readonly string[] ProblemLists = ["broken_pkgs", "conflicted_pkgs", "non_exist_pkgs", "paused_pkgs", "replaced_pkgs"];

    public static InstallQueue Read(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            throw Unreadable(null);
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var problems = false;
        var entries = new List<QueueEntry>();
        foreach (var property in data.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw Unreadable(property.Name);
            }

            if (property.Name == "queue")
            {
                entries = ReadEntries(property.Value);
            }
            else if (ProblemLists.Contains(property.Name, StringComparer.Ordinal))
            {
                problems |= property.Value.ValueKind switch
                {
                    JsonValueKind.Null => false,
                    JsonValueKind.Array => property.Value.GetArrayLength() > 0,
                    _ => throw Unreadable(property.Name),
                };
            }
            else if (HoldsContent(property.Value))
            {
                throw Unreadable(property.Name);
            }
        }

        return new InstallQueue(problems, entries);
    }

    private static List<QueueEntry> ReadEntries(JsonElement queue)
    {
        if (queue.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (queue.ValueKind != JsonValueKind.Array)
        {
            throw Unreadable("queue");
        }

        var entries = new List<QueueEntry>();
        foreach (var item in queue.EnumerateArray())
        {
            entries.Add(ReadEntry(item));
        }

        return entries;
    }

    private static QueueEntry ReadEntry(JsonElement item)
    {
        if (item.ValueKind != JsonValueKind.Object)
        {
            throw Unreadable("queue");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        string? package = null;
        bool? beta = null;
        string? version = null;
        string? operation = null;
        foreach (var property in item.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                throw Unreadable(property.Name);
            }

            var value = property.Value;
            switch (property.Name)
            {
                case "pkg":
                    package = value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text && text.Trim() == text
                        ? text
                        : throw Unreadable("pkg");
                    break;
                case "beta":
                    beta = value.ValueKind == JsonValueKind.Null ? null : ReadBool(value) ?? throw Unreadable("beta");
                    break;
                case "version":
                    version = value.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => string.IsNullOrWhiteSpace(value.GetString()) ? null : value.GetString()!.Trim(),
                        JsonValueKind.Number => value.GetRawText(),
                        _ => throw Unreadable("version"),
                    };
                    break;
                case "operation":
                    operation = value.ValueKind switch
                    {
                        JsonValueKind.Null => null,
                        JsonValueKind.String => value.GetString(),
                        _ => throw Unreadable("operation"),
                    };
                    break;
                case "volume":
                    // Measured as "" (DSM chooses the volume; there is no volume choice). Its value is not used.
                    if (value.ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
                    {
                        throw Unreadable("volume");
                    }

                    break;
                default:
                    if (HoldsContent(value))
                    {
                        throw Unreadable(property.Name);
                    }

                    break;
            }
        }

        if (package is null)
        {
            throw Unreadable("pkg");
        }

        // Absent: measured on DSM 7.4-90075 for plain installations. Anything but "install" (upgrade, uninstall, ...) is not supported here.
        if (operation is not null && !string.Equals(operation, "install", StringComparison.Ordinal))
        {
            throw new PackageCenterException(PackageIssue.QueueUnsupportedOperation, package) { Found = operation };
        }

        return new QueueEntry(package, beta, version);
    }

    /// <summary>An object or array with something in it: it could describe further operations, so it is never dropped silently.</summary>
    private static bool HoldsContent(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => value.EnumerateObject().Any(),
        JsonValueKind.Array => value.GetArrayLength() > 0,
        _ => false,
    };

    /// <summary>The <see cref="FileStation.Flex.Bool"/> rules for a value already in hand.</summary>
    private static bool? ReadBool(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Number => value.TryGetInt64(out var n) ? n != 0 : null,
        JsonValueKind.String => value.GetString()?.Trim().ToLowerInvariant() switch
        {
            "true" or "1" or "yes" or "on" => true,
            "false" or "0" or "no" or "off" => false,
            _ => null,
        },
        _ => null,
    };

    private static PackageCenterException Unreadable(string? field) => new(PackageIssue.QueueUnreadable, field);
}

/// <summary>The rules that turn DSM's queue, the installed packages and the catalog into plan steps.</summary>
internal static class PlanResolver
{
    /// <summary>Exact version identity: the texts are equal (surrounding spaces ignored). "1.0" and "1.0.0" are different versions here.</summary>
    public static bool SameVersion(string? a, string? b) =>
        a is not null && b is not null && string.Equals(a.Trim(), b.Trim(), StringComparison.Ordinal);

    /// <summary>Problems, repeated packages, the target exactly once and last, and the target's version and channel as approved.</summary>
    public static void CheckQueue(InstallQueue queue, PackageUpdate target)
    {
        if (queue.HasProblems)
        {
            throw new PackageCenterException(PackageIssue.ExtraOperationsRequired);
        }

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in queue.Entries)
        {
            if (!seen.Add(entry.Package))
            {
                throw new PackageCenterException(PackageIssue.DependencyCycle, entry.Package);
            }
        }

        var index = queue.Entries.ToList().FindIndex(e => e.Package.Equals(target.PackageId, StringComparison.OrdinalIgnoreCase));
        if (index < 0 || index != queue.Entries.Count - 1)
        {
            // Missing, or followed by packages DSM would handle after the target: operations this program does not show.
            throw new PackageCenterException(PackageIssue.ExtraOperationsRequired);
        }

        var queued = queue.Entries[index];
        if (queued.Version is { } version && !SameVersion(version, target.Version))
        {
            throw new PackageCenterException(PackageIssue.QueueMismatch, target.DisplayName) { Planned = target.Version, Found = version };
        }

        if (queued.Beta is { } beta && beta != target.IsBeta)
        {
            throw new PackageCenterException(PackageIssue.QueueMismatch, target.DisplayName) { Planned = target.Version, PlannedBeta = target.IsBeta };
        }
    }

    /// <summary>The selected entry with its action checked against the installed state read for this plan.</summary>
    public static PackagePlanNode TargetNode(PackageUpdate target, CatalogOperation operation, PackageInfo? installed)
    {
        var current = installed is null ? null : installed.Version;
        switch (operation)
        {
            case CatalogOperation.Install:
                if (installed is not null)
                {
                    throw StateChanged(target, current);
                }

                return new PackagePlanNode(target, operation, true, null, PlanVersionSource.Selected);
            case CatalogOperation.Upgrade:
            case CatalogOperation.RepairWithNewerVersion:
                if (installed is null || string.IsNullOrWhiteSpace(current))
                {
                    throw StateChanged(target, current);
                }

                if (!PackageVersion.IsNewer(target.Version, current))
                {
                    throw new PackageCenterException(PackageIssue.Downgrade, target.DisplayName) { Planned = target.Version, Found = current };
                }

                return new PackagePlanNode(target, operation, true, current, PlanVersionSource.Selected);
            case CatalogOperation.RepairSameVersion:
                if (installed is null || string.IsNullOrWhiteSpace(current))
                {
                    throw StateChanged(target, current);
                }

                if (!SameVersion(target.Version, current))
                {
                    throw PackageVersion.Compare(target.Version, current) < 0
                        ? new PackageCenterException(PackageIssue.Downgrade, target.DisplayName) { Planned = target.Version, Found = current }
                        : StateChanged(target, current);
                }

                return new PackagePlanNode(target, operation, true, current, PlanVersionSource.Selected);
            default:
                throw new ArgumentOutOfRangeException(nameof(operation));
        }
    }

    /// <summary>
    /// The one catalog entry that satisfies a queued dependency: same id, the channel DSM named (if it named one), the version DSM named (if it
    /// named one). No match, several matches (two feeds, two channels, two versions, or one address with two checksums), an entry that needs
    /// a DSM wizard and an already installed package all refuse; nothing is chosen by position, origin preference or name alone.
    /// </summary>
    public static PackagePlanNode DependencyNode(QueueEntry entry, IReadOnlyList<PackageUpdate> catalog, PackageInfo? installed)
    {
        var byId = catalog.Where(c => c.PackageId.Equals(entry.Package, StringComparison.OrdinalIgnoreCase)).ToList();
        if (byId.Count == 0)
        {
            throw new PackageCenterException(PackageIssue.DependencyMissing, entry.Package);
        }

        var fitting = byId
            .Where(c => (entry.Beta is null || c.IsBeta == entry.Beta) && (entry.Version is null || SameVersion(c.Version, entry.Version)))
            .ToList();
        if (fitting.Count == 0)
        {
            throw new PackageCenterException(PackageIssue.DependencyVersionMissing, entry.Package) { Planned = entry.Version, PlannedBeta = entry.Beta };
        }

        if (fitting.Count > 1)
        {
            throw new PackageCenterException(PackageIssue.DependencyAmbiguous, entry.Package);
        }

        var chosen = fitting[0];
        if (chosen.Requirements.RequiresInteractiveInstaller)
        {
            throw new PackageCenterException(PackageIssue.DependencyRequiresDsm, chosen.DisplayName);
        }

        if (installed is not null)
        {
            // DSM would have to change an installed package; the queue does not say how (no measured operation), so nothing is guessed.
            throw installed.Version is { } current && PackageVersion.Compare(chosen.Version, current) < 0
                ? new PackageCenterException(PackageIssue.Downgrade, chosen.DisplayName) { Planned = chosen.Version, Found = current }
                : new PackageCenterException(PackageIssue.DependencyInstalled, chosen.DisplayName) { Planned = chosen.Version, Found = installed.Version };
        }

        return new PackagePlanNode(chosen, CatalogOperation.Install, false, null, entry.Version is null ? PlanVersionSource.OnlyCatalogEntry : PlanVersionSource.NamedByDsm);
    }

    /// <summary>When the catalog is read again for dependencies, the approved target must still be offered exactly as approved.</summary>
    public static void CheckTargetStillOffered(PackageUpdate target, IReadOnlyList<PackageUpdate> catalog)
    {
        var sameKey = catalog.Where(c => c.Key == target.Key).ToList();
        if (sameKey.Count == 0 || sameKey.Any(c => c.IdentityKey != target.IdentityKey))
        {
            throw new PackageCenterException(PackageIssue.SourceChanged, target.DisplayName) { Planned = target.Version };
        }

        if (sameKey.Any(c => c.Requirements.RequiresInteractiveInstaller))
        {
            throw new PackageCenterException(PackageIssue.RequiresDsmWizard, target.PackageId);
        }
    }

    private static PackageCenterException StateChanged(PackageUpdate target, string? installedVersion) =>
        new(PackageIssue.TargetStateChanged, target.DisplayName) { Planned = target.Version, Found = installedVersion };
}

/// <summary>
/// Process-wide record of the packages being staged on each NAS by this program: DSM names a staged download only by
/// package id (<c>@SYNOPKG_DOWNLOAD_&lt;id&gt;</c>), so two operations of this program must never stage the same id on one NAS at the same time,
/// whatever window or service started them. Another program or DSM client is not covered (no measured ownership on the NAS).
/// </summary>
internal sealed class PackageStagingRegistry
{
    public static readonly PackageStagingRegistry Shared = new();

    private readonly HashSet<string> _active = new(StringComparer.Ordinal);

    /// <summary>Reserves every id at once, or none: returns null and the first busy id when one is already reserved.</summary>
    public IDisposable? TryReserve(DsmEndpoint endpoint, IEnumerable<string> packageIds, out string? busyId)
    {
        var keys = packageIds.Select(id => endpoint.TrustStoreKey + "|" + id.ToLowerInvariant()).Distinct(StringComparer.Ordinal).ToList();
        lock (_active)
        {
            var busy = keys.FirstOrDefault(_active.Contains);
            if (busy is not null)
            {
                busyId = busy[(busy.IndexOf('|', StringComparison.Ordinal) + 1)..];
                return null;
            }

            foreach (var key in keys)
            {
                _active.Add(key);
            }
        }

        busyId = null;
        return new Reservation(this, keys);
    }

    internal bool IsReserved(DsmEndpoint endpoint, string packageId)
    {
        lock (_active)
        {
            return _active.Contains(endpoint.TrustStoreKey + "|" + packageId.ToLowerInvariant());
        }
    }

    private void Release(IReadOnlyList<string> keys)
    {
        lock (_active)
        {
            foreach (var key in keys)
            {
                _active.Remove(key);
            }
        }
    }

    private sealed class Reservation(PackageStagingRegistry owner, IReadOnlyList<string> keys) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                owner.Release(keys);
            }
        }
    }
}
