using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;

namespace DsmAccess.Core.Packages;

/// <summary>Reasons a Package Center operation is refused locally; the UI turns them into localized sentences.</summary>
public enum PackageIssue
{
    ExtraOperationsRequired,
    DependencyMissing,
    DependencyRequiresDsm,
    EulaRequired,
    DownloadFailed,
    InstallTimeout,
    InvalidSpk,
    RequiresDsmWizard,
    /// <summary>The uninstall questions the package is expected to ask could not be read (absent, malformed or an unknown shape).</summary>
    WizardUnreadable,
    WizardCustomRender,
    /// <summary>An input control or structure of the uninstall questions that this program does not support (subject: its type or name).</summary>
    WizardUnsupported,
    /// <summary>The questions contradict themselves (an option key used twice, answers that do not belong to the questions).</summary>
    WizardInconsistent,
    /// <summary>The answers do not cover every question (a single-choice group without exactly one chosen option).</summary>
    WizardIncomplete,
    InvalidSource,
    Unsafe,

    // Installation plans bound to exact identities. Each issue has its own Strings.PkgIssue arm.

    /// <summary>DSM's installation queue has a shape this program does not read (subject: the field). Nothing was installed.</summary>
    QueueUnreadable,

    /// <summary>DSM's queue asks for an operation other than installing a package (subject: the package; <see cref="PackageCenterException.Found"/>: the operation).</summary>
    QueueUnsupportedOperation,

    /// <summary>DSM queued the selected package with another version or channel than the one approved.</summary>
    QueueMismatch,

    /// <summary>A package appears more than once in DSM's queue (a dependency cycle or a contradiction).</summary>
    DependencyCycle,

    /// <summary>More than one catalog entry (feed, channel, version) fits a dependency; the program does not choose one.</summary>
    DependencyAmbiguous,

    /// <summary>DSM requires a version or channel of a dependency that the catalog does not offer (<see cref="PackageCenterException.Planned"/>).</summary>
    DependencyVersionMissing,

    /// <summary>DSM's plan includes a package that is already installed (it would have to be updated or repaired first).</summary>
    DependencyInstalled,

    /// <summary>The plan would install an older version than the installed one (or the same version as an update).</summary>
    Downgrade,

    /// <summary>The installed state on the NAS is not the one the operation was prepared for (installed, removed or changed meanwhile).</summary>
    TargetStateChanged,

    /// <summary>The catalog no longer offers the approved entry exactly as approved (address, checksum or size changed, or it is gone).</summary>
    SourceChanged,

    /// <summary>A package source could not be read while dependencies were resolved, so the candidates are not known completely.</summary>
    CatalogIncomplete,

    /// <summary>The package DSM prepared is not the approved one (other id or version, or no version); nothing was installed or deleted.</summary>
    DownloadMismatch,

    /// <summary>Another operation of this program is installing, updating or repairing the same package on this NAS.</summary>
    PackageBusy,

    /// <summary>The operation needs other packages, which must be shown and approved first (a call without that approval is refused).</summary>
    DependenciesNeedReview,

    // Explicit package authenticity policy.

    /// <summary>
    /// DSM did not report the version of an uploaded package (subject: its name), so a consent to skip the signature check could not name what
    /// it covers; that consent is refused (the file can still be installed with the check requested).
    /// </summary>
    SignatureWaiverUnidentified,
}

/// <summary>A refusal that needs a decision in DSM itself (licence, wizard, extra operations) or a locally detected problem.</summary>
public sealed class PackageCenterException : Exception
{
    public PackageCenterException(PackageIssue issue, string? subject = null)
        : base($"{issue}{(subject is null ? string.Empty : ": " + subject)}")
    {
        Issue = issue;
        Subject = subject;
    }

    public PackageIssue Issue { get; }

    /// <summary>Package name the message should mention, when relevant.</summary>
    public string? Subject { get; }

    /// <summary>
    /// The version the plan names: the approved or required version (<see cref="PackageIssue.DownloadMismatch"/>,
    /// <see cref="PackageIssue.QueueMismatch"/>, <see cref="PackageIssue.DependencyVersionMissing"/>, <see cref="PackageIssue.Downgrade"/>,
    /// <see cref="PackageIssue.DependencyInstalled"/>, <see cref="PackageIssue.TargetStateChanged"/>).
    /// </summary>
    public string? Planned { get; init; }

    /// <summary>
    /// What DSM reported instead: the installed version, the version DSM queued or prepared, or the unsupported queue operation.
    /// Text from the NAS, for display only.
    /// </summary>
    public string? Found { get; init; }

    /// <summary>The channel the plan or DSM's queue names (true = beta), when the refusal is about a channel.</summary>
    public bool? PlannedBeta { get; init; }
}

public enum PackageState { Unknown, Running, Stopped, Unsupported, NeedsRepair, Other }

public enum PackageOrigin { Synology, Community }

