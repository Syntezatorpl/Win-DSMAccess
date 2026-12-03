using System.Diagnostics;

namespace DsmAccess.Core.Networking;

/// <summary>
/// Deadlines of one streaming transfer. Instead of one total timeout, which is either too short for a large file or infinite
/// for a stalled one, every phase has its own limit: waiting for the answer, and moving bytes. A transfer that is slow but keeps moving
/// bytes never times out; one that stops moving bytes does, whatever its size.
/// </summary>
public sealed record TransferTimeouts
{
    /// <summary>
    /// Longest wait for the response headers: from the start of a download (connecting included; DSM may prepare a ZIP archive before
    /// its first byte), and from the moment the whole body of an upload was sent (DSM stores the file before answering).
    /// </summary>
    public required TimeSpan Response { get; init; }

    /// <summary>
    /// Longest time without a single byte moving while the body is transferred: received (download) or accepted by the connection
    /// (upload). Restarted by every chunk.
    /// </summary>
    public required TimeSpan Idle { get; init; }

    /// <summary>Optional limit of the whole request; null for File Station, whose files have no size bound.</summary>
    public TimeSpan? Overall { get; init; }

    /// <summary>
    /// File Station downloads and uploads. Chosen limits, not measured DSM contracts: the time DSM needs before the first byte of a very
    /// large ZIP, and before answering a very large upload, has not been measured; 5 minutes is far above what small transfers need.
    /// </summary>
    public static TransferTimeouts FileStation { get; } = new() { Response = TimeSpan.FromMinutes(5), Idle = TimeSpan.FromMinutes(2) };
}

/// <summary>
/// The content of one uploaded file: an open handle and its length, both taken from the same handle. The caller owns the handle
/// and keeps it open for the whole request.
/// </summary>
public sealed record UploadContentSource(Microsoft.Win32.SafeHandles.SafeFileHandle Handle, long Length);

/// <summary>The limit of <see cref="TransferTimeouts"/> that ended a transfer.</summary>
public enum TransferStall
{
    /// <summary>No response headers within <see cref="TransferTimeouts.Response"/>.</summary>
    Response,

    /// <summary>No byte moved within <see cref="TransferTimeouts.Idle"/>.</summary>
    Idle,

    /// <summary>The request exceeded <see cref="TransferTimeouts.Overall"/>.</summary>
    Overall,
}

/// <summary>
/// Watches one streaming request: a phase timer (response or idle), an optional overall timer and the caller's token, combined into
/// <see cref="Token"/>. It also remembers whether the whole request body was sent, so a failure after that point is reported as an
/// unknown outcome instead of a failure (the NAS may have stored the file).
/// <para>
/// The limit that expired is recorded at the moment it expires (<see cref="Expired"/>), so a phase entered afterwards
/// (the headers arriving just too late) cannot be blamed. While the user is asked about a certificate (<see cref="Pause"/>) no limit runs:
/// the time spent reading the dialog is not transfer time. The limits themselves are not changed.
/// </para>
/// </summary>
internal sealed class TransferWatchdog : IDisposable
{
    /// <summary>The longest due time of a <see cref="Timer"/>; a longer limit is armed as this (about 49 days).</summary>
    private static readonly TimeSpan LongestDelay = TimeSpan.FromMilliseconds(uint.MaxValue - 1.0);

    private readonly object _lock = new();
    private readonly TransferTimeouts? _limits;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly CancellationTokenSource _expiry = new();
    private readonly CancellationTokenSource _linked;
    private readonly Timer? _phaseTimer;
    private readonly Timer? _overallTimer;
    private TransferStall _armed;
    private TimeSpan _phaseDeadline = Timeout.InfiniteTimeSpan;
    private TimeSpan _overallDeadline = Timeout.InfiniteTimeSpan;
    private TimeSpan _overallLeft;
    private int _pauses;
    private TransferStall? _expired;
    private bool _disposed;
    private int _bodySent;

    /// <param name="limits">Null: no timer is armed; only the caller's token and the body state are tracked.</param>
    /// <param name="first">Phase the request starts in (downloads wait for the response, uploads send their body first).</param>
    /// <param name="caller">The caller's cancellation.</param>
    public TransferWatchdog(TransferTimeouts? limits, TransferStall first, CancellationToken caller)
    {
        _limits = limits;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(caller, _expiry.Token);
        if (limits is not null)
        {
            _phaseTimer = new Timer(static state => ((TransferWatchdog)state!).PhaseDue(), this, Timeout.Infinite, Timeout.Infinite);
            if (limits.Overall is { } overall && overall >= TimeSpan.Zero)
            {
                _overallTimer = new Timer(static state => ((TransferWatchdog)state!).OverallDue(), this, Timeout.Infinite, Timeout.Infinite);
                lock (_lock)
                {
                    _overallDeadline = _clock.Elapsed + overall;
                    Change(_overallTimer, overall);
                }
            }
        }

        Enter(first);
    }

    public CancellationToken Token => _linked.Token;

    /// <summary>True once the last byte of the request body was handed to the connection.</summary>
    public bool BodySent => Volatile.Read(ref _bodySent) == 1;

    /// <summary>
    /// The limit that cancelled <see cref="Token"/>, as it was when it expired; null when no limit of this watchdog expired (the caller
    /// cancelled, or the request failed otherwise).
    /// </summary>
    public TransferStall? Expired
    {
        get
        {
            lock (_lock)
            {
                return _expired;
            }
        }
    }

