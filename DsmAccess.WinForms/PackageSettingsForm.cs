using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>
/// Package Center settings: automatic update policy, beta channel and update notifications. Each control saves as soon as it changes and
/// every control is disabled while saving; a failed save puts the control back to its old value.
/// "Gotowe" is both the default and the cancel button because nothing is pending: every change is already saved.
/// A save reads the settings again and refuses another administrator's change (the window then shows the current settings), and the
/// per-package lists of package-by-package mode are rebuilt from a fresh read of the installed packages, never from a snapshot of the window.
/// </summary>
internal sealed class PackageSettingsForm : Form
{
    private readonly PackageService _service;
    private readonly AppSession _session;
    private readonly ComboBox _mode = new();
    private readonly CheckBox _beta;
    private readonly CheckBox _desktop;
    private readonly CheckBox _email;
    private readonly Button _sources;
    private readonly Button _retry;
    private readonly Button _done;
    private readonly TextBox _status;
    private readonly CancellationTokenSource _lifetime = new();
    private PackageSettings? _settings;
    private bool _saving;
    private bool _suppress;

    public PackageSettingsForm(AppSession session, bool canManageSources)
    {
        _session = session;
        _service = new PackageService(session.Transport);
        DialogUi.Setup(this, Strings.PkgSettingsTitle, new Size(560, 460));

        var modeLabel = DialogUi.Caption(Strings.PkgSettingsModeLabel);
        _mode.DropDownStyle = ComboBoxStyle.DropDownList;
        _mode.AccessibleName = Strings.PkgSettingsModeName;
        _mode.AccessibleDescription = Strings.PkgSettingsModeDescription;
        _mode.Dock = DockStyle.Fill;
        _mode.Items.AddRange([Strings.PkgModeOff, Strings.PkgModeImportant, Strings.PkgModeLatest, Strings.PkgModeCustom]);

        _beta = Check(Strings.PkgSettingsBeta, Strings.PkgSettingsBetaName, null);
        _desktop = Check(Strings.PkgSettingsDesktop, Strings.PkgSettingsDesktopName, null);
        _email = Check(Strings.PkgSettingsEmail, Strings.PkgSettingsEmailName, null);
        _sources = DialogUi.Action(Strings.PkgSources, Strings.PkgSourcesName);
        _sources.Enabled = canManageSources;
        _retry = DialogUi.Action(Strings.CtRetry, Strings.CtRetryName);
        _done = DialogUi.Action(Strings.PkgSettingsDone, Strings.PkgSettingsDoneName);
        var statusLabel = DialogUi.Caption(Strings.PkgStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.PkgStatusName, true, 70);
        _status.Height = 70;

        _mode.SelectedIndexChanged += async (_, _) => await ApplyAsync(s => s.WithMode((AutoUpdateMode)_mode.SelectedIndex), Revert);
        _beta.CheckedChanged += async (_, _) => await ApplyAsync(s => s with { BetaChannel = _beta.Checked }, Revert);
        _desktop.CheckedChanged += async (_, _) => await ApplyAsync(s => s with { NotifyDsm = _desktop.Checked }, Revert);
        _email.CheckedChanged += async (_, _) => await ApplyAsync(s => s with { NotifyEmail = _email.Checked }, Revert);
        _sources.Click += (_, _) =>
        {
            using var dialog = new PackageSourcesForm(_session);
            dialog.ShowDialog(this);
        };
        _retry.Click += async (_, _) => await LoadAsync();
        _done.Click += (_, _) => Close();

        DialogUi.Stack(this, _status, modeLabel, _mode, _beta, _desktop, _email, _sources, statusLabel, _status, DialogUi.ButtonRow(_retry, _done));
        AcceptButton = _done;
        CancelButton = _done;
        ActiveControl = _mode;
        SetEnabled(false);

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

    private static CheckBox Check(string text, string name, string? description) =>
        new() { Text = text, AccessibleName = name, AccessibleDescription = description, AutoSize = true, UseMnemonic = true, TabStop = true, Margin = new Padding(3, 8, 3, 2) };

    private void SetEnabled(bool enabled)
    {
        _mode.Enabled = enabled;
        _beta.Enabled = enabled;
        _desktop.Enabled = enabled;
        _email.Enabled = enabled;
        _done.Enabled = !_saving;
        _retry.Enabled = !_saving;
    }

    /// <summary>Shows a stored value in the controls without triggering a save.</summary>
    private void Revert()
    {
        if (_settings is not { } s)
        {
            return;
        }

        _suppress = true;
        _mode.SelectedIndex = (int)s.Mode;
        _beta.Checked = s.BetaChannel;
        _desktop.Checked = s.NotifyDsm;
        _email.Checked = s.NotifyEmail;
        _suppress = false;
    }

    private async Task LoadAsync()
    {
        _status.Text = Strings.PkgSettingsLoading;
        SetEnabled(false);
        try
        {
            _settings = await _service.GetSettingsAsync(_lifetime.Token);
            Revert();
            SetEnabled(true);
            _status.Text = Strings.PkgSettingsLoaded;
            _mode.Focus();
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.PkgLoadFailed(Strings.PkgError(ex));
            _retry.Focus();
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    private async Task ApplyAsync(Func<PackageSettings, PackageSettings> change, Action revert)
    {
        if (_suppress || _saving || _settings is null)
        {
            return;
        }

        var updated = change(_settings);
        _saving = true;
        SetEnabled(false);
        _status.Text = Strings.PkgSettingsSaving;
        var concurrent = false;
        try
        {
            await _service.SaveSettingsAsync(_settings, updated, _lifetime.Token);
            _settings = updated;
            _status.Text = Strings.PkgSettingSaved;
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _status.Text = Strings.PkgSettingsSaveFailed(Strings.PkgError(ex));
            concurrent = ex is DsmException { Kind: DsmErrorKind.ConcurrentChange };
            revert();
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _saving = false;
                SetEnabled(_settings is not null);
            }
        }

        if (concurrent && !IsDisposed)
        {
            // Show what the NAS holds now; the refused change was not sent and can be made again on the current settings.
            var refused = _status.Text;
            await LoadAsync();
            if (!IsDisposed)
            {
                _status.Text = refused + Environment.NewLine + _status.Text;
            }
        }
    }
}
