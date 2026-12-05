using System.Globalization;
using DsmAccess.Core.Common;
using DsmAccess.Core.Session;

namespace DsmAccess.WinForms;

/// <summary>Saved sign-in data, its lifecycle and session expiry.</summary>
internal static partial class Strings
{
    // Independent consents on the sign-in form
    public static string SaveProfile => L("SaveProfile");
    public static string SaveProfileName => Plain(SaveProfile);
    public static string SaveProfileHint => L("SaveProfileHint");
    public static string RememberPassword => L("RememberPassword");
    public static string RememberPasswordName => Plain(RememberPassword);
    public static string RememberPasswordHint => L("RememberPasswordHint");
    public static string KeepSession => L("KeepSession");
    public static string KeepSessionName => Plain(KeepSession);
    public static string KeepSessionHint => L("KeepSessionHint");

    // Actions on the sign-in form
    public static string ForgetData => L("ForgetData");
    public static string ForgetDataName => Plain(ForgetData);
    public static string ForgetDataConfirm(string name) => L("ForgetDataConfirm", ("name", name));
    public static string ForgetDataDone(string name) => L("ForgetDataDone", ("name", name));
    public static string ResumeSession => L("ResumeSession");
    public static string ResumeSessionName => Plain(ResumeSession);

    public static string DeleteProfileQuestion(string name) => L("DeleteProfileQuestion", ("name", name));
    public static string ProfileDeletedPinKept(string name, int others) => L("ProfileDeletedPinKept", ("name", name), ("others", others.ToString(CultureInfo.CurrentCulture)));
    public static string ProfileDeletedPinUnknown(string name) => L("ProfileDeletedPinUnknown", ("name", name));
    public static string ProfileDeletedPinFailed(string name) => L("ProfileDeletedPinFailed", ("name", name));

    // Resume
    public static string StatusResuming(string target) => L("StatusResuming", ("target", target));
    public static string ResumeExpired => L("ResumeExpired");
    public static string ResumeExpiredNotDeleted(string reason) => L("ResumeExpiredNotDeleted", ("reason", reason));
    public static string ResumeUnverified(string reason) => L("ResumeUnverified", ("reason", reason));
    public static string NoStoredSession => L("NoStoredSession");

    // Expiry while signed in
    public static string SessionExpiredNotice => L("SessionExpiredNotice");
    public static string StoredSessionNotDeleted(string reason) => L("StoredSessionNotDeleted", ("reason", reason));

    // Outcomes of saving / deleting
    public static string ItemName(StoredItemKind kind) => kind switch
    {
        StoredItemKind.Profile => L("ItemName.Profile"),
        StoredItemKind.Password => L("ItemName.Password"),
        StoredItemKind.Session => L("ItemName.Session"),
        StoredItemKind.DeviceToken => L("ItemName.DeviceToken"),
        _ => L("ItemName.Other"),
    };

    public static string ItemNames(IEnumerable<StoredItemKind> kinds) => string.Join(", ", kinds.Select(ItemName));

    public static string SecretFailure(SecretStoreFailure failure, int code) => failure switch
    {
        SecretStoreFailure.AccessDenied => L("SecretFailure.AccessDenied"),
        SecretStoreFailure.NoLogonSession => L("SecretFailure.NoLogonSession"),
        SecretStoreFailure.TooLarge => L("SecretFailure.TooLarge"),
        SecretStoreFailure.Unreadable => L("SecretFailure.Unreadable"),
        SecretStoreFailure.Unsupported => L("SecretFailure.Unsupported"),
        _ => L("SecretFailure.Other", ("code", code.ToString(CultureInfo.InvariantCulture))),
    };

    public static string ChangeFailed(CredentialChangeResult result)
    {
        var item = result.FailedItem is { } kind ? ItemName(kind) : L("ChangeFailed.1");
        var reason = SecretFailure(result.Failure, result.ErrorCode);
        return result.Outcome switch
        {
            CredentialChangeOutcome.NotApplied => L("ChangeFailed.NotApplied", ("item", item), ("reason", reason)),
            CredentialChangeOutcome.RolledBack => L("ChangeFailed.RolledBack", ("item", item), ("reason", reason)),
            _ => L("ChangeFailed.Other", ("item", item), ("reason", reason), ("itemNames", ItemNames(result.Inconsistent ?? []))),
        };
    }

    public static string SignedInWithoutSaving(string detail) => L("SignedInWithoutSaving", ("detail", detail));

    public static string ProfilesUnreadable(string reason) => L("ProfilesUnreadable", ("reason", reason));
    public static string ProfilesSkipped(int count) => L("ProfilesSkipped", ("count", count.ToString(CultureInfo.CurrentCulture)));
    public static string StoredItemUnreadable(StoredItemKind kind, SecretStoreFailure failure, int code) => L("StoredItemUnreadable", ("kind", ItemName(kind)), ("secretFailure", SecretFailure(failure, code)));

    // Settings file
    public static string SettingsSaveFailed(SettingsSaveResult result) => result.Status switch
    {
        SettingsSaveStatus.RefusedUnreadable => L("SettingsSaveFailed.RefusedUnreadable"),
        _ => L("SettingsSaveFailed.Other"),
    };
}
