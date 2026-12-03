using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;

namespace DsmAccess.Core.Administration;

/// <summary>
/// The NAS as <c>SYNO.DSM.Info getinfo</c> reports it (measured: <c>model</c>, <c>serial</c> and <c>version_string</c> are required fields,
/// <c>uptime</c> is optional). Before and after a DSM update the same model and serial mean the same NAS; the version
/// text is compared exactly.
/// </summary>
public sealed record NasUpgradeIdentity(string Model, string Serial, string Version, long? UptimeSeconds = null)
{
    public bool IsSameNas(NasUpgradeIdentity other) =>
        string.Equals(Model, other.Model, StringComparison.Ordinal) && string.Equals(Serial, other.Serial, StringComparison.Ordinal);

    public bool HasVersion(string? version) => version is not null && string.Equals(Version, version.Trim(), StringComparison.Ordinal);

    /// <summary>A missing model, serial or version is not an identity: the update is refused rather than checked against "—".</summary>
    internal static NasUpgradeIdentity From(NasInfo info)
    {
        var model = info.Model.Trim();
        var serial = info.Serial.Trim();
        var version = info.VersionString.Trim();
        if (model.Length == 0 || serial.Length == 0 || version.Length == 0)
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.IdentityUnreadable, "SYNO.DSM.Info did not report the model, serial number and version.");
        }

        return new NasUpgradeIdentity(model, serial, version, UsableUptime(info.UptimeSeconds));
    }

    /// <summary>
    /// An uptime is evidence only while it is a real duration: negative values and values beyond <see cref="FileStation.Flex.MaxUnixSeconds"/>
    /// (about 8,000 years, the bound used for every DSM time value) are unknown, so the restart rule never computes with an impossible or
    /// overflowing duration (<c>TimeSpan.FromSeconds(long.MaxValue)</c> throws).
    /// </summary>
    internal static long? UsableUptime(long? seconds) => seconds is >= 0 and <= FileStation.Flex.MaxUnixSeconds ? seconds : null;
}

public enum UpgradeSourceKind
{
    /// <summary>A .pat file this program uploaded.</summary>
    File,

    /// <summary>An update the NAS downloaded from Synology at this program's request.</summary>
    Online,
}

/// <summary>What this program staged on the NAS. Only a service call that staged it creates one (no caller can claim a source).</summary>
public sealed record UpgradeSource
{
    private UpgradeSource(DsmEndpoint endpoint, UpgradeSourceKind kind, string? filePath, long? fileSize, string? offeredVersion)
    {
        Endpoint = endpoint;
        Kind = kind;
        FilePath = filePath;
        FileSize = fileSize;
        OfferedVersion = offeredVersion;
    }

    /// <summary>The connection the update was staged through.</summary>
    public DsmEndpoint Endpoint { get; }

    public UpgradeSourceKind Kind { get; }

    /// <summary>Full local path of the uploaded file (<see cref="UpgradeSourceKind.File"/>).</summary>
    public string? FilePath { get; }

    public string? FileName => FilePath is null ? null : Path.GetFileName(FilePath);

    /// <summary>Size in bytes of the uploaded file when it was sent.</summary>
    public long? FileSize { get; }

    /// <summary>The version text DSM's online check offered (<see cref="UpgradeSourceKind.Online"/>); its format is not measured.</summary>
    public string? OfferedVersion { get; }

    internal static UpgradeSource ForFile(DsmEndpoint endpoint, string fullPath, long size) => new(endpoint, UpgradeSourceKind.File, fullPath, size, null);

    internal static UpgradeSource ForOnline(DsmEndpoint endpoint, string? version) =>
        new(endpoint, UpgradeSourceKind.Online, null, null, string.IsNullOrWhiteSpace(version) ? null : version.Trim());
}

/// <summary>Why a DSM update cannot go on. Every value has its own Polish/English text.</summary>
public enum DsmUpgradeIssue
{
    /// <summary>DSM's pre-check answer is not fully understood: the user is sent to DSM; there is no bypass.</summary>
    PreCheckNotUnderstood,

