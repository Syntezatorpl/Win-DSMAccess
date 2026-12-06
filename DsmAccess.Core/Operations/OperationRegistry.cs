namespace DsmAccess.Core.Operations;

/// <summary>
/// The work of one operation. <see cref="RunAsync"/> runs once; it must never send again a mutation that may have reached the NAS.
/// Reconciliation only reads.
/// </summary>
public abstract class OperationWork
{
    public abstract Task<OperationResult> RunAsync(OperationControl control);

    /// <summary>True when <see cref="ReconcileAsync"/> can check an operation whose outcome is unknown (a NAS task with an id).</summary>
    public virtual bool CanReconcile(OperationSnapshot snapshot) => false;

    /// <summary>Reads the current state again without replaying the mutation; may resume following a task that is still running.</summary>
    public virtual Task<OperationResult> ReconcileAsync(OperationControl control) =>
        Task.FromResult(OperationResult.Unknown(control.Current.Reason, control.Current.Error));

    /// <summary>A work given as a delegate (tests, simple callers).</summary>
    public static OperationWork FromDelegate(Func<OperationControl, Task<OperationResult>> run) => new DelegateWork(run);

    private sealed class DelegateWork(Func<OperationControl, Task<OperationResult>> run) : OperationWork
    {
        public override Task<OperationResult> RunAsync(OperationControl control) => run(control);
    }
}

/// <summary>An operation ready to be registered: its frozen target and its work.</summary>
public sealed record OperationRequest(OperationTarget Target, OperationWork Work);

/// <summary>What a run of an <see cref="OperationWork"/> can see and report.</summary>
public sealed class OperationControl : IDisposable
{
    private readonly TrackedOperation _operation;
    private readonly CancellationTokenSource _stopping;

    internal OperationControl(TrackedOperation operation, CancellationToken cancellation, CancellationToken abort, TimeProvider time)
    {
        _operation = operation;
        Cancellation = cancellation;
        Abort = abort;
        Time = time;
        _stopping = CancellationTokenSource.CreateLinkedTokenSource(cancellation, abort);
    }

    /// <summary>Signalled when the user asks to cancel.</summary>
    public CancellationToken Cancellation { get; }

    /// <summary>Signalled when the session ends: transfers abort, NAS tasks are no longer followed (and are not stopped).</summary>
    public CancellationToken Abort { get; }

    /// <summary>Either of the two.</summary>
    public CancellationToken Stopping => _stopping.Token;

    public bool CancelRequested => Cancellation.IsCancellationRequested;

    public bool Aborted => Abort.IsCancellationRequested;

    public TimeProvider Time { get; }

    public OperationSnapshot Current => _operation.Snapshot;

    /// <summary>About to send the first request: Queued becomes Running (a pending cancellation request stays visible).</summary>
    public void MarkSent() => _operation.MarkSent();

    /// <summary>A reconciliation found the task still running: the operation is followed again.</summary>
    public void MarkResumed() => _operation.MarkResumed();

    public void ReportTaskId(string taskId) => _operation.ReportTaskId(taskId);

    /// <summary>Cheap and thread-safe; raises no event (views poll <see cref="TrackedOperation.Snapshot"/>).</summary>
    public void ReportProgress(OperationProgress progress) => _operation.ReportProgress(progress, Time.GetUtcNow());

    public void Dispose() => _stopping.Dispose();
}

public enum OperationStartRefusal
{
    None,

    /// <summary>An active operation works on an overlapping resource: a second start is refused.</summary>
    ConflictActive,

    /// <summary>
    /// An earlier operation on an overlapping resource has an unknown outcome (it may still be running on the NAS); the caller may start
    /// anyway after asking the user.
    /// </summary>
    ConflictUncertain,

    /// <summary>The session is ending.</summary>
    ShuttingDown,
}

public sealed record OperationStartResult(TrackedOperation? Operation, OperationStartRefusal Refusal, TrackedOperation? Conflict = null);

/// <summary>
/// The authoritative list of the operations of one session. Operations belong to the session, not to the window that started
/// them: closing a preview or a module neither cancels nor forgets them. A start that overlaps an active operation is refused, so the
/// same work cannot run twice. <see cref="ShutdownAsync"/> ends the session: transfers abort, NAS tasks are no longer followed.
/// </summary>
public sealed class OperationRegistry : IDisposable
{
    private readonly object _lock = new();
    private readonly List<TrackedOperation> _operations = [];
    private readonly CancellationTokenSource _shutdown = new();
    private int _nextId;
    private bool _shuttingDown;

    public OperationRegistry(TimeProvider? time = null) => Time = time ?? TimeProvider.System;

    public TimeProvider Time { get; }

    /// <summary>Raised on the thread of the change when an operation is added or changes state (not for progress).</summary>
    public event EventHandler<TrackedOperation>? Changed;

    /// <summary>Raised on the thread of the change when a run of an operation ended.</summary>
    public event EventHandler<TrackedOperation>? Settled;

    public bool IsShuttingDown
    {
        get
        {
            lock (_lock)
            {
                return _shuttingDown;
            }
        }
    }

