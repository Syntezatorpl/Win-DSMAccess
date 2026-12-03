using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Administration;

/// <summary>
/// One started DSM update and everything the program learned about it. It keeps the expected identity (model,
/// serial number, version before, the source and the expected version) through the disconnection, the end of the session that the restart
/// causes and a new sign-in; each run (the start with its following, a new check, the check after a sign-in) uses the session of its time.
/// A run never sends the start again: only the first run of a tracker sends it, through the approval. Thread-safe; <see cref="Snapshot"/> is
/// the single source of truth for every view.
/// </summary>
public sealed class DsmUpgradeTracker
{
    private readonly object _lock = new();
    private readonly DsmUpgradeTrackingPolicy _policy;
    private readonly TimeProvider _time;
    private DsmUpgradeSnapshot _snapshot;
    private CancellationTokenSource? _stop;
    private Task? _run;

    internal DsmUpgradeTracker(DsmUpgradePlan plan, NasConnectionTarget target, DsmUpgradeTrackingPolicy policy, TimeProvider time)
    {
        Plan = plan;
        Target = target;
        _policy = policy;
        _time = time;
        _snapshot = new DsmUpgradeSnapshot
        {
            State = DsmUpgradeState.Starting,
            Before = plan.Before,
            Source = plan.Source,
            ExpectedVersion = plan.ExpectedVersion,
            StartedAt = time.GetUtcNow(),
        };
    }

    public DsmUpgradePlan Plan { get; }

    /// <summary>The connection target (profile) the update was started through; a new session of the same target continues it.</summary>
    public NasConnectionTarget Target { get; }

    public DsmUpgradeSnapshot Snapshot
    {
        get
        {
            lock (_lock)
            {
                return _snapshot;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_lock)
            {
                return _run is not null;
            }
        }
    }

    /// <summary>Raised on the thread of the change whenever the snapshot changes (state, progress, evidence).</summary>
    public event EventHandler<DsmUpgradeSnapshot>? Changed;

    /// <summary>Raised on the thread of the change when a run ended; the argument is its final snapshot.</summary>
    public event EventHandler<DsmUpgradeSnapshot>? Settled;

    /// <summary>Completes when the current run ended (at once when none runs).</summary>
    public Task WhenSettledAsync()
    {
        lock (_lock)
        {
            return _run ?? Task.CompletedTask;
        }
    }

    /// <summary>
    /// Stops following (the user's choice). Only waits and reads are interrupted: a start request in flight is not aborted (its answer decides
    /// whether the installation runs), and the installation on the NAS cannot be cancelled from this program at all. False when nothing runs.
    /// </summary>
    public bool StopTracking()
    {
        CancellationTokenSource? stop;
        lock (_lock)
        {
            stop = _run is null ? null : _stop;
        }

        if (stop is null)
        {
            return false;
        }

        try
        {
            stop.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run ended at the same moment; its outcome stands.
        }

        return true;
    }

    /// <summary>Starts a run unless one is running. <paramref name="approval"/> is given only for the first run (it sends the start).</summary>
    internal bool TryLaunch(AdministrationService service, DsmUpgradeApproval? approval, CancellationToken sessionEnd, Action<DsmUpgradeSnapshot>? onSettled)
    {
        CancellationTokenSource stop;
        TaskCompletionSource settled;
        lock (_lock)
        {
            if (_run is not null)
            {
                return false;
            }

            stop = new CancellationTokenSource();
            settled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _stop = stop;
            _run = settled.Task;
            _snapshot = _snapshot with { Running = true, EndedAt = null };
        }

        RaiseChanged();
        // Off the caller's thread: a window or a lock of the caller must never carry the run.
        _ = Task.Run(() => RunAsync(service, approval, stop, sessionEnd, settled, onSettled));
        return true;
    }

