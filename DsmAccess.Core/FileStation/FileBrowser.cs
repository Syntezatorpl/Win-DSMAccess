using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;

namespace DsmAccess.Core.FileStation;

/// <summary>One requested location: immutable, numbered. Path null is the list of shared folders.</summary>
public sealed record FileBrowserRequest(long Generation, string? Path, int Offset, string? FocusName);

/// <summary>
/// The committed (displayed) state: one folder page and everything derived from it. Title, path box, list, paging and the context of
/// every action come from this object only, so they always agree.
/// </summary>
public sealed record FileBrowserView(long Generation, string? Path, int Offset, int Total, IReadOnlyList<FileStationItem> Items, string? FocusName)
{
    public bool IsShareList => Path is null;
    public bool HasPrevious => Offset > 0;
    public bool HasNext => Offset + Items.Count < Total;
}

public enum FileBrowserOutcome
{
    /// <summary>The request was the latest one and is now the displayed view.</summary>
    Committed,

    /// <summary>A newer request (or closing) replaced it; its result was thrown away and nothing changed.</summary>
    Discarded,

    /// <summary>The latest request failed; the previously displayed view (if any) is unchanged.</summary>
    Failed,

    /// <summary>Nothing was requested (e.g. a page change while another folder is loading, or past the last page).</summary>
    Ignored,
}

public sealed record FileBrowserLoadResult(FileBrowserOutcome Outcome, FileBrowserRequest? Request, FileBrowserView? View, Exception? Error = null);

/// <summary>
/// Separates desired navigation from the committed view. Every navigation, page change or refresh creates a new numbered
/// <see cref="FileBrowserRequest"/> and cancels the previous load; only the result of the newest request is committed, as one new
/// <see cref="FileBrowserView"/>. A failed newest request leaves the previous view in place; when there is none, <see cref="Committed"/>
/// stays null and the caller shows an explicit unavailable state. After <see cref="Dispose"/> every pending result is discarded.
/// Continuations keep the caller's context (no ConfigureAwait(false) on the commit path), so on the UI thread a commit and the rendering
/// that follows it happen in the same turn of the message loop.
/// </summary>
public sealed class FileBrowserNavigator : IDisposable
{
    private readonly Func<string?, int, int, CancellationToken, Task<FileStationPage>> _load;
    private readonly object _gate = new();
    private long _generation;
    private CancellationTokenSource? _pending;
    private FileBrowserRequest? _desired;
    private FileBrowserView? _committed;
    private bool _disposed;

    /// <param name="load">Lists one page: (path or null for the shares, offset, limit, token).</param>
    public FileBrowserNavigator(Func<string?, int, int, CancellationToken, Task<FileStationPage>> load, int pageSize)
    {
        _load = load ?? throw new ArgumentNullException(nameof(load));
        PageSize = pageSize > 0 ? pageSize : throw new ArgumentOutOfRangeException(nameof(pageSize));
    }

    public static FileBrowserNavigator For(FileStationService service, int pageSize) =>
        new((path, offset, limit, token) => path is null
            ? service.ListSharesAsync(offset, limit, token)
            : service.ListAsync(path, offset, limit, token), pageSize);

    public int PageSize { get; }

    /// <summary>The displayed view, or null before the first successful load.</summary>
    public FileBrowserView? Committed
    {
        get
        {
            lock (_gate)
            {
                return _committed;
            }
        }
    }

    /// <summary>The request still loading, or null when the committed view is current.</summary>
    public FileBrowserRequest? Desired
    {
        get
        {
            lock (_gate)
            {
                return _desired;
            }
        }
    }

    /// <summary>Opens <paramref name="path"/> (null: the shared folders) at its first page.</summary>
    public Task<FileBrowserLoadResult> NavigateAsync(string? path, string? focusName = null) => RequestAsync(path, 0, focusName);

    /// <summary>Reloads the displayed page (the root when nothing is displayed yet).</summary>
    public Task<FileBrowserLoadResult> RefreshAsync(string? focusName = null)
    {
        var view = Committed;
        return RequestAsync(view?.Path, view?.Offset ?? 0, focusName);
    }

    /// <summary>The parent of the displayed folder, focusing the folder that was left.</summary>
    public Task<FileBrowserLoadResult> GoUpAsync()
    {
        if (Committed is not { Path: { } path })
        {
            return Task.FromResult(new FileBrowserLoadResult(FileBrowserOutcome.Ignored, null, null));
        }

        var slash = path.LastIndexOf('/');
        return RequestAsync(slash <= 0 ? null : path[..slash], 0, path[(slash + 1)..]);
    }

