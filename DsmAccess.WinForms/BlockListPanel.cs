using System.Globalization;
using DsmAccess.Core.Common;
using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>"Blokowanie adresów IP": the auto-block deny list; view, add and remove addresses.</summary>
internal sealed class BlockListPanel : AdminPanel
{
    private readonly ListView _list;
    private readonly Button _add;
    private readonly Button _unblock;

    public BlockListPanel(AppSession session)
        : base(session)
    {
        var label = DialogUi.Caption(Strings.BlockListLabel);
        _list = Table(Strings.BlockListName, Strings.BlockListDescription, true, (Strings.BlockColAddress, 170), (Strings.BlockColBlockedOn, 180), (Strings.BlockColExpiration, 180), (Strings.SysColLocation, 160));
        // Dates are shown as text; they sort by time (a permanent block after every expiry, a missing time at the end)
        ColumnSorter.SetNumeric(_list, 1, i => (i.Tag as BlockedAddress)?.BlockedAt?.Ticks);
        ColumnSorter.SetNumeric(_list, 2, i => i.Tag is BlockedAddress b ? b.ExpiresAt?.Ticks ?? long.MaxValue : null);
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _add = DialogUi.Action(Strings.BlockAdd, Strings.BlockAddName);
        _unblock = DialogUi.Action(Strings.BlockRemove, Strings.BlockRemoveName);
        _unblock.Enabled = false;
        _add.Click += (_, _) => _ = AddAsync();
        _unblock.Click += (_, _) => _ = UnblockAsync();
        _list.SelectedIndexChanged += (_, _) => _unblock.Enabled = _list.SelectedItems.Count > 0;
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _unblock.Enabled)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = UnblockAsync();
            }
        };
        Arrange(_list, label, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_add, _unblock));
    }

    public override string Title => Strings.AdminSecBlock;

    public override void FocusMain() => _list.Select();

    public override async Task LoadAsync()
    {
        var addresses = await TryLoadAsync(t => Service.ListBlockedAsync(t));
        if (addresses is null)
        {
            return;
        }

        var rows = addresses.Select(a => new GridRow(
            a.Address, [a.Address, Formatters.Date(a.BlockedAt), a.ExpiresAt is null ? Strings.BlockPermanent : Formatters.DateShort(a.ExpiresAt), Country(a.Country)], a)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        ListSync.FocusInitial(_list);
        SetStatus(addresses.Count == 0 ? Strings.BlockEmpty : Strings.BlockCount(addresses.Count));
    }

    private static string Country(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return Strings.BlockUnknownLocation;
        }

        try
        {
            return new RegionInfo(code).DisplayName;
        }
        catch (ArgumentException)
        {
            return code;
        }
    }

    /// <summary>The address as DSM wants it: parsed strictly (four dotted numbers or an IPv6 literal) and written in its canonical form.</summary>
    private static string NormalizedAddress(string typed) => IpNetwork.TryParseAddress(typed, out var address) ? address.ToString() : typed.Trim();

    /// <summary>The "block an address" form; it stays open while the request runs, so a refusal keeps the address and the days.</summary>
    internal FieldsDialog AddDialog() =>
        new FieldsDialog(
            Strings.BlockAddTitle,
            [
                new TextField("ip", Strings.BlockFieldAddress, Strings.BlockFieldAddressName),
                new NumberField("days", Strings.BlockFieldDays, Strings.BlockFieldDaysName, 0, 2000, 0),
            ],
            Strings.BlockAddConfirm,
            Strings.BlockAddConfirmName,
            v => FieldCheck.When(IpNetwork.TryParseAddress((string)v["ip"], out _) ? null : Strings.BlockInvalidAddress, "ip"),
            commit: Commit((v, token) => Service.BlockAsync(NormalizedAddress((string)v["ip"]), (int)v["days"], token), focus: _ => "ip"));

    private async Task AddAsync()
    {
        using var dialog = AddDialog();
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return;
        }

        var address = NormalizedAddress(dialog.GetText("ip"));
        await LoadAsync();
        ListSync.Focus(_list, address);
        _list.Select();
        ReportResult(Strings.BlockAdded(address));
    }

    private async Task UnblockAsync()
    {
        var selected = _list.SelectedItems.Cast<ListViewItem>().Select(i => (BlockedAddress)i.Tag!).ToList();
        if (selected.Count == 0 || !Confirm(Strings.BlockRemoveConfirm, Strings.BlockRemoveTitle(selected.Count == 1 ? selected[0].Address : selected.Count.ToString(CultureInfo.CurrentCulture), selected.Count)))
        {
            return;
        }

        if (await RunAsync(() => Service.UnblockAsync(selected.Select(a => a.Address), Token), ex => Strings.BlockRemoveFailed(AdminText.Reason(ex))))
        {
            await LoadAsync();
            _list.Select();
            ReportResult(Strings.BlockRemoved(selected.Count));
        }
    }
}
