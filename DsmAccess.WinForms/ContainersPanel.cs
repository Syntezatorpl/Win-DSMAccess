using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Containers tab: list with live CPU and memory, lifecycle actions, details and the terminal.</summary>
internal sealed class ContainersPanel : ContainerPanel
{
    private readonly TextBox _search = new();
    private readonly ListView _list;
    private readonly Button _start;
    private readonly Button _stop;
    private readonly Button _restart;
    private readonly Button _forceStop;
    private readonly Button _reset;
    private readonly Button _delete;
    private readonly Button _details;
    private readonly Button _terminal;
    private readonly Button _refresh;
    private readonly Button _new;
    private readonly Button _duplicate;
    private readonly Button _settings;
    private readonly Button _export;
    private IReadOnlyList<ContainerItem> _items = [];
    private int _generation;

    public ContainersPanel(AppSession session)
        : base(session)
    {
        _search.AccessibleName = Strings.CtSearchName;
        _search.AccessibleDescription = Strings.CtSearchDescription;
        _search.Dock = DockStyle.Fill;
        _list = DialogUi.Table(
            Strings.CtListName, null, false,
            (Strings.CtColContainer, 220), (Strings.CtColStatus, 110), (Strings.CtColImage, 260), (Strings.CtColCpu, 90), (Strings.CtColMemory, 100));
        ColumnSorter.SetNumeric(_list, 3, i => (i.Tag as ContainerItem)?.CpuPercent);
        ColumnSorter.SetNumeric(_list, 4, i => (i.Tag as ContainerItem)?.MemoryBytes);

        _start = DialogUi.Action(Strings.CtStart, Strings.CtStartName);
        _stop = DialogUi.Action(Strings.CtStop, Strings.CtStopName);
        _restart = DialogUi.Action(Strings.CtRestart, Strings.CtRestartName);
        _forceStop = DialogUi.Action(Strings.CtForceStop, Strings.CtForceStopName, Strings.CtForceStopDescription);
        _reset = DialogUi.Action(Strings.CtReset, Strings.CtResetName, Strings.CtResetDescription);
        _delete = DialogUi.Action(Strings.CtDelete, Strings.CtDeleteName, Strings.CtDeleteDescription);
        _details = DialogUi.Action(Strings.CtDetails, Strings.CtDetailsName);
        _terminal = DialogUi.Action(Strings.CtTerminal, Strings.CtTerminalName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _new = DialogUi.Action(Strings.CtNewContainer, Strings.CtNewContainerName);
        _duplicate = DialogUi.Action(Strings.CtDuplicate, Strings.CtDuplicateName);
        _settings = DialogUi.Action(Strings.CtSettings, Strings.CtSettingsName);
        _export = DialogUi.Action(Strings.CtExportSettings, Strings.CtExportSettingsName, Strings.CtExportSettingsDescription);
        _new.Click += async (_, _) => await NewAsync();
        _duplicate.Click += async (_, _) => await DuplicateAsync();
        _settings.Click += async (_, _) => await SettingsAsync();
        _export.Click += async (_, _) => await ExportAsync();
        var toggle = EnableAutoRefresh();

        _start.Click += async (_, _) => await ControlAsync(ContainerAction.Start);
        _stop.Click += async (_, _) => await ControlAsync(ContainerAction.Stop);
        _restart.Click += async (_, _) => await ControlAsync(ContainerAction.Restart);
        _forceStop.Click += async (_, _) => await ForceStopAsync();
        _reset.Click += async (_, _) => await ResetAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _details.Click += (_, _) => ShowDetails();
        _terminal.Click += (_, _) => OpenTerminal();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);
        _search.TextChanged += (_, _) => Populate(reorder: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ItemActivate += (_, _) => ShowDetails();
        _list.ContextMenuStrip = BuildContextMenu(
            (Strings.CtStart, _start), (Strings.CtStop, _stop), (Strings.CtRestart, _restart), (Strings.CtForceStop, _forceStop), (Strings.CtReset, _reset),
            (Strings.CtDelete, _delete), (Strings.CtDuplicate, _duplicate), (Strings.CtSettings, _settings), (Strings.CtExportSettings, _export), (Strings.CtDetails, _details), (Strings.CtTerminal, _terminal));

        var buttons = DialogUi.ButtonRow(_new, _start, _stop, _restart, _forceStop, _reset, _delete, _duplicate, _settings, _export, _details, _terminal, _refresh, toggle);
        Arrange(
            _list, DialogUi.Caption(Strings.CtSearchLabel), _search, DialogUi.Caption(Strings.CtListLabel), _list, DialogUi.Caption(Strings.CtStatusLabel), StatusBox, buttons);
        UpdateButtons();
    }

    public override string Title => Strings.CtTabContainers;

    public override void FocusMain() => _list.Select();

    private ContainerItem? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as ContainerItem : null;

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        var c = Selected();
        var ready = c is not null && !Busy;
        _start.Enabled = ready && !c!.IsRunning;
        _stop.Enabled = ready && c!.IsRunning;
        _restart.Enabled = ready && c!.IsRunning;
        _forceStop.Enabled = ready && c!.IsRunning;
        _reset.Enabled = ready;
        _delete.Enabled = ready;
        _details.Enabled = c is not null;
        _terminal.Enabled = c is { IsRunning: true };
        _refresh.Enabled = !Busy;
        _new.Enabled = !Busy;
        _duplicate.Enabled = ready;
        _settings.Enabled = ready;
        _export.Enabled = ready;
    }

