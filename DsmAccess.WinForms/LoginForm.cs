using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

/// <summary>
/// Login form: saved profiles, credentials, optional upfront OTP, Secure SignIn and certificate pinning. Four independent consents
/// (profile, password, kept session, trusted device) that describe exactly what is stored after a sign-in; "Zapomnij dane logowania",
/// "Usuń profil" and "Wznów sesję" as separate actions; the stored session of the last profile is resumed at program start.
/// </summary>
internal sealed class LoginForm : Form
{
    private readonly CredentialStore _store;
    private readonly bool _autoResume;
    private readonly ComboBox _profiles = new();
    private readonly Button _deleteProfile = new();
    private readonly Button _forget = new();
    private readonly TextBox _address = new();
    private readonly TextBox _user = new();
    private readonly TextBox _password = new();
    private readonly TextBox _otp = new();
    private readonly CheckBox _showPassword = new();
    private readonly CheckBox _saveProfile = new();
    private readonly CheckBox _rememberPassword = new();
    private readonly CheckBox _keepSession = new();
    private readonly CheckBox _trustDevice = new();
    private readonly ComboBox _language = new();
    private readonly TextBox _status = new ReadOnlyTextBox();
    private readonly Label _verifyNumberCaption;
    private readonly TextBox _verifyNumber = new ReadOnlyTextBox();
    private readonly Button _signIn = new();
    private readonly Button _secure = new();
    private readonly Button _resume = new();
    private readonly Button _close = new();
    private readonly List<Control> _inputs = [];

    /// <summary>Current sign-in attempt; late callbacks of an earlier attempt or after closing are ignored.</summary>
    private readonly SignInAttemptTracker _attempts = new();

    /// <summary>
    /// The certificate policies this window created, each asking through <see cref="PromptForCertificateAsync"/>. When the window closes it
    /// releases them all: the transport of a successful sign-in lives on in the session and must neither ask through a
    /// closed window nor keep it (and the password field) reachable; the session sets its own prompt.
    /// </summary>
    private readonly List<ServerTrustPolicy> _trustPolicies = [];

    private List<NasProfile> _profileList = [];
    private CancellationTokenSource? _cts;
    private bool _busy;
    private bool _secureWaiting;
    private bool _syncingConsents;

    /// <summary>True when the selected profile has a readable stored session.</summary>
    private bool _hasStoredSession;