    /// <summary><c>SYNO.DSM.Info</c> did not report model, serial number and version.</summary>
    IdentityUnreadable,

    /// <summary>The online offer names exactly the installed version.</summary>
    AlreadyInstalled,

    /// <summary>Right before the start the NAS reported another model, serial number or version than when the update was checked.</summary>
    NasChanged,

    /// <summary>Right before the start DSM's pre-check answered differently than what the user confirmed.</summary>
    PreCheckChanged,

    /// <summary>The checks right before the start could not be read (network, session): nothing was sent.</summary>
    PreflightUnreadable,

    /// <summary>This checked update was already used for a start attempt; a start is never sent twice, also not after a timeout.</summary>
    StartAlreadyAttempted,

    /// <summary>The checked update belongs to another NAS connection.</summary>
    WrongNas,

    /// <summary>The NAS reported that its online download failed.</summary>
    DownloadFailed,

    /// <summary>The online download reported no progress for <see cref="DsmUpgradeDownloadPolicy.NoProgressLimit"/>; following stopped.</summary>
    DownloadStalled,

    /// <summary>Following the online download stopped after <see cref="DsmUpgradeDownloadPolicy.Deadline"/>.</summary>
    DownloadDeadline,
}

/// <summary>A DSM update refused or stopped by this program, before or without any installation request.</summary>
public sealed class DsmUpgradeException(DsmUpgradeIssue issue, string message, Exception? inner = null) : Exception(message, inner)
{
    public DsmUpgradeIssue Issue { get; } = issue;

    /// <summary>The pre-check answer involved (not understood, or changed).</summary>
    public UpgradePreCheck? PreCheck { get; init; }

    /// <summary>The staged update the refusal is about, when it was staged (a later <see cref="AdministrationService.RecheckAsync"/> may read it again).</summary>
    public UpgradeSource? Staged { get; init; }

    /// <summary>The identity the check expected (<see cref="DsmUpgradeIssue.NasChanged"/>).</summary>
    public NasUpgradeIdentity? Expected { get; init; }

    /// <summary>The identity the NAS reported (<see cref="DsmUpgradeIssue.NasChanged"/>).</summary>
    public NasUpgradeIdentity? Found { get; init; }
}

/// <summary>
/// A staged DSM update whose pre-check was fully understood, bound to the NAS it was checked on. Created only
/// by <see cref="AdministrationService"/> after it staged the update; the only way to the installation request is
/// <see cref="Approve"/> -> <see cref="DsmUpgradeApproval"/> -> <see cref="AdministrationService.StartUpgradeAsync(DsmUpgradeApproval, CancellationToken)"/>,
/// which checks the NAS and the pre-check again and sends the start at most once per plan.
/// </summary>
public sealed class DsmUpgradePlan
{
    private int _startAttempted;

    internal DsmUpgradePlan(DsmEndpoint endpoint, NasUpgradeIdentity before, UpgradeSource source, UpgradePreCheck preCheck)
    {
        if (!preCheck.IsUnderstood)
        {
            throw new ArgumentException("A plan needs an understood pre-check.", nameof(preCheck));
        }

        Endpoint = endpoint;
        Before = before;
        Source = source;
        PreCheck = preCheck;
    }

    /// <summary>The connection the update was staged and checked through; a start is refused through any other.</summary>
    public DsmEndpoint Endpoint { get; }

    /// <summary>Model, serial number and installed version when the update was checked.</summary>
    public NasUpgradeIdentity Before { get; }

    public UpgradeSource Source { get; }

    /// <summary>DSM's pre-check, understood.</summary>
    public UpgradePreCheck PreCheck { get; }

    /// <summary>
    /// The version the NAS must report after the restart for the update to count as verified: only DSM's own online offer names one (its
    /// format is not measured, so it is compared exactly). Null for a .pat file: no measured DSM answer says which version a file contains,
    /// so the result of a file update can be reported but not verified.
    /// </summary>
    public string? ExpectedVersion => Source.Kind == UpgradeSourceKind.Online ? Source.OfferedVersion : null;

