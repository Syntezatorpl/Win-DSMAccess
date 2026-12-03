using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;

namespace DsmAccess.WinForms;

/// <summary>
/// "System i pamięć masowa": NAS information, resource monitor, tasks, sessions, open files, pools, volumes, disks and external devices.
/// One section selector (ComboBox) drives a single details ListView; live sections have a pause/resume toggle.
/// </summary>
internal sealed class SystemStorageForm : Form
{
    public enum SectionId { Info, Monitor, Services, Processes, Connections, OpenFiles, Pools, Volumes, Disks, External }

    private sealed record SectionData(IReadOnlyList<GridRow> Rows, string Summary);

    private sealed record SectionDef(
        SectionId Id,
        string Title,
        (string Title, int Width)[] Columns,
        Func<CancellationToken, Task<SectionData>> Load,
        bool Live = false,
        bool MultiSelect = false,
        Func<object, string>? Describe = null,
        string? Note = null);

    private const int RefreshSeconds = 5;
    private const int VisibleProcesses = 10;

    private readonly AppSession _session;
    private readonly SystemService _service;
    private readonly List<SectionDef> _sections = [];
    private readonly ComboBox _selector = new();
    private readonly ListView _list;
    private readonly TextBox _detail;
    private readonly TextBox _status;
    private readonly Button _refresh;
    private readonly Button _toggle;
    private readonly Button _action;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = RefreshSeconds * 1000 };
    private readonly CancellationTokenSource _lifetime = new();

    private SectionDef? _current;
    private CancellationTokenSource? _loadCts;
    private int _generation;
    private bool _busy;
    private bool _autoRefresh;
    private bool _firstLoad = true;

    private readonly SectionId _initial;

    public SystemStorageForm(AppSession session, SectionId initial)
    {
        _session = session;
        _initial = initial;
        _service = new SystemService(session.Transport);
        DialogUi.Setup(this, Strings.SysTitle, new Size(860, 600));
        KeyPreview = true;

        BuildSections();
        var label = DialogUi.Caption(Strings.SysSectionLabel);
        _selector.DropDownStyle = ComboBoxStyle.DropDownList;
        _selector.Dock = DockStyle.Fill;
        _selector.AccessibleName = Strings.SysSectionName;
        _selector.AccessibleDescription = Strings.SysSectionDescription;
        _selector.TabStop = true;
        foreach (var section in _sections)
        {
            _selector.Items.Add(section.Title);
        }

        var listLabel = DialogUi.Caption(Strings.SysListLabel);
        _list = DialogUi.Table(Strings.SysSectionName, null, false, (Strings.SysColValue, 200));
        var detailLabel = DialogUi.Caption(Strings.SysDetailLabel);
        _detail = DialogUi.ReadOnlyText(Strings.SysDetailName, true, 96);
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);

        _refresh = DialogUi.Action(Strings.SysRefresh, Strings.SysRefreshName);
        _toggle = DialogUi.Action(Strings.SysResume, Strings.SysResumeName, Strings.DataPauseEffect);
        _action = DialogUi.Action(Strings.SysDisconnect, Strings.SysDisconnectName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _refresh.Click += (_, _) => _ = LoadAsync(manual: true);
        _toggle.Click += (_, _) => SetAutoRefresh(!_autoRefresh);
        _action.Click += (_, _) => _ = RunActionAsync();
        close.Click += (_, _) => Close();
        _selector.SelectedIndexChanged += (_, _) => SwitchSection();
        _list.SelectedIndexChanged += (_, _) => OnSelectionChanged();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _action.Visible && _action.Enabled)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = RunActionAsync();
            }
        };
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F5)
            {
                e.Handled = true;
                _ = LoadAsync(manual: true);
            }
        };
        _timer.Tick += (_, _) =>
        {
            if (_autoRefresh && !_busy)
            {
                _ = LoadAsync(manual: false);
            }
        };

        DialogUi.Stack(this, _list, label, _selector, listLabel, _list, detailLabel, _detail, statusLabel, _status, DialogUi.ButtonRow(_refresh, _toggle, _action, close));
        AcceptButton = _refresh;
        CancelButton = close;
        ActiveControl = _selector;

        var start = _sections.FindIndex(s => s.Id == initial);
        Shown += (_, _) => _selector.SelectedIndex = start >= 0 ? start : 0;
        FormClosing += (_, _) =>
        {
            _timer.Stop();
            _loadCts?.Cancel();
            _lifetime.Cancel();
        };
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            _lifetime.Dispose();
        };
    }

    /// <summary>
    /// The sections this NAS offers, in window order: the window builds exactly these, and the hub lists the window only when there is
    /// at least one, so the hub cannot promise a section the window does not show.
    /// </summary>
    public static IReadOnlyList<(SectionId Id, string Title)> AvailableSections(DsmCapabilities caps)
    {
        var storage = caps.Supports(SystemService.StorageApi.Name);
        (SectionId Id, string Title, bool Supported)[] all =
        [
            (SectionId.Info, Strings.SysSecInfo, caps.Supports(SystemService.InfoApi.Name)),
            (SectionId.Monitor, Strings.SysSecMonitor, caps.Supports(SystemService.UtilizationApi.Name)),
            (SectionId.Services, Strings.SysSecServices, caps.Supports(SystemService.ProcessGroupApi.Name)),
            (SectionId.Processes, Strings.SysSecProcesses, caps.Supports(SystemService.ProcessApi.Name)),
            (SectionId.Connections, Strings.SysSecConnections, caps.Supports(SystemService.ConnectionApi.Name)),
            (SectionId.OpenFiles, Strings.SysSecOpenFiles, caps.Supports(SystemService.FileHandleApi.Name)),
            (SectionId.Pools, Strings.SysSecPools, storage),
            (SectionId.Volumes, Strings.SysSecVolumes, storage),
            (SectionId.Disks, Strings.SysSecDisks, storage),
            (SectionId.External, Strings.SysSecExternal, caps.Supports(SystemService.UsbApi.Name)),
        ];
        return all.Where(s => s.Supported).Select(s => (s.Id, s.Title)).ToList();
    }

    /// <summary>The section the window opens at: <c>initial</c> when this NAS offers it, else the first section (null when there is none).</summary>
    /// <summary>The section titles of the selector, in order (tests compare them with the hub's list).</summary>
    internal IReadOnlyList<string> SectionTitles => _sections.Select(s => s.Title).ToList();

    public SectionId? InitialSection => _sections.Count == 0 ? null : (_sections.Find(s => s.Id == _initial) ?? _sections[0]).Id;

    private void BuildSections()
    {
        var available = AvailableSections(_session.Capabilities).Select(s => s.Id).ToHashSet();

        void Add(bool supported, SectionDef def)
        {
            if (supported && available.Contains(def.Id))
            {
                _sections.Add(def);
            }
        }

        var caps = _session.Capabilities;

        Add(caps.Supports(SystemService.InfoApi.Name), new SectionDef(SectionId.Info, Strings.SysSecInfo, [(Strings.SysColProperty, 220), (Strings.SysColValue, 420)], LoadInfoAsync));
        Add(caps.Supports(SystemService.UtilizationApi.Name), new SectionDef(SectionId.Monitor, Strings.SysSecMonitor, [(Strings.SysColMetric, 260), (Strings.SysColValue, 380)], LoadMonitorAsync, Live: true));
        Add(
            caps.Supports(SystemService.ProcessGroupApi.Name),
            new SectionDef(
                SectionId.Services, Strings.SysSecServices,
                [(Strings.SysColService, 220), (Strings.SysColCpu, 90), (Strings.SysColMemory, 100), (Strings.SysColProcesses, 80), (Strings.SysColCpuTime, 110), (Strings.SysColRead, 100), (Strings.SysColWrite, 100)],
                LoadServicesAsync, Live: true, Note: Strings.SysNoTerminate));
        Add(
            caps.Supports(SystemService.ProcessApi.Name),
            new SectionDef(SectionId.Processes, Strings.SysSecProcesses, [(Strings.SysColProcess, 280), (Strings.SysColCpu, 100), (Strings.SysColMemory, 120)], LoadProcessesAsync, Live: true, Note: Strings.SysNoTerminate));
        Add(
            caps.Supports(SystemService.ConnectionApi.Name),
            new SectionDef(
                SectionId.Connections, Strings.SysSecConnections,
                [(Strings.SysColAccount, 120), (Strings.SysColProtocol, 100), (Strings.SysColAddress, 130), (Strings.SysColResource, 150), (Strings.SysColOpened, 150), (Strings.SysColClient, 150), (Strings.SysColLocation, 110)],
                LoadConnectionsAsync, MultiSelect: true, Describe: DescribeConnection));
        Add(
            caps.Supports(SystemService.FileHandleApi.Name),
            new SectionDef(
                SectionId.OpenFiles, Strings.SysSecOpenFiles,
                [(Strings.SysColFile, 220), (Strings.SysColFolder, 220), (Strings.SysColService, 110), (Strings.SysColAccount, 100), (Strings.SysColHost, 110)],
                LoadOpenFilesAsync, Note: Strings.SysOpenFilesNote));

        var storage = caps.Supports(SystemService.StorageApi.Name);
        Add(storage, new SectionDef(SectionId.Pools, Strings.SysSecPools, [(Strings.SysColName, 200), (Strings.SysColState, 110), (Strings.SysColRaid, 130), (Strings.SysColDisks, 80), (Strings.SysColCapacity, 120)], LoadPoolsAsync));
        Add(
            storage,
            new SectionDef(
                SectionId.Volumes, Strings.SysSecVolumes,
                [(Strings.SysColName, 120), (Strings.SysColState, 100), (Strings.SysColFileSystem, 100), (Strings.SysColSpace, 200), (Strings.SysColUsage, 80), (Strings.SysColOperation, 140)],
                LoadVolumesAsync));
        Add(
            storage,
            new SectionDef(
                SectionId.Disks, Strings.SysSecDisks,
                [(Strings.SysColName, 260), (Strings.SysColSmart, 120), (Strings.SysColTemperature, 110), (Strings.SysColCapacity, 110), (Strings.SysColBadSectors, 150)],
                LoadDisksAsync, Describe: DescribeDisk));
        Add(
            caps.Supports(SystemService.UsbApi.Name),
            new SectionDef(
                SectionId.External, Strings.SysSecExternal,
                [(Strings.SysColName, 180), (Strings.SysColConnection, 90), (Strings.SysColMaker, 120), (Strings.SysColModel, 140), (Strings.SysColCapacity, 100), (Strings.SysColState, 110)],
                LoadExternalAsync, Live: true, Describe: DescribeDevice));
    }

    // ---------------------------------------------------------------- section switching and loading

    private void SwitchSection()
    {
        if (_selector.SelectedIndex < 0)
        {
            return;
        }

        _current = _sections[_selector.SelectedIndex];
        _session.Navigation.SystemSection = _current.Id; // reopening the window in this session starts here
        _loadCts?.Cancel();
        _generation++;
        _busy = false;
        SetAutoRefresh(false, announce: false);

        _list.BeginUpdate();
        _list.Items.Clear();
        _list.Columns.Clear();
        foreach (var (title, width) in _current.Columns)
        {
            _list.Columns.Add(title, width);
        }

        _list.EndUpdate();
        _list.MultiSelect = _current.MultiSelect;
        _list.AccessibleName = _current.Title;
        _detail.Text = _current.Note ?? string.Empty;
        _toggle.Visible = _current.Live;
        _action.Visible = _current.Id is SectionId.Connections or SectionId.External;
        _action.Text = _current.Id == SectionId.External ? Strings.SysEject : Strings.SysDisconnect;
        _action.AccessibleName = Plain(_action.Text);
        _action.Enabled = false;
        _firstLoad = true;
        _ = LoadAsync(manual: true);
    }

    private static string Plain(string text) => Strings.Plain(text);

    private void SetAutoRefresh(bool on, bool announce = true)
    {
        _autoRefresh = on && _current?.Live == true;
        _timer.Enabled = _autoRefresh;
        _toggle.Text = _autoRefresh ? Strings.SysPause : Strings.SysResume;
        _toggle.AccessibleName = Plain(_toggle.Text);
        if (announce && _current?.Live == true)
        {
            _status.Text = _autoRefresh ? Strings.SysAutoOn(RefreshSeconds) : Strings.SysAutoOff;
        }
    }

    private async Task LoadAsync(bool manual)
    {
        if (_current is not { } section || (_busy && !manual))
        {
            return;
        }

        _loadCts?.Cancel();
        _loadCts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var token = _loadCts.Token;
        var generation = ++_generation;
        _busy = true;
        if (manual)
        {
            _status.Text = Strings.SysLoading(section.Title);
        }

        try
        {
            var data = await section.Load(token);
            if (generation != _generation || IsDisposed)
            {
                return;
            }

            ListSync.Apply(_list, data.Rows, reorder: manual);
            if (_firstLoad && _list.Items.Count > 0 && _list.SelectedItems.Count == 0)
            {
                _list.Items[0].Selected = true;
                _list.Items[0].Focused = true;
            }

            _firstLoad = false;
            _status.Text = data.Summary;
            OnSelectionChanged();
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            if (generation == _generation && !IsDisposed)
            {
                var message = Strings.SysLoadFailed(AdminText.Reason(ex));
                _status.Text = message;
                if (manual)
                {
                    DialogUi.ShowError(this, Text, message);
                }
            }
        }
        catch (Exception)
        {
            // Cancelled: section switched or form closed.
        }
        finally
        {
            if (generation == _generation)
            {
                _busy = false;
            }
        }
    }

    private void OnSelectionChanged()
    {
        if (_current is null)
        {
            return;
        }

        var selected = _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).Where(t => t is not null).ToList();
        if (_current.Describe is { } describe && selected.Count > 0)
        {
            var text = describe(selected[0]!);
            if (_detail.Text != text)
            {
                _detail.Text = text;
            }
        }

        _action.Enabled = _current.Id switch
        {
            SectionId.Connections => selected.OfType<NasConnection>().Any(c => c.IsKickable),
            SectionId.External => selected.Count == 1 && selected[0] is ExternalDevice { IsFormatting: false },
            _ => false,
        };
    }

    // ---------------------------------------------------------------- loaders

    private async Task<SectionData> LoadInfoAsync(CancellationToken token)
    {
        var info = await _service.GetInfoAsync(token);
        var thermal = info.TemperatureWarn switch { true => Strings.SysThermalWarning, false => Strings.SysThermalNormal, _ => Formatters.Dash };
        string[][] rows =
        [
            [Strings.SysInfoModel, Formatters.OrDash(info.Model)],
            [Strings.SysInfoSerial, Formatters.OrDash(info.Serial)],
            [Strings.SysInfoVersion, Formatters.OrDash(info.VersionString)],
            [Strings.SysInfoMemory, info.RamMb is { } ram ? Strings.SysMegabytes(ram) : Formatters.Dash],
            [Strings.SysInfoUptime, Formatters.Uptime(info.UptimeSeconds)],
            [Strings.SysInfoTemperature, Formatters.Celsius(info.TemperatureC)],
            [Strings.SysInfoThermal, thermal],
        ];
        return new SectionData(rows.Select(r => new GridRow(r[0], r)).ToList(), Strings.SysSummaryNas(info.Model, info.VersionString));
    }

    private async Task<SectionData> LoadMonitorAsync(CancellationToken token)
    {
        var u = await _service.GetUtilizationAsync(token);
        var rows = new List<GridRow>();

        void Row(string key, string name, string value) => rows.Add(new GridRow(key, [name, value]));

        Row("cpu", Strings.SysMonCpu, Formatters.Percent(u.CpuPercent));
        if (u.UserLoad is { } user && u.SystemLoad is { } sys && (user > 0 || sys > 0))
        {
            Row("cpu-detail", Strings.SysMonCpuDetail, Strings.SysCpuUserSystem(user, sys));
        }

        if (u.Load1 is { } l1 && u.Load5 is { } l5 && u.Load15 is { } l15)
        {
            Row("load", Strings.SysMonLoad, Strings.SysLoadAverage(Formatters.Dec(l1, 2), Formatters.Dec(l5, 2), Formatters.Dec(l15, 2)));
        }

        Row("mem", Strings.SysMonMemory, u.MemoryPercent is >= 0 and <= 100 ? Formatters.Percent(u.MemoryPercent) : Formatters.Dash);
        if (u.MemoryUsedKiB is { } used && u.MemoryTotalKiB is { } total && used <= total)
        {
            Row("mem-detail", Strings.SysMonMemoryDetail, Strings.SysValueOfTotal(Formatters.BinaryBytes(used * 1024), Formatters.BinaryBytes(total * 1024)));
        }

        if (u.SwapPercent is >= 0 and <= 100)
        {
            Row("swap", Strings.SysMonSwap, Formatters.Percent(u.SwapPercent));
        }

        Row("rx", Strings.SysMonReceived, Formatters.BinaryRate(u.NetworkReceivedBytes));
        Row("tx", Strings.SysMonSent, Formatters.BinaryRate(u.NetworkSentBytes));
        foreach (var d in u.Disks.OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase))
        {
            Row("disk:" + d.Name, Strings.SysMonDisk(d.Name), ActivityText(d));
        }

        foreach (var d in u.Volumes)
        {
            Row("vol:" + d.Name, Strings.SysMonVolume(d.Name), ActivityText(d));
        }

        return new SectionData(rows, Strings.SysSummaryResources(Formatters.Percent(u.CpuPercent), u.MemoryPercent is >= 0 and <= 100 ? Formatters.Percent(u.MemoryPercent) : Formatters.Dash));
    }

    private static string ActivityText(DeviceActivity d) => d.Utilization is >= 0 and <= 100
        ? Strings.SysActivityWithUsage(Formatters.Percent((long)Math.Round(d.Utilization.Value)), Formatters.BinaryRate(d.ReadBytesPerSecond), Formatters.BinaryRate(d.WriteBytesPerSecond))
        : Strings.SysActivity(Formatters.BinaryRate(d.ReadBytesPerSecond), Formatters.BinaryRate(d.WriteBytesPerSecond));

    private async Task<SectionData> LoadServicesAsync(CancellationToken token)
    {
        var groups = await _service.ListProcessGroupsAsync(token);
        // Memory, not CPU, decides the order: CPU jitter would reorder the rows on every refresh.
        var rows = groups.OrderByDescending(g => g.MemoryBytes ?? -1).ThenBy(g => g.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .Select(g => new GridRow(
                g.Id,
                [g.DisplayName, Formatters.Percent(g.CpuPercent, 1), Formatters.BinaryBytes(g.MemoryBytes), g.ProcessCount.ToString(), Formatters.Duration(g.CpuTimeSeconds),
                    Formatters.BinaryRate(g.ReadBytesPerSecond), Formatters.BinaryRate(g.WriteBytesPerSecond)]))
            .ToList();
        return new SectionData(rows, Strings.SysSummaryServices(groups.Count));
    }

    private async Task<SectionData> LoadProcessesAsync(CancellationToken token)
    {
        var all = await _service.ListProcessesAsync(token);
        var rows = all.OrderByDescending(p => p.CpuPercent ?? -1).Take(VisibleProcesses)
            .Select(p => new GridRow(
                p.Id,
                [string.IsNullOrEmpty(p.Name) ? Strings.SysUnnamedProcess : p.Name, p.CpuPercent is { } c ? $"{c} %" : Formatters.Dash,
                    p.MemoryKiB is { } m ? Formatters.BinaryBytes(m * 1024) : Formatters.Dash]))
            .ToList();
        return new SectionData(rows, Strings.SysSummaryProcesses(rows.Count, all.Count));
    }

    private async Task<SectionData> LoadConnectionsAsync(CancellationToken token)
    {
        var connections = await _service.ListConnectionsAsync(token);
        var rows = connections.OrderByDescending(c => c.Opened ?? DateTime.MinValue)
            .Select(c => new GridRow(
                c.Id,
                [c.Who ?? Strings.SysUnknownAccount, c.Type ?? Strings.SysUnknownProtocol, c.From ?? Strings.SysUnknownAddress, Formatters.OrDash(c.Resource),
                    Formatters.DateShort(c.Opened), Formatters.OrDash(c.Client), Formatters.OrDash(c.Location)],
                c))
            .ToList();
        return new SectionData(rows, Strings.SysSummaryConnections(rows.Count));
    }

    private static string DescribeConnection(object tag) => tag is NasConnection c
        ? Strings.SysConnectionDetail(c.Who ?? Strings.SysUnknownAccount, c.Type ?? Strings.SysUnknownProtocol, c.From ?? Strings.SysUnknownAddress, Formatters.OrDash(c.Client), c.IsKickable)
        : string.Empty;

    private async Task<SectionData> LoadOpenFilesAsync(CancellationToken token)
    {
        var page = await _service.ListOpenedFilesAsync(token);
        var rows = page.Files.OrderBy(f => f.Service, StringComparer.CurrentCultureIgnoreCase).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(f => new GridRow(f.Id, [f.Name, Formatters.OrDash(f.Folder), f.Service ?? Strings.SysUnknownService, Formatters.OrDash(f.User), Formatters.OrDash(f.Host)]))
            .ToList();
        return new SectionData(rows, page.Total > page.Files.Count ? Strings.SysSummaryOpenFilesTruncated(page.Files.Count, page.Total) : Strings.SysSummaryOpenFiles(page.Files.Count));
    }

    private async Task<SectionData> LoadPoolsAsync(CancellationToken token)
    {
        var storage = await _service.LoadStorageAsync(token);
        var rows = storage.Pools.Select(p => new GridRow(
            p.Id, [p.Number is { } n ? Strings.SysPoolName(n) : p.Id, StorageStatus(p.Status), RaidLabel(p.DeviceType), p.DiskCount.ToString(), Formatters.DecimalBytes(p.TotalBytes)])).ToList();
        return new SectionData(rows, Strings.SysSummaryPools(rows.Count));
    }

    private async Task<SectionData> LoadVolumesAsync(CancellationToken token)
    {
        var storage = await _service.LoadStorageAsync(token);
        var rows = storage.Volumes.Select(v => new GridRow(
            v.Id,
            [v.Number is { } n ? Strings.SysVolumeName(n) : v.Id, StorageStatus(v.Status), Formatters.OrDash(v.FileSystem?.ToUpperInvariant()),
                v.UsedBytes is not null && v.TotalBytes is not null ? Strings.SysUsedOfTotal(Formatters.DecimalBytes(v.UsedBytes), Formatters.DecimalBytes(v.TotalBytes)) : Formatters.Dash,
                v.UsagePercent is { } u ? $"{u} %" : Formatters.Dash,
                v.ProgressStep is { Length: > 0 } step && step != "none" && v.ProgressPercent is { } p ? $"{StorageStatus(step)} {p} %" : Formatters.Dash])).ToList();
        return new SectionData(rows, Strings.SysSummaryVolumes(rows.Count));
    }

    private async Task<SectionData> LoadDisksAsync(CancellationToken token)
    {
        var storage = await _service.LoadStorageAsync(token);
        var rows = storage.Disks.Select(d => new GridRow(
            d.Id,
            [d.DisplayName, StorageStatus(d.Health), Formatters.Celsius(d.TemperatureC), Formatters.DecimalBytes(d.SizeBytes),
                d.UncorrectableSectors is > 0 ? Strings.SysBadSectors(d.UncorrectableSectors.Value) : Formatters.Dash],
            d)).ToList();
        return new SectionData(rows, Strings.SysSummaryDisks(rows.Count));
    }

    private static string DescribeDisk(object tag) => tag is StorageDisk d
        ? Strings.SysDiskDetail(d.DisplayName, StorageStatus(d.Status), StorageStatus(d.SmartStatus), Formatters.Celsius(d.TemperatureC), d.UncorrectableSectors ?? 0)
        : string.Empty;

    private async Task<SectionData> LoadExternalAsync(CancellationToken token)
    {
        var devices = await _service.ListExternalDevicesAsync(token);
        var rows = devices.Select(d => new GridRow(
            d.Connection + ":" + d.Id,
            [d.DisplayName, d.Connection == ExternalConnection.Usb ? "USB" : "eSATA", Formatters.OrDash(d.Producer), Formatters.OrDash(d.Product),
                Formatters.MegabytesDecimal(d.TotalMb), DeviceStatus(d.Status)],
            d)).ToList();
        return new SectionData(rows, devices.Count == 0 ? Strings.SysNoDevices : Strings.SysSummaryDevices(devices.Count));
    }

    private static string DescribeDevice(object tag)
    {
        if (tag is not ExternalDevice d)
        {
            return string.Empty;
        }

        if (d.Partitions.Count == 0)
        {
            return Strings.SysNoPartitions(d.DisplayName);
        }

        return Strings.SysPartitionsOf(d.DisplayName) + Environment.NewLine + string.Join(
            Environment.NewLine,
            d.Partitions.Select(p => Strings.SysPartitionLine(p.Name, Formatters.OrDash(p.ShareName), Formatters.OrDash(p.FileSystem?.ToUpperInvariant()), Formatters.MegabytesDecimal(p.UsedMb), Formatters.MegabytesDecimal(p.TotalMb))));
    }

    private static string DeviceStatus(string status) => status.ToLowerInvariant() switch
    {
        "normal" => Strings.SysDeviceReady,
        "formating" => Strings.SysDeviceFormatting,
        "" => Strings.SysDeviceUnknown,
        _ => Strings.SysDeviceOther(status),
    };

    internal static string StorageStatus(string? raw) => raw?.Trim().ToLowerInvariant() switch
    {
        null or "" => Formatters.Dash,
        "normal" => Strings.SysStatusNormal,
        "degrade" or "degraded" => Strings.SysStatusDegraded,
        "repairing" or "rebuilding" => Strings.SysStatusRebuilding,
        "expanding" => Strings.SysStatusExpanding,
        "crashed" or "critical" => Strings.SysStatusCritical,
        "attention" or "warning" => Strings.SysStatusAttention,
        _ => raw!,
    };

    private static string RaidLabel(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return Formatters.Dash;
        }

        var t = type.ToLowerInvariant();
        return t.StartsWith("shr", StringComparison.Ordinal) ? "SHR" : t.StartsWith("raid_", StringComparison.Ordinal) ? "RAID " + t[5..].ToUpperInvariant() : t == "basic" ? Strings.SysRaidBasic : type;
    }

    // ---------------------------------------------------------------- actions

    private async Task RunActionAsync()
    {
        try
        {
            if (_current?.Id == SectionId.Connections)
            {
                await DisconnectAsync();
            }
            else if (_current?.Id == SectionId.External)
            {
                await EjectAsync();
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            DialogUi.ShowError(this, Text, Strings.OperationFailed(AdminText.Reason(ex)));
        }
        catch (Exception)
        {
            // Closed.
        }
    }

    private async Task DisconnectAsync()
    {
        var selected = _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<NasConnection>().ToList();
        var kickable = selected.Where(c => c.IsKickable).ToList();
        if (kickable.Count == 0)
        {
            MessageBox.Show(this, Strings.SysNothingKickable, Text, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        var own = kickable.Any(c => c.IsWebSession && string.Equals(c.Who, _session.Account, StringComparison.OrdinalIgnoreCase));
        var message = Strings.SysDisconnectConfirm(kickable.Count, kickable.Select(c => c.Who ?? string.Empty).Distinct().ToList(), kickable[0].From ?? Strings.SysUnknownAddress, own);
        if (!DialogUi.ConfirmDestructive(this, message, Strings.SysDisconnectTitle(kickable.Count)))
        {
            return;
        }

        await _service.KickConnectionsAsync(kickable, _lifetime.Token);
        _status.Text = Strings.SysDisconnected(kickable.Count);
        await LoadAsync(manual: true);
        if (!IsDisposed)
        {
            _status.Text = Strings.SysDisconnected(kickable.Count);
        }
    }

    private async Task EjectAsync()
    {
        if (_list.SelectedItems.Count != 1 || _list.SelectedItems[0].Tag is not ExternalDevice device)
        {
            return;
        }

        try
        {
            await _service.EjectAsync(device, _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            // The NAS may have ejected before the timeout. Never replay: reload and look.
            var devices = await _service.ListExternalDevicesAsync(_lifetime.Token);
            if (devices.Any(d => d.Id == device.Id && d.Connection == device.Connection))
            {
                throw;
            }
        }

        await LoadAsync(manual: true);
        if (!IsDisposed)
        {
            _status.Text = Strings.SysEjected(device.DisplayName);
        }
    }
}
