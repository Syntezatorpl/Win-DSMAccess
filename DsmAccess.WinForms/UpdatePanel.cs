using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;
using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>
/// "Aktualizacja DSM": over-the-air check and download on the NAS or a manual .pat upload, then DSM's pre-check, a confirmed start and the
/// following of the installation. The panel only stages, checks and shows: the install button
/// exists only for a plan whose pre-check was fully understood (and <see cref="AdministrationService.StartUpgradeAsync(DsmUpgradeApproval, CancellationToken)"/>
/// enforces it again), and the start and its following belong to the session (<see cref="AppSession.UpgradeTracking"/>), so closing this panel
/// or the window stops nothing; a reopened panel shows the same tracking. The outcome of a run is reported by <see cref="UpgradeTrackingUi"/>.
/// </summary>
internal sealed class UpdatePanel : AdminPanel
{
    private enum Stage { Idle, Checking, Downloading, Uploading, PreChecking, AwaitingConfirmation, Refused }

    private readonly TextBox _info;
    private readonly TextBox _file;
    private readonly ProgressBar _progress;
    private readonly Button _check;
    private readonly Button _download;
    private readonly Button _choose;
    private readonly Button _upload;
    private readonly Button _recheck;
    private readonly Button _install;
    private readonly Button _cancel;
    private readonly Button _pause;
    private readonly Button _stop;
    private readonly Button _result;
    private readonly System.Windows.Forms.Timer _refresh = new() { Interval = 1000 };

    private Stage _stage = Stage.Idle;
    private string? _patchPath;
    private OnlineUpdate? _online;

    /// <summary>What DSM said about an update it downloaded itself, read after an online check that found one.</summary>
    private DsmStagedUpdate? _dsmStaged;
    private DsmUpgradePlan? _plan;
    private DsmUpgradeException? _refusal;
    private UpgradeSource? _staged;
    private string _model = string.Empty;
    private string _version = string.Empty;
    private bool _paused;
    private CancellationTokenSource? _operation;
    private DsmUpgradeSnapshot? _shown;

    public UpdatePanel(AppSession session)
        : base(session)
    {
        var infoLabel = DialogUi.Caption(Strings.UpdInfoLabel);
        _info = DialogUi.ReadOnlyText(Strings.UpdInfoName, true, 110);
        var fileLabel = DialogUi.Caption(Strings.UpdFileLabel);
        _file = DialogUi.ReadOnlyText(Strings.UpdFileName, false);
        _file.Text = Strings.UpdNoFile;
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        var progressLabel = DialogUi.Caption(Strings.UpdProgressLabel);
        _progress = new ProgressBar { Dock = DockStyle.Fill, Minimum = 0, Maximum = 100, AccessibleName = Strings.UpdProgressName, TabStop = false, Height = 22 };
        _check = DialogUi.Action(Strings.UpdCheck, Strings.UpdCheckName);
        _download = DialogUi.Action(Strings.UpdDownload, Strings.UpdDownloadName, Strings.UpdDownloadDescription);
        _choose = DialogUi.Action(Strings.UpdChoose, Strings.UpdChooseName);
        _upload = DialogUi.Action(Strings.UpdUpload, Strings.UpdUploadName);
        _recheck = DialogUi.Action(Strings.UpgRecheck, Strings.UpgRecheckName, Strings.UpgRecheckDescription);
        _install = DialogUi.Action(Strings.UpdInstall, Strings.UpdInstallName, Strings.UpdInstallDescription);
        _cancel = DialogUi.Action(Strings.UpdCancel, Strings.UpdCancelName);
        _pause = DialogUi.Action(Strings.ViewPause, Strings.ViewPauseName, Strings.UpgPauseDescription); // the presentation only
        _stop = DialogUi.Action(Strings.UpgStop, Strings.UpgStopName, Strings.UpgStopDescription);
        _result = DialogUi.Action(Strings.UpgCheckResult, Strings.UpgCheckResultName, Strings.UpgCheckResultDescription);

        _check.Click += (_, _) => _ = CheckOnlineAsync();
        _download.Click += (_, _) => _ = DownloadOnlineAsync();
        _choose.Click += (_, _) => ChooseFile();
        _upload.Click += (_, _) => _ = UploadAsync();
        _recheck.Click += (_, _) => _ = RecheckAsync();
        _install.Click += (_, _) => Install();
        _cancel.Click += (_, _) => _operation?.Cancel();
        _pause.Click += (_, _) => TogglePause();
        _stop.Click += (_, _) => StopTracking();
        _result.Click += (_, _) => CheckResult();

        Arrange(_info, infoLabel, _info, fileLabel, _file, statusLabel, StatusBox, progressLabel, _progress,
            DialogUi.ButtonRow(_check, _download, _choose, _upload, _recheck, _install, _cancel, _pause, _stop, _result));

        // The tracking lives in the session: a reopened panel shows where it stands at once, then follows it once a second.
        _refresh.Tick += (_, _) => RenderTracking(false);
        _refresh.Start();
        RenderTracking(true);
    }