    /// <summary>True once a start was attempted with this plan (whatever its outcome).</summary>
    public bool StartAttempted => Volatile.Read(ref _startAttempted) != 0;

    public DsmUpgradeApproval Approve() => new(this);

    internal bool TryBeginStart() => Interlocked.Exchange(ref _startAttempted, 1) == 0;
}

/// <summary>The user's confirmation of one <see cref="DsmUpgradePlan"/>; the only argument of the installation request.</summary>
public sealed class DsmUpgradeApproval
{
    internal DsmUpgradeApproval(DsmUpgradePlan plan) => Plan = plan;

    public DsmUpgradePlan Plan { get; }
}

/// <summary>Limits for following the NAS's online download of an update. Chosen values, not measured DSM contracts.</summary>
public sealed record DsmUpgradeDownloadPolicy
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Following stops when the measured percentage did not change for this long (not applied while no percentage is reported).</summary>
    public TimeSpan NoProgressLimit { get; init; } = TimeSpan.FromMinutes(15);

    /// <summary>Following stops after this long in any case.</summary>
    public TimeSpan Deadline { get; init; } = TimeSpan.FromHours(3);

    /// <summary>Consecutive network failures of the status read tolerated before following stops with that failure.</summary>
    public int TolerableStatusFailures { get; init; } = 3;

    public static DsmUpgradeDownloadPolicy Default { get; } = new();
}

/// <summary>
/// Where a started DSM update stands, as far as this program has evidence. Only <see cref="Verified"/> is a
/// confirmed success; <see cref="Reachable"/> (the NAS answers again) is never one.
/// </summary>
public enum DsmUpgradeState
{
    /// <summary>The checks before the start and the start request are running.</summary>
    Starting,

    /// <summary>The start was accepted (or its answer was lost) and the NAS still answers: the installation is followed.</summary>
    Installing,

    /// <summary>The NAS stopped answering or has not finished booting: expected while it restarts, but also what a network failure looks like.</summary>
    Disconnected,

    /// <summary>After a disconnection the NAS answers again; the version is not checked yet. Not proof of a successful update.</summary>
    Reachable,

    /// <summary>The NAS answers, but the program could not confirm the expected version (see the reason); the user must check or sign in again.</summary>
    VerificationRequired,

    /// <summary>After the restart an authenticated read reported the same NAS with exactly the expected version.</summary>
    Verified,

    /// <summary>There is evidence that the expected update did not happen: the start was refused, or the restart kept the previous version.</summary>
    Failed,

    /// <summary>No evidence either way (see the reason). Nothing was sent again.</summary>
    OutcomeUnknown,
}

public enum DsmUpgradeReason
{
    None,

    /// <summary>The answer to the start request was lost (timeout, broken connection): the NAS may or may not be installing. Never resent.</summary>
    StartUnconfirmed,

    /// <summary>The installation reported its end (or its progress cannot be read) and the NAS has not restarted yet.</summary>
    WaitingForRestart,

    /// <summary>DSM refused or garbled the progress read; the update is followed through reachability and the version only.</summary>
    ProgressUnavailable,

    /// <summary>Disconnected after the installation was seen running or ending: the expected restart.</summary>
    RestartExpected,

    /// <summary>Disconnected before any sign of the installation: a restart or a network failure.</summary>
    ConnectionLost,

    /// <summary>The session ended (DSM ends sessions when it restarts; also exit or sign-out). The version is checked after the next sign-in.</summary>
    SessionEnded,

    /// <summary>The account is not allowed to read what the check needs (DSM 105).</summary>
    PermissionDenied,

    /// <summary>The version changed after the restart, but no measured answer said which version the .pat file contains.</summary>
    ExpectedVersionUnknown,

    /// <summary>The version changed after the restart, but it is not exactly the expected version text.</summary>
    VersionNotConfirmed,

    /// <summary>The version changed, but the program saw no restart (no disconnection, uptime not shorter than the time since the start).</summary>
    RestartNotObserved,

    /// <summary>DSM refused the start with an error code, or the checks right before the start refused it: nothing was installed.</summary>
    NotStarted,