/// <summary>What the connected NAS lets this account do in Package Center (computed from SYNO.API.Info only).</summary>
public sealed record PackageCenterCapabilities(
    bool CanListInstalled,
    bool CanBrowseCatalog,
    bool CanInstallFromCatalog,
    bool CanInstallManual,
    bool CanInstallUpdates,
    bool CanRepair,
    bool CanControl,
    bool CanUninstall,
    bool CanManageSources,
    bool CanManageSettings = false);

/// <summary>An installed package (SYNO.Core.Package list).</summary>
public sealed record PackageInfo(
    string Id,
    string? Name,
    string? Version,
    string? Status,
    bool Startable,
    bool CtlUninstall,
    bool HasUninstallPages,
    string DsmApps,
    string? Summary,
    string? Maintainer,
    string? UpdatedAt,
    bool IsBeta,
    string? InstallType,
    IReadOnlyList<string> WebInterfaces,
    string? InstalledPath,
    string? UninstallPagesRaw,
    bool AutoUpdate = false,
    bool AutoUpdateImportant = false,
    bool UninstallPagesUnknown = false)
{
    private static readonly string[] RepairWords = ["repair", "repairing", "broken", "error", "corrupt", "corrupted"];
    private static readonly string[] RepairPrefixes = ["repair_", "broken_", "error_", "corrupt_"];

    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Id : Name;

    public PackageState State
    {
        get
        {
            var s = Status?.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(s))
            {
                return PackageState.Unknown;
            }

            if (s is "running" or "start" or "started")
            {
                return PackageState.Running;
            }

            if (s is "stop" or "stopped" or "stopping")
            {
                return PackageState.Stopped;
            }

            if (s == "version_limit")
            {
                return PackageState.Unsupported;
            }

            return RepairWords.Contains(s) || RepairPrefixes.Any(p => s.StartsWith(p, StringComparison.Ordinal)) ? PackageState.NeedsRepair : PackageState.Other;
        }
    }

    public bool IsRunning => State == PackageState.Running;
    public bool RequiresAttention => State == PackageState.NeedsRepair;
    public bool IsUnsupported => State == PackageState.Unsupported;
    public bool NeedsAttention => RequiresAttention || IsUnsupported;

    /// <summary>
    /// DSM did not give a readable <c>is_uninstall_pages</c> flag (absent or not a boolean). Such a package is not known to be free of
    /// uninstall questions, so <see cref="PackageService.PrepareUninstallAsync"/> reads them before an uninstall.
    /// </summary>
    public bool MayAskUninstallQuestions => HasUninstallPages || UninstallPagesUnknown;

    /// <summary>
    /// The per-package automatic-update flags (<c>autoupdate</c>, <c>autoupdate_important</c>) that DSM reported with a value that cannot be read.
    /// Absent (or JSON null) keeps the macOS meaning "no automatic update"; present but unreadable must never become that, because the per-package
    /// lists are rewritten whole from these flags. Empty when both are readable or absent.
    /// </summary>
    public IReadOnlyList<string> UnreadableAutoUpdateFields { get; init; } = [];

    /// <summary>This package's per-package automatic-update choice as DSM reported it.</summary>
    public AutoUpdateChoice AutoUpdateChoice => AutoUpdate ? AutoUpdateChoice.Latest : AutoUpdateImportant ? AutoUpdateChoice.Important : AutoUpdateChoice.None;

    /// <summary>"System", "Volume N", "/volume" or null.</summary>
    public string? InstalledVolume
    {
        get
        {
            if (InstalledPath is not { } path || !path.StartsWith('/'))
            {
                return null;
            }

            var first = path.Split('/', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
            if (!first.StartsWith("volume", StringComparison.Ordinal))
            {
                return "System";
            }

            var number = first["volume".Length..];
            return number.Length == 0 ? "/volume" : "Volume " + number;
        }
    }

    internal static PackageInfo? Parse(JsonElement p)
    {
        if (Jx.NonBlank(Flex.String(p, "id")) is not { } id)
        {
            return null;
        }

        var add = Jx.Object(p, "additional") ?? default;
        var installed = add.ValueKind == JsonValueKind.Object ? Jx.Object(add, "installed_info") : null;
        var urls = add.ValueKind == JsonValueKind.Object ? Jx.Strings(add, "url").Where(u => u.Length > 0).ToList() : [];
        return new PackageInfo(
            id,
            Flex.String(p, "name"),
            Flex.String(p, "version"),
            Flex.String(add, "status"),
            Flex.Bool(add, "startable") == true,
            Flex.Bool(add, "ctl_uninstall") == true,
            Flex.Bool(add, "is_uninstall_pages") == true,
            Flex.String(add, "dsm_apps") ?? string.Empty,
            Flex.String(add, "description"),
            Jx.NonBlank(Flex.String(add, "maintainer") ?? Flex.String(add, "distributor")),
            Flex.String(add, "updated_at"),
            Flex.Bool(add, "beta") == true,
            Flex.String(add, "install_type"),
            urls,
            installed is { } i ? Flex.String(i, "path") : null,
            Flex.String(add, "uninstall_pages"),
            Flex.Bool(add, "autoupdate") == true,
            Flex.Bool(add, "autoupdate_important") == true,
            Flex.Bool(add, "is_uninstall_pages") is null)
        {
            UnreadableAutoUpdateFields = new[] { "autoupdate", "autoupdate_important" }
                .Where(f => add.ValueKind == JsonValueKind.Object && Jx.Prop(add, f) is { ValueKind: not JsonValueKind.Null } && Flex.Bool(add, f) is null)
                .ToList(),
        };
    }
}