    public override string Title => Strings.AdminSecUpdate;

    /// <summary>Only the transfers this panel runs itself stop with the window; the start and its following belong to the session.</summary>
    public override bool IsBusyWithLongOperation => _stage is Stage.Downloading or Stage.Uploading or Stage.PreChecking;

    public override void FocusMain() => _info.Select();

    // Read-only views for tests, which create the panel without showing it.
    internal bool InstallEnabled => _install.Enabled;

    internal bool StopEnabled => _stop.Enabled;


    internal bool UploadEnabled => _upload.Enabled;

    internal bool DownloadEnabled => _download.Enabled;

    internal string ShownStatus => StatusBox.Text;

    internal string ShownInformation => _info.Text;

    public override async Task LoadAsync()
    {
        if (IsBusyWithLongOperation)
        {
            return;
        }

        var info = await TryLoadAsync(t => new SystemService(Session.Transport).GetInfoAsync(t));
        if (info is not null)
        {
            _model = info.Model;
            _version = info.VersionString;
        }

        RenderInfo();
        SetStatus(StatusText());
    }

    private DsmUpgradeSnapshot? Tracking => Session.UpgradeTracking.Current?.Snapshot;

    private bool TrackingRuns => Tracking?.Running == true;

    private void RenderInfo()
    {
        var text = Strings.UpdWarning + Environment.NewLine + Environment.NewLine + Strings.UpdModelVersion(Formatters.OrDash(_model), Formatters.OrDash(_version));
        if (_online is { } online)
        {
            text += Environment.NewLine + (online.Available ? Strings.UpdOnlineAvailable(Formatters.OrDash(online.Version)) : Strings.UpdOnlineNone);
            if (online.Available && _dsmStaged is { IsReady: true })
            {
                text += Environment.NewLine + Strings.UpdOnlineStagedNote;
            }
        }

        if (_plan is { } plan)
        {
            text += Environment.NewLine + Environment.NewLine + Strings.UpgPlanSummary(plan) + Environment.NewLine
                + (plan.PreCheck.AffectedPackages.Count == 0 ? Strings.UpgPreCheckClean : Strings.UpgPreCheckPackages(plan.PreCheck.AffectedPackages));
        }
        else if (_refusal is { } refusal)
        {
            text += Environment.NewLine + Environment.NewLine + Strings.UpgIssue(refusal);
        }

        if (Tracking is { } tracking)
        {
            text += Environment.NewLine + Environment.NewLine + Strings.UpgState(tracking);
        }

        DialogUi.ReplaceText(_info, text);
    }

    /// <summary>The state of the session's update while it runs (or when the panel has nothing of its own to say); else what the panel does.</summary>
    private string StatusText()
    {
        if (TrackingRuns || (_stage == Stage.Idle && _patchPath is null && _online is null && Tracking is not null))
        {
            return Strings.UpgState(Tracking!);
        }

        return _stage switch
        {
            Stage.Checking => Strings.UpdStageChecking,
            Stage.Downloading => _progress.Value > 0 ? Strings.UpdStageDownloadingPercent(_progress.Value) : Strings.UpdStageDownloading,
            Stage.Uploading => _progress.Value > 0 ? Strings.UpdStageUploadingPercent(_progress.Value) : Strings.UpdStageUploading,
            Stage.PreChecking => Strings.UpdStagePreChecking,
            Stage.AwaitingConfirmation => Strings.UpdStageAccepted,
            Stage.Refused when _refusal is not null => Strings.UpgIssue(_refusal),
            _ => _patchPath is null
                ? (_online is { Available: true } ? (_dsmStaged is { IsReady: true } ? Strings.UpdOnlineStagedNote : Strings.UpdStageOnlineReady) : Strings.UpdStageNoFile)
                : Strings.UpdStageFileReady(Path.GetFileName(_patchPath)),
        };
    }

    private void SetStage(Stage stage)
    {
        _stage = stage;
        UpdateButtons();
        if (!_paused)
        {
            SetStatus(StatusText());
        }
    }