    /// <summary>After an observed restart the NAS reports the version it had before.</summary>
    VersionUnchanged,

    /// <summary>The NAS did not answer until following stopped.</summary>
    Unreachable,

    /// <summary>DSM still reported the installation running when following stopped.</summary>
    InstallationNotFinished,

    /// <summary>The NAS kept answering with the previous version and did not restart within the wait.</summary>
    NoRestartObserved,

    /// <summary>The NAS answered again after its restart, but its version could not be read until following stopped.</summary>
    VersionNotReadable,

    /// <summary>After the restart the address answers as another NAS (model or serial number differ).</summary>
    OtherNas,

    /// <summary>The user stopped following; the installation on the NAS is not affected.</summary>
    TrackingStopped,

    /// <summary>The program failed while following.</summary>
    InternalError,

    /// <summary>
    /// The NAS presented a certificate that was not accepted (the user rejected it, or no exception can cover it), so the
    /// program cannot read anything from it; not "the NAS does not answer". DSM may have generated a new certificate during the update. The
    /// version is checked after the next sign-in, where the new certificate can be verified.
    /// </summary>
    CertificateChanged,
}

/// <summary>What the reachability probe of a DSM update found (<see cref="AdministrationService.ProbeBootAsync"/>).</summary>
public enum BootProbeOutcome
{
    /// <summary>The NAS answered and reports that DSM finished booting (not yet proof of anything else).</summary>
    Booted,

    /// <summary>No answer, or DSM is still booting.</summary>
    NotBooted,

    /// <summary>The NAS presented a certificate that was not accepted.</summary>
    CertificateRejected,
}

/// <summary>The result of one reachability probe; <see cref="Error"/> carries the refused certificate's verdict.</summary>
public sealed record BootProbe(BootProbeOutcome Outcome, DsmException? Error = null)
{
    public static BootProbe Booted { get; } = new(BootProbeOutcome.Booted);

    public static BootProbe NotBooted { get; } = new(BootProbeOutcome.NotBooted);

    public static BootProbe CertificateRejected(DsmException error) => new(BootProbeOutcome.CertificateRejected, error ?? throw new ArgumentNullException(nameof(error)));
}

/// <summary>Immutable view of a started DSM update at one moment.</summary>
public sealed record DsmUpgradeSnapshot
{
    public required DsmUpgradeState State { get; init; }
    public DsmUpgradeReason Reason { get; init; }
    public required NasUpgradeIdentity Before { get; init; }
    public required UpgradeSource Source { get; init; }
    public string? ExpectedVersion { get; init; }

    /// <summary>What the last authenticated read of <c>SYNO.DSM.Info</c> reported after the start.</summary>
    public NasUpgradeIdentity? Found { get; init; }

    /// <summary>Last percentage DSM reported for the installation.</summary>
    public int? Percent { get; init; }

    /// <summary>Last status word DSM reported for the installation, as it came (not interpreted).</summary>
    public string? DsmStatus { get; init; }

    /// <summary>True when DSM answered the start request with success.</summary>
    public bool StartConfirmed { get; init; }

    /// <summary>True when the start request may have reached the NAS but its answer was lost (timeout, broken connection); it was not resent.</summary>
    public bool StartAnswerLost { get; init; }

    /// <summary>
    /// True once the reachability probe found the NAS not answering or not booted after the start, <see cref="DsmUpgradeTrackingPolicy.RestartProbeFailures"/>
    /// times in a row. Weak evidence on its own: a break of the client's network looks the same, so it decides only while DSM reports no uptime
    /// (<see cref="RestartEvidence"/>).
    /// </summary>
    public bool RestartObserved { get; init; }

    /// <summary>
    /// What the last uptime DSM reported says: true when the NAS booted after the start (uptime plus a margin shorter than the time since the
    /// start), false when it has been running since before the start, null when DSM reported no uptime.
    /// </summary>
    public bool? BootedAfterStart { get; init; }

    /// <summary>The restart counts as seen: the uptime decides when DSM reports one; otherwise the probe's observation.</summary>
    public bool RestartEvidence => BootedAfterStart ?? RestartObserved;

