using DsmAccess.Core.UsbCopy;

namespace DsmAccess.WinForms;

/// <summary>
/// USB Copy: tasks with status, run / cancel, create and edit (settings, trigger, filter), enable / disable, delete,
/// global settings and the log. Polls every 3 s only while a task is active and automatic refresh is not paused.
/// </summary>
internal sealed class UsbCopyForm : ModuleFormBase
{
    private readonly UsbCopyService _service;
    private readonly ModuleAction _create;
    private readonly ModuleAction _run;
    private readonly ModuleAction _stop;
    private readonly ModuleAction _settings;
    private readonly ModuleAction _trigger;
    private readonly ModuleAction _filter;
    private readonly ModuleAction _enable;
    private readonly ModuleAction _disable;
    private readonly ModuleAction _delete;
    private readonly ModuleAction _log;
    private readonly ModuleAction _global;
    private IReadOnlyList<UsbCopyTask> _tasks = [];
    private int _generation;

    public UsbCopyForm(AppSession session)
        : base(
            session, Strings.UsTitle, new Size(1200, 640), 3, Strings.UsLoading, Strings.ApSearchLabel(Strings.UsSearchWhat), Strings.UsSearchName,
            Strings.UsListLabel, Strings.UsListName, Strings.UsListDescription, false,
            (Strings.UsColName, 170), (Strings.UsColKind, 200), (Strings.UsColState, 130), (Strings.UsColSource, 160), (Strings.UsColDestination, 180),
            (Strings.UsColStrategy, 130), (Strings.UsColLastRun, 170))
    {
        _service = new UsbCopyService(session.Transport);
        ColumnSorter.SetNumeric(List, 6, i => (i.Tag as UsbCopyTask)?.LatestFinishTime?.ToUnixTimeSeconds() ?? -1);

        _create = new ModuleAction(Strings.UsCreate, Strings.UsCreateName, CreateAsync, null, ActionScope.Window, "Ctrl+Shift+N");
        _run = new ModuleAction(Strings.UsRun, Strings.UsRunName, RunTaskAsync);
        _stop = new ModuleAction(Strings.UsStop, Strings.UsStopName, () => SimpleAsync(t => _service.CancelAsync(t.Id, Token), Strings.UsCancelRequested, Strings.UsActionCancel));
        _settings = new ModuleAction(Strings.UsSettings, Strings.UsSettingsName, EditSettingsAsync, shortcut: "Enter");
        _trigger = new ModuleAction(Strings.UsTrigger, Strings.UsTriggerName, EditTriggerAsync);
        _filter = new ModuleAction(Strings.UsFilter, Strings.UsFilterName, EditFilterAsync);
        _enable = new ModuleAction(Strings.UsEnable, Strings.UsEnableName, EnableAsync);
        _disable = new ModuleAction(Strings.UsDisable, Strings.UsDisableName, () => SimpleAsync(t => _service.DisableAsync(t.Id, Token), Strings.UsDisabled, Strings.UsActionDisable));
        _delete = new ModuleAction(Strings.UsDelete, Strings.UsDeleteName, DeleteAsync);
        _log = new ModuleAction(Strings.UsLogButton, Strings.UsLogButtonName, OpenLog, scope: ActionScope.Window);
        _global = new ModuleAction(Strings.UsGlobal, Strings.UsGlobalName, GlobalSettingsAsync, scope: ActionScope.Window);

        List.ItemActivate += async (_, _) => await _settings.InvokeAsync();
        KeyDown += async (_, e) =>
        {
            if (e is { Control: true, Shift: true, KeyCode: Keys.N })
            {
                e.Handled = true;
                await _create.InvokeAsync();
            }
        };

        // Four primary actions instead of eleven buttons; the trigger, filter, enabling, deletion, log and global settings are in the
        // Actions menu and the context menu.
        Compose([_run, _stop, _settings, _create], [_trigger, _filter, _enable, _disable, _delete, _log, _global]);
    }

    /// <summary>Polling runs only while at least one task is active.</summary>
    protected override bool PollWanted => _tasks.Any(t => t.IsActive);

    private UsbCopyTask? Selected() => List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag as UsbCopyTask : null;

