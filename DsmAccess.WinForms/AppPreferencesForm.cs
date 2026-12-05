using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// "Ustawienia programu": preferences of this program on this computer, separate from the administration of the NAS. Today:
/// the interface language (the same setting as on the sign-in form, applied after a restart) and where saved sign-in data is managed. Reached
/// from the hub ("Plik > Ustawienia programu…", Ctrl+,). Nothing here talks to the NAS.
/// </summary>
internal sealed class AppPreferencesForm : Form
{
    private readonly ComboBox _language = new();
    private readonly TextBox _status;
    private readonly Func<string, SettingsSaveResult> _save;
    private readonly int _initialIndex;

    public AppPreferencesForm(string? currentLanguage = null, Func<string, SettingsSaveResult>? save = null)
    {
        _save = save ?? AppSettings.SaveUiLanguage;
        DialogUi.Setup(this, Strings.PrefsTitle, new Size(560, 380));

        var languageLabel = DialogUi.Caption(Strings.PrefsLanguageLabel);
        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Dock = DockStyle.Fill;
        _language.TabStop = true;
        _language.AccessibleName = Strings.LanguageName;
        _language.AccessibleDescription = Strings.LanguageHint;
        _language.Items.AddRange(UiLanguages.ListItems(Strings.LanguageAuto));
        _initialIndex = UiLanguages.ListIndex(currentLanguage ?? AppSettings.UiLanguage);
        _language.SelectedIndex = _initialIndex;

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

        DialogUi.Stack(this, saved, languageLabel, _language, savedLabel, saved, statusLabel, _status, DialogUi.ButtonRow(ok, cancel));
        AcceptButton = ok;
        CancelButton = cancel;
        ActiveControl = _language;
    }

    /// <summary>The code of the language chosen in the list, such as "pl" or "en", or "system".</summary>
    public string ChosenLanguage => UiLanguages.CodeAt(_language.SelectedIndex);

    /// <summary>True after a successful save that changed the language (takes effect after a restart).</summary>
    public bool LanguageChanged { get; private set; }

    internal ComboBox LanguageBox => _language;

    internal string StatusText => _status.Text;

    /// <summary>Saves a changed language and closes; a failed save keeps the window open and says why in the status box.</summary>
    internal void Save()
    {
        if (_language.SelectedIndex == _initialIndex)
        {
            DialogResult = DialogResult.OK;
            return;
        }

        var result = _save(ChosenLanguage);
        if (!result.Succeeded)
        {
            _status.Text = Strings.SettingsSaveFailed(result);
            DialogUi.Announce(_status, _status.Text, NoticeKind.Failure);
            _language.Focus();
            return;
        }

        LanguageChanged = true;
        DialogResult = DialogResult.OK;
    }
}
