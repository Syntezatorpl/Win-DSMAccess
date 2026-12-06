using System.Runtime.InteropServices;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>Details list (<see cref="AccessibleListView"/>) that receives Enter and Backspace itself instead of the form.</summary>
internal sealed class FileListView : AccessibleListView
{
    protected override bool IsInputKey(Keys keyData) =>
        keyData is Keys.Enter or Keys.Back || base.IsInputKey(keyData);
}

/// <summary>
/// File Station browser: paged listing, keyboard-driven actions, opening files in programs of this computer, downloads and recursive uploads.
/// <para>
/// What is displayed is the committed <see cref="FileBrowserView"/> of a <see cref="FileBrowserNavigator"/>; title, path box,
/// list, paging buttons and the context of every action are rendered from that one object, and only the result of the newest request
/// is ever rendered. Every action freezes its target (<see cref="FileActionContext"/>) before its first await and names it in its
/// prompt; every operation that changes the NAS or transfers files takes the single <see cref="FileOperationGate"/>, whatever started
/// it (menu, shortcut, button, Enter). After closing, pending results are discarded by the navigator, not swallowed by a catch-all.
/// </para>
/// <para>
/// Downloads, uploads, copy/move, delete and archive tasks are operations of the session (<see cref="AppSession.Operations"/>),
/// not of this window. Closing the window or a preview neither cancels nor forgets them; the gate is the session's and stays taken until
/// the operation settles. Outcomes are reported from the operation's final snapshot, in words that claim only what is known.
/// </para>
/// </summary>
internal sealed class FileStationForm : Form
{
    private const int PageSize = 200;

    /// <summary>A NAS task still running after this long gets its preview window; quick ones only report in the status line.</summary>
    private static readonly TimeSpan TaskPreviewDelay = TimeSpan.FromSeconds(1.5);

    private readonly AppSession _session;
    private readonly FileStationService _service;
    private readonly FileBrowserNavigator _navigator;
    private readonly FileOperationGate _gate;
    private readonly FileBrowserCommands _commands;
    private readonly FileListView _list = new();
    private readonly TextBox _pathBox = new ReadOnlyTextBox();
    private readonly TextBox _statusBox = DialogUi.ReadOnlyText(Strings.FsStatusName, false); // a focusable status (the real text fallback, not a label)
    private readonly Button _prev = new();
    private readonly Button _next = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly List<ToolStripMenuItem> _folderActions = [];

    /// <summary>The view rendered in the controls (the navigator's committed view at the time of the last render).</summary>
    private FileBrowserView? _view;

    public FileStationForm(AppSession session)
    {
        _session = session;
        _service = new FileStationService(session.Transport);
        _navigator = FileBrowserNavigator.For(_service, PageSize);
        _gate = session.FileGate;
        _commands = new FileBrowserCommands(_navigator, _gate, _service, session.Operations)
        {
            OperationStarted = operation => FollowTask(operation),
            ConfirmOverUncertain = other => Task.FromResult(_session.OperationsUi.ConfirmOverUncertain(this, other)),
        };
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(860, 560), new Size(640, 420));
        Text = Strings.FsTitle(null);

        // ---- menu
        var menu = new MenuStrip { AccessibleName = Strings.FsMenuBarName, TabStop = false };
        var actions = new ToolStripMenuItem(Strings.FsMenuActions) { AccessibleName = Strings.Plain(Strings.FsMenuActions) };
        actions.DropDownItems.AddRange(
        [
            Item(Strings.FsDownload, Keys.Control | Keys.S, (_, _) => _ = DownloadSelectionAsync()),
            FolderAction(Strings.FsUploadFiles, Keys.Control | Keys.O, (_, _) => _ = UploadFilesDialogAsync()),
            FolderAction(Strings.FsUploadFolder, Keys.Control | Keys.Shift | Keys.O, (_, _) => _ = UploadFolderDialogAsync()),
            new ToolStripSeparator(),
            FolderAction(Strings.FsCut, Keys.Control | Keys.X, (_, _) => _ = PlaceOnClipboardAsync(move: true), mutates: false),
            FolderAction(Strings.FsCopy, Keys.Control | Keys.C, (_, _) => _ = PlaceOnClipboardAsync(move: false), mutates: false),
            FolderAction(Strings.FsPaste, Keys.Control | Keys.V, (_, _) => _ = PasteAsync()),
            FolderAction(Strings.FsCopyTo, Keys.Control | Keys.Shift | Keys.C, (_, _) => _ = TransferToAsync(move: false)),
            FolderAction(Strings.FsMoveTo, Keys.Control | Keys.Shift | Keys.X, (_, _) => _ = TransferToAsync(move: true)),
            new ToolStripSeparator(),
            FolderAction(Strings.FsNewFolder, Keys.Control | Keys.N, (_, _) => _ = NewFolderAsync()),
            FolderAction(Strings.FsRename, Keys.F2, (_, _) => _ = RenameSelectionAsync()),
            FolderAction(Strings.FsDelete, Keys.Delete, (_, _) => _ = DeleteSelectionAsync()),
            new ToolStripSeparator(),
            Item(Strings.FsCloseWindow, null, (_, _) => Close()),
        ]);
        var openItem = Item(Strings.FsOpen, null, (_, _) => _ = OpenSelectionAsync());
        openItem.ShortcutKeyDisplayString = "Enter";
        var propertiesItem = Item(Strings.FsProperties, Keys.Alt | Keys.Enter, (_, _) => ShowProperties());
        var compressItem = FolderAction(Strings.FsCompress, Keys.Control | Keys.Shift | Keys.Z, (_, _) => _ = CompressSelectionAsync());
        var extractItem = FolderAction(Strings.FsExtract, Keys.Control | Keys.Shift | Keys.E, (_, _) => _ = ExtractSelectionAsync());
        var shareItem = FolderAction(Strings.FsShare, Keys.Control | Keys.L, (_, _) => ShowShareDialog(), mutates: false);
        var navigate = new ToolStripMenuItem(Strings.FsMenuNavigate) { AccessibleName = Strings.Plain(Strings.FsMenuNavigate) };
        navigate.DropDownItems.AddRange(
        [
            openItem,
            Item(Strings.FsParent, null, (_, _) => _ = GoUpAsync()),
            Item(Strings.FsRefresh, Keys.F5, (_, _) => _ = RefreshAsync()),
            Item(Strings.FsPrevPage, Keys.Alt | Keys.PageUp, (_, _) => _ = ChangePageAsync(-1)),
            Item(Strings.FsNextPage, Keys.Alt | Keys.PageDown, (_, _) => _ = ChangePageAsync(1)),
        ]);
        var tools = new ToolStripMenuItem(Strings.FsMenuTools) { AccessibleName = Strings.Plain(Strings.FsMenuTools) };
        tools.DropDownItems.AddRange(
        [
            FolderAction(Strings.FsSearch, Keys.Control | Keys.F, (_, _) => _ = SearchAsync(), mutates: false),
            propertiesItem,
            new ToolStripSeparator(),
            FolderAction(Strings.FsAddFavorite, Keys.Control | Keys.D, (_, _) => _ = AddFavoriteAsync()),
            FolderAction(Strings.FsRemoveFavorite, Keys.Control | Keys.Shift | Keys.D, (_, _) => _ = RemoveFavoriteAsync()),
            Item(Strings.FsFavorites, Keys.Control | Keys.B, (_, _) => _ = ShowFavoritesAsync()),
            new ToolStripSeparator(),
            Item(Strings.FsOpenedFiles, Keys.Control | Keys.E, (_, _) => ShowOpenedFiles()),
            new ToolStripSeparator(),
            compressItem,
            extractItem,
            new ToolStripSeparator(),
            shareItem,
            Item(Strings.FsShareLinks, Keys.Control | Keys.Shift | Keys.L, (_, _) => ShowShareLinks()),
            new ToolStripSeparator(),
            Item(Strings.FsBackgroundTasks, Keys.Control | Keys.T, (_, _) => ShowBackgroundTasks()),
            Item(Strings.FsOperations, Keys.Control | Keys.Shift | Keys.T, (_, _) => _session.OperationsUi.ShowList(this)),
        ]);
        menu.Items.AddRange([actions, navigate, tools]);
        actions.DropDownOpening += (_, _) => UpdateActions();
        tools.DropDownOpening += (_, _) => UpdateActions();

