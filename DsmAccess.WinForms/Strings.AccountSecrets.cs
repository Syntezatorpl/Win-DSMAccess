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

    public static string UsersGenerateHint => T("Zastępuje hasło w obu polach losowym.", "Replaces the password in both fields with a random one.");

    public static string UsersGenerated => T(
        "Wygenerowano hasło; jest ukryte. Odczytasz je przez „Pokaż hasło” albo „Kopiuj hasło”.",
        "Password generated; it is hidden. Use \"Show password\" or \"Copy password\" to get it.");

    public static string UsersGeneratedWhileShown => T("Wygenerowano hasło; jest widoczne.", "Password generated; it is visible.");

    public static string UsersGenerateTooLong => T(
        $"NAS wymaga hasła dłuższego niż {PasswordPolicy.MaxGeneratedLength} znaków. Wpisz je samodzielnie.",
        $"The NAS requires a password longer than {PasswordPolicy.MaxGeneratedLength} characters. Type it yourself.");

    public static string UsersGeneratedUnseen => T(
        "Wygenerowanego hasła nie pokazano ani nie skopiowano, a po utworzeniu konta nie da się go odczytać. Naciśnij „Utwórz” ponownie, aby mimo to utworzyć konto.",
        "The generated password was neither shown nor copied, and it cannot be read later. Press \"Create\" again to create the account anyway.");

    // ---------------------------------------------------------------- explicit reveal / hide

    public static string UsersShowPassword => T("Poka&ż hasło", "Sho&w password");
    public static string UsersShowPasswordName => Plain(UsersShowPassword);
    public static string UsersShowPasswordHint => T("Czytnik ekranu będzie mógł odczytać hasło.", "A screen reader will be able to read the password.");

    public static string UsersHidePassword => T("Ukr&yj hasło", "&Hide password");
    public static string UsersHidePasswordName => Plain(UsersHidePassword);

    public static string UsersPasswordNowShown => T("Hasło widoczne; czytnik ekranu może je odczytać.", "Password visible; a screen reader can read it.");
    public static string UsersPasswordNowHidden => T("Hasło ukryte.", "Password hidden.");

    // ---------------------------------------------------------------- clipboard (best effort, never the secret in a text)

    public static string UsersCopied => T(
        "Skopiowano hasło; zostaje w schowku do następnego kopiowania. Historia i synchronizacja schowka mogą je zachować: pominięcie to tylko prośba.",
        "Password copied; it stays on the clipboard until you copy something else. Clipboard history and sync may keep it: skipping is only a request.");

    public static string UsersCopyBusy => T(
        "Schowek jest zajęty przez inny program; hasła nie skopiowano. Spróbuj ponownie.",
        "The clipboard is in use by another program; the password was not copied. Try again.");

    public static string UsersCopyFailed => T("Nie udało się skopiować hasła do schowka.", "Could not copy the password to the clipboard.");

    public static string UsersNothingToCopy => T("Brak hasła do skopiowania.", "No password to copy.");

    // ---------------------------------------------------------------- password rules

    public static string UsersRulesNone => T(
        "NAS nie podał reguł haseł. Może jednak odrzucić hasło przy tworzeniu konta.",
        "The NAS reported no password rules. It can still reject the password when the account is created.");

    public static string UsersPolicyUnavailable(string reason) => T(
        $"Nie udało się odczytać reguł haseł: {Sentence(reason)} NAS może odrzucić hasło przy tworzeniu konta.",
        $"Could not read the password rules: {Sentence(reason)} The NAS may reject the password when the account is created.");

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
        return T(
            "Hasło nie spełnia reguł NAS-a. Brakuje: " + string.Join(" ", lines),
            "The password does not meet the NAS rules. Missing: " + string.Join(" ", lines));
    }

    // ---------------------------------------------------------------- password expiry (explicit, never preselected)

    public static string UsersNeverExpire => T("Hasło nigdy nie &wygasa", "Password &never expires");
    public static string UsersNeverExpireName => Plain(UsersNeverExpire);
    public static string UsersNeverExpireHint => T("Niezaznaczone: obowiązuje polityka haseł NAS-a.", "Unchecked: the NAS password policy applies.");
}