/// <summary>Raw requirements of a catalog entry; passed back to DSM untouched during the environment check.</summary>
public sealed record PackageRequirements(
    JsonNode? DependencyServers,
    JsonNode? DependencyPackages,
    JsonNode? Conflicting,
    JsonNode? Breaking,
    JsonNode? Replacement,
    string InstallType,
    JsonNode? InstallOnColdStorage,
    bool HasLicenseAgreement,
    bool HasCustomInstallPages)
{
    public static readonly PackageRequirements None = new(null, null, null, null, null, string.Empty, null, false, false);

    public bool RequiresInteractiveInstaller => HasLicenseAgreement || HasCustomInstallPages;
}

/// <summary>A verified entry of the package catalog: only https links, a 32-hex md5 and a positive size survive.</summary>
public sealed record PackageUpdate(
    string PackageId,
    string Version,
    Uri DownloadUrl,
    string Checksum,
    long FileSize,
    bool IsBeta,
    int PackageType,
    PackageOrigin Origin,
    string DisplayNameRaw,
    string? Summary,
    string? Maintainer,
    IReadOnlyList<string> Categories,
    string? Changelog,
    PackageRequirements Requirements)
{
    public string DisplayName => string.IsNullOrWhiteSpace(DisplayNameRaw) ? PackageId : DisplayNameRaw.Trim();

    /// <summary>Composite key: the same package can come from Synology and a source, stable and beta.</summary>
    public string Key => string.Join('|', PackageId.ToLowerInvariant(), Version, IsBeta ? "true" : "false", PackageType, Origin, DownloadUrl.AbsoluteUri);

    /// <summary>
    /// The exact identity of this entry: <see cref="Key"/> plus the integrity values sent to DSM (checksum and size). Two entries with
    /// the same key but other integrity values are different packages.
    /// </summary>
    public string IdentityKey => string.Join('|', Key, Checksum, FileSize.ToString(System.Globalization.CultureInfo.InvariantCulture));

    internal static PackageUpdate? Parse(JsonElement p)
    {
        var origin = Flex.String(p, "source")?.Trim().ToLowerInvariant() switch
        {
            "syno" => PackageOrigin.Synology,
            "others" => PackageOrigin.Community,
            _ => (PackageOrigin?)null,
        };
        var id = Flex.String(p, "id")?.Trim();
        var version = Flex.String(p, "version")?.Trim();
        var link = Flex.String(p, "link")?.Trim();
        var md5 = Flex.String(p, "md5")?.Trim();
        var size = Flex.Long(p, "size");

        // `type` and `beta` are sent back in the installation request. Absent: DSM's own default (type 0 and the stable channel, as the macOS
        // client reads a third-party entry). Present but unreadable, fractional or outside int: the entry is not offered, instead of being sent
        // as another type or channel (an unchecked cast wrapped 2^32 + 1 into type 1; "x" became 0).
        var type = Present(p, "type") ? Flex.NonNegativeInt(p, "type") : 0;
        var beta = Present(p, "beta") ? Flex.Bool(p, "beta") : false;
        if (origin is null || string.IsNullOrEmpty(id) || string.IsNullOrEmpty(version) || link is null || md5 is null || size is not > 0
            || type is not { } packageType || beta is not { } isBeta
            || !IsValidChecksum(md5) || !Uri.TryCreate(link, UriKind.Absolute, out var url)
            || !url.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) || string.IsNullOrEmpty(url.Host))
        {
            return null;
        }

        var requirements = new PackageRequirements(
            Jx.Clone(Jx.Prop(p, "depsers")),
            Jx.Clone(Jx.Prop(p, "deppkgs")),
            Jx.Clone(Jx.Prop(p, "conflictpkgs")),
            Jx.Clone(Jx.Prop(p, "breakpkgs")),
            Jx.Clone(Jx.Prop(p, "replacepkgs")),
            Flex.String(p, "install_type") ?? string.Empty,
            Jx.Clone(Jx.Prop(p, "install_on_cold_storage")),
            Jx.HasContent(Jx.Prop(p, "licence")),
            Jx.HasContent(Jx.Prop(p, "install_pages")));
        return new PackageUpdate(
            id, version, url, md5.ToLowerInvariant(), size.Value, isBeta, packageType, origin.Value,
            Flex.String(p, "dname") ?? string.Empty, Jx.NonBlank(Flex.String(p, "desc")),
            Jx.NonBlank(Flex.String(p, "maintainer") ?? Flex.String(p, "distributor")),
            Jx.Strings(p, "category"), Jx.NonBlank(Flex.String(p, "changelog")), requirements);
    }

    public static bool IsValidChecksum(string value) => value.Length == 32 && value.All(Uri.IsHexDigit);

    private static bool Present(JsonElement p, string name) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
}