    /// <summary>Arms the timer of <paramref name="phase"/> (Response or Idle).</summary>
    public void Enter(TransferStall phase)
    {
        lock (_lock)
        {
            _armed = phase;
            if (_limits is { } limits)
            {
                ArmPhase(phase == TransferStall.Response ? limits.Response : limits.Idle);
            }
        }
    }

    /// <summary>Bytes moved: restarts the idle timer (ignored while waiting for the response).</summary>
    public void Progressed()
    {
        lock (_lock)
        {
            if (_limits is { } limits && _armed == TransferStall.Idle)
            {
                ArmPhase(limits.Idle);
            }
        }
    }

    /// <summary>
    /// Stops every limit while the user is asked about a certificate; disposing the result starts them again. The
    /// request that follows the dialog is a new attempt, so its phase limit starts again in full; the overall limit goes on with what was
    /// left of it. A limit that had already expired stays expired. Nested pauses end with the last one.
    /// </summary>
    public IDisposable Pause()
    {
        lock (_lock)
        {
            if (_pauses++ == 0 && _expired is null && !_disposed)
            {
                _overallLeft = _overallDeadline == Timeout.InfiniteTimeSpan ? Timeout.InfiniteTimeSpan : _overallDeadline - _clock.Elapsed;
                Change(_phaseTimer, Timeout.InfiniteTimeSpan);
                Change(_overallTimer, Timeout.InfiniteTimeSpan);
            }
        }

        return new Resumption(this);
    }

    private void Resume()
    {
        lock (_lock)
        {
            if (--_pauses > 0 || _expired is not null || _disposed)
            {
                return;
            }

            if (_limits is { } limits)
            {
                ArmPhase(_armed == TransferStall.Response ? limits.Response : limits.Idle);
            }

            if (_overallTimer is not null && _overallLeft != Timeout.InfiniteTimeSpan)
            {
                var left = _overallLeft < TimeSpan.Zero ? TimeSpan.Zero : _overallLeft;
                _overallDeadline = _clock.Elapsed + left;
                Change(_overallTimer, left);
            }
        }
    }

    /// <summary>Sets the deadline of the current phase and, unless paused, its timer. Called under the lock.</summary>
    private void ArmPhase(TimeSpan limit)
    {
        if (_expired is not null || _disposed)
        {
            return;
        }

        _phaseDeadline = limit < TimeSpan.Zero ? Timeout.InfiniteTimeSpan : _clock.Elapsed + limit;
        if (_pauses == 0)
        {
            Change(_phaseTimer, limit < TimeSpan.Zero ? Timeout.InfiniteTimeSpan : limit);
        }
    }

    private void PhaseDue() => Due(_phaseTimer, () => _phaseDeadline, () => _armed);

    private void OverallDue() => Due(_overallTimer, () => _overallDeadline, () => TransferStall.Overall);

    /// <summary>
    /// A timer fired: the limit expires only when its deadline really passed, nothing paused it and no other limit expired first. A timer that
    /// fired for a deadline moved meanwhile (bytes arrived, the phase changed) or a little early is armed again for what is left.
    /// </summary>
    private void Due(Timer? timer, Func<TimeSpan> deadline, Func<TransferStall> limit)
    {
        lock (_lock)
        {
            if (_expired is not null || _disposed || _pauses > 0 || deadline() == Timeout.InfiniteTimeSpan)
            {
                return;
            }

            var left = deadline() - _clock.Elapsed;
            if (left > TimeSpan.Zero)
            {
                Change(timer, TimeSpan.FromMilliseconds(Math.Ceiling(left.TotalMilliseconds)));
                return;
            }

            _expired = limit();
        }

        try
        {
            _expiry.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The request already ended.
        }
    }

    private static void Change(Timer? timer, TimeSpan delay)
    {
        if (timer is null)
        {
            return;
        }

        try
        {
            timer.Change(delay < TimeSpan.Zero ? Timeout.InfiniteTimeSpan : delay > LongestDelay ? LongestDelay : delay, Timeout.InfiniteTimeSpan);
        }
        catch (ObjectDisposedException)
        {
            // The request already ended.
        }
    }

    /// <summary>Ends one <see cref="Pause"/>, once.</summary>
    private sealed class Resumption(TransferWatchdog watchdog) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0)
            {
                watchdog.Resume();
            }
        }
    }

    /// <summary>The whole body was sent: from now on the request waits for the answer.</summary>
    public void MarkBodySent()
    {
        Volatile.Write(ref _bodySent, 1);
        Enter(TransferStall.Response);
    }

    /// <summary>The timeout error of an expired limit (a network error that may be reported to the user).</summary>
    public DsmException StallError(TransferStall stall, Exception inner, string direction)
    {
        var limit = _limits is null ? TimeSpan.Zero : stall switch
        {
            TransferStall.Response => _limits.Response,
            TransferStall.Idle => _limits.Idle,
            _ => _limits.Overall ?? TimeSpan.Zero,
        };
        var seconds = ((long)limit.TotalSeconds).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var text = stall switch
        {
            TransferStall.Response => $"The {direction} got no answer from the NAS within {seconds} s.",
            TransferStall.Idle => $"The {direction} stalled: no data moved for {seconds} s.",
            _ => $"The {direction} exceeded its {seconds} s limit.",
        };
        return new DsmException(DsmErrorKind.Network, text, inner)
        {
            IsTimeout = true,
            Detail = stall.ToString(),
            OutcomeUnknown = BodySent,
        };
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _disposed = true;
        }

        _phaseTimer?.Dispose();
        _overallTimer?.Dispose();
        _linked.Dispose();
        _expiry.Dispose();
    }
}
