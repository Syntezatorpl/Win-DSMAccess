using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>
/// The "new user" form. It owns everything that handles the new account's password so that the rules can be
/// tested without a window on screen:
/// <list type="bullet">
/// <item>Both password fields are masked (<c>UseSystemPasswordChar</c>, so assistive technology sees a password field) whenever the form
/// opens, also when it reopens with a kept draft. They are unmasked only by the user's own "Show password" and masked again by "Hide
/// password". Generating a password and copying it never change the masking.</item>
/// <item>The reveal button always says what it will do ("Show password" / "Hide password"), carries a description with the warning that
/// a screen reader can read a shown password aloud, and the change is announced. No text, announcement or message contains the password.</item>
/// <item>The password rules read from the NAS are listed; when they could not be read, the form says so instead of showing nothing, and the
/// generator assumes the strictest alphabet. A password that certainly breaks a rule is refused before anything is sent.</item>
/// <item>Password expiry is not decided here: a check box, unchecked by default, is the only way to <c>password_never_expire=true</c>.</item>
/// </list>
/// </summary>
internal sealed class NewAccountDialog : IDisposable
{
    private const string PasswordKey = "password";
    private const string ConfirmKey = "confirm";
    private const string RevealKey = "reveal";

    private readonly FieldsDialog _dialog;
    private readonly PasswordPolicyReading _policy;
    private readonly ISecretClipboard _clipboard;
    private readonly Action<string> _announce;
    private readonly Action<string, MessageBoxIcon> _show;
    private bool _generatedUnseen;
    private bool _warnedAboutUnseen;
    private bool _generating;

    /// <param name="clipboard">Where "Copy password" puts the secret; null is the Windows clipboard.</param>
    /// <param name="announce">Speaks a state change without moving the focus; null is a UI Automation notification of the form.</param>
    /// <param name="show">Shows a message the user must acknowledge; null is a message box owned by the form.</param>
    public NewAccountDialog(
        IReadOnlyList<DsmGroup> groups,
        PasswordPolicyReading policy,
        UserDraft? previous,
        ISecretClipboard? clipboard = null,
        Action<string>? announce = null,
        Action<string, MessageBoxIcon>? show = null)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _clipboard = clipboard ?? new WindowsSecretClipboard();

        var fields = new List<DialogField>
        {
            new TextField("name", Strings.UsersFieldName, Strings.UsersFieldNameName, previous?.Name ?? string.Empty),
            new TextField(PasswordKey, Strings.UsersFieldPassword, Strings.UsersFieldPasswordName, previous?.Password ?? string.Empty, true),
            new TextField(ConfirmKey, Strings.UsersFieldConfirm, Strings.UsersFieldConfirmName, previous?.Password ?? string.Empty, true),
            new NoteField("rules", Strings.UsersRulesLabel, Strings.UsersRulesName, RulesText(policy)),
            new CheckField("neverExpire", Strings.UsersNeverExpire, Strings.UsersNeverExpireName, previous?.PasswordExpiry == PasswordExpiryChoice.NeverExpires, Strings.UsersNeverExpireHint),
            new TextField("email", Strings.UsersFieldEmail, Strings.UsersFieldEmailName, previous?.Email ?? string.Empty),
            new TextField("description", Strings.UsersFieldDescription, Strings.UsersFieldDescriptionName, previous?.Description ?? string.Empty),
        };
        var assignable = groups.Where(g => !g.Name.Equals(DsmGroup.EveryoneName, StringComparison.OrdinalIgnoreCase)).Select(g => g.Name).ToList();
        fields.Add(new CheckListField("groups", Strings.UsersFieldGroups, Strings.UsersFieldGroupsName, assignable,
            (previous?.Groups ?? []).ToHashSet(StringComparer.Ordinal), Strings.UsersEveryoneNote));

