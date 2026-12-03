using System.Net.WebSockets;
using System.Text;
using System.Threading.Channels;

namespace DsmAccess.Core.Containers;

/// <summary>Outcome of queueing one outgoing terminal frame.</summary>
public enum TerminalSendStatus
{
    /// <summary>The frame was written to the WebSocket (the NAS has not necessarily processed it).</summary>
    Sent,

    /// <summary>The bounded send queue was full; the frame was not queued.</summary>
    QueueFull,

    /// <summary>The socket is not connected, or it is closing or closed; the frame was not sent.</summary>
    NotOpen,

    /// <summary>Writing failed; the socket is unusable for sending from now on.</summary>
    Failed,

    /// <summary>Writing did not finish within the send time limit; the socket is unusable for sending from now on.</summary>
    TimedOut,
}

public readonly record struct TerminalSendResult(TerminalSendStatus Status, string? Error = null)
{
    public bool Succeeded => Status == TerminalSendStatus.Sent;

    public static readonly TerminalSendResult Done = new(TerminalSendStatus.Sent);
    public static readonly TerminalSendResult Closed = new(TerminalSendStatus.NotOpen);
    public static readonly TerminalSendResult Full = new(TerminalSendStatus.QueueFull);
}

/// <summary>Bounds of one terminal WebSocket.</summary>
public sealed record TerminalChannelLimits
{
    public static readonly TerminalChannelLimits Default = new();

    /// <summary>Frames waiting to be written; a further frame is refused (<see cref="TerminalSendStatus.QueueFull"/>), never blocks.</summary>
    public int QueueCapacity { get; init; } = 64;

