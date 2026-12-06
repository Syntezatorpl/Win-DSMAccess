using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>Who shows an operation's outcome.</summary>
internal enum OutcomePresenter
{
    /// <summary>Nobody: the session ends (the sign-in form explains it) or the UI is gone.</summary>
    None,

    /// <summary>The operation's visible preview shows and announces it.</summary>
    Preview,

    /// <summary>The open operation list shows and announces it.</summary>
    List,

    /// <summary>The window that started it is still open and reports it in its status.</summary>
    Origin,

    /// <summary>The user asked for the cancellation that ended it and was told where they asked.</summary>
    UserCancelled,

    /// <summary>Nobody shows it: announced where the user is (no modal, no focus change); the history and the hub's session box keep it.</summary>
    Background,
}

/// <summary>
/// The user interface of the session's operations: one preview window per operation, the operation list, and the one place that
/// records every outcome in the session's event history (once per settle, whoever shows it). When an operation settles, its outcome is
/// shown by its visible preview, else by the window that started it while that window is open, else it is a background completion: announced
/// from the active window in its category (never a modal message, which would take the focus from whatever the user is doing) and kept in the
/// history and the hub's session box; nothing after a cancellation the user requested and nothing while the session ends.
/// </summary>
internal sealed class OperationsUi : IDisposable
{
    private readonly OperationRegistry _registry;
    private readonly NoticeHistory? _history;
    private readonly SynchronizationContext? _ui;
    private readonly Dictionary<int, OperationPreviewForm> _previews = [];
    private readonly Dictionary<int, WeakReference<Form>> _origins = [];
    private OperationsForm? _list;
    private bool _disposed;

    /// <summary>Created on the UI thread: settled operations are reported on it.</summary>
    public OperationsUi(OperationRegistry registry, NoticeHistory? history = null)
    {
        _registry = registry;
        _history = history;
        _ui = SynchronizationContext.Current;
        _registry.Settled += OnSettled;
    }

    /// <summary>The category of an outcome: success is a background completion, an unknown or partial outcome a warning, a failure a failure.</summary>
    public static NoticeKind KindOf(OperationSnapshot s) => s.State switch
    {
        OperationState.Succeeded => NoticeKind.BackgroundCompletion,
        OperationState.Failed when KeptAllExisting(s) => NoticeKind.Result,
        OperationState.Failed => NoticeKind.Failure,
        OperationState.CancelledConfirmed when s.CancelWasRequested => NoticeKind.Result,
        _ => NoticeKind.Warning,
    };

    /// <summary>
    /// An upload in which every item was skipped because the user chose to keep the existing file on the NAS: nothing was sent, by the user's
    /// choice, so it is shown as "skipped", not as a failure. A skip for any other reason (a link, a missing or unreadable
    /// source) keeps the failed state.
    /// </summary>
    public static bool KeptAllExisting(OperationSnapshot s) =>
        s.State == OperationState.Failed && s.Target.Kind is (OperationKind.Upload or OperationKind.MoveFromComputer) && s.Reason != OperationReason.NotStarted && s.Items.Count > 0
        && s.Items.All(i => i.Outcome == OperationItemOutcome.Skipped && i.Error is UploadSourceException { Reason: UploadSkipReason.KeptExisting });

    /// <summary>Shows (or brings forward) the preview of <paramref name="operation"/>, owned by <paramref name="owner"/>.</summary>
    public void ShowPreview(TrackedOperation operation, IWin32Window? owner)
    {
        if (_disposed)
        {
            return;
        }

        if (_previews.TryGetValue(operation.Id, out var existing) && !existing.IsDisposed)
        {
            // A preview owned by another window (the hub, while a module window is modal) cannot be used from here; it is replaced by
            // one owned by the asking window. Closing a preview never touches the operation.
            switch (PreviewPlacement.Decide(existing.Visible, existing.Owner, owner))
            {
                case PreviewReuse.ShowAgain:
                    existing.Show(owner);
                    existing.Activate();
                    return;
                case PreviewReuse.BringForward:
                    existing.Activate();
                    return;
                default:
                    _previews.Remove(operation.Id);
                    existing.Close();
                    break;
            }
        }

        var preview = new OperationPreviewForm(operation);
        _previews[operation.Id] = preview;
        preview.FormClosed += (_, _) =>
        {
            if (_previews.TryGetValue(operation.Id, out var current) && ReferenceEquals(current, preview))
            {
                _previews.Remove(operation.Id);
            }

            preview.Dispose();
        };
        preview.Show(owner);
    }

    /// <summary>True while the operation list is open: it shows and announces outcomes itself.</summary>
    public bool IsListOpen => _list is not null;