    private async Task RunAsync(
        AdministrationService service, DsmUpgradeApproval? approval, CancellationTokenSource stop, CancellationToken sessionEnd,
        TaskCompletionSource settled, Action<DsmUpgradeSnapshot>? onSettled)
    {
        (DsmUpgradeState State, DsmUpgradeReason Reason, Exception? Error) final;
        try
        {
            final = await RunCoreAsync(service, approval, stop.Token, sessionEnd).ConfigureAwait(false);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) && sessionEnd.IsCancellationRequested)
        {
            final = (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.SessionEnded, null);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) && stop.IsCancellationRequested)
        {
            final = (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.TrackingStopped, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A defect of this program, not an answer of the NAS: nothing proves what happened.
            final = (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.InternalError, ex);
        }

        DsmUpgradeSnapshot ended;
        lock (_lock)
        {
            _snapshot = _snapshot with
            {
                State = final.State,
                Reason = final.Reason,
                Error = final.Error ?? _snapshot.Error,
                Running = false,
                EndedAt = _time.GetUtcNow(),
            };
            ended = _snapshot;
            _run = null;
            _stop = null;
        }

        stop.Dispose();
        try
        {
            RaiseChanged();
            onSettled?.Invoke(ended);
            Settled?.Invoke(this, ended);
        }
        finally
        {
            settled.TrySetResult();
        }
    }

    private async Task<(DsmUpgradeState, DsmUpgradeReason, Exception?)> RunCoreAsync(
        AdministrationService service, DsmUpgradeApproval? approval, CancellationToken stop, CancellationToken sessionEnd)
    {
        if (approval is not null)
        {
            Update(s => s with { State = DsmUpgradeState.Starting, Reason = DsmUpgradeReason.None });
            try
            {
                // Only the end of the session aborts a start in flight; the user's "stop following" never does.
                await service.StartUpgradeAsync(approval, sessionEnd).ConfigureAwait(false);
                Update(s => s with { State = DsmUpgradeState.Installing, Reason = DsmUpgradeReason.None, StartConfirmed = true, LastAnswerAt = Now });
            }
            catch (DsmUpgradeException ex)
            {
                Update(s => s with { StartRefusal = ex.Issue });
                return (DsmUpgradeState.Failed, DsmUpgradeReason.NotStarted, ex);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                throw;
            }
            catch (Exception ex) when (DsmException.ProvesNotApplied(ex))
            {
                return (DsmUpgradeState.Failed, DsmUpgradeReason.NotStarted, ex);
            }
            catch (Exception ex) when (ex is DsmException or HttpRequestException or IOException)
            {
                // The answer was lost after the request may have reached the NAS: follow what happens, never send it again.
                Update(s => s with { State = DsmUpgradeState.Installing, Reason = DsmUpgradeReason.StartUnconfirmed, StartConfirmed = false, StartAnswerLost = true, Error = ex });
            }
        }

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stop, sessionEnd);
        return await FollowAsync(service, approval is null, linked.Token).ConfigureAwait(false);
    }

    private enum Mode
    {
        Progress,
        AwaitRestart,
    }

    private enum Fault
    {
        SessionEnded,
        PermissionDenied,
        NotAnswering,
        Refused,

        /// <summary>The NAS presented a certificate that was not accepted: it is there, but nothing can be read from it.</summary>
        CertificateRejected,
    }

    /// <summary>
    /// The end of a run for a certificate that was not accepted: every later read would be refused the same way (the
    /// session does not ask again about a certificate the user rejected), so following stops at once instead of reporting "not answering"
    /// until the deadline. The version is checked after the next sign-in, where the new certificate can be verified.
    /// </summary>
    private static (DsmUpgradeState, DsmUpgradeReason, Exception?) CertificateRefused(Exception? error) =>
        (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.CertificateChanged, error);

    /// <summary>
    /// The state machine. Evidence rules: a reachable NAS is never success; the version counts only from an
    /// authenticated read after a restart the program observed; an unchanged version is a failure only after such a restart.
    /// </summary>
    private async Task<(DsmUpgradeState, DsmUpgradeReason, Exception?)> FollowAsync(AdministrationService service, bool isCheck, CancellationToken token)
    {
        var runStarted = _time.GetTimestamp();
        var deadline = isCheck ? _policy.CheckDeadline : _policy.Deadline;
        var initial = Snapshot;
        var mode = isCheck || initial.InstallReportedFinished || initial.ProgressUnavailable ? Mode.AwaitRestart : Mode.Progress;
        long? waitingSince = mode == Mode.AwaitRestart && !isCheck ? runStarted : null;
        var unansweredProbes = 0;
        var progressSeen = initial.Percent is not null || initial.DsmStatus is not null || initial.InstallReportedFinished;

        // A new check starts with a read of the version: the user has just signed in or asked for it, so the NAS is expected to answer.
        var skipProbe = isCheck;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var current = Snapshot;
            if (_time.GetElapsedTime(runStarted) >= deadline)
            {
                return current.State switch
                {
                    DsmUpgradeState.Disconnected => (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.Unreachable, null),
                    DsmUpgradeState.Reachable => (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.VersionNotReadable, null),
                    _ when mode == Mode.Progress => (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.InstallationNotFinished, null),
                    _ when current.Found is null => (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.VersionNotReadable, null),
                    _ => (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.NoRestartObserved, null),
                };
            }

            if (waitingSince is { } since && !current.RestartEvidence && _time.GetElapsedTime(since) >= _policy.RestartWait)
            {
                return current.Found is { } found && !found.HasVersion(current.Before.Version)
                    ? (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.RestartNotObserved, null)
                    : (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.NoRestartObserved, null);
            }

            if (mode == Mode.Progress)
            {
                try
                {
                    var progress = await service.GetUpgradeProgressAsync(token).ConfigureAwait(false);
                    progressSeen = true;
                    Update(s => s with
                    {
                        State = DsmUpgradeState.Installing,
                        Reason = progress.IsFinished ? DsmUpgradeReason.WaitingForRestart : s.StartConfirmed ? DsmUpgradeReason.None : DsmUpgradeReason.StartUnconfirmed,
                        Percent = progress.Percentage ?? s.Percent,
                        DsmStatus = progress.DsmStatus ?? s.DsmStatus,
                        InstallReportedFinished = s.InstallReportedFinished || progress.IsFinished,
                        LastAnswerAt = Now,
                    });
                    if (progress.IsFinished)
                    {
                        mode = Mode.AwaitRestart;
                        waitingSince ??= _time.GetTimestamp();
                    }
                }
                catch (Exception ex) when (!DsmException.IsCancellation(ex))
                {
                    switch (Classify(ex))
                    {
                        case Fault.SessionEnded:
                            return (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.SessionEnded, null);
                        case Fault.CertificateRejected:
                            return CertificateRefused(ex);
                        case Fault.NotAnswering:
                            Update(s => s with
                            {
                                State = DsmUpgradeState.Disconnected,
                                Reason = progressSeen || s.RestartObserved ? DsmUpgradeReason.RestartExpected : DsmUpgradeReason.ConnectionLost,
                            });
                            break;
                        default:
                            Update(s => s with { State = DsmUpgradeState.Installing, Reason = DsmUpgradeReason.ProgressUnavailable, ProgressUnavailable = true });
                            break;
                    }

                    mode = Mode.AwaitRestart;
                    waitingSince ??= _time.GetTimestamp();
                }

                await DelayAsync(_policy.ProgressInterval, token).ConfigureAwait(false);
                continue;
            }

            if (!skipProbe)
            {
                var probe = await service.ProbeBootAsync(token).ConfigureAwait(false);
                if (probe.Outcome == BootProbeOutcome.CertificateRejected)
                {
                    return CertificateRefused(probe.Error);
                }

                if (probe.Outcome != BootProbeOutcome.Booted)
                {
                    unansweredProbes++;
                    Update(s => s with
                    {
                        State = DsmUpgradeState.Disconnected,
                        Reason = progressSeen || s.RestartObserved ? DsmUpgradeReason.RestartExpected : DsmUpgradeReason.ConnectionLost,
                        RestartObserved = s.RestartObserved || unansweredProbes >= _policy.RestartProbeFailures,
                    });
                    await DelayAsync(_policy.ProbeDelay(unansweredProbes), token).ConfigureAwait(false);
                    continue;
                }

                unansweredProbes = 0;
                if (current.State == DsmUpgradeState.Disconnected && Snapshot.RestartObserved)
                {
                    Update(s => s with { State = DsmUpgradeState.Reachable, Reason = DsmUpgradeReason.None });
                }
            }

            skipProbe = false;
            try
            {
                var found = await service.GetUpgradeIdentityAsync(token).ConfigureAwait(false);
                var booted = BootedAfterStart(found);
                Update(s => s with { Found = found, LastAnswerAt = Now, BootedAfterStart = booted });
                var evidence = Snapshot;
                if (!found.IsSameNas(evidence.Before))
                {
                    return (DsmUpgradeState.OutcomeUnknown, DsmUpgradeReason.OtherNas, null);
                }

                // A reported uptime decides; a failed probe alone may have been a break of the client's network (then the uptime shows no boot).
                if (evidence.RestartEvidence)
                {
                    if (found.HasVersion(evidence.Before.Version))
                    {
                        return (DsmUpgradeState.Failed, DsmUpgradeReason.VersionUnchanged, null);
                    }

                    return evidence.ExpectedVersion is null
                        ? (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.ExpectedVersionUnknown, null)
                        : found.HasVersion(evidence.ExpectedVersion)
                            ? (DsmUpgradeState.Verified, DsmUpgradeReason.None, null)
                            : (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.VersionNotConfirmed, null);
                }

                // The NAS answers and has not restarted: the installation may still run (a short network break), or the restart is still to come.
                if (!evidence.InstallReportedFinished && !evidence.ProgressUnavailable)
                {
                    // Back to the progress; the restart wait starts again when the installation reports its end.
                    mode = Mode.Progress;
                    waitingSince = null;
                    Update(s => s with { State = DsmUpgradeState.Installing, Reason = s.StartConfirmed ? DsmUpgradeReason.None : DsmUpgradeReason.StartUnconfirmed });
                }
                else
                {
                    waitingSince ??= _time.GetTimestamp();
                    Update(s => s with { State = DsmUpgradeState.Installing, Reason = DsmUpgradeReason.WaitingForRestart });
                }
            }
            catch (Exception ex) when (!DsmException.IsCancellation(ex))
            {
                switch (Classify(ex))
                {
                    case Fault.SessionEnded:
                        return (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.SessionEnded, null);
                    case Fault.CertificateRejected:
                        return CertificateRefused(ex);
                    case Fault.PermissionDenied:
                        return (DsmUpgradeState.VerificationRequired, DsmUpgradeReason.PermissionDenied, ex);
                    default:
                        // DSM accepts requests minutes after it reports boot_done: keep asking until the deadline.
                        if (Snapshot.State != DsmUpgradeState.Reachable)
                        {
                            Update(s => s with { State = s.RestartObserved ? DsmUpgradeState.Reachable : s.State });
                        }

                        waitingSince ??= _time.GetTimestamp();
                        break;
                }
            }

            await DelayAsync(_policy.VerifyInterval, token).ConfigureAwait(false);
        }
    }

    /// <summary>Uptime evidence: true when the NAS booted after the start (uptime plus a margin shorter than the time since the start), null without an uptime.</summary>
    private bool? BootedAfterStart(NasUpgradeIdentity found)
    {
        if (NasUpgradeIdentity.UsableUptime(found.UptimeSeconds) is not { } uptime)
        {
            return null;
        }

        var sinceStart = _time.GetUtcNow() - Snapshot.StartedAt;
        return TimeSpan.FromSeconds(uptime) + _policy.RestartUptimeMargin < sinceStart;
    }

    private static Fault Classify(Exception ex) => ex switch
    {
        DsmException { Kind: DsmErrorKind.SessionExpired } => Fault.SessionEnded,
        DsmException { Kind: DsmErrorKind.PermissionDenied } => Fault.PermissionDenied,
        DsmException { Kind: DsmErrorKind.UntrustedCertificate } => Fault.CertificateRejected,
        DsmException { Kind: DsmErrorKind.Network or DsmErrorKind.InvalidResponse or DsmErrorKind.Decoding or DsmErrorKind.RedirectRefused
            or DsmErrorKind.ResponseTooLarge } => Fault.NotAnswering,
        HttpRequestException or IOException => Fault.NotAnswering,
        _ => Fault.Refused,
    };

    private Task DelayAsync(TimeSpan delay, CancellationToken token) =>
        delay <= TimeSpan.Zero ? Task.CompletedTask : Task.Delay(delay, _time, token);

    private DateTimeOffset Now => _time.GetUtcNow();

    private void Update(Func<DsmUpgradeSnapshot, DsmUpgradeSnapshot> change)
    {
        bool changed;
        lock (_lock)
        {
            var next = change(_snapshot);
            changed = next != _snapshot;
            _snapshot = next;
        }

        if (changed)
        {
            RaiseChanged();
        }
    }

    private void RaiseChanged() => Changed?.Invoke(this, Snapshot);
}

