using System.Globalization;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Modeless list of NAS-side File Station tasks. Refreshes every 3 s while something is running;
/// "Wstrzymaj odświeżanie" lets screen reader users keep their place in the list.
/// </summary>
internal sealed class BackgroundTasksForm : Form
{
    private readonly FileStationService _service;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _stop;
    private readonly Button _clear;
    private readonly Button _pause;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };
    private readonly CancellationTokenSource _lifetime = new();
    private bool _paused;
    private bool _autoStopped;
    private bool _busy;
    private bool _hadRunning;

    public BackgroundTasksForm(FileStationService service)
    {
        _service = service;
        DialogUi.Setup(this, Strings.TasksTitle, new Size(820, 480), modal: false);

        var label = DialogUi.Caption(Strings.TasksListLabel);
        _list = DialogUi.Table(Strings.TasksListName, null, true,
            (Strings.ColKind, 190), (Strings.ColState, 100), (Strings.ColProgress, 80), (Strings.ColItems, 260), (Strings.ColStarted, 150));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _stop = DialogUi.Action(Strings.TaskStop, Strings.TaskStopName);
        _clear = DialogUi.Action(Strings.TaskClear, Strings.TaskClearName);
        var refresh = DialogUi.Action(Strings.ToolsRefresh, Strings.ToolsRefreshName);
        _pause = DialogUi.Action(Strings.TaskPause, Strings.TaskPauseName, Strings.DataPauseEffectButton); // pauses reading data from the NAS
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _stop.Click += (_, _) => _ = StopSelectedAsync();
        _clear.Click += (_, _) => _ = ClearFinishedAsync();
        refresh.Click += (_, _) =>
        {
            _autoStopped = false;
            _ = RefreshAsync(announce: true);
        };
        _pause.Click += (_, _) => TogglePause();
        close.Click += (_, _) => Close();
        _timer.Tick += (_, _) =>
        {
            if (!_paused && !_autoStopped && _hadRunning)
            {
                _ = RefreshAsync(announce: false);
            }
        };

        DialogUi.Stack(this, _list, label, _list, statusLabel, _status, DialogUi.ButtonRow(_stop, _clear, refresh, _pause, close));
        AcceptButton = refresh;
        CancelButton = close;
        ActiveControl = _list;
        Shown += async (_, _) =>
        {
            await RefreshAsync(announce: true);
            _timer.Start();
        };
        FormClosing += (_, _) =>
        {
            _timer.Stop();
            _lifetime.Cancel();
        };
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            _lifetime.Dispose();
        };
    }

    private void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.TaskResume : Strings.TaskPause;
        _pause.AccessibleName = _paused ? Strings.TaskResumeName : Strings.TaskPauseName;
        _status.Text = _paused ? Strings.TasksPaused : _status.Text;
        if (!_paused)
        {
            _ = RefreshAsync(announce: true);
        }
    }

    private async Task RefreshAsync(bool announce)
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        try
        {
            var tasks = await _service.ListBackgroundTasksAsync(_lifetime.Token);
            if (IsDisposed)
            {
                return;
            }

            Fill(tasks, explicitRefresh: announce);
            var running = tasks.Count(t => !t.Finished);
            var allDone = _hadRunning && running == 0;
            _hadRunning = running > 0;
            if (announce || allDone)
            {
                _status.Text = allDone ? Strings.TasksAllDone : Strings.TasksSummary(running, tasks.Count);
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            if (!IsDisposed)
            {
                _autoStopped = true;
                _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex)) + " " + Strings.TasksAutoStopped;
            }
        }
        catch (Exception)
        {
            // Closed while refreshing.
        }
        finally
        {
            _busy = false;
        }
    }

    /// <summary>
    /// Updates the rows in place by task id: the row objects, selection, focus and order stay; a task that ended elsewhere disappears
    /// and the focus goes to its neighbour; nothing is selected for the user.
    /// </summary>
    private void Fill(IReadOnlyList<BackgroundTaskInfo> tasks, bool explicitRefresh = false)
    {
        var rows = tasks.Select(task => new GridRow(
            task.TaskId,
            [
                Strings.TaskKind(task.Kind),
                task.Finished ? Strings.TaskFinished : Strings.TaskRunning,
                task.Finished ? "100%" : task.Progress is { } p ? string.Create(CultureInfo.CurrentCulture, $"{Math.Round(p * 100):0}%") : string.Empty,
                task.ProcessingPath ?? task.Path ?? string.Empty,
                task.Created is { } c ? c.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : string.Empty,
            ],
            task)).ToList();
        ListSync.Apply(_list, rows, reorder: explicitRefresh);
        if (explicitRefresh)
        {
            ListSync.FocusInitial(_list);
        }
    }

    private async Task StopSelectedAsync()
    {
        var running = _list.SelectedItems.Cast<ListViewItem>().Select(i => (BackgroundTaskInfo)i.Tag!).Where(t => !t.Finished).ToList();
        if (running.Count == 0)
        {
            _status.Text = Strings.TaskNoneSelected;
            return;
        }

        if (!DialogUi.ConfirmDestructive(this, Strings.TaskStopConfirm(running.Count), Text))
        {
            return;
        }

        try
        {
            foreach (var task in running)
            {
                await _service.StopBackgroundTaskAsync(task, _lifetime.Token);
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            return;
        }
        catch (Exception)
        {
            return;
        }

        await RefreshAsync(announce: false);
        if (!IsDisposed)
        {
            _status.Text = Strings.TaskStopped(running.Count);
        }
    }

    private async Task ClearFinishedAsync()
    {
        var finished = ListSync.DataItems(_list).Select(i => i.Tag).OfType<BackgroundTaskInfo>().Where(t => t.Finished).Select(t => t.TaskId).ToList();
        if (finished.Count == 0)
        {
            return;
        }

        try
        {
            await _service.ClearFinishedBackgroundTasksAsync(finished, _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            return;
        }
        catch (Exception)
        {
            return;
        }

        await RefreshAsync(announce: true);
    }
}
