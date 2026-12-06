using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>
/// Polish/English texts of the new-account form's secret handling: generated and revealed passwords, the clipboard, the password rules and the
/// explicit "never expires" choice. None of these texts takes the password as an argument, so none can contain it; they are spoken by screen
/// readers and shown in message boxes.
/// </summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- generated password stays hidden

    public static string UsersGenerateHint => L("UsersGenerateHint");

    public static string UsersGenerated => L("UsersGenerated");

    public static string UsersGeneratedWhileShown => L("UsersGeneratedWhileShown");

    public static string UsersGenerateTooLong => L("UsersGenerateTooLong", ("maxGeneratedLength", PasswordPolicy.MaxGeneratedLength));

    public static string UsersGeneratedUnseen => L("UsersGeneratedUnseen");

    // ---------------------------------------------------------------- explicit reveal / hide

    public static string UsersShowPassword => L("UsersShowPassword");
    public static string UsersShowPasswordName => Plain(UsersShowPassword);
    public static string UsersShowPasswordHint => L("UsersShowPasswordHint");

    public static string UsersHidePassword => L("UsersHidePassword");
    public static string UsersHidePasswordName => Plain(UsersHidePassword);

    public static string UsersPasswordNowShown => L("UsersPasswordNowShown");
    public static string UsersPasswordNowHidden => L("UsersPasswordNowHidden");

    // ---------------------------------------------------------------- clipboard (best effort, never the secret in a text)

    public static string UsersCopied => L("UsersCopied");

    public static string UsersCopyBusy => L("UsersCopyBusy");

    public static string UsersCopyFailed => L("UsersCopyFailed");

    public static string UsersNothingToCopy => L("UsersNothingToCopy");

    // ---------------------------------------------------------------- password rules

    public static string UsersRulesNone => L("UsersRulesNone");

    public static string UsersPolicyUnavailable(string reason) => L("UsersPolicyUnavailable", ("reason", Sentence(reason)));

    public static string UsersPasswordRulesUnmet(PasswordPolicy policy, IReadOnlyList<PasswordRule> unmet)
    {
        var lines = unmet.Select(rule => rule switch
        {
            PasswordRule.MinimumLength => UsersRuleLength(policy.MinimumLength ?? 0),
            PasswordRule.MixedCase => UsersRuleMixedCase,
            PasswordRule.Digit => UsersRuleDigit,
            PasswordRule.SpecialCharacter => UsersRuleSpecial,
            PasswordRule.ExcludeUsername => UsersRuleNoName,
            _ => UsersRuleNotCommon,
        });
        return L("UsersPasswordRulesUnmet", ("missing", string.Join(" ", lines)));
    }

    // ---------------------------------------------------------------- password expiry (explicit, never preselected)

    public static string UsersNeverExpire => L("UsersNeverExpire");
    public static string UsersNeverExpireName => Plain(UsersNeverExpire);
    public static string UsersNeverExpireHint => L("UsersNeverExpireHint");
}