public enum DsmUpgradeStartRefusal
{
    None,

    /// <summary>Another update of this NAS is being started or followed in this program: nothing is sent.</summary>
    Busy,

    /// <summary>The previous update of this NAS has an unknown or unverified outcome; the caller may start anyway after asking the user.</summary>
    PreviousUncertain,

    /// <summary>This checked update was already used for a start attempt.</summary>
    AlreadyAttempted,

    /// <summary>The checked update belongs to another NAS connection.</summary>
    WrongNas,

    /// <summary>The session is ending.</summary>
    SessionEnding,
}

public sealed record DsmUpgradeStartResult(DsmUpgradeTracker? Tracker, DsmUpgradeStartRefusal Refusal, DsmUpgradeTracker? Previous = null);

/// <summary>
/// The last DSM update of each NAS connection target in this program run. Process-wide because a DSM restart ends the session that
/// started the update: the expectation must outlive it so the version can be checked after the next sign-in. Memory only (nothing on disk):
/// after the program exits, the result must be checked in DSM. At most one update per target is being started or followed at a time.
/// </summary>
public sealed class DsmUpgradeFollowUps
{
    private readonly object _lock = new();
    private readonly Dictionary<NasConnectionTarget, DsmUpgradeTracker> _last = [];

    public static DsmUpgradeFollowUps Shared { get; } = new();

