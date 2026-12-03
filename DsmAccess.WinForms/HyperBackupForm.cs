using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Hyper Backup: tasks with live progress, back up now, cancel, versions, log and restore. Polls every 3 s only while
/// a task is running (and only while automatic refresh is not paused). The app does not create, edit or delete tasks.
/// </summary>
internal sealed class HyperBackupForm : ModuleFormBase
{
    private readonly HyperBackupService _service;
    private readonly ModuleAction _backUp;
    private readonly ModuleAction _cancel;
    private readonly ModuleAction _versions;
    private readonly ModuleAction _log;
    private IReadOnlyList<HyperBackupTask> _tasks = [];
    private int _generation;

    public HyperBackupForm(AppSession session)
        : base(
            session, Strings.HbTitle, new Size(1240, 620), 3, Strings.HbLoading, Strings.ApSearchLabel(Strings.HbSearchWhat), Strings.HbSearchName,
            Strings.HbListLabel, Strings.HbListName, Strings.HbListDescription, false,
            (Strings.HbColName, 200), (Strings.HbColDestination, 160), (Strings.HbColTarget, 150), (Strings.HbColState, 150), (Strings.HbColProgress, 200),
            (Strings.HbColEncryption, 100), (Strings.HbColLastRun, 320))
    {
        _service = new HyperBackupService(session.Transport);

        _backUp = new ModuleAction(Strings.HbBackUp, Strings.HbBackUpName, BackUpAsync);
        _cancel = new ModuleAction(Strings.HbCancel, Strings.HbCancelName, CancelAsync);
        _versions = new ModuleAction(Strings.HbVersions, Strings.HbVersionsName, OpenVersions, shortcut: "Enter");
        _log = new ModuleAction(Strings.HbLog, Strings.HbLogName, OpenLog);
        List.ItemActivate += async (_, _) => await _versions.InvokeAsync();

        // The four actions are primary; the Actions menu and the context menu list the same four.
        Compose([_backUp, _cancel, _versions, _log], []);
    }

    /// <summary>Polling runs only while at least one task is running.</summary>
    protected override bool PollWanted => _tasks.Any(t => t.IsRunning);

    private HyperBackupTask? Selected() => List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag as HyperBackupTask : null;

    protected override void UpdateActionStates()
    {
        var task = Selected();
        var count = List.SelectedItems.Count;
        Gate(_backUp, task is { CanBackUp: true } && !Busy, count, true, Strings.HbReasonCannotBackUp);
        Gate(_cancel, task is { CanCancel: true } && !Busy, count, true, Strings.HbReasonCannotCancel);
        _versions.Set(task is not null, Strings.ApReasonSelectOne);
        _log.Set(task is not null, Strings.ApReasonSelectOne);
    }

    protected override void OnSearchChanged()
    {
        Populate(reorder: true);
        SetStatus(Summary());
    }

    protected override async Task RefreshAsync(bool manual)
    {
        var generation = ++_generation;
        // The previous read is passed so a task whose live read fails now shows its earlier state as stale.
        var list = await TryLoadAsync(token => _service.ReadTasksAsync(_tasks, token));
        if (list is null || generation != _generation || IsDisposed)
        {
            return;
        }

        _tasks = list.Tasks;
        var ended = await FollowRunsAsync(list);
        if (ended is null || generation != _generation || IsDisposed)
        {
            return;
        }

        Populate(reorder: manual);
        if (manual)
        {
            FocusAfterManualLoad();
        }

        if (ended.Count > 0)
        {
            // How each observed run ended, with its evidence; never "finished" alone. The text stays in the list column too. Every
            // run is its own announcement in its category and its own entry of the session's history, so several runs that ended in one refresh
            // never replace each other; the status box lists them all.
            var texts = ended.Select(Strings.HbRunResult).ToList();
            SetStatus(string.Join(" ", texts) + " " + Summary());
            for (var i = 0; i < ended.Count; i++)
            {
                var kind = KindOf(ended[i].Outcome);
                Record(kind, texts[i], key: $"hb:{ended[i].TaskId}:{ended[i].EndSeen.UtcTicks}");
                Announcer.Say(StatusBox, kind, texts[i]);
            }

            CompletionSound.Play(ended.Any(r => r.Outcome != HyperBackupRunOutcome.Succeeded) ? NoticeKind.Warning : NoticeKind.BackgroundCompletion);
        }
        else
        {
            SetStatus(Summary(), manual ? NoticeKind.Result : null);
        }
    }

