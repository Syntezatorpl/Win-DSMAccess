using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>Sign-in flow strings: trusted device, Secure SignIn number, uncertain outcomes and the forced password change.</summary>
internal static partial class Strings
{
    // Trusted device
    public static string TrustDevice => T("Zaufaj temu u&rządzeniu", "Trust this d&evice");
    public static string TrustDeviceName => Plain(TrustDevice);
    public static string TrustDeviceHint => T("Kolejne logowania mogą nie wymagać kodu 2FA.", "Later sign-ins may skip the 2FA code.");

    // Secure SignIn verification number
    public static string VerifyNumberLabel => T("Numer do &wybrania na telefonie:", "&Number to confirm on your phone:");
    public static string VerifyNumberName => NameOf(VerifyNumberLabel);
    public static string VerifyNumberHint => T("Wybierz ten numer w aplikacji Secure SignIn.", "Select this number in the Secure SignIn app.");
    public static string VerifyNumberChanged(int number) => T($"Nowy numer: {Number(number)}.", $"New number: {Number(number)}.");
    public static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    // Uncertain outcomes and time limits
    public static string LoginOutcomeUnknown => T(
        "NAS nie odpowiedział; nie wiadomo, czy przyjął logowanie. Spróbuj ponownie z nowym kodem 2FA.",
        "The NAS did not answer; it is unknown whether it accepted the sign-in. Try again with a new 2FA code.");
    public static string PasswordChangeOutcomeUnknown => T(
        "NAS nie odpowiedział; nie wiadomo, czy zmienił hasło. Zaloguj się dotychczasowym hasłem, a jeśli to zawiedzie, nowym.",
        "The NAS did not answer; it is unknown whether it changed the password. Sign in with the old password and, if that fails, with the new one.");
    public static string SecureSignInTimeLimit => T(
        "Nie zatwierdzono logowania w wyznaczonym czasie. Spróbuj ponownie.",
        "The sign-in was not approved in time. Try again.");

    // Forced password change, as seen from the login form
    public static string StatusChangingPassword => T("Zmienianie hasła…", "Changing password…");
    public static string StatusPasswordChanged => T("Hasło zmienione. Logowanie…", "Password changed. Signing in…");
    public static string PasswordChangeCancelled => T("Anulowano. Hasła nie zmieniono.", "Cancelled. The password was not changed.");
    public static string PasswordAlreadyChanged => T("Hasło już zmieniono; w polu hasła jest nowe.", "Password already changed; the password field holds the new one.");

    // Forced password change dialog
    public static string PwChangeTitle => T("Wymagana zmiana hasła", "Password change required");
    public static string PwChangeIntro(string account) => T(
        $"DSM wymaga zmiany hasła konta {account}.",
        $"DSM requires a new password for account {account}.");
    public static string PwChangeNewLabel => T("&Nowe hasło:", "&New password:");
    public static string PwChangeNewName => NameOf(PwChangeNewLabel);
    public static string PwChangeConfirmLabel => T("&Powtórz nowe hasło:", "Con&firm new password:");
    public static string PwChangeConfirmName => NameOf(PwChangeConfirmLabel);
    public static string PwChangeStatusLabel => T("S&tan:", "S&tatus:");
    public static string PwChangeStatusName => NameOf(PwChangeStatusLabel);
    public static string PwChangeReady => T("Wpisz nowe hasło w obu polach.", "Type the new password in both fields.");
    public static string PwChangeOk => T("&Zmień hasło", "C&hange password");
    public static string PwChangeOkName => Plain(PwChangeOk);
    public static string PwChangeCancel => T("&Anuluj", "&Cancel");
    public static string PwChangeCancelName => Plain(PwChangeCancel);
    public static string PwChangeEmpty => T("Wpisz nowe hasło.", "Enter the new password.");
    public static string PwChangeMismatch => T("Hasła nie są identyczne.", "The passwords do not match.");
    public static string PwChangeSame => T("Nowe hasło musi się różnić od obecnego.", "The new password must differ from the current one.");
    public static string PwChangeRefused(string reason) => T(
        $"NAS odrzucił nowe hasło: {reason} Hasła nie zmieniono.",
        $"The NAS refused the new password: {reason} The password was not changed.");
}