    /// <summary>Every operation of the session, oldest first.</summary>
    public IReadOnlyList<TrackedOperation> Operations
    {
        get
        {
            lock (_lock)
            {
                return _operations.ToArray();
            }
        }
    }

    public IReadOnlyList<TrackedOperation> Active => Operations.Where(o => o.Snapshot.IsActive).ToArray();

    internal CancellationToken ShutdownToken => _shutdown.Token;

    /// <summary>
    /// Registers and starts an operation, unless it overlaps an active one (or, without <paramref name="allowOverUncertain"/>, one whose
    /// outcome is unknown). The work starts on the calling thread and continues wherever its awaits complete.
    /// </summary>
    public OperationStartResult TryStart(OperationRequest request, bool allowOverUncertain = false)
    {
        ArgumentNullException.ThrowIfNull(request);
        TrackedOperation operation;
        lock (_lock)
        {
            if (_shuttingDown)
            {
                return new OperationStartResult(null, OperationStartRefusal.ShuttingDown);
            }

            foreach (var existing in _operations)
            {
                var snapshot = existing.Snapshot;
                if (!snapshot.Target.ConflictsWith(request.Target))
                {
                    continue;
                }

                if (snapshot.IsActive)
                {
                    return new OperationStartResult(null, OperationStartRefusal.ConflictActive, existing);
                }

                if (snapshot.State == OperationState.OutcomeUnknown && !allowOverUncertain)
                {
                    return new OperationStartResult(null, OperationStartRefusal.ConflictUncertain, existing);
                }
            }

            operation = new TrackedOperation(this, ++_nextId, request.Target, request.Work, Time.GetUtcNow());
            _operations.Add(operation);
        }

        RaiseChanged(operation);
        operation.Start();
        return new OperationStartResult(operation, OperationStartRefusal.None);
    }

    /// <summary>
    /// Ends the session's operations: new starts are refused, transfers are aborted, NAS tasks are no longer followed (no stop is sent).
    /// Waits at most <paramref name="grace"/> for the runs to record their outcome.
    /// </summary>
    public async Task ShutdownAsync(TimeSpan grace)
    {
        Task[] running;
        lock (_lock)
        {
            _shuttingDown = true;
            running = _operations.Select(o => o.CurrentRun).OfType<Task>().ToArray();
        }

        _shutdown.Cancel();
        try
        {
            await Task.WhenAll(running).WaitAsync(grace, Time).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            // A run that ignores the abort keeps its last state; the session is over anyway.
        }
    }

    internal void RaiseChanged(TrackedOperation operation) => Changed?.Invoke(this, operation);

    internal void RaiseSettled(TrackedOperation operation)
    {
        Changed?.Invoke(this, operation);
        Settled?.Invoke(this, operation);
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _shuttingDown = true;
        }

        _shutdown.Cancel();
        _shutdown.Dispose();
    }
}

/// <summary>One registered operation. Thread-safe; its <see cref="Snapshot"/> is the single source of truth for every view.</summary>
public sealed class TrackedOperation
{
    private readonly object _lock = new();
    private readonly OperationRegistry _registry;
    private readonly OperationWork _work;
    private OperationSnapshot _snapshot;
    private OperationProgress? _progress;
    private DateTimeOffset? _progressAt;
    private CancellationTokenSource? _cancel;
    private Task<OperationSnapshot>? _run;

    internal TrackedOperation(OperationRegistry registry, int id, OperationTarget target, OperationWork work, DateTimeOffset now)
    {
        _registry = registry;
        _work = work;
        Id = id;
        Target = target;
        _snapshot = new OperationSnapshot { Id = id, Target = target, State = OperationState.Queued, CreatedAt = now };
    }

    public int Id { get; }

    public OperationTarget Target { get; }

    public OperationSnapshot Snapshot
    {
        get
        {
            lock (_lock)
            {
                return _progress is null ? _snapshot : _snapshot with { Progress = _progress, ProgressAt = _progressAt };
            }
        }
    }

    /// <summary>True while a cancellation can be requested (queued or running, not requested yet).</summary>
    public bool CanCancel
    {
        get
        {
            lock (_lock)
            {
                return _cancel is not null && _snapshot.State is OperationState.Queued or OperationState.Running;
            }
        }
    }

    /// <summary>True when the outcome is unknown and the work can read the state again (a NAS task with an id).</summary>
    public bool CanReconcile
    {
        get
        {
            // Lock order: the registry lock may take an operation lock, never the reverse.
            if (_registry.IsShuttingDown)
            {
                return false;
            }

            lock (_lock)
            {
                return _run is null && _snapshot.State == OperationState.OutcomeUnknown && _work.CanReconcile(_snapshot);
            }
        }
    }

    internal Task? CurrentRun
    {
        get
        {
            lock (_lock)
            {
                return _run;
            }
        }
    }

    /// <summary>Completes with the final snapshot of the current run (immediately when none is running).</summary>
    public Task<OperationSnapshot> WhenSettledAsync()
    {
        lock (_lock)
        {
            return _run ?? Task.FromResult(Snapshot);
        }
    }

