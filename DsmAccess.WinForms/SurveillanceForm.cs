using DsmAccess.Core.Networking;
using DsmAccess.Core.Surveillance;
using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>Surveillance Station: cameras, enable / disable, manual recording and the current snapshot. Refreshes every 10 s.</summary>
internal sealed class SurveillanceForm : ModuleFormBase
{
    private readonly SurveillanceService _service;
    private readonly ModuleAction _enable;
    private readonly ModuleAction _disable;
    private readonly ModuleAction _startRecording;
    private readonly ModuleAction _stopRecording;
    private readonly ModuleAction _snapshot;
    private IReadOnlyList<SurveillanceCamera> _cameras = [];
    private Core.Common.ListReading<SurveillanceCamera>? _reading;
    private int _generation;

    public SurveillanceForm(AppSession session)
        : base(
            session, Strings.SvTitle, new Size(1180, 620), 10, Strings.SvLoading, Strings.ApSearchLabel(Strings.SvSearchWhat), Strings.SvSearchName,
            Strings.SvListLabel, Strings.SvListName, Strings.SvListDescription, true,
            (Strings.SvColName, 180), (Strings.SvColState, 130), (Strings.SvColRecording, 110), (Strings.SvColEnabled, 80), (Strings.SvColAddress, 140),
            (Strings.SvColVendor, 120), (Strings.SvColModel, 120), (Strings.SvColResolution, 100), (Strings.SvColCodec, 80))
    {
        _service = new SurveillanceService(session.Transport);

        _snapshot = new ModuleAction(Strings.SvSnapshot, Strings.SvSnapshotName, ShowSnapshot, shortcut: "Enter");
        _enable = new ModuleAction(Strings.SvEnable, Strings.SvEnableName, () => SetEnabledAsync(true));
        _disable = new ModuleAction(Strings.SvDisable, Strings.SvDisableName, () => SetEnabledAsync(false));
        _startRecording = new ModuleAction(Strings.SvStartRec, Strings.SvStartRecName, () => RecordAsync(true));
        _stopRecording = new ModuleAction(Strings.SvStopRec, Strings.SvStopRecName, () => RecordAsync(false));
        List.ItemActivate += async (_, _) => await _snapshot.InvokeAsync();

        // Three primary actions; manual recording is in the Actions menu and the context menu.
        Compose([_snapshot, _enable, _disable], [_startRecording, _stopRecording]);
    }

    private IReadOnlyList<SurveillanceCamera> Selected() =>
        List.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<SurveillanceCamera>().ToList();

    protected override void UpdateActionStates()
    {
        var selected = Selected();
        Gate(_enable, !Busy && selected.Any(c => !c.Enabled), selected.Count, false, Strings.SvReasonAllEnabled);
        Gate(_disable, !Busy && selected.Any(c => c.Enabled), selected.Count, false, Strings.SvReasonAllDisabled);
        Gate(_startRecording, !Busy && selected.Count == 1 && selected[0].Enabled && selected[0].Recording != true, selected.Count, true, Strings.SvReasonCannotStart);
        Gate(_stopRecording, !Busy && selected.Count == 1 && selected[0].Recording != false, selected.Count, true, Strings.SvReasonNotRecording);
        Gate(_snapshot, !Busy && selected.Count == 1, selected.Count, true, Strings.ApReasonSelectOne);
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
        _cameras = reading.Items;
        Populate(reorder: manual);
        if (manual)
        {
            FocusAfterManualLoad();
        }

        SetStatus(Summary(), manual ? NoticeKind.Result : null);
    }

    /// <summary>Counts, what the list may not show, and the filter's effect.</summary>
    private string Summary()
    {
        var summary = _cameras.Count == 0 ? Strings.SvNoCameras : Strings.SvSummary(_cameras.Count, _cameras.Count(c => c.IsAvailable));
        if (_reading is { } r)
        {
            summary += Strings.ApCompleteness(r.Completeness, r.Items.Count, r.ReportedTotal, SurveillanceService.MaxListedCameras);
        }

        return summary + Strings.ApFilterScope(Search.Text.Trim(), ListSync.RowCount(List), _cameras.Count);
    }

    private void Populate(bool reorder)
    {
        var query = Search.Text.Trim();
        var rows = _cameras
            .Where(c => Matches(c.Name, query) || Matches(c.Address, query) || Matches(c.Vendor, query) || Matches(c.Model, query))
            .Select(c => new GridRow(
                c.Id,
                [
                    c.Name,
                    Strings.SvStatus(c.Status),
                    Strings.Recording(c),
                    c.Enabled ? Strings.ApYes : Strings.ApNo,
                    Formatters.OrDash(c.AddressWithPort),
                    Formatters.OrDash(c.Vendor),
                    Formatters.OrDash(c.Model),
                    Formatters.OrDash(c.Resolution),
                    Formatters.OrDash(SurveillanceCamera.CodecName(c.VideoCodec)),
                ],
                c)).ToList();
        ListSync.Apply(List, rows, reorder);
        UpdateButtons();
    }