    /// <summary>
    /// Next or previous page of the displayed folder. Consecutive page changes build on the page already requested for the same folder;
    /// while another folder is loading, a page change is ignored (the user cannot page a folder that is not displayed yet).
    /// </summary>
    public Task<FileBrowserLoadResult> ChangePageAsync(int direction)
    {
        int offset;
        string? path;
        lock (_gate)
        {
            if (_committed is not { } view || (_desired is { } desired && desired.Path != view.Path))
            {
                return Task.FromResult(new FileBrowserLoadResult(FileBrowserOutcome.Ignored, _desired, _committed));
            }

            var from = _desired?.Offset ?? view.Offset;
            offset = from + Math.Sign(direction) * PageSize;
            path = view.Path;
            if (offset < 0 || offset >= view.Total)
            {
                return Task.FromResult(new FileBrowserLoadResult(FileBrowserOutcome.Ignored, _desired, view));
            }
        }

        return RequestAsync(path, offset, null);
    }

    private async Task<FileBrowserLoadResult> RequestAsync(string? path, int offset, string? focusName)
    {
        FileBrowserRequest request;
        CancellationTokenSource cts;
        lock (_gate)
        {
            if (_disposed)
            {
                return new FileBrowserLoadResult(FileBrowserOutcome.Discarded, null, null);
            }

            _pending?.Cancel(); // the older load is not needed any more
            cts = new CancellationTokenSource();
            _pending = cts;
            request = new FileBrowserRequest(++_generation, path, offset, focusName);
            _desired = request;
        }

        try
        {
            var page = await _load(path, offset, PageSize, cts.Token);

            // A page past the end (items deleted meanwhile) falls back to the last page, still for the same request.
            if (page.Items.Count == 0 && page.Total > 0 && offset > 0)
            {
                if (!IsLatest(request))
                {
                    return new FileBrowserLoadResult(FileBrowserOutcome.Discarded, request, null);
                }

                offset = Math.Max(0, (page.Total - 1) / PageSize * PageSize);
                page = await _load(path, offset, PageSize, cts.Token);
            }

            lock (_gate)
            {
                if (!IsLatestLocked(request))
                {
                    return new FileBrowserLoadResult(FileBrowserOutcome.Discarded, request, null);
                }

                _committed = new FileBrowserView(request.Generation, path, offset, page.Total, page.Items, focusName);
                _desired = null;
                return new FileBrowserLoadResult(FileBrowserOutcome.Committed, request, _committed);
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            lock (_gate)
            {
                if (!IsLatestLocked(request) || cts.IsCancellationRequested)
                {
                    return new FileBrowserLoadResult(FileBrowserOutcome.Discarded, request, null, ex);
                }

                _desired = null;
                return new FileBrowserLoadResult(FileBrowserOutcome.Failed, request, _committed, ex);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (ReferenceEquals(_pending, cts))
                {
                    _pending = null;
                }
            }

            cts.Dispose();
        }
    }

    private bool IsLatest(FileBrowserRequest request)
    {
        lock (_gate)
        {
            return IsLatestLocked(request);
        }
    }

    private bool IsLatestLocked(FileBrowserRequest request) => !_disposed && request.Generation == _generation;

    /// <summary>
    /// The context of an action, taken from the committed view: its folder and those of <paramref name="selection"/> that are rows of
    /// that view (by reference). Null when nothing is displayed. Capture it before the first await of the action and use only it.
    /// </summary>
    public FileActionContext? Capture(IEnumerable<FileStationItem> selection)
    {
        lock (_gate)
        {
            if (_committed is not { } view)
            {
                return null;
            }

            var rows = view.Items;
            var kept = selection.Where(item => rows.Any(row => ReferenceEquals(row, item))).ToList();
            return new FileActionContext(view.Generation, view.Path, kept);
        }
    }

    /// <summary>True when <paramref name="path"/> is the folder displayed right now.</summary>
    public bool IsDisplayed(string? path)
    {
        lock (_gate)
        {
            // A closed window displays nothing: an operation that settles after closing reloads nothing.
            return !_disposed && _committed is { } view && string.Equals(view.Path, path, StringComparison.Ordinal);
        }
    }

    /// <summary>Discards every pending and later result; nothing is committed after this.</summary>
    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _pending?.Cancel();
            _desired = null;
        }
    }
}

