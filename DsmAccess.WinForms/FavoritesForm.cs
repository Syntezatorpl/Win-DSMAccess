using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>Modal list of DSM favorites; choosing one jumps to its path.</summary>
internal sealed class FavoritesForm : Form
{
    private readonly FileStationService _service;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _go;
    private readonly Button _remove;
    private readonly CancellationTokenSource _lifetime = new();

    public FavoritesForm(FileStationService service)
    {
        _service = service;
        DialogUi.Setup(this, Strings.FavTitle, new Size(620, 420));

        var label = DialogUi.Caption(Strings.FavListLabel);
        _list = DialogUi.Table(Strings.FavListName, Strings.FavListDescription, false,
            (Strings.ColName, 200), (Strings.ColPath, 280), (Strings.ColStatus, 100));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _go = DialogUi.Action(Strings.FavGo, Strings.FavGoName);
        _remove = DialogUi.Action(Strings.FavRemove, Strings.FavRemoveName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _go.Enabled = _remove.Enabled = false;

        _go.Click += (_, _) => GoToSelected();
        _remove.Click += (_, _) => _ = RemoveSelectedAsync();
        close.Click += (_, _) => Close();
        _list.ItemActivate += (_, _) => GoToSelected();
        _list.SelectedIndexChanged += (_, _) => _go.Enabled = _remove.Enabled = _list.SelectedItems.Count > 0;
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = RemoveSelectedAsync();
            }
        };

        DialogUi.Stack(this, _list, label, _list, statusLabel, _status, DialogUi.ButtonRow(_go, _remove, close));
        AcceptButton = _go;
        CancelButton = close;
        ActiveControl = _list;
        Shown += async (_, _) => await LoadAsync();
        FormClosing += (_, _) => _lifetime.Cancel();
        FormClosed += (_, _) => _lifetime.Dispose();
    }

    public string? SelectedPath { get; private set; }

    private FileStationFavorite? Current => _list.SelectedItems.Count == 0 ? null : (FileStationFavorite)_list.SelectedItems[0].Tag!;

    private void GoToSelected()
    {
        if (Current is { } favorite)
        {
            SelectedPath = favorite.Path;
            DialogResult = DialogResult.OK;
        }
    }

    private async Task LoadAsync(string? focusPath = null)
    {
        try
        {
            var favorites = await _service.ListFavoritesAsync(_lifetime.Token);
            // Rows by path, in place; an active sort is kept. The explicit removal selects the next favorite (focusPath), the
            // first display the first one.
            ListSync.Apply(_list, favorites.Select(f => new GridRow(f.Path, [f.Name, f.Path, f.IsAvailable ? Strings.FavAvailable : Strings.FavBroken], f)).ToList(), reorder: true);
            if (focusPath is not null)
            {
                ListSync.Focus(_list, focusPath);
            }
            else
            {
                ListSync.FocusInitial(_list);
            }

            _status.Text = favorites.Count == 0 ? Strings.FavEmpty : Strings.FavCount(favorites.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task RemoveSelectedAsync()
    {
        if (Current is not { } favorite)
        {
            return;
        }

        var index = _list.SelectedIndices[0];
        try
        {
            await _service.DeleteFavoriteAsync(favorite.Path, _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.OperationFailed(FileStationForm.ErrorText(ex));
            return;
        }
        catch (Exception)
        {
            return;
        }

        // The neighbour of the removed row (the next one, else the previous one), as Explorer does after a deletion the user asked for.
        var neighbour = _list.Items.Count > index + 1 ? index + 1 : index - 1;
        var next = neighbour >= 0 ? ((FileStationFavorite)_list.Items[neighbour].Tag!).Path : null;
        await LoadAsync(next);
        if (!IsDisposed)
        {
            _status.Text = Strings.FavRemoved(favorite.Name);
            _list.Select();
        }
    }
}
