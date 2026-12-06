using System.IO.Pipelines;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.FileStation;

/// <summary>The DROPEFFECT values Windows reports for a paste.</summary>
[Flags]
public enum PasteEffect
{
    None = 0,
    Copy = 1,
    Move = 2,
    Link = 4,
}

/// <summary>The NAS calls of a paste in Windows (implemented by <see cref="FileStationService"/>; replaced by a fake in tests).</summary>
public interface IExportSource
{
    /// <summary>Lists <paramref name="roots"/> to the last file (<see cref="ExportPlan.BuildAsync"/>).</summary>
    Task<ExportPlan> BuildExportPlanAsync(IReadOnlyList<FileStationItem> roots, CancellationToken cancellationToken);

    /// <summary>The current attributes of <paramref name="paths"/>; a path the NAS no longer has is left out.</summary>
    Task<IReadOnlyList<FileStationItem>> GetItemsAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken);

    /// <summary>Writes the bytes of one file into <paramref name="sink"/>; returns how many were written.</summary>
    Task<long> DownloadFileToStreamAsync(string path, Stream sink, CancellationToken cancellationToken);

    /// <summary>Deletes <paramref name="paths"/> on the NAS and returns the final state of that deletion.</summary>
    Task<OperationSnapshot> DeleteForMoveAsync(IReadOnlyList<string> paths, CancellationToken abort);
}

/// <summary>Timing of a paste in Windows. Chosen values, not measured File Explorer behaviour.</summary>
public sealed record ExportTimings
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// No file asked for and no byte read for this long while files remain: Windows is taken to have stopped (the user cancelled
    /// there, or chose to skip files). Long, because Windows may wait for the user's answer about a file that already exists.
    /// </summary>
    public TimeSpan IdleLimit { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>After the last file of a cut was handed over: how long to wait for Windows to report the paste as completed.</summary>
    public TimeSpan ConfirmWait { get; init; } = TimeSpan.FromMinutes(1);

    public static ExportTimings Default { get; } = new();
}

/// <summary>An item of the NAS that Windows did not receive because of its name or place (<see cref="ExportSkipReason"/>).</summary>
public sealed class ExportSkippedException(ExportSkipReason reason, string path) : Exception($"Not handed over: {reason}.")
{
    public ExportSkipReason Reason { get; } = reason;

    public string Path { get; } = path;
}

/// <summary>
/// Items copied or cut in the program and offered to Windows through the clipboard. The listing of the items to the last file starts at
/// once (<see cref="Plan"/>), so a paste in File Explorer finds the description ready. Each paste that reads files is one operation of
/// the session: it records every byte handed over, checks each file against its size on the NAS, and ends when Windows reports the paste
/// as completed, when every file was handed over, or when Windows stops asking. After a cut, the originals on the NAS are deleted only
/// when Windows reported the paste of a move as completed, only those handed over completely, and only when the NAS shows them unchanged.
/// Methods are called by the thread that owns the clipboard; <see cref="Dispose"/> may come from any thread.
/// </summary>
public sealed class ClipboardExport : IDisposable
{
    private readonly IExportSource _source;
    private readonly OperationRegistry _registry;
    private readonly ExportTimings _timings;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly object _lock = new();
    private ExportSession? _current;
    private bool _disposed;

    public ClipboardExport(IExportSource source, OperationRegistry registry, IReadOnlyList<FileStationItem> items, bool move, ExportTimings? timings = null)
    {
        _source = source ?? throw new ArgumentNullException(nameof(source));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
        {
            throw new ArgumentException("Nothing to copy.", nameof(items));
        }

        _timings = timings ?? ExportTimings.Default;
        Items = items.ToArray();
        Move = move;
        var token = _lifetime.Token;
        Plan = Task.Run(() => _source.BuildExportPlanAsync(Items, token), token);
    }

    /// <summary>The items as they were selected.</summary>
    public IReadOnlyList<FileStationItem> Items { get; }

