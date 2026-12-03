using DsmAccess.Core.Networking;
using DsmAccess.Core.VirtualMachines;

namespace DsmAccess.WinForms;

/// <summary>Virtual Machine Manager: inventory and power actions. Refreshes every 5 s.</summary>
internal sealed class VmmForm : ModuleFormBase
{
    private readonly VirtualMachineService _service;
    private readonly ModuleAction _start;
    private readonly ModuleAction _shutdown;
    private readonly ModuleAction _forceOff;
    private readonly ModuleAction _restart;
    private readonly ModuleAction _info;
    private IReadOnlyList<VirtualMachine> _machines = [];
    private int _generation;

    public VmmForm(AppSession session)
        : base(
            session, Strings.VmTitle, new Size(1120, 620), 5, Strings.VmLoading, Strings.ApSearchLabel(Strings.VmSearchWhat), Strings.VmSearchName,
            Strings.VmListLabel, Strings.VmListName, Strings.VmListDescription, false,
            (Strings.VmColName, 200), (Strings.VmColState, 130), (Strings.VmColCpu, 120), (Strings.VmColMemory, 100), (Strings.VmColIp, 130),
            (Strings.VmColStorage, 120), (Strings.VmColAutoStart, 80), (Strings.VmColDescription, 200))
    {
        _service = new VirtualMachineService(session.Transport);
        ColumnSorter.SetNumeric(List, 2, i => (i.Tag as VirtualMachine)?.VCpuCount);
        ColumnSorter.SetNumeric(List, 3, i => (i.Tag as VirtualMachine)?.MemoryBytes ?? -1);

        _start = new ModuleAction(Strings.VmStart, Strings.VmStartName, () => PowerAsync(VirtualMachinePowerAction.PowerOn));
        _shutdown = new ModuleAction(Strings.VmShutdown, Strings.VmShutdownName, () => PowerAsync(VirtualMachinePowerAction.Shutdown));
        _forceOff = new ModuleAction(Strings.VmForceOff, Strings.VmForceOffName, ForceOffAsync);
        _restart = new ModuleAction(Strings.VmRestart, Strings.VmRestartName, RestartAsync, Strings.VmRestartDescription);
        _info = new ModuleAction(Strings.VmInfo, Strings.VmInfoName, ShowInfo, shortcut: "Enter");
        List.ItemActivate += async (_, _) => await _info.InvokeAsync();

        // Three primary actions; restart and forced power-off are in the Actions menu and the context menu.
        Compose([_start, _shutdown, _info], [_restart, _forceOff]);
    }

    private VirtualMachine? Selected() => List.SelectedItems.Count == 1 ? List.SelectedItems[0].Tag as VirtualMachine : null;

    protected override void UpdateActionStates()
    {
        var vm = Selected();
        var count = List.SelectedItems.Count;
        var ready = vm is not null && !Busy;
        Gate(_start, ready && vm!.CanStart, count, true, Strings.VmReasonCannotStart);
        Gate(_shutdown, ready && vm!.CanStop, count, true, Strings.VmReasonNotRunning);
        Gate(_restart, ready && vm!.CanStop, count, true, Strings.VmReasonNotRunning);
        Gate(_forceOff, ready && vm!.CanStop, count, true, Strings.VmReasonNotRunning);
        _info.Set(vm is not null, Strings.ApReasonSelectOne);
    }

    protected override void OnSearchChanged() => Populate(reorder: true);

    protected override async Task RefreshAsync(bool manual)
    {
        var generation = ++_generation;
        var machines = await TryLoadAsync(token => _service.ListAsync(token), LoadFailureReason);
        if (machines is null || generation != _generation || IsDisposed)
        {
            return;
        }

        _machines = machines;
        Populate(reorder: manual);
        if (manual)
        {
            FocusAfterManualLoad();
        }

        SetStatus(_machines.Count == 0 ? Strings.VmNoMachines : Strings.VmSummary(_machines.Count, _machines.Count(m => m.IsRunning)), manual ? NoticeKind.Result : null);
    }

    /// <summary>
    /// On a NAS whose Virtual Machine Manager had no cluster yet (DSM's own client read "exist: false"), the guest list
    /// answered error 402 at every refresh and the window showed only the code. The text now says what the code meant there; that 402 always
    /// means an unconfigured VMM is not proven, so the text says "may".
    /// </summary>
    internal static string? LoadFailureReason(Exception ex) =>
        ex is DsmException { Kind: DsmErrorKind.ApiError, Code: 402 } ? Strings.VmListRefused : null;

    /// <summary>
    /// Whether <paramref name="machine"/> matches the search box: its name, its state as the list shows it in the interface language, its
    /// description or its storage. DSM's own state code ("running") is not searched, because the list never shows it.
    /// </summary>
    internal static bool MatchesSearch(VirtualMachine machine, string query) =>
        Matches(machine.Name, query) || Matches(Strings.VmStatus(machine.Status), query) || Matches(machine.Description, query)
        || Matches(machine.StorageName, query);

    private void Populate(bool reorder)
    {
        var query = Search.Text.Trim();
        var rows = _machines
            .Where(m => MatchesSearch(m, query))
            .Select(m => new GridRow(
                m.Id,
                [
                    m.Name,
                    Strings.VmStatus(m.Status),
                    m.VCpuCount > 0 ? m.VCpuCount.ToString() : Formatters.Dash,
                    Formatters.BinaryBytes(m.MemoryBytes),
                    Formatters.OrDash(m.IpAddress),
                    Formatters.OrDash(m.StorageName),
                    m.AutoRun ? Strings.ApYes : Strings.ApNo,
                    Formatters.OrDash(m.Description),
                ],
                m)).ToList();
        ListSync.Apply(List, rows, reorder);
        UpdateButtons();
    }

    private async Task PowerAsync(VirtualMachinePowerAction action)
    {
        if (Selected() is not { } vm)
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.PerformAsync(vm.Id, action, Token);
                return action == VirtualMachinePowerAction.PowerOn ? Strings.VmStartRequested(vm.Name) : Strings.VmShutdownRequested(vm.Name);
            },
            ex => Strings.OperationFailedFor(vm.Name, Err(ex)));
    }

    private async Task ForceOffAsync()
    {
        if (Selected() is not { } vm)
        {
            return;
        }

        if (!ConfirmDestructive(Strings.VmForceTitle, Strings.VmForceMessage(vm.Name), Strings.VmForceAction(vm.Name)))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                await _service.PerformAsync(vm.Id, VirtualMachinePowerAction.PowerOff, Token);
                return Strings.VmForceRequested(vm.Name);
            },
            ex => Strings.OperationFailedFor(vm.Name, Err(ex)));
    }

    private async Task RestartAsync()
    {
        if (Selected() is not { } vm)
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                var restarted = await _service.RestartAsync(vm.Id, TimeSpan.FromMinutes(3), TimeSpan.FromSeconds(3), Token);
                return restarted ? Strings.VmRestarted(vm.Name) : Strings.VmRestartTimeout(vm.Name);
            },
            ex => Strings.OperationFailedFor(vm.Name, Err(ex)));
    }

    private void ShowInfo()
    {
        if (Selected() is not { } vm)
        {
            SetStatus(Strings.ApNothingSelected);
            return;
        }

        using var dialog = new InfoForm(Strings.VmInfoTitle(vm.Name), Strings.VmInfoLabel, Strings.VmDetails(vm));
        dialog.ShowDialog(this);
    }
}