    private void UpdateButtons()
    {
        var tracking = Tracking;
        var running = tracking?.Running == true;
        var idle = _stage is Stage.Idle or Stage.AwaitingConfirmation or Stage.Refused && !running;
        var check = idle;
        // An update DSM downloaded itself is not downloaded again: the program's download request is refused by DSM 7.4.1 (103) and the
        // installation of DSM's own download was not measured; the status says to install it in DSM.
        var download = idle && _online is { Available: true } && _dsmStaged is not { IsReady: true };
        var choose = idle;
        var upload = idle && _patchPath is not null && _stage != Stage.AwaitingConfirmation;
        var recheck = idle && _staged is not null;

        // Only a plan with a fully understood pre-check can be installed, once; the core enforces the same.
        var install = idle && _stage == Stage.AwaitingConfirmation && _plan is { StartAttempted: false };
        var cancel = _stage is Stage.Uploading or Stage.Downloading;
        var stop = running && tracking!.State != DsmUpgradeState.Starting;
        var result = tracking is { CanCheckAgain: true };

        // The pressed button that the work disables hands the focus to the status, which reports the work.
        UiFocus.BeforeDisabling(
            StatusBox,
            (_check, check), (_download, download), (_choose, choose), (_upload, upload), (_recheck, recheck), (_install, install), (_cancel, cancel),
            (_pause, running), (_stop, stop), (_result, result));
        _check.Enabled = check;
        _download.Enabled = download;
        _choose.Enabled = choose;
        _upload.Enabled = upload;
        _recheck.Enabled = recheck;
        _install.Enabled = install;
        _cancel.Enabled = cancel;
        _pause.Visible = running;
        _stop.Enabled = stop;
        _result.Enabled = result;
    }

    /// <summary>Follows the session's update in place. Pausing stops only the text updates, never the following.</summary>
    private void RenderTracking(bool force)
    {
        if (IsDisposed)
        {
            return;
        }

        var snapshot = Tracking;
        if (!force && snapshot == _shown)
        {
            return;
        }

        var previous = _shown;
        _shown = snapshot;
        UpdateButtons();
        if (snapshot is null)
        {
            return;
        }

        if (snapshot.Running && snapshot.Percent is { } percent)
        {
            _progress.Value = Math.Clamp(percent, 0, 100);
        }

        if (!_paused || force)
        {
            RenderInfo();
            DialogUi.ReplaceText(StatusBox, StatusText());
        }

        // A state change is announced without moving the focus, also while the view is paused (only the text waits); the end of a run is
        // announced and recorded once by UpgradeTrackingUi.
        if (!force && Visible && previous is not null && (previous.State != snapshot.State || previous.Reason != snapshot.Reason)
            && !UpgradeTrackingUi.ShowsMessage(snapshot))
        {
            DialogUi.Announce(StatusBox, Strings.UpgState(snapshot), StateChangeKind(snapshot.State));
        }
    }

    /// <summary>A change while the update is followed: a lost connection or a NAS answering again needs attention; the rest is progress.</summary>
    internal static NoticeKind StateChangeKind(DsmUpgradeState state) =>
        state is DsmUpgradeState.Disconnected or DsmUpgradeState.Reachable ? NoticeKind.Warning : NoticeKind.Progress;

