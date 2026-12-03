using System.Globalization;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Base of the application module windows (Download Station, USB Copy, Hyper Backup, Virtual Machine Manager, Surveillance Station).
/// <para>
/// Module layout: title with the NAS and account (set by the hub), the "Akcje" menu, a labelled search
/// box scoped to the loaded list, the details list, a read-only selection box ("Zaznaczenie"), a read-only status box, and a button row with at
/// most <see cref="MaxPrimaryActions"/> primary actions followed by refresh, the mandatory "Wstrzymaj odświeżanie" toggle and
/// close. Every module action, primary or not, is in the Actions menu and in the list's context menu (Shift+F10) with the same handler and the
/// same availability; an unavailable action stays listed with its reason.
/// </para>
/// Silent refreshes update rows in place so a screen reader cursor does not jump, and never reorder them, also when a sorted value changed
/// (only "Odśwież" or a sort command re-sorts; "Sortuj według" is in the Actions menu and the context menu). Failures of explicit operations
/// are modal; cancellation is silent.
/// <para>
/// The status box is the focusable fallback of every announcement (<see cref="SetStatus"/> with a <see cref="NoticeKind"/>); results and
/// failures of the window's operations go into the session's event history (<see cref="Report"/>); the first focus after the window opened is skipped
/// when the user already moved it; "Wstrzymaj odświeżanie" pauses reading data from the NAS (its description says so).
/// </para>
/// </summary>
internal abstract class ModuleFormBase : Form
{
    /// <summary>The most module actions shown as buttons; the others live in the Actions menu.</summary>
    public const int MaxPrimaryActions = 4;

    private readonly CancellationTokenSource _lifetime = new();
    private readonly System.Windows.Forms.Timer _timer = new();
    private readonly string _loadingText;
    private readonly int _refreshSeconds;
    private bool _autoRefresh = true;
    private bool _ticking;
    private bool _busy;
    private bool _released;