        // The list's context menu (Shift+F10, the Applications key, right click) offers Open, every command of the Actions menu except
        // closing the window, and the selection tools, with the same handlers and the same availability (mirrors, UpdateActions).
        var actionItems = actions.DropDownItems.Cast<ToolStripItem>().ToList();
        List<ToolStripItem> contextSources =
        [
            openItem, new ToolStripSeparator(), .. actionItems.Take(actionItems.Count - 2), new ToolStripSeparator(),
            propertiesItem, compressItem, extractItem, shareItem,
        ];
        var contextMenu = new ListContextMenu { AccessibleName = Strings.FsContextMenuName };
        contextMenu.Items.AddRange(Mirror(contextSources));
        contextMenu.Opening += (_, _) => UpdateActions();
        _list.ContextMenuStrip = contextMenu;
        ActionsMenu = actions;
        ListContextMenu = contextMenu;

        // ---- controls
        var pathLabel = new Label { Text = Strings.FsPathLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _pathBox.ReadOnly = true;
        _pathBox.TabStop = true;
        _pathBox.Dock = DockStyle.Fill;
        _pathBox.AccessibleName = Strings.FsPathName;
        _pathBox.Text = Strings.FsRootPath;

        var listLabel = new Label { Text = Strings.FsListLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _list.View = View.Details;
        _list.MultiSelect = true;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.TabStop = true;
        _list.Dock = DockStyle.Fill;
        _list.AccessibleName = Strings.FsListName;
        _list.Columns.Add(Strings.ColName, 320);
        _list.Columns.Add(Strings.ColSize, 100, HorizontalAlignment.Right);
        _list.Columns.Add(Strings.ColType, 160);
        _list.Columns.Add(Strings.ColModified, 180);
        _list.KeyDown += OnListKeyDown;
        _list.ItemActivate += (_, _) => _ = OpenSelectionAsync();

        var statusCaption = DialogUi.Caption(Strings.FsStatusCaption);

        _prev.Text = Strings.FsPrevPage;
        _prev.AccessibleName = Strings.FsPrevPageName;
        _next.Text = Strings.FsNextPage;
        _next.AccessibleName = Strings.FsNextPageName;
        var open = new Button { Text = Strings.FsOpen, AccessibleName = Strings.FsOpenName };
        var close = new Button { Text = Strings.Close, AccessibleName = Strings.CloseName };
        foreach (var button in new[] { _prev, _next, open, close })
        {
            button.AutoSize = true;
            button.UseMnemonic = true;
            button.TabStop = true;
        }

        _prev.Enabled = false;
        _next.Enabled = false;
        _prev.Click += (_, _) => _ = ChangePageAsync(-1);
        _next.Click += (_, _) => _ = ChangePageAsync(1);
        open.Click += (_, _) => _ = OpenSelectionAsync();
        close.Click += (_, _) => Close();

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill, TabStop = false };
        buttons.Controls.AddRange([_prev, _next, open, close]);

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 7, Dock = DockStyle.Fill, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        // Contiguous, top-to-bottom tab order: each input directly follows its label.
        Control[] ordered = [pathLabel, _pathBox, listLabel, _list, statusCaption, _statusBox, buttons];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        _prev.TabIndex = 0;
        _next.TabIndex = 1;
        open.TabIndex = 2;
        close.TabIndex = 3;

        Controls.Add(layout);
        Controls.Add(menu);
        MainMenuStrip = menu;
        AcceptButton = open;
        CancelButton = close;

        // The list is where the keyboard works. Without this the first tab stop, the path box, took the focus when the window was shown, and NVDA
        // read that late focus after the list and its first row, although the keyboard was already on the list.
        ActiveControl = _list;

        Shown += async (_, _) => await NavigateAsync(null);
        FormClosing += (_, _) =>
        {
            _navigator.Dispose(); // every pending listing is discarded, nothing is rendered after this
            _lifetime.Cancel(); // listings and prompts of this window only; session operations go on
            _session.OperationsUi.NotifyWindowClosed(this);
        };
        FormClosed += (_, _) => _lifetime.Dispose();
        UpdateActions();
    }

    private static ToolStripMenuItem Item(string text, Keys? shortcut, EventHandler handler)
    {
        var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
        if (shortcut is { } keys)
        {
            item.ShortcutKeys = keys;
        }

        item.Click += handler;
        return item;
    }

    /// <summary>An action that needs an open folder (and, when <paramref name="mutates"/>, a free operation gate).</summary>
    private ToolStripMenuItem FolderAction(string text, Keys? shortcut, EventHandler handler, bool mutates = true)
    {
        var item = Item(text, shortcut, handler);
        item.Tag = mutates;
        _folderActions.Add(item);
        return item;
    }

    /// <summary>The "Akcje" menu (tests read its items).</summary>
    internal ToolStripMenuItem ActionsMenu { get; }

    /// <summary>The list's context menu: Open, the Actions commands and the selection tools.</summary>
    internal ContextMenuStrip ListContextMenu { get; }

    /// <summary>The context-menu items and the menu items they repeat.</summary>
    internal IReadOnlyList<(ToolStripMenuItem Source, ToolStripMenuItem Copy)> Mirrors => _mirrors;

    private readonly List<(ToolStripMenuItem Source, ToolStripMenuItem Copy)> _mirrors = [];

    /// <summary>Copies of <paramref name="sources"/> for a context menu: same text, shown key, handler and state; access keys unique in that menu.</summary>
    private ToolStripItem[] Mirror(IReadOnlyList<ToolStripItem> sources)
    {
        var commands = sources.OfType<ToolStripMenuItem>().ToList();
        var texts = Mnemonics.Assign(commands.Select(i => i.Text ?? string.Empty).ToList());
        var copies = new List<ToolStripItem>();
        var index = 0;
        foreach (var source in sources)
        {
            if (source is not ToolStripMenuItem command)
            {
                copies.Add(new ToolStripSeparator());
                continue;
            }

            var copy = new ToolStripMenuItem(texts[index++]) { AccessibleName = command.AccessibleName, Tag = command.Tag };
            copy.ShortcutKeyDisplayString = command.ShortcutKeyDisplayString is { Length: > 0 } shown ? shown
                : command.ShortcutKeys != Keys.None ? new KeysConverter().ConvertToInvariantString(command.ShortcutKeys) : null;
            copy.Click += (_, _) => command.PerformClick();
            _mirrors.Add((command, copy));
            copies.Add(copy);
        }

        return [.. copies];
    }

    /// <summary>
    /// Enables the folder actions from the committed view and the gate (the handlers still check both); an unavailable command keeps its place and
    /// says why in its description. Context-menu copies follow their menu items.
    /// </summary>
    internal void UpdateActions()
    {
        if (IsDisposed)
        {
            return;
        }

        var inFolder = _navigator.Committed is { Path: not null };
        var busy = _gate.IsBusy;
        foreach (var item in _folderActions)
        {
            var mutates = item.Tag is true;
            item.Enabled = inFolder && !(busy && mutates);
            var reason = item.Enabled ? null
                : !inFolder ? (_navigator.Committed is null ? Strings.FsNothingDisplayed : Strings.FsNotAtRoot)
                : Strings.FsOperationBusy(_gate.Current);
            item.AccessibleDescription = reason is null ? null : Strings.ActionUnavailable(reason);
            item.ToolTipText = item.AccessibleDescription;
        }

        foreach (var (source, copy) in _mirrors)
        {
            copy.Enabled = source.Enabled;
            copy.AccessibleDescription = source.AccessibleDescription;
            copy.ToolTipText = source.ToolTipText;
        }
    }

