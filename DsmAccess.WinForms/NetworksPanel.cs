using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>Networks: list, create and remove. DSM answers success even when a removal was refused; that is detected and shown.</summary>
internal sealed class NetworksPanel : ContainerPanel
{
    private readonly ListView _list;
    private readonly Button _create;
    private readonly Button _delete;
    private readonly Button _refresh;
    private readonly Button _manage;
    private IReadOnlyList<DockerNetwork> _networks = [];

    public NetworksPanel(AppSession session)
        : base(session)
    {
        _list = DialogUi.Table(
            Strings.CtNetworksListName, null, false,
            (Strings.CtColNetwork, 160), (Strings.CtColDriver, 90), (Strings.CtColSubnet, 150), (Strings.CtColGateway, 130), (Strings.CtColIpv6, 90), (Strings.CtColContainers, 260));
        _create = DialogUi.Action(Strings.CtNetworkCreate, Strings.CtNetworkCreateName);
        _delete = DialogUi.Action(Strings.CtDelete, Strings.CtNetworkDeleteName);
        _refresh = DialogUi.Action(Strings.CtRefresh, Strings.CtRefreshName);
        _manage = DialogUi.Action(Strings.CtNetManage, Strings.CtNetManageName);
        _manage.Click += async (_, _) => await ManageAsync();

        _create.Click += async (_, _) => await CreateAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _refresh.Click += async (_, _) => await RefreshAsync(manual: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ContextMenuStrip = BuildContextMenu((Strings.CtNetManage, _manage), (Strings.CtDelete, _delete));

        Arrange(
            _list, DialogUi.Caption(Strings.CtNetworksListLabel), _list, DialogUi.Caption(Strings.CtStatusLabel), StatusBox,
            DialogUi.ButtonRow(_create, _manage, _delete, _refresh));
        UpdateButtons();
    }

    public override string Title => Strings.CtTabNetworks;

    public override void FocusMain() => _list.Select();

    private DockerNetwork? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as DockerNetwork : null;

    protected override void OnBusyChanged() => UpdateButtons();

    private void UpdateButtons()
    {
        _create.Enabled = !Busy;
        _manage.Enabled = !Busy && Selected() is not null;
        _delete.Enabled = !Busy && Selected() is { IsBuiltIn: false };
        _refresh.Enabled = !Busy;
    }

    protected override async Task RefreshAsync(bool manual)
    {
        if (manual)
        {
            SetStatus(Strings.CtLoading(Strings.CtTabNetworks));
        }

        var networks = await TryLoadAsync(token => Service.ListNetworksAsync(token));
        if (networks is null || IsDisposed)
        {
            return;
        }

        _networks = networks;
        var rows = networks.Select(n => new GridRow(
            n.Id,
            [
                n.Name, Formatters.OrDash(n.Driver), Formatters.OrDash(n.Subnet), Formatters.OrDash(n.Gateway), n.Ipv6 ? Strings.CtEnabled : Strings.CtDisabled,
                n.Containers.Count > 0 ? string.Join(", ", n.Containers) : Formatters.Dash,
            ],
            n)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        if (manual)
        {
            ListSync.FocusInitial(_list);
        }

        UpdateButtons();
        SetStatus(Strings.CtNetworksSummary(networks.Count));
    }

    /// <summary>The "new network" form; it stays open while the request runs, so a refusal (a taken name, an address DSM rejects) keeps every value.</summary>
    internal FieldsDialog CreateDialog()
    {
        var existing = _networks.Select(n => n.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var attempted = string.Empty;
        return new FieldsDialog(
            Strings.CtNetworkCreateTitle,
            [
                new TextField("name", Strings.CtNetworkNameLabel, Strings.CtNetworkNameName),
                new ChoiceField("mode", Strings.CtNetworkAddressingLabel, Strings.CtNetworkAddressingName, [Strings.CtNetworkAuto, Strings.CtNetworkManual]),
                new TextField("subnet", Strings.CtNetworkSubnetLabel, Strings.CtNetworkSubnetName, string.Empty, false, "172.31.0.0/16"),
                new TextField("range", Strings.CtNetworkRangeLabel, Strings.CtNetworkRangeName, string.Empty, false, "172.31.0.0/17"),
                new TextField("gateway", Strings.CtNetworkGatewayLabel, Strings.CtNetworkGatewayName, string.Empty, false, "172.31.0.1"),
                new CheckField("ipv6", Strings.CtNetworkIpv6, Strings.CtNetworkIpv6Name),
                new CheckField("masquerade", Strings.CtNetworkMasquerade, Strings.CtNetworkMasqueradeName),
            ],
            Strings.CtCreate,
            Strings.CtCreateName,
            values =>
            {
                var check = new FieldCheck();
                var name = ((string)values["name"]).Trim();
                if (name.Length == 0)
                {
                    check.Add("name", Strings.CtNetworkNeedName);
                }
                else if (existing.Contains(name))
                {
                    check.Add("name", Strings.CtNetworkNameTaken);
                }

                // Manual addressing: the three addresses together and each one inside the subnet (Core NetworkAddressing, also checked by the service).
                if ((int)values["mode"] == 1)
                {
                    foreach (var problem in FieldCheck.From(NetworkAddressing.Check((string)values["subnet"], (string)values["range"], (string)values["gateway"])).Problems)
                    {
                        check.Add(problem.Key, problem.Message, [.. problem.Related]);
                    }
                }

                return check;
            },
            commit: Commit(
                (v, token) =>
                {
                    attempted = ((string)v["name"]).Trim();
                    var manualMode = (int)v["mode"] == 1;
                    return Service.CreateNetworkAsync(
                        attempted, (bool)v["ipv6"], (bool)v["masquerade"],
                        manualMode ? (string)v["subnet"] : null, manualMode ? (string)v["range"] : null, manualMode ? (string)v["gateway"] : null, token);
                },
                ex => Strings.OperationFailedFor(attempted, CreateError(ex, attempted)),
                ex => ex is DsmException { Code: 1800 } ? "name" : ex is DsmException { Code: 1805 or 1807 } ? "gateway" : null));
    }

    private async Task CreateAsync()
    {
        if (Busy)
        {
            return;
        }

        using var dialog = CreateDialog();
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        await AfterSavedAsync(Strings.CtNetworkCreated(dialog.GetText("name").Trim()));
    }

    private static string CreateError(Exception ex, string name) => ex is DsmException { Code: { } code }
        ? code switch
        {
            1800 => Strings.CtNetworkExists(name),
            1805 => Strings.CtNetworkGatewayUsed,
            1807 => Strings.CtNetworkGatewayOutside,
            _ => Err(ex),
        }
        : Err(ex);

    private async Task ManageAsync()
    {
        if (Selected() is not { } network || Busy)
        {
            return;
        }

        using var dialog = new NetworkContainersForm(Session, network);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK || IsDisposed)
        {
            return;
        }

        await RefreshAsync(manual: false);
        SetStatus(Strings.CtNetConnectionsUpdated(network.Name));
    }

    private async Task DeleteAsync()
    {
        if (Selected() is not { IsBuiltIn: false } network)
        {
            return;
        }

        var message = network.Containers.Count > 0
            ? Strings.CtNetworkDeleteConfirmInUse(network.Name, string.Join(", ", network.Containers))
            : Strings.CtNetworkDeleteConfirm(network.Name);
        if (!ConfirmDestructive(Strings.CtNetworkDeleteTitle(network.Name), message, Strings.CtDeleteButton))
        {
            return;
        }

        await RunAsync(
            async () =>
            {
                var failure = await Service.RemoveNetworkAsync(network.Name, Token);
                if (failure is not null)
                {
                    // DSM answered "success" but refused: surface it as a failure so it is shown modally.
                    throw new InvalidOperationException(Strings.CtNetworkRemoveFailed(network.Name, failure.Message));
                }

                return Strings.CtNetworkRemoved(network.Name);
            },
            ex => ex is InvalidOperationException ? ex.Message : Strings.OperationFailedFor(network.Name, Err(ex)));
    }
}
