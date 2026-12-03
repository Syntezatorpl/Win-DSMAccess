using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Project information and an editable compose file. "Zapisz" stores the text without applying it;
/// "Zapisz i przebuduj" stores it and asks the caller (through <see cref="RebuildRequested"/>) to rebuild the project and show the report.
/// Enter inserts a new line while the editor has focus, so "Gotowe" is the default button only elsewhere (Esc always closes).
/// </summary>
internal sealed class ProjectDetailsForm : Form
{
    private readonly ContainerService _service;
    private readonly DockerProject _project;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _info;
    private readonly TextBox _editor = new() { Multiline = true, AcceptsReturn = true, AcceptsTab = false, WordWrap = false, ScrollBars = ScrollBars.Both, TabStop = true };
    private readonly TextBox _status;
    private readonly Button _save;
    private readonly Button _saveRebuild;
    private readonly Button _close;
    private string _baseline = string.Empty;
    private bool _loaded;
    private bool _saving;

    public ProjectDetailsForm(AppSession session, DockerProject project)
    {
        _service = new ContainerService(session.Transport);
        _project = project;
        DialogUi.Setup(this, Strings.CtProjectDetailsTitle(project.Name), new Size(780, 660));

        var infoLabel = DialogUi.Caption(Strings.CtProjectInfoLabel);
        _info = DialogUi.ReadOnlyText(Strings.CtProjectInfoName, true, 110);
        _info.Height = 110;
        _info.Text = BuildInfo(project);
        var editorLabel = DialogUi.Caption(Strings.CtProjectComposeLabel);
        _editor.AccessibleName = Strings.CtProjectComposeName;
        _editor.Font = new Font(FontFamily.GenericMonospace, 10f);
        _editor.Dock = DockStyle.Fill;
        _editor.Enabled = false;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);
        _save = DialogUi.Action(Strings.CtSave, Strings.CtProjectSaveName, Strings.CtProjectSaveDescription);
        _saveRebuild = DialogUi.Action(Strings.CtProjectSaveRebuild, Strings.CtProjectSaveRebuildName);
        _close = DialogUi.Action(Strings.PkgSettingsDone, Strings.PkgSettingsDoneName);

        _editor.TextChanged += (_, _) => UpdateButtons();
        _editor.Enter += (_, _) => AcceptButton = null;
        _editor.Leave += (_, _) => AcceptButton = _close;
        _save.Click += async (_, _) => await SaveAsync(rebuild: false);
        _saveRebuild.Click += async (_, _) => await SaveAsync(rebuild: true);
        _close.Click += (_, _) => Close();

        DialogUi.Stack(this, _editor, infoLabel, _info, editorLabel, _editor, statusLabel, _status, DialogUi.ButtonRow(_save, _saveRebuild, _close));
        AcceptButton = _close;
        CancelButton = _close;
        ActiveControl = _info;
        UpdateButtons();

        Shown += async (_, _) => await LoadAsync();
        FormClosing += (_, e) =>
        {
            if (_saving)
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

    /// <summary>True when the user chose "Zapisz i przebuduj" and the save succeeded.</summary>
    public bool RebuildRequested { get; private set; }

    private static string BuildInfo(DockerProject p)
    {
        var text = $"{Strings.CtFieldName}: {p.Name}\r\n{Strings.CtFieldStatus}: {ProjectsPanel.StatusText(p)}\r\n{Strings.CtFieldPath}: {p.Path}\r\n{Strings.CtFieldContainers}: {p.ContainerCount}";
        return p.UpdatedAtLocal is not null ? text + $"\r\n{Strings.CtFieldUpdated}: {Formatters.Date(p.UpdatedAtLocal)}" : text;
    }

    private string Current => _editor.Text.ReplaceLineEndings("\n");

    private void UpdateButtons()
    {
        var changed = _loaded && !_saving && Current != _baseline && Current.Trim().Length > 0;
        _save.Enabled = changed;
        _saveRebuild.Enabled = changed;
        _editor.Enabled = _loaded && !_saving;
        _close.Enabled = !_saving;
    }

    private async Task LoadAsync()
    {
        _status.Text = Strings.CtProjectComposeLoading;
        try
        {
            var full = await _service.GetProjectAsync(_project.Id, _lifetime.Token);
            _baseline = (full?.Content ?? string.Empty).ReplaceLineEndings("\n");
            _loaded = true;
            _editor.Text = _baseline.ReplaceLineEndings("\r\n");
            _editor.SelectionStart = 0;
            _editor.SelectionLength = 0;
            _status.Text = Strings.CtProjectComposeLoaded;
            UpdateButtons();
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task SaveAsync(bool rebuild)
    {
        if (!_loaded || _saving)
        {
            return;
        }

        var text = Current;
        _saving = true;
        UpdateButtons();
        _status.Text = rebuild ? Strings.CtProjectSavingRebuild : Strings.CtProjectSaving;
        try
        {
            await _service.UpdateProjectAsync(_project.Id, text, _lifetime.Token);
            _baseline = text;
            _status.Text = Strings.CtProjectSaved(_project.Name);
            if (rebuild)
            {
                RebuildRequested = true;
                DialogResult = DialogResult.OK;
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            var message = Strings.OperationFailedFor(_project.Name, FileStationForm.ErrorText(ex));
            _status.Text = message;
            DialogUi.ShowError(this, Text, message);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            _saving = false;
            if (!IsDisposed)
            {
                UpdateButtons();
            }
        }
    }
}