    protected override void UpdateActionStates()
    {
        var t = Selected();
        var count = List.SelectedItems.Count;
        var ready = t is not null && !Busy;
        var editable = ready && !t!.IsActive;
        Gate(_create, !Busy, 1, false, Strings.ApReasonBusy);
        Gate(_run, ready && t!.CanRun, count, true, Strings.UsReasonCannotRun);
        Gate(_stop, ready && t!.CanCancel, count, true, Strings.UsReasonNotRunning);
        Gate(_settings, editable, count, true, Strings.UsEditBlocked);
        Gate(_trigger, editable, count, true, Strings.UsEditBlocked);
        Gate(_filter, editable, count, true, Strings.UsEditBlocked);
        Gate(_enable, ready && t!.CanEnable, count, true, Strings.UsReasonCannotEnable);
        Gate(_disable, ready && t!.CanDisable, count, true, Strings.UsReasonCannotDisable);
        Gate(_delete, ready && t!.CanDelete, count, true, Strings.UsReasonCannotDelete);
        Gate(_log, !Busy, 1, false, Strings.ApReasonBusy);
        Gate(_global, !Busy, 1, false, Strings.ApReasonBusy);
    }

    protected override void OnSearchChanged() => Populate(reorder: true);

    protected override async Task RefreshAsync(bool manual)
    {
        var generation = ++_generation;
        var tasks = await TryLoadAsync(token => _service.ListAsync(token));
        if (tasks is null || generation != _generation || IsDisposed)
        {
            return;
        }

        _tasks = tasks;
        Populate(reorder: manual);
        if (manual)
        {
            FocusAfterManualLoad();
        }

        SetStatus(_tasks.Count == 0 ? Strings.UsNoTasks : Strings.UsSummary(_tasks.Count, _tasks.Count(t => t.IsActive)), manual ? NoticeKind.Result : null);
    }

    private void Populate(bool reorder)
    {
        var query = Search.Text.Trim();
        var rows = _tasks
            .Where(t => Matches(t.Name, query) || Matches(t.SourcePath, query) || Matches(t.DestinationPath, query) || Matches(Strings.UsStatus(t.Status), query))
            .Select(t => new GridRow(
                t.Id.ToString(),
                [
                    t.Name,
                    Strings.UsType(t.Type),
                    Strings.UsStatus(t.Status),
                    t.SourcePath,
                    t.DestinationPath,
                    Strings.UsStrategy(t.CopyStrategy),
                    t.LatestFinishTime is { } f ? Formatters.DateShort(f.LocalDateTime) : Formatters.Dash,
                ],
                t)).ToList();
        ListSync.Apply(List, rows, reorder);
        UpdateButtons();
    }

