using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

/// <summary>Details list (<see cref="AccessibleListView"/>) that hands the Enter key to the control (ItemActivate) instead of the form's AcceptButton.</summary>
internal sealed class ModuleListView : AccessibleListView
{
    protected override bool IsInputKey(Keys keyData) => keyData == Keys.Enter || base.IsInputKey(keyData);
}

/// <summary>
/// Module hub: lists one entry per module window the connected NAS supports according to SYNO.API.Info (<see cref="HubCatalog"/>).
/// Module windows open modally, one at a time; work that must outlive a window belongs to the session (operations, DSM update,
/// Hyper Backup runs), and the hub's session box says what is still running. Application preferences are separate from NAS administration
/// ("Plik > Ustawienia programu…").
/// </summary>
internal sealed class MainHubForm : Form
{
    private readonly AppSession _session;
    private readonly SessionContext _context;
    private readonly ModuleListView _list = new();
    private readonly TextBox _sessionBox;
    private bool _returningToSignIn;
    private bool _exitingForUpdate;

    /// <summary>The module list and the session box (tests).</summary>
    internal ListView EntryList => _list;

    internal TextBox SessionBox => _sessionBox;

    /// <summary>DialogResult.Retry = back to the login form; DialogResult.Cancel = exit the program.</summary>
    public MainHubForm(AppSession session)
    {
        _session = session;
        _context = SessionContext.Of(session);
        SessionWindows.Register(this, _context);
        SessionWindows.Register(this, session.Notices);
        Text = Strings.HubTitle(_context);
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(760, 500), new Size(520, 380));

        var menu = new MenuStrip { AccessibleName = Strings.MenuBarName, TabStop = false };
        var preferences = MenuItem(Strings.MenuPreferences, (_, _) => ShowPreferences());
        preferences.ShortcutKeys = Keys.Control | Keys.Oemcomma;
        preferences.ShortcutKeyDisplayString = "Ctrl+,";
        var changeProfile = MenuItem(Strings.MenuChangeProfile, (_, _) => EndWith(DialogResult.Retry, SessionEndReason.ChangeProfile));
        var signOut = MenuItem(Strings.MenuSignOut, (_, _) => EndWith(DialogResult.Retry, SessionEndReason.SignOut));
        var exit = MenuItem(Strings.MenuExit, (_, _) => EndWith(DialogResult.Cancel, SessionEndReason.Exit));
        var file = new ToolStripMenuItem(Strings.MenuFile) { AccessibleName = Strings.Plain(Strings.MenuFile) };
        file.DropDownItems.AddRange([preferences, new ToolStripSeparator(), changeProfile, signOut, new ToolStripSeparator(), exit]);

        var operationList = MenuItem(Strings.MenuOperationList, (_, _) => session.OperationsUi.ShowList(this));
        operationList.ShortcutKeys = ModuleWindow.OperationsKey;
        var operations = new ToolStripMenuItem(Strings.MenuOperations) { AccessibleName = Strings.Plain(Strings.MenuOperations) };
        operations.DropDownItems.Add(operationList);
        operations.DropDownOpening += (_, _) => RefreshSessionBox();

        var shortcuts = MenuItem(Strings.MenuShortcuts, (_, _) => ShowInfo(Strings.ShortcutsTitle, Strings.ShortcutsLabel, Strings.ShortcutsText));
        shortcuts.ShortcutKeys = ModuleWindow.HelpKey;
        var updates = MenuItem(Strings.MenuCheckUpdates, (_, _) => AppUpdates.CheckNow(this, ExitForUpdate));
        var about = MenuItem(Strings.MenuAbout, (_, _) => ShowInfo(Strings.AboutTitle, Strings.AboutLabel, Strings.AboutText));
        var help = new ToolStripMenuItem(Strings.MenuHelp) { AccessibleName = Strings.Plain(Strings.MenuHelp) };
        help.DropDownItems.AddRange([shortcuts, updates, about]);
        menu.Items.AddRange([file, operations, help]);