    public DsmUpgradeTracker? Find(NasConnectionTarget target)
    {
        lock (_lock)
        {
            return _last.GetValueOrDefault(target);
        }
    }

    /// <summary>
    /// True when the last update of <paramref name="target"/> waits for the check after a new sign-in: its session ended, or its certificate
    /// was not accepted, which the next sign-in lets the user verify.
    /// </summary>
    public bool AwaitsCheckAfterSignIn(NasConnectionTarget target) =>
        Find(target)?.Snapshot is
        {
            Running: false,
            State: DsmUpgradeState.VerificationRequired,
            Reason: DsmUpgradeReason.SessionEnded or DsmUpgradeReason.CertificateChanged,
        };

    internal DsmUpgradeStartRefusal TryAdd(DsmUpgradeTracker tracker, bool allowOverUncertain, out DsmUpgradeTracker? previous)
    {
        lock (_lock)
        {
            previous = _last.GetValueOrDefault(tracker.Target);
            if (previous is not null)
            {
                var snapshot = previous.Snapshot;
                if (snapshot.Running)
                {
                    return DsmUpgradeStartRefusal.Busy;
                }

                if (snapshot.IsUncertain && !allowOverUncertain)
                {
                    return DsmUpgradeStartRefusal.PreviousUncertain;
                }
            }

            _last[tracker.Target] = tracker;
            return DsmUpgradeStartRefusal.None;
        }
    }
}