    protected override async Task RefreshAsync(bool manual)
    {
        var generation = ++_generation;
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabContainers));
        }

        var items = await TryLoadAsync(token => Service.ListContainersAsync(token));
        if (items is null || generation != _generation || IsDisposed)
        {
            return;
        }

        _items = items;
        Populate(reorder: manual);
        if (manual)
        {
            ListSync.FocusInitial(_list); // a refresh keeps the user's row; only the first display selects one
        }

        var running = items.Count(i => i.IsRunning);
        SetStatus(items.Count == 0 ? Strings.CtNoContainers : Strings.CtSummary(items.Count, running));
    }

    private void Populate(bool reorder)
    {
        var query = _search.Text.Trim();
        var rows = _items
            .Where(c => Matches(c.Name, query) || Matches(c.Status, query) || Matches(c.Image ?? string.Empty, query))
            .Select(c => new GridRow(
                c.Id,
                [
                    c.Name,
                    c.IsRunning ? Strings.CtRunning : Strings.CtStopped,
                    Formatters.OrDash(c.Image),
                    c.IsRunning && c.CpuPercent is { } cpu ? Formatters.Percent(cpu, 1) : Formatters.Dash,
                    Formatters.BinaryBytes(c.MemoryBytes),
                ],
                c)).ToList();
        ListSync.Apply(_list, rows, reorder);
        UpdateButtons();
    }

    private async Task ControlAsync(ContainerAction action)
    {
        if (Selected() is not { } c)
        {
            SetStatus(Strings.CtNothingSelected);
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.ControlAsync(c.Name, action, Token);
                return action switch
                {
                    ContainerAction.Start => Strings.CtStartedOk(c.Name),
                    ContainerAction.Stop => Strings.CtStoppedOk(c.Name),
                    _ => Strings.CtRestartedOk(c.Name),
                };
            },
            ex => Strings.OperationFailedFor(c.Name, Err(ex)));
    }

    private async Task ForceStopAsync()
    {
        if (Selected() is not { } c)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.CtForceConfirmTitle(c.Name), Strings.CtForceConfirm(c.Name), Strings.CtForceStopButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.ForceStopAsync(c.Name, Token);
                return Strings.CtForceStoppedOk(c.Name);
            },
            ex => Strings.OperationFailedFor(c.Name, Err(ex)));
    }

    private async Task ResetAsync()
    {
        if (Selected() is not { } c)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.CtResetConfirmTitle(c.Name), Strings.CtResetConfirm(c.Name), Strings.CtResetButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.DeleteAsync(c.Name, preserveProfile: true, Token);
                return Strings.CtResetOk(c.Name);
            },
            ex => Strings.OperationFailedFor(c.Name, Err(ex)));
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { } c)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.CtDeleteConfirmTitle(c.Name), Strings.CtDeleteConfirm(c.Name), Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await Service.DeleteAsync(c.Name, preserveProfile: false, Token);
                return Strings.CtDeletedOk(c.Name);
            },
            ex => Strings.OperationFailedFor(c.Name, Err(ex)));
    }

    private async Task NewAsync()
    {
        if (Busy)
        {
            return;
        }

        using var dialog = new ContainerCreateForm(Session);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: false);
        SetStatus(Strings.CtCreatedOk(dialog.CreatedName));
    }

    private async Task DuplicateAsync()
    {
        if (Selected() is not { } c)
        {
            return;
        }

        using var dialog = new FieldsDialog(
            Strings.CtDuplicateTitle(c.Name),
            [
                new NoteField("note", Strings.CtDuplicateNoteLabel, Strings.CtDuplicateNoteName, Strings.CtDuplicateMessage),
                new TextField("name", Strings.CtDuplicateNameLabel, Strings.CtDuplicateNameName, c.Name + "-copy"),
            ],
            Strings.CtDuplicate,
            Strings.CtDuplicateName,
            v => FieldCheck.When(((string)v["name"]).Trim().Length == 0 ? Strings.CtDuplicateNeedName : null, "name"),
            commit: Commit((v, token) => Service.DuplicateContainerAsync(c.Name, ((string)v["name"]).Trim(), token), ex => Strings.CtDuplicateFailed(c.Name, Err(ex)), _ => "name"));
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        await AfterSavedAsync(Strings.CtDuplicatedOk(dialog.GetText("name").Trim()));
    }

    private async Task SettingsAsync()
    {
        if (Selected() is not { } c || Busy)
        {
            return;
        }

        using var dialog = new ContainerSettingsForm(Session, c.Name);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: false);
        SetStatus(Strings.CtSettingsSaved(dialog.SavedName));
    }

    private async Task ExportAsync()
    {
        if (Selected() is not { } c)
        {
            return;
        }

        using var picker = new NasFolderPickerForm(Session, "/docker", allowCreate: false);
        if (picker.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var folder = picker.SelectedPath;
        await RunAsync(
            async () =>
            {
                await Service.ExportContainerProfileAsync(c.Name, folder, Token);
                return Strings.CtExportedOk(folder.TrimEnd('/') + "/" + c.Name + ".syno.json");
            },
            ex => Strings.OperationFailedFor(c.Name, Err(ex)));
    }

    private void ShowDetails()
    {
        if (Selected() is not { } c)
        {
            SetStatus(Strings.CtNothingSelected);
            return;
        }

        using var dialog = new ContainerDetailsForm(Session, c);
        dialog.ShowDialog(FindForm());
    }

    private void OpenTerminal()
    {
        if (Selected() is not { IsRunning: true } c)
        {
            return;
        }

        using var dialog = new ContainerTerminalForm(Session, c.Name);
        dialog.ShowDialog(FindForm());
    }
}
