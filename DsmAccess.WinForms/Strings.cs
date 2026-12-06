using System.Globalization;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;

namespace DsmAccess.WinForms;

/// <summary>
/// The texts of the interface. They are not written here but in one file per language, <c>Languages\&lt;code&gt;.ini</c> (TRANSLATING.md):
/// every member reads its text by key with <see cref="L(string)"/>, and the values the text names, such as <c>{name}</c>, are passed by name.
/// The language follows the Windows display language unless chosen with <see cref="SetLanguage"/>; <see cref="UiLanguages"/> loads the files.
/// </summary>
internal static partial class Strings
{
    private static volatile UiLanguage _language = UiLanguages.ForCulture(CultureInfo.CurrentUICulture);

    /// <summary>The language of the interface.</summary>
    public static UiLanguage Language => _language;

    /// <summary>A language code such as "pl" or "en"; "system", null or a code without a language file for automatic selection.</summary>
    public static void SetLanguage(string? code) =>
        _language = UiLanguages.Find(code) ?? UiLanguages.ForCulture(CultureInfo.CurrentUICulture);

    /// <summary>
    /// The text of <paramref name="key"/> in the interface language; in English when the language file lacks it. A key that English lacks
    /// too (a mistake that the tests of the language files catch) is shown as "[key]".
    /// </summary>
    private static string L(string key)
    {
        var language = _language;
        return language.Texts.TryGetValue(key, out var text) || UiLanguages.Reference.Texts.TryGetValue(key, out text) ? text : "[" + key + "]";
    }

    /// <summary>The text of <paramref name="key"/> with its placeholders, <c>{name}</c>, replaced by the values passed under those names.</summary>
    private static string L(string key, params ReadOnlySpan<(string Name, object? Value)> values) => TextTemplate.Format(L(key), values);

    /// <summary>
    /// The culture of dates written with month or weekday names: the Windows regional format when it is in the interface language, otherwise the
    /// interface language's own, so an English interface never says "lis" and a Polish one never "Nov". Numbers and dates
    /// written only with digits keep the regional format.
    /// </summary>
    public static CultureInfo DateNamesCulture
    {
        get
        {
            var regional = CultureInfo.CurrentCulture;
            var language = _language.Culture;
            return regional.TwoLetterISOLanguageName.Equals(language.TwoLetterISOLanguageName, StringComparison.OrdinalIgnoreCase)
                ? regional
                : language;
        }
    }

    // Yes/No questions (ConfirmDialog.YesNo): the buttons are in the interface language, not in the language of Windows.
    public static string YesAction => L("YesAction");
    public static string NoAction => L("NoAction");

    /// <summary>Removes the mnemonic ampersand for use in AccessibleName.</summary>
    public static string Plain(string text) => text.Replace("&", string.Empty, StringComparison.Ordinal);

    /// <summary>The accessible name that belongs to a label or a button text: no mnemonic ampersand, no trailing colon, no trailing ellipsis.</summary>
    private static string NameOf(string label) => Plain(label).TrimEnd(':', '…');