/// <summary>What an action works on, frozen when it starts: the displayed folder (null: the share list) and the selected rows.</summary>
public sealed record FileActionContext(long Generation, string? Path, IReadOnlyList<FileStationItem> Selection);

/// <summary>
/// One File Station operation that changes the NAS (or a transfer) at a time, whatever starts it: menu, shortcut, button or Enter.
/// Reads and navigation are not affected.
/// </summary>
public sealed class FileOperationGate
{
    private readonly object _gate = new();
    private string? _current;

    public bool IsBusy
    {
        get
        {
            lock (_gate)
            {
                return _current is not null;
            }
        }
    }

    /// <summary>The operation holding the gate, for the "busy" message.</summary>
    public string? Current
    {
        get
        {
            lock (_gate)
            {
                return _current;
            }
        }
    }

    /// <summary>Takes the gate, or returns null when another operation holds it. Dispose the lease to release it (once).</summary>
    public FileOperationLease? TryEnter(string operation)
    {
        lock (_gate)
        {
            if (_current is not null)
            {
                return null;
            }

            _current = operation;
            return new FileOperationLease(this);
        }
    }

    internal void Release()
    {
        lock (_gate)
        {
            _current = null;
        }
    }
}

public sealed class FileOperationLease : IDisposable
{
    private FileOperationGate? _owner;

    internal FileOperationLease(FileOperationGate owner) => _owner = owner;

    public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Release();
}

/// <summary>The NAS calls of the commands (implemented by <see cref="FileStationService"/>; replaced by a fake in tests).</summary>
public interface IFileStationMutations
{
    Task CreateFolderAsync(string parentPath, string name, bool forceParent = false, CancellationToken cancellationToken = default);

    Task RenameAsync(string path, string newName, CancellationToken cancellationToken = default);

    /// <summary>The delete of <paramref name="paths"/> as a session operation.</summary>
    OperationRequest DeleteOperation(IReadOnlyList<string> paths);

    /// <summary>The copy or move of <paramref name="sourcePaths"/> into <paramref name="destinationFolder"/> as a session operation.</summary>
    OperationRequest CopyMoveOperation(IReadOnlyList<string> sourcePaths, string destinationFolder, bool move, FileConflictPolicy policy);
}

public enum FileCommandStatus
{
    Done,
    Busy,
    NothingDisplayed,
    NotInFolder,
    NothingSelected,
    OneItemNeeded,
    Cancelled,
    Failed,

    /// <summary>The operation ended partially or with an unknown outcome; <see cref="FileCommandResult.Operation"/> says what is known.</summary>
    Incomplete,

    /// <summary>An operation of the session works on the same items; nothing was sent (<see cref="FileCommandResult.Conflict"/>).</summary>
    Conflict,

    /// <summary>The items are already in the destination folder (<see cref="NasPasteProblem.SameFolder"/>); nothing was sent.</summary>
    SameFolder,

    /// <summary>The destination is one of the folders or lies inside one (<see cref="NasPasteProblem.IntoItself"/>); nothing was sent.</summary>
    IntoItself,
}

/// <summary>
/// Outcome of a command. <see cref="Context"/> is the frozen target; <see cref="Refresh"/> is the reload of that folder when it is still
/// the displayed one (null otherwise: the change happened in a folder the user has left, which is not reloaded over the current view).
/// <see cref="Operation"/> is the final state of the session operation a delete or paste started.
/// </summary>
public sealed record FileCommandResult(
    FileCommandStatus Status,
    FileActionContext? Context = null,
    Exception? Error = null,
    FileBrowserLoadResult? Refresh = null,
    OperationSnapshot? Operation = null,
    TrackedOperation? Conflict = null);

/// <summary>
/// The File Station commands that change the NAS, built on one committed context and one gate. Each command takes the gate
/// first (a second start returns <see cref="FileCommandStatus.Busy"/> without calling the NAS), freezes the context before the first
/// await, asks the user through the given callback with that exact target, sends exactly one request for it, and reloads only if that
/// folder is still displayed.
/// <para>
/// Delete and paste run as operations of the session's <see cref="OperationRegistry"/>. They are not cancelled when the window
/// that started them closes; the gate is held until the operation settles, wherever the user is by then.
/// </para>
/// </summary>
public sealed class FileBrowserCommands(FileBrowserNavigator navigator, FileOperationGate gate, IFileStationMutations service, OperationRegistry operations)
{
    public FileBrowserNavigator Navigator { get; } = navigator;