    /// <summary>
    /// Feeds this read to the session's run tracker: a run seen for the first time gets its baseline evidence (versions and log
    /// counters), an ended run is judged from the evidence read now. Returns the texts of the ended runs, or null when the session ended or the
    /// window closed meanwhile (nothing is judged then).
    /// </summary>
    private async Task<List<HyperBackupRunResult>?> FollowRunsAsync(HyperBackupTaskList list)
    {
        var runs = Session.HyperBackupRuns;
        var transitions = runs.Observe(list.Tasks, DateTimeOffset.Now);
        var ended = new List<HyperBackupRunResult>();
        try
        {
            foreach (var task in transitions.Started)
            {
                runs.SetBaseline(task.TaskId, await TryReadEvidenceAsync(task.TaskId));
            }

            foreach (var (task, watch) in transitions.Ended)
            {
                var after = await TryReadEvidenceAsync(task.TaskId);
                ended.Add(runs.Complete(task, watch, after, DateTimeOffset.Now));
            }
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex) || ex is DsmException { Kind: DsmErrorKind.SessionExpired })
        {
            return null;
        }

        return ended;
    }

    /// <summary>The category of a judged run: only a success is a completion; a failure a failure; a cancel or an unknown result a warning.</summary>
    internal static NoticeKind KindOf(HyperBackupRunOutcome outcome) => outcome switch
    {
        HyperBackupRunOutcome.Succeeded => NoticeKind.BackgroundCompletion,
        HyperBackupRunOutcome.Failed => NoticeKind.Failure,
        _ => NoticeKind.Warning,
    };

    /// <summary>The evidence of a task, or null when it cannot be read; a session end and a cancellation propagate.</summary>
    private async Task<HyperBackupRunEvidence?> TryReadEvidenceAsync(long taskId)
    {
        try
        {
            return await _service.ReadRunEvidenceAsync(taskId, Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && ex is not DsmException { Kind: DsmErrorKind.SessionExpired })
        {
            return null;
        }
    }

    /// <summary>Counts, the tasks whose current state was not read (stale), and the filter's effect.</summary>
    private string Summary()
    {
        var summary = _tasks.Count == 0 ? Strings.HbNoTasks : Strings.HbSummary(_tasks.Count, _tasks.Count(t => t.IsRunning));
        var unavailable = _tasks.Where(t => t.LiveUnavailable).ToList();
        if (unavailable.Count > 0)
        {
            summary += Strings.HbUnavailableSummary(unavailable, Err(unavailable[0].LiveFailure!));
        }

        return summary + Strings.ApFilterScope(Search.Text.Trim(), ListSync.RowCount(List), _tasks.Count);
    }

    private void Populate(bool reorder)
    {
        var query = Search.Text.Trim();
        var runs = Session.HyperBackupRuns;
        var rows = _tasks
            .Where(t => Matches(t.Name, query) || Matches(Strings.HbDestination(t), query) || Matches(Strings.HbStatus(t.EffectiveStatus), query))
            .Select(t => new GridRow(
                t.TaskId.ToString(),
                [
                    t.Name, Strings.HbDestination(t), Formatters.OrDash(t.TargetId), Strings.HbStateCell(t), Strings.HbProgressCell(t),
                    Strings.HbEncryption(t.IsEncrypted),
                    Strings.HbLastRunCell(runs.LastResult(t.TaskId), runs.IsWatching(t.TaskId), runs.WatchedSince(t.TaskId)),
                ],
                t)).ToList();
        ListSync.Apply(List, rows, reorder);
        UpdateButtons();
    }

    private async Task BackUpAsync()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.BackUpAsync(task.TaskId, Token);
                return Strings.HbBackUpStarted(task.Name);
            },
            ex => Strings.HbFailedWhile(Strings.HbActionStart, Err(ex)));
    }

    private async Task CancelAsync()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        // The default and Esc buttons of the dialog are the safe "keep running" choice.
        if (!ConfirmDestructive(Strings.HbCancelTitle, Strings.HbCancelMessage(task.Name), Strings.HbCancelAction))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.CancelAsync(task, Token);
                return Strings.HbCancelRequested(task.Name);
            },
            ex => Strings.HbFailedWhile(Strings.HbActionCancel, Err(ex)));
    }

    private void OpenVersions()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        using var dialog = new HyperBackupVersionsForm(Session, _service, task);
        dialog.ShowDialog(this);
    }

    private void OpenLog()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        using var dialog = new HyperBackupLogForm(_service, task);
        dialog.ShowDialog(this);
    }
}

