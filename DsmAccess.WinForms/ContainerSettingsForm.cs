using System.Text.Json.Nodes;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Container settings: name, memory limit and restart policy. The whole profile is read, only these keys change,
/// and the whole profile is written back so keys this program does not know survive. Ports, folders and variables are not offered because
/// DSM ignores them on save.
/// </summary>
internal sealed class ContainerSettingsForm : Form
{
    private readonly ContainerService _service;
    private readonly string _container;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly TextBox _name = new();
    private readonly CheckBox _limit;
    private readonly NumericUpDown _megabytes = new() { Minimum = 1, Maximum = 1_048_576, Value = 512, TabStop = true, Width = 160 };
    private readonly CheckBox _restart;
    private readonly TextBox _status;
    private readonly Button _save;
    private readonly Button _retry;
    private JsonObject? _profile;
    private bool _saving;
    private readonly DirtyGuard _guard;

    public ContainerSettingsForm(AppSession session, string containerName)
    {
        _service = new ContainerService(session.Transport);
        _container = containerName;
        DialogUi.Setup(this, Strings.CtSettingsTitle(containerName), new Size(520, 420));

        var nameLabel = DialogUi.Caption(Strings.CtSettingsNameLabel);
        _name.AccessibleName = Strings.CtSettingsNameName;
        _name.Dock = DockStyle.Fill;
        _limit = new CheckBox { Text = Strings.CtCreateLimit, AccessibleName = Strings.CtCreateLimitName, AutoSize = true, UseMnemonic = true, TabStop = true, Margin = new Padding(3, 8, 3, 2) };
        var mbLabel = DialogUi.Caption(Strings.CtCreateMegabytesLabel);
        _megabytes.AccessibleName = Strings.CtCreateMegabytesName;
        _restart = new CheckBox { Text = Strings.CtCreateRestart, AccessibleName = Strings.CtCreateRestartName, AccessibleDescription = Strings.CtCreateRestartHint, AutoSize = true, UseMnemonic = true, TabStop = true, Margin = new Padding(3, 8, 3, 2) };
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, true, 60);
        _status.Height = 60;
        _save = DialogUi.Action(Strings.CtSave, Strings.CtSaveName);
        _retry = DialogUi.Action(Strings.CtRetry, Strings.CtRetryName);
        var cancel = DialogUi.Action(Strings.CtCancel, Strings.CtCancelName);
        cancel.DialogResult = DialogResult.Cancel;

        _limit.CheckedChanged += (_, _) => _megabytes.Enabled = _limit.Checked && _profile is not null;
        _name.TextChanged += (_, _) => UpdateButtons();
        _save.Click += async (_, _) => await SaveAsync();
        _retry.Click += async (_, _) => await LoadAsync();

        DialogUi.Stack(this, _status, nameLabel, _name, _limit, mbLabel, _megabytes, _restart, statusLabel, _status, DialogUi.ButtonRow(_save, _retry, cancel));
        AcceptButton = _save;
        CancelButton = cancel;
        ActiveControl = _name;
        SetEditable(false);

        // Cancel, Esc and the close button ask first when a value was changed after the settings were read.
        _guard = DirtyGuard.Attach(this);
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

    /// <summary>The name after saving (valid after DialogResult.OK).</summary>
    public string SavedName { get; private set; } = string.Empty;

    private void SetEditable(bool editable)
    {
        _name.Enabled = editable;
        _limit.Enabled = editable;
        _megabytes.Enabled = editable && _limit.Checked;
        _restart.Enabled = editable;
        _retry.Visible = !editable && !_saving;
        UpdateButtons();
    }

    private void UpdateButtons() => _save.Enabled = _profile is not null && !_saving && _name.Text.Trim().Length > 0;

    private async Task LoadAsync()
    {
        _status.Text = Strings.CtSettingsLoading;
        try
        {
            // The profile becomes savable only after every value written back on save was read exactly.
            var profile = await _service.GetProfileAsync(_container, _lifetime.Token);
            var bytes = ContainerProfile.MemoryLimitBytes(profile);
            _profile = profile;
            _name.Text = _container;
            _limit.Checked = bytes > 0;
            _megabytes.Value = bytes > 0 ? Math.Clamp(bytes / 1_048_576, 1, (long)_megabytes.Maximum) : 512;
            _restart.Checked = ContainerProfile.RestartPolicy(_profile);
            SetEditable(true);
            _guard.Rebase();
            _status.Text = Strings.CtSettingsLoaded;
            _name.Focus();
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.CtLoadFailed(FileStationForm.ErrorText(ex));
            SetEditable(false);
            _retry.Focus();
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task SaveAsync()
    {
        if (_profile is null || _saving)
        {
            return;
        }

        var newName = _name.Text.Trim();
        ContainerProfile.SetMemoryLimitBytes(_profile, _limit.Checked ? (long)_megabytes.Value * 1_048_576 : 0);
        ContainerProfile.SetRestartPolicy(_profile, _restart.Checked);
        _saving = true;
        _guard.Suppressed = true;
        SetEditable(false);
        _status.Text = Strings.CtSettingsSaving;
        try
        {
            await _service.SaveProfileAsync(_container, newName, _profile, _lifetime.Token);
            SavedName = newName;
            DialogResult = DialogResult.OK;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            // The values stay in the window. A refusal proves nothing was saved; a lost answer does not, and the text says so.
            var message = SaveOutcome.FromFailure(ex, failure => Strings.OperationFailedFor(_container, FileStationForm.ErrorText(failure))).Message;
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
            _guard.Suppressed = false;
            if (!IsDisposed)
            {
                SetEditable(_profile is not null);
            }
        }
    }
}