    // Login form
    public static string LoginTitle => L("LoginTitle");
    public static string ProfileLabel => L("ProfileLabel");
    public static string ProfileName => NameOf(ProfileLabel);
    public static string ProfileNone => L("ProfileNone");
    public static string DeleteProfile => L("DeleteProfile");
    public static string DeleteProfileName => Plain(DeleteProfile);
    public static string LanguageLabel => L("LanguageLabel");
    public static string LanguageName => NameOf(LanguageLabel);
    public static string LanguageHint => L("LanguageHint");
    public static string LanguageAuto => L("LanguageAuto");
    public static string LanguageChanged => L("LanguageChanged");
    public static string ProfileDeleted(string name) => L("ProfileDeleted", ("name", name));
    public static string AddressLabel => L("AddressLabel");
    public static string AddressName => NameOf(AddressLabel);
    public static string AddressHint => L("AddressHint");
    public static string UserLabel => L("UserLabel");
    public static string UserName => NameOf(UserLabel);
    public static string PasswordLabel => L("PasswordLabel");
    public static string ShowPassword => L("ShowPassword");
    public static string ShowPasswordName => Plain(ShowPassword);
    public static string ShowPasswordHint => L("ShowPasswordHint");
    public static string PasswordName => NameOf(PasswordLabel);
    public static string OtpLabel => L("OtpLabel");
    public static string OtpName => NameOf(OtpLabel);
    public static string OtpHint => L("OtpHint");
    public static string SignIn => L("SignIn");
    public static string SignInName => Plain(SignIn);
    public static string SecureSignIn => L("SecureSignIn");
    public static string SecureSignInName => Plain(SecureSignIn);
    public static string SecureSignInCancel => L("SecureSignInCancel");
    public static string SecureSignInCancelName => Plain(SecureSignInCancel);
    public static string Close => L("Close");
    public static string CloseName => Plain(Close);
    public static string StatusLabel => L("StatusLabel");
    public static string StatusName => NameOf(StatusLabel);
    public static string StatusReady => L("StatusReady");
    public static string StatusResolving => L("StatusResolving");
    public static string StatusConnecting(string target) => L("StatusConnecting", ("target", target));
    public static string StatusWaitingApproval => L("StatusWaitingApproval");
    public static string StatusVerifyNumber(int n) => L("StatusVerifyNumber", ("n", n));
    public static string StatusCancelled => L("StatusCancelled");
    public static string StatusFailed(string message) => L("StatusFailed", ("message", message));
    public static string OperationFailed(string reason) => L("OperationFailed", ("reason", reason));
    public static string OperationFailedFor(string name, string reason) => L("OperationFailedFor", ("name", name), ("reason", reason));
    public static string WithDetails(string message, string? details) => string.IsNullOrWhiteSpace(details) ? message : L("WithDetails", ("message", message), ("details", details));
    public static string NetworkHint => L("NetworkHint");
    public static string PlainHttpHint => L("PlainHttpHint");
    public static string ManagedTlsProxyUnsupported => L("ManagedTlsProxyUnsupported");
    public static string NetworkHintFor(string technicalChain) =>
        technicalChain.Contains("frame size", StringComparison.OrdinalIgnoreCase) || technicalChain.Contains("UNKNOWN(72)", StringComparison.Ordinal) ? PlainHttpHint : NetworkHint;
    public static string EnterUser => L("EnterUser");
    public static string EnterPassword => L("EnterPassword");

    public static string ParseError(AddressParseError error) => error switch
    {
        AddressParseError.Empty => L("ParseError.Empty"),
        AddressParseError.InvalidPort => L("ParseError.InvalidPort"),
        AddressParseError.InvalidQuickConnectId => L("ParseError.InvalidQuickConnectId"),
        _ => L("ParseError.Other"),
    };

    public static string QuickConnectError(QuickConnectErrorKind kind) => kind switch
    {
        QuickConnectErrorKind.InvalidId => L("QuickConnectError.InvalidId"),
        QuickConnectErrorKind.UnknownId => L("QuickConnectError.UnknownId"),
        QuickConnectErrorKind.NasUnavailable => L("QuickConnectError.NasUnavailable"),
        QuickConnectErrorKind.RelayDisabled => L("QuickConnectError.RelayDisabled"),
        QuickConnectErrorKind.SecureRouteUnavailable => L("QuickConnectError.SecureRouteUnavailable"),
        QuickConnectErrorKind.Network => L("QuickConnectError.Network"),
        _ => L("QuickConnectError.Other"),
    };