        _dialog = new FieldsDialog(
            Strings.UsersCreateTitle,
            fields,
            Strings.UsersCreate,
            Strings.UsersCreateName,
            Check,
            unsavedAtStart: previous is not null,
            extraButtons:
            [
                new ExtraButton(Strings.UsersGenerate, Strings.UsersGenerateName, _ => Generate(), Strings.UsersGenerateHint),
                new ExtraButton(Strings.UsersShowPassword, Strings.UsersShowPasswordName, _ => ToggleReveal(), Strings.UsersShowPasswordHint, RevealKey),
                new ExtraButton(Strings.UsersCopyPassword, Strings.UsersCopyPasswordName, _ => Copy()),
            ]);
        _announce = announce ?? (text => DialogUi.Announce(_dialog, text));
        _show = show ?? ((text, icon) => MessageBox.Show(_dialog, text, _dialog.Text, MessageBoxButtons.OK, icon));

        // Typing in a password field is the user's own password: the "never seen" warning concerns generated text only.
        foreach (var key in new[] { PasswordKey, ConfirmKey })
        {
            ((TextBox)_dialog.ControlFor(key)).TextChanged += (_, _) =>
            {
                if (!_generating)
                {
                    _generatedUnseen = false;
                }
            };
        }
    }

    /// <summary>The window (tests read its controls; callers use <see cref="ShowDialog"/>).</summary>
    internal FieldsDialog Form => _dialog;

    /// <summary>True while the user has chosen to show the password.</summary>
    public bool PasswordRevealed => !_dialog.IsPasswordMasked(PasswordKey);

    public DialogResult ShowDialog(IWin32Window? owner) => _dialog.ShowDialog(owner);

    /// <summary>The account as typed, after the window closed with OK: nothing is trimmed in the password.</summary>
    public UserDraft ReadDraft()
    {
        var v = _dialog.Values;
        return new UserDraft(
            ((string)v["name"]).Trim(),
            (string)v[PasswordKey],
            ((string)v["description"]).Trim(),
            ((string)v["email"]).Trim(),
            ((List<string>)v["groups"]).Order().ToList(),
            (bool)v["neverExpire"] ? PasswordExpiryChoice.NeverExpires : PasswordExpiryChoice.NasDefault);
    }

    /// <summary>"Generate": a random password into both fields. The masking is left exactly as the user set it.</summary>
    internal void Generate()
    {
        if (_policy.Policy is { CanGenerate: false })
        {
            _show(Strings.UsersGenerateTooLong, MessageBoxIcon.Warning);
            return;
        }

        var v = _dialog.Values;
        var generated = PasswordPolicy.Generate(_policy.Policy, [((string)v["name"]).Trim(), ((string)v["description"]).Trim()]);
        _generating = true;
        try
        {
            _dialog.SetText(PasswordKey, generated);
            _dialog.SetText(ConfirmKey, generated);
        }
        finally
        {
            _generating = false;
        }

        _generatedUnseen = !PasswordRevealed;
        _warnedAboutUnseen = false;
        _show(PasswordRevealed ? Strings.UsersGeneratedWhileShown : Strings.UsersGenerated, MessageBoxIcon.Information);
    }

    /// <summary>"Show password" / "Hide password": the one place where the fields are unmasked, and only by the user's own action.</summary>
    internal void ToggleReveal()
    {
        var reveal = !PasswordRevealed;
        _dialog.SetPasswordVisible(PasswordKey, reveal);
        _dialog.SetPasswordVisible(ConfirmKey, reveal);
        if (reveal)
        {
            _generatedUnseen = false;
        }

        _dialog.SetExtraButton(
            RevealKey,
            reveal ? Strings.UsersHidePassword : Strings.UsersShowPassword,
            reveal ? Strings.UsersHidePasswordName : Strings.UsersShowPasswordName,
            reveal ? null : Strings.UsersShowPasswordHint);
        _announce(reveal ? Strings.UsersPasswordNowShown : Strings.UsersPasswordNowHidden);
    }

    /// <summary>"Copy password": to the clipboard with the opt-out formats. The masking does not change and no text contains the password.</summary>
    internal void Copy()
    {
        var password = _dialog.GetText(PasswordKey);
        if (password.Length == 0)
        {
            _show(Strings.UsersNothingToCopy, MessageBoxIcon.Information);
            return;
        }

        switch (_clipboard.Copy(password))
        {
            case SecretCopyResult.Copied:
                _generatedUnseen = false;
                _show(Strings.UsersCopied, MessageBoxIcon.Information);
                break;
            case SecretCopyResult.Busy:
                _show(Strings.UsersCopyBusy, MessageBoxIcon.Warning);
                break;
            default:
                _show(Strings.UsersCopyFailed, MessageBoxIcon.Warning);
                break;
        }
    }

    /// <summary>
    /// The checks before "Create". The messages name the problem and the broken rules, never the password. The confirmation is compared
    /// exactly (ordinal, no trimming). A generated password that was neither shown nor copied is flagged once.
    /// </summary>
    internal string? Validate(IReadOnlyDictionary<string, object> values) => Check(values).Problems.FirstOrDefault()?.Message;

    /// <summary>
    /// The same checks with the field of every problem: the name, the password and its confirmation (the mismatch belongs to the
    /// confirmation and relates to the password), the NAS rules (the password). Everything found is listed, nothing is trimmed, and the focus
    /// goes to the first faulty field after the message is dismissed. The warning about a generated password nobody has seen is shown only
    /// when nothing else is wrong, once per generated password.
    /// </summary>
    internal FieldCheck Check(IReadOnlyDictionary<string, object> values)
    {
        var check = new FieldCheck();
        if (((string)values["name"]).Trim().Length == 0)
        {
            check.Add("name", Strings.UsersNeedName);
        }

        var password = (string)values[PasswordKey];
        if (password.Length == 0)
        {
            check.Add(PasswordKey, Strings.UsersNeedPassword);
        }
        else if (!string.Equals(password, (string)values[ConfirmKey], StringComparison.Ordinal))
        {
            check.Add(ConfirmKey, Strings.UsersPasswordMismatch, PasswordKey);
        }
        else if (_policy.Policy is { } policy && policy.Unmet(password) is { Count: > 0 } unmet)
        {
            check.Add(PasswordKey, Strings.UsersPasswordRulesUnmet(policy, unmet));
        }

        if (check.IsValid && _generatedUnseen && !_warnedAboutUnseen)
        {
            _warnedAboutUnseen = true;
            check.Add(PasswordKey, Strings.UsersGeneratedUnseen);
        }

        return check;
    }

    /// <summary>The text of the rules box: the rules, or why there are none to list.</summary>
    internal static string RulesText(PasswordPolicyReading reading)
    {
        if (reading.Policy is not { } policy)
        {
            return Strings.UsersPolicyUnavailable(reading.Failure is { } failure ? AdminText.Reason(failure) : string.Empty);
        }

        return PolicyText(policy) is { Length: > 0 } rules ? rules : Strings.UsersRulesNone;
    }

    internal static string PolicyText(PasswordPolicy p)
    {
        var lines = new List<string>();
        if (p.MinimumLength is { } n)
        {
            lines.Add(Strings.UsersRuleLength(n));
        }

        if (p.MixedCase)
        {
            lines.Add(Strings.UsersRuleMixedCase);
        }

        if (p.Numeric)
        {
            lines.Add(Strings.UsersRuleDigit);
        }

        if (p.Special)
        {
            lines.Add(Strings.UsersRuleSpecial);
        }

        if (p.ExcludeUsername)
        {
            lines.Add(Strings.UsersRuleNoName);
        }

        if (p.ExcludeCommon)
        {
            lines.Add(Strings.UsersRuleNotCommon);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public void Dispose() => _dialog.Dispose();
}