    public FileOperationGate Gate { get; } = gate;

    public OperationRegistry Operations { get; } = operations;

    /// <summary>Called on the caller's thread as soon as a command started an operation (the view may show a preview).</summary>
    public Action<TrackedOperation>? OperationStarted { get; set; }

    /// <summary>
    /// Asked when the target overlaps an earlier operation whose outcome is unknown (it may still be running on the NAS): true starts
    /// anyway. Without it such a start is refused as a conflict.
    /// </summary>
    public Func<TrackedOperation, Task<bool>>? ConfirmOverUncertain { get; set; }

    public Task<FileCommandResult> CreateFolderAsync(Func<FileActionContext, Task<string?>> askName, CancellationToken cancellationToken) =>
        RunAsync("create", [], requireFolder: true, selectionRule: SelectionRule.Any, async context =>
        {
            if (await askName(context) is not { Length: > 0 } name)
            {
                return Step.Declined;
            }

            await service.CreateFolderAsync(context.Path!, name, false, cancellationToken);
            return Step.Done(name);
        });

    public Task<FileCommandResult> RenameAsync(
        IEnumerable<FileStationItem> selection, Func<FileActionContext, FileStationItem, Task<string?>> askName, CancellationToken cancellationToken) =>
        RunAsync("rename", selection, requireFolder: true, selectionRule: SelectionRule.ExactlyOne, async context =>
        {
            var item = context.Selection[0];
            if (await askName(context, item) is not { Length: > 0 } newName || newName == item.Name)
            {
                return Step.Declined;
            }

            await service.RenameAsync(item.Path, newName, cancellationToken);
            return Step.Done(newName);
        });

    /// <summary>Deletes the frozen selection as a session operation; closing the view does not cancel it.</summary>
    public Task<FileCommandResult> DeleteAsync(IEnumerable<FileStationItem> selection, Func<FileActionContext, Task<bool>> confirm) =>
        RunAsync("delete", selection, requireFolder: true, selectionRule: SelectionRule.AtLeastOne, async context =>
        {
            if (!await confirm(context))
            {
                return Step.Declined;
            }

            return await RunOperationAsync(service.DeleteOperation(context.Selection.Select(i => i.Path).ToList()));
        });

    /// <summary>
    /// Copies or moves <paramref name="sources"/> (paths frozen when they were copied or cut) into the displayed folder. Items that are
    /// already there, and a folder pasted into itself, are refused before anything is sent (<see cref="NasPasteRules"/>).
    /// </summary>
    public Task<FileCommandResult> PasteAsync(IReadOnlyList<string> sources, bool move, Func<FileActionContext, Task<FileConflictPolicy?>> askPolicy) =>
        RunAsync(move ? "move" : "copy", [], requireFolder: true, selectionRule: SelectionRule.Any, async context =>
        {
            if (Refusal(sources, context.Path!) is { } refused)
            {
                return refused;
            }

            if (await askPolicy(context) is not { } policy)
            {
                return Step.Declined;
            }

            return await RunOperationAsync(service.CopyMoveOperation(sources, context.Path!, move, policy));
        });

    /// <summary>
    /// Copies or moves the selected items of the displayed folder into a folder the user chooses (<paramref name="chooseDestination"/>:
    /// the frozen context in, the NAS folder out, null to cancel). The displayed folder is reloaded afterwards when it is still shown.
    /// </summary>
    public Task<FileCommandResult> TransferToAsync(
        IEnumerable<FileStationItem> selection,
        bool move,
        Func<FileActionContext, Task<string?>> chooseDestination,
        Func<FileActionContext, string, Task<FileConflictPolicy?>> askPolicy) =>
        RunAsync(move ? "move" : "copy", selection, requireFolder: true, selectionRule: SelectionRule.AtLeastOne, async context =>
        {
            if (await chooseDestination(context) is not { Length: > 0 } destination)
            {
                return Step.Declined;
            }

            var sources = context.Selection.Select(i => i.Path).ToList();
            if (Refusal(sources, destination) is { } refused)
            {
                return refused;
            }

            if (await askPolicy(context, destination) is not { } policy)
            {
                return Step.Declined;
            }

            return await RunOperationAsync(service.CopyMoveOperation(sources, destination, move, policy));
        });