    public static string DsmError(DsmException ex) => ex.Kind switch
    {
        DsmErrorKind.InvalidCredentials => L("DsmError.InvalidCredentials"),
        DsmErrorKind.AccountDisabled => L("DsmError.AccountDisabled"),
        DsmErrorKind.PermissionDenied => L("DsmError.PermissionDenied"),
        DsmErrorKind.NeedsOtp or DsmErrorKind.BadOtp => L("DsmError.NeedsOtp"),
        DsmErrorKind.OtpEnforced => L("DsmError.OtpEnforced"),
        DsmErrorKind.PasswordMustChange => L("DsmError.PasswordMustChange"),
        DsmErrorKind.UntrustedCertificate => UntrustedCertificate(ex),
        DsmErrorKind.Network when ex.OutcomeUnknown => LoginOutcomeUnknown,
        DsmErrorKind.SecureSignInExpired when ex.Detail == DsmAuthenticationService.ApprovalTimeLimitDetail => SecureSignInTimeLimit,
        DsmErrorKind.Network => ex.IsTimeout ? L("DsmError.Network")
            : L("DsmError.Network_2"),
        DsmErrorKind.SecureSignInDenied => L("DsmError.SecureSignInDenied"),
        DsmErrorKind.SecureSignInExpired => L("DsmError.SecureSignInExpired"),
        DsmErrorKind.SecureSignInRevoked => L("DsmError.SecureSignInRevoked"),
        DsmErrorKind.UnsupportedApi => L("DsmError.UnsupportedApi"),
        DsmErrorKind.Cancelled => L("DsmError.Cancelled"),
        DsmErrorKind.InsecureTransportRefused => L("DsmError.InsecureTransportRefused"),
        // A refused redirect never says that nothing changed. Callers that classify a request add whether its outcome is known; an upload
        // refused after the NAS may have received data says so itself.
        DsmErrorKind.RedirectRefused => (ex.Detail is { Length: > 0 } target
            ? L("DsmError.15", ("target", target))
            : L("DsmError.16"))
            + (ex.OutcomeUnknown ? " " + RedirectOutcomeUnknownNote : string.Empty),
        DsmErrorKind.ResponseTooLarge => L("DsmError.ResponseTooLarge"),
        DsmErrorKind.UnusableIdentifier => L("DsmError.UnusableIdentifier"),
        DsmErrorKind.SessionExpired => L("DsmError.SessionExpired"),
        DsmErrorKind.UnexpectedDownload => UnexpectedDownload(ex.Detail),
        DsmErrorKind.InvalidResponse when ex.Detail == "api-answer" => UnexpectedDownload(ex.Detail),
        // A refused unreadable or incomplete answer, and a version range without a common version, have their own Polish/English text instead
        // of the English diagnostic inside a Polish sentence.
        DsmErrorKind.Decoding => ex.Detail is { Length: > 0 and <= 80 } field && field.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.')
            ? L("DsmError.Decoding", ("field", field))
            : L("DsmError.Decoding_2"),
        // A read-modify-write refused before sending because the NAS changed since the edit was read.
        DsmErrorKind.ConcurrentChange => ex.Detail is { Length: > 0 and <= 300 } fields && fields.All(c => !char.IsControl(c))
            ? L("DsmError.ConcurrentChange", ("fields", fields))
            : L("DsmError.ConcurrentChange_2"),
        DsmErrorKind.UnsupportedApiVersion => L("DsmError.UnsupportedApiVersion"),
        // Exception.Message is an English diagnostic and never part of the UI (DsmException contract). The NAS code is kept, as digits.
        DsmErrorKind.ApiError => ex.Code is { } code
            ? L("DsmError.ApiError", ("code", DsmException.CodeText(code)))
            : L("DsmError.ApiError_2"),
        DsmErrorKind.ItemOperationFailed => ex is { Code: { } code, ItemCode: { } itemCode }
            ? L("DsmError.ItemOperationFailed", ("code", DsmException.CodeText(code)), ("itemCode", DsmException.CodeText(itemCode)))
            : L("DsmError.ItemOperationFailed_2"),
        DsmErrorKind.InvalidResponse => HttpStatus(ex.Message) is { } status
            ? L("DsmError.InvalidResponse", ("status", status))
            : L("DsmError.InvalidResponse_2"),
        DsmErrorKind.InvalidEndpoint => L("DsmError.InvalidEndpoint"),
        _ => L("DsmError.Other"),
    };