    /// <param name="store">Credential store.</param>
    /// <param name="autoResume">True at program start: the stored session of the last used profile is resumed.</param>
    /// <param name="notice">Shown and announced when the form opens (e.g. after the NAS ended the session).</param>
    public LoginForm(CredentialStore store, bool autoResume = false, string? notice = null)
    {
        _store = store;
        _autoResume = autoResume;
        Text = Strings.LoginTitle;
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        _profiles.DropDownStyle = ComboBoxStyle.DropDownList;
        _profiles.Width = 420;
        _profiles.AccessibleName = Strings.ProfileName;
        _profiles.SelectedIndexChanged += (_, _) => ApplySelectedProfile();

        _deleteProfile.Text = Strings.DeleteProfile;
        _deleteProfile.AccessibleName = Strings.DeleteProfileName;
        _deleteProfile.AutoSize = true;
        _deleteProfile.UseMnemonic = true;
        _deleteProfile.Click += (_, _) => DeleteSelectedProfile();

        _forget.Text = Strings.ForgetData;
        _forget.AccessibleName = Strings.ForgetDataName;
        _forget.AutoSize = true;
        _forget.UseMnemonic = true;
        _forget.Click += (_, _) => ForgetSelectedProfileData();

        _address.Width = 420;
        _address.AccessibleName = Strings.AddressName;
        _address.AccessibleDescription = Strings.AddressHint;

        _user.Width = 420;
        _user.AccessibleName = Strings.UserName;

        _password.Width = 420;
        _password.UseSystemPasswordChar = true;
        _password.AccessibleName = Strings.PasswordName;

        _showPassword.Text = Strings.ShowPassword;
        _showPassword.AccessibleName = Strings.ShowPasswordName;
        _showPassword.AccessibleDescription = Strings.ShowPasswordHint;
        _showPassword.AutoSize = true;
        _showPassword.UseMnemonic = true;
        _showPassword.CheckedChanged += (_, _) => _password.UseSystemPasswordChar = !_showPassword.Checked;

        _otp.Width = 420;
        _otp.MaxLength = 32;
        _otp.AccessibleName = Strings.OtpName;
        _otp.AccessibleDescription = Strings.OtpHint;

        // Four independent consents, all off for a new connection. Any secret needs the profile, so it can be found and deleted again.
        Consent(_saveProfile, Strings.SaveProfile, Strings.SaveProfileName, Strings.SaveProfileHint);
        Consent(_rememberPassword, Strings.RememberPassword, Strings.RememberPasswordName, Strings.RememberPasswordHint);
        Consent(_keepSession, Strings.KeepSession, Strings.KeepSessionName, Strings.KeepSessionHint);
        Consent(_trustDevice, Strings.TrustDevice, Strings.TrustDeviceName, Strings.TrustDeviceHint);

        _language.DropDownStyle = ComboBoxStyle.DropDownList;
        _language.Width = 420;
        _language.Items.AddRange(UiLanguages.ListItems(Strings.LanguageAuto));
        _language.SelectedIndex = UiLanguages.ListIndex(AppSettings.UiLanguage);
        _language.AccessibleName = Strings.LanguageName;
        _language.AccessibleDescription = Strings.LanguageHint;
        _language.SelectionChangeCommitted += (_, _) => SaveLanguage();

        _status.Multiline = true;
        _status.ReadOnly = true;
        _status.ScrollBars = ScrollBars.Vertical;
        _status.WordWrap = true;
        _status.Width = 420;
        _status.Height = 50;
        _status.AccessibleName = Strings.StatusName;
        _status.Text = Strings.StatusReady;

        // Secure SignIn number: its own read-only, focusable field, shown only while a number is known for the current attempt.
        _verifyNumberCaption = Caption(Strings.VerifyNumberLabel);
        _verifyNumberCaption.Visible = false;
        _verifyNumber.ReadOnly = true;
        _verifyNumber.TabStop = true;
        _verifyNumber.Width = 420;
        _verifyNumber.AccessibleName = Strings.VerifyNumberName;
        _verifyNumber.AccessibleDescription = Strings.VerifyNumberHint;
        _verifyNumber.Visible = false;

        _signIn.Text = Strings.SignIn;
        _signIn.AccessibleName = Strings.SignInName;
        _signIn.AutoSize = true;
        _signIn.UseMnemonic = true;
        _signIn.Click += async (_, _) => await SignInAsync(secure: false);

        _secure.Text = Strings.SecureSignIn;
        _secure.AccessibleName = Strings.SecureSignInName;
        _secure.AutoSize = true;
        _secure.UseMnemonic = true;
        _secure.Click += async (_, _) =>
        {
            if (_secureWaiting)
            {
                _cts?.Cancel();
            }
            else
            {
                await SignInAsync(secure: true);
            }
        };

        _resume.Text = Strings.ResumeSession;
        _resume.AccessibleName = Strings.ResumeSessionName;
        _resume.AutoSize = true;
        _resume.UseMnemonic = true;
        _resume.Enabled = false;
        _resume.Click += async (_, _) => await ResumeSelectedAsync();

        _close.Text = Strings.Close;
        _close.AccessibleName = Strings.CloseName;
        _close.AutoSize = true;
        _close.UseMnemonic = true;
        _close.Click += (_, _) =>
        {
            if (_busy)
            {
                _cts?.Cancel(); // Esc cancels a running sign-in first; a second press closes the form.
            }
            else
            {
                DialogResult = DialogResult.Cancel;
                Close();
            }
        };

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0, 12, 0, 0), TabStop = false };
        buttons.Controls.AddRange([_signIn, _secure, _resume, _close]);
        for (var i = 0; i < buttons.Controls.Count; i++)
        {
            buttons.Controls[i].TabIndex = i;
        }

        var profileActions = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Margin = new Padding(0), TabStop = false };
        profileActions.Controls.AddRange([_deleteProfile, _forget]);
        _deleteProfile.TabIndex = 0;
        _forget.TabIndex = 1;

        var layout = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink };
        Control[] ordered =
        [
            Caption(Strings.ProfileLabel), _profiles, profileActions,
            Caption(Strings.AddressLabel), _address,
            Caption(Strings.UserLabel), _user,
            Caption(Strings.PasswordLabel), _password, _showPassword,
            Caption(Strings.OtpLabel), _otp,
            _saveProfile,
            _rememberPassword,
            _keepSession,
            _trustDevice,
            Caption(Strings.LanguageLabel), _language,
            Caption(Strings.StatusLabel), _status,
            _verifyNumberCaption, _verifyNumber,
            buttons,
        ];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i]);
        }

        _saveProfile.CheckedChanged += (_, _) => SyncConsents(_saveProfile);
        _rememberPassword.CheckedChanged += (_, _) => SyncConsents(_rememberPassword);
        _keepSession.CheckedChanged += (_, _) => SyncConsents(_keepSession);
        _trustDevice.CheckedChanged += (_, _) => SyncConsents(_trustDevice);

        _inputs.AddRange([_profiles, _address, _user, _password, _showPassword, _otp, _saveProfile, _rememberPassword, _keepSession, _trustDevice, _language]);
        Controls.Add(layout);
        AcceptButton = _signIn;
        CancelButton = _close;

        // Assigning CancelButton gives the button DialogResult.Cancel, which would close this modal form on Esc even while a sign-in is
        // running. The click handler decides instead: the first Esc cancels the sign-in (and revokes Secure SignIn), the next one closes.
        _close.DialogResult = DialogResult.None;

        var lastProfile = AppSettings.LastProfileId;
        ReloadProfiles(selectId: lastProfile);
        ActiveControl = _profiles.Items.Count > 1 ? _profiles : _address;
        if (notice is not null)
        {
            _status.Text = notice;
        }

        Shown += async (_, _) =>
        {
            if (notice is not null)
            {
                DialogUi.Announce(_status, notice);
            }

            // A new version found at program start is offered here once nothing else is going on; installing it closes the program.
            AppUpdates.OfferWhenIdle(this, () => !_busy, () =>
            {
                DialogResult = DialogResult.Cancel;
                Close();
            });

            if (_autoResume && lastProfile is { } id && SelectedProfile?.Id == id && _hasStoredSession)
            {
                await ResumeSelectedAsync();
            }
        };
    }

    private static void Consent(CheckBox box, string text, string name, string hint)
    {
        box.Text = text;
        box.AccessibleName = name;
        box.AccessibleDescription = hint;
        box.AutoSize = true;
        box.UseMnemonic = true;
    }

    /// <summary>Checking a secret also checks "Zapisz profil"; unchecking the profile unchecks every secret.</summary>
    private void SyncConsents(CheckBox changed)
    {
        if (_syncingConsents)
        {
            return;
        }

        _syncingConsents = true;
        try
        {
            if (changed == _saveProfile && !_saveProfile.Checked)
            {
                _rememberPassword.Checked = false;
                _keepSession.Checked = false;
                _trustDevice.Checked = false;
            }
            else if (changed != _saveProfile && changed.Checked)
            {
                _saveProfile.Checked = true;
            }
        }
        finally
        {
            _syncingConsents = false;
        }
    }

    private void SetConsents(bool profile, bool password, bool session, bool device)
    {
        _syncingConsents = true;
        try
        {
            _saveProfile.Checked = profile || password || session || device;
            _rememberPassword.Checked = password;
            _keepSession.Checked = session;
            _trustDevice.Checked = device;
        }
        finally
        {
            _syncingConsents = false;
        }
    }

    /// <summary>Set after a successful sign-in together with DialogResult.OK.</summary>
    public AppSession? Session { get; private set; }

    private static Label Caption(string text) =>
        new() { Text = text, UseMnemonic = true, AutoSize = true, TabStop = false, Margin = new Padding(0, 8, 0, 2) };

    private void SaveLanguage()
    {
        var code = UiLanguages.CodeAt(_language.SelectedIndex);
        var saved = AppSettings.SaveUiLanguage(code);
        _status.Text = saved.Succeeded ? Strings.LanguageChanged : Strings.SettingsSaveFailed(saved);
    }

    // ---------------------------------------------------------------- profiles

    /// <summary>Reloads the list; a list that cannot be read is reported and never treated as "no profiles" for deletions.</summary>
    private void ReloadProfiles(Guid? selectId)
    {
        var list = _store.ListProfiles();
        _profileList = list.Profiles.ToList();
        _profiles.Items.Clear();
        _profiles.Items.Add(Strings.ProfileNone);
        foreach (var profile in _profileList)
        {
            _profiles.Items.Add($"{profile.DisplayName} ({profile.Account}, {profile.Connection})");
        }

        var index = selectId is { } id ? _profileList.FindIndex(p => p.Id == id) + 1 : 0;
        _profiles.SelectedIndex = Math.Max(index, 0);
        UpdateProfileActions();
        if (!list.Succeeded)
        {
            _status.Text = Strings.ProfilesUnreadable(Strings.SecretFailure(list.Failure!.Value, list.ErrorCode));
        }
        else if (list.Unreadable > 0)
        {
            _status.Text = Strings.ProfilesSkipped(list.Unreadable);
        }
    }

    private NasProfile? SelectedProfile => _profiles.SelectedIndex > 0 && _profiles.SelectedIndex <= _profileList.Count
        ? _profileList[_profiles.SelectedIndex - 1]
        : null;

    private void UpdateProfileActions()
    {
        var selected = SelectedProfile is not null && !_busy;
        _deleteProfile.Enabled = selected;
        _forget.Enabled = selected;
        _resume.Enabled = selected && _hasStoredSession;
    }

    /// <summary>
    /// Fills the form from the selected profile; the consents show what is stored right now. An item that cannot be read is reported
    /// and its box shows the profile's last known choice, so a failed read is never mistaken for "not stored".
    /// </summary>
    private void ApplySelectedProfile()
    {
        var profile = SelectedProfile;
        _hasStoredSession = false;
        if (profile is null)
        {
            SetConsents(profile: false, password: false, session: false, device: false);
            UpdateProfileActions();
            return;
        }

        _address.Text = profile.Connection.ToString();
        _user.Text = profile.Account;
        _otp.Text = string.Empty;

        var problems = new List<string>();
        var password = _store.ReadPassword(profile.Account, profile.Connection);
        _password.Text = password.Found ? password.Value! : string.Empty;
        var session = _store.ReadSession(profile.Account, profile.Connection);
        var device = _store.ReadDeviceToken(profile.Account, profile.Connection);
        Report(StoredItemKind.Password, password.Status, password.Failure, password.ErrorCode);
        Report(StoredItemKind.Session, session.Status, session.Failure, session.ErrorCode);
        Report(StoredItemKind.DeviceToken, device.Status, device.Failure, device.ErrorCode);

        _hasStoredSession = session.Found;
        SetConsents(
            profile: true,
            password: password.Found || (password.IsFailure && profile.RemembersPassword),
            session: session.Found || (session.IsFailure && session.Failure != SecretStoreFailure.Unreadable),
            device: device.Found || device.IsFailure);
        UpdateProfileActions();
        _status.Text = problems.Count > 0 ? string.Join(" ", problems) : Strings.StatusReady;

        void Report(StoredItemKind kind, SecretStoreStatus status, SecretStoreFailure failure, int code)
        {
            if (status == SecretStoreStatus.Failed)
            {
                problems.Add(Strings.StoredItemUnreadable(kind, failure, code));
            }
        }
    }

    private void ClearFields()
    {
        _address.Clear();
        _user.Clear();
        _password.Clear();
        _otp.Clear();
        SetConsents(profile: false, password: false, session: false, device: false);
    }

    /// <summary>"Usuń profil": profile and its secrets as one change; the pin only when no other profile uses the same server.</summary>
    private void DeleteSelectedProfile()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        if (!ConfirmDialog.YesNo(this, Text, Strings.DeleteProfileQuestion(profile.DisplayName)))
        {
            return;
        }

        var removal = _store.RemoveProfile(profile);
        if (!removal.Change.Succeeded)
        {
            Fail(Strings.ChangeFailed(removal.Change), _profiles);
            ReloadProfiles(selectId: profile.Id);
            return;
        }

        ClearFields();
        ReloadProfiles(selectId: null);
        _status.Text = removal.Pin switch
        {
            PinRemoval.KeptShared => Strings.ProfileDeletedPinKept(profile.DisplayName, removal.SharedWith),
            PinRemoval.KeptUnknownUsage => Strings.ProfileDeletedPinUnknown(profile.DisplayName),
            PinRemoval.Failed => Strings.ProfileDeletedPinFailed(profile.DisplayName),
            _ => Strings.ProfileDeleted(profile.DisplayName),
        };
        DialogUi.Announce(_status, _status.Text);
        _profiles.Focus();
    }

    /// <summary>"Zapomnij dane logowania": password, stored session and device token go; the profile and the pin stay.</summary>
    private void ForgetSelectedProfileData()
    {
        if (SelectedProfile is not { } profile)
        {
            return;
        }

        if (!ConfirmDialog.YesNo(this, Text, Strings.ForgetDataConfirm(profile.DisplayName)))
        {
            return;
        }

        var change = _store.ForgetAccountSecrets(profile.Account, profile.Connection);
        ReloadProfiles(selectId: profile.Id);
        if (!change.Succeeded)
        {
            Fail(Strings.ChangeFailed(change), _forget);
            return;
        }

        _status.Text = Strings.ForgetDataDone(profile.DisplayName);
        DialogUi.Announce(_status, _status.Text);
        _forget.Focus();
    }

    // ---------------------------------------------------------------- sign-in

    private void SetBusy(bool busy, bool secureWaiting = false)
    {
        if (busy)
        {
            // Everything but the status, Close and (while the phone is asked) Secure SignIn is disabled now: the focus goes to the status, which
            // says what the sign-in is doing, instead of falling to whatever control is enabled next.
            UiFocus.BeforeDisabling(
                _status,
                [.. _inputs.Select(input => (input, false)), (_signIn, false), (_secure, secureWaiting), (_deleteProfile, false), (_forget, false), (_resume, false)]);
        }

        _busy = busy;
        _secureWaiting = secureWaiting;
        foreach (var input in _inputs)
        {
            input.Enabled = !busy;
        }

        UpdateProfileActions();
        _signIn.Enabled = !busy;
        _secure.Enabled = !busy || secureWaiting;
        _secure.Text = secureWaiting ? Strings.SecureSignInCancel : Strings.SecureSignIn;
        _secure.AccessibleName = secureWaiting ? Strings.SecureSignInCancelName : Strings.SecureSignInName;
    }

    private void SetStatus(string text)
    {
        if (!IsDisposed)
        {
            _status.Text = text;
        }
    }

    private async Task SignInAsync(bool secure)
    {
        var parsed = AddressParser.Parse(_address.Text);
        if (parsed.Target is not { } target)
        {
            Fail(Strings.ParseError(parsed.Error), _address);
            return;
        }

        var account = _user.Text.Trim();
        if (account.Length == 0)
        {
            Fail(Strings.EnterUser, _user);
            return;
        }

        if (!secure && _password.Text.Length == 0)
        {
            Fail(Strings.EnterPassword, _password);
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var attempt = _attempts.Begin();
        var choices = new Consents(_saveProfile.Checked, _rememberPassword.Checked, _keepSession.Checked, _trustDevice.Checked);
        var selectedId = SelectedProfile is { } selected && selected.Matches(target, account) ? selected.Id : (Guid?)null;
        var flow = new PasswordFlow(_password.Text);
        SetBusy(true, secureWaiting: false);
        DsmTransport? transport = null;
        try
        {
            var connection = await ConnectAsync(target, choices.AnySecret, token);
            transport = connection.Transport;
            var maySaveSecrets = connection.MaySaveSecrets;

            // A device token is requested only with the user's consent and only when it can be stored (a token that cannot be kept would
            // leave a useless trusted device on the NAS). A stored token is sent only while the user still trusts this device.
            var requestDeviceToken = choices.TrustDevice && maySaveSecrets;
            var auth = new DsmAuthenticationService(transport);

            LoginResult result;
            if (secure)
            {
                SetBusy(true, secureWaiting: true);
                SetStatus(Strings.StatusWaitingApproval);
                result = await auth.SecureSignInAsync(account, requestDeviceToken,
                    onVerifyNumber: number => PostToUi(attempt, () => ShowVerifyNumber(attempt, number)),
                    cancellationToken: token);
            }
            else
            {
                var deviceId = choices.TrustDevice ? _store.ReadDeviceToken(account, target).ValueOrDefault : null;
                var passwordChange = new ForcedPasswordChange(
                    (challenge, ct) => PromptForNewPasswordAsync(attempt, account, flow, challenge, ct),
                    confirmed =>
                    {
                        flow.ConfirmedPassword = confirmed;
                        PostToUi(attempt, () => SetStatus(Strings.StatusPasswordChanged));
                    });
                result = await auth.SignInAsync(account, flow.CurrentPassword, _otp.Text, deviceId, requestDeviceToken, PromptForOtp, token, passwordChange);
            }

            ApplyConfirmedPassword(flow);

            var request = BuildPersistence(account, target, secure, result, maySaveSecrets, choices, selectedId);
            var change = _store.ApplySignIn(request);
            var sessionStored = change.Succeeded && request.Session.Kind == SecretChangeKind.Set;
            if (!change.Succeeded && (choices.SaveProfile || change.Outcome != CredentialChangeOutcome.NotApplied))
            {
                // Signed in anyway; the message says exactly what is (still) stored. Reading failures with nothing requested stay silent.
                MessageBox.Show(this, Strings.SignedInWithoutSaving(Strings.ChangeFailed(change)), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }

            if (change is { Succeeded: true, Profile: { } profile })
            {
                AppSettings.SaveLastProfileId(profile.Id);
            }

            // The friendly NAS name of window titles and confirmations is the saved profile's name, when there is one.
            var profileName = change is { Succeeded: true, Profile: { } saved } ? saved.DisplayName
                : SelectedProfile is { } chosen && chosen.Matches(target, account) ? chosen.DisplayName
                : null;
            var session = new AppSession(_store, transport, auth, target, account, sessionStored) { ProfileName = profileName };
            transport = null;
            Complete(session);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            transport?.Dispose();
            if (IsDisposed)
            {
                return;
            }

            SetBusy(false);
            var changed = ApplyConfirmedPassword(flow);
            var message = DescribeFailure(ex, flow);
            if (changed)
            {
                message += " " + Strings.PasswordAlreadyChanged;
            }

            SetStatus(message);
            if (!IsCancellation(ex))
            {
                MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            // Focus returns to the control that lets the user try again: the Secure SignIn button or the password.
            (secure ? (Control)_secure : _password).Focus();
        }
        finally
        {
            _attempts.End(attempt);
            HideVerifyNumber();
            _cts?.Dispose();
            _cts = null;
        }
    }

    /// <summary>Password state of one password sign-in; written from the networking core, read on the UI thread after the await.</summary>
    private sealed class PasswordFlow(string currentPassword)
    {
        public string CurrentPassword { get; } = currentPassword;

        /// <summary>Set only after the NAS confirmed a forced password change.</summary>
        public volatile string? ConfirmedPassword;

        /// <summary>True once the password-change dialog was shown in this attempt.</summary>
        public volatile bool PasswordChangeRequested;
    }

    /// <summary>After a confirmed change the password field holds the new password (also what "remember" stores). True if it changed.</summary>
    private bool ApplyConfirmedPassword(PasswordFlow flow)
    {
        if (flow.ConfirmedPassword is not { } confirmed || IsDisposed)
        {
            return false;
        }

        _password.Text = confirmed;
        return true;
    }

    private static string DescribeFailure(Exception ex, PasswordFlow flow) => ex switch
    {
        // The reset itself timed out: the password may or may not have changed.
        DsmException { OutcomeUnknown: true } when flow.PasswordChangeRequested && flow.ConfirmedPassword is null =>
            Strings.StatusFailed(Strings.PasswordChangeOutcomeUnknown),
        _ when IsCancellation(ex) && flow.PasswordChangeRequested && flow.ConfirmedPassword is null => Strings.PasswordChangeCancelled,
        _ => Describe(ex),
    };

    /// <summary>
    /// Runs <paramref name="action"/> on the UI thread if <paramref name="attempt"/> is still the current attempt both now and when the
    /// queued call runs; callbacks of an earlier attempt or arriving after the form closed are dropped.
    /// </summary>
    private void PostToUi(SignInAttempt attempt, Action action)
    {
        if (!_attempts.IsCurrent(attempt) || IsDisposed || Disposing || !IsHandleCreated)
        {
            return;
        }

        try
        {
            BeginInvoke(() =>
            {
                if (_attempts.IsCurrent(attempt) && !IsDisposed)
                {
                    action();
                }
            });
        }
        catch (InvalidOperationException)
        {
            // The window handle was destroyed between the check and the call: the attempt is over anyway.
        }
    }

    /// <summary>Shows the number once per distinct value: the first time it gets the focus, a later change is announced.</summary>
    private void ShowVerifyNumber(SignInAttempt attempt, int number)
    {
        if (!_attempts.TryAcceptNumber(attempt, number))
        {
            return;
        }

        var first = !_verifyNumber.Visible;
        _verifyNumber.Text = Strings.Number(number);
        _verifyNumberCaption.Visible = true;
        _verifyNumber.Visible = true;
        SetStatus($"{Strings.StatusWaitingApproval} {Strings.StatusVerifyNumber(number)}");
        if (first)
        {
            _verifyNumber.Focus();
        }
        else
        {
            DialogUi.Announce(_verifyNumber, Strings.VerifyNumberChanged(number));
        }
    }

    private void HideVerifyNumber()
    {
        if (IsDisposed)
        {
            return;
        }

        if (_verifyNumber.Focused)
        {
            _secure.Focus();
        }

        _verifyNumber.Visible = false;
        _verifyNumberCaption.Visible = false;
        _verifyNumber.Clear();
    }

    private void Fail(string message, Control focus)
    {
        _status.Text = Strings.StatusFailed(message);
        MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        focus.Focus();
    }

    private static bool IsCancellation(Exception ex) => DsmException.IsCancellation(ex) || ex is OperationCanceledException;

    private static string Describe(Exception ex) => ex switch
    {
        _ when IsCancellation(ex) => Strings.StatusCancelled,
        QuickConnectException qc => Strings.StatusFailed(Strings.WithDetails(Strings.QuickConnectError(qc.Kind), qc.Details ?? (qc.InnerException is null ? null : DsmException.Chain(qc.InnerException)))),
        DsmException { Kind: DsmErrorKind.Network, InnerException: { } inner } when ManagedTlsUnavailableException.Find(inner) is { Reason: ManagedTlsUnavailableReason.ProxyNotSupported } =>
            Strings.StatusFailed(Strings.WithDetails(Strings.ManagedTlsProxyUnsupported, DsmException.Chain(inner))),
        DsmException { Kind: DsmErrorKind.Network, IsTimeout: false, InnerException: { } inner } dsm => Strings.StatusFailed(Strings.WithDetails(Strings.DsmError(dsm) + " " + Strings.NetworkHintFor(DsmException.Chain(inner)), DsmException.Chain(inner))),
        DsmException dsm => Strings.StatusFailed(Strings.DsmError(dsm)),
        _ => Strings.StatusFailed(ex.Message),
    };

    /// <summary>The four consents of one attempt, read on the UI thread when it starts.</summary>
    private readonly record struct Consents(bool SaveProfile, bool RememberPassword, bool KeepSession, bool TrustDevice)
    {
        public bool AnySecret => RememberPassword || KeepSession || TrustDevice;
    }

    /// <summary>
    /// Turns the consents into the stored state after a successful sign-in: a checked item is stored (or kept, when this sign-in
    /// did not produce a new value: the password of Secure SignIn, a device token the NAS did not issue), an unchecked item is deleted.
    /// Without consent to store secrets for an HTTP endpoint every secret is deleted and only the profile may be saved.
    /// </summary>
    private SignInPersistence BuildPersistence(
        string account, NasConnectionTarget target, bool secure, LoginResult result, bool maySaveSecrets, Consents choices, Guid? selectedId)
    {
        var password = !choices.RememberPassword || !maySaveSecrets ? SecretChange.Remove
            : secure ? SecretChange.Keep
            : SecretChange.Set(_password.Text);
        var session = choices.KeepSession && maySaveSecrets && StoredDsmSession.From(result) is { } stored
            ? SecretChange.Set(stored.ToJson())
            : SecretChange.Remove;
        var device = !choices.TrustDevice || !maySaveSecrets ? SecretChange.Remove
            : string.IsNullOrEmpty(result.Did) ? SecretChange.Keep
            : SecretChange.Set(result.Did);
        return new SignInPersistence(account, target, choices.SaveProfile, password, session, device, selectedId);
    }

    private sealed record Connection(DsmTransport Transport, bool MaySaveSecrets);

    /// <summary>Resolves QuickConnect, asks for the HTTP consent when needed and builds the transport with the stored pin.</summary>
    private async Task<Connection> ConnectAsync(NasConnectionTarget target, bool rememberRequested, CancellationToken token)
    {
        var endpoint = target.Endpoint;
        if (endpoint is null)
        {
            SetStatus(Strings.StatusResolving);
            using var resolver = new QuickConnectResolver();
            endpoint = (await resolver.ResolveAsync(target.QuickConnectId!, token)).Endpoint;
        }

        // HTTPS is required; plain HTTP only for a typed/saved http:// address and only after a separate, never persisted consent.
        // QuickConnect routes are HTTPS only. The transport itself refuses HTTP without this consent.
        var consent = await TransportSecurity.AuthorizeAsync(target, endpoint, rememberRequested, PromptForInsecureHttpAsync, token);
        SetStatus(Strings.StatusConnecting(endpoint.ToString()));
        var policy = _store.CreateTrustPolicy(endpoint, PromptForCertificateAsync);
        _trustPolicies.Add(policy);
        return new Connection(new DsmTransport(endpoint, trustPolicy: policy, insecureHttpConsent: consent),
            TransportSecurity.MayPersistSecrets(endpoint, consent));
    }

    private void Complete(AppSession session)
    {
        Session = session;
        _busy = false; // lets OnFormClosing accept the close that follows a successful sign-in
        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>
    /// "Wznów sesję" (also at program start for the last profile): resumes the stored session with the authenticated probe of
    /// <see cref="DsmAuthenticationService.ResumeAsync(StoredDsmSession, CancellationToken)"/>. Expired: the stored copy is deleted.
    /// Unverified (network, certificate, unexpected answer): it is kept and the user can retry or sign in. No password is sent.
    /// </summary>
    private async Task ResumeSelectedAsync()
    {
        if (_busy || SelectedProfile is not { } profile)
        {
            return;
        }

        var stored = _store.ReadSession(profile.Account, profile.Connection);
        if (!stored.Found)
        {
            _hasStoredSession = false;
            UpdateProfileActions();
            Fail(stored.IsFailure ? Strings.StoredItemUnreadable(StoredItemKind.Session, stored.Failure, stored.ErrorCode) : Strings.NoStoredSession,
                _password);
            return;
        }

        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        var attempt = _attempts.Begin();
        SetBusy(true);
        DsmTransport? transport = null;
        try
        {
            var connection = await ConnectAsync(profile.Connection, rememberRequested: true, token);
            transport = connection.Transport;
            SetStatus(Strings.StatusResuming(transport.Endpoint.ToString()));
            var auth = new DsmAuthenticationService(transport);
            var outcome = await auth.ResumeAsync(stored.Value!, token);
            switch (outcome)
            {
                case SessionResumeOutcome.Resumed:
                    AppSettings.SaveLastProfileId(profile.Id);
                    var session = new AppSession(_store, transport, auth, profile.Connection, profile.Account, sessionStored: true) { ProfileName = profile.DisplayName };
                    transport = null;
                    Complete(session);
                    return;

                case SessionResumeOutcome.Expired:
                    var forgotten = _store.ForgetSession(profile.Account, profile.Connection);
                    _hasStoredSession = !forgotten.Succeeded;
                    SetConsents(_saveProfile.Checked, _rememberPassword.Checked, session: false, _trustDevice.Checked);
                    EndResume(forgotten.Succeeded
                        ? Strings.ResumeExpired
                        : Strings.ResumeExpiredNotDeleted(Strings.SecretFailure(forgotten.Failure, forgotten.ErrorCode)), _password);
                    return;

                default:
                    var reason = auth.LastResumeFailure is { } failure ? Describe(failure) : string.Empty;
                    EndResume(Strings.ResumeUnverified(reason), _resume);
                    return;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            if (!IsDisposed)
            {
                var message = IsCancellation(ex) ? Strings.StatusCancelled : Strings.ResumeUnverified(Describe(ex));
                EndResume(message, _resume, showDialog: !IsCancellation(ex));
            }
        }
        finally
        {
            transport?.Dispose();
            _attempts.End(attempt);
            _cts?.Dispose();
            _cts = null;
        }
    }

    private void EndResume(string message, Control focus, bool showDialog = true)
    {
        SetBusy(false);
        SetStatus(message);
        if (showDialog)
        {
            MessageBox.Show(this, message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        (focus.Enabled ? focus : _password).Focus();
    }

    // ---------------------------------------------------------------- modal prompts raised from the networking core

    private Task<string?> PromptForOtp(OtpChallenge challenge, CancellationToken cancellationToken)
    {
        string? code = null;
        if (!cancellationToken.IsCancellationRequested && !IsDisposed)
        {
            Invoke(() =>
            {
                using var dialog = new TwoFactorForm(challenge.PreviousCodeWasWrong);
                code = dialog.ShowDialog(this) == DialogResult.OK ? dialog.Code : null;
            });
        }

        return Task.FromResult(code);
    }

    /// <summary>
    /// Forced password change: shows <see cref="PasswordChangeForm"/> (again with the NAS refusal, if any). Returns null (cancel) when the
    /// attempt is no longer current, the form is closed or the user cancels. Success is reported later, only by the NAS answer.
    /// </summary>
    private Task<string?> PromptForNewPasswordAsync(
        SignInAttempt attempt, string account, PasswordFlow flow, PasswordChangeChallenge challenge, CancellationToken cancellationToken)
    {
        string? proposed = null;
        if (!cancellationToken.IsCancellationRequested && !IsDisposed && _attempts.IsCurrent(attempt))
        {
            flow.PasswordChangeRequested = true;
            Invoke(() =>
            {
                var previous = challenge.PreviousError is { } error ? Strings.PwChangeRefused(Strings.DsmError(error)) : null;
                using (var dialog = new PasswordChangeForm(account, flow.CurrentPassword, previous))
                {
                    proposed = dialog.ShowDialog(this) == DialogResult.OK ? dialog.NewPassword : null;
                }

                if (proposed is not null)
                {
                    SetStatus(Strings.StatusChangingPassword);
                }
            });
        }

        return Task.FromResult(proposed);
    }

    private Task<InsecureHttpDecision> PromptForInsecureHttpAsync(DsmEndpoint endpoint, bool rememberRequested, CancellationToken cancellationToken)
    {
        var decision = InsecureHttpDecision.Refuse;
        if (!cancellationToken.IsCancellationRequested)
        {
            Invoke(() =>
            {
                using var dialog = new InsecureHttpPromptForm(endpoint, rememberRequested);
                dialog.ShowDialog(this);
                decision = dialog.Decision;
            });
        }

        return Task.FromResult(decision);
    }

    /// <summary>
    /// Shows the certificate and reasons of the handshake that was refused (carried by the request). No second connection is
    /// made to read the certificate. Cancellation or a closed form counts as "reject".
    /// </summary>
    private Task<bool> PromptForCertificateAsync(CertificateTrustRequest request, CancellationToken cancellationToken)
    {
        var accepted = false;
        if (!cancellationToken.IsCancellationRequested && !IsDisposed)
        {
            Invoke(() =>
            {
                using var dialog = new CertificatePromptForm(request);
                accepted = dialog.ShowDialog(this) == DialogResult.OK;
            });
        }

        return Task.FromResult(accepted);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_busy && !e.Cancel && e.CloseReason == CloseReason.UserClosing)
        {
            _cts?.Cancel();
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        // Nothing queued by a sign-in attempt may touch the form after it closed.
        _attempts.EndAll();
        ReleaseTrustPrompts();
        base.OnFormClosed(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            ReleaseTrustPrompts(); // also when the window is disposed without being closed
        }

        base.Dispose(disposing);
    }

    /// <summary>Every policy this window created stops asking through it; a prompt set by the session meanwhile is kept.</summary>
    private void ReleaseTrustPrompts()
    {
        foreach (var policy in _trustPolicies)
        {
            policy.ReleasePrompt(this);
        }

        _trustPolicies.Clear();
    }
}