    // ---------------------------------------------------------------- listing

    private Task NavigateAsync(string? path, string? focusName = null) => ShowAsync(() => _navigator.NavigateAsync(path, focusName));

    private Task RefreshAsync(string? focusName = null) => ShowAsync(() => _navigator.RefreshAsync(focusName));

    private Task GoUpAsync() => ShowAsync(_navigator.GoUpAsync);

    private Task ChangePageAsync(int direction) => ShowAsync(() => _navigator.ChangePageAsync(direction));

    private async Task ShowAsync(Func<Task<FileBrowserLoadResult>> request)
    {
        SetStatus(Strings.FsLoading);
        var result = await request();
        Apply(result);
    }

    /// <summary>Renders a load result: only the newest committed view, an explicit failure, or nothing for a discarded one.</summary>
    private void Apply(FileBrowserLoadResult result)
    {
        if (IsDisposed || _lifetime.IsCancellationRequested)
        {
            return;
        }

        switch (result.Outcome)
        {
            case FileBrowserOutcome.Committed when ReferenceEquals(result.View, _navigator.Committed):
                Render(result.View!);
                break;
            case FileBrowserOutcome.Failed:
                var reason = ErrorText(result.Error!);
                if (result.View is { } kept)
                {
                    // The previous view stays as it was, consistent in itself; the status says what failed.
                    if (!ReferenceEquals(kept, _view))
                    {
                        Render(kept);
                    }

                    var message = Strings.FsLoadFailedKeeping(result.Request?.Path, kept.Path, reason);
                    SetStatus(message);
                    DialogUi.ShowError(this, Text, message);
                }
                else
                {
                    RenderUnavailable(result.Request?.Path, reason);
                }

                break;
            case FileBrowserOutcome.Ignored:
                if (_view is { } shown)
                {
                    SetStatus(PageInfo(shown));
                }

                break;
        }
    }

    /// <summary>
    /// Renders a committed view. Rows are updated in place by NAS path. A view of another folder or page is a navigation: its focus
    /// name or its first row is selected and the list gets the keyboard focus. A reload of the page already shown (F5, or the reload after an
    /// operation ended, possibly long after it started) keeps the user's selection and focus, gives a vanished focused row's neighbour the focus,
    /// selects nothing for the user and does not take the keyboard focus from another control; only an explicit focus name (a created or renamed
    /// item) is selected.
    /// </summary>
    private void Render(FileBrowserView view)
    {
        var reload = _view is { } shown && shown.Path == view.Path && shown.Offset == view.Offset && ListSync.RowCount(_list) > 0;
        _view = view;
        var ordered = view.Items
            .OrderByDescending(i => i.IsDirectory)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        ListSync.Apply(_list, ordered.Select(item => new GridRow(
            item.Path,
            [
                item.Name,
                item.IsDirectory || item.Size is null ? string.Empty : Strings.FormatSize(item.Size.Value),
                view.IsShareList ? Strings.TypeShare : ShellTypeName.Describe(item),
                item.Modified is { } m ? m.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture) : string.Empty,
            ],
            item)).ToList(), reorder: true);

        Text = SessionWindows.Title(this, Strings.FsTitle(view.Path));
        _pathBox.Text = view.Path ?? Strings.FsRootPath;
        _prev.Enabled = view.HasPrevious;
        _next.Enabled = view.HasNext;
        SetStatus(PageInfo(view));
        UpdateActions();

        var named = view.FocusName is null
            ? null
            : _list.Items.Cast<ListViewItem>().FirstOrDefault(i => i.Tag is FileStationItem item && string.Equals(item.Name, view.FocusName, StringComparison.Ordinal));
        if (named is not null)
        {
            ListSync.Focus(_list, named.Name);
        }
        else if (!reload)
        {
            ListSync.Focus(_list); // navigation: the first row (an empty folder keeps the empty, focusable list)
        }