    /// <summary>
    /// Asks the work to cancel: the state becomes <see cref="OperationState.CancelRequested"/> until the work confirms how it ended.
    /// Returns false when the operation cannot be cancelled (ended, or already requested).
    /// </summary>
    public bool RequestCancel()
    {
        CancellationTokenSource cancel;
        lock (_lock)
        {
            if (_cancel is null || _snapshot.State is not (OperationState.Queued or OperationState.Running))
            {
                return false;
            }

            cancel = _cancel;
            _snapshot = _snapshot with { State = OperationState.CancelRequested, CancelWasRequested = true };
        }

        _registry.RaiseChanged(this);
        try
        {
            cancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The run ended at the same moment; its outcome stands.
        }

        return true;
    }

    /// <summary>Starts an explicit reconciliation (a read of the NAS task); false when it is not possible now.</summary>
    public bool Reconcile()
    {
        if (_registry.IsShuttingDown)
        {
            return false;
        }

        (CancellationTokenSource Cancel, TaskCompletionSource<OperationSnapshot> Settled) run;
        lock (_lock)
        {
            if (_run is not null || _snapshot.State != OperationState.OutcomeUnknown || !_work.CanReconcile(_snapshot))
            {
                return false;
            }

            _snapshot = _snapshot with { Checking = true };
            run = Reserve();
        }

        _registry.RaiseChanged(this);
        Launch(_work.ReconcileAsync, run.Cancel, run.Settled);
        return true;
    }

    internal void Start()
    {
        (CancellationTokenSource Cancel, TaskCompletionSource<OperationSnapshot> Settled) run;
        lock (_lock)
        {
            run = Reserve();
        }

        Launch(_work.RunAsync, run.Cancel, run.Settled);
    }

    /// <summary>Under the lock: marks a run as started, so no second run can begin.</summary>
    private (CancellationTokenSource, TaskCompletionSource<OperationSnapshot>) Reserve()
    {
        var cancel = new CancellationTokenSource();
        var settled = new TaskCompletionSource<OperationSnapshot>();
        _cancel = cancel;
        _run = settled.Task;
        return (cancel, settled);
    }

    private void Launch(Func<OperationControl, Task<OperationResult>> body, CancellationTokenSource cancel, TaskCompletionSource<OperationSnapshot> settled)
    {
        CancellationTokenSource abort;
        try
        {
            abort = CancellationTokenSource.CreateLinkedTokenSource(_registry.ShutdownToken);
        }
        catch (ObjectDisposedException)
        {
            abort = new CancellationTokenSource();
            abort.Cancel();
        }

        _ = RunAsync(body, cancel, abort, settled);
    }

    private async Task RunAsync(
        Func<OperationControl, Task<OperationResult>> body, CancellationTokenSource cancel, CancellationTokenSource abort, TaskCompletionSource<OperationSnapshot> settled)
    {
        OperationResult result;
        using (var control = new OperationControl(this, cancel.Token, abort.Token, _registry.Time))
        {
            try
            {
                result = await body(control).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // A defect of the work, not a NAS answer: nothing proves what happened.
                result = OperationResult.Unknown(OperationReason.InternalError, ex);
            }
        }

        OperationSnapshot final;
        lock (_lock)
        {
            var progress = _progress ?? _snapshot.Progress;
            _snapshot = _snapshot with
            {
                State = result.State,
                Reason = result.Reason,
                Error = result.Error,
                Items = result.Items ?? _snapshot.Items,
                ItemsReported = result.Items is null ? _snapshot.ItemsReported : result.ItemsReported,
                Progress = progress,
                ProgressAt = _progressAt ?? _snapshot.ProgressAt,
                EndedAt = _registry.Time.GetUtcNow(),
                Checking = false,
                Removal = result.Removal ?? _snapshot.Removal,
            };
            final = _snapshot;
            _cancel = null;
            _run = null;
        }

        cancel.Dispose();
        abort.Dispose();
        _registry.RaiseSettled(this);
        settled.TrySetResult(final);
    }

    internal void MarkSent()
    {
        bool changed;
        lock (_lock)
        {
            changed = _snapshot.State == OperationState.Queued || !_snapshot.Sent;
            _snapshot = _snapshot with
            {
                State = _snapshot.State == OperationState.Queued ? OperationState.Running : _snapshot.State,
                Sent = true,
            };
        }

        if (changed)
        {
            _registry.RaiseChanged(this);
        }
    }

    internal void MarkResumed()
    {
        lock (_lock)
        {
            if (!_snapshot.Checking)
            {
                return;
            }

            _snapshot = _snapshot with { State = OperationState.Running, Reason = OperationReason.None, Error = null, Checking = false, EndedAt = null };
        }

        _registry.RaiseChanged(this);
    }

    internal void ReportTaskId(string taskId)
    {
        lock (_lock)
        {
            _snapshot = _snapshot with { TaskId = taskId };
        }

        _registry.RaiseChanged(this);
    }

    internal void ReportProgress(OperationProgress progress, DateTimeOffset at)
    {
        lock (_lock)
        {
            _progress = progress;
            _progressAt = at;
        }
    }
}