/// <summary>Versions of one task (tab "Wersje") and its destination / latest run statistics (tab "Miejsce docelowe").</summary>
internal sealed class HyperBackupVersionsForm : Form
{
    private readonly AppSession _session;
    private readonly HyperBackupService _service;
    private readonly HyperBackupTask _task;
    private readonly ListView _list;
    private readonly TextBox _destination;
    private readonly TextBox _status;
    private readonly Button _browse;
    private readonly TabControl _tabs = new();
    private readonly CancellationTokenSource _lifetime = new();

    public HyperBackupVersionsForm(AppSession session, HyperBackupService service, HyperBackupTask task)
    {
        _session = session;
        _service = service;
        _task = task;
        DialogUi.Setup(this, Strings.HbVersionsTitle(task.Name), new Size(820, 560));

        _list = DialogUi.Table(
            Strings.HbVersionListName, null, false,
            (Strings.HbColCompleted, 200), (Strings.HbColState, 130), (Strings.HbColDuration, 140), (Strings.HbColLock, 120));
        ColumnSorter.SetNumeric(_list, 0, i => (i.Tag as HyperBackupVersion)?.Completed?.ToUnixTimeSeconds());
        var listLabel = DialogUi.Caption(Strings.HbVersionListLabel);
        var listPage = new TabPage(Strings.HbTabVersions) { AccessibleName = Strings.HbTabVersions, UseVisualStyleBackColor = true };
        var listLayout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Padding = new Padding(8) };
        listLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        listLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        listLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        listLabel.TabIndex = 0;
        _list.TabIndex = 1;
        listLayout.Controls.Add(listLabel, 0, 0);
        listLayout.Controls.Add(_list, 0, 1);
        listPage.Controls.Add(listLayout);