    /// <summary>True once DSM reported the installation finished.</summary>
    public bool InstallReportedFinished { get; init; }

    /// <summary>True once DSM refused or garbled the progress read.</summary>
    public bool ProgressUnavailable { get; init; }

    /// <summary>Why the checks right before the start refused it (<see cref="DsmUpgradeReason.NotStarted"/> without a DSM code).</summary>
    public DsmUpgradeIssue? StartRefusal { get; init; }

    /// <summary>The error behind the reason, when there is one (start refusal, lost start answer, failure of the program).</summary>
    public Exception? Error { get; init; }

    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>When the NAS last answered an authenticated read.</summary>
    public DateTimeOffset? LastAnswerAt { get; init; }

    public DateTimeOffset? EndedAt { get; init; }

    /// <summary>True while a run (start and following, a new check, the check after a sign-in) is going on.</summary>
    public bool Running { get; init; }

    public bool IsActive => Running;

    /// <summary>True when the result can be checked again by reading only (never by starting again).</summary>
    public bool CanCheckAgain => !Running && State is DsmUpgradeState.VerificationRequired or DsmUpgradeState.OutcomeUnknown
        || (!Running && State == DsmUpgradeState.Failed && Reason == DsmUpgradeReason.VersionUnchanged);

    /// <summary>True when the outcome is not known (a later start of another update asks first).</summary>
    public bool IsUncertain => !Running && State is DsmUpgradeState.VerificationRequired or DsmUpgradeState.OutcomeUnknown;
}

/// <summary>
/// Limits for following a started DSM update. Chosen values, not measured DSM contracts: the 5 s progress interval and the
/// 15 s reachability probe are the macOS cadence; DSM announces 10 to 20 minutes for an update.
/// </summary>
public sealed record DsmUpgradeTrackingPolicy
{
    /// <summary>Authenticated progress read while the NAS answers.</summary>
    public TimeSpan ProgressInterval { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Unauthenticated reachability probe (<c>/webman/pingpong.cgi</c>) while the NAS does not answer or is booting.</summary>
    public TimeSpan ProbeInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The probe interval doubles after every <see cref="ProbeBackoffAfter"/> unanswered probes, up to this value.</summary>
    public TimeSpan MaxProbeInterval { get; init; } = TimeSpan.FromSeconds(60);

    public int ProbeBackoffAfter { get; init; } = 8;

    /// <summary>Authenticated version read once the NAS is booted (DSM accepts requests minutes after <c>boot_done</c>).</summary>
    public TimeSpan VerifyInterval { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>How long the NAS may keep answering, without restarting, after the installation reported its end or its progress became unreadable.</summary>
    public TimeSpan RestartWait { get; init; } = TimeSpan.FromMinutes(20);

    /// <summary>Total budget of following after the start.</summary>
    public TimeSpan Deadline { get; init; } = TimeSpan.FromMinutes(60);

    /// <summary>Budget of a new check (button "Sprawdź wynik aktualizacji" / "Check the update result", or the check after a sign-in).</summary>
    public TimeSpan CheckDeadline { get; init; } = TimeSpan.FromMinutes(30);

    /// <summary>Margin for the uptime evidence: a restart after the start is assumed when uptime + this margin is shorter than the time since the start.</summary>
    public TimeSpan RestartUptimeMargin { get; init; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Unanswered probes in a row before the probe counts as having seen the restart (used only while DSM reports no uptime): a single failed
    /// probe is more often a short break of the network than a restart, which takes minutes.
    /// </summary>
    public int RestartProbeFailures { get; init; } = 2;

    public static DsmUpgradeTrackingPolicy Default { get; } = new();

    internal TimeSpan ProbeDelay(int unansweredProbes)
    {
        var doublings = Math.Min(unansweredProbes / Math.Max(1, ProbeBackoffAfter), 10);
        var delay = TimeSpan.FromTicks(ProbeInterval.Ticks * (1L << doublings));
        return delay > MaxProbeInterval ? MaxProbeInterval : delay;
    }
}