public sealed record PackageCategory(string Id, string Name);

/// <summary>The merged catalog; <see cref="CommunityFailure"/> is set when a package source failed but the Synology list is intact.</summary>
public sealed record PackageCatalog(IReadOnlyList<PackageUpdate> Entries, IReadOnlyList<PackageCategory> Categories, string? CommunityFailure)
{
    public static readonly PackageCatalog Empty = new([], [], null);
}

/// <summary>A third-party package feed (SYNO.Core.Package.Feed).</summary>
public sealed record PackageSource(string Name, string Feed);

/// <summary>
/// What a catalog operation does to its package. It is fixed per step when the plan is made
/// (<see cref="PackagePlanNode.Action"/>), not chosen again when the plan runs.
/// </summary>
public enum CatalogOperation { Install, Upgrade, RepairWithNewerVersion, RepairSameVersion }

public sealed record PackageOperationProgress(string TaskId, int StatusChecks, bool IsFinished, string? PackageName, int Step, int StepCount);

/// <summary>Version ordering used to decide whether a catalog entry is an update.</summary>
public static class PackageVersion
{
    private readonly record struct Token(bool IsNumber, string Text);

    private static IReadOnlyList<Token> Tokenize(string version)
    {
        var tokens = new List<Token>();
        var i = 0;
        while (i < version.Length)
        {
            var c = version[i];
            if (c is >= '0' and <= '9')
            {
                var start = i;
                while (i < version.Length && version[i] is >= '0' and <= '9')
                {
                    i++;
                }

                tokens.Add(new Token(true, version[start..i]));
            }
            else if (char.IsAsciiLetter(c))
            {
                var start = i;
                while (i < version.Length && char.IsAsciiLetter(version[i]))
                {
                    i++;
                }

                tokens.Add(new Token(false, version[start..i].ToLowerInvariant()));
            }
            else
            {
                i++;
            }
        }

        return tokens;
    }

    private static int Rank(string word) => word switch
    {
        "alpha" or "a" => -4,
        "beta" or "b" or "preview" or "pre" => -3,
        "rc" => -2,
        _ => 1,
    };

    private static string StripZeros(string digits)
    {
        var stripped = digits.TrimStart('0');
        return stripped.Length == 0 ? "0" : stripped;
    }

    private static int CompareNumbers(string a, string b)
    {
        a = StripZeros(a);
        b = StripZeros(b);
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : Math.Sign(string.CompareOrdinal(a, b));
    }

    public static int Compare(string left, string right)
    {
        var a = Tokenize(left);
        var b = Tokenize(right);
        var common = Math.Min(a.Count, b.Count);
        for (var i = 0; i < common; i++)
        {
            int result;
            if (a[i].IsNumber && b[i].IsNumber)
            {
                result = CompareNumbers(a[i].Text, b[i].Text);
            }
            else if (!a[i].IsNumber && !b[i].IsNumber)
            {
                var rankA = Rank(a[i].Text);
                var rankB = Rank(b[i].Text);
                result = rankA != rankB ? rankA.CompareTo(rankB) : Math.Sign(string.CompareOrdinal(a[i].Text, b[i].Text));
            }
            else if (a[i].IsNumber)
            {
                result = Rank(b[i].Text) < 0 ? 1 : -1;
            }
            else
            {
                result = Rank(a[i].Text) < 0 ? -1 : 1;
            }

            if (result != 0)
            {
                return result;
            }
        }

        if (a.Count == b.Count)
        {
            return 0;
        }

        var longerIsLeft = a.Count > b.Count;
        foreach (var token in longerIsLeft ? a.Skip(common) : b.Skip(common))
        {
            int side;
            if (token.IsNumber)
            {
                if (StripZeros(token.Text) == "0")
                {
                    continue;
                }

                side = 1;
            }
            else
            {
                side = Rank(token.Text) < 0 ? -1 : 1;
            }

            return longerIsLeft ? side : -side;
        }

        return 0;
    }

    public static bool IsNewer(string candidate, string installed) => Compare(candidate, installed) > 0;
}

// ---------------------------------------------------------------- uninstall wizard

public enum WizardFieldKind { SingleChoice, MultipleChoice }

/// <summary>What DSM's default markers say about a single-choice group. Labels are never consulted.</summary>
public enum WizardDefaultState
{
    /// <summary>Not a single-choice group: every option is an independent check box.</summary>
    NotApplicable,

    /// <summary>Exactly one option is marked default with a JSON <c>true</c> and no other marker is unreadable: it is preselected.</summary>
    Single,

