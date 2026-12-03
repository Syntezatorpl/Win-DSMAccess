using System.Globalization;
using System.Security.Cryptography;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;

namespace DsmAccess.Core.Containers;

public enum TerminalPhase { Idle, Opening, Running, Ended }

public enum TerminalError
{
    None,
    EnterRefused,
    CreateFailed,

    /// <summary>
    /// After "create" more than one new session appeared before ours could be told apart (the protocol carries no correlation): nothing
    /// was attached and nothing was deleted.
    /// </summary>
    AmbiguousSession,
    AnotherClientHoldsSession,
    AttachRefused,
    OpenTimeout,
    SendFailed,

    /// <summary>Too many frames were waiting to be written; the line was not sent.</summary>
    SendQueueFull,

    /// <summary>The connection to the terminal service ended (a transport failure, not an exit of the command).</summary>
    ConnectionLost,
    AddressRefused,

    /// <summary>The TLS certificate of the terminal host was refused (detail: host:port; reasons in <see cref="TerminalSnapshot.CertificateProblems"/>).</summary>
    CertificateRejected,

    /// <summary>The terminal host is not an approved route of the connection (detail: host).</summary>
    RouteRefused,
    Other,
}

/// <summary>Why a session ended; the user's own close, the command's exit and a remote end are kept apart.</summary>
public enum TerminalEnd
{
    None,

    /// <summary>The command ended (<c>close</c> 1501).</summary>
    Exited,

    /// <summary>The NAS ended the session otherwise: another close code, or the session left the list (exit or closed elsewhere).</summary>
    EndedRemotely,

    /// <summary>The user closed the session or the window.</summary>
    UserClosed,
    Failed,
}

/// <summary>What happened to the session on the NAS when an attempt ended.</summary>
public enum TerminalCleanupOutcome
{
    /// <summary>No session was requested (or the NAS refused to create it).</summary>
    NothingToDelete,

    /// <summary>"delete" was sent and a later list of the monitor no longer contained the session.</summary>
    Deleted,

    /// <summary>"delete" was sent, but no list without the session arrived in time: the result is unknown.</summary>
    DeleteUnconfirmed,

    /// <summary>"delete" could not be sent (the monitor connection was gone or refused the frame).</summary>
    DeleteNotSent,

    /// <summary>The session had already left the list (it ended on the NAS); nothing to delete.</summary>
    AlreadyGone,

    /// <summary>Another client holds the session (attach 1500/1504); it is not ours to delete.</summary>
    HeldByAnotherClient,

    /// <summary>A session may have been created for this attempt, but it was never identified unambiguously; nothing was deleted.</summary>
    NotIdentified,
}

public sealed record TerminalCleanup(TerminalCleanupOutcome Outcome, string? SessionId = null)
{
    /// <summary>True when a session may still exist on the NAS and the user should know.</summary>
    public bool NeedsAttention => Outcome is TerminalCleanupOutcome.DeleteUnconfirmed or TerminalCleanupOutcome.DeleteNotSent
        or TerminalCleanupOutcome.NotIdentified;
}

/// <summary>Immutable view of the session for the UI.</summary>
/// <remarks>The snapshot does not carry the history text (building it for every chunk would be too costly); readers use
/// <see cref="ContainerTerminalSession.ReadOutput"/> for incremental changes and <see cref="ContainerTerminalSession.OutputText"/> to copy.</remarks>
public sealed record TerminalSnapshot(TerminalPhase Phase, bool HasOutput, TerminalError Error, string? ErrorDetail, TerminalEnd End, bool CanSend)
{
    /// <summary>Reasons of a <see cref="TerminalError.CertificateRejected"/> failure.</summary>
    public CertificateProblems CertificateProblems { get; init; }

    /// <summary>
    /// The verdict of the refused handshake of a <see cref="TerminalError.CertificateRejected"/> failure: whether the certificate may
    /// be approved, and its fingerprint. The terminal has no prompt of its own; the window says where the certificate can be accepted.
    /// </summary>
    public CertificateRejection? RejectedCertificate { get; init; }

    /// <summary>False when the preparation (echo off, narrow width) was not confirmed by its marker in time.</summary>
    public bool PreparationConfirmed { get; init; } = true;

    /// <summary>True while the ended attempt is still deleting its session and closing its sockets.</summary>
    public bool CleanupPending { get; init; }

    /// <summary>Result of the last cleanup; null before an attempt ended or while it is still cleaning up.</summary>
    public TerminalCleanup? Cleanup { get; init; }
}

/// <summary>Localized labels of the history blocks ("You: ls" / "Terminal:" / "Control-C") and of the truncation markers.</summary>
public sealed record TerminalTexts(Func<string, string> Sent, string Received, string Interrupt)
{
    /// <summary>First line of the history once older lines were removed to bound memory.</summary>
    public string HistoryTrimmed { get; init; } = "[…]";

