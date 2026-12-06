using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>Sign-in flow strings: trusted device, Secure SignIn number, uncertain outcomes and the forced password change.</summary>
internal static partial class Strings
{
    // Trusted device
    public static string TrustDevice => L("TrustDevice");
    public static string TrustDeviceName => Plain(TrustDevice);
    public static string TrustDeviceHint => L("TrustDeviceHint");

    // Secure SignIn verification number
    public static string VerifyNumberLabel => L("VerifyNumberLabel");
    public static string VerifyNumberName => NameOf(VerifyNumberLabel);
    public static string VerifyNumberHint => L("VerifyNumberHint");
    public static string VerifyNumberChanged(int number) => L("VerifyNumberChanged", ("number", Number(number)));
    public static string Number(int number) => number.ToString(CultureInfo.InvariantCulture);

    // Uncertain outcomes and time limits
    public static string LoginOutcomeUnknown => L("LoginOutcomeUnknown");
    public static string PasswordChangeOutcomeUnknown => L("PasswordChangeOutcomeUnknown");
    public static string SecureSignInTimeLimit => L("SecureSignInTimeLimit");

    // Forced password change, as seen from the login form
    public static string StatusChangingPassword => L("StatusChangingPassword");
    public static string StatusPasswordChanged => L("StatusPasswordChanged");
    public static string PasswordChangeCancelled => L("PasswordChangeCancelled");
    public static string PasswordAlreadyChanged => L("PasswordAlreadyChanged");

    // Forced password change dialog
    public static string PwChangeTitle => L("PwChangeTitle");
    public static string PwChangeIntro(string account) => L("PwChangeIntro", ("account", account));
    public static string PwChangeNewLabel => L("PwChangeNewLabel");
    public static string PwChangeNewName => NameOf(PwChangeNewLabel);
    public static string PwChangeConfirmLabel => L("PwChangeConfirmLabel");
    public static string PwChangeConfirmName => NameOf(PwChangeConfirmLabel);
    public static string PwChangeStatusLabel => L("PwChangeStatusLabel");
    public static string PwChangeStatusName => NameOf(PwChangeStatusLabel);
    public static string PwChangeReady => L("PwChangeReady");
    public static string PwChangeOk => L("PwChangeOk");
    public static string PwChangeOkName => Plain(PwChangeOk);
    public static string PwChangeCancel => L("PwChangeCancel");
    public static string PwChangeCancelName => Plain(PwChangeCancel);
    public static string PwChangeEmpty => L("PwChangeEmpty");
    public static string PwChangeMismatch => L("PwChangeMismatch");
    public static string PwChangeSame => L("PwChangeSame");
    public static string PwChangeRefused(string reason) => L("PwChangeRefused", ("reason", reason));
}
