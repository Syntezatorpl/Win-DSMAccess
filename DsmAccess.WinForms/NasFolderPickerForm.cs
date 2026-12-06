using DsmAccess.Core.Common;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Chooses a folder of the NAS (share-relative path such as "/docker/web"). Enter on a folder opens it, "W górę" goes to the parent, the
/// choose button confirms the folder that is currently open. The path can also be typed: Enter in the path box chooses the typed folder once
/// the NAS listed it (so a folder that does not exist is never returned), "Przejdź" only opens it. Folder creation is optional.
/// </summary>
internal sealed class NasFolderPickerForm : Form
{
    private readonly FileStationService _service;
    private readonly bool _allowCreate;
    private readonly TextBox _path;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _go;
    private readonly Button _open;
    private readonly Button _up;
    private readonly Button _create;
    private readonly Button _choose;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly string _start;
    private string _current = string.Empty;
    private bool _loading;

    /// <param name="title">The window title; the generic "choose a folder" when null.</param>
    /// <param name="chooseText">The text of the choose button (with its access key), for example "Kopiuj tutaj"; "Wybierz ten folder" when null.</param>
    public NasFolderPickerForm(AppSession session, string startPath, bool allowCreate, string? title = null, string? chooseText = null)
    {
        _service = new FileStationService(session.Transport);
        _allowCreate = allowCreate;
        _start = startPath;
        DialogUi.Setup(this, title ?? Strings.PickTitle, new Size(620, 500));

        var pathLabel = DialogUi.Caption(Strings.PickPathLabel);
        _path = DialogUi.Input(Strings.PickPathName);
        _path.AccessibleDescription = Strings.PickPathDescription;
        var listLabel = DialogUi.Caption(Strings.PickListLabel);
        _list = DialogUi.Table(Strings.PickListName, Strings.PickListDescription, false, (Strings.PkgColName, 520));
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _go = DialogUi.Action(Strings.PickGo, Strings.PickGoName);
        _open = DialogUi.Action(Strings.PickOpen, Strings.PickOpenName);
        _up = DialogUi.Action(Strings.PickUp, Strings.PickUpName);
        _create = DialogUi.Action(Strings.PickNewFolder, Strings.PickNewFolderName);
        _create.Visible = allowCreate;
        _choose = DialogUi.Action(chooseText ?? Strings.PickChoose, Strings.Plain(chooseText ?? Strings.PickChoose));
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _go.Click += async (_, _) => await GoToTypedAsync();
        _open.Click += async (_, _) => await OpenSelectedAsync();
        _up.Click += async (_, _) => await GoUpAsync();
        _create.Click += async (_, _) => await CreateAsync();
        _choose.Click += async (_, _) => await ChooseAsync();
        _list.ItemActivate += async (_, _) => await OpenSelectedAsync();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();

        DialogUi.Stack(this, _list, pathLabel, _path, listLabel, _list, statusLabel, _status, DialogUi.ButtonRow(_go, _open, _up, _create, _choose, cancel));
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
        _go.Enabled = !_loading;
        _open.Enabled = !_loading && Selected() is not null;
        _up.Enabled = !_loading && _current.Length > 0;
        _create.Enabled = !_loading && _current.Length > 0;
        _choose.Enabled = !_loading; // a typed path is checked on click
    }

    /// <summary>The path box shows "/" for the list of shared folders, so a path can be typed from it.</summary>
    private static string PathText(string path) => path.Length == 0 ? "/" : path;

    /// <summary>The typed path differs from the open folder (the user typed or edited it).</summary>
    private bool Typed => !string.Equals(_path.Text.Trim(), PathText(_current), StringComparison.Ordinal);

    /// <summary>
    /// Chooses the open folder, or the typed one: it is listed first, so only a folder that exists on the NAS is chosen. The shared folders
    /// themselves cannot be chosen (nothing can be placed beside them).
    /// </summary>
    private async Task ChooseAsync()
    {
        if (_loading)
        {
            return;
        }

        if (Typed)
        {
            if (NasPasteRules.NormalizeTypedFolder(_path.Text) is not { } typed)
            {
                RefuseTyped();
                return;
            }

            if (!await LoadAsync(typed) || IsDisposed)
            {
                TypedNotOpened();
                return;
            }
        }

        if (_current.Length == 0)
        {
            _status.Text = Strings.PickNeedFolder;
            return;
        }

        SelectedPath = _current;
        DialogResult = DialogResult.OK;
    }

    /// <summary>Opens the typed folder (or the shared folders for "/") without choosing it.</summary>
    private async Task GoToTypedAsync()
    {
        if (_loading)
        {
            return;
        }

        var text = _path.Text.Trim();
        if (text.Length == 0 || text == "/")
        {
            await LoadAsync(string.Empty);
            return;
        }

        if (NasPasteRules.NormalizeTypedFolder(text) is not { } typed)
        {
            RefuseTyped();
            return;
        }

        if (!await LoadAsync(typed))
        {
            TypedNotOpened();
        }
    }

    /// <summary>The typed folder could not be listed (it does not exist, or is not reachable): the reason is said, the typed text stays to correct.</summary>
    private void TypedNotOpened()
    {
        if (IsDisposed)
        {
            return;
        }

        DialogUi.Announce(_status, _status.Text, NoticeKind.Failure);
        _path.Focus();
    }

    private void RefuseTyped()
    {
        _status.Text = Strings.PickPathInvalid;
        DialogUi.Announce(_status, Strings.PickPathInvalid, NoticeKind.Warning);
        _path.Focus();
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
            _path.Text = PathText(path);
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