/// <summary>
/// The DSM update of one signed-in session: runs belong to the session, not to the window that started them, so closing the panel or
/// the Administration window neither stops nor forgets them (like the File Station operations). The end of the session stops following (never the
/// installation on the NAS) and leaves the expectation in <see cref="DsmUpgradeFollowUps"/>; the next session of the same target continues
/// with <see cref="CheckAfterSignIn"/>. Not part of the File Station <c>OperationRegistry</c>: its operations end with their session, and the
/// update's verification needs the next one.
/// </summary>
public sealed class DsmUpgradeTracking : IDisposable
{
    private readonly object _lock = new();
    private readonly CancellationTokenSource _sessionEnd = new();
    private readonly List<Task> _runs = [];
    private readonly DsmTransport _transport;
    private bool _ending;

    public DsmUpgradeTracking(
        DsmTransport transport, NasConnectionTarget target, DsmUpgradeFollowUps? followUps = null, DsmUpgradeTrackingPolicy? policy = null,
        TimeProvider? time = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Target = target ?? throw new ArgumentNullException(nameof(target));
        FollowUps = followUps ?? DsmUpgradeFollowUps.Shared;
        Policy = policy ?? DsmUpgradeTrackingPolicy.Default;
        Time = time ?? TimeProvider.System;
        Service = new AdministrationService(transport) { Time = Time };
    }

    public AdministrationService Service { get; }

    public NasConnectionTarget Target { get; }

    public DsmUpgradeFollowUps FollowUps { get; }

    public DsmUpgradeTrackingPolicy Policy { get; }