        _destination = DialogUi.ReadOnlyText(Strings.HbDestinationName, true, 300);
        var destLabel = DialogUi.Caption(Strings.HbDestinationLabel);
        var destPage = new TabPage(Strings.HbTabDestination) { AccessibleName = Strings.HbTabDestination, UseVisualStyleBackColor = true };
        var destLayout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill, Padding = new Padding(8) };
        destLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        destLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        destLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        destLabel.TabIndex = 0;
        _destination.TabIndex = 1;
        destLayout.Controls.Add(destLabel, 0, 0);
        destLayout.Controls.Add(_destination, 0, 1);
        destPage.Controls.Add(destLayout);

        _tabs.AccessibleName = Strings.HbTabsName;
        _tabs.Dock = DockStyle.Fill;
        _tabs.TabStop = true;
        _tabs.TabPages.Add(listPage);
        _tabs.TabPages.Add(destPage);

        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _browse = DialogUi.Action(Strings.HbBrowse, Strings.HbBrowseName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _browse.Click += (_, _) => Browse();
        close.Click += (_, _) => Close();
        _list.ItemActivate += (_, _) => Browse();
        _list.SelectedIndexChanged += (_, _) => _browse.Enabled = _list.SelectedItems.Count == 1;
        _list.ContextMenuStrip = new ListContextMenu();
        var browseItem = new ToolStripMenuItem(Strings.HbBrowse) { AccessibleName = Strings.Plain(Strings.HbBrowse) };
        browseItem.Click += (_, _) => Browse();
        _list.ContextMenuStrip.Items.Add(browseItem);
        _list.ContextMenuStrip.Opening += (_, _) => browseItem.Enabled = _browse.Enabled;
        _browse.Enabled = false;

        DialogUi.Stack(this, _tabs, _tabs, statusLabel, _status, DialogUi.ButtonRow(_browse, close));
        AcceptButton = _browse;
        CancelButton = close;
        ActiveControl = _tabs;
        Shown += async (_, _) => await LoadAsync();
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private async Task LoadAsync()
    {
        _status.Text = Strings.HbVersionsLoading;
        try
        {
            var target = await _service.GetTargetAsync(_task.TaskId, _lifetime.Token);
            var versions = await _service.ListVersionsAsync(_task.TaskId, _lifetime.Token);
            HyperBackupStatistics? stats = null;
            if (target.SupportsStatistics)
            {
                try
                {
                    stats = await _service.GetStatisticsAsync(_task.TaskId, _lifetime.Token);
                }
                catch (Exception ex) when (!DsmException.IsCancellation(ex))
                {
                    // Statistics are optional.
                }
            }

            if (IsDisposed)
            {
                return;
            }

            var rows = versions.OrderByDescending(v => v.Completed ?? DateTimeOffset.MinValue).Select(v => new GridRow(
                v.VersionId,
                [
                    v.Completed is { } c ? Formatters.DateShort(c.LocalDateTime) : Formatters.Dash,
                    Strings.HbVersionStatus(v.Status),
                    v.Duration is { } d ? Formatters.Duration(d.TotalSeconds) : Formatters.Dash,
                    Strings.HbLock(v.IsLocked),
                ],
                v)).ToList();
            ListSync.Apply(_list, rows, reorder: true);
            _destination.Text = Strings.HbDestinationText(_task, target, stats);
            _status.Text = versions.Count == 0 ? Strings.HbNoVersions : Strings.HbVersionsSummary(versions.Count);
            ListSync.Focus(_list);
            UiFocus.Initial(this, _list, placedAt: _tabs); // the user opened this dialog; not if they moved the focus meanwhile
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (Exception)
        {
            // The window was closed while loading.
        }
    }

    private void Browse()
    {
        if (_list.SelectedItems.Count != 1 || _list.SelectedItems[0].Tag is not HyperBackupVersion version)
        {
            return;
        }

        using var dialog = new HyperBackupRestoreForm(_session, _service, _task, version);
        dialog.ShowDialog(this);
    }
}

/// <summary>The task log (first 200 entries, newest first).</summary>
internal sealed class HyperBackupLogForm : Form
{
    private readonly HyperBackupService _service;
    private readonly HyperBackupTask _task;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly CancellationTokenSource _lifetime = new();

    public HyperBackupLogForm(HyperBackupService service, HyperBackupTask task)
    {
        _service = service;
        _task = task;
        DialogUi.Setup(this, Strings.HbLogTitle(task.Name), new Size(860, 560));

        var listLabel = DialogUi.Caption(Strings.HbLogListLabel);
        _list = DialogUi.Table(
            Strings.HbLogListName, null, false,
            (Strings.HbColTime, 190), (Strings.HbColLevel, 110), (Strings.HbColEvent, 400), (Strings.HbColUser, 110));
        ColumnSorter.SetNumeric(_list, 0, i => (i.Tag as HyperBackupLogEntry)?.ParsedTime?.Ticks);
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        close.Click += (_, _) => Close();

        DialogUi.Stack(this, _list, listLabel, _list, statusLabel, _status, DialogUi.ButtonRow(close));
        AcceptButton = close;
        CancelButton = close;
        ActiveControl = _list;
        Shown += async (_, _) => await LoadAsync();
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private async Task LoadAsync()
    {
        _status.Text = Strings.HbLogLoading;
        try
        {
            var page = await _service.GetLogAsync(_task.TaskId, 0, HyperBackupService.LogPageSize, _lifetime.Token);
            if (IsDisposed)
            {
                return;
            }

            var rows = page.Entries.OrderByDescending(e => e.Time, StringComparer.Ordinal).Select((e, i) => new GridRow(
                i.ToString(),
                [
                    e.ParsedTime is { } t ? Formatters.Date(t) : e.Time,
                    Strings.HbLogLevel(e.Level),
                    e.Event,
                    e.User ?? Formatters.Dash,
                ],
                e)).ToList();
            ListSync.Apply(_list, rows, reorder: true);
            _status.Text = page.Entries.Count == 0 ? Strings.HbNoLog : Strings.HbLogSummary(page.Total, page.ErrorCount, page.WarningCount);
            ListSync.Focus(_list);
            UiFocus.Initial(this, _list, placedAt: _list); // the user opened this dialog; not if they moved the focus meanwhile
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (Exception)
        {
            // The window was closed while loading.
        }
    }
}