    /// <summary>A refused redirect after data was sent: the server or a proxy may have acted on the request before answering.</summary>
    public static string RedirectOutcomeUnknownNote => L("RedirectOutcomeUnknownNote");

    /// <summary>The status code of the Core's "HTTP nnn." diagnostic, or null.</summary>
    private static string? HttpStatus(string message) =>
        message.Length == 9 && message.StartsWith("HTTP ", StringComparison.Ordinal) && message[^1] == '.' && message[5..8].All(char.IsAsciiDigit) ? message[5..8] : null;

    // Certificate prompt
    public static string CertTitle => L("CertTitle");
    public static string CertIntro => L("CertIntro");
    public static string CertDetailsLabel => L("CertDetailsLabel");
    public static string CertDetailsName => NameOf(CertDetailsLabel);
    public static string CertAccept => L("CertAccept");
    public static string CertAcceptName => Plain(CertAccept);
    public static string CertReject => L("CertReject");
    public static string CertRejectName => Plain(CertReject);
    public static string CertHost => L("CertHost");
    public static string CertPort => L("CertPort");
    public static string CertSubject => L("CertSubject");
    public static string CertIssuer => L("CertIssuer");
    public static string CertFingerprint => L("CertFingerprint");
    public static string CertUnavailable => L("CertUnavailable");
    public static string CertValidFrom => L("CertValidFrom");
    public static string CertValidTo => L("CertValidTo");
    public static string CertProblemsLabel => L("CertProblemsLabel");
    public static string CertFingerprintLabel => L("CertFingerprintLabel");
    public static string CertProblemsName => NameOf(CertProblemsLabel);
    public static string CertExceptionScope(string host, int port) => L("CertExceptionScope", ("host", host), ("port", port));

    /// <summary>One line per reason, in plain language, for the read-only reasons box of the trust dialog.</summary>
    public static IReadOnlyList<string> CertProblemLines(CertificateProblems problems, CertificateDetails? certificate, string host)
    {
        var lines = new List<string>();
        if (problems.HasFlag(CertificateProblems.UntrustedIssuer))
        {
            lines.Add(L("CertProblemLines.1"));
        }

        if (problems.HasFlag(CertificateProblems.NameMismatch))
        {
            lines.Add(L("CertProblemLines.2", ("host", host)));
        }

        if (problems.HasFlag(CertificateProblems.OutsideValidityPeriod))
        {
            var now = DateTimeOffset.UtcNow;
            lines.Add(certificate is null
                ? L("CertProblemLines.3")
                : certificate.NotAfter < now
                    ? L("CertProblemLines.4", ("notAfter", FormatDate(certificate.NotAfter)))
                    : certificate.NotBefore > now
                        ? L("CertProblemLines.5", ("notBefore", FormatDate(certificate.NotBefore)))
                        : L("CertProblemLines.6"));
        }

        if (problems.HasFlag(CertificateProblems.Missing))
        {
            lines.Add(L("CertProblemLines.7"));
        }

        if (problems.HasFlag(CertificateProblems.Revoked))
        {
            lines.Add(L("CertProblemLines.8"));
        }

        if (problems.HasFlag(CertificateProblems.InvalidChain))
        {
            lines.Add(L("CertProblemLines.9"));
        }

        return lines;
    }

    /// <summary>The reasons as one sentence (for status texts and error messages).</summary>
    public static string CertProblemsSentence(CertificateProblems problems, string host) =>
        string.Join(" ", CertProblemLines(problems, null, host));

    public static string FormatDate(DateTimeOffset value) => value.ToLocalTime().ToString("g", _language.Culture);