        if ((!reload || named is not null) && !_prev.Focused && !_next.Focused)
        {
            _list.Select();
        }
    }

    /// <summary>Nothing could be displayed yet: an explicit, empty state without actions instead of a stale or mixed one.</summary>
    private void RenderUnavailable(string? path, string reason)
    {
        _view = null;
        _list.Items.Clear();
        Text = SessionWindows.Title(this, Strings.FsUnavailableTitle(path));
        _pathBox.Text = path ?? Strings.FsRootPath;
        _prev.Enabled = false;
        _next.Enabled = false;
        var message = Strings.FsUnavailable(path, reason);
        SetStatus(message);
        UpdateActions();
        DialogUi.ShowError(this, Text, message);
        _list.Select();
    }

    private string PageInfo(FileBrowserView view)
    {
        var pages = Math.Max(1, (view.Total + PageSize - 1) / PageSize);
        return Strings.FsPageInfo(view.Offset + 1, view.Offset + view.Items.Count, view.Total, view.Offset / PageSize + 1, pages);
    }

    private IReadOnlyList<FileStationItem> Selected() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(i => (FileStationItem)i.Tag!).ToList();

    private void SetStatus(string text)
    {
        if (!IsDisposed)
        {
            DialogUi.ReplaceText(_statusBox, text);
        }
    }

    /// <summary>
    /// The answer to a command of this window: the focusable status box, a sound and an announcement in its category (a refusal
    /// such as "Nic nie zaznaczono" must not be a sound only, and a label cannot be reached with the keyboard).
    /// </summary>
    private void Notify(string text, NoticeKind kind = NoticeKind.Warning)
    {
        SetStatus(text);
        CompletionSound.Play(kind);
        DialogUi.Announce(_statusBox, text, kind);
    }

    private void NotifyBusy() => Notify(Strings.FsOperationBusy(_gate.Current));

    /// <summary>The source of this window's history entries (its name without the NAS context).</summary>
    private static string HistorySource => Strings.HubEntryTitle(HubEntry.Files);

    /// <summary>
    /// An operation outcome this window reports: status box, sound and an announcement in its category. Never a modal message: the
    /// operation ran in the background while the user may be typing elsewhere in the window; the session's history (Ctrl+Shift+T) keeps it.
    /// </summary>
    private void Announce(string text, NoticeKind kind) => Notify(text, kind);

    /// <summary>
    /// Delete, F2, Ctrl+C and Ctrl+X act on the selected items, so they act only while the list has the focus. They are menu shortcuts of
    /// the whole window; pressed in the path or status box or on a button they would act on a selection the user is not in (and in a text box
    /// Ctrl+C must copy the text). Ctrl+V pastes into the displayed folder from anywhere but a text box, where it belongs to the box.
    /// </summary>
    internal static bool ShortcutAppliesTo(Keys keyData, Control? focused) => keyData switch
    {
        Keys.Delete or Keys.F2 or (Keys.Control | Keys.C) or (Keys.Control | Keys.X) => focused is ListView,
        Keys.Control | Keys.V => focused is not TextBoxBase,
        _ => true,
    };

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData) =>
        ShortcutAppliesTo(keyData, ActiveControl) && base.ProcessCmdKey(ref msg, keyData);

    // ---------------------------------------------------------------- keyboard

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.KeyData)
        {
            case Keys.Enter:
                e.Handled = e.SuppressKeyPress = true;
                _ = OpenSelectionAsync();
                break;
            case Keys.Back:
                e.Handled = e.SuppressKeyPress = true;
                _ = GoUpAsync();
                break;
            case Keys.Control | Keys.A:
                e.Handled = e.SuppressKeyPress = true;
                _list.BeginUpdate();
                foreach (ListViewItem row in _list.Items)
                {
                    row.Selected = true;
                }

                _list.EndUpdate();
                break;
            case Keys.Control | Keys.Space:
                e.Handled = e.SuppressKeyPress = true;
                if (_list.FocusedItem is { } focused)
                {
                    focused.Selected = !focused.Selected;
                }

                break;
        }
    }

    // ---------------------------------------------------------------- open / download

    /// <summary>
    /// Enter, the Open button and Open in the menus: a folder (or a shared folder) is displayed, a file is opened in the program Windows associates
    /// with it (<see cref="OpenFileAsync"/>). Open acts on one item; Download (Ctrl+S) saves several at once.
    /// </summary>
    private async Task OpenSelectionAsync()
    {
        if (_navigator.Capture(Selected()) is not { Selection.Count: > 0 } context)
        {
            Notify(Strings.FsNothingSelected);
            return;
        }

        if (context.Selection.Count > 1)
        {
            Notify(Strings.FsOpenOneItem);
            return;
        }

        var item = context.Selection[0];
        if (item.IsDirectory || context.Path is null)
        {
            await NavigateAsync(item.Path);
            return;
        }

        await OpenFileAsync(item);
    }

    /// <summary>
    /// Opens a NAS file in a program of this computer. The file is downloaded, as a session operation, into a folder of its own under the user's
    /// temporary folder (<see cref="LocalCopyStore"/>) and handed to Windows; the session then saves the changes made to that copy back to the NAS
    /// (<see cref="OpenedFileTracker"/>). A copy opened before in this session is opened again instead of a new download while it may hold changes
    /// the NAS lacks or while the NAS still has the version it was made from. A copy of a file the account may not change is read-only. A type
    /// Windows counts as able to run code asks first.
    /// </summary>
    private async Task OpenFileAsync(FileStationItem item)
    {
        var tracker = _session.OpenedFiles;
        SetStatus(Strings.FsOpenChecking(item.Name));
        FileStationDetails details;
        try
        {
            details = await _service.GetDetailsAsync(item.Path, _lifetime.Token);
        }
        catch (Exception ex) when (IsCancelled(ex))
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!IsDisposed)
            {
                RestoreStatus();
                DialogUi.ShowError(this, Text, Strings.FsOpenFailed(item.Name, ErrorText(ex)));
            }

            return;
        }

        if (IsDisposed || tracker.IsEnded)
        {
            return;
        }

        if (details.IsDirectory == true)
        {
            await NavigateAsync(item.Path); // it has become a folder since the list was read
            return;
        }

        // A copy that may hold changes the NAS lacks, or that was made from the version the NAS still has, is opened again. Otherwise a new copy
        // of the current version is made; the earlier one stays on the list of opened files (see OpenedFileTracker.Find).
        var version = NasFileStamp.From(details);
        if (tracker.Find(item.Path) is { } earlier
            && LocalCopyStore.Stat(earlier.LocalPath) is { } stat
            && (earlier.InSave || earlier.HasUnsavedChanges || stat != earlier.Synced.Stat || (version is not null && version == earlier.NasVersion)))
        {
            Launch(earlier.LocalPath, item.Name, Strings.FsOpenedAgain(item.Name));
            return;
        }

        if (FileLauncher.MayRunCode(item.Name)
            && !ConfirmDialog.YesNo(this, Strings.FsOpenRunsCodeTitle, Strings.FsOpenRunsCode(item.Name)))
        {
            RestoreStatus();
            return;
        }

        var lease = _gate.TryEnter("open");
        if (lease is null)
        {
            NotifyBusy();
            return;
        }

        string copy;
        OperationSnapshot final;
        try
        {
            UpdateActions();
            try
            {
                copy = tracker.Store.CreateCopyPath(item.Name);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                RestoreStatus();
                DialogUi.ShowError(this, Text, Strings.FsOpenFailed(item.Name, ErrorText(ex)));
                return;
            }

            if (StartOperation(_service.DownloadOperation([item.Path], copy)) is not { } operation)
            {
                tracker.Store.Delete(copy);
                return;
            }

            // Like a NAS task: a quick download only says so in the status; a long one gets its preview after a moment.
            _session.OperationsUi.Watch(operation, this);
            SetStatus(Strings.FsOpenDownloading(item.Name));
            _ = ShowPreviewIfStillRunningAsync(operation);
            final = await operation.WhenSettledAsync();
            if (final.State != OperationState.Succeeded)
            {
                tracker.Store.Delete(copy);
                if (!IsDisposed)
                {
                    UpdateActions();
                    ReportOperation(operation, final);
                }

                return;
            }
        }
        finally
        {
            lease.Dispose();
            UpdateActions();
        }

        LocalFileStamp content;
        var readOnly = details.AclWrite == false;
        try
        {
            content = await Task.Run(() =>
            {
                if (readOnly)
                {
                    // The program that opens it then refuses to save over it, which is what the NAS would do.
                    File.SetAttributes(copy, File.GetAttributes(copy) | FileAttributes.ReadOnly);
                }

                return LocalCopyStore.Fingerprint(copy);
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            tracker.Store.Delete(copy);
            if (!IsDisposed)
            {
                RestoreStatus();
                DialogUi.ShowError(this, Text, Strings.FsOpenFailed(item.Name, ErrorText(ex)));
            }

            return;
        }

        if (tracker.IsEnded)
        {
            tracker.Store.Delete(copy);
            return;
        }

        tracker.Add(item.Path, copy, version, content, readOnly);
        Launch(copy, item.Name, readOnly ? Strings.FsOpenedReadOnly(item.Name) : Strings.FsOpened(item.Name));
    }

    /// <summary>Hands a copy to Windows; the result goes to the status box (with a sound and an announcement) or, when Windows refused, an error.</summary>
    private void Launch(string copy, string name, string opened)
    {
        var error = FileLauncher.Open(copy);
        if (IsDisposed)
        {
            return;
        }

        if (error is null)
        {
            Notify(opened, NoticeKind.Result);
        }
        else
        {
            RestoreStatus();
            DialogUi.ShowError(this, Text, Strings.FsLaunchFailed(name, ErrorText(error), copy));
        }
    }

    /// <summary>The page information again, after a command that ended without a result of its own.</summary>
    private void RestoreStatus()
    {
        if (_view is not null)
        {
            SetStatus(PageInfo(_view));
        }
    }

    private void ShowOpenedFiles()
    {
        using var dialog = new OpenedFilesForm(_session);
        dialog.ShowDialog(this);
        _list.Select();
    }

    private Task DownloadSelectionAsync() =>
        _navigator.Capture(Selected()) is { } context ? DownloadItemsAsync(context.Selection, context.Path) : Task.CompletedTask;

    /// <param name="folder">The folder the items were listed in (names the archive of several items).</param>
    private async Task DownloadItemsAsync(IReadOnlyList<FileStationItem> selection, string? folder)
    {
        if (selection.Count == 0)
        {
            Notify(Strings.FsNothingSelected);
            return;
        }

        var lease = _gate.TryEnter("download");
        if (lease is null)
        {
            NotifyBusy();
            return;
        }

        try
        {
            var asArchive = selection.Count > 1 || selection[0].IsDirectory;
            string suggested;
            if (selection.Count == 1)
            {
                suggested = selection[0].PromisedFileName;
            }
            else
            {
                var folderName = folder is null ? null : folder[(folder.LastIndexOf('/') + 1)..];
                suggested = (string.IsNullOrEmpty(folderName) ? Strings.FsMultipleArchiveName : folderName) + ".zip";
            }

            // The NAS name is only a proposal: a Windows-safe version of it is shown, and the user may change it.
            using var dialog = new SaveFileDialog
            {
                Title = Strings.FsSaveTitle,
                FileName = SaveTargets.Suggest(suggested),
                OverwritePrompt = true,
                Filter = asArchive ? Strings.FsSaveFilterZip : Strings.FsSaveFilterAll,
                AddExtension = asArchive,
                DefaultExt = asArchive ? "zip" : string.Empty,
            };
            if (dialog.ShowDialog(this) != DialogResult.OK || !SaveTargets.Accept(this, dialog.FileName))
            {
                return;
            }

            var paths = selection.Select(i => i.Path).ToList();
            await RunOperationAsync(_service.DownloadOperation(paths, dialog.FileName), lease, refreshFolder: null, previewAtOnce: true);
        }
        finally
        {
            lease?.Dispose();
            UpdateActions();
        }
    }

    // ---------------------------------------------------------------- upload

    /// <summary>Takes the gate and freezes the displayed folder as the target; null (with a message) when not possible.</summary>
    private (FileActionContext Context, FileOperationLease Lease)? BeginFolderOperation(string operation)
    {
        var lease = _gate.TryEnter(operation);
        if (lease is null)
        {
            NotifyBusy();
            return null;
        }

        var context = _navigator.Capture(Selected());
        if (context is not { Path: not null })
        {
            lease.Dispose();
            Notify(context is null ? Strings.FsNothingDisplayed : Strings.FsNotAtRoot);
            return null;
        }

        UpdateActions();
        return (context, lease);
    }

    private async Task UploadFilesDialogAsync()
    {
        if (BeginFolderOperation("upload") is not { } begun)
        {
            return;
        }

        var lease = begun.Lease;
        try
        {
            using var dialog = new OpenFileDialog { Title = Strings.FsUploadFilesTitleTo(begun.Context.Path!), Multiselect = true, CheckFileExists = true };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                await UploadPathsAsync(begun.Context.Path!, dialog.FileNames, lease);
            }
        }
        finally
        {
            lease?.Dispose();
            UpdateActions();
        }
    }

    private async Task UploadFolderDialogAsync()
    {
        if (BeginFolderOperation("upload") is not { } begun)
        {
            return;
        }

        var lease = begun.Lease;
        try
        {
            using var dialog = new FolderBrowserDialog { Description = Strings.FsUploadFolderDescriptionTo(begun.Context.Path!), UseDescriptionForTitle = true };
            if (dialog.ShowDialog(this) == DialogResult.OK)
            {
                await UploadPathsAsync(begun.Context.Path!, [dialog.SelectedPath], lease);
            }
        }
        finally
        {
            lease?.Dispose();
            UpdateActions();
        }
    }

    // ---------------------------------------------------------------- clipboard (one for the NAS and Windows)

    /// <summary>
    /// Copy (Ctrl+C) and Cut (Ctrl+X): the selected items go on the Windows clipboard, for Paste in another folder of the NAS or in File
    /// Explorer. Nothing is sent or deleted here; a cut moves the items only when it is pasted, and the paste is an operation of the session.
    /// </summary>
    private async Task PlaceOnClipboardAsync(bool move)
    {
        if (_navigator.Capture(Selected()) is not { Path: not null } context)
        {
            Notify(_navigator.Committed is null ? Strings.FsNothingDisplayed : Strings.FsNotAtRoot);
            return;
        }

        if (context.Selection.Count == 0)
        {
            Notify(Strings.FsNothingSelected);
            return;
        }

        var placed = _session.Clipboard.PlaceAsync(context.Selection, move, out var export);
        if (!await placed)
        {
            if (!IsDisposed)
            {
                Notify(Strings.FsClipNotPlaced);
            }

            return;
        }

        if (IsDisposed)
        {
            return;
        }

        Notify(Strings.FsClipPlaced(context.Selection.Count, move), NoticeKind.Result);
        await ReportExplorerReadinessAsync(export);
    }

    /// <summary>
    /// The listing for File Explorer runs while the items wait on the clipboard. Items Explorer will not receive, or a listing that failed,
    /// are told now (status box, announcement and the session's history), not first in the middle of a paste in Explorer; a paste on the NAS
    /// needs no listing and is not affected.
    /// </summary>
    private async Task ReportExplorerReadinessAsync(ClipboardExport export)
    {
        string? text = null;
        try
        {
            var plan = await export.Plan;
            if (plan.Skipped.Count > 0)
            {
                text = Strings.FsClipExplorerSkips(plan.Skipped);
            }
        }
        catch (Exception ex) when (IsCancelled(ex))
        {
            return; // the items left the clipboard before the listing ended
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            text = Strings.FsClipExplorerUnavailable(ErrorText(ex));
        }

        if (text is null || IsDisposed || !ReferenceEquals(_session.Clipboard.Current, export))
        {
            return;
        }

        Notify(text);
        _session.Notices.Record(NoticeKind.Warning, text, HistorySource);
    }

    /// <summary>
    /// Paste (Ctrl+V) into the displayed folder. Items copied or cut in this program are copied or moved on the NAS (no byte passes through
    /// this computer); files copied or cut in Windows are uploaded, and after a cut there the originals are deleted from this computer only
    /// for files the NAS confirmed.
    /// </summary>
    private Task PasteAsync() => _session.Clipboard.Current is { } export ? PasteFromNasAsync(export) : PasteFromWindowsAsync();

    private async Task PasteFromNasAsync(ClipboardExport export)
    {
        UpdateActionsSoon();
        var paths = export.Paths;
        var move = export.Move;
        var names = paths.Select(NasPasteRules.NameOf).ToList();
        var result = await _commands.PasteAsync(
            paths,
            move,
            context => ResolveConflictPolicyAsync(
                context.Path!,
                names,
                move ? Strings.ConflictTitleMove(context.Path!) : Strings.ConflictTitlePaste(context.Path!),
                move ? Strings.ConflictMoveButton : Strings.ConflictPasteButton,
                move ? Strings.ConflictMoveButtonName : Strings.ConflictPasteButtonName));
        if (move && result.Operation is { State: not OperationState.Failed })
        {
            // The originals moved (or some did): like a cut pasted in File Explorer, it cannot be pasted a second time.
            _session.Clipboard.Clear(export);
        }

        Report(result, move ? Strings.FsMoved(paths.Count) : Strings.FsCopied(paths.Count));
    }

    private async Task PasteFromWindowsAsync()
    {
        if (BeginFolderOperation("upload") is not { } begun)
        {
            return;
        }

        var lease = begun.Lease;
        try
        {
            // Nothing is sent unless the clipboard gave paths. A clipboard held by another program can show up either as an exception
            // (Busy) or, when OLE answers from what it remembered for this process, as files listed but none given (Unreadable).
            var clip = WindowsFileClipboard.ReadForPaste();
            switch (clip.State)
            {
                case FileClipboardState.Busy:
                    Notify(Strings.FsClipboardBusy);
                    return;
                case FileClipboardState.Unreadable:
                    Notify(Strings.FsClipboardUnreadable);
                    return;
                case FileClipboardState.Empty:
                    Notify(Strings.FsClipboardEmpty);
                    return;
            }

            var final = await UploadPathsAsync(begun.Context.Path!, clip.Paths, lease, move: clip.Cut);
            if (clip.Cut && final?.Removal is { Outcome: RemovalOutcome.Removed })
            {
                // Every original moved: like a cut pasted in File Explorer, the clipboard no longer offers the files.
                WindowsFileClipboard.ClearCutIfUnchanged(clip.Sequence);
            }
        }
        finally
        {
            lease?.Dispose();
            UpdateActions();
        }
    }

    /// <summary>
    /// Copy to… (Ctrl+Shift+C) and Move to… (Ctrl+Shift+X): the selected items go to a folder of the NAS chosen in a list or typed as a path,
    /// without the clipboard.
    /// </summary>
    private async Task TransferToAsync(bool move)
    {
        UpdateActionsSoon();
        var result = await _commands.TransferToAsync(
            Selected(),
            move,
            context =>
            {
                var count = context.Selection.Count;
                using var picker = new NasFolderPickerForm(
                    _session,
                    context.Path!,
                    allowCreate: true,
                    move ? Strings.FsMoveToTitle(count) : Strings.FsCopyToTitle(count),
                    move ? Strings.FsMoveHere : Strings.FsCopyHere);
                return Task.FromResult(picker.ShowDialog(this) == DialogResult.OK ? picker.SelectedPath : null);
            },
            (context, destination) => ResolveConflictPolicyAsync(
                destination,
                context.Selection.Select(i => i.Name).ToList(),
                move ? Strings.ConflictTitleMove(destination) : Strings.ConflictTitleCopy(destination),
                move ? Strings.ConflictMoveButton : Strings.ConflictCopyButton,
                move ? Strings.ConflictMoveButtonName : Strings.ConflictCopyButtonName));
        var count = result.Context?.Selection.Count ?? 0;
        Report(result, move ? Strings.FsMoved(count) : Strings.FsCopied(count));
    }

    /// <param name="target">The folder frozen when the action started (shown in the dialogs).</param>
    /// <param name="move">Files cut in Windows: each original is deleted from this computer once the NAS confirmed its copy.</param>
    /// <returns>The final state of the upload, or null when nothing was started.</returns>
    private async Task<OperationSnapshot?> UploadPathsAsync(string target, IReadOnlyList<string> localPaths, FileOperationLease lease, bool move = false)
    {
        var topNames = localPaths
            .Select(p => Path.GetFileName(p.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)))
            .Where(n => n.Length > 0)
            .ToList();
        var decision = await ResolveConflictsAsync(
            target,
            topNames,
            move ? Strings.ConflictTitleMove(target) : Strings.ConflictTitleUploadTo(target),
            move ? Strings.ConflictMoveButton : Strings.ConflictUploadButton,
            move ? Strings.ConflictMoveButtonName : Strings.ConflictUploadButtonName);
        if (decision is not { } chosen)
        {
            return null;
        }

        // Files found in the target are not sent with "keep existing"; the result names them as kept.
        return await RunOperationAsync(
            _service.UploadOperation(localPaths, target, chosen.Policy, chosen.ExistingFiles, moveSources: move), lease, refreshFolder: target, previewAtOnce: true);
    }

    private async Task<FileConflictPolicy?> ResolveConflictPolicyAsync(
        string target, IReadOnlyList<string> names, string title, string confirmText, string confirmName) =>
        (await ResolveConflictsAsync(target, names, title, confirmText, confirmName))?.Policy;

    /// <summary>
    /// Checks the names against every entry of <paramref name="target"/>, read page by page (<see cref="FileStationService.FindExistingNamesAsync"/>,
    /// case-sensitive like the NAS volume). Only a complete check without a collision skips the question; a collision, or a check that could
    /// not see the whole folder, asks the user with a note on what was checked. A failed check sends nothing and is reported: the displayed page
    /// is never used instead. Null means the user cancelled or nothing can be sent.
    /// </summary>
    private async Task<(FileConflictPolicy Policy, IReadOnlySet<string> ExistingFiles)?> ResolveConflictsAsync(
        string target, IReadOnlyList<string> names, string title, string confirmText, string confirmName)
    {
        ExistingNames scan;
        try
        {
            scan = await _service.FindExistingNamesAsync(target, names.Distinct(StringComparer.Ordinal).ToList(), _lifetime.Token);
        }
        catch (Exception ex) when (IsCancelled(ex))
        {
            return null;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!IsDisposed)
            {
                DialogUi.ShowError(this, Text, Strings.ConflictCheckFailed(target, ErrorText(ex)));
            }

            return null;
        }

        if (IsDisposed)
        {
            return null;
        }

        var conflicts = names.Where(scan.Found.Contains).Distinct(StringComparer.Ordinal).ToList();
        if (conflicts.Count == 0 && scan.Complete)
        {
            return (FileConflictPolicy.Skip, scan.FoundFiles);
        }

        using var dialog = new ConflictPolicyForm(title, conflicts, confirmText, confirmName, scan.Complete ? null : Strings.ConflictScanIncomplete(scan, target));
        return dialog.ShowDialog(this) == DialogResult.OK ? (dialog.Policy, scan.FoundFiles) : null;
    }

    // ---------------------------------------------------------------- operation runner

    /// <summary>
    /// Registers <paramref name="request"/> as an operation of the session and waits until it settles, then reports its outcome while
    /// this window is open. <paramref name="lease"/> (the session's gate) is released when the operation settles, also after this window
    /// was closed. <paramref name="refreshFolder"/> is reloaded afterwards when something was sent and it is still displayed.
    /// </summary>
    private async Task<OperationSnapshot?> RunOperationAsync(OperationRequest request, FileOperationLease lease, string? refreshFolder, bool previewAtOnce)
    {
        try
        {
            if (StartOperation(request) is not { } operation)
            {
                return null;
            }

            if (previewAtOnce)
            {
                _session.OperationsUi.Watch(operation, this);
                _session.OperationsUi.ShowPreview(operation, this);
            }
            else
            {
                FollowTask(operation);
            }

            var final = await operation.WhenSettledAsync();
            lease.Dispose();
            if (IsDisposed)
            {
                return final; // the session reports outcomes nobody is showing
            }

            UpdateActions();
            ReportOperation(operation, final);
            if (final.Sent && refreshFolder is not null && _navigator.IsDisplayed(refreshFolder) && !_lifetime.IsCancellationRequested)
            {
                await RefreshAsync();
            }

            return final;
        }
        finally
        {
            lease.Dispose();
            UpdateActions();
        }
    }

    /// <summary>Starts the operation unless an operation on the same items is active (or unknown and the user declines).</summary>
    private TrackedOperation? StartOperation(OperationRequest request)
    {
        var start = _session.Operations.TryStart(request);
        if (start.Refusal == OperationStartRefusal.ConflictUncertain)
        {
            if (!_session.OperationsUi.ConfirmOverUncertain(this, start.Conflict!))
            {
                return null;
            }

            start = _session.Operations.TryStart(request, allowOverUncertain: true);
        }

        if (start.Operation is { } operation)
        {
            return operation;
        }

        Notify(start.Conflict is { } other ? Strings.OpConflictActive(other.Snapshot) : Strings.OpShuttingDown);
        return null;
    }

    /// <summary>A NAS task: this window reports it; its preview opens only if it is still running after a moment.</summary>
    private void FollowTask(TrackedOperation operation)
    {
        _session.OperationsUi.Watch(operation, this);
        SetStatus(Strings.OpStartedOnNas(operation.Target));
        _ = ShowPreviewIfStillRunningAsync(operation);
    }

    private async Task ShowPreviewIfStillRunningAsync(TrackedOperation operation)
    {
        await Task.WhenAny(operation.WhenSettledAsync(), Task.Delay(TaskPreviewDelay));
        if (!IsDisposed && operation.Snapshot.IsActive)
        {
            _session.OperationsUi.ShowPreview(operation, this);
        }
    }

    /// <summary>
    /// The outcome in the status box; announced in its category when no preview or open operation list shows it (not a modal message,
    /// which would take the focus and the next keys from whatever the user is doing while the transfer or task runs; the history keeps every outcome).
    /// </summary>
    private void ReportOperation(TrackedOperation operation, OperationSnapshot final)
    {
        var message = Strings.OpOutcome(final);
        SetStatus(message);
        if (_session.OperationsUi.IsPreviewVisible(operation) || _session.OperationsUi.IsListOpen)
        {
            return; // the preview or the operation list shows and announces it
        }

        Announce(message, OperationsUi.KindOf(final));
    }

    // ---------------------------------------------------------------- mutations (one gate, frozen targets)

    /// <summary>Shows the outcome of a command; a refresh happens only when its folder is still displayed.</summary>
    private void Report(FileCommandResult result, string doneMessage)
    {
        if (IsDisposed)
        {
            return;
        }

        UpdateActions();
        if (result.Operation is { } operation)
        {
            ReportCommandOperation(result, operation);
            return;
        }

        switch (result.Status)
        {
            case FileCommandStatus.Conflict:
                if (result.Conflict is not { } other)
                {
                    Notify(Strings.OpShuttingDown);
                }
                else if (other.Snapshot.IsActive)
                {
                    Notify(Strings.OpConflictActive(other.Snapshot));
                }
                else if (_view is not null)
                {
                    SetStatus(PageInfo(_view)); // the user declined to start over an unknown outcome
                }

                break;
            case FileCommandStatus.Busy:
                NotifyBusy();
                break;
            case FileCommandStatus.Done:
                var done = result.Refresh is null ? Strings.FsDoneIn(doneMessage, result.Context?.Path) : doneMessage;
                if (result.Refresh is { } refresh)
                {
                    Apply(refresh);
                }

                Notify(done, NoticeKind.Result);
                _session.Notices.Record(NoticeKind.Result, done, HistorySource); // kept in the session's history
                break;
            case FileCommandStatus.Failed:
                var failed = Strings.OperationFailed(ErrorText(result.Error!));
                _session.Notices.Record(NoticeKind.Failure, failed, HistorySource);
                DialogUi.ShowError(this, Text, failed); // the user waits for this command in this window: its modal message stays
                break;
            case FileCommandStatus.Cancelled:
                if (_view is not null)
                {
                    SetStatus(PageInfo(_view));
                }

                break;
            default:
                Notify(Strings.FsCommandStatus(result.Status));
                break;
        }
    }

    /// <summary>
    /// A delete or paste ran as a session operation: the reloaded folder is shown, and the outcome is told in the words of
    /// <see cref="Strings.OpOutcome"/> (a finished NAS task is not reported as "N items deleted"). It is announced in its category unless the
    /// operation's preview or the operation list already shows it (no modal message).
    /// </summary>
    private void ReportCommandOperation(FileCommandResult result, OperationSnapshot operation)
    {
        if (result.Refresh is { } refresh)
        {
            Apply(refresh);
        }

        var message = Strings.OpOutcome(operation);
        var shown = _session.OperationsUi.IsListOpen
            || (_session.Operations.Operations.FirstOrDefault(o => o.Id == operation.Id) is { } tracked && _session.OperationsUi.IsPreviewVisible(tracked));
        SetStatus(message);
        if (!shown)
        {
            // An unknown or failed outcome is announced as a warning or failure, not a modal message (the NAS task ran while the user could
            // go on working in this window); the session's history keeps it (Ctrl+Shift+T).
            Announce(message, OperationsUi.KindOf(operation));
        }
    }

    private async Task NewFolderAsync()
    {
        string? created = null;
        UpdateActionsSoon();
        var result = await _commands.CreateFolderAsync(
            context =>
            {
                using var prompt = new TextPromptForm(Strings.FsNewFolderTitleIn(context.Path!), Strings.FsNewFolderLabel, Strings.FsNewFolderName, string.Empty);
                created = prompt.ShowDialog(this) == DialogResult.OK ? prompt.Value : null;
                return Task.FromResult(created);
            },
            _lifetime.Token);
        Report(result, Strings.FsFolderCreated(created ?? string.Empty));
    }

    private async Task RenameSelectionAsync()
    {
        string? renamed = null;
        UpdateActionsSoon();
        var result = await _commands.RenameAsync(
            Selected(),
            (_, item) =>
            {
                using var prompt = new TextPromptForm(Strings.FsRenameTitleFor(item.Path), Strings.FsRenameLabel, Strings.FsRenameName, item.Name);
                renamed = prompt.ShowDialog(this) == DialogResult.OK ? prompt.Value : null;
                return Task.FromResult(renamed);
            },
            _lifetime.Token);
        Report(result, Strings.FsRenamed(renamed ?? string.Empty));
    }

    private async Task DeleteSelectionAsync()
    {
        UpdateActionsSoon();
        var result = await _commands.DeleteAsync(
            Selected(),
            context =>
            {
                var names = context.Selection.Select(i => i.Name).ToList();
                return Task.FromResult(DialogUi.ConfirmDestructive(this, Strings.FsConfirmDeleteIn(context.Path!, names), Strings.FsConfirmDeleteTitle));
            });
        Report(result, Strings.FsDeleted(result.Context?.Selection.Count ?? 0));
    }

    /// <summary>The gate is taken synchronously by the command; the menu reflects it once the command reached its first await.</summary>
    private void UpdateActionsSoon()
    {
        if (!IsDisposed && IsHandleCreated)
        {
            BeginInvoke(UpdateActions);
        }
    }

    // ---------------------------------------------------------------- search, properties, favorites

    private async Task SearchAsync()
    {
        if (_navigator.Committed is not { Path: { } scope })
        {
            Notify(Strings.ToolsNoFolder);
            return;
        }

        using var dialog = new SearchForm(_service, scope);
        if (dialog.ShowDialog(this) != DialogResult.OK || dialog.SelectedItems.Count == 0)
        {
            _list.Select();
            return;
        }

        var items = dialog.SelectedItems;
        if (dialog.Outcome == SearchOutcome.Download)
        {
            var first = items[0].Path;
            await DownloadItemsAsync(items, first.LastIndexOf('/') <= 0 ? null : first[..first.LastIndexOf('/')]);
            return;
        }

        var path = items[0].Path;
        var slash = path.LastIndexOf('/');
        await NavigateAsync(slash <= 0 ? null : path[..slash], items[0].Name);
    }

    private void ShowProperties()
    {
        var selection = _navigator.Capture(Selected())?.Selection ?? [];
        if (selection.Count != 1)
        {
            Notify(selection.Count == 0 ? Strings.FsNothingSelected : Strings.FsOneItemNeeded);
            return;
        }

        using var dialog = new PropertiesForm(_service, selection[0]);
        dialog.ShowDialog(this);
        _list.Select();
    }

    private static string FolderName(string path) => path[(path.LastIndexOf('/') + 1)..];

    private async Task AddFavoriteAsync()
    {
        if (BeginFolderOperation("favorite") is not { } begun)
        {
            return;
        }

        var path = begun.Context.Path!;
        var name = FolderName(path);
        if (await TryRunAsync(begun.Lease, () => _service.AddFavoriteAsync(path, name, _lifetime.Token)))
        {
            Notify(Strings.FavAdded(name), NoticeKind.Result);
        }
    }

    private async Task RemoveFavoriteAsync()
    {
        if (BeginFolderOperation("favorite") is not { } begun)
        {
            return;
        }

        var path = begun.Context.Path!;
        var name = FolderName(path);
        if (await TryRunAsync(begun.Lease, () => _service.DeleteFavoriteAsync(path, _lifetime.Token)))
        {
            Notify(Strings.FavRemoved(name), NoticeKind.Result);
        }
    }

    private async Task ShowFavoritesAsync()
    {
        using var dialog = new FavoritesForm(_service);
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.SelectedPath is { } path)
        {
            await NavigateAsync(path);
        }
        else
        {
            _list.Select();
        }
    }

    // ---------------------------------------------------------------- archives

    private async Task CompressSelectionAsync()
    {
        if (BeginFolderOperation("archive") is not { } begun)
        {
            return;
        }

        var (context, lease) = begun;
        try
        {
            if (context.Selection.Count == 0)
            {
                Notify(Strings.FsNothingSelected);
                return;
            }

            var folder = context.Path!;
            var suggested = context.Selection.Count == 1 ? context.Selection[0].Name + ".zip" : FolderName(folder) + ".zip";
            using var prompt = new TextPromptForm(Strings.ZipTitle + " – " + folder, Strings.ZipNameLabel, Strings.ZipNameName, suggested);
            if (prompt.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var name = prompt.Value;
            if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                name += ".zip";
            }

            var paths = context.Selection.Select(i => i.Path).ToList();
            var destination = folder + "/" + name;
            await RunOperationAsync(_service.CompressOperation(paths, destination), lease, refreshFolder: folder, previewAtOnce: false);
        }
        finally
        {
            lease.Dispose();
            UpdateActions();
        }
    }

    private async Task ExtractSelectionAsync()
    {
        if (BeginFolderOperation("archive") is not { } begun)
        {
            return;
        }

        var (context, lease) = begun;
        try
        {
            if (context.Selection.Count != 1 || context.Selection[0].IsDirectory)
            {
                Notify(Strings.ExtractOneArchive);
                return;
            }

            var archive = context.Selection[0];
            var folder = context.Path!;
            using var options = new ExtractOptionsForm(archive.Name, folder);
            if (options.ShowDialog(this) != DialogResult.OK)
            {
                return;
            }

            var destination = options.Destination;
            var subfolder = options.CreateSubfolder;
            var policy = options.Policy;
            await RunOperationAsync(
                _service.ExtractOperation(archive.Path, destination, subfolder, policy), lease, refreshFolder: destination, previewAtOnce: false);
        }
        finally
        {
            lease.Dispose();
            UpdateActions();
        }
    }

    // ---------------------------------------------------------------- sharing and tasks

    private void ShowShareDialog()
    {
        var context = _navigator.Capture(Selected());
        if (context is not { Path: not null } || context.Selection.Count != 1)
        {
            Notify(context?.Path is null ? Strings.FsNotAtRoot : Strings.ShareNeedOne);
            return;
        }

        using var dialog = new ShareCreateForm(_service, context.Selection[0]);
        dialog.ShowDialog(this);
        _list.Select();
    }

    private void ShowShareLinks()
    {
        using var dialog = new SharingLinksForm(_service);
        dialog.ShowDialog(this);
        _list.Select();
    }

    private BackgroundTasksForm? _tasksForm;

    private void ShowBackgroundTasks()
    {
        if (_tasksForm is { IsDisposed: false })
        {
            _tasksForm.Activate();
            return;
        }

        _tasksForm = new BackgroundTasksForm(_service);
        _tasksForm.FormClosed += (_, _) =>
        {
            _tasksForm = null;
            if (!IsDisposed)
            {
                _list.Select();
            }
        };
        _tasksForm.Show(this);
    }

    /// <summary>Runs one NAS change under <paramref name="lease"/>, which is released when it ends.</summary>
    private async Task<bool> TryRunAsync(FileOperationLease lease, Func<Task> action)
    {
        try
        {
            await action();
            return !IsDisposed;
        }
        catch (Exception ex) when (IsCancelled(ex))
        {
            return false;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!IsDisposed)
            {
                DialogUi.ShowError(this, Text, Strings.OperationFailed(ErrorText(ex)));
            }

            return false;
        }
        finally
        {
            lease.Dispose();
            UpdateActions();
        }
    }

    private static bool IsCancelled(Exception ex) => DsmException.IsCancellation(ex) || ex is OperationCanceledException;

    /// <summary>Most failed items named in one message; the rest are counted.</summary>
    private const int ListedFailedItems = 10;

    internal static string ErrorText(Exception ex)
    {
        switch (ex)
        {
            case UploadSourceException source:
                return Strings.UploadSkipReasonText(source.Reason);
            case NasFileChangedException:
                return Strings.OpenedNasFileChanged;
            case LocalCopyChangingException:
                return Strings.OpenedCopyChanging;
            case UploadPlanTooLargeException large:
                return Strings.UploadPlanTooLarge(large);
            case ExportSkippedException skipped:
                return Strings.ExportSkipReasonText(skipped.Reason);
            case SourceKeptException kept:
                return Strings.SourceKeptReasonText(kept.Reason) + (kept.InnerException is { } why ? ": " + ErrorText(why) : string.Empty);
            case ExportPlanTooLargeException tooMany:
                return Strings.ExportPlanTooLarge(tooMany.Limit);
            case ExportListingIncompleteException incomplete:
                return Strings.ExportListingIncomplete(incomplete.Folder, incomplete.Gap);
            case InvalidDestinationException invalid:
                return Strings.DestinationProblemText(invalid.Problem, invalid.Component);
            case DestinationBusyException busy:
                return Strings.DestinationBusy(busy.DestinationText);
            case TransferIntegrityException { ExpectedBytes: { } expected, ReceivedBytes: { } received }:
                return Strings.TransferIncomplete(expected, received);
            case Core.Administration.DsmUpgradeException upgrade:
                return Strings.UpgIssue(upgrade); // a refused or stopped DSM update has its own Polish/English text
            case Core.Common.InvalidInputException input:
                return Strings.InputSummary(input.Problems); // a local check refused the request before anything was sent
            case IOException or UnauthorizedAccessException when LocalSaveErrors.Classify(ex) is var problem and not LocalSaveProblem.Other:
                return Strings.LocalSaveProblemText(problem);
        }

        if (ex is DsmException { Kind: DsmErrorKind.ItemOperationFailed } failed)
        {
            // Every failed item the NAS reported is named, not only the first.
            var items = failed.ItemErrors.Select(d => d.Identity).OfType<string>().Distinct(StringComparer.Ordinal).ToList();
            if (items.Count > 1)
            {
                return Strings.FsItemErrors(items.Take(ListedFailedItems).ToList(), Math.Max(0, items.Count - ListedFailedItems), Strings.DsmError(failed));
            }

            if (failed.Item is { } item)
            {
                return Strings.FsItemError(item, Strings.DsmError(failed));
            }
        }

        return ex is DsmException dsm ? Strings.DsmError(dsm) : ex.Message;
    }

}

/// <summary>Localized shell type names ("Dokument PDF") from the file extension.</summary>
internal static class ShellTypeName
{
    private const uint UseFileAttributes = 0x10;
    private const uint TypeName = 0x400;
    private const uint FileAttributeNormal = 0x80;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr Icon;
        public int IconIndex;
        public uint Attributes;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string DisplayName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string TypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(string path, uint attributes, ref ShFileInfo info, uint size, uint flags);

    private static readonly Dictionary<string, string> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static string Describe(FileStationItem item)
    {
        if (item.IsDirectory)
        {
            return Strings.TypeFolder;
        }

        var extension = item.Extension;
        if (extension.Length == 0)
        {
            return Strings.TypeFile;
        }

        if (Cache.TryGetValue(extension, out var cached))
        {
            return cached;
        }

        var info = new ShFileInfo();
        var result = SHGetFileInfo("x." + extension, FileAttributeNormal, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), UseFileAttributes | TypeName);
        var text = result != IntPtr.Zero && !string.IsNullOrWhiteSpace(info.TypeName) ? info.TypeName : extension.ToUpperInvariant();
        Cache[extension] = text;
        return text;
    }
}


