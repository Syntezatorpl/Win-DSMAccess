using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using DsmAccess.Core.Containers;

namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// A <see cref="TimeProvider"/> whose timers fire only when the test calls <see cref="Advance"/>, synchronously and in due order, so
/// timeouts and settle windows are deterministic.
/// </summary>
public sealed class ManualTimeProvider : TimeProvider
{
    private readonly object _gate = new();
    private readonly List<ManualTimer> _timers = [];
    private DateTimeOffset _now = new(2026, 11, 20, 12, 0, 0, TimeSpan.Zero);

    public override DateTimeOffset GetUtcNow()
    {
        lock (_gate)
        {
            return _now;
        }
    }

    /// <summary>Timestamps follow the manual clock too (the default uses the real Stopwatch).</summary>
    public override long GetTimestamp() => GetUtcNow().UtcTicks;

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        var timer = new ManualTimer(this, callback, state);
        timer.Change(dueTime, period);
        return timer;
    }

    /// <summary>Moves time forward and fires every timer that became due, one by one.</summary>
    public void Advance(TimeSpan by)
    {
        DateTimeOffset target;
        lock (_gate)
        {
            target = _now + by;
        }

        while (true)
        {
            ManualTimer? next;
            lock (_gate)
            {
                next = _timers.Where(t => t.Due is { } due && due <= target).OrderBy(t => t.Due).FirstOrDefault();
                if (next is null)
                {
                    _now = target;
                    return;
                }

                _now = next.Due!.Value;
                next.Due = null; // one-shot (the session uses no periodic timer)
            }

            next.Fire();
        }
    }

    public int PendingTimers
    {
        get
        {
            lock (_gate)
            {
                return _timers.Count(t => t.Due is not null);
            }
        }
    }

    private sealed class ManualTimer(ManualTimeProvider owner, TimerCallback callback, object? state) : ITimer
    {
        public DateTimeOffset? Due { get; set; }

        public void Fire() => callback(state);

        public bool Change(TimeSpan dueTime, TimeSpan period)
        {
            lock (owner._gate)
            {
                Due = dueTime == Timeout.InfiniteTimeSpan ? null : owner._now + dueTime;
                if (!owner._timers.Contains(this))
                {
                    owner._timers.Add(this);
                }
            }

            return true;
        }

        public void Dispose()
        {
            lock (owner._gate)
            {
                Due = null;
                owner._timers.Remove(this);
            }
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>Scriptable <see cref="ITerminalSocket"/>: records frames, lets the test emit events and hold or fail individual sends.</summary>
public sealed class ScriptedTerminalSocket(TerminalRole role, Action<TerminalEvent> emit) : ITerminalSocket
{
    private readonly ConcurrentQueue<string> _sent = new();
    private int _closeCalls;

    public TerminalRole Role { get; } = role;

    public string Host => "nas.local";

    public IReadOnlyList<string> Sent => [.. _sent];

    public int CloseCalls => Volatile.Read(ref _closeCalls);

    /// <summary>Optional: decides the result of each frame (default: sent at once).</summary>
    public Func<string, Task<TerminalSendResult>>? OnSend { get; set; }

    public void Emit(TerminalEvent e) => emit(e);

    public Task StartAsync() => Task.CompletedTask;

    public Task<TerminalSendResult> SendAsync(string name, params object[] arguments)
    {
        var frame = TerminalProtocol.Frame(name, arguments);
        _sent.Enqueue(frame);
        return OnSend?.Invoke(frame) ?? Task.FromResult(TerminalSendResult.Done);
    }

    public Task CloseAsync()
    {
        Interlocked.Increment(ref _closeCalls);
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync() => new(CloseAsync());
}

/// <summary>
/// Deterministic <see cref="WebSocket"/>: counts concurrent sends (the real one allows only one), lets the test hold sends and
/// receives, and records the close handshake.
/// </summary>
public sealed class FakeWebSocket : WebSocket
{
    private readonly object _gate = new();
    private readonly List<string> _sent = [];
    private readonly ConcurrentQueue<(byte[] Bytes, WebSocketMessageType Type, bool End)> _incoming = new();
    private readonly SemaphoreSlim _incomingSignal = new(0);
    private WebSocketState _state = WebSocketState.Open;
    private int _inFlight;
    private int _maxInFlight;
    private int _receivesInFlight;

    /// <summary>When set, every send waits for it (cancellation still ends the wait, like ClientWebSocket).</summary>
    public TaskCompletionSource? SendGate { get; set; }

    /// <summary>When true, a held send ignores its token and only an <see cref="Abort"/> ends it.</summary>
    public bool IgnoreSendCancellation { get; set; }

    /// <summary>Delay of every send (to widen the window for overlapping sends).</summary>
    public TimeSpan SendDelay { get; set; }

    public IReadOnlyList<string> SentFrames
    {
        get
        {
            lock (_gate)
            {
                return [.. _sent];
            }
        }
    }

    public int MaxConcurrentSends => Volatile.Read(ref _maxInFlight);

    public int ReceivesInFlight => Volatile.Read(ref _receivesInFlight);

    public WebSocketCloseStatus? SentCloseStatus { get; private set; }

    public bool Aborted { get; private set; }

    public bool Disposed { get; private set; }

    private readonly TaskCompletionSource _aborted = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Deliver(string json) => Deliver(Encoding.UTF8.GetBytes(json), WebSocketMessageType.Text);

    /// <summary>Queues a close frame; the state becomes CloseReceived when it is received, as with ClientWebSocket.</summary>
    public void DeliverClose() => Deliver([], WebSocketMessageType.Close);

    private void Deliver(byte[] bytes, WebSocketMessageType type, bool end = true)
    {
        _incoming.Enqueue((bytes, type, end));
        _incomingSignal.Release();
    }

    /// <summary>Delivers one text message split into fragments of <paramref name="fragmentSize"/> bytes (EndOfMessage only on the last).</summary>
    public void DeliverFragmented(byte[] message, int fragmentSize)
    {
        for (var offset = 0; offset < message.Length; offset += fragmentSize)
        {
            var length = Math.Min(fragmentSize, message.Length - offset);
            Deliver(message.AsSpan(offset, length).ToArray(), WebSocketMessageType.Text, offset + length >= message.Length);
        }
    }

    public override WebSocketCloseStatus? CloseStatus => SentCloseStatus;

    public override string? CloseStatusDescription => null;

    public override WebSocketState State
    {
        get
        {
            lock (_gate)
            {
                return _state;
            }
        }
    }

    public override string? SubProtocol => null;

    public override void Abort()
    {
        lock (_gate)
        {
            Aborted = true;
            _state = WebSocketState.Aborted;
        }

        _aborted.TrySetResult();
        _incomingSignal.Release();
    }

    public override Task CloseAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken) =>
        CloseOutputAsync(closeStatus, statusDescription, cancellationToken);

    public override Task CloseOutputAsync(WebSocketCloseStatus closeStatus, string? statusDescription, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            if (_inFlight > 0)
            {
                throw new InvalidOperationException("A close was started while a send was in progress.");
            }

            SentCloseStatus = closeStatus;
            _state = _state == WebSocketState.CloseReceived ? WebSocketState.Closed : WebSocketState.CloseSent;
        }

        return Task.CompletedTask;
    }

    public override void Dispose()
    {
        Disposed = true;
        Abort();
    }

    public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _receivesInFlight);
        try
        {
            await _incomingSignal.WaitAsync(cancellationToken).ConfigureAwait(false);
            if (Aborted)
            {
                throw new WebSocketException(WebSocketError.InvalidState, "aborted");
            }

            _incoming.TryDequeue(out var message);
            if (message.Type == WebSocketMessageType.Close)
            {
                lock (_gate)
                {
                    _state = WebSocketState.CloseReceived;
                }
            }

            message.Bytes.CopyTo(buffer.Array!, buffer.Offset);
            return new WebSocketReceiveResult(message.Bytes.Length, message.Type, message.End);
        }
        finally
        {
            Interlocked.Decrement(ref _receivesInFlight);
        }
    }

    public override async Task SendAsync(ArraySegment<byte> buffer, WebSocketMessageType messageType, bool endOfMessage, CancellationToken cancellationToken)
    {
        var now = Interlocked.Increment(ref _inFlight);
        int max;
        while ((max = Volatile.Read(ref _maxInFlight)) < now && Interlocked.CompareExchange(ref _maxInFlight, now, max) != max)
        {
        }

        try
        {
            if (Aborted)
            {
                throw new WebSocketException(WebSocketError.InvalidState, "aborted");
            }

            if (SendDelay > TimeSpan.Zero)
            {
                await Task.Delay(SendDelay, cancellationToken).ConfigureAwait(false);
            }

            if (SendGate is { } gate)
            {
                if (IgnoreSendCancellation)
                {
                    await Task.WhenAny(gate.Task, _aborted.Task).ConfigureAwait(false);
                    if (Aborted)
                    {
                        throw new WebSocketException(WebSocketError.InvalidState, "aborted");
                    }
                }
                else
                {
                    await gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
                }
            }

            lock (_gate)
            {
                _sent.Add(Encoding.UTF8.GetString(buffer.Array!, buffer.Offset, buffer.Count));
            }
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }
}