    private async Task SetEnabledAsync(bool enable)
    {
        // Only the cameras whose state differs are sent; the result names how many selected cameras were left as they were.
        var selected = Selected();
        var targets = selected.Where(c => c.Enabled != enable).ToList();
        if (targets.Count == 0)
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        if (!enable && !ConfirmDestructive(Strings.SvDisableTitle, Strings.SvDisableMessage(targets.Count), Strings.SvDisableAction))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.SetEnabledAsync(targets.Select(c => c.Id), enable, Token);
                return (enable ? Strings.SvEnabledOk(targets.Count) : Strings.SvDisabledOk(targets.Count)) + Strings.ApSkippedOfSelection(selected.Count - targets.Count);
            });
    }

    private async Task RecordAsync(bool start)
    {
        if (Selected() is not [{ } camera])
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.SetRecordingAsync(camera.Id, start, Token);
                return start ? Strings.SvRecStarted(camera.Name) : Strings.SvRecStopped(camera.Name);
            },
            ex => Strings.OperationFailedFor(camera.Name, Err(ex)));
    }

    private void ShowSnapshot()
    {
        if (Selected() is not [{ } camera])
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        using var dialog = new SnapshotForm(_service, camera);
        dialog.ShowDialog(this);
    }
}

/// <summary>Snapshot preview of one camera with the camera information; the image can be refreshed and saved to disk.</summary>
internal sealed class SnapshotForm : Form
{
    private readonly SurveillanceService _service;
    private readonly SurveillanceCamera _camera;
    private readonly PictureBox _picture = new();
    private readonly TextBox _status;
    private readonly Button _save;
    private readonly Button _refresh;
    private readonly CancellationTokenSource _lifetime = new();
    private byte[]? _data;

    public SnapshotForm(SurveillanceService service, SurveillanceCamera camera)
    {
        _service = service;
        _camera = camera;
        DialogUi.Setup(this, Strings.SvSnapshotTitle(camera.Name), new Size(760, 720));

        _picture.SizeMode = PictureBoxSizeMode.Zoom;
        _picture.Dock = DockStyle.Fill;
        _picture.Height = 340;
        _picture.TabStop = false;
        _picture.AccessibleName = Strings.SvSnapshotImageName(camera.Name);
        _picture.AccessibleRole = AccessibleRole.Graphic;
        _picture.BorderStyle = BorderStyle.FixedSingle;

        var infoLabel = DialogUi.Caption(Strings.SvSnapshotInfoLabel);
        var info = DialogUi.ReadOnlyText(Strings.SvSnapshotInfoName, true, 130);
        info.Text = Strings.SvDetails(camera);
        info.Dock = DockStyle.Fill;
        info.Height = 130;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _refresh = DialogUi.Action(Strings.SvSnapshotRefresh, Strings.SvSnapshotRefreshName);
        _save = DialogUi.Action(Strings.SvSnapshotSave, Strings.SvSnapshotSaveName);
        var close = DialogUi.Action(Strings.ApClosePreview, Strings.ApClosePreviewName);
        _refresh.Click += async (_, _) => await LoadAsync();
        _save.Click += async (_, _) => await SaveAsync();
        close.Click += (_, _) => Close();

        var table = new TableLayoutPanel { ColumnCount = 1, RowCount = 6, Dock = DockStyle.Fill, Padding = new Padding(8) };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        for (var i = 1; i < 6; i++)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        }

        var buttons = DialogUi.ButtonRow(_refresh, _save, close);
        table.Controls.Add(_picture, 0, 0);
        table.Controls.Add(infoLabel, 0, 1);
        table.Controls.Add(info, 0, 2);
        table.Controls.Add(statusLabel, 0, 3);
        table.Controls.Add(_status, 0, 4);
        table.Controls.Add(buttons, 0, 5);
        infoLabel.TabIndex = 0;
        info.TabIndex = 1;
        statusLabel.TabIndex = 2;
        _status.TabIndex = 3;
        buttons.TabIndex = 4;
        Controls.Add(table);
        AcceptButton = _refresh;
        CancelButton = close;
        ActiveControl = info;
        UpdateButtons();

        Shown += async (_, _) => await LoadAsync();
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _picture.Image?.Dispose();
        };
    }

    private void UpdateButtons() => _save.Enabled = _data is not null;

    private async Task LoadAsync()
    {
        _refresh.Enabled = false;
        _status.Text = Strings.SvSnapshotLoading;
        try
        {
            var bytes = await _service.GetSnapshotAsync(_camera.Id, _lifetime.Token);
            if (IsDisposed)
            {
                return;
            }

            using var memory = new MemoryStream(bytes);
            var image = Image.FromStream(memory);
            var old = _picture.Image;
            _picture.Image = new Bitmap(image);
            image.Dispose();
            old?.Dispose();
            _data = bytes;
            _status.Text = Strings.SvSnapshotLoaded(_camera.Name);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _data = null;
            _picture.Image?.Dispose();
            _picture.Image = null;
            _status.Text = Strings.SvSnapshotFailed(ex is ArgumentException ? Strings.SvSnapshotNone : FileStationForm.ErrorText(ex));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _refresh.Enabled = true;
                UpdateButtons();
            }
        }
    }

    private async Task SaveAsync()
    {
        if (_data is not { } data)
        {
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = Strings.SvSaveFilter,
            FileName = SaveTargets.Suggest(_camera.Name + ".jpg", "snapshot.jpg"),
            DefaultExt = "jpg",
            OverwritePrompt = true,
        };
        if (dialog.ShowDialog(this) != DialogResult.OK || !SaveTargets.Accept(this, dialog.FileName))
        {
            return;
        }

        try
        {
            using var stream = new MemoryStream(data);
            await AtomicFileDownloader.DownloadAsync(stream, dialog.FileName, data.Length, null, null, _lifetime.Token);
            _status.Text = Strings.SvSaved(dialog.FileName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (OperationCanceledException)
        {
            // The window was closed while saving; the existing file stays untouched.
        }
    }
}