    /// <summary>Line added where an oversized message of the given size (bytes) was discarded.</summary>
    public Func<long, string> FrameDropped { get; init; } = bytes => $"[… {bytes} B …]";
}

/// <summary>Time limits of a terminal session.</summary>
public sealed record TerminalTimings
{
    public static readonly TerminalTimings Default = new();

    /// <summary>From open until the session is attached and prepared.</summary>
    public TimeSpan Opening { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Waiting for the preparation marker; afterwards the session runs with an unconfirmed preparation.</summary>
    public TimeSpan Preparation { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>
    /// After the create answer, the only new session must stay the only one this long before it is taken as ours, so a session another
    /// client created at the same moment shows up as an ambiguity instead of being attached. Not a protocol guarantee.
    /// </summary>
    public TimeSpan CorrelationSettle { get; init; } = TimeSpan.FromMilliseconds(750);

    /// <summary>Waiting for the list without a deleted session.</summary>
    public TimeSpan DeleteAcknowledgement { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Upper bound for closing both sockets after the delete step.</summary>
    public TimeSpan SocketShutdown { get; init; } = TimeSpan.FromSeconds(3);
}

/// <summary>
/// Drives one shell session in a container: a monitor socket creates the session, a terminal socket
/// attaches to it, the session is prepared with echo off and a narrow width, and the output is kept as plain text lines. Events are
/// raised on background threads; the UI marshals them.
/// <para>
/// Every open is an <c>Attempt</c> object; events, timers and send results of an earlier attempt are ignored, so nothing late can
/// change a reopened session. The protocol has no request id (the create answer is a bare bool, the list only ids and titles), so the
/// new session is taken as ours only when exactly one session appeared after "create", the create answer arrived and nothing else
/// appeared for <see cref="TerminalTimings.CorrelationSettle"/>; a second candidate fails the attempt without attaching or deleting
/// anything. Only an identified session is deleted, and not when another client holds it. An ended attempt cleans up once: delete,
/// wait for the list without it, then close both sockets, all bounded, with an explicit <see cref="TerminalCleanup"/>.
/// </para>
/// </summary>
public sealed class ContainerTerminalSession : IDisposable, IAsyncDisposable
{
    public const string DefaultCommand = "/bin/sh";

    /// <summary>Prefix of the per-open preparation marker ("dsmaccess-" + random hex).</summary>
    public const string ReadyMarkerPrefix = "dsmaccess-";

    private const int PreparationColumns = 80;
    private const int WorkingColumns = 12;
    private const int Rows = 24;

    private static readonly Task<TerminalCleanup> NoCleanup = Task.FromResult(new TerminalCleanup(TerminalCleanupOutcome.NothingToDelete));

    private readonly object _gate = new();
    private readonly Func<TerminalRole, string?, Action<TerminalEvent>, ITerminalSocket> _factory;
    private readonly string? _fallbackHost;
    private readonly TerminalTexts _texts;
    private readonly TerminalTimings _timings;
    private readonly TimeProvider _time;
    private readonly TerminalOutputBuffer _buffer;

    private TerminalPhase _phase = TerminalPhase.Idle;
    private TerminalError _error;
    private string? _errorDetail;
    private CertificateProblems _certificateProblems;
    private CertificateRejection? _rejectedCertificate;
    private TerminalEnd _end;
    private bool _preparationConfirmed = true;
    private bool _cleanupPending;
    private TerminalCleanup? _lastCleanup;
    private string _command = DefaultCommand;
    private bool _usesFallback;
    private bool _disposed;
    private int _generation;
    private Attempt? _attempt;
    private Task<TerminalCleanup> _cleanup = NoCleanup;

    public ContainerTerminalSession(
        DsmTransport transport,
        string containerName,
        TerminalTexts texts,
        TerminalTimings? timings = null,
        Func<TerminalRole, string?, Action<TerminalEvent>, ITerminalSocket>? socketFactory = null,
        TimeProvider? timeProvider = null,
        TerminalOutputLimits? outputLimits = null)
    {
        ContainerName = containerName;
        _texts = texts;
        _timings = timings ?? TerminalTimings.Default;
        _time = timeProvider ?? TimeProvider.System;
        _buffer = new TerminalOutputBuffer(outputLimits ?? TerminalOutputLimits.Default) { TrimMarker = texts.HistoryTrimmed };
        _fallbackHost = TerminalProtocol.QuickConnectHostWithoutLocalPrefix(transport.Endpoint.Host);
        _factory = socketFactory ?? ((role, host, onEvent) => new ContainerTerminalSocket(transport, containerName, role, host, onEvent));
    }

    public string ContainerName { get; }

    /// <summary>Raised after every visible change (phase, output, error, cleanup).</summary>
    public event Action<TerminalSnapshot>? Changed;

    public TerminalSnapshot Snapshot
    {
        get
        {
            lock (_gate)
            {
                return BuildSnapshot();
            }
        }
    }

    /// <summary>The preparation marker of the current attempt (tests), or null.</summary>
    internal string? CurrentReadyMarker
    {
        get
        {
            lock (_gate)
            {
                return _attempt?.Marker;
            }
        }
    }

    /// <summary>Length of the kept preparation output of the current attempt (test measurement of the memory bound), or -1.</summary>
    internal int PreparationTailLength
    {
        get
        {
            lock (_gate)
            {
                return _attempt?.PreparationTail.Length ?? -1;
            }
        }
    }

    /// <summary>
    /// The edits that bring a reader at <paramref name="since"/> up to the current history. Cheap when nothing changed; never
    /// larger than the retained history. A cursor of an earlier attempt or before a clear gets a reset.
    /// </summary>
    public TerminalOutputChanges ReadOutput(TerminalOutputCursor? since)
    {
        lock (_gate)
        {
            return _buffer.GetChanges(since);
        }
    }

    /// <summary>The whole history as text (LF line ends), for copying. Builds the full string: not for every update.</summary>
    public string OutputText
    {
        get
        {
            lock (_gate)
            {
                return _buffer.Text;
            }
        }
    }

    /// <summary>Characters held by the history right now (test measurement of the memory bound).</summary>
    internal long OutputLength
    {
        get
        {
            lock (_gate)
            {
                return _buffer.DocumentLength;
            }
        }
    }

    private TerminalSnapshot BuildSnapshot() =>
        new(_phase, !_buffer.IsEmpty, _error, _errorDetail, _end, _phase == TerminalPhase.Running && _attempt is { Attached: true })
        {
            CertificateProblems = _certificateProblems,
            RejectedCertificate = _rejectedCertificate,
            PreparationConfirmed = _preparationConfirmed,
            CleanupPending = _cleanupPending,
            Cleanup = _lastCleanup,
        };

    private void Raise(TerminalSnapshot? snapshot)
    {
        if (snapshot is not null)
        {
            Changed?.Invoke(snapshot);
        }
    }

    // ---------------------------------------------------------------- one open attempt

    private enum AttachState { None, Sent, Succeeded, HeldElsewhere, Refused }

    /// <summary>Everything that belongs to one open; replaced (not reset) by the next open, so late callbacks can be recognised.</summary>
    private sealed class Attempt(int generation, string marker)
    {
        public int Generation { get; } = generation;
        public string Marker { get; } = marker;
        public ITerminalSocket? Monitor;
        public ITerminalSocket? Terminal;
        public readonly HashSet<string> Baseline = new(StringComparer.Ordinal);
        public readonly HashSet<string> NewIds = new(StringComparer.Ordinal);
        public HashSet<string> Listed = new(StringComparer.Ordinal);
        public bool CreateSent;
        public bool CreateAcknowledged;
        public bool CreateRefused;

        /// <summary>More than one new session was seen before the session ran: whatever was taken as ours is not deleted.</summary>
        public bool Ambiguous;
        public string? Candidate;
        public bool Settling;
        public string? OwnedId;
        public AttachState Attach;
        public bool Attached;
        public bool Preparing;
        /// <summary>The last marker-length-minus-one characters of preparation output: enough to find a marker split across chunks.</summary>
        public string PreparationTail = string.Empty;
        public bool MonitorLost;
        public string? PendingDeleteId;
        public TaskCompletionSource<bool>? DeleteAck;
        public readonly List<ITimer> Timers = [];
        public readonly List<Task> Sends = [];

        public void StopTimers()
        {
            foreach (var timer in Timers)
            {
                timer.Dispose();
            }

            Timers.Clear();
        }
    }

    private bool IsCurrent(Attempt attempt) => ReferenceEquals(attempt, _attempt) && !_disposed;

    // ---------------------------------------------------------------- opening

    /// <summary>
    /// Opens a session running <paramref name="command"/>; only from idle or ended. Waits for the cleanup of the previous attempt first,
    /// so a reopened session never overlaps the old one on the NAS.
    /// </summary>
    public async Task OpenAsync(string? command = null)
    {
        Task<TerminalCleanup> previous;
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            previous = _cleanup;
        }

        await previous.ConfigureAwait(false);

        TerminalSnapshot snapshot;
        lock (_gate)
        {
            if (_disposed || _attempt is not null || !ReferenceEquals(previous, _cleanup) || _phase is TerminalPhase.Opening or TerminalPhase.Running)
            {
                return;
            }

            if (command is not null)
            {
                _command = string.IsNullOrWhiteSpace(command) ? DefaultCommand : command.Trim();
            }

            ResetState();
            _phase = TerminalPhase.Opening;
            var attempt = new Attempt(++_generation, ReadyMarkerPrefix + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(6)));
            _attempt = attempt;
            StartTimer(attempt, _timings.Opening, () => OnOpeningTimeout(attempt));
            attempt.Monitor = StartSocket(attempt, TerminalRole.Monitor);
            snapshot = BuildSnapshot();
        }

        Raise(snapshot);
    }

    private void ResetState()
    {
        _buffer.RemoveAll();
        _error = TerminalError.None;
        _errorDetail = null;
        _certificateProblems = CertificateProblems.None;
        _rejectedCertificate = null;
        _end = TerminalEnd.None;
        _preparationConfirmed = true;
        _lastCleanup = null;
    }

    private ITerminalSocket StartSocket(Attempt attempt, TerminalRole role)
    {
        Action<TerminalEvent> handler = role == TerminalRole.Monitor ? e => OnMonitorEvent(attempt, e) : e => OnTerminalEvent(attempt, e);
        var socket = _factory(role, _usesFallback ? _fallbackHost : null, handler);
        attempt.Sends.Add(socket.StartAsync());
        return socket;
    }

    private void StartTimer(Attempt attempt, TimeSpan delay, Action callback)
    {
        attempt.Timers.Add(_time.CreateTimer(_ => callback(), null, delay, Timeout.InfiniteTimeSpan));
    }

    private void OnOpeningTimeout(Attempt attempt)
    {
        TerminalSnapshot? snapshot = null;
        lock (_gate)
        {
            if (IsCurrent(attempt) && _phase == TerminalPhase.Opening)
            {
                snapshot = Fail(attempt, TerminalError.OpenTimeout, null);
            }
        }

        Raise(snapshot);
    }

    // ---------------------------------------------------------------- monitor socket

    private void OnMonitorEvent(Attempt attempt, TerminalEvent e)
    {
        TerminalSnapshot? snapshot = null;
        var retryOnFallback = false;
        lock (_gate)
        {
            // Bookkeeping that also serves an attempt being cleaned up: the delete is acknowledged by the next list without it.
            if (e is TerminalSessions listed)
            {
                attempt.Listed = listed.Sessions.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
                if (attempt.PendingDeleteId is { } deleting && !attempt.Listed.Contains(deleting))
                {
                    attempt.DeleteAck?.TrySetResult(true);
                }
            }
            else if (e is TerminalDisconnected or TerminalFailed or TerminalClosed)
            {
                attempt.MonitorLost = true;
                attempt.DeleteAck?.TrySetResult(false);
            }

            if (!IsCurrent(attempt))
            {
                return;
            }

            switch (e)
            {
                case TerminalEntered { Accepted: false }:
                    snapshot = Fail(attempt, TerminalError.EnterRefused, null);
                    break;
                case TerminalSessions:
                    snapshot = OnSessions(attempt);
                    break;
                case TerminalCreated created when attempt.CreateSent && attempt.OwnedId is null:
                    if (!created.Accepted)
                    {
                        attempt.CreateRefused = true;
                        snapshot = Fail(attempt, TerminalError.CreateFailed, null);
                    }
                    else
                    {
                        attempt.CreateAcknowledged = true;
                        snapshot = EvaluateCorrelation(attempt);
                    }

                    break;
                case TerminalClosed when _phase == TerminalPhase.Opening:
                    snapshot = Fail(attempt, TerminalError.CreateFailed, null);
                    break;
                case TerminalFrameDropped when _phase == TerminalPhase.Opening:
                    // An unread session list leaves the identification without evidence: stop instead of guessing.
                    snapshot = Fail(attempt, TerminalError.Other, "The terminal service sent a session list larger than the program accepts.");
                    break;
                case TerminalDisconnected disconnected when _phase == TerminalPhase.Opening:
                    snapshot = Fail(attempt, TerminalError.ConnectionLost, disconnected.Reason);
                    break;
                case TerminalFailed failed when _phase == TerminalPhase.Opening:
                    snapshot = Fail(attempt, TerminalError.Other, failed.Message);
                    break;
                case TerminalCertificateRejected rejected:
                    snapshot = FailCertificate(attempt, rejected);
                    break;
                case TerminalRouteRefused route:
                    snapshot = Fail(attempt, TerminalError.RouteRefused, route.Host);
                    break;
                case TerminalAddressRefused refused:
                    (snapshot, retryOnFallback) = OnAddressRefused(attempt, refused);
                    break;
            }
        }

        Raise(snapshot);
        if (retryOnFallback)
        {
            _ = OpenAsync();
        }
    }

    /// <summary>The correlation rule of the type remarks, applied to every list.</summary>
    private TerminalSnapshot? OnSessions(Attempt attempt)
    {
        if (!attempt.CreateSent)
        {
            // Everything listed before "create" is someone else's (the first entry is the container's main process).
            attempt.Baseline.UnionWith(attempt.Listed);
            attempt.CreateSent = true;
            Track(attempt, attempt.Monitor!.SendAsync("create", _command), result => Fail(attempt, TerminalError.ConnectionLost, Detail(result)));
            return null;
        }

        if (attempt.OwnedId is null)
        {
            foreach (var id in attempt.Listed)
            {
                if (!attempt.Baseline.Contains(id))
                {
                    attempt.NewIds.Add(id);
                }
            }

            if (attempt.NewIds.Count > 1)
            {
                attempt.Ambiguous = true;
                return Fail(attempt, TerminalError.AmbiguousSession, null);
            }

            if (attempt.NewIds.Count == 1)
            {
                attempt.Candidate = attempt.NewIds.First();
                if (!attempt.Listed.Contains(attempt.Candidate))
                {
                    return Fail(attempt, TerminalError.CreateFailed, null); // the new session vanished before it could be used
                }
            }

            return EvaluateCorrelation(attempt);
        }

        if (_phase == TerminalPhase.Opening)
        {
            // Until the session runs, any further new session means the one taken as ours may have been someone else's: stop, and
            // never delete it. Once running, sessions other clients open are none of our business.
            foreach (var id in attempt.Listed)
            {
                if (!attempt.Baseline.Contains(id))
                {
                    attempt.NewIds.Add(id);
                }
            }

            if (attempt.NewIds.Count > 1)
            {
                attempt.Ambiguous = true;
                return Fail(attempt, TerminalError.AmbiguousSession, null);
            }
        }

        if (!attempt.Listed.Contains(attempt.OwnedId))
        {
            return _phase == TerminalPhase.Running
                ? End(attempt, TerminalEnd.EndedRemotely)
                : Fail(attempt, TerminalError.CreateFailed, null);
        }

        return null;
    }

    private TerminalSnapshot? EvaluateCorrelation(Attempt attempt)
    {
        if (attempt.OwnedId is not null || !attempt.CreateAcknowledged || attempt.NewIds.Count != 1
            || attempt.Candidate is not { } candidate || !attempt.Listed.Contains(candidate) || attempt.Settling)
        {
            return null;
        }

        if (_timings.CorrelationSettle <= TimeSpan.Zero)
        {
            Accept(attempt, candidate);
            return null;
        }

        attempt.Settling = true;
        StartTimer(attempt, _timings.CorrelationSettle, () => OnSettled(attempt));
        return null;
    }

    private void OnSettled(Attempt attempt)
    {
        lock (_gate)
        {
            if (IsCurrent(attempt) && _phase == TerminalPhase.Opening && attempt.OwnedId is null && attempt.NewIds.Count == 1
                && attempt.Candidate is { } candidate && attempt.Listed.Contains(candidate))
            {
                Accept(attempt, candidate);
            }
        }
    }

    private void Accept(Attempt attempt, string id)
    {
        attempt.OwnedId = id;
        attempt.Terminal = StartSocket(attempt, TerminalRole.Terminal);
    }

    // ---------------------------------------------------------------- terminal socket

    private void OnTerminalEvent(Attempt attempt, TerminalEvent e)
    {
        TerminalSnapshot? snapshot = null;
        var retryOnFallback = false;
        lock (_gate)
        {
            if (!IsCurrent(attempt))
            {
                return;
            }

            switch (e)
            {
                case TerminalEntered { Accepted: true } when attempt.Attach == AttachState.None && attempt.OwnedId is { } id:
                    attempt.Attach = AttachState.Sent;
                    Track(attempt, attempt.Terminal!.SendAsync("attach", id, false), result => Fail(attempt, TerminalError.ConnectionLost, Detail(result)));
                    break;
                case TerminalEntered { Accepted: false }:
                    snapshot = Fail(attempt, TerminalError.EnterRefused, null);
                    break;
                case TerminalAttached attached when attempt.Attach == AttachState.Sent:
                    if (attached.Code == TerminalCodes.AttachSucceeded)
                    {
                        attempt.Attach = AttachState.Succeeded;
                        attempt.Attached = true;
                        BeginPreparation(attempt);
                    }
                    else if (attached.Code is TerminalCodes.AttachedElsewhere or TerminalCodes.ClientAttach)
                    {
                        attempt.Attach = AttachState.HeldElsewhere;
                        snapshot = Fail(attempt, TerminalError.AnotherClientHoldsSession, null);
                    }
                    else
                    {
                        attempt.Attach = AttachState.Refused;
                        snapshot = Fail(attempt, TerminalError.AttachRefused, null);
                    }

                    break;
                case TerminalOutput output:
                    snapshot = OnOutput(attempt, output.Text);
                    break;
                case TerminalFrameDropped dropped when _phase == TerminalPhase.Running:
                    // The discarded output is marked where it would have been; during preparation nothing is shown anyway.
                    _buffer.AppendOwnLine(_texts.FrameDropped(dropped.Bytes));
                    snapshot = BuildSnapshot();
                    break;
                case TerminalClosed closed:
                    snapshot = End(attempt, closed.Code == TerminalCodes.ExecEnded ? TerminalEnd.Exited : TerminalEnd.EndedRemotely);
                    break;
                case TerminalDisconnected disconnected:
                    snapshot = Fail(attempt, TerminalError.ConnectionLost, disconnected.Reason);
                    break;
                case TerminalFailed failed:
                    snapshot = Fail(attempt, TerminalError.Other, failed.Message);
                    break;
                case TerminalCertificateRejected rejected:
                    snapshot = FailCertificate(attempt, rejected);
                    break;
                case TerminalRouteRefused route:
                    snapshot = Fail(attempt, TerminalError.RouteRefused, route.Host);
                    break;
                case TerminalAddressRefused refused:
                    (snapshot, retryOnFallback) = OnAddressRefused(attempt, refused);
                    break;
            }
        }

        Raise(snapshot);
        if (retryOnFallback)
        {
            _ = OpenAsync();
        }
    }

    /// <summary>First refusal with a QuickConnect fallback: clean up this attempt and open again on the fallback host.</summary>
    private (TerminalSnapshot? Snapshot, bool Retry) OnAddressRefused(Attempt attempt, TerminalAddressRefused refused)
    {
        if (_usesFallback || _fallbackHost is null)
        {
            return (Fail(attempt, TerminalError.AddressRefused, refused.Host), false);
        }

        _usesFallback = true;
        BeginCleanup(attempt);
        _phase = TerminalPhase.Idle;
        return (BuildSnapshot(), true);
    }

    private void BeginPreparation(Attempt attempt)
    {
        attempt.Preparing = true;
        attempt.PreparationTail = string.Empty;
        var nonce = attempt.Marker[ReadyMarkerPrefix.Length..];

        // The shell prints "dsmaccess-<nonce>"; the command text only contains "dsmaccess <nonce>", so its own echo never matches. The
        // printf format reaches the shell with a literal backslash-n.
        Track(attempt, attempt.Terminal!.SendAsync("resize", Rows, PreparationColumns));
        Track(attempt, attempt.Terminal.SendAsync("data", $"stty -echo; printf '%s-%s\\n' dsmaccess {nonce}\r"));
        StartTimer(attempt, _timings.Preparation, () =>
        {
            TerminalSnapshot? snapshot = null;
            lock (_gate)
            {
                if (IsCurrent(attempt) && attempt.Preparing)
                {
                    snapshot = FinishPreparation(attempt, confirmed: false);
                }
            }

            Raise(snapshot);
        });
    }

    private TerminalSnapshot FinishPreparation(Attempt attempt, bool confirmed)
    {
        attempt.Preparing = false;
        attempt.PreparationTail = string.Empty;
        attempt.StopTimers();
        Track(attempt, attempt.Terminal!.SendAsync("resize", Rows, WorkingColumns));
        _buffer.RemoveAll();
        _preparationConfirmed = confirmed;
        _phase = TerminalPhase.Running;
        return BuildSnapshot();
    }

    private TerminalSnapshot? OnOutput(Attempt attempt, string text)
    {
        if (attempt.Preparing)
        {
            // Bounded search: the kept tail is one character shorter than the marker, so a marker split across chunks is
            // found while endless output before it costs no memory beyond one chunk.
            var window = attempt.PreparationTail + text;
            if (window.Contains(attempt.Marker, StringComparison.Ordinal))
            {
                return FinishPreparation(attempt, confirmed: true);
            }

            var keep = attempt.Marker.Length - 1;
            attempt.PreparationTail = window.Length > keep ? window[^keep..] : window;
            return null;
        }

        if (_phase != TerminalPhase.Running)
        {
            return null;
        }

        _buffer.Append(text);
        return BuildSnapshot();
    }

    // ---------------------------------------------------------------- user actions

    /// <summary>Sends one line (not trimmed; an empty line just sends Enter). Returns false when the session cannot take input.</summary>
    public bool SendLine(string line) => SendFromUser(_texts.Sent(line), line + "\r");

    /// <summary>Sends Control-C.</summary>
    public bool Interrupt() => SendFromUser(_texts.Interrupt, "\u0003");

    private bool SendFromUser(string blockTitle, string data)
    {
        TerminalSnapshot snapshot;
        lock (_gate)
        {
            if (_phase != TerminalPhase.Running || _attempt is not { Attached: true, Terminal: { } terminal } attempt)
            {
                return false;
            }

            StartBlock(blockTitle);
            snapshot = BuildSnapshot();
            Track(attempt, terminal.SendAsync("data", data), result => ReportSendFailure(result));
        }

        Raise(snapshot);
        return true;
    }

    /// <summary>A failed line is reported only while the attempt that sent it is still the running one.</summary>
    private TerminalSnapshot? ReportSendFailure(TerminalSendResult result)
    {
        if (_phase != TerminalPhase.Running)
        {
            return null;
        }

        _error = result.Status == TerminalSendStatus.QueueFull ? TerminalError.SendQueueFull : TerminalError.SendFailed;
        _errorDetail = Detail(result);
        return BuildSnapshot();
    }

    private static string Detail(TerminalSendResult result) => result.Error ?? result.Status.ToString();

    /// <summary>
    /// Watches one queued frame. <paramref name="onFailure"/> runs under the lock and only if <paramref name="attempt"/> is still the
    /// current one; a late failure of an earlier attempt changes nothing.
    /// </summary>
    private void Track(Attempt attempt, Task<TerminalSendResult> send, Func<TerminalSendResult, TerminalSnapshot?>? onFailure = null)
    {
        attempt.Sends.Add(send.ContinueWith(
            completed =>
            {
                var result = completed.Result;
                if (result.Succeeded || onFailure is null)
                {
                    return;
                }

                TerminalSnapshot? snapshot = null;
                lock (_gate)
                {
                    if (IsCurrent(attempt) && _phase != TerminalPhase.Ended)
                    {
                        snapshot = onFailure(result);
                    }
                }

                Raise(snapshot);
            },
            CancellationToken.None,
            TaskContinuationOptions.None, // never inline: the caller may hold the lock, and the snapshot is raised outside it
            TaskScheduler.Default));
    }

    /// <summary>Empties the history; the session keeps running.</summary>
    public void ClearHistory()
    {
        TerminalSnapshot snapshot;
        lock (_gate)
        {
            _buffer.RemoveAll();
            snapshot = BuildSnapshot();
        }

        Raise(snapshot);
    }

    private void StartBlock(string sentLine)
    {
        _buffer.StartNewBlock();
        _buffer.AppendOwnLine(sentLine);
        _buffer.AppendOwnLine(_texts.Received);
    }

    // ---------------------------------------------------------------- ending and cleanup

    /// <summary>
    /// Ends the session (user close) and cleans up: deletes the identified session on the NAS, waits for the list without it, closes
    /// both sockets. Idempotent; every call while or after cleaning up returns the same task. Bounded by <see cref="TerminalTimings"/>.
    /// </summary>
    public Task<TerminalCleanup> CloseAsync()
    {
        TerminalSnapshot? snapshot = null;
        Task<TerminalCleanup> cleanup;
        lock (_gate)
        {
            if (_attempt is { } attempt)
            {
                if (_phase is TerminalPhase.Opening or TerminalPhase.Running)
                {
                    _end = TerminalEnd.UserClosed;
                    _phase = TerminalPhase.Ended;
                }

                BeginCleanup(attempt);
                snapshot = BuildSnapshot();
            }

            cleanup = _cleanup;
        }

        Raise(snapshot);
        return cleanup;
    }

    private TerminalSnapshot Fail(Attempt attempt, TerminalError error, string? detail)
    {
        if (_phase != TerminalPhase.Ended)
        {
            _error = error;
            _errorDetail = detail;
            _end = TerminalEnd.Failed;
            _phase = TerminalPhase.Ended;
        }

        BeginCleanup(attempt);
        return BuildSnapshot();
    }

    /// <summary>A refused certificate never triggers the fallback retry: the fallback host would need its own trusted certificate anyway.</summary>
    private TerminalSnapshot FailCertificate(Attempt attempt, TerminalCertificateRejected rejected)
    {
        if (_phase != TerminalPhase.Ended)
        {
            _certificateProblems = rejected.Rejection.Problems;
            _rejectedCertificate = rejected.Rejection;
        }

        return Fail(attempt, TerminalError.CertificateRejected,
            string.Create(CultureInfo.InvariantCulture, $"{rejected.Rejection.Host}:{rejected.Rejection.Port}"));
    }

    private TerminalSnapshot End(Attempt attempt, TerminalEnd end)
    {
        if (_phase != TerminalPhase.Ended)
        {
            _end = end;
            _phase = TerminalPhase.Ended;
        }

        BeginCleanup(attempt);
        return BuildSnapshot();
    }

    /// <summary>Detaches the attempt (nothing of it is current any more) and starts its one cleanup. Called under the lock.</summary>
    private void BeginCleanup(Attempt attempt)
    {
        if (!ReferenceEquals(_attempt, attempt))
        {
            return;
        }

        _attempt = null;
        attempt.StopTimers();
        attempt.Attached = false;
        attempt.Preparing = false;
        _cleanupPending = true;
        _lastCleanup = null;
        var previous = _cleanup;
        _cleanup = Task.Run(async () =>
        {
            await previous.ConfigureAwait(false);
            return await CleanupAsync(attempt).ConfigureAwait(false);
        });
    }

    private async Task<TerminalCleanup> CleanupAsync(Attempt attempt)
    {
        TerminalCleanup result;
        try
        {
            result = await DeleteAsync(attempt).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            result = new TerminalCleanup(TerminalCleanupOutcome.DeleteNotSent, attempt.OwnedId);
        }

        // Shutdown only after the delete step (the monitor carried it); both sockets close in parallel, each bounded on its own.
        var sockets = new[] { attempt.Terminal, attempt.Monitor }.OfType<ITerminalSocket>().Select(SafeCloseAsync);
        await WithinAsync(Task.WhenAll(sockets), _timings.SocketShutdown).ConfigureAwait(false);

        Task[] sends;
        lock (_gate)
        {
            sends = [.. attempt.Sends];
        }

        await WithinAsync(Task.WhenAll(sends), _timings.SocketShutdown).ConfigureAwait(false);

        TerminalSnapshot snapshot;
        lock (_gate)
        {
            _cleanupPending = false;
            _lastCleanup = result;
            snapshot = BuildSnapshot();
        }

        Raise(snapshot);
        return result;
    }

    /// <summary>The ordered delete step; decides from what this attempt saw whether the session is ours to delete.</summary>
    private async Task<TerminalCleanup> DeleteAsync(Attempt attempt)
    {
        ITerminalSocket? monitor;
        string id;
        lock (_gate)
        {
            if (attempt.Ambiguous)
            {
                return new TerminalCleanup(TerminalCleanupOutcome.NotIdentified, attempt.OwnedId);
            }

            if (attempt.OwnedId is not { } owned)
            {
                // "create" went out but no session was identified: one may exist, it is not deleted on a guess.
                return new TerminalCleanup(attempt.CreateSent && !attempt.CreateRefused
                    ? TerminalCleanupOutcome.NotIdentified
                    : TerminalCleanupOutcome.NothingToDelete);
            }

            if (attempt.Attach == AttachState.HeldElsewhere)
            {
                return new TerminalCleanup(TerminalCleanupOutcome.HeldByAnotherClient, owned);
            }

            if (!attempt.Listed.Contains(owned))
            {
                return new TerminalCleanup(TerminalCleanupOutcome.AlreadyGone, owned);
            }

            if (attempt.Monitor is null || attempt.MonitorLost)
            {
                return new TerminalCleanup(TerminalCleanupOutcome.DeleteNotSent, owned);
            }

            monitor = attempt.Monitor;
            id = owned;
            attempt.PendingDeleteId = owned;
            attempt.DeleteAck = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        var sent = await monitor.SendAsync("delete", id).ConfigureAwait(false);
        if (!sent.Succeeded)
        {
            return new TerminalCleanup(TerminalCleanupOutcome.DeleteNotSent, id);
        }

        var acknowledged = attempt.DeleteAck.Task;
        var finished = await Task.WhenAny(acknowledged, Task.Delay(_timings.DeleteAcknowledgement, _time)).ConfigureAwait(false);
        return new TerminalCleanup(
            ReferenceEquals(finished, acknowledged) && acknowledged.Result ? TerminalCleanupOutcome.Deleted : TerminalCleanupOutcome.DeleteUnconfirmed,
            id);
    }

    private static async Task SafeCloseAsync(ITerminalSocket socket)
    {
        try
        {
            await socket.CloseAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // A socket that fails to close is abandoned; its own close is bounded.
        }
    }

    private async Task WithinAsync(Task task, TimeSpan limit)
    {
        if (!task.IsCompleted)
        {
            await Task.WhenAny(task, Task.Delay(limit, _time)).ConfigureAwait(false);
        }
    }

    /// <summary>Ends and cleans up like <see cref="CloseAsync"/>; no event of this session is processed afterwards.</summary>
    public async ValueTask DisposeAsync()
    {
        Task<TerminalCleanup> cleanup;
        lock (_gate)
        {
            if (_attempt is { } attempt)
            {
                if (_phase is TerminalPhase.Opening or TerminalPhase.Running)
                {
                    _end = TerminalEnd.UserClosed;
                    _phase = TerminalPhase.Ended;
                }

                BeginCleanup(attempt);
            }

            _disposed = true;
            cleanup = _cleanup;
        }

        await cleanup.ConfigureAwait(false);
    }

    /// <summary>Starts the bounded cleanup without waiting for it (use <see cref="DisposeAsync"/> to wait).</summary>
    public void Dispose() => _ = DisposeAsync().AsTask();
}