    public IReadOnlyList<string> Paths => Items.Select(i => i.Path).ToList();

    /// <summary>True for a cut: the originals are deleted after a completed paste (on the NAS or in Windows).</summary>
    public bool Move { get; }

    /// <summary>The listing of the items for Windows; it fails as a whole when a part could not be listed.</summary>
    public Task<ExportPlan> Plan { get; }

    public PasteEffect PreferredEffect => Move ? PasteEffect.Move : PasteEffect.Copy;

    /// <summary>The operation of the paste that is running or ran last, or null before Windows asked for any file.</summary>
    public TrackedOperation? CurrentOperation
    {
        get
        {
            lock (_lock)
            {
                return _current?.Operation;
            }
        }
    }

    /// <summary>The plan, waiting for the listing if it is still running. Throws the failure of the listing.</summary>
    public ExportPlan WaitForPlan()
    {
        try
        {
            return Plan.WaitAsync(_lifetime.Token).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException) when (_lifetime.IsCancellationRequested)
        {
            throw new ObjectDisposedException(nameof(ClipboardExport));
        }
    }

    /// <summary>
    /// Windows asks for the content of file <paramref name="index"/> of the plan: the transfer starts, inside the operation of this paste
    /// (started now if none is open). Throws when the index is not a file of the plan or no operation could start.
    /// </summary>
    public ExportFileReader OpenFile(int index)
    {
        var plan = WaitForPlan();
        if (index < 0 || index >= plan.Entries.Count || plan.Entries[index].IsDirectory)
        {
            throw new ArgumentOutOfRangeException(nameof(index));
        }

        var session = EnsureSession(plan) ?? throw new InvalidOperationException("The paste could not start as an operation of the session.");
        return session.Open(index);
    }

    /// <summary>Windows started a paste (asynchronous extraction): its operation starts, even if it asks for no file (only folders).</summary>
    public void ReportPasteStarted()
    {
        if (Plan.IsCompletedSuccessfully)
        {
            EnsureSession(Plan.Result);
        }
    }

    /// <summary>Windows reported what the paste did (CFSTR_PERFORMEDDROPEFFECT); the end of the paste is reported separately.</summary>
    public void ReportPerformedEffect(PasteEffect effect) => Open()?.SetEffect(effect);

    /// <summary>
    /// Windows reported the end of the paste: CFSTR_PASTESUCCEEDED (<paramref name="succeeded"/> true) or the end of an asynchronous
    /// extraction with its result. A paste that read no file (only folders) has its operation started and ended here.
    /// </summary>
    public void ReportPasteEnded(bool succeeded, PasteEffect effect)
    {
        var session = Open();
        if (session is null && Plan.IsCompletedSuccessfully && Plan.Result.FileCount == 0)
        {
            session = EnsureSession(Plan.Result);
        }

        session?.End(succeeded, effect);
    }

    private ExportSession? Open()
    {
        lock (_lock)
        {
            return _current is { IsOpen: true } open ? open : null;
        }
    }

    private ExportSession? EnsureSession(ExportPlan plan)
    {
        lock (_lock)
        {
            if (_disposed)
            {
                return null;
            }

            if (_current is { IsOpen: true } open)
            {
                return open;
            }
        }

        var session = new ExportSession(this, plan);
        var kind = Move ? OperationKind.MoveToComputer : OperationKind.CopyToComputer;
        var resources = Paths.Select(p => Move ? OperationResource.NasWrite(p) : OperationResource.NasRead(p));
        var request = new OperationRequest(new OperationTarget(kind, Paths, null, resources), new ExportWork(session));
        var start = _registry.TryStart(request, allowOverUncertain: !Move);
        if (start.Operation is not { } operation)
        {
            return null;
        }

        lock (_lock)
        {
            session.Operation = operation;
            if (_disposed)
            {
                session.Stop();
                return null;
            }

            _current = session;
            return session;
        }
    }