        var label = DialogUi.Caption(Strings.HubListLabel);
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.MultiSelect = false;
        _list.GridLines = false;
        _list.TabStop = true;
        _list.Dock = DockStyle.Fill;
        _list.AccessibleName = Strings.HubListName;
        _list.Columns.Add(Strings.ColModule, 260);
        _list.Columns.Add(Strings.ColGroup, 150);
        _list.Columns.Add(Strings.ColSections, 320);
        _list.ItemActivate += (_, _) => OpenSelected();
        var listMenu = new ListContextMenu { AccessibleName = Strings.HubContextMenuName };
        var openItem = new ToolStripMenuItem(Strings.HubOpen) { AccessibleName = Strings.HubOpenName, ShortcutKeyDisplayString = "Enter" };
        openItem.Click += (_, _) => OpenSelected();
        listMenu.Items.Add(openItem);
        _list.ContextMenuStrip = listMenu;

        foreach (var hubItem in HubCatalog.Available(session.Capabilities))
        {
            var item = new ListViewItem(Strings.HubEntryTitle(hubItem.Entry)) { Tag = hubItem };
            item.SubItems.Add(Strings.SectionTitle(hubItem.Group));
            item.SubItems.Add(Strings.HubSections(hubItem.Sections));
            _list.Items.Add(item);
        }

        if (_list.Items.Count == 0)
        {
            var empty = new ListViewItem(Strings.HubNoModules);
            empty.SubItems.Add(string.Empty);
            empty.SubItems.Add(string.Empty);
            _list.Items.Add(empty);
        }

        var sessionLabel = DialogUi.Caption(Strings.HubSessionLabel);
        _sessionBox = DialogUi.ReadOnlyText(Strings.HubSessionName, true, 96);

        var open = DialogUi.Action(Strings.HubOpen, Strings.HubOpenName);
        var close = DialogUi.Action(Strings.HubExit, Strings.HubExitName);
        open.Click += (_, _) => OpenSelected();
        close.Click += (_, _) => EndWith(DialogResult.Cancel, SessionEndReason.Exit);

        // Tab order: module list, session box, buttons (labels are not tab stops).
        DialogUi.Stack(this, _list, label, _list, sessionLabel, _sessionBox, DialogUi.ButtonRow(open, close));
        Controls.Add(menu);
        MainMenuStrip = menu;
        AcceptButton = open;
        CancelButton = close;
        ActiveControl = _list;