    /// <summary>No option is marked default: nothing is preselected and the user must choose.</summary>
    Missing,

    /// <summary>Several options are marked default, or a marker is not a JSON boolean: nothing is preselected and the user must choose.</summary>
    Ambiguous,
}

/// <param name="Key">Identity of the option in <c>extra_values</c>; non-empty, exactly as DSM sent it, unique in the whole wizard.</param>
/// <param name="Label">What the user sees (HTML stripped); never used to decide anything. Without a readable text of its own, the only option of a
/// question takes the question's text, else its step's title; otherwise it is the key (<paramref name="LabelIsKey"/>).</param>
/// <param name="IsDefault"><c>defaultValue</c> was the JSON boolean <c>true</c>.</param>
/// <param name="DefaultUnreadable"><c>defaultValue</c> was present but neither a boolean nor null: DSM meant a default that is not readable.</param>
/// <param name="LabelIsKey">DSM gave no readable text for the option and nothing around it could name it, so <paramref name="Label"/> is the key
/// (seen on DSM 7.4.1: a check box read "pkgwizard_remove_additional"); the UI says that the option has no description.</param>
public sealed record WizardOption(string Key, string Label, bool IsDefault, bool DefaultUnreadable = false, bool LabelIsKey = false);

public sealed record WizardField(string Id, WizardFieldKind Kind, string? Prompt, IReadOnlyList<WizardOption> Options)
{
    public WizardDefaultState DefaultState
    {
        get
        {
            if (Kind != WizardFieldKind.SingleChoice)
            {
                return WizardDefaultState.NotApplicable;
            }

            var marked = Options.Count(o => o.IsDefault);
            var unreadable = Options.Count(o => o.DefaultUnreadable);
            return marked == 1 && unreadable == 0 ? WizardDefaultState.Single : marked == 0 && unreadable == 0 ? WizardDefaultState.Missing : WizardDefaultState.Ambiguous;
        }
    }

    /// <summary>The option to preselect: the only one DSM marked, never a guess (the first option is not a default).</summary>
    public WizardOption? PreselectedOption => DefaultState == WizardDefaultState.Single ? Options.First(o => o.IsDefault) : null;

    /// <summary>A single-choice group that the user must answer explicitly because DSM named no single default.</summary>
    public bool NeedsExplicitChoice => Kind == WizardFieldKind.SingleChoice && DefaultState != WizardDefaultState.Single;
}

public sealed record WizardStep(int Id, string? Title, IReadOnlyList<string> Explanations, IReadOnlyList<WizardField> Fields);

/// <summary>
/// The questions DSM asks before uninstalling a package (singleselect and multiselect groups plus explanation paragraphs).
/// The answers are a map of option key to boolean. An instance exists only when every expected
/// question was read and validated; anything unreadable or unsupported makes <see cref="Decode"/> throw instead (fail closed).
/// </summary>
public sealed class PackageUninstallWizard
{
    private static readonly string[] PageKeys = ["step_title", "items"];
    private static readonly string[] ItemKeys = ["desc", "type", "subitems"];
    private static readonly string[] OptionKeys = ["key", "desc", "defaultValue"];
    private static readonly JsonDocumentOptions ParseOptions = new() { AllowDuplicateProperties = false };
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    public PackageUninstallWizard(IReadOnlyList<WizardStep> steps)
    {
        Steps = steps;
    }

    public IReadOnlyList<WizardStep> Steps { get; }

    /// <summary>Every group of every step, in display order.</summary>
    public IEnumerable<WizardField> Fields => Steps.SelectMany(s => s.Fields);

    /// <summary>Single-choice groups the user must answer explicitly (no single DSM default).</summary>
    public IEnumerable<WizardField> FieldsNeedingChoice => Fields.Where(f => f.NeedsExplicitChoice);

    /// <summary>
    /// Every option key with DSM's suggested value: the check boxes' defaults, and for a single-choice group the one option DSM marked.
    /// A group without a single valid default is all false here and is NOT answered: use <see cref="UnansweredChoices"/> before sending.
    /// </summary>
    public Dictionary<string, bool> DefaultAnswers()
    {
        var answers = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var field in Fields)
        {
            foreach (var option in field.Options)
            {
                answers[option.Key] = field.Kind == WizardFieldKind.SingleChoice ? field.PreselectedOption == option : option.IsDefault;
            }
        }

