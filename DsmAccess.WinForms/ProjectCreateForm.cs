using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// "Nowy projekt": name, NAS folder and compose text. The folder is checked 400 ms after typing stops: an existing
/// compose file is announced in the status box and can be loaded. Starting is a separate build call chained after creation; if the project
/// exists afterwards the dialog closes even when the build failed, and the output travels back in <see cref="StartResult"/>.
/// </summary>
internal sealed class ProjectCreateForm : Form
{
    private readonly ContainerService _service;
    private readonly AppSession _session;
    private readonly HashSet<string> _existing;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _name = new() { TabStop = true };
    private readonly TextBox _folder = new() { TabStop = true };
    private readonly TextBox _compose = new() { Multiline = true, AcceptsReturn = true, AcceptsTab = false, WordWrap = false, ScrollBars = ScrollBars.Both, TabStop = true };
    private readonly CheckBox _startAfter = new() { Checked = true, AutoSize = true, UseMnemonic = true, TabStop = true };
    private readonly TextBox _status;
    private readonly Button _browse;
    private readonly Button _useExisting;
    private readonly Button _loadFile;
    private readonly Button _create;
    private readonly System.Windows.Forms.Timer _debounce = new() { Interval = 400 };
    private ProjectShareInfo? _share;
    private int _generation;
    private bool _creating;
    private readonly DirtyGuard _guard;

    public ProjectCreateForm(AppSession session, IEnumerable<string> existingNames)
    {
        _session = session;
        _service = new ContainerService(session.Transport);
        _existing = existingNames.ToHashSet(StringComparer.Ordinal);
        DialogUi.Setup(this, Strings.CtProjectCreateTitle, new Size(780, 680));

        _name.AccessibleName = Strings.CtProjectNameName;
        _name.AccessibleDescription = Strings.CtProjectNameHint;
        _name.Dock = DockStyle.Fill;
        _folder.AccessibleName = Strings.CtProjectFolderName;
        _folder.AccessibleDescription = Strings.CtProjectFolderHint;
        _folder.Dock = DockStyle.Fill;
        _browse = DialogUi.Action(Strings.CtProjectBrowse, Strings.CtProjectBrowseName);
        _useExisting = DialogUi.Action(Strings.CtProjectUseExisting, Strings.CtProjectUseExistingName);
        _useExisting.Enabled = false;
        _compose.AccessibleName = Strings.CtProjectComposeName;
        _compose.Font = new Font(FontFamily.GenericMonospace, 10f);
        _compose.Dock = DockStyle.Fill;
        _loadFile = DialogUi.Action(Strings.CtProjectLoadFile, Strings.CtProjectLoadFileName);
        _startAfter.Text = Strings.CtProjectStartAfter;
        _startAfter.AccessibleName = Strings.CtProjectStartAfterName;
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, true, 64);
        _status.Height = 64;
        _status.Text = Strings.CtProjectNameRule;
        _create = DialogUi.Action(Strings.CtCreate, Strings.CtCreateName);
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _name.TextChanged += (_, _) => UpdateState();
        _folder.TextChanged += (_, _) =>
        {
            UpdateState();
            _debounce.Stop();
            _debounce.Start();
        };
        _compose.TextChanged += (_, _) => UpdateState();
        _debounce.Tick += async (_, _) =>
        {
            _debounce.Stop();
            await CheckFolderAsync();
        };
        _browse.Click += (_, _) => Browse();
        _useExisting.Click += (_, _) =>
        {
            if (_share is { Content.Length: > 0 } share)
            {
                _compose.Text = share.Content.ReplaceLineEndings("\r\n");
                _status.Text = Strings.CtProjectExistingLoaded;
            }
        };
        _loadFile.Click += async (_, _) => await LoadFileAsync();
        _create.Click += async (_, _) => await CreateAsync();

        var folderRow = new TableLayoutPanel { ColumnCount = 2, Dock = DockStyle.Fill, AutoSize = true, TabStop = false };
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        folderRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _folder.TabIndex = 0;
        _browse.TabIndex = 1;
        folderRow.Controls.Add(_folder, 0, 0);
        folderRow.Controls.Add(_browse, 1, 0);

        var composeButtons = DialogUi.ButtonRow(_loadFile, _useExisting);
        DialogUi.Stack(
            this, _compose,
            DialogUi.Caption(Strings.CtProjectNameLabel), _name,
            DialogUi.Caption(Strings.CtProjectFolderLabel), folderRow,
            DialogUi.Caption(Strings.CtProjectComposeLabel), _compose, composeButtons, _startAfter,
            statusLabel, _status, DialogUi.ButtonRow(_create, cancel));
        AcceptButton = _create;
        CancelButton = cancel;
        ActiveControl = _name;
        UpdateState();

