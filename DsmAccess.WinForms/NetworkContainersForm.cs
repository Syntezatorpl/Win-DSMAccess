using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Chooses which containers a network carries. The check boxes start from the network's current members;
/// "Zastosuj" is enabled only when the set changed and sends the wanted final set, DSM attaches and detaches as needed.
/// </summary>
internal sealed class NetworkContainersForm : Form
{
    private readonly ContainerService _service;
    private readonly DockerNetwork _network;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly CheckedListBox _list = new() { CheckOnClick = true, IntegralHeight = false, TabStop = true, Dock = DockStyle.Fill };
    private readonly TextBox _status;
    private readonly Button _apply;
    private readonly Button _retry;
    private HashSet<string> _initial = [];
    private bool _loaded;
    private bool _applying;

    public NetworkContainersForm(AppSession session, DockerNetwork network)
    {
        _service = new ContainerService(session.Transport);
        _network = network;
        DialogUi.Setup(this, Strings.CtNetContainersTitle(network.Name), new Size(560, 460));

        _list.AccessibleName = Strings.CtNetContainersListName;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, true, 60);
        _status.Height = 60;
        _apply = DialogUi.Action(Strings.CtNetApply, Strings.CtNetApplyName);
        _retry = DialogUi.Action(Strings.CtRetry, Strings.CtRetryName);
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _list.ItemCheck += (_, _) => BeginInvoke(UpdateButtons);
        _apply.Click += async (_, _) => await ApplyAsync();
        _retry.Click += async (_, _) => await LoadAsync();

        DialogUi.Stack(this, _list, DialogUi.Caption(Strings.CtNetContainersLabel), _list, statusLabel, _status, DialogUi.ButtonRow(_apply, _retry, cancel));
        AcceptButton = _apply;
        CancelButton = cancel;
        ActiveControl = _list;
        UpdateButtons();

        Shown += async (_, _) => await LoadAsync();
        FormClosing += (_, e) =>
        {
            if (_applying)
            {
                e.Cancel = true;
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private HashSet<string> Checked() => _list.CheckedItems.Cast<string>().ToHashSet(StringComparer.Ordinal);

    private void UpdateButtons()
    {
        _apply.Enabled = _loaded && !_applying && !Checked().SetEquals(_initial);
        _retry.Visible = !_loaded;
        _list.Enabled = _loaded && !_applying;
    }

    private async Task LoadAsync()
    {
        _status.Text = Strings.CtNetContainersLoading;
        try
        {
            var candidates = await _service.ListAttachableContainersAsync(_lifetime.Token);
            _initial = _network.Containers.ToHashSet(StringComparer.Ordinal);
            var names = candidates.Concat(_network.Containers).Distinct(StringComparer.Ordinal).OrderBy(n => n, NaturalComparer.Instance).ToList();
            _list.Items.Clear();
            foreach (var name in names)
            {
                _list.Items.Add(name, _initial.Contains(name));
            }

            _loaded = true;
            _status.Text = names.Count == 0 ? Strings.CtNetContainersNone : Strings.CtNetContainersReady(names.Count);
            UpdateButtons();
            if (_list.Items.Count > 0)
            {
                _list.SelectedIndex = 0;
                _list.Focus();
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
            _retry.Focus();
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task ApplyAsync()
    {
        if (!_loaded || _applying)
        {
            return;
        }

        var wanted = Checked();
        _applying = true;
        UpdateButtons();
        _status.Text = Strings.CtNetApplying;
        try
        {
            await _service.SetNetworkContainersAsync(_network.Name, wanted, _lifetime.Token);
            _initial = wanted;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var message = Strings.OperationFailedFor(_network.Name, FileStationForm.ErrorText(ex));
            _status.Text = message;
            DialogUi.ShowError(this, Text, message);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            _applying = false;
            if (!IsDisposed)
            {
                UpdateButtons();
            }
        }
    }
}