    public TimeProvider Time { get; }

    /// <summary>The last update of this target in this program run (possibly started by an earlier session).</summary>
    public DsmUpgradeTracker? Current => FollowUps.Find(Target);

    /// <summary>True while a run of the current update is going on.</summary>
    public bool IsActive => Current?.IsRunning == true;

    /// <summary>Raised on the thread of the change when a run started by this session ended.</summary>
    public event EventHandler<DsmUpgradeSnapshot>? Settled;

    /// <summary>
    /// Starts the approved update and follows it. Refused, with nothing sent, while another update of this NAS is followed, when the plan was
    /// already used, for another connection, or while the session ends; with an uncertain previous update only when
    /// <paramref name="allowOverUncertain"/> (the caller asked the user first).
    /// </summary>
    public DsmUpgradeStartResult Start(DsmUpgradeApproval approval, bool allowOverUncertain = false)
    {
        ArgumentNullException.ThrowIfNull(approval);
        if (approval.Plan.Endpoint != _transport.Endpoint)
        {
            return new DsmUpgradeStartResult(null, DsmUpgradeStartRefusal.WrongNas);
        }

        if (approval.Plan.StartAttempted)
        {
            return new DsmUpgradeStartResult(null, DsmUpgradeStartRefusal.AlreadyAttempted);
        }

        lock (_lock)
        {
            if (_ending)
            {
                return new DsmUpgradeStartResult(null, DsmUpgradeStartRefusal.SessionEnding);
            }

            var tracker = new DsmUpgradeTracker(approval.Plan, Target, Policy, Time);
            var refusal = FollowUps.TryAdd(tracker, allowOverUncertain, out var previous);
            if (refusal != DsmUpgradeStartRefusal.None)
            {
                return new DsmUpgradeStartResult(null, refusal, previous);
            }

            Launch(tracker, approval);
            return new DsmUpgradeStartResult(tracker, DsmUpgradeStartRefusal.None, previous);
        }
    }

    /// <summary>Reads the result again (button "Sprawdź wynik aktualizacji" / "Check the update result"): never starts anything. False when there is nothing to check now.</summary>
    public bool CheckAgain()
    {
        lock (_lock)
        {
            return !_ending && Current is { } tracker && tracker.Snapshot.CanCheckAgain && Launch(tracker, null);
        }
    }

    /// <summary>
    /// After a new sign-in: when the last update of this target waits for the check after a sign-in (its session ended, as the restart ends it,
    /// or its certificate was not accepted), checks the version with this session. False when there is nothing to check.
    /// </summary>
    public bool CheckAfterSignIn()
    {
        lock (_lock)
        {
            return !_ending && FollowUps.AwaitsCheckAfterSignIn(Target) && Current is { } tracker && Launch(tracker, null);
        }
    }

    /// <summary>The user's "stop following"; the installation on the NAS goes on.</summary>
    public bool StopTracking() => Current?.StopTracking() == true;

    /// <summary>
    /// The end of the session (exit, sign-out, change of profile, expiry): runs stop following and record that the version is checked after
    /// the next sign-in; nothing is sent. Waits at most <paramref name="grace"/>.
    /// </summary>
    public async Task EndAsync(TimeSpan grace)
    {
        Task[] runs;
        lock (_lock)
        {
            _ending = true;
            runs = _runs.ToArray();
        }

        _sessionEnd.Cancel();
        try
        {
            await Task.WhenAll(runs).WaitAsync(grace, Time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A run that ignores the end keeps its last state; the session is over anyway.
        }
    }

    private bool Launch(DsmUpgradeTracker tracker, DsmUpgradeApproval? approval)
    {
        var launched = tracker.TryLaunch(Service, approval, _sessionEnd.Token, snapshot => Settled?.Invoke(this, snapshot));
        if (launched)
        {
            var run = tracker.WhenSettledAsync();
            _runs.RemoveAll(t => t.IsCompleted);
            _runs.Add(run);
        }

        return launched;
    }

    /// <summary>
    /// Ends the session's runs without waiting. The token source is cancelled but not disposed: a run that ends later may still link to its
    /// token, and a source without a timer holds nothing to release.
    /// </summary>
    public void Dispose()
    {
        lock (_lock)
        {
            _ending = true;
        }

        _sessionEnd.Cancel();
    }
}