    protected ModuleFormBase(
        AppSession session,
        string title,
        Size size,
        int refreshSeconds,
        string loadingText,
        string searchLabel,
        string searchName,
        string listLabel,
        string listName,
        string listDescription,
        bool multiSelect,
        params (string Title, int Width)[] columns)
    {
        Session = session;
        ModuleName = title;
        _loadingText = loadingText;
        _refreshSeconds = refreshSeconds;
        DialogUi.Setup(this, title, size);
        KeyPreview = true;

        Search = DialogUi.Input(searchName);
        Search.Dock = DockStyle.Fill;
        List = DialogUi.Table(listName, listDescription, multiSelect, columns);
        SelectionBox = DialogUi.ReadOnlyText(Strings.ApSelectionName, false);
        StatusBox = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        SearchCaption = DialogUi.Caption(searchLabel);
        ListCaption = DialogUi.Caption(listLabel);
        SelectionCaption = DialogUi.Caption(Strings.ApSelectionLabel);
        StatusCaption = DialogUi.Caption(Strings.CtStatusLabel);

        RefreshAction = new ModuleAction(Strings.CtRefresh, Strings.CtRefreshName, () => RefreshAsync(manual: true), null,
            ActionScope.Window, "F5");
        ToggleAction = new ModuleAction(Strings.CtPause, Strings.CtPauseName, () => SetAutoRefresh(!_autoRefresh), Strings.DataPauseEffect,
            ActionScope.Window);
        OperationsAction = new ModuleAction(Strings.ModuleOperations, Strings.ModuleOperationsName, () => Session.OperationsUi.ShowList(this),
            null, ActionScope.Window, "Ctrl+Shift+T");
        HelpAction = new ModuleAction(Strings.ModuleShortcuts, Strings.ModuleShortcutsName, () => ModuleWindow.ShowShortcuts(this), null, ActionScope.Window, "F1");
        CloseAction = new ModuleAction(Strings.ToolsClose, Strings.ToolsCloseName, Close, null, ActionScope.Window, "Esc");

        Search.TextChanged += (_, _) => OnSearchChanged();
        List.SelectedIndexChanged += (_, _) => UpdateButtons();
        KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                await RefreshAction.InvokeAsync();
            }
        };

        if (refreshSeconds > 0)
        {
            _timer.Interval = refreshSeconds * 1000;
            _timer.Tick += async (_, _) => await TickAsync();
            _timer.Start();
        }

        FormClosed += (_, _) => ReleaseLifetime();
        Shown += async (_, _) =>
        {
            // "Wczytywanie…" is progress (dropped when the result comes quickly); the first focus is the initial focus of a view the user
            // opened, and only when the user has not moved it meanwhile (for example into the search box).
            _firstLoadSince = Announcer.Time.GetUtcNow();
            SetStatus(_loadingText, NoticeKind.Progress);
            await RefreshAsync(manual: true);
            _firstLoadSince = null;
            if (!IsDisposed)
            {
                UiFocus.Initial(this, List, placedAt: List);
            }
        };
    }

    /// <summary>The window's own name (without the NAS context the hub adds), the source of its history entries.</summary>
    private string ModuleName { get; }

    protected AppSession Session { get; }

    protected ListView List { get; }

    protected TextBox Search { get; }

    protected TextBox StatusBox { get; }

    /// <summary>"Zaznaczenie": how many of the listed rows are selected (the scope of the selection actions).</summary>
    protected TextBox SelectionBox { get; }

    protected ModuleAction RefreshAction { get; }

    protected ModuleAction ToggleAction { get; }

    protected ModuleAction OperationsAction { get; }

    protected ModuleAction HelpAction { get; }

    protected ModuleAction CloseAction { get; }

    /// <summary>The module's own actions in menu order (primary first); empty before <see cref="Compose"/>.</summary>
    internal IReadOnlyList<ModuleAction> ModuleActions { get; private set; } = [];

    /// <summary>The primary actions (the module buttons before refresh, pause and close).</summary>
    internal IReadOnlyList<ModuleAction> PrimaryActions { get; private set; } = [];

    /// <summary>The window commands of the Actions menu (refresh, pause, operations, shortcuts, close).</summary>
    internal IReadOnlyList<ModuleAction> WindowActions { get; private set; } = [];

    internal MenuStrip? ActionsMenu { get; private set; }

    /// <summary>The details list and the selection box (tests).</summary>
    internal ListView MainList => List;

    internal string SelectionText => SelectionBox.Text;

    private Label SearchCaption { get; }

    private Label ListCaption { get; }

    private Label SelectionCaption { get; }

    private Label StatusCaption { get; }

    protected CancellationToken Token => _lifetime.Token;

    protected bool Busy => _busy;


    /// <summary>Whether the timer should refresh now. Hyper Backup and USB Copy poll only while something is running.</summary>
    protected virtual bool PollWanted => true;

    /// <summary>Loads data. <paramref name="manual"/> false is the silent timer path: rows are updated in place.</summary>
    protected abstract Task RefreshAsync(bool manual);

    /// <summary>Sets every module action's availability (with its reason) from the selection and <see cref="Busy"/>.</summary>
    protected abstract void UpdateActionStates();

    /// <summary>Refreshes the action states and the selection box.</summary>
    protected void UpdateButtons()
    {
        if (ModuleActions.Count > 0 || PrimaryActions.Count > 0)
        {
            UpdateActionStates();
        }

        RefreshAction.Set(!Busy, Strings.ApReasonBusy);
        UpdateSelectionText();
    }

    protected virtual void OnSearchChanged()
    {
    }

    /// <summary>
    /// Lays out the window: <paramref name="primary"/> (2 to <see cref="MaxPrimaryActions"/>) become buttons; <paramref name="more"/> are
    /// reached through the Actions menu and the context menu, which both list every module action in the same order.
    /// </summary>
    protected void Compose(IReadOnlyList<ModuleAction> primary, IReadOnlyList<ModuleAction> more)
    {
        if (primary.Count > MaxPrimaryActions)
        {
            throw new ArgumentException($"At most {MaxPrimaryActions} primary actions.", nameof(primary));
        }

        PrimaryActions = primary;
        ModuleActions = [.. primary, .. more];
        WindowActions = _refreshSeconds > 0
            ? [RefreshAction, ToggleAction, OperationsAction, HelpAction, CloseAction]
            : [RefreshAction, OperationsAction, HelpAction, CloseAction];

        var buttons = new List<Button>(primary.Select(a => a.CreateButton())) { RefreshAction.CreateButton() };
        if (_refreshSeconds > 0)
        {
            buttons.Add(ToggleAction.CreateButton());
        }

        buttons.Add(CloseAction.CreateButton());
        ActionsMenu = ActionMenus.MenuBar(Strings.ModuleMenuBarName, ModuleActions, WindowActions);
        List.ContextMenuStrip = ActionMenus.ContextMenu(Strings.ModuleContextMenuName, ModuleActions); // + "Sortuj według" at its end (ColumnSorter)
        // The keyboard sort command is also in the "Akcje" menu, between the module's actions and the window commands.
        ColumnSorter.Of(List)?.AddCommand(((ToolStripMenuItem)ActionsMenu.Items[0]).DropDownItems, ModuleActions.Count);

        DialogUi.Stack(
            this, List, SearchCaption, Search, ListCaption, List, SelectionCaption, SelectionBox, StatusCaption, StatusBox, DialogUi.ButtonRow([.. buttons]));
        Controls.Add(ActionsMenu);
        MainMenuStrip = ActionsMenu;
        AcceptButton = RefreshAction.Button;
        CancelButton = CloseAction.Button;
        ActiveControl = List;
        UpdateButtons();
    }

    /// <summary>
    /// The reason an action is unavailable, most general first: a running operation of this window, then the selection the action needs, then
    /// the action's own condition (<paramref name="otherwise"/>).
    /// </summary>
    protected string Reason(int selected, bool exactlyOne, string otherwise) =>
        Busy ? Strings.ApReasonBusy
        : selected == 0 ? exactlyOne ? Strings.ApReasonSelectOne : Strings.ApReasonSelectAny
        : exactlyOne && selected > 1 ? Strings.ApReasonSelectOne
        : otherwise;

    /// <summary>Sets <paramref name="action"/> to <paramref name="enabled"/>, with <see cref="Reason"/> when it is not.</summary>
    protected void Gate(ModuleAction action, bool enabled, int selected, bool exactlyOne, string otherwise) =>
        action.Set(enabled, enabled ? null : Reason(selected, exactlyOne, otherwise));

    private void UpdateSelectionText()
    {
        var selected = List.SelectedItems.Count;
        var text = Strings.ApSelection(selected, ListSync.RowCount(List), selected == 1 ? List.SelectedItems[0].Text : null);
        if (SelectionBox.Text != text)
        {
            DialogUi.ReplaceText(SelectionBox, text);
        }
    }

    /// <summary>
    /// Writes the status box (the focusable fallback of every announcement) and, with <paramref name="notice"/>, announces it in that category.
    /// The text is rewritten keeping the caret's line while the user reads the box. Nothing is recorded here: an outcome goes into
    /// the session's history through <see cref="Record"/>.
    /// </summary>
    protected void SetStatus(string text, NoticeKind? notice = null)
    {
        DialogUi.ReplaceText(StatusBox, text);
        if (notice is not { } kind || IsDisposed)
        {
            return;
        }

        // A first load that ends before "Wczytywanie…" would be spoken leaves its summary in the status box, which a screen
        // reader already reads with the new window; announcing it as well would make NVDA say it twice. A slower first load is announced.
        if (kind == NoticeKind.Result && _firstLoadSince is { } since && Announcer.Time.GetUtcNow() - since < Announcer.ProgressDelay)
        {
            _firstLoadSince = null;
            Announcer.Quiet(StatusBox);
            return;
        }

        Announcer.Say(StatusBox, kind, text);
    }

    /// <summary>When the first load of the window started, until its first result (null otherwise).</summary>
    private DateTimeOffset? _firstLoadSince;

    /// <summary>An outcome of this window in the session's event history (Ctrl+Shift+T), with the window's name as its source.</summary>
    protected void Record(NoticeKind kind, string text, string? key = null) => Session.Notices.Record(kind, text, ModuleName, key);

    /// <summary>Status, announcement and history entry of one outcome.</summary>
    protected void Report(NoticeKind kind, string text)
    {
        SetStatus(text, kind);
        Record(kind, text);
    }

    private void SetAutoRefresh(bool on)
    {
        _autoRefresh = on;
        ToggleAction.Rename(on ? Strings.CtPause : Strings.CtResume, on ? Strings.CtPauseName : Strings.CtResumeName);
        // While paused the list keeps its last read; say when that was. The acknowledgement of the user's command is a result.
        SetStatus(on ? Strings.ApAutoOn : Strings.ApAutoOff + (LastLoadedAt is { } at ? Strings.ApPausedSince(at) : string.Empty), NoticeKind.Result);
    }

    /// <summary>When the data shown was last read successfully (null before the first read).</summary>
    protected DateTimeOffset? LastLoadedAt { get; private set; }

    /// <summary>
    /// Stops the refresh timer and cancels the window's operations, once: when the window closes (a modal window is only hidden then) and, at
    /// the latest, when it is disposed. A window disposed without being closed (for example after an exception between its creation and
    /// ShowDialog) would otherwise keep its timer running, and the timer would keep the window alive.
    /// </summary>
    private void ReleaseLifetime()
    {
        if (_released)
        {
            return;
        }

        _released = true;
        _timer.Stop();
        _timer.Dispose();
        _lifetime.Cancel();
        _lifetime.Dispose();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseLifetime();
        }

        base.Dispose(disposing);
    }

    private async Task TickAsync()
    {
        if (!_autoRefresh || _busy || _ticking || IsDisposed || !PollWanted)
        {
            return;
        }

        _ticking = true;
        try
        {
            await RefreshAsync(manual: false);
        }
        finally
        {
            _ticking = false;
        }
    }

    protected static string Err(Exception ex) => FileStationForm.ErrorText(ex);

    /// <summary>
    /// Runs a user-requested operation: a failure is a modal dialog, cancellation is silent, a closed form is ignored. Afterwards the list
    /// is reloaded and the outcome stays in the status box (and is announced). Returns true on success.
    /// </summary>
    protected async Task<bool> RunAsync(Func<Task<string>> operation, Func<Exception, string>? failure = null, bool reload = true)
    {
        if (_busy)
        {
            return false;
        }

        SetBusy(true);
        string message;
        var ok = false;
        try
        {
            message = await operation();
            ok = true;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            message = failure?.Invoke(ex) ?? Strings.OperationFailed(Err(ex));
            SetStatus(message);
            Record(NoticeKind.Failure, message);
            // The user started it in this window and waits for it (the window is busy): a failure stays a modal message.
            DialogUi.ShowError(this, Text, message);
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (!IsDisposed)
            {
                SetBusy(false);
            }
        }

        if (IsDisposed)
        {
            return ok;
        }

        if (reload)
        {
            await RefreshAsync(manual: false);
        }

        if (ok)
        {
            Report(NoticeKind.Result, message); // status, announcement, and an entry of the session's history
        }
        else if (!IsDisposed)
        {
            SetStatus(message); // the failure was shown by its message and recorded; the reload must not leave the summary in its place
        }

        return ok;
    }

    /// <summary>
    /// The commit of a form that stays open while the request runs: a failure leaves every typed value in the window and the message says
    /// whether the change certainly did not happen or may have.
    /// </summary>
    protected Func<IReadOnlyDictionary<string, object>, CancellationToken, Task<SaveOutcome>> Commit(
        Func<IReadOnlyDictionary<string, object>, CancellationToken, Task> mutation, Func<Exception, string>? failure = null, Func<Exception, string?>? focus = null) =>
        SaveOutcome.Commit(Token, mutation, ex => failure?.Invoke(ex) ?? Strings.OperationFailed(Err(ex)), focus);

    /// <summary>After a form saved its change: the list is read again and the message stays in the status box (and is announced).</summary>
    protected async Task AfterSavedAsync(string message)
    {
        if (IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: false);
        Report(NoticeKind.Result, message);
    }

    protected void SetBusy(bool busy)
    {
        _busy = busy;
        UpdateButtons();
    }

    /// <summary>
    /// Shows a refresh failure inline (a refresh is not an explicit operation). The rows of the last successful read stay, and the status says
    /// that they come from that read and may be out of date, instead of a bare error next to data that looks current.
    /// </summary>
    /// <param name="load">The read.</param>
    /// <param name="reason">A module's own explanation of a failure it understands better than the generic text (null: the generic text).</param>
    protected async Task<T?> TryLoadAsync<T>(Func<CancellationToken, Task<T>> load, Func<Exception, string?>? reason = null)
        where T : class
    {
        try
        {
            var result = await load(Token);
            LastLoadedAt = DateTimeOffset.Now;
            return result;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var text = reason?.Invoke(ex) ?? Err(ex);
            SetStatus(LastLoadedAt is { } at ? Strings.ApStaleData(at, text) : Strings.CtLoadFailed(text));
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    protected bool ConfirmDestructive(string title, string message, string actionText) =>
        ConfirmDialog.Confirm(this, title, message, actionText, destructive: true);

    protected static bool Matches(string? text, string query) =>
        query.Length == 0 || text is not null && CultureInfo.CurrentCulture.CompareInfo.IndexOf(
            text, query, CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;


    /// <summary>After an explicit load: the first row only when nothing is selected or focused yet (a refresh never replaces the user's row).</summary>
    protected void FocusAfterManualLoad() => ListSync.FocusInitial(List);

    protected static string Date(DateTimeOffset? value) => Formatters.DateShort(value?.LocalDateTime);
}