    private async Task SimpleAsync(Func<UsbCopyTask, Task> call, Func<string, string> success, string action)
    {
        if (Selected() is not { } task)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await call(task);
                return success(task.Name);
            },
            ex => Strings.UsFailedWhile(action, Strings.UsError(ex)));
    }

    private async Task RunTaskAsync()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        // Mirror and delete-source tasks remove files: the default and Esc button is the safe one. An unknown mode or an unreadable
        // delete-source flag asks too.
        if (task.RunIsHighImpact
            && !ConfirmDestructive(
                Strings.UsRunTitle,
                task.CopyStrategy == UsbCopyStrategies.Mirror ? Strings.UsRunMirrorMessage(task.Name)
                    : task.RemoveSourceFile == true ? Strings.UsRunMoveMessage(task.Name)
                    : Strings.UsRunUnknownMessage(task.Name),
                Strings.UsRunAction))
        {
            return;
        }

        await SimpleAsync(t => _service.RunAsync(t.Id, Token), Strings.UsStarted, Strings.UsActionRun);
    }

    private async Task EnableAsync()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        // The default task needs a destination folder first: open the settings editor, which saves and then enables.
        if (string.IsNullOrWhiteSpace(task.DestinationPath))
        {
            await EditSettingsAsync();
            return;
        }

        await SimpleAsync(t => _service.EnableAsync(t.Id, Token), Strings.UsEnabled, Strings.UsActionEnable);
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } task)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.UsDeleteTitle, Strings.UsDeleteMessage(task.Name), Strings.UsDeleteAction))
        {
            return;
        }

        await SimpleAsync(t => _service.DeleteAsync(t.Id, Token), Strings.UsDeleted, Strings.UsActionDelete);
    }

    // ---------------------------------------------------------------- editors

    private async Task<IReadOnlyList<UsbCopyShare>?> LoadSharesAsync()
    {
        try
        {
            return await _service.ListSharesAsync(Token);
        }
        catch (Exception ex) when (!Core.Networking.DsmException.IsCancellation(ex) && !IsDisposed)
        {
            ShowError(Strings.UsFailedWhile(Strings.UsActionLoad, Strings.UsError(ex)));
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<UsbCopyDetails?> LoadDetailsAsync(UsbCopyTask task)
    {
        SetStatus(Strings.UsLoadingTask, NoticeKind.Progress);
        try
        {
            return await _service.GetDetailsAsync(task.Id, Token);
        }
        catch (Exception ex) when (!Core.Networking.DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var message = Strings.UsFailedWhile(Strings.UsActionLoad, Strings.UsError(ex));
            SetStatus(message);
            ShowError(message);
            return null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void ShowError(string message) => DialogUi.ShowError(this, Text, message);

    private async Task CreateAsync()
    {
        if (Busy)
        {
            return;
        }

        SetBusy(true);
        var shares = await LoadSharesAsync();
        SetBusy(false);
        if (shares is null)
        {
            return;
        }

        using var editor = new UsbCopyTaskEditorForm(Session, shares, null);
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Creation is not { } creation)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.CreateAsync(creation, Token);
                return Strings.UsCreated(creation.Name);
            },
            ex => Strings.UsFailedWhile(Strings.UsActionCreate, Strings.UsError(ex)));
        await RefreshAsync(manual: true);
    }

    private async Task EditSettingsAsync()
    {
        if (Selected() is not { IsActive: false } task || Busy)
        {
            return;
        }

        SetBusy(true);
        var details = await LoadDetailsAsync(task);
        var shares = details is null ? null : await LoadSharesAsync();
        SetBusy(false);
        if (details is null || shares is null)
        {
            return;
        }

        // The editor writes every field back: a direction, mode or setting it cannot represent would be saved as a default.
        if (details.Task.EditBlocker is { } unsupported)
        {
            var message = Strings.UsEditUnsupported(details.Task.Name, unsupported);
            SetStatus(message);
            ShowError(message);
            return;
        }

        using var editor = new UsbCopyTaskEditorForm(Session, shares, details);
        if (editor.ShowDialog(this) != DialogResult.OK || editor.Settings is not { } settings)
        {
            return;
        }

        var enableAfter = editor.SaveAndEnable;
        await RunAsync(
            async () =>
            {
                await _service.SaveSettingsAsync(settings, Token);
                if (!enableAfter)
                {
                    return Strings.UsUpdated(settings.Name);
                }

                try
                {
                    await _service.EnableAsync(settings.Id, Token);
                    return Strings.UsSavedAndEnabled(settings.Name);
                }
                catch (Exception ex) when (!Core.Networking.DsmException.IsCancellation(ex))
                {
                    return Strings.UsSavedNotEnabled(Strings.UsError(ex));
                }
            },
            ex => Strings.UsFailedWhile(Strings.UsActionSave, Strings.UsError(ex)));
    }

    private async Task EditTriggerAsync()
    {
        if (Selected() is not { IsActive: false } task || Busy)
        {
            return;
        }

        SetBusy(true);
        var details = await LoadDetailsAsync(task);
        SetBusy(false);
        if (details is null)
        {
            return;
        }

        var isDefault = task.IsDefaultTask == true;
        var edited = UsbCopyTriggerDialog.Edit(this, task.Name, details.Trigger, showRunWhenPlugIn: !isDefault, showSchedule: !isDefault);
        if (edited is null)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.SaveTriggerAsync(task.Id, edited, Token);
                return Strings.UsTriggerUpdated(task.Name);
            },
            ex => Strings.UsFailedWhile(Strings.UsActionTrigger, Strings.UsError(ex)));
    }

    private async Task EditFilterAsync()
    {
        if (Selected() is not { IsActive: false } task || Busy)
        {
            return;
        }

        SetBusy(true);
        var details = await LoadDetailsAsync(task);
        SetBusy(false);
        if (details is null)
        {
            return;
        }

        using var dialog = new UsbCopyFilterForm(task.Name, details.Filter);
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var filter = dialog.Result;
        await RunAsync(
            async () =>
            {
                await _service.SaveFilterAsync(task.Id, filter, Token);
                return Strings.UsFilterUpdated(task.Name);
            },
            ex => Strings.UsFailedWhile(Strings.UsActionFilter, Strings.UsError(ex)));
    }

    private void OpenLog()
    {
        using var dialog = new UsbCopyLogForm(_service);
        dialog.ShowDialog(this);
    }

    private async Task GlobalSettingsAsync()
    {
        if (Busy)
        {
            return;
        }

        SetBusy(true);
        SetStatus(Strings.UsGlobalLoading, NoticeKind.Progress);
        UsbCopyGlobalSettings settings;
        IReadOnlyList<string> volumes;
        try
        {
            var settingsTask = _service.GetGlobalSettingsAsync(Token);
            var volumesTask = _service.ListVolumesAsync(Token);
            await Task.WhenAll(settingsTask, volumesTask);
            settings = settingsTask.Result;
            volumes = volumesTask.Result;
        }
        catch (Exception ex) when (!Core.Networking.DsmException.IsCancellation(ex) && !IsDisposed)
        {
            SetBusy(false);
            ShowError(Strings.CtLoadFailed(Strings.UsError(ex)));
            return;
        }
        catch (Exception)
        {
            return;
        }

        SetBusy(false);
        var paths = volumes.Append(settings.RepoVolumePath).Distinct().OrderBy(p => p, Core.Common.NaturalComparer.Instance).ToList();
        // The form stays open while the request runs; the question about moving the repository is asked from the form itself and "no" keeps every value.
        FieldsDialog? self = null;
        UsbCopyGlobalSettings? saved = null;
        using var dialog = new FieldsDialog(
            Strings.UsGlobalTitle,
            [
                new ChoiceField("volume", Strings.UsVolumeLabel, Strings.UsVolumeName, paths.Select(Strings.UsVolumeText).ToArray(), Math.Max(0, paths.IndexOf(settings.RepoVolumePath)), Strings.UsVolumeHint),
                new NumberField("count", Strings.UsLogCountLabel, Strings.UsLogCountName, UsbCopyGlobalSettings.MinLogEntries, UsbCopyGlobalSettings.MaxLogEntries, settings.LogRotateCount),
                new CheckField("beep", Strings.UsBeepLabel, Strings.UsBeepName, settings.BeepOnTaskStartEnd),
            ],
            Strings.ApSave,
            Strings.ApSaveName,
            v => FieldCheck.When((int)v["count"] is < UsbCopyGlobalSettings.MinLogEntries or > UsbCopyGlobalSettings.MaxLogEntries ? Strings.UsLogCountRange : null, "count"),
            commit: async (values, stop) =>
            {
                var updated = new UsbCopyGlobalSettings(paths[(int)values["volume"]], (int)values["count"], (bool)values["beep"]);
                if (updated.RepoVolumePath != settings.RepoVolumePath
                    && !ConfirmDialog.Confirm(self!, Strings.UsMoveTitle, Strings.UsMoveMessage(settings.RepoVolumePath, updated.RepoVolumePath), Strings.UsMoveAction, destructive: true))
                {
                    return SaveOutcome.Declined("volume");
                }

                using var linked = CancellationTokenSource.CreateLinkedTokenSource(Token, stop);
                var outcome = await SaveOutcome.RunAsync(() => _service.SaveGlobalSettingsAsync(updated, linked.Token), ex => Strings.OperationFailed(Strings.UsError(ex)));
                if (outcome.State == SaveState.Saved)
                {
                    saved = updated;
                }

                return outcome;
            });
        self = dialog;
        if (dialog.ShowDialog(this) != DialogResult.OK || saved is null)
        {
            return;
        }

        await AfterSavedAsync(Strings.UsGlobalSaved);
    }
}