    public bool IsPreviewVisible(TrackedOperation operation) =>
        _previews.TryGetValue(operation.Id, out var preview) && !preview.IsDisposed && preview.Visible;

    /// <summary><paramref name="origin"/> reports the outcome itself while it is open.</summary>
    public void Watch(TrackedOperation operation, Form origin) => _origins[operation.Id] = new WeakReference<Form>(origin);

    /// <summary>The modal operation list; a preview the user asks for is shown afterwards, owned by <paramref name="owner"/>.</summary>
    public void ShowList(IWin32Window owner)
    {
        if (_disposed || _list is not null)
        {
            return;
        }

        using var list = new OperationsForm(_registry, _history);
        _list = list;
        try
        {
            list.ShowDialog(owner);
        }
        finally
        {
            _list = null;
        }

        if (list.PreviewRequested is { } operation)
        {
            ShowPreview(operation, owner);
        }
    }

    /// <summary>Asks whether to start despite an earlier operation on the same items whose outcome is unknown; No is the default.</summary>
    public bool ConfirmOverUncertain(IWin32Window owner, TrackedOperation other) =>
        ConfirmDialog.YesNo(owner, Strings.OpConflictUncertainTitle, Strings.OpConflictUncertainQuestion(other.Snapshot));

    /// <summary>
    /// Before the session ends with operations still active: says what ending does to each kind and asks; No (keep the session) is the
    /// default. True when there is nothing to ask or the user confirmed.
    /// </summary>
    public bool ConfirmEndSession(IWin32Window owner)
    {
        var active = _registry.Active.Select(o => o.Snapshot).ToList();
        return active.Count == 0
            || ConfirmDialog.YesNo(owner, Strings.OpExitTitle, Strings.OpExitQuestion(active));
    }

    /// <summary>Called when a module window closes: active operations go on, and the user is told where to find them.</summary>
    public void NotifyWindowClosed(IWin32Window owner)
    {
        var count = _registry.Active.Count;
        if (count > 0 && !SessionUi.Ended && !_registry.IsShuttingDown)
        {
            MessageBox.Show(owner, Strings.OpModuleClosedNotice(count), Strings.OpsTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private void OnSettled(object? sender, TrackedOperation operation)
    {
        if (_ui is null)
        {
            return;
        }

        try
        {
            _ui.Post(_ => Report(operation), null);
        }
        catch (InvalidOperationException)
        {
            // The UI is gone.
        }
    }

    /// <summary>Who shows the outcome of a settled operation now.</summary>
    internal OutcomePresenter Presenter(TrackedOperation operation)
    {
        var s = operation.Snapshot;
        if (_disposed || s.IsActive || SessionUi.Ended || _registry.IsShuttingDown)
        {
            return OutcomePresenter.None;
        }

        if (IsPreviewVisible(operation))
        {
            return OutcomePresenter.Preview;
        }

        if (_list is not null)
        {
            return OutcomePresenter.List;
        }

        if (_origins.TryGetValue(operation.Id, out var reference) && reference.TryGetTarget(out var origin) && !origin.IsDisposed)
        {
            return OutcomePresenter.Origin; // the window that started it reports the outcome
        }

        return s.State == OperationState.CancelledConfirmed && s.CancelWasRequested
            ? OutcomePresenter.UserCancelled // the user cancelled it and knows
            : OutcomePresenter.Background;
    }

    /// <summary>
    /// A settled operation (UI thread): recorded once in the history, then presented. A background completion is announced from the active window
    /// and marked by a sound; no message box opens, so a user typing elsewhere keeps the focus and the keys they type.
    /// </summary>
    internal void Report(TrackedOperation operation)
    {
        var s = operation.Snapshot;
        if (_disposed || s.IsActive)
        {
            return;
        }

        var kind = KindOf(s);
        var text = Strings.OpOutcome(s);
        // One entry per settle: a check again ("Sprawdź ponownie") that settles later is a new entry, a repeated report of the same end is not.
        _history?.Record(kind, text, Strings.OpKind(s.Target.Kind), key: $"op:{operation.Id}:{s.State}:{s.EndedAt?.UtcTicks}");
        if (Presenter(operation) != OutcomePresenter.Background)
        {
            return;
        }

        if (Form.ActiveForm is { IsDisposed: false } active)
        {
            Announcer.Say(active, kind, text);
        }

        CompletionSound.Play(kind);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _registry.Settled -= OnSettled;
        foreach (var preview in _previews.Values.ToList())
        {
            if (!preview.IsDisposed)
            {
                preview.Close();
            }
        }

        _previews.Clear();
        _origins.Clear();
    }
}
