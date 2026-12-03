using DsmAccess.Core.DownloadStation;

namespace DsmAccess.WinForms;

/// <summary>Download Station: list, add from URL / magnet / .torrent, pause, resume, remove. Refreshes every 5 s.</summary>
internal sealed class DownloadStationForm : ModuleFormBase
{
    private readonly DownloadStationService _service;
    private readonly ModuleAction _add;
    private readonly ModuleAction _addTorrent;
    private readonly ModuleAction _pause;
    private readonly ModuleAction _resume;
    private readonly ModuleAction _delete;
    private IReadOnlyList<DownloadTask> _tasks = [];
    private Core.Common.ListReading<DownloadTask>? _reading;
    private DownloadStatistic? _statistic;
    private int _generation;

    public DownloadStationForm(AppSession session)
        : base(
            session, Strings.DsTitle, new Size(1080, 640), 5, Strings.DsLoading, Strings.ApSearchLabel(Strings.DsSearchWhat), Strings.DsSearchName,
            Strings.DsListLabel, Strings.DsListName, Strings.DsListDescription, true,
            (Strings.DsColName, 260), (Strings.DsColState, 110), (Strings.DsColProgress, 80), (Strings.DsColSize, 150), (Strings.DsColDownRate, 130),
            (Strings.DsColUpRate, 130), (Strings.DsColDestination, 160))
    {
        _service = new DownloadStationService(session.Transport);
        ColumnSorter.SetNumeric(List, 2, i => (i.Tag as DownloadTask)?.Progress ?? -1);
        ColumnSorter.SetNumeric(List, 3, i => (i.Tag as DownloadTask)?.Size);
        ColumnSorter.SetNumeric(List, 4, i => (i.Tag as DownloadTask)?.DownloadSpeed);
        ColumnSorter.SetNumeric(List, 5, i => (i.Tag as DownloadTask)?.UploadSpeed);

        _add = new ModuleAction(Strings.DsAdd, Strings.DsAddName, AddAsync, null, ActionScope.Window, "Ctrl+Shift+N");
        _addTorrent = new ModuleAction(Strings.DsAddTorrent, Strings.DsAddTorrentName, AddTorrentAsync, null, ActionScope.Window);
        _pause = new ModuleAction(Strings.DsPause, Strings.DsPauseName, () => PauseResumeAsync(pause: true), Strings.DsPauseDescription);
        _resume = new ModuleAction(Strings.DsResume, Strings.DsResumeName, () => PauseResumeAsync(pause: false), Strings.DsResumeDescription);
        _delete = new ModuleAction(Strings.DsDelete, Strings.DsDeleteName, DeleteAsync, shortcut: "Delete");
        List.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = true;
                await _delete.InvokeAsync();
            }
        };
        KeyDown += async (_, e) =>
        {
            if (e is { Control: true, Shift: true, KeyCode: Keys.N })
            {
                e.Handled = true;
                await _add.InvokeAsync();
            }
        };

        // Four primary actions; adding a .torrent file is in the Actions menu and the context menu.
        Compose([_add, _pause, _resume, _delete], [_addTorrent]);
    }

    private IReadOnlyList<DownloadTask> Selected() =>
        List.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<DownloadTask>().ToList();

    protected override void UpdateActionStates()
    {
        var selected = Selected();
        Gate(_add, !Busy, 1, false, Strings.ApReasonBusy);
        Gate(_addTorrent, !Busy, 1, false, Strings.ApReasonBusy);
        Gate(_pause, !Busy && selected.Any(t => t.CanPause), selected.Count, false, Strings.DsReasonNothingToPause);
        Gate(_resume, !Busy && selected.Any(t => t.CanResume), selected.Count, false, Strings.DsReasonNothingToResume);
        Gate(_delete, !Busy && selected.Count > 0, selected.Count, false, Strings.ApReasonSelectAny);
    }

    protected override void OnSearchChanged()
    {
        Populate(reorder: true);
        SetStatus(Summary());
    }

    protected override async Task RefreshAsync(bool manual)
    {
        var generation = ++_generation;
        var reading = await TryLoadAsync(token => _service.ReadListAsync(token));
        if (reading is null || generation != _generation || IsDisposed)
        {
            return;
        }

        _reading = reading;
        _tasks = reading.Items;
        try
        {
            _statistic = await _service.GetStatisticAsync(Token);
        }
        catch (Exception ex) when (Core.Networking.DsmException.IsCancellation(ex) || IsDisposed)
        {
            return;
        }
        catch (Core.Networking.DsmException ex)
        {
            SetStatus(Strings.CtLoadFailed(Err(ex)));
            return;
        }

        Populate(reorder: manual);
        if (manual)
        {
            FocusAfterManualLoad();
        }

        SetStatus(Summary(), manual ? NoticeKind.Result : null);
    }

    /// <summary>Counts, what the list may not show, the filter's effect, then the global speeds (unknown stays unknown).</summary>
    private string Summary()
    {
        var summary = _tasks.Count == 0 ? Strings.DsNoDownloads : Strings.DsSummary(_tasks.Count, _tasks.Count(t => t.CanPause));
        if (_reading is { } r)
        {
            summary += Strings.ApCompleteness(r.Completeness, r.Items.Count, r.ReportedTotal, DownloadStationService.MaxListedTasks);
        }

        summary += Strings.ApFilterScope(Search.Text.Trim(), ListSync.RowCount(List), _tasks.Count);
        return _statistic is { } s ? summary + " " + Strings.DsSpeeds(Strings.DsRate(s.DownloadSpeed), Strings.DsRate(s.UploadSpeed)) : summary;
    }

    private void Populate(bool reorder)
    {
        var query = Search.Text.Trim();
        var rows = _tasks
            .Where(t => Matches(DisplayName(t), query) || Matches(Strings.DsStatus(t.Status), query) || Matches(t.Destination, query))
            .Select(t => new GridRow(
                t.Id,
                [
                    DisplayName(t),
                    Strings.DsStatus(t.Status),
                    t.Progress is { } p ? Formatters.Percent((long)Math.Floor(p * 100)) : Formatters.Dash,
                    Strings.DsSize(t),
                    Strings.DsRate(t.DownloadSpeed),
                    Strings.DsRate(t.UploadSpeed),
                    Formatters.OrDash(t.Destination),
                ],
                t)).ToList();
        ListSync.Apply(List, rows, reorder);
        UpdateButtons();
    }

    private static string DisplayName(DownloadTask t) => string.IsNullOrWhiteSpace(t.Title) ? Strings.ApUnnamed : t.Title;

    /// <summary>
    /// The "add a download" form. It stays open while the request runs, so a refusal or a lost answer leaves the address and the destination in the
    /// window. <paramref name="send"/> makes the request from the typed values.
    /// </summary>
    private FieldsDialog NewDialog(string title, bool withAddress, Func<IReadOnlyDictionary<string, object>, CancellationToken, Task> send) =>
        new(
            title,
            [
                .. withAddress
                    ? new DialogField[] { new TextField("uri", Strings.DsAddressLabel, Strings.DsAddressName, string.Empty, Description: Strings.DsAddressHint) }
                    : [],
                new TextField("destination", Strings.DsDestinationLabel, Strings.DsDestinationName, string.Empty, Description: Strings.DsDestinationHint),
            ],
            Strings.DsAddOk,
            Strings.DsAddOkName,
            v => FieldCheck.When(withAddress && ((string)v["uri"]).Trim().Length == 0 ? Strings.DsNeedAddress : null, "uri"),
            commit: Commit(send, focus: _ => withAddress ? "uri" : "destination"));

    private async Task AddAsync()
    {
        if (Busy)
        {
            return;
        }

        using var dialog = NewDialog(
            Strings.DsAddTitle, withAddress: true,
            (v, token) =>
            {
                var destination = ((string)v["destination"]).Trim();
                return _service.CreateAsync(((string)v["uri"]).Trim(), destination.Length == 0 ? null : destination, token);
            });
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        await AfterSavedAsync(Strings.DsAdded);
    }

    private async Task AddTorrentAsync()
    {
        if (Busy)
        {
            return;
        }

        using var open = new OpenFileDialog { Title = Strings.DsTorrentTitle, Filter = Strings.DsTorrentFilter, CheckFileExists = true };
        if (open.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var path = open.FileName;
        using var dialog = NewDialog(
            Strings.DsAddTorrentName, withAddress: false,
            (v, token) =>
            {
                var destination = ((string)v["destination"]).Trim();
                return _service.CreateFromTorrentAsync(path, destination.Length == 0 ? null : destination, null, token);
            });
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        await AfterSavedAsync(Strings.DsTorrentAdded(Path.GetFileName(path)));
    }

    private async Task PauseResumeAsync(bool pause)
    {
        var selected = Selected();
        var targets = selected.Where(t => pause ? t.CanPause : t.CanResume).Select(t => t.Id).ToList();
        if (targets.Count == 0)
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        // A selection may hold rows the action does not apply to; they are not sent and the result says how many (never silently a subset).
        var skipped = Strings.ApSkippedOfSelection(selected.Count - targets.Count);
        await RunAsync(
            async () =>
            {
                if (pause)
                {
                    await _service.PauseAsync(targets, Token);
                    return Strings.DsPaused(targets.Count) + skipped;
                }

                await _service.ResumeAsync(targets, Token);
                return Strings.DsResumed(targets.Count) + skipped;
            });
    }

    private async Task DeleteAsync()
    {
        var ids = Selected().Select(t => t.Id).ToList();
        if (ids.Count == 0)
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        // Destructive: Enter is bound to Cancel, so a stray key press can never remove anything.
        var choice = ConfirmDialog.Ask(
            this, Strings.DsDeleteTitle, Strings.DsDeleteMessage(ids.Count), [Strings.DsDeleteAction, Strings.DsDeleteForceAction], destructive: true);
        if (choice < 0)
        {
            return;
        }

        List.SelectedItems.Clear();
        await RunAsync(
            async () =>
            {
                await _service.DeleteAsync(ids, forceComplete: choice == 1, Token);
                return Strings.DsRemoved(ids.Count);
            });
    }
}
