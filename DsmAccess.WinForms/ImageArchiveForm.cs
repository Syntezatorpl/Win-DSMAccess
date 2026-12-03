using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Export an image to a NAS folder, or import an archive (.syno.tar) that already sits on the NAS. The dialog only
/// collects the choice; the caller runs the operation so failures are reported the same way as everywhere else.
/// </summary>
internal sealed class ImageArchiveForm : Form
{
    private readonly AppSession _session;
    private readonly FileStationService _files;
    private readonly bool _export;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _folder;
    private readonly TextBox _archiveName;
    private readonly ComboBox _archives = new() { DropDownStyle = ComboBoxStyle.DropDownList, TabStop = true, Dock = DockStyle.Fill };
    private readonly TextBox _status;
    private readonly Button _choose;
    private readonly Button _run;
    private int _generation;

    public ImageArchiveForm(AppSession session, DockerImage? imageToExport)
    {
        _session = session;
        _files = new FileStationService(session.Transport);
        _export = imageToExport is not null;
        DialogUi.Setup(this, _export ? Strings.CtExportTitle : Strings.CtImportNasTitle, new Size(620, 400));

        var folderLabel = DialogUi.Caption(Strings.CtArchiveFolderLabel);
        _folder = DialogUi.ReadOnlyText(Strings.CtArchiveFolderName, false);
        _folder.Text = "/docker";
        _choose = DialogUi.Action(Strings.CtArchiveChoose, Strings.CtArchiveChooseName);
        _archiveName = DialogUi.ReadOnlyText(Strings.CtArchiveNameName, false);
        _archives.AccessibleName = Strings.CtArchivePickName;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, true, 60);
        _status.Height = 60;
        _run = DialogUi.Action(_export ? Strings.CtExportButton : Strings.CtImportButton, _export ? Strings.CtExportButtonName : Strings.CtImportButtonName);
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _choose.Click += async (_, _) => await ChooseFolderAsync();
        _run.Click += (_, _) =>
        {
            Folder = _folder.Text;
            if (!_export)
            {
                ArchivePath = _folder.Text.TrimEnd('/') + "/" + (string)_archives.SelectedItem!;
            }

            DialogResult = DialogResult.OK;
        };

        if (_export)
        {
            var tag = imageToExport!.Tags.FirstOrDefault() ?? "latest";
            _archiveName.Text = ContainerService.ImageArchiveName(imageToExport.Repository, tag);
            DialogUi.Stack(this, _status, folderLabel, _folder, _choose, DialogUi.Caption(Strings.CtArchiveNameLabel), _archiveName, statusLabel, _status, DialogUi.ButtonRow(_run, cancel));
        }
        else
        {
            DialogUi.Stack(this, _status, folderLabel, _folder, _choose, DialogUi.Caption(Strings.CtArchivePickLabel), _archives, statusLabel, _status, DialogUi.ButtonRow(_run, cancel));
        }

        AcceptButton = _run;
        CancelButton = cancel;
        ActiveControl = _folder;
        UpdateRun();

        Shown += async (_, _) =>
        {
            _status.Text = Strings.CtArchiveFolderHint;
            if (!_export)
            {
                await LoadArchivesAsync();
            }
        };
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    public string Folder { get; private set; } = string.Empty;

    public string ArchivePath { get; private set; } = string.Empty;

    private void UpdateRun() => _run.Enabled = _folder.Text.Length > 0 && (_export || _archives.Items.Count > 0);

    private async Task ChooseFolderAsync()
    {
        using var picker = new NasFolderPickerForm(_session, _folder.Text, allowCreate: false);
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        _folder.Text = picker.SelectedPath;
        if (!_export)
        {
            await LoadArchivesAsync();
        }

        UpdateRun();
    }

    private async Task LoadArchivesAsync()
    {
        var generation = ++_generation;
        _archives.Items.Clear();
        _status.Text = Strings.CtArchiveLooking;
        UpdateRun();
        try
        {
            var page = await _files.ListAsync(_folder.Text, 0, 0, _lifetime.Token);
            if (generation != _generation || IsDisposed)
            {
                return;
            }

            var names = page.Items.Where(i => !i.IsDirectory && i.Name.EndsWith(".syno.tar", StringComparison.OrdinalIgnoreCase))
                .Select(i => i.Name).OrderBy(n => n, NaturalComparer.Instance).ToList();
            _archives.Items.AddRange([.. names]);
            if (names.Count > 0)
            {
                _archives.SelectedIndex = 0;
            }

            _status.Text = names.Count == 0 ? Strings.CtArchiveNone : Strings.CtArchiveCount(names.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            // Closed.
        }

        UpdateRun();
    }
}
