using DsmAccess.Core.Common;
using DsmAccess.Core.Updates;

namespace DsmAccess.WinForms;

/// <summary>
/// "Ustawienia programu": preferences of this program on this computer, separate from the administration of the NAS: the interface language
/// (the same setting as on the sign-in form, applied after a restart), the check for a new version at program start and the update channel,
/// and where saved sign-in data is managed. Reached from the hub ("Plik > Ustawienia programu…", Ctrl+,). Nothing here talks to the NAS.
/// </summary>
internal sealed class AppPreferencesForm : Form
{
    private readonly ComboBox _language = new();
    private readonly CheckBox _checkUpdates = new();
    private readonly ComboBox _channel = new();
    private readonly TextBox _status;
    private readonly Func<string, SettingsSaveResult> _save;
    private readonly Func<bool, UpdateChannel, SettingsSaveResult> _saveUpdates;
    private readonly int _initialIndex;
    private readonly bool _initialCheck;
    private readonly UpdateChannel _initialChannel;

    public AppPreferencesForm(
        string? currentLanguage = null,
        Func<string, SettingsSaveResult>? save = null,
        bool? checkForUpdates = null,
        UpdateChannel? channel = null,
        Func<bool, UpdateChannel, SettingsSaveResult>? saveUpdates = null)
    {
        _save = save ?? AppSettings.SaveUiLanguage;
        _saveUpdates = saveUpdates ?? AppSettings.SaveUpdatePreferences;
        DialogUi.Setup(this, Strings.PrefsTitle, new Size(560, 460));

        var languageLabel = DialogUi.Caption(Strings.PrefsLanguageLabel);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Dock = DockStyle.Fill;
        _language.TabStop = true;
        _language.AccessibleName = Strings.LanguageName;
        _language.AccessibleDescription = Strings.LanguageHint;
        _language.Items.AddRange(UiLanguages.ListItems(Strings.LanguageAuto));
        _initialIndex = UiLanguages.ListIndex(currentLanguage ?? AppSettings.UiLanguage);
        _language.SelectedIndex = _initialIndex;

        _initialCheck = checkForUpdates ?? AppSettings.CheckForUpdatesAtStartup;
        _checkUpdates.Text = Strings.PrefsUpdatesCheck;
        _checkUpdates.AccessibleName = Strings.PrefsUpdatesCheckName;
        _checkUpdates.AutoSize = true;
        _checkUpdates.UseMnemonic = true;
        _checkUpdates.TabStop = true;
        _checkUpdates.Checked = _initialCheck;

        var channelLabel = DialogUi.Caption(Strings.PrefsChannelLabel);
        _initialChannel = channel ?? AppSettings.UpdateChannel;
        _channel.DropDownStyle = ComboBoxStyle.DropDownList;
        _channel.Dock = DockStyle.Fill;
        _channel.TabStop = true;
        _channel.AccessibleName = Strings.PrefsChannelName;
        _channel.AccessibleDescription = Strings.PrefsChannelHint;
        _channel.Items.AddRange([Strings.PrefsChannelStable, Strings.PrefsChannelBeta]);
        _channel.SelectedIndex = _initialChannel == UpdateChannel.Beta ? 1 : 0;

        var savedLabel = DialogUi.Caption(Strings.PrefsSavedDataLabel);
        var saved = DialogUi.ReadOnlyText(Strings.PrefsSavedDataName, true, 110);
        saved.Text = Strings.PrefsSavedDataText;
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.PrefsStatusName, false);
        _status.Text = Strings.PrefsScope;

        var ok = DialogUi.Action(Strings.ApSave, Strings.PrefsSaveName);
        var cancel = DialogUi.Action(Strings.ApCancelButton, Strings.ApCancelButtonName);
        cancel.DialogResult = DialogResult.Cancel;
        ok.Click += (_, _) => Save();

        DialogUi.Stack(
            this,
            saved,
            languageLabel,
            _language,
            _checkUpdates,
            channelLabel,
            _channel,
            savedLabel,
            saved,
            statusLabel,
            _status,
            DialogUi.ButtonRow(ok, cancel));
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _language;
    }

    /// <summary>The code of the language chosen in the list, such as "pl" or "en", or "system".</summary>
    public string ChosenLanguage => UiLanguages.CodeAt(_language.SelectedIndex);

    /// <summary>The update channel chosen in the list.</summary>
    public UpdateChannel ChosenChannel => _channel.SelectedIndex == 1 ? UpdateChannel.Beta : UpdateChannel.Stable;

    /// <summary>True after a successful save that changed the language (takes effect after a restart).</summary>
    public bool LanguageChanged { get; private set; }

    internal ComboBox LanguageBox => _language;

    internal CheckBox CheckUpdatesBox => _checkUpdates;

    internal ComboBox ChannelBox => _channel;

    internal string StatusText => _status.Text;

    /// <summary>
    /// Saves what changed and closes; a failed save keeps the window open and says why in the status box. The update preferences apply from
    /// the next check: the next start of the program, or Help > Check for updates.
    /// </summary>
    internal void Save()
    {
        if (_language.SelectedIndex != _initialIndex)
        {
            var result = _save(ChosenLanguage);
            if (!result.Succeeded)
            {
                Fail(result, _language);
                return;
            }

            LanguageChanged = true;
        }

        if (_checkUpdates.Checked != _initialCheck || ChosenChannel != _initialChannel)
        {
            var result = _saveUpdates(_checkUpdates.Checked, ChosenChannel);
            if (!result.Succeeded)
            {
                Fail(result, _checkUpdates);
                return;
            }
        }

        DialogResult = DialogResult.OK;
    }

    private void Fail(SettingsSaveResult result, Control focus)
    {
        _status.Text = Strings.SettingsSaveFailed(result);
        DialogUi.Announce(_status, _status.Text, NoticeKind.Failure);
        focus.Focus();
    }
}