    /// <summary>The clipboard no longer holds these items, or the session ends: a running paste is stopped, the listing cancelled.</summary>
    public void Dispose()
    {
        ExportSession? session;
        lock (_lock)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            session = _current;
        }

        _lifetime.Cancel();
        session?.Stop();
    }

    /// <summary>One paste in Windows: the state of every file of the plan, from the first request to the end of the paste.</summary>
    internal sealed class ExportSession
    {
        private const byte NotRequested = 0;
        private const byte Reading = 1;
        private const byte Delivered = 2;
        private const byte FailedState = 3;

        private readonly ClipboardExport _owner;
        private readonly object _lock = new();
        private readonly byte[] _state;
        private readonly long[] _bytes;
        private readonly Exception?[] _errors;
        private readonly List<ExportFileReader> _readers = [];
        private readonly CancellationTokenSource _stop = new();
        private TaskCompletionSource _wake = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private DateTimeOffset _activity = DateTimeOffset.MinValue;
        private DateTimeOffset? _allDeliveredAt;
        private bool _ended;
        private bool? _pasteSucceeded;
        private PasteEffect _effect;
        private string? _currentName;

        public ExportSession(ClipboardExport owner, ExportPlan plan)
        {
            _owner = owner;
            Plan = plan;
            _state = new byte[plan.Entries.Count];
            _bytes = new long[plan.Entries.Count];
            _errors = new Exception?[plan.Entries.Count];
        }

        public ExportPlan Plan { get; }

        public TrackedOperation? Operation { get; set; }

        public bool Move => _owner.Move;

        public ExportTimings Timings => _owner._timings;

        public IExportSource Source => _owner._source;

        public bool IsOpen
        {
            get
            {
                lock (_lock)
                {
                    return !_ended;
                }
            }
        }

        public Task WakeTask
        {
            get
            {
                lock (_lock)
                {
                    return _wake.Task;
                }
            }
        }

        public ExportFileReader Open(int index)
        {
            var entry = Plan.Entries[index];
            lock (_lock)
            {
                if (_ended)
                {
                    throw new InvalidOperationException("The paste has ended.");
                }

                _state[index] = Reading;
                _bytes[index] = 0;
                _errors[index] = null;
                _currentName = entry.RelativePath;
                _activity = Now;
            }

            var reader = new ExportFileReader(this, index, entry, _stop.Token);
            lock (_lock)
            {
                _readers.Add(reader);
            }

            Wake();
            if (entry.Size == 0)
            {
                reader.ConfirmEmpty(); // Windows may never read a file that has no bytes
            }

            return reader;
        }

        private DateTimeOffset Now => _owner._registry.Time.GetUtcNow();

        public void Progress(int index, long bytes)
        {
            lock (_lock)
            {
                _bytes[index] = bytes;
                _activity = Now;
            }
        }

        public void MarkDelivered(int index)
        {
            lock (_lock)
            {
                if (_state[index] == Reading)
                {
                    _state[index] = Delivered;
                }

                _activity = Now;
            }

            Wake();
        }

        public void MarkFailed(int index, Exception error)
        {
            lock (_lock)
            {
                if (_state[index] == Reading)
                {
                    _state[index] = FailedState;
                    _errors[index] = error;
                }

                _activity = Now;
            }

            Wake();
        }

        public void SetEffect(PasteEffect effect)
        {
            lock (_lock)
            {
                _effect |= effect;
            }
        }

        public void End(bool succeeded, PasteEffect effect)
        {
            lock (_lock)
            {
                _pasteSucceeded = succeeded && _pasteSucceeded != false;
                _effect |= effect;
            }

            Wake();
        }

        /// <summary>Stops every transfer of this paste: a Windows read that follows fails.</summary>
        public void Stop()
        {
            try
            {
                _stop.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // ended already
            }

            Wake();
        }

        public CancellationToken Stopping => _stop.Token;

        private void Wake()
        {
            TaskCompletionSource wake;
            lock (_lock)
            {
                wake = _wake;
                _wake = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            }

            wake.TrySetResult();
        }

        /// <summary>True when the paste is over (see <see cref="ClipboardExport"/>); false while it may go on.</summary>
        public bool ShouldEnd(DateTimeOffset now)
        {
            lock (_lock)
            {
                if (_stop.IsCancellationRequested || _pasteSucceeded is not null)
                {
                    return true;
                }

                if (_activity == DateTimeOffset.MinValue)
                {
                    _activity = now;
                }

                var allDelivered = true;
                for (var i = 0; i < _state.Length; i++)
                {
                    if (!Plan.Entries[i].IsDirectory && _state[i] != Delivered)
                    {
                        allDelivered = false;
                        break;
                    }
                }

                if (allDelivered)
                {
                    if (!Move)
                    {
                        return true;
                    }

                    _allDeliveredAt ??= now;
                    if (now - _allDeliveredAt.Value >= Timings.ConfirmWait)
                    {
                        return true;
                    }
                }

                return now - _activity >= Timings.IdleLimit;
            }
        }

        public OperationProgress Progress()
        {
            lock (_lock)
            {
                long done = 0;
                var files = 0;
                for (var i = 0; i < _state.Length; i++)
                {
                    if (Plan.Entries[i].IsDirectory)
                    {
                        continue;
                    }

                    done += _state[i] == Delivered ? Plan.Entries[i].Size : _bytes[i];
                    files += _state[i] == Delivered ? 1 : 0;
                }

                var total = Plan.TotalBytes;
                return new OperationProgress(total > 0 ? Math.Clamp((double)done / total, 0, 1) : null, done, total, files, Plan.FileCount, _currentName);
            }
        }

        /// <summary>Ends the paste: no more transfers, the open ones are stopped. Returns the per-item results and what Windows reported.</summary>
        public (List<OperationItemResult> Items, Exception? Error, bool? Succeeded, PasteEffect Effect, bool[] DeliveredFiles) Close()
        {
            List<ExportFileReader> readers;
            lock (_lock)
            {
                _ended = true;
                readers = [.. _readers];
                _readers.Clear();
            }

            Stop();
            foreach (var reader in readers)
            {
                reader.Dispose();
            }

            lock (_lock)
            {
                var items = new List<OperationItemResult>();
                var delivered = new bool[_state.Length];
                Exception? first = null;
                for (var i = 0; i < _state.Length; i++)
                {
                    var entry = Plan.Entries[i];
                    if (entry.IsDirectory)
                    {
                        continue;
                    }

                    delivered[i] = _state[i] == Delivered;
                    var outcome = _state[i] switch
                    {
                        Delivered => OperationItemOutcome.Succeeded,
                        FailedState => OperationItemOutcome.Failed,
                        Reading => OperationItemOutcome.Interrupted,
                        _ => OperationItemOutcome.NotAttempted,
                    };
                    first ??= _errors[i];
                    items.Add(new OperationItemResult(entry.RelativePath, outcome, _errors[i]));
                }

                foreach (var skip in Plan.Skipped)
                {
                    items.Add(new OperationItemResult(skip.NasPath, OperationItemOutcome.Skipped, new ExportSkippedException(skip.Reason, skip.NasPath)));
                }

                return (items, first, _pasteSucceeded, _effect, delivered);
            }
        }
    }

    /// <summary>The operation of one paste: it waits for the end of the paste, then reports it and, after a cut, deletes the originals.</summary>
    private sealed class ExportWork(ExportSession session) : OperationWork
    {
        public override async Task<OperationResult> RunAsync(OperationControl control)
        {
            control.MarkSent();
            using (control.Stopping.Register(session.Stop))
            {
                while (!session.ShouldEnd(control.Time.GetUtcNow()))
                {
                    var wake = session.WakeTask;
                    try
                    {
                        await Task.WhenAny(wake, Task.Delay(session.Timings.PollInterval, control.Time, control.Stopping)).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        // the next check ends the paste
                    }

                    control.ReportProgress(session.Progress());
                }
            }

            control.ReportProgress(session.Progress());
            var (items, error, succeeded, effect, delivered) = session.Close();
            var end = control.Aborted ? ItemRunEnd.Aborted : control.CancelRequested ? ItemRunEnd.Cancelled : ItemRunEnd.Completed;
            var result = OperationResult.FromItems(items, end, error);
            if (!session.Move)
            {
                return result;
            }

            var removal = succeeded == true && effect.HasFlag(PasteEffect.Move) && end == ItemRunEnd.Completed
                ? await RemoveOriginalsAsync(delivered, control).ConfigureAwait(false)
                : SourceRemoval.From(0, session.Plan.Roots.Select(r =>
                    new OperationItemResult(r, OperationItemOutcome.NotAttempted, new SourceKeptException(SourceKeptReason.PasteNotConfirmed, r))).ToList());
            return result with { Removal = removal };
        }

        /// <summary>
        /// Deletes the items handed over completely (<see cref="ExportPlan.RemovableAfter"/>), after a new listing showed them unchanged
        /// (<see cref="ExportPlan.UnchangedSince"/>). Everything else stays on the NAS; the per-item results already name what was not
        /// handed over, and the removal names what was handed over but kept, with its reason.
        /// </summary>
        private async Task<SourceRemoval> RemoveOriginalsAsync(bool[] delivered, OperationControl control)
        {
            var plan = session.Plan;
            var kept = new List<OperationItemResult>();
            var removable = plan.RemovableAfter(i => delivered[i]);
            if (removable.Count == 0)
            {
                return SourceRemoval.From(0, kept);
            }

            IReadOnlyList<string> unchanged;
            try
            {
                var current = await session.Source.GetItemsAsync(removable, control.Abort).ConfigureAwait(false);
                var now = await session.Source.BuildExportPlanAsync(current, control.Abort).ConfigureAwait(false);
                unchanged = plan.UnchangedSince(removable, now);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                kept.AddRange(removable.Select(p => Kept(p, SourceKeptReason.NotConfirmedOnNas, ex)));
                return SourceRemoval.From(0, kept, ex);
            }

            kept.AddRange(removable.Except(unchanged, StringComparer.Ordinal).Select(p => Kept(p, SourceKeptReason.ChangedSinceTransfer)));
            if (unchanged.Count == 0)
            {
                return SourceRemoval.From(0, kept);
            }

            var deletion = await session.Source.DeleteForMoveAsync(unchanged, control.Abort).ConfigureAwait(false);
            return deletion.State switch
            {
                OperationState.Succeeded => SourceRemoval.From(unchanged.Count, kept),
                OperationState.Failed => SourceRemoval.From(0, [.. kept, .. unchanged.Select(p => Kept(p, SourceKeptReason.DeleteFailed, deletion.Error))], deletion.Error),
                OperationState.PartiallySucceeded when deletion.ItemsReported =>
                    SourceRemoval.From(
                        deletion.CountItems(OperationItemOutcome.Succeeded),
                        [.. kept, .. deletion.Items.Where(i => i.Outcome != OperationItemOutcome.Succeeded).Select(i => Kept(i.Name, SourceKeptReason.DeleteFailed, i.Error))],
                        deletion.Error),
                _ => new SourceRemoval(RemovalOutcome.Unknown, 0, kept, deletion.Error),
            };
        }

        private static OperationItemResult Kept(string path, SourceKeptReason reason, Exception? inner = null) =>
            new(path, OperationItemOutcome.NotAttempted, new SourceKeptException(reason, path, inner));
    }
}