    /// <summary>Time allowed for writing one frame.</summary>
    public TimeSpan SendTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>On close: time for frames already queued to go out before the rest is dropped.</summary>
    public TimeSpan DrainTimeout { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>On close: time for the 1001 close handshake and for each loop to stop.</summary>
    public TimeSpan CloseTimeout { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Largest incoming message (all its fragments) kept for parsing. A larger one is read to its end without being stored,
    /// then reported as <see cref="TerminalFrameDropped"/>.
    /// </summary>
    public int MaxMessageBytes { get; init; } = 1024 * 1024;
}

/// <summary>
/// The I/O of one connected terminal WebSocket. <see cref="System.Net.WebSockets.WebSocket"/>
/// allows one send and one receive at a time, so every outgoing frame (enter, create, attach, data, Control-C, resize, delete) goes
/// through one bounded queue read by a single send loop. The receive loop parses frames and reports events. <see cref="CloseAsync"/> is
/// idempotent and bounded: it stops accepting frames, lets queued frames go out for <see cref="TerminalChannelLimits.DrainTimeout"/>,
/// closes with 1001 (Going Away) when no send is running, stops the receive loop, and disposes the socket and its token sources only
/// after both loops stopped. No event is reported once closing started.
/// </summary>
internal sealed class TerminalFrameChannel : IAsyncDisposable
{
    private readonly WebSocket _socket;
    private readonly Action<TerminalEvent> _onEvent;
    private readonly Func<Exception, string> _describe;
    private readonly TerminalChannelLimits _limits;
    private readonly Channel<PendingFrame> _queue;
    private readonly CancellationTokenSource _sendCts = new();
    private readonly CancellationTokenSource _receiveCts = new();
    private readonly object _gate = new();
    private readonly Task _sendLoop;
    private Task _receiveLoop = Task.CompletedTask;
    private Task? _closeTask;
    private bool _receiveStarted;
    private volatile bool _closing;
    private volatile string? _sendFault;

    public TerminalFrameChannel(WebSocket socket, Action<TerminalEvent> onEvent, Func<Exception, string> describe, TerminalChannelLimits? limits = null)
    {
        _socket = socket ?? throw new ArgumentNullException(nameof(socket));
        _onEvent = onEvent ?? throw new ArgumentNullException(nameof(onEvent));
        _describe = describe ?? throw new ArgumentNullException(nameof(describe));
        _limits = limits ?? TerminalChannelLimits.Default;
        _queue = Channel.CreateBounded<PendingFrame>(new BoundedChannelOptions(Math.Max(1, _limits.QueueCapacity))
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.Wait, // with TryWrite: a full queue refuses the frame instead of dropping an older one
        });
        _sendLoop = Task.Run(SendLoopAsync);
    }

    /// <summary>True once both loops stopped and the token sources were disposed (test measurement).</summary>
    internal bool ShutdownComplete { get; private set; }

    /// <summary>Largest number of bytes of one incoming message held at once (test measurement of the memory bound).</summary>
    internal long LargestBufferedMessage { get; private set; }

    /// <summary>Starts the receive loop (once).</summary>
    public void StartReceiving()
    {
        lock (_gate)
        {
            if (_closing || _receiveStarted)
            {
                return;
            }

            _receiveStarted = true;
            _receiveLoop = Task.Run(ReceiveLoopAsync);
        }
    }

    /// <summary>Queues one text frame; the task completes when it was written, refused or dropped. Never throws.</summary>
    public Task<TerminalSendResult> SendAsync(string frame)
    {
        if (_closing)
        {
            return Task.FromResult(TerminalSendResult.Closed);
        }

        if (_sendFault is { } fault)
        {
            return Task.FromResult(new TerminalSendResult(TerminalSendStatus.Failed, fault));
        }

        var pending = new PendingFrame(Encoding.UTF8.GetBytes(frame));
        if (_queue.Writer.TryWrite(pending))
        {
            return pending.Result.Task;
        }

        return Task.FromResult(_closing ? TerminalSendResult.Closed : TerminalSendResult.Full);
    }

    private async Task SendLoopAsync()
    {
        try
        {
            await foreach (var frame in _queue.Reader.ReadAllAsync(_sendCts.Token).ConfigureAwait(false))
            {
                if (_sendCts.IsCancellationRequested)
                {
                    frame.Complete(TerminalSendResult.Closed); // dropped by the close, never written
                    continue;
                }

                if (_sendFault is { } fault)
                {
                    frame.Complete(new TerminalSendResult(TerminalSendStatus.Failed, fault));
                    continue;
                }

                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(_sendCts.Token);
                timeout.CancelAfter(_limits.SendTimeout);
                try
                {
                    await _socket.SendAsync(frame.Bytes, WebSocketMessageType.Text, true, timeout.Token).ConfigureAwait(false);
                    frame.Complete(TerminalSendResult.Done);
                }
                catch (OperationCanceledException) when (!_sendCts.IsCancellationRequested)
                {
                    _sendFault = "The frame could not be written in time.";
                    frame.Complete(new TerminalSendResult(TerminalSendStatus.TimedOut, _sendFault));
                }
                catch (OperationCanceledException)
                {
                    frame.Complete(TerminalSendResult.Closed);
                }
                catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
                {
                    _sendFault = _describe(ex);
                    frame.Complete(new TerminalSendResult(TerminalSendStatus.Failed, _sendFault));
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closing dropped the rest of the queue.
        }
        finally
        {
            while (_queue.Reader.TryRead(out var left))
            {
                left.Complete(TerminalSendResult.Closed);
            }
        }
    }

    private async Task ReceiveLoopAsync()
    {
        var buffer = new byte[16 * 1024];
        try
        {
            while (!_receiveCts.IsCancellationRequested && _socket.State == WebSocketState.Open)
            {
                using var message = new MemoryStream();
                long total = 0;
                var dropping = false;
                ValueWebSocketReceiveResult result;
                do
                {
                    result = await _socket.ReceiveAsync(buffer.AsMemory(), _receiveCts.Token).ConfigureAwait(false);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        // The NAS closed the WebSocket without a protocol "close" event first: a transport end, not an exit.
                        Report(new TerminalDisconnected(_socket.CloseStatusDescription is { Length: > 0 } reason ? reason : null));
                        return;
                    }

                    total += result.Count;
                    if (!dropping && total > _limits.MaxMessageBytes)
                    {
                        // Too large to keep: the rest of the message is read and discarded, the memory already used is released.
                        dropping = true;
                        message.SetLength(0);
                        message.Capacity = 0;
                    }

                    if (!dropping)
                    {
                        message.Write(buffer, 0, result.Count);
                        LargestBufferedMessage = Math.Max(LargestBufferedMessage, message.Length);
                    }
                }
                while (!result.EndOfMessage);

                if (dropping)
                {
                    Report(new TerminalFrameDropped(total));
                    continue;
                }

                if (TerminalProtocol.Parse(Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length)) is { } terminalEvent)
                {
                    Report(terminalEvent);
                    if (terminalEvent is TerminalClosed)
                    {
                        return;
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Closed by us.
        }
        catch (Exception ex) when (ex is WebSocketException or IOException or ObjectDisposedException or InvalidOperationException)
        {
            Report(new TerminalDisconnected(_describe(ex)));
        }
    }

    private void Report(TerminalEvent e)
    {
        if (!_closing)
        {
            _onEvent(e);
        }
    }

    /// <summary>Idempotent, bounded shutdown (see the type remarks). Every call returns the same task.</summary>
    public Task CloseAsync()
    {
        lock (_gate)
        {
            if (_closeTask is null)
            {
                _closing = true; // under the lock: StartReceiving cannot start a loop this close would not wait for
                _closeTask = CloseCoreAsync();
            }

            return _closeTask;
        }
    }

    private async Task CloseCoreAsync()
    {
        await Task.Yield(); // the caller holds the lock; the shutdown runs outside it
        _queue.Writer.TryComplete();

        // 1. Frames queued before the close (e.g. a delete) may still go out; then the loop is stopped.
        if (!await WithinAsync(_sendLoop, _limits.DrainTimeout).ConfigureAwait(false))
        {
            _sendCts.Cancel();
            await WithinAsync(_sendLoop, _limits.CloseTimeout).ConfigureAwait(false);
        }

        // 2. The close handshake is itself a send: only when no send is running any more.
        if (_sendLoop.IsCompleted && _socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            using var timeout = new CancellationTokenSource(_limits.CloseTimeout);
            try
            {
                await _socket.CloseOutputAsync(WebSocketCloseStatus.EndpointUnavailable, "going away", timeout.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or ObjectDisposedException or IOException or InvalidOperationException)
            {
                // The peer is gone already.
            }
        }

        // 3. Stop receiving; an abort ends a receive that does not observe the token.
        _receiveCts.Cancel();
        if (!await WithinAsync(_receiveLoop, _limits.CloseTimeout).ConfigureAwait(false))
        {
            _socket.Abort();
            await WithinAsync(_receiveLoop, _limits.CloseTimeout).ConfigureAwait(false);
        }

        if (!_sendLoop.IsCompleted)
        {
            _socket.Abort();
            await WithinAsync(_sendLoop, _limits.CloseTimeout).ConfigureAwait(false);
        }

        // 4. Owned resources go last, token sources only once nothing can use them any more.
        _socket.Dispose();
        if (_sendLoop.IsCompleted && _receiveLoop.IsCompleted)
        {
            _sendCts.Dispose();
            _receiveCts.Dispose();
            ShutdownComplete = true;
        }
    }

    private static async Task<bool> WithinAsync(Task task, TimeSpan limit)
    {
        if (task.IsCompleted)
        {
            return true;
        }

        await Task.WhenAny(task, Task.Delay(limit)).ConfigureAwait(false);
        return task.IsCompleted;
    }

    public ValueTask DisposeAsync() => new(CloseAsync());

    private sealed class PendingFrame(byte[] bytes)
    {
        public byte[] Bytes { get; } = bytes;

        public TaskCompletionSource<TerminalSendResult> Result { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Complete(TerminalSendResult result) => Result.TrySetResult(result);
    }
}