    private void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.ViewResume : Strings.ViewPause;
        _pause.AccessibleName = _paused ? Strings.ViewResumeName : Strings.ViewPauseName;
        if (!_paused)
        {
            RenderTracking(true);
        }
    }

    // ---------------------------------------------------------------- online update

    private async Task CheckOnlineAsync()
    {
        SetStage(Stage.Checking);
        OnlineUpdate? result = null;
        var ok = await RunAsync(async () => result = await Service.CheckOnlineUpdateAsync(Token), ex => OnlineFailureText(ex, download: false));
        DsmStagedUpdate? staged = null;
        if (ok && result is { Available: true })
        {
            staged = await ReadDsmStagedAsync();
            if (IsDisposed)
            {
                return;
            }
        }

        ApplyOnlineCheck(ok ? result : null, staged);
    }

    /// <summary>
    /// Shows the result of an online check: the offer, and whether DSM already downloaded it (internal for tests, which create
    /// the panel without showing it).
    /// </summary>
    internal void ApplyOnlineCheck(OnlineUpdate? online, DsmStagedUpdate? staged)
    {
        _online = online;
        _dsmStaged = online is { Available: true } ? staged : null;
        SetStage(Stage.Idle);
        RenderInfo();
        if (online is not null)
        {
            var outcome = !online.Available ? Strings.UpdOnlineNone
                : _dsmStaged is { IsReady: true } ? Strings.UpdOnlineAvailable(Formatters.OrDash(online.Version)) + " " + Strings.UpdOnlineStagedNote
                : Strings.UpdOnlineAvailable(Formatters.OrDash(online.Version));
            SetStatus(outcome);

            // The outcome of the check the user asked for; it was only in the boxes and NVDA said nothing.
            DialogUi.Announce(StatusBox, outcome);
        }
    }

    /// <summary>
    /// Reads whether DSM already downloaded the update. Best effort: a failed read leaves the state unknown, so the panel
    /// keeps offering the download.
    /// </summary>
    private async Task<DsmStagedUpdate?> ReadDsmStagedAsync()
    {
        try
        {
            return await Service.ReadStagedUpdateAsync(Token);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return null;
        }
    }

    /// <summary>
    /// The message of a failed online check or download (internal for tests). DSM 7.4.1 answers the program's download request
    /// with 103 (no such method); a NAS that cannot be reached is not offered a .pat file, which could not reach it either.
    /// </summary>
    internal static string OnlineFailureText(Exception ex, bool download) => ex switch
    {
        DsmException { Kind: DsmErrorKind.UnsupportedApi } => Strings.UpdOnlineUnsupported,
        DsmException { Kind: DsmErrorKind.ApiError, Code: 103 } when download => Strings.UpdOnlineDownloadUnavailable,
        DsmException { Kind: DsmErrorKind.Network } => Strings.UpdOnlineUnreachable(AdminText.Reason(ex)),
        _ => Strings.UpdOnlineFailed(AdminText.Reason(ex)),
    };

    private async Task DownloadOnlineAsync()
    {
        if (_online is not { Available: true } offer)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _operation = cts;
        _progress.Value = 0;
        ClearCheck();
        SetStage(Stage.Downloading);
        var progress = new Progress<int?>(p =>
        {
            if (p is { } v)
            {
                _progress.Value = Math.Clamp(v, 0, 100);
                if (v >= 100)
                {
                    SetStage(Stage.PreChecking);
                }
                else if (!_paused)
                {
                    SetStatus(StatusText());
                }
            }
        });
        var ok = await RunAsync(
            () => PrepareAsync(() => Service.DownloadOnlineAndPrepareAsync(offer, progress, DsmUpgradeDownloadPolicy.Default, cts.Token)),
            ex => OnlineFailureText(ex, download: true));
        _operation = null;
        _progress.Value = 0;
        _patchPath = null;
        _file.Text = Strings.UpdNoFile;
        Checked(ok);
    }

    // ---------------------------------------------------------------- manual .pat

    private void ChooseFile()
    {
        using var dialog = new OpenFileDialog { Title = Strings.UpdChooseTitle, Filter = Strings.UpdChooseFilter, CheckFileExists = true };
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        if (!string.Equals(Path.GetExtension(dialog.FileName), ".pat", StringComparison.OrdinalIgnoreCase))
        {
            SetStatus(Strings.UpdNotPat);
            MessageBox.Show(FindForm(), Strings.UpdNotPat, Title, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        _patchPath = dialog.FileName;
        ClearCheck();
        _file.Text = dialog.FileName;
        SetStage(Stage.Idle);
        RenderInfo();
        _upload.Focus();
    }

    private async Task UploadAsync()
    {
        if (_patchPath is not { } path)
        {
            return;
        }

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(Token);
        _operation = cts;
        _progress.Value = 0;
        ClearCheck();
        SetStage(Stage.Uploading);
        var progress = new Progress<TransferProgress>(p =>
        {
            if (p.TotalBytes is > 0)
            {
                _progress.Value = (int)Math.Clamp(p.CompletedBytes * 100 / p.TotalBytes.Value, 0, 100);
                if (p.CompletedBytes >= p.TotalBytes.Value)
                {
                    SetStage(Stage.PreChecking);
                }
                else if (!_paused)
                {
                    SetStatus(StatusText());
                }
            }
        });
        var ok = await RunAsync(() => PrepareAsync(() => Service.UploadAndPrepareAsync(path, progress, cts.Token)), ex => Strings.UpdUploadFailed(AdminText.Reason(ex)));
        _operation = null;
        _progress.Value = 0;
        Checked(ok);
    }

    private async Task RecheckAsync()
    {
        if (_staged is not { } staged)
        {
            return;
        }

        ClearCheck();
        _staged = staged;
        SetStage(Stage.PreChecking);
        var ok = await RunAsync(() => PrepareAsync(() => Service.RecheckAsync(staged, Token)), ex => Strings.OperationFailed(AdminText.Reason(ex)));
        Checked(ok);
        if (!ok)
        {
            // A failed read changes nothing on the NAS: the staged update can be checked again.
            _staged = staged;
            UpdateButtons();
        }
    }

    /// <summary>
    /// A plan, or a refusal that is shown in place (not as an error dialog): an unreadable pre-check sends the user to DSM, without any way
    /// to install from here.
    /// </summary>
    private async Task PrepareAsync(Func<Task<DsmUpgradePlan>> prepare)
    {
        try
        {
            ApplyCheck(await prepare(), null);
        }
        catch (DsmUpgradeException ex) when (ex.Issue is DsmUpgradeIssue.PreCheckNotUnderstood or DsmUpgradeIssue.IdentityUnreadable or DsmUpgradeIssue.AlreadyInstalled)
        {
            ApplyCheck(null, ex);
        }
    }

    /// <summary>Records the result of a check (internal for tests, which create the panel without showing it).</summary>
    internal void ApplyCheck(DsmUpgradePlan? plan, DsmUpgradeException? refusal)
    {
        _plan = plan;
        _refusal = plan is null ? refusal : null;
        _staged = plan?.Source ?? refusal?.Staged ?? _staged;
        _stage = plan is not null ? Stage.AwaitingConfirmation : refusal is not null ? Stage.Refused : Stage.Idle;
        UpdateButtons();
    }

    private void ClearCheck()
    {
        _plan = null;
        _refusal = null;
        _staged = null;
    }

    private void Checked(bool ok)
    {
        if (!ok)
        {
            ClearCheck();
            _stage = Stage.Idle;
        }

        SetStage(_stage is Stage.AwaitingConfirmation or Stage.Refused ? _stage : Stage.Idle);
        RenderInfo();
        if (_stage == Stage.AwaitingConfirmation)
        {
            // The focus first, then what DSM's check means: NVDA read only the install button.
            _install.Focus();
            DialogUi.Announce(StatusBox, StatusText());
        }
        else if (_stage == Stage.Refused && _refusal is not null)
        {
            // The refusal is read where the user is; the information box keeps it for review.
            DialogUi.Announce(StatusBox, Strings.UpgIssue(_refusal), NoticeKind.Warning);
            _info.Focus();
        }
    }

    // ---------------------------------------------------------------- install and tracking

    private void Install()
    {
        if (_plan is not { StartAttempted: false } plan || _stage != Stage.AwaitingConfirmation || TrackingRuns)
        {
            return;
        }

        using (var dialog = new FieldsDialog(
            Strings.UpdConfirmTitle,
            [
                new NoteField("text", Strings.UpdConfirmLabel, Strings.UpdConfirmName, Strings.UpgConsequences(plan)),
                new CheckField("read", Strings.UpdConfirmCheck, Strings.UpdConfirmCheckName, false),
            ],
            Strings.UpdConfirmInstall,
            Strings.UpdConfirmInstallName,
            v => FieldCheck.When((bool)v["read"] ? null : Strings.UpdConfirmNeedCheck, "read"),
            acceptIsDefault: false,
            confirmDiscard: false))
        {
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
            {
                return;
            }
        }

        var approval = plan.Approve();
        var started = Session.UpgradeTracking.Start(approval);
        if (started.Refusal == DsmUpgradeStartRefusal.PreviousUncertain && started.Previous is { } previous)
        {
            if (!Confirm(Strings.UpgPreviousUncertainQuestion(previous.Snapshot), Strings.UpgTitle))
            {
                return;
            }

            started = Session.UpgradeTracking.Start(approval, allowOverUncertain: true);
        }

        if (started.Tracker is null)
        {
            var message = Strings.UpgStartRefusal(started.Refusal);
            SetStatus(message);
            DialogUi.ShowError(FindForm(), Title, message);
            return;
        }

        // The plan is used; a new start needs a new check (Ponów kontrolę DSM) and a new confirmation.
        _plan = null;
        _stage = Stage.Idle;
        _paused = false;
        _pause.Text = Strings.ViewPause;
        _pause.AccessibleName = Strings.ViewPauseName;
        _progress.Value = 0;
        RenderTracking(true);
        DialogUi.Announce(StatusBox, Strings.UpgStartRequested);
        StatusBox.Focus();
    }

    private void StopTracking()
    {
        if (Session.UpgradeTracking.StopTracking())
        {
            RenderTracking(true);
        }
    }

    private void CheckResult()
    {
        if (Session.UpgradeTracking.CheckAgain())
        {
            RenderTracking(true);
            StatusBox.Focus();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _refresh.Stop();
            _refresh.Dispose();
        }

        base.Dispose(disposing);
    }
}