        session.Expiry.Expired += OnSessionExpired;
        session.Operations.Settled += OnOperationSettled;
        session.Notices.Added += OnNoticeAdded;
        FormClosed += (_, _) => DetachFromSession();
        FormClosing += OnFormClosing;
        Activated += (_, _) => RefreshSessionBox();
        Shown += (_, _) =>
        {
            if (session.Expiry.IsExpired)
            {
                BeginInvoke(ReturnToSignIn);
                return;
            }

            RefreshSessionBox();
            FocusEntry(0, FocusCause.UserOpenedView);

            // A DSM update whose session ended (the restart ends it) is checked with this new session; the result is reported by its message.
            session.UpgradeTracking.CheckAfterSignIn();

            // A new version of this program found at program start and not offered yet (a session resumed at once) is offered here.
            AppUpdates.OfferWhenIdle(this, () => true, ExitForUpdate);
        };
    }

    /// <summary>
    /// The window of <paramref name="entry"/>, prepared as a module window (title with the NAS and account, Ctrl+Shift+T, F1). A window with
    /// sections opens at the section it showed last in this session, else at its first section.
    /// </summary>
    internal static Form CreateWindow(HubEntry entry, AppSession session)
    {
        Form window = entry switch
        {
            HubEntry.SystemStorage => new SystemStorageForm(session, session.Navigation.SystemSection ?? SystemStorageForm.SectionId.Info),
            HubEntry.Files => new FileStationForm(session),
            HubEntry.Downloads => new DownloadStationForm(session),
            HubEntry.Administration => new AdministrationForm(session, session.Navigation.AdministrationSection ?? AdministrationForm.SectionId.Users),
            HubEntry.Packages => new PackageCenterForm(session),
            HubEntry.UsbCopy => new UsbCopyForm(session),
            HubEntry.HyperBackup => new HyperBackupForm(session),
            HubEntry.Containers => new ContainerManagerForm(session),
            HubEntry.VirtualMachines => new VmmForm(session),
            HubEntry.Surveillance => new SurveillanceForm(session),
            _ => throw new ArgumentOutOfRangeException(nameof(entry), entry, null),
        };
        return ModuleWindow.Prepare(window, session);
    }

    /// <summary>The text of the session box: NAS, account, logical target and route, then what is still running.</summary>
    internal static string SessionText(AppSession session, SessionContext context)
    {
        var active = session.Operations.Active.Count;
        var upgrade = session.UpgradeTracking.IsActive && session.UpgradeTracking.Current is { } tracker ? Strings.UpgState(tracker.Snapshot) : null;
        return Strings.HubSessionText(context, active, upgrade, session.Notices.Unseen);
    }

    private static ToolStripMenuItem MenuItem(string text, EventHandler handler)
    {
        var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
        item.Click += handler;
        return item;
    }

    private void ShowInfo(string title, string label, string text)
    {
        using var dialog = new InfoForm(title, label, text);
        dialog.ShowDialog(this);
    }

    private void ShowPreferences()
    {
        using var dialog = new AppPreferencesForm();
        if (dialog.ShowDialog(this) == DialogResult.OK && dialog.LanguageChanged)
        {
            MessageBox.Show(this, Strings.LanguageChanged, dialog.Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        UiFocus.Move(_list, FocusCause.ReturnAfterDialog);
    }

    /// <summary>
    /// Unsubscribes from the session's events when the hub closes and, at the latest, when it is disposed: the session outlives the hub, so a hub
    /// disposed without being closed would otherwise stay reachable from it. Unsubscribing twice is harmless.
    /// </summary>
    private void DetachFromSession()
    {
        _session.Expiry.Expired -= OnSessionExpired;
        _session.Operations.Settled -= OnOperationSettled;
        _session.Notices.Added -= OnNoticeAdded;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            DetachFromSession();
        }

        base.Dispose(disposing);
    }

    private void RefreshSessionBox()
    {
        if (!IsDisposed)
        {
            DialogUi.ReplaceText(_sessionBox, SessionText(_session, _context));
        }
    }

    /// <summary>A new history entry: the box says how many are new; it is rewritten keeping the reader's line, nothing takes the focus.</summary>
    private void OnNoticeAdded(object? sender, Notice notice) => QueueSessionBoxRefresh();

    /// <summary>Raised on the thread that settled the operation; the box is rewritten on the UI thread.</summary>
    private void OnOperationSettled(object? sender, TrackedOperation operation) => QueueSessionBoxRefresh();

    private void QueueSessionBoxRefresh()
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(RefreshSessionBox);
        }
        catch (InvalidOperationException)
        {
            // The hub is closing.
        }
    }

    private void FocusEntry(int index, FocusCause cause)
    {
        if (_list.Items.Count == 0)
        {
            return;
        }

        var item = _list.Items[Math.Clamp(index, 0, _list.Items.Count - 1)];
        item.Selected = true;
        item.Focused = true;
        item.EnsureVisible();
        UiFocus.Move(_list, cause); // the first focus of the hub, or back to the entry after its window closed
    }

    private void EndWith(DialogResult result, SessionEndReason reason)
    {
        _session.EndReason = reason;
        DialogResult = result;
        Close();
    }

    /// <summary>
    /// The user chose to install a downloaded update: the program exits as with "Zakończ", with the same questions about running work. When
    /// the user keeps the session instead, the update is dropped (<see cref="OnFormClosing"/>).
    /// </summary>
    private void ExitForUpdate()
    {
        _exitingForUpdate = true;
        EndWith(DialogResult.Cancel, SessionEndReason.Exit);
    }

    /// <summary>
    /// Exit, sign-out and change of profile end the session's operations: with operations still active the user is told what that
    /// does and may keep the session (the default). An expired session and the end of Windows close without asking.
    /// </summary>
    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_returningToSignIn || e.CloseReason is CloseReason.WindowsShutDown or CloseReason.TaskManagerClosing)
        {
            return;
        }

        // Copies of opened NAS files with changes the NAS may lack are not saved after the end; No keeps the session (and the saving).
        if (_session.OpenedFiles.Unsaved() is { Count: > 0 } unsaved
            && !ConfirmDialog.YesNo(this, Strings.OpenedExitTitle, Strings.OpenedExitQuestion(unsaved, _session.OpenedFiles.Store.Root)))
        {
            e.Cancel = true;
            _session.EndReason = SessionEndReason.Exit;
            return;
        }

        if (!_session.OperationsUi.ConfirmEndSession(this))
        {
            e.Cancel = true;
            _session.EndReason = SessionEndReason.Exit; // a later close with the window button is a plain exit
            KeepOpenWithoutUpdate();
            return;
        }

        // Ending the session stops following the DSM update (never the installation); No keeps the session.
        if (_session.UpgradeTracking.IsActive
            && !ConfirmDialog.YesNo(this, Strings.UpgTitle, Strings.UpgExitQuestion))
        {
            e.Cancel = true;
            _session.EndReason = SessionEndReason.Exit;
            KeepOpenWithoutUpdate();
        }
    }

    /// <summary>The program stays open after the user chose to install an update: the update is not installed, and the user is told.</summary>
    private void KeepOpenWithoutUpdate()
    {
        if (_exitingForUpdate)
        {
            _exitingForUpdate = false;
            AppUpdates.DropPending(this);
        }
    }

    /// <summary>Raised on the thread that read the answer; the hub reacts on the UI thread.</summary>
    private void OnSessionExpired(object? sender, DsmSessionEndedEventArgs e)
    {
        SessionUi.MarkEnded();
        if (IsDisposed || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(ReturnToSignIn);
        }
        catch (InvalidOperationException)
        {
            // The hub is closing anyway; Program sees Expiry.IsExpired and shows the notice.
        }
    }

    /// <summary>
    /// Once per session: closes every open module window (their timers and polling stop with them), then the hub, and goes back to the
    /// sign-in form, which shows a single explanation. Interrupted operations are not repeated.
    /// </summary>
    private void ReturnToSignIn()
    {
        // Shown and the expiry event can both queue this call; only the first one closes anything.
        if (IsDisposed || _returningToSignIn)
        {
            return;
        }

        _returningToSignIn = true;

        foreach (var form in Application.OpenForms.Cast<Form>().Reverse().ToList())
        {
            if (!ReferenceEquals(form, this) && !form.IsDisposed && form is not LoginForm)
            {
                form.Close();
            }
        }

        EndWith(DialogResult.Retry, SessionEndReason.Expired);
    }

    /// <summary>
    /// Opens the selected entry's window modally; when it closes, the focus returns explicitly to the same entry of the list and the session box
    /// says what is still running (operations go on after their window closes).
    /// </summary>
    private void OpenSelected()
    {
        if (_list.SelectedItems.Count == 0 || _list.SelectedItems[0].Tag is not HubItem item)
        {
            return;
        }

        var index = _list.SelectedIndices[0];
        using (var screen = CreateWindow(item.Entry, _session))
        {
            screen.ShowDialog(this);
        }

        if (!IsDisposed && !_returningToSignIn)
        {
            RefreshSessionBox();
            FocusEntry(index, FocusCause.ReturnAfterDialog);
        }
    }
}