        return answers;
    }

    /// <summary>Single-choice groups in which the answers do not mark exactly one option (a key missing from <paramref name="answers"/> counts as false).</summary>
    public IReadOnlyList<WizardField> UnansweredChoices(IReadOnlyDictionary<string, bool> answers) =>
        Fields.Where(f => f.Kind == WizardFieldKind.SingleChoice && f.Options.Count(o => answers.TryGetValue(o.Key, out var on) && on) != 1).ToList();

    /// <summary>
    /// Null when <paramref name="answers"/> is exactly one boolean per option of this wizard and every single-choice group has exactly one
    /// chosen option; otherwise the refusal to raise. Nothing is repaired or guessed.
    /// </summary>
    internal PackageCenterException? CheckAnswers(IReadOnlyDictionary<string, bool> answers)
    {
        var known = Fields.SelectMany(f => f.Options).Select(o => o.Key).ToHashSet(StringComparer.Ordinal);
        if (answers.Keys.FirstOrDefault(k => !known.Contains(k)) is { } stranger)
        {
            return new PackageCenterException(PackageIssue.WizardInconsistent, PackageUninstallWizard.Shorten(stranger));
        }

        if (known.Any(k => !answers.ContainsKey(k)))
        {
            return new PackageCenterException(PackageIssue.WizardIncomplete);
        }

        return UnansweredChoices(answers).FirstOrDefault() is { } open ? new PackageCenterException(PackageIssue.WizardIncomplete, open.Prompt) : null;
    }

    /// <summary>The answers in wizard order (a deterministic <c>extra_values</c> body), or the refusal of <see cref="CheckAnswers"/>.</summary>
    internal Dictionary<string, bool> OrderedAnswers(IReadOnlyDictionary<string, bool> answers)
    {
        if (CheckAnswers(answers) is { } refusal)
        {
            throw refusal;
        }

        var ordered = new Dictionary<string, bool>(StringComparer.Ordinal);
        foreach (var option in Fields.SelectMany(f => f.Options))
        {
            ordered[option.Key] = answers[option.Key];
        }

        return ordered;
    }

    /// <summary>
    /// Decodes <c>additional.uninstall_pages</c> (percent-encoded JSON) and validates it completely.
    /// Returns null only when the package genuinely asks nothing: a blank value, JSON <c>null</c> or an empty page list, and, when
    /// <paramref name="expected"/> is false, an absent value. Every other outcome that is not a fully understood wizard throws
    /// <see cref="PackageCenterException"/>, so a caller can never mistake an unreadable question for "no questions":
    /// <see cref="PackageIssue.WizardUnreadable"/> (bad escape or UTF-8, malformed JSON, duplicate JSON property, missing or mistyped
    /// container, option without a text key, a value that is absent although the package advertises pages),
    /// <see cref="PackageIssue.WizardCustomRender"/> (DSM's own code draws the page), <see cref="PackageIssue.WizardUnsupported"/>
    /// (an input control of another type, a list of options without a known control, a nested container of unknown meaning) and
    /// <see cref="PackageIssue.WizardInconsistent"/> (an option key used twice anywhere in the wizard).
    /// </summary>
    /// <param name="raw">The <c>uninstall_pages</c> string as DSM listed it.</param>
    /// <param name="expected">The package advertises uninstall pages (<c>is_uninstall_pages</c> true), so a missing value is itself unreadable.</param>
    public static PackageUninstallWizard? Decode(string? raw, bool expected = false)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return expected ? throw new PackageCenterException(PackageIssue.WizardUnreadable) : null;
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(PercentDecode(raw), ParseOptions);
        }
        catch (JsonException)
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind == JsonValueKind.Null)
            {
                return expected ? throw new PackageCenterException(PackageIssue.WizardUnreadable) : null;
            }

            if (root.ValueKind != JsonValueKind.Array || root.EnumerateArray().Any(p => p.ValueKind != JsonValueKind.Object))
            {
                throw new PackageCenterException(PackageIssue.WizardUnreadable);
            }

            if (root.GetArrayLength() == 0)
            {
                return null;
            }

            var steps = new List<WizardStep>();
            var keys = new HashSet<string>(StringComparer.Ordinal);
            var pageIndex = 0;
            foreach (var page in root.EnumerateArray())
            {
                steps.Add(DecodePage(page, pageIndex++, keys));
            }

            return steps.All(s => s.Fields.Count == 0 && s.Explanations.Count == 0) ? null : new PackageUninstallWizard(steps);
        }
    }

    private static WizardStep DecodePage(JsonElement page, int pageIndex, HashSet<string> keys)
    {
        RejectCustomRender(page);
        CheckProperties(page, PageKeys);
        RequireText(page, "step_title");
        if (!page.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array || items.EnumerateArray().Any(i => i.ValueKind != JsonValueKind.Object))
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }

        var stepTitle = DisplayableText(Flex.String(page, "step_title"));
        var explanations = new List<string>();
        var fields = new List<WizardField>();
        var itemIndex = 0;
        foreach (var item in items.EnumerateArray())
        {
            RejectCustomRender(item);
            CheckProperties(item, ItemKeys);
            RequireText(item, "desc");
            var prompt = DisplayableText(Flex.String(item, "desc"));
            var kind = ItemKind(item);

            // Without a type the item must be a plain paragraph, so options, a key or a default on it mark an input that is not understood;
            // a select has its identities in its options, so a key or a default on the item itself is not understood either.
            foreach (var marker in kind is null ? new[] { "subitems", "key", "defaultValue" } : new[] { "key", "defaultValue" })
            {
                if (item.TryGetProperty(marker, out var found) && found.ValueKind != JsonValueKind.Null)
                {
                    throw new PackageCenterException(PackageIssue.WizardUnsupported, marker);
                }
            }

            if (kind is null)
            {
                if (prompt is not null)
                {
                    explanations.Add(prompt);
                }
            }
            else
            {
                fields.Add(new WizardField($"{pageIndex}.{itemIndex}", kind.Value, prompt, DecodeOptions(item, keys, prompt ?? stepTitle)));
            }

            itemIndex++;
        }

        return new WizardStep(pageIndex, stepTitle, explanations, fields);
    }

    /// <summary>The control kind of an item; null for a paragraph. An item typed as anything else is an input control this program cannot offer.</summary>
    private static WizardFieldKind? ItemKind(JsonElement item)
    {
        if (!item.TryGetProperty("type", out var type) || type.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        if (type.ValueKind != JsonValueKind.String)
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }

        var name = type.GetString()!.Trim();
        return name switch
        {
            "" => null,
            "singleselect" => WizardFieldKind.SingleChoice,
            "multiselect" => WizardFieldKind.MultipleChoice,
            _ => throw new PackageCenterException(PackageIssue.WizardUnsupported, Shorten(name)),
        };
    }

    /// <param name="context">The question's text, else the step's title: the name of an only option that has no readable text of its own.</param>
    private static List<WizardOption> DecodeOptions(JsonElement item, HashSet<string> keys, string? context)
    {
        if (!item.TryGetProperty("subitems", out var subitems) || subitems.ValueKind != JsonValueKind.Array || subitems.GetArrayLength() == 0
            || subitems.EnumerateArray().Any(s => s.ValueKind != JsonValueKind.Object))
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }

        var options = new List<WizardOption>();
        foreach (var sub in subitems.EnumerateArray())
        {
            RejectCustomRender(sub);
            CheckProperties(sub, OptionKeys);
            RequireText(sub, "desc");
            if (!sub.TryGetProperty("key", out var keyValue) || keyValue.ValueKind != JsonValueKind.String)
            {
                throw new PackageCenterException(PackageIssue.WizardUnreadable);
            }

            // The key is the option's identity in extra_values: it is sent exactly as DSM wrote it, so it is never trimmed or repaired.
            var key = keyValue.GetString()!;
            if (key.Length == 0 || key != key.Trim() || key.Any(char.IsControl))
            {
                throw new PackageCenterException(PackageIssue.WizardUnreadable);
            }

            if (!keys.Add(key))
            {
                throw new PackageCenterException(PackageIssue.WizardInconsistent, Shorten(key));
            }

            var isDefault = false;
            var unreadable = false;
            if (sub.TryGetProperty("defaultValue", out var marker))
            {
                switch (marker.ValueKind)
                {
                    case JsonValueKind.True:
                        isDefault = true;
                        break;
                    case JsonValueKind.False or JsonValueKind.Null:
                        break;
                    default:
                        unreadable = true;
                        break;
                }
            }

            // A text that is only the key again is no description either.
            var description = DisplayableText(Flex.String(sub, "desc"));
            description = string.Equals(description, key, StringComparison.Ordinal) ? null : description;
            options.Add(new WizardOption(key, description ?? key, isDefault, unreadable, LabelIsKey: description is null));
        }

        // The only option of a question, without a text of its own, is named by the question or the step (what DSM shows next to it).
        if (options is [{ LabelIsKey: true } only] && context is not null)
        {
            options[0] = only with { Label = context, LabelIsKey = false };
        }

        // Two options that read the same to a screen reader user are told apart by their key.
        var repeated = options.GroupBy(o => o.Label, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return repeated.Count == 0 ? options : options.Select(o => repeated.Contains(o.Label) ? o with { Label = $"{o.Label} ({o.Key})" } : o).ToList();
    }

    /// <summary>A page, item or option drawn by DSM's own script (any property named <c>custom_render*</c>) cannot be reproduced.</summary>
    private static void RejectCustomRender(JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Name.StartsWith("custom_render", StringComparison.OrdinalIgnoreCase))
            {
                throw new PackageCenterException(PackageIssue.WizardCustomRender);
            }
        }
    }

    /// <summary>
    /// Known properties are read by the caller. Another spelling of a known name, or an unknown property that holds an object or an
    /// array (it could hold input fields), is not understood and refuses the wizard; unknown scalars are presentation metadata.
    /// </summary>
    private static void CheckProperties(JsonElement element, string[] known)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (known.Contains(property.Name, StringComparer.Ordinal))
            {
                continue;
            }

            if (known.Contains(property.Name, StringComparer.OrdinalIgnoreCase) || property.Value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
            {
                throw new PackageCenterException(PackageIssue.WizardUnsupported, Shorten(property.Name));
            }
        }
    }

    /// <summary>A text property must be a scalar (or absent/null); an object or array there is a structure that is not understood.</summary>
    private static void RequireText(JsonElement element, string name)
    {
        if (element.TryGetProperty(name, out var value) && value.ValueKind is JsonValueKind.Array or JsonValueKind.Object)
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }
    }

    /// <summary>Strict percent-decoding: every '%' needs two hex digits and the bytes must be valid UTF-8 (no replacement characters).</summary>
    private static string PercentDecode(string raw)
    {
        try
        {
            var bytes = new List<byte>(raw.Length);
            var run = new StringBuilder();
            void Flush()
            {
                if (run.Length > 0)
                {
                    bytes.AddRange(StrictUtf8.GetBytes(run.ToString()));
                    run.Clear();
                }
            }

            for (var i = 0; i < raw.Length; i++)
            {
                if (raw[i] != '%')
                {
                    run.Append(raw[i]);
                    continue;
                }

                if (i + 2 >= raw.Length || !Uri.IsHexDigit(raw[i + 1]) || !Uri.IsHexDigit(raw[i + 2]))
                {
                    throw new PackageCenterException(PackageIssue.WizardUnreadable);
                }

                Flush();
                bytes.Add((byte)((Uri.FromHex(raw[i + 1]) << 4) | Uri.FromHex(raw[i + 2])));
                i += 2;
            }

            Flush();
            return StrictUtf8.GetString(bytes.ToArray());
        }
        catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
        {
            throw new PackageCenterException(PackageIssue.WizardUnreadable);
        }
    }

    /// <summary>A short, single-line form of a name that DSM sent, for a message.</summary>
    internal static string Shorten(string text)
    {
        var clean = new string(text.Select(c => char.IsControl(c) ? '?' : c).ToArray());
        return clean.Length <= 40 ? clean : clean[..40] + "…";
    }

    /// <summary>Trims, drops DSM translation keys ("pkgmgr:xyz") and strips HTML tags; null when nothing is left.</summary>
    public static string? DisplayableText(string? text)
    {
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return null;
        }

        if (!trimmed.Contains(' ') && trimmed.Contains(':') && !trimmed.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        var stripped = System.Text.RegularExpressions.Regex.Replace(trimmed, "<[^>]+>", string.Empty).Trim();
        return stripped.Length == 0 ? null : stripped;
    }
}

