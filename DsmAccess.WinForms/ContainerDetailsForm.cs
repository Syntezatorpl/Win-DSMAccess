using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// "Szczegóły kontenera": information, statistics, the container's own log and its processes.
/// The visible live tab refreshes every 5 s in place; "Wstrzymaj odświeżanie" freezes it so a screen reader keeps its place.
/// </summary>
internal sealed class ContainerDetailsForm : Form
{
    private readonly ContainerService _service;
    private readonly ContainerItem _container;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = ContainerPanel.RefreshSeconds * 1000 };
    private readonly TabControl _tabs = new();
    private readonly ListView _info;
    private readonly ListView _stats;
    private readonly ListView _log;
    private readonly TextBox _message;
    private readonly ListView _processes;
    private readonly TextBox _status;
    private readonly Button _refresh;
    private readonly Button _toggle;
    private bool _autoRefresh = true;
    private bool _loading;

    public ContainerDetailsForm(AppSession session, ContainerItem container)
    {
        _service = new ContainerService(session.Transport);
        _container = container;
        DialogUi.Setup(this, Strings.CtDetailsTitle(container.Name), new Size(820, 600));
        KeyPreview = true;

        _tabs.AccessibleName = Strings.CtDetailsTabs;
        _tabs.Dock = DockStyle.Fill;
        _tabs.TabStop = true;

        _info = DialogUi.Table(Strings.CtDetInfo, null, false, (Strings.CtColProperty, 260), (Strings.CtColValue, 480));
        _stats = DialogUi.Table(Strings.CtDetStats, null, false, (Strings.CtColProperty, 260), (Strings.CtColValue, 480));
        _log = DialogUi.Table(Strings.CtDetLog, null, false, (Strings.CtColTime, 190), (Strings.CtColStream, 80), (Strings.CtColMessage, 460));
        _message = DialogUi.ReadOnlyText(Strings.CtSelectedMessageName, true, 90);
        _message.Height = 90;
        _message.Dock = DockStyle.Fill;
        _processes = DialogUi.Table(Strings.CtDetProcesses, null, false, (Strings.CtColPid, 90), (Strings.CtColCpu, 100), (Strings.CtColMemory, 110), (Strings.CtColCommand, 420));

        AddPage(Strings.CtDetInfo, DialogUi.Caption(Strings.CtDetInfo + ":"), _info);
        AddPage(Strings.CtDetStats, DialogUi.Caption(Strings.CtDetStats + ":"), _stats);
        AddPage(Strings.CtDetLog, DialogUi.Caption(Strings.CtDetLog + ":"), _log, DialogUi.Caption(Strings.CtSelectedMessageLabel), _message);
        AddPage(Strings.CtDetProcesses, DialogUi.Caption(Strings.CtDetProcesses + ":"), _processes);

        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _toggle = DialogUi.Action(Strings.CtPause, Strings.CtPauseName, Strings.DataPauseEffectButton);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _refresh.Click += async (_, _) => await LoadTabAsync(_tabs.SelectedIndex, manual: true);
        _toggle.Click += (_, _) => SetAutoRefresh(!_autoRefresh);
        close.Click += (_, _) => Close();
        _tabs.SelectedIndexChanged += async (_, _) => await LoadTabAsync(_tabs.SelectedIndex, manual: true);
        _log.SelectedIndexChanged += (_, _) => ShowSelectedMessage();
        _timer.Tick += async (_, _) =>
        {
            if (_autoRefresh && !_loading && _tabs.SelectedIndex > 0)
            {
                await LoadTabAsync(_tabs.SelectedIndex, manual: false);
            }
        };

        DialogUi.Stack(this, _tabs, _tabs, statusLabel, _status, DialogUi.ButtonRow(_refresh, _toggle, close));
        AcceptButton = close;
        CancelButton = close;
        ActiveControl = _tabs;

        FillInfo();
        Shown += async (_, _) =>
        {
            _timer.Start();
            await LoadTabAsync(1, manual: true, quiet: true);
            await LoadTabAsync(2, manual: true, quiet: true);
            await LoadTabAsync(3, manual: true, quiet: true);
            SetStatusText(string.Empty);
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

    private void AddPage(string title, params Control[] ordered)
    {
        var page = new TabPage(title) { AccessibleName = title, UseVisualStyleBackColor = true };
        var layout = new TableLayoutPanel { ColumnCount = 1, Dock = DockStyle.Fill, Padding = new Padding(6), RowCount = ordered.Length };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        var fill = ordered.OfType<ListView>().First();
        for (var i = 0; i < ordered.Length; i++)
        {
            layout.RowStyles.Add(ordered[i] == fill ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        page.Controls.Add(layout);
        _tabs.TabPages.Add(page);
    }

    private void SetStatusText(string text)
    {
        if (_status.Text != text)
        {
            _status.Text = text;
        }
    }

    private void SetAutoRefresh(bool on)
    {
        _autoRefresh = on;
        _toggle.Text = on ? Strings.CtPause : Strings.CtResume;
        _toggle.AccessibleName = on ? Strings.CtPauseName : Strings.CtResumeName;
        SetStatusText(on ? Strings.CtAutoOn : Strings.CtAutoOff);
    }

    private void FillInfo()
    {
        var c = _container;
        var rows = new List<GridRow>
        {
            new("name", [Strings.CtFieldName, c.Name]),
            new("status", [Strings.CtFieldStatus, c.IsRunning ? Strings.CtRunning : Strings.CtStopped]),
            new("image", [Strings.CtColImage, Formatters.OrDash(c.Image)]),
            new("auto", [Strings.CtFieldAutoRestart, c.AutoRestart ? Strings.CtYes : Strings.CtNo]),
        };
        if (c.CpuPercent is not null)
        {
            rows.Add(new("cpu", [Strings.CtColCpu, Formatters.Percent(c.CpuPercent, 1)]));
        }

        if (c.MemoryBytes is not null)
        {
            rows.Add(new("memory", [Strings.CtColMemory, Formatters.BinaryBytes(c.MemoryBytes)]));
        }

        if (c.UptimeSeconds is { } uptime)
        {
            rows.Add(new("uptime", [Strings.CtFieldUptime, Formatters.Uptime(uptime)]));
        }
        else if (c.StartedAt is { } started)
        {
            rows.Add(new("started", [Strings.CtFieldStarted, FormatStarted(started)]));
        }

        ListSync.Apply(_info, rows, reorder: true);
    }

    private static string FormatStarted(string started)
    {
        if (long.TryParse(started, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var epoch))
        {
            return Formatters.Date(DateTimeOffset.FromUnixTimeSeconds(epoch).LocalDateTime);
        }

        return DateTimeOffset.TryParse(started, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var parsed)
            ? Formatters.Date(parsed.LocalDateTime)
            : started;
    }

    private async Task LoadTabAsync(int index, bool manual, bool quiet = false)
    {
        if (index < 1 || _loading || IsDisposed)
        {
            return;
        }

        _loading = true;
        try
        {
            switch (index)
            {
                case 1:
                    await LoadStatsAsync(manual);
                    break;
                case 2:
                    await LoadLogAsync(manual);
                    break;
                default:
                    await LoadProcessesAsync(manual);
                    break;
            }

            if (manual && !quiet)
            {
                SetStatusText(Strings.CtDetailsRefreshed(_tabs.TabPages[index].Text));
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            SetStatusText(Strings.CtLoadFailed(FileStationForm.ErrorText(ex)));
        }
        catch (Exception)
        {
            // Closed while loading.
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task LoadStatsAsync(bool manual)
    {
        var stats = await _service.GetStatsAsync(_container.Id, _lifetime.Token);
        var rows = new List<GridRow>();
        if (stats is null)
        {
            SetStatusText(Strings.CtStatsUnavailable);
        }
        else
        {
            rows.Add(new("cpu", [Strings.CtColCpu, stats.CpuPercent is { } cpu ? Formatters.Percent(cpu, 1) : Strings.CtNotMeasurable]));
            rows.Add(new("memory", [Strings.CtColMemory, Formatters.BinaryBytes(stats.MemoryUsage)]));
            if (stats.MemoryPercent is { } share)
            {
                rows.Add(new("share", [Strings.CtFieldMemoryShare, Formatters.Percent(share, 1)]));
            }

            if (stats.MemoryLimit > 0)
            {
                rows.Add(new("limit", [Strings.CtFieldMemoryLimit, Formatters.BinaryBytes(stats.MemoryLimit)]));
            }

            rows.Add(new("rx", [Strings.CtFieldReceived, Formatters.DecimalBytes(stats.ReceivedBytes)]));
            rows.Add(new("tx", [Strings.CtFieldSent, Formatters.DecimalBytes(stats.SentBytes)]));
        }

        ListSync.Apply(_stats, rows, reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_stats);
        }
    }

    private async Task LoadLogAsync(bool manual)
    {
        var entries = await _service.GetContainerLogAsync(_container.Name, _lifetime.Token);
        var rows = entries.Select(e => new GridRow(e.Id, [e.Timestamp ?? Formatters.Dash, e.Stream ?? Formatters.Dash, SingleLine(e.Message)], e)).ToList();
        ListSync.Apply(_log, rows, reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_log);
        }

        SetStatusText(entries.Count == 0 ? Strings.CtEmptyLog : Strings.CtLogLines(entries.Count));
        ShowSelectedMessage();
    }

    private async Task LoadProcessesAsync(bool manual)
    {
        var processes = await _service.GetProcessesAsync(_container.Name, _lifetime.Token);
        var rows = processes.Select(p => new GridRow(p.Pid, [p.Pid, Formatters.Percent(p.Cpu, 1), Formatters.BinaryBytes(p.Memory), p.Command])).ToList();
        ListSync.Apply(_processes, rows, reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_processes);
        }

        SetStatusText(processes.Count == 0 ? Strings.CtNoProcesses : Strings.CtProcessCount(processes.Count));
    }

    private static string SingleLine(string text) => text.ReplaceLineEndings(" ");

    private void ShowSelectedMessage()
    {
        var text = _log.SelectedItems.Count == 1 && _log.SelectedItems[0].Tag is ContainerLogEntry entry ? entry.Message.ReplaceLineEndings("\r\n") : string.Empty;
        if (_message.Text != text)
        {
            _message.Text = text;
        }
    }
}
