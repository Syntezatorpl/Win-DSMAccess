using System.Globalization;
using DsmAccess.Core.Common;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

/// <summary>Saved sign-in data, its lifecycle and session expiry.</summary>
internal static partial class Strings
{
    // Independent consents on the sign-in form
    public static string SaveProfile => T("Zapisz pro&fil", "Save pro&file");
    public static string SaveProfileName => Plain(SaveProfile);
    public static string SaveProfileHint => T("Bez hasła. Wymagane dla trzech pozostałych opcji.", "No password. Required by the other three options.");
    public static string RememberPassword => T("Zapamiętaj hasł&o", "Remem&ber password");
    public static string RememberPasswordName => Plain(RememberPassword);
    public static string RememberPasswordHint => T("Inne programy na tym koncie Windows mogą je odczytać.", "Other programs under this Windows account can read it.");
    public static string KeepSession => T("Za&chowaj sesję po zamknięciu programu", "&Keep me signed in after closing");
    public static string KeepSessionName => Plain(KeepSession);
    public static string KeepSessionHint => T("Następne uruchomienie nie wymaga hasła.", "The next start needs no password.");

    // Actions on the sign-in form
    public static string ForgetData => T("Zapomnij &dane logowania", "Forget si&gn-in data");
    public static string ForgetDataName => Plain(ForgetData);
    public static string ForgetDataConfirm(string name) => T(
        $"Usunąć hasło, sesję i token urządzenia profilu „{name}”? Profil zostanie.",
        $"Delete the password, session and device token of profile \"{name}\"? The profile stays.");
    public static string ForgetDataDone(string name) => T(
        $"Usunięto dane logowania profilu „{name}”.",
        $"Sign-in data of profile \"{name}\" deleted.");
    public static string ResumeSession => T("Wznów s&esję", "Resu&me session");
    public static string ResumeSessionName => Plain(ResumeSession);

    public static string DeleteProfileQuestion(string name) => T(
        $"Usunąć profil „{name}” z zapisanym hasłem, sesją i tokenem urządzenia?",
        $"Delete profile \"{name}\" with its saved password, session and device token?");
    public static string ProfileDeletedPinKept(string name, int others) => T(
        $"Usunięto profil „{name}”. Przypięty certyfikat został; inne profile: {others.ToString(CultureInfo.CurrentCulture)}.",
        $"Profile \"{name}\" deleted. Pinned certificate kept; other profiles: {others.ToString(CultureInfo.CurrentCulture)}.");
    public static string ProfileDeletedPinUnknown(string name) => T(
        $"Usunięto profil „{name}”. Przypięty certyfikat został: nie udało się sprawdzić, czy używają go inne profile.",
        $"Profile \"{name}\" deleted. Pinned certificate kept: could not check whether other profiles use it.");
    public static string ProfileDeletedPinFailed(string name) => T(
        $"Usunięto profil „{name}”, ale nie udało się usunąć przypiętego certyfikatu.",
        $"Profile \"{name}\" deleted, but the pinned certificate could not be deleted.");

    // Resume
    public static string StatusResuming(string target) => T($"Wznawianie sesji z {target}…", $"Resuming the session with {target}…");
    public static string ResumeExpired => T("Zapisana sesja wygasła. Zaloguj się hasłem.", "The saved session has expired. Sign in with the password.");
    public static string ResumeExpiredNotDeleted(string reason) => T(
        $"Zapisana sesja wygasła, ale nie udało się jej usunąć ({reason}). Zaloguj się hasłem.",
        $"The saved session has expired but could not be deleted ({reason}). Sign in with the password.");
    public static string ResumeUnverified(string reason) => T(
        $"Nie udało się sprawdzić zapisanej sesji. {reason} Spróbuj ponownie albo zaloguj się hasłem.",
        $"Could not check the saved session. {reason} Try again or sign in with the password.");
    public static string NoStoredSession => T("Ten profil nie ma zapisanej sesji.", "This profile has no saved session.");

    // Expiry while signed in
    public static string SessionExpiredNotice => T(
        "Sesja wygasła. Zaloguj się ponownie i sprawdź stan przerwanej operacji.",
        "Session expired. Sign in again and check the interrupted operation.");
    public static string StoredSessionNotDeleted(string reason) => T(
        $"Nie udało się usunąć zapisanej sesji ({reason}). Użyj „Zapomnij dane logowania”.",
        $"Could not delete the saved session ({reason}). Use \"Forget sign-in data\".");