// ---------------------------------------------------------------- settings

public enum AutoUpdateMode { Off, Important, Latest, Custom }

/// <summary>Per-package automatic update choice (None, important versions, latest versions).</summary>
public enum AutoUpdateChoice { None, Important, Latest }

/// <summary>Package ids set to "latest versions" and "important versions" in package-by-package mode.</summary>
public sealed record PackageAutoUpdateSelection(IReadOnlyList<string> Latest, IReadOnlyList<string> Important);

/// <summary>Package Center settings (SYNO.Core.Package.Setting). Trust level and default volume are deliberately never read or written.</summary>
public sealed record PackageSettings(bool EnableAutoUpdate, bool AutoUpdateAll, bool AutoUpdateImportant, bool NotifyDsm, bool NotifyEmail, bool BetaChannel)
{
    public AutoUpdateMode Mode =>
        !EnableAutoUpdate ? AutoUpdateMode.Off : AutoUpdateAll ? AutoUpdateMode.Latest : AutoUpdateImportant ? AutoUpdateMode.Important : AutoUpdateMode.Custom;

    public PackageSettings WithMode(AutoUpdateMode mode) => mode switch
    {
        AutoUpdateMode.Off => this with { EnableAutoUpdate = false },
        AutoUpdateMode.Important => this with { EnableAutoUpdate = true, AutoUpdateAll = false, AutoUpdateImportant = true },
        AutoUpdateMode.Latest => this with { EnableAutoUpdate = true, AutoUpdateAll = true, AutoUpdateImportant = true },
        _ => this with { EnableAutoUpdate = true, AutoUpdateAll = false, AutoUpdateImportant = false },
    };

    internal static PackageSettings Parse(JsonElement data)
    {
        bool Required(string name) => Flex.Bool(data, name) ?? throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, $"Missing '{name}'.");
        bool beta;
        if (Jx.Prop(data, "update_channel") is { } channel)
        {
            beta = channel.ValueKind switch
            {
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                // The channel is written back on every save: only the two measured words are read; any other text fails decoding
                // instead of becoming "stable".
                JsonValueKind.String when string.Equals(channel.GetString(), "beta", StringComparison.OrdinalIgnoreCase) => true,
                JsonValueKind.String when string.Equals(channel.GetString(), "stable", StringComparison.OrdinalIgnoreCase) => false,
                _ => throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, "Malformed 'update_channel'."),
            };
        }
        else
        {
            throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, "Missing 'update_channel'.");
        }

        return new PackageSettings(
            Required("enable_autoupdate"), Required("autoupdateall"), Required("autoupdateimportant"), Required("enable_dsm"), Required("enable_email"), beta);
    }
}