        // Cancel, Esc and the close button ask first when the name, the folder or the compose text were changed.
        _guard = DirtyGuard.Attach(this);
        FormClosing += (_, e) =>
        {
            if (_creating)
            {
                e.Cancel = true;
            }
        };
        FormClosed += (_, _) =>
        {
            _debounce.Dispose();
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    public string CreatedName { get; private set; } = string.Empty;

    /// <summary>Output of the chained build, or null when the project was not started.</summary>
    public DockerStreamResult? StartResult { get; private set; }

    private string? NameProblem()
    {
        var name = _name.Text.Trim();
        if (name.Length == 0)
        {
            return null;
        }

        if (_existing.Contains(name))
        {
            return Strings.CtProjectNameTaken;
        }

        return DockerProject.IsValidName(name) ? null : Strings.CtProjectNameInvalid;
    }

    private bool IsReady => !_creating && _name.Text.Trim().Length > 0 && _folder.Text.Trim().Length > 0 && _compose.Text.Trim().Length > 0 && NameProblem() is null;

    private void UpdateState()
    {
        _create.Enabled = IsReady;
        if (NameProblem() is { } problem && _status.Text != problem)
        {
            _status.Text = problem;
        }
    }

    private void Browse()
    {
        using var picker = new NasFolderPickerForm(_session, _folder.Text.Trim().Length > 0 ? _folder.Text.Trim() : "/docker", allowCreate: true);
        if (picker.ShowDialog(this) == DialogResult.OK)
        {
            _folder.Text = picker.SelectedPath;
            _folder.Focus();
        }
    }

    private async Task CheckFolderAsync()
    {
        var path = _folder.Text.Trim();
        var generation = ++_generation;
        _share = null;
        _useExisting.Enabled = false;
        if (path.Length == 0 || !path.StartsWith('/'))
        {
            return;
        }

        try
        {
            var info = await _service.GetProjectShareInfoAsync(path, _lifetime.Token);
            if (generation != _generation || IsDisposed)
            {
                return;
            }

            _share = info;
            if (info.ComposeExists)
            {
                _useExisting.Enabled = info.Content.Length > 0;
                _status.Text = Strings.CtProjectExistingWarning(Path.GetFileName(info.ComposePath.Replace('/', Path.DirectorySeparatorChar)));
            }
        }
        catch (Exception)
        {
            // The check is only a hint; creating will report real problems.
        }
    }

    private async Task LoadFileAsync()
    {
        using var picker = new OpenFileDialog { Title = Strings.CtProjectLoadFileTitle, Filter = Strings.CtProjectComposeFilter, CheckFileExists = true };
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        try
        {
            var bytes = await File.ReadAllBytesAsync(picker.FileName, _lifetime.Token);
            _compose.Text = new System.Text.UTF8Encoding(false, true).GetString(bytes).ReplaceLineEndings("\r\n");
            _status.Text = Strings.CtProjectFileLoaded(Path.GetFileName(picker.FileName));
        }
        catch (Exception ex) when (ex is System.Text.DecoderFallbackException or IOException or UnauthorizedAccessException)
        {
            _status.Text = Strings.CtProjectFileUnreadable;
            MessageBox.Show(this, Strings.CtProjectFileUnreadable, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private async Task CreateAsync()
    {
        if (!IsReady)
        {
            return;
        }

        var name = _name.Text.Trim();
        var content = _compose.Text.ReplaceLineEndings("\n");
        _creating = true;
        _guard.Suppressed = true;
        _create.Enabled = false;
        _status.Text = Strings.CtProjectCreating;
        try
        {
            await _service.CreateProjectAsync(name, content, _folder.Text.Trim(), _lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _creating = false;
            _guard.Suppressed = false;
            var message = CreateError(ex, name);
            _status.Text = message;
            DialogUi.ShowError(this, Text, message);
            UpdateState();
            return;
        }
        catch (Exception)
        {
            return;
        }

        CreatedName = name;
        if (_startAfter.Checked)
        {
            try
            {
                var projects = await _service.ListProjectsAsync(_lifetime.Token);
                if (projects.FirstOrDefault(p => p.Name == name) is { } created)
                {
                    StartResult = await _service.RunProjectActionAsync(created.Id, ProjectAction.Build, _lifetime.Token);
                }
            }
            catch (Exception ex) when (!DsmException.IsCancellation(ex))
            {
                StartResult = new DockerStreamResult([FileStationForm.ErrorText(ex)], null);
            }
            catch (Exception)
            {
                // Closed.
            }
        }

        _creating = false;
        if (!IsDisposed)
        {
            DialogResult = DialogResult.OK;
        }
    }

    private static string CreateError(Exception ex, string name) => ex is DsmException { Code: { } code }
        ? code switch
        {
            2102 => Strings.CtProjectExists(name),
            2103 => Strings.CtProjectFolderUsed,
            2206 => Strings.CtProjectNameInvalid,
            _ => Strings.CtCreateFailed(name, FileStationForm.ErrorText(ex)),
        }
        : Strings.CtCreateFailed(name, FileStationForm.ErrorText(ex));
}