    // Outcomes of saving / deleting
    public static string ItemName(StoredItemKind kind) => kind switch
    {
        StoredItemKind.Profile => T("profil", "profile"),
        StoredItemKind.Password => T("hasło", "password"),
        StoredItemKind.Session => T("sesja", "session"),
        StoredItemKind.DeviceToken => T("token urządzenia", "device token"),
        _ => T("przypięty certyfikat", "pinned certificate"),
    };

    public static string ItemNames(IEnumerable<StoredItemKind> kinds) => string.Join(", ", kinds.Select(ItemName));

    public static string SecretFailure(SecretStoreFailure failure, int code) => failure switch
    {
        SecretStoreFailure.AccessDenied => T("Menedżer poświadczeń odmówił dostępu", "Credential Manager denied access"),
        SecretStoreFailure.NoLogonSession => T("Menedżer poświadczeń jest niedostępny w tej sesji Windows", "Credential Manager is not available in this Windows session"),
        SecretStoreFailure.TooLarge => T("wartość jest za duża dla Menedżera poświadczeń", "the value is too large for Credential Manager"),
        SecretStoreFailure.Unreadable => T("zapisane dane są nieczytelne", "the saved data is unreadable"),
        SecretStoreFailure.Unsupported => T("Menedżer poświadczeń jest niedostępny w tym systemie", "Credential Manager is not available on this system"),
        _ => T($"błąd systemu Windows {code.ToString(CultureInfo.InvariantCulture)}", $"Windows error {code.ToString(CultureInfo.InvariantCulture)}"),
    };

    public static string ChangeFailed(CredentialChangeResult result)
    {
        var item = result.FailedItem is { } kind ? ItemName(kind) : T("dane", "data");
        var reason = SecretFailure(result.Failure, result.ErrorCode);
        return result.Outcome switch
        {
            CredentialChangeOutcome.NotApplied => T(
                $"Nie udało się odczytać zapisanych danych ({item}: {reason}). Niczego nie zmieniono.",
                $"Could not read the saved data ({item}: {reason}). Nothing was changed."),
            CredentialChangeOutcome.RolledBack => T(
                $"Nie udało się zapisać lub usunąć: {item} ({reason}). Przywrócono poprzedni stan.",
                $"Could not save or delete: {item} ({reason}). The previous state was restored."),
            _ => T(
                $"Nie udało się zapisać lub usunąć: {item} ({reason}) ani przywrócić: {ItemNames(result.Inconsistent ?? [])}. Sprawdź dane i w razie potrzeby użyj „Zapomnij dane logowania”.",
                $"Could not save or delete: {item} ({reason}), nor restore: {ItemNames(result.Inconsistent ?? [])}. Check the data and use \"Forget sign-in data\" if needed."),
        };
    }

    public static string SignedInWithoutSaving(string detail) => T(
        $"Zalogowano. {detail}", $"Signed in. {detail}");

    public static string ProfilesUnreadable(string reason) => T(
        $"Nie udało się odczytać zapisanych profili ({reason}). Niczego nie zmieniono.",
        $"Could not read the saved profiles ({reason}). Nothing was changed.");
    public static string ProfilesSkipped(int count) => T(
        $"Pominięto nieczytelne profile: {count.ToString(CultureInfo.CurrentCulture)}.",
        $"Unreadable profiles skipped: {count.ToString(CultureInfo.CurrentCulture)}.");
    public static string StoredItemUnreadable(StoredItemKind kind, SecretStoreFailure failure, int code) => T(
        $"Nie udało się odczytać: {ItemName(kind)} ({SecretFailure(failure, code)}).",
        $"Could not read: {ItemName(kind)} ({SecretFailure(failure, code)}).");

    // Settings file
    public static string SettingsSaveFailed(SettingsSaveResult result) => result.Status switch
    {
        SettingsSaveStatus.RefusedUnreadable => T(
            "Nie zapisano ustawienia: plik ustawień jest nieczytelny albo pochodzi z nowszej wersji programu.",
            "Setting not saved: the settings file is unreadable or comes from a newer version of the program."),
        _ => T("Nie udało się zapisać pliku ustawień.", "Could not save the settings file."),
    };
}
