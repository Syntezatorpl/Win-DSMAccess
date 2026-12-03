using DsmAccess.Core.Common;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Chooses a folder of the NAS (share-relative path such as "/docker/web"). Enter on a folder opens it, "W górę" goes to the parent,
/// "Wybierz ten folder" confirms the folder that is currently open. Folder creation is optional.
/// </summary>
internal sealed class NasFolderPickerForm : Form
{
    private readonly FileStationService _service;
    private readonly bool _allowCreate;
    private readonly TextBox _path;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _open;
    private readonly Button _up;
    private readonly Button _create;
    private readonly Button _choose;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _start;
    private string _current = string.Empty;
    private bool _loading;

    public NasFolderPickerForm(AppSession session, string startPath, bool allowCreate)
    {
        _service = new FileStationService(session.Transport);
        _allowCreate = allowCreate;
        _start = startPath;
        DialogUi.Setup(this, Strings.PickTitle, new Size(620, 500));

        var pathLabel = DialogUi.Caption(Strings.PickPathLabel);
        _path = DialogUi.ReadOnlyText(Strings.PickPathName, false);
        var listLabel = DialogUi.Caption(Strings.PickListLabel);
        _list = DialogUi.Table(Strings.PickListName, Strings.PickListDescription, false, (Strings.PkgColName, 520));
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _open = DialogUi.Action(Strings.PickOpen, Strings.PickOpenName);
        _up = DialogUi.Action(Strings.PickUp, Strings.PickUpName);
        _create = DialogUi.Action(Strings.PickNewFolder, Strings.PickNewFolderName);
        _create.Visible = allowCreate;
        _choose = DialogUi.Action(Strings.PickChoose, Strings.PickChooseName);
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _open.Click += async (_, _) => await OpenSelectedAsync();
        _up.Click += async (_, _) => await GoUpAsync();
        _create.Click += async (_, _) => await CreateAsync();
        _choose.Click += (_, _) =>
        {
            if (_current.Length == 0)
            {
                _status.Text = Strings.PickNeedFolder;
                return;
            }

            SelectedPath = _current;
            DialogResult = DialogResult.OK;
        };
        _list.ItemActivate += async (_, _) => await OpenSelectedAsync();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();

        DialogUi.Stack(this, _list, pathLabel, _path, listLabel, _list, statusLabel, _status, DialogUi.ButtonRow(_open, _up, _create, _choose, cancel));
        AcceptButton = _choose;
        CancelButton = cancel;
        ActiveControl = _list;
        UpdateButtons();

        Shown += async (_, _) =>
        {
            if (!await LoadAsync(_start))
            {
                await LoadAsync(string.Empty);
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    /// <summary>The chosen share-relative folder (valid after DialogResult.OK).</summary>
    public string SelectedPath { get; private set; } = string.Empty;

    private FileStationItem? Selected() => _list.SelectedItems.Count == 1 ? _list.SelectedItems[0].Tag as FileStationItem : null;

    private void UpdateButtons()
    {
        _open.Enabled = !_loading && Selected() is not null;
        _up.Enabled = !_loading && _current.Length > 0;
        _create.Enabled = !_loading && _current.Length > 0;
        _choose.Enabled = !_loading && _current.Length > 0;
    }

    private async Task<bool> LoadAsync(string path)
    {
        _loading = true;
        UpdateButtons();
        _status.Text = Strings.CtLoading(path.Length == 0 ? Strings.PickRoot : path);
        try
        {
            var page = path.Length == 0 ? await _service.ListSharesAsync(0, 0, _lifetime.Token) : await _service.ListAsync(path, 0, 0, _lifetime.Token);
            var folders = page.Items.Where(i => i.IsDirectory).ToList();
            ListSync.Apply(_list, folders.Select(f => new GridRow(f.Path, [f.Name], f)).ToList(), reorder: true);
            _current = path;
            _path.Text = path.Length == 0 ? Strings.PickRoot : path;
            ListSync.Focus(_list);
            _status.Text = Strings.PickFolderCount(folders.Count);
            return true;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
            return false;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (!IsDisposed)
            {
                _loading = false;
                UpdateButtons();
            }
        }
    }

    private async Task OpenSelectedAsync()
    {
        if (Selected() is { } folder && !_loading)
        {
            await LoadAsync(folder.Path);
        }
    }

    private async Task GoUpAsync()
    {
        if (_current.Length == 0 || _loading)
        {
            return;
        }

        var index = _current.LastIndexOf('/');
        await LoadAsync(index <= 0 ? string.Empty : _current[..index]);
    }

    private async Task CreateAsync()
    {
        if (!_allowCreate || _current.Length == 0 || _loading)
        {
            return;
        }

        using var dialog = new FieldsDialog(
            Strings.PickNewFolder.Replace("&", string.Empty, StringComparison.Ordinal).TrimEnd('…'),
            [new TextField("name", Strings.PickNewFolderLabel, Strings.PickNewFolderFieldName)],
            Strings.CtCreate,
            Strings.CtCreateName,
            v => FieldCheck.FromOne(RemoteNames.Check(((string)v["name"]).Trim(), RemoteNameKind.FolderName)),
            commit: SaveOutcome.Commit(
                _lifetime.Token,
                (v, token) => _service.CreateFolderAsync(_current, ((string)v["name"]).Trim(), false, token),
                ex => Strings.OperationFailed(FileStationForm.ErrorText(ex)),
                _ => "name"));
        if (dialog.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var name = dialog.GetText("name").Trim();
        await LoadAsync(_current);
        ListSync.Focus(_list, _current + "/" + name);
    }
}