    /// <summary>Message for a refused certificate, with the reasons of that handshake when they are known.</summary>
    public static string UntrustedCertificate(DsmException ex)
    {
        if (ex.Certificate is not { } rejection)
        {
            return L("UntrustedCertificate.1");
        }

        var reasons = string.Join(" ", CertProblemLines(rejection.Problems, rejection.Certificate, rejection.Host));
        return rejection.CanBeApproved
            ? L("UntrustedCertificate.2", ("host", rejection.Host), ("port", rejection.Port), ("reasons", reasons))
            : L("UntrustedCertificate.3", ("host", rejection.Host), ("port", rejection.Port), ("reasons", reasons));
    }

    // Unencrypted HTTP confirmation
    public static string HttpTitle => L("HttpTitle");
    public static string HttpWarningLabel => L("HttpWarningLabel");
    public static string HttpWarningName => NameOf(HttpWarningLabel);
    public static string HttpWarning(string address) => L("HttpWarning", ("address", address));
    public static string HttpRemember => L("HttpRemember");
    public static string HttpRememberName => Plain(HttpRemember);
    public static string HttpRememberHint => L("HttpRememberHint");
    public static string HttpConnect => L("HttpConnect");
    public static string HttpConnectName => Plain(HttpConnect);
    public static string HttpCancel => L("HttpCancel");
    public static string HttpCancelName => Plain(HttpCancel);

    // 2FA
    public static string TfaTitle => L("TfaTitle");
    public static string TfaIntro => L("TfaIntro");
    public static string TfaWrong => L("TfaWrong");
    public static string TfaCodeLabel => L("TfaCodeLabel");
    public static string TfaCodeName => NameOf(TfaCodeLabel);
    public static string TfaOk => L("TfaOk");
    public static string TfaOkName => Plain(TfaOk);
    public static string TfaCancel => L("TfaCancel");
    public static string TfaCancelName => Plain(TfaCancel);

    // Hub: one entry per window, the session box, application preferences
    public static string HubListLabel => L("HubListLabel");
    public static string HubListName => NameOf(HubListLabel);
    public static string ColModule => L("ColModule");
    public static string ColGroup => L("ColGroup");
    public static string ColSections => L("ColSections");
    public static string HubOpen => L("HubOpen");
    public static string HubOpenName => Plain(HubOpen);
    public static string HubNoModules => L("HubNoModules");

    public static string MenuFile => L("MenuFile");
    public static string MenuChangeProfile => L("MenuChangeProfile");
    public static string MenuSignOut => L("MenuSignOut");
    public static string MenuExit => L("MenuExit");
    public static string MenuHelp => L("MenuHelp");
    public static string MenuShortcuts => L("MenuShortcuts");
    public static string MenuAbout => L("MenuAbout");
    public static string MenuBarName => L("MenuBarName");

    public static string ShortcutsTitle => L("ShortcutsTitle");
    public static string ShortcutsLabel => L("ShortcutsLabel");
    public static string ShortcutsText => L("ShortcutsText");
    public static string AboutTitle => L("AboutTitle");
    public static string AboutLabel => L("AboutLabel");
    public static string AboutText => L("AboutText");
    public static string Ok => L("Ok");
    public static string OkName => Plain(Ok);

    /// <summary>The hub entry's name = the title of the window it opens (an entry is never named after one of the window's sections).</summary>
    public static string HubEntryTitle(HubEntry entry) => entry switch
    {
        HubEntry.SystemStorage => SysTitle,
        HubEntry.Files => L("HubEntryTitle"),
        HubEntry.Downloads => DsTitle,
        HubEntry.Administration => AdminTitle,
        HubEntry.Packages => PkgTitle,
        HubEntry.UsbCopy => UsTitle,
        HubEntry.HyperBackup => HbTitle,
        HubEntry.Containers => CtTitle,
        HubEntry.VirtualMachines => VmTitle,
        _ => SvTitle,
    };

    public static string SectionTitle(ModuleSection section) => section switch
    {
        ModuleSection.Overview => L("SectionTitle.Overview"),
        ModuleSection.Files => L("SectionTitle.Files"),
        ModuleSection.Administration => L("SectionTitle.Administration"),
        _ => L("SectionTitle.Other"),
    };
}