/// <summary>
/// The content of one file as Windows reads it: the bytes stream from the NAS through a bounded buffer while Windows reads them. A file
/// counts as handed over only when exactly its size arrived and the NAS ended the transfer without an error; a shorter, longer or failed
/// transfer makes the read fail, so Windows never keeps a cut file as if it were complete.
/// </summary>
public sealed class ExportFileReader : IDisposable
{
    /// <summary>Most bytes buffered ahead of Windows (chosen).</summary>
    private const long BufferAhead = 4L << 20;

    private readonly ClipboardExport.ExportSession _session;
    private readonly int _index;
    private readonly Pipe _pipe = new(new PipeOptions(pauseWriterThreshold: BufferAhead, resumeWriterThreshold: BufferAhead / 2, useSynchronizationContext: false));
    private readonly Stream _content;
    private readonly CancellationTokenSource _cancel;
    private readonly Task<long> _download;
    private long _read;
    private bool _done;
    private Exception? _failure;

    internal ExportFileReader(ClipboardExport.ExportSession session, int index, ExportEntry entry, CancellationToken stop)
    {
        _session = session;
        _index = index;
        Entry = entry;
        _cancel = CancellationTokenSource.CreateLinkedTokenSource(stop);
        _content = _pipe.Reader.AsStream();
        var token = _cancel.Token;
        _download = Task.Run(async () =>
        {
            Exception? error = null;
            long written = 0;
            try
            {
                written = await session.Source.DownloadFileToStreamAsync(entry.NasPath, _pipe.Writer.AsStream(leaveOpen: true), token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                error = ex;
            }

            await _pipe.Writer.CompleteAsync(error).ConfigureAwait(false);
            return error is null ? written : -1;
        });
    }

    public ExportEntry Entry { get; }

    /// <summary>Bytes handed over so far.</summary>
    public long Position => _read;

    /// <summary>
    /// Fills <paramref name="buffer"/> as far as the file goes (a short count means the end of the file); 0 after the end. Blocks until the
    /// bytes arrive. Throws when the transfer failed, was stopped, or did not end at the size the NAS listed.
    /// </summary>
    public int Read(Span<byte> buffer)
    {
        if (_failure is not null)
        {
            throw new IOException("The transfer of this file failed.", _failure);
        }

        var filled = 0;
        try
        {
            while (!_done && filled < buffer.Length)
            {
                if (_read == Entry.Size)
                {
                    ConfirmEnd();
                    break;
                }

                var want = (int)Math.Min(buffer.Length - filled, Entry.Size - _read);
                var n = _content.Read(buffer.Slice(filled, want));
                if (n == 0)
                {
                    throw new TransferIntegrityException($"Incomplete transfer: expected {Entry.Size} bytes, received {_read}.", Entry.Size, _read);
                }

                filled += n;
                _read += n;
                _session.Progress(_index, _read);
            }

            if (!_done && _read == Entry.Size)
            {
                ConfirmEnd(); // the last bytes are handed over only together with the proof that nothing follows
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failure = ex;
            _session.MarkFailed(_index, ex);
            throw;
        }

        return filled;
    }

    /// <summary>A file of 0 bytes: confirmed from the end of its transfer, without waiting for a read.</summary>
    internal void ConfirmEmpty()
    {
        try
        {
            ConfirmEnd();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _failure = ex;
            _session.MarkFailed(_index, ex);
        }
    }

    /// <summary>Every listed byte arrived: the transfer must end here, without an error and without another byte.</summary>
    private void ConfirmEnd()
    {
        Span<byte> probe = stackalloc byte[1];
        if (_content.Read(probe) != 0)
        {
            throw new TransferIntegrityException($"Too long transfer: expected {Entry.Size} bytes, received more.", Entry.Size, _read + 1);
        }

        var written = _download.GetAwaiter().GetResult();
        if (written != Entry.Size)
        {
            throw new TransferIntegrityException($"Incomplete transfer: expected {Entry.Size} bytes, received {written}.", Entry.Size, written);
        }

        _done = true;
        _session.MarkDelivered(_index);
    }

    /// <summary>
    /// Stops the transfer. The buffer is not closed here: Windows may be inside <see cref="Read"/> on another thread, and the stopped transfer
    /// ends that read with an error.
    /// </summary>
    public void Dispose()
    {
        try
        {
            _cancel.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // stopped already
        }
    }
}