    private static Step? Refusal(IReadOnlyCollection<string> sources, string destination) => NasPasteRules.Check(sources, destination) switch
    {
        NasPasteProblem.SameFolder => Step.Problem(FileCommandStatus.SameFolder),
        NasPasteProblem.IntoItself => Step.Problem(FileCommandStatus.IntoItself),
        _ => null,
    };

    /// <summary>Registers the operation (one authoritative entry: an overlapping start is refused) and waits until it settles.</summary>
    private async Task<Step> RunOperationAsync(OperationRequest request)
    {
        var start = Operations.TryStart(request);
        if (start.Refusal == OperationStartRefusal.ConflictUncertain && ConfirmOverUncertain is { } confirm && await confirm(start.Conflict!))
        {
            start = Operations.TryStart(request, allowOverUncertain: true);
        }

        if (start.Operation is not { } operation)
        {
            return Step.Refused(start.Conflict);
        }

        OperationStarted?.Invoke(operation);
        return Step.Ended(await operation.WhenSettledAsync());
    }

    private enum SelectionRule { Any, AtLeastOne, ExactlyOne }

    private enum StepKind { Declined, Done, Operation, Refused, Problem }

    private sealed record Step(
        StepKind Kind, string? Focus = null, OperationSnapshot? Operation = null, TrackedOperation? Conflict = null, FileCommandStatus Status = FileCommandStatus.Done)
    {
        public static Step Declined { get; } = new(StepKind.Declined);

        public static Step Problem(FileCommandStatus status) => new(StepKind.Problem, Status: status);

        public static Step Done(string? focus) => new(StepKind.Done, focus);

        public static Step Ended(OperationSnapshot operation) => new(StepKind.Operation, Operation: operation);

        public static Step Refused(TrackedOperation? conflict) => new(StepKind.Refused, Conflict: conflict);
    }

    private async Task<FileCommandResult> RunAsync(
        string operation,
        IEnumerable<FileStationItem> selection,
        bool requireFolder,
        SelectionRule selectionRule,
        Func<FileActionContext, Task<Step>> body)
    {
        using var lease = Gate.TryEnter(operation);
        if (lease is null)
        {
            return new FileCommandResult(FileCommandStatus.Busy);
        }

        // Frozen before the first await: later navigation or selection changes cannot redirect the action.
        if (Navigator.Capture(selection) is not { } context)
        {
            return new FileCommandResult(FileCommandStatus.NothingDisplayed);
        }

        if (requireFolder && context.Path is null)
        {
            return new FileCommandResult(FileCommandStatus.NotInFolder, context);
        }

        switch (selectionRule)
        {
            case SelectionRule.AtLeastOne when context.Selection.Count == 0:
            case SelectionRule.ExactlyOne when context.Selection.Count == 0:
                return new FileCommandResult(FileCommandStatus.NothingSelected, context);
            case SelectionRule.ExactlyOne when context.Selection.Count != 1:
                return new FileCommandResult(FileCommandStatus.OneItemNeeded, context);
        }

        Step step;
        try
        {
            step = await body(context);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) || ex is OperationCanceledException)
        {
            return new FileCommandResult(FileCommandStatus.Cancelled, context, ex);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new FileCommandResult(FileCommandStatus.Failed, context, ex);
        }

        switch (step.Kind)
        {
            case StepKind.Declined:
                return new FileCommandResult(FileCommandStatus.Cancelled, context);
            case StepKind.Refused:
                return new FileCommandResult(FileCommandStatus.Conflict, context, Conflict: step.Conflict);
            case StepKind.Problem:
                return new FileCommandResult(step.Status, context);
        }

        var ended = step.Operation;
        var status = ended?.State switch
        {
            null or OperationState.Succeeded => FileCommandStatus.Done,
            OperationState.CancelledConfirmed => FileCommandStatus.Cancelled,
            OperationState.Failed => FileCommandStatus.Failed,
            _ => FileCommandStatus.Incomplete,
        };

        // A folder that may have changed (completed, partial, cancelled after sending, or unknown) is reloaded when it is still displayed;
        // a failure proves that nothing changed.
        var changed = ended is null || (ended.Sent && ended.State != OperationState.Failed);
        var refresh = changed && Navigator.IsDisplayed(context.Path) ? await Navigator.RefreshAsync(step.Focus) : null;
        return new FileCommandResult(status, context, ended?.Error, refresh, ended);
    }
}
