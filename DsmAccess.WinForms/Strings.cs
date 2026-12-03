using System.Globalization;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;

namespace DsmAccess.WinForms;

/// <summary>Polish/English string table. Language follows the system UI language unless overridden with <see cref="SetLanguage"/>.</summary>
internal static partial class Strings
{
    private static bool _polish =
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("pl", StringComparison.OrdinalIgnoreCase);

    /// <summary>"pl", "en" or anything else for automatic selection.</summary>
    public static void SetLanguage(string? code)
    {
        _polish = code switch
        {
            "pl" => true,
            "en" => false,
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("pl", StringComparison.OrdinalIgnoreCase),
        };
    }

    private static string T(string pl, string en) => _polish ? pl : en;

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
            var language = _polish ? "pl" : "en";
            return regional.TwoLetterISOLanguageName.Equals(language, StringComparison.OrdinalIgnoreCase)
                ? regional
                : CultureInfo.GetCultureInfo(_polish ? "pl-PL" : "en-US");
        }
    }

    // Yes/No questions (ConfirmDialog.YesNo): the buttons are in the interface language, not in the language of Windows.
    public static string YesAction => T("&Tak", "&Yes");
    public static string NoAction => T("&Nie", "&No");

    /// <summary>Removes the mnemonic ampersand for use in AccessibleName.</summary>
    public static string Plain(string text) => text.Replace("&", string.Empty, StringComparison.Ordinal);

    /// <summary>The accessible name that belongs to a label or a button text: no mnemonic ampersand, no trailing colon, no trailing ellipsis.</summary>
    private static string NameOf(string label) => Plain(label).TrimEnd(':', '…');

    // Login form
    public static string LoginTitle => T("DSM Access – logowanie", "DSM Access – sign in");
    public static string ProfileLabel => T("Zapisany &profil:", "Sa&ved profile:");
    public static string ProfileName => NameOf(ProfileLabel);
    public static string ProfileNone => T("(nowe połączenie)", "(new connection)");
    public static string DeleteProfile => T("&Usuń profil", "&Delete profile");
    public static string DeleteProfileName => Plain(DeleteProfile);
    public static string LanguageLabel => T("&Język interfejsu:", "Interface &language:");
    public static string LanguageName => NameOf(LanguageLabel);
    public static string LanguageHint => T("Zmiana działa po ponownym uruchomieniu programu.", "Takes effect after the program is restarted.");
    public static string LanguageAuto => T("Automatycznie (język systemu)", "Automatic (system language)");
    public static string LanguageChanged => T("Język zmieni się po ponownym uruchomieniu programu.", "The language will change after the program is restarted.");
    public static string ProfileDeleted(string name) => T($"Usunięto profil „{name}”.", $"Profile \"{name}\" deleted.");
    public static string AddressLabel => T("&Adres NAS-a:", "NAS &address:");
    public static string AddressName => NameOf(AddressLabel);
    public static string AddressHint => T("IP lub nazwa hosta, opcjonalnie z portem, albo qc:identyfikator QuickConnect.",
        "IP or host name, optionally with a port, or qc:QuickConnect ID.");
    public static string UserLabel => T("&Nazwa użytkownika:", "&User name:");
    public static string UserName => NameOf(UserLabel);
    public static string PasswordLabel => T("&Hasło:", "&Password:");
    public static string ShowPassword => T("Pokaż ha&sło", "Sho&w password");
    public static string ShowPasswordName => Plain(ShowPassword);
    public static string ShowPasswordHint => T("Czytnik ekranu będzie mógł odczytać hasło.", "A screen reader will be able to read the password.");
    public static string PasswordName => NameOf(PasswordLabel);
    public static string OtpLabel => T("&Kod 2FA (OTP):", "2FA code (&OTP):");
    public static string OtpName => NameOf(OtpLabel);
    public static string OtpHint => T("Opcjonalny; NAS poprosi o kod, jeśli będzie potrzebny.", "Optional; the NAS asks for the code if it is needed.");
    public static string SignIn => T("&Zaloguj", "&Sign in");
    public static string SignInName => Plain(SignIn);
    public static string SecureSignIn => "Secure Sign&In";
    public static string SecureSignInName => "Secure SignIn";
    public static string SecureSignInCancel => T("Anuluj &Secure SignIn", "Cancel &Secure SignIn");
    public static string SecureSignInCancelName => Plain(SecureSignInCancel);
    public static string Close => T("Za&mknij", "&Close");
    public static string CloseName => Plain(Close);
    public static string StatusLabel => T("S&tan:", "S&tatus:");
    public static string StatusName => NameOf(StatusLabel);
    public static string StatusReady => T("Gotowe do logowania.", "Ready to sign in.");
    public static string StatusResolving => T("Ustalanie trasy QuickConnect…", "Resolving the QuickConnect route…");
    public static string StatusConnecting(string target) => T($"Łączenie z {target}…", $"Connecting to {target}…");
    public static string StatusWaitingApproval => T("Oczekiwanie na zatwierdzenie w Secure SignIn…", "Waiting for approval in Secure SignIn…");
    public static string StatusVerifyNumber(int n) => T($"Wybierz na telefonie numer {n}.", $"Select number {n} on your phone.");
    public static string StatusCancelled => T("Anulowano.", "Cancelled.");
    public static string StatusFailed(string message) => T($"Błąd: {message}", $"Error: {message}");
    public static string OperationFailed(string reason) => T($"Nie udało się wykonać operacji: {reason}", $"Could not complete the operation: {reason}");
    public static string OperationFailedFor(string name, string reason) => T($"Nie udało się wykonać operacji na {name}: {reason}", $"Could not complete the operation on {name}: {reason}");
    public static string WithDetails(string message, string? details) => string.IsNullOrWhiteSpace(details) ? message : T($"{message} Szczegóły techniczne: {details}", $"{message} Technical details: {details}");
    public static string NetworkHint => T("Sprawdź, czy HTTPS jest włączony w DSM i czy port jest właściwy (domyślnie 5001).", "Check that HTTPS is enabled in DSM and that the port is right (5001 by default).");
    public static string PlainHttpHint => T("Ten port odpowiada nieszyfrowanym HTTP. Użyj portu HTTPS (domyślnie 5001) albo wpisz adres jako http://adres:5000.", "This port answers with unencrypted HTTP. Use the HTTPS port (5001 by default) or enter the address as http://address:5000.");
    public static string ManagedTlsProxyUnsupported => T(
        "NAS wymaga wersji TLS, której Windows nie obsługuje, a połączenie zapasowe nie działa przez proxy. Połącz się bez proxy albo włącz w DSM TLS 1.2.",
        "The NAS requires a TLS version that Windows does not support, and the fallback connection cannot use a proxy. Bypass the proxy or enable TLS 1.2 in DSM.");
    public static string NetworkHintFor(string technicalChain) =>
        technicalChain.Contains("frame size", StringComparison.OrdinalIgnoreCase) || technicalChain.Contains("UNKNOWN(72)", StringComparison.Ordinal) ? PlainHttpHint : NetworkHint;
    public static string EnterUser => T("Wpisz nazwę użytkownika.", "Enter the user name.");
    public static string EnterPassword => T("Wpisz hasło.", "Enter the password.");

    public static string ParseError(AddressParseError error) => error switch
    {
        AddressParseError.Empty => T("Wpisz adres NAS-a.", "Enter the NAS address."),
        AddressParseError.InvalidPort => T("Port musi być liczbą od 1 do 65535.", "The port must be a number between 1 and 65535."),
        AddressParseError.InvalidQuickConnectId => T("Identyfikator QuickConnect jest nieprawidłowy.", "The QuickConnect ID is invalid."),
        _ => T("Nieprawidłowy adres NAS-a.", "Invalid NAS address."),
    };

    public static string QuickConnectError(QuickConnectErrorKind kind) => kind switch
    {
        QuickConnectErrorKind.InvalidId => T("Identyfikator QuickConnect jest nieprawidłowy.", "The QuickConnect ID is invalid."),
        QuickConnectErrorKind.UnknownId => T("Nie znaleziono takiego identyfikatora QuickConnect.", "This QuickConnect ID was not found."),
        QuickConnectErrorKind.NasUnavailable => T("NAS jest niedostępny przez QuickConnect.", "The NAS is unavailable through QuickConnect."),
        QuickConnectErrorKind.RelayDisabled => T("Przekaźnik QuickConnect jest wyłączony na tym NAS-ie.", "The QuickConnect relay is disabled on this NAS."),
        QuickConnectErrorKind.SecureRouteUnavailable => T("Nie znaleziono bezpiecznej trasy do NAS-a. Nie wysłano danych logowania.",
            "No secure route to the NAS was found. Credentials were not sent."),
        QuickConnectErrorKind.Network => T("Błąd sieci podczas łączenia z QuickConnect.", "Network error while contacting QuickConnect."),
        _ => T("Usługa QuickConnect zwróciła nieoczekiwaną odpowiedź.", "QuickConnect returned an unexpected response."),
    };

    public static string DsmError(DsmException ex) => ex.Kind switch
    {
        DsmErrorKind.InvalidCredentials => T("Nieprawidłowa nazwa użytkownika lub hasło.", "Incorrect user name or password."),
        DsmErrorKind.AccountDisabled => T("To konto jest wyłączone.", "This account is disabled."),
        DsmErrorKind.PermissionDenied => T("Brak uprawnień do zalogowania.", "Permission denied."),
        DsmErrorKind.NeedsOtp or DsmErrorKind.BadOtp => T("Wymagany poprawny kod 2FA.", "A valid 2FA code is required."),
        DsmErrorKind.OtpEnforced => T("To konto wymaga 2FA. Włącz je w DSM.", "This account requires 2FA. Enable it in DSM."),
        DsmErrorKind.PasswordMustChange => T("Hasło wymaga zmiany. Zmień je w DSM.", "The password must be changed. Change it in DSM."),
        DsmErrorKind.UntrustedCertificate => UntrustedCertificate(ex),
        DsmErrorKind.Network when ex.OutcomeUnknown => LoginOutcomeUnknown,
        DsmErrorKind.SecureSignInExpired when ex.Detail == DsmAuthenticationService.ApprovalTimeLimitDetail => SecureSignInTimeLimit,
        DsmErrorKind.Network => ex.IsTimeout ? T("Przekroczono czas oczekiwania na NAS.", "The NAS did not respond in time.")
            : T("Nie można połączyć się z NAS-em. Sprawdź adres, port i sieć.", "Cannot reach the NAS. Check the address, port and network."),
        DsmErrorKind.SecureSignInDenied => T("Logowanie odrzucono w aplikacji Secure SignIn.", "Sign-in was denied in the Secure SignIn app."),
        DsmErrorKind.SecureSignInExpired => T("Żądanie zatwierdzenia wygasło.", "The approval request expired."),
        DsmErrorKind.SecureSignInRevoked => T("Anulowano żądanie zatwierdzenia.", "The approval request was cancelled."),
        DsmErrorKind.UnsupportedApi => T("Ta funkcja nie jest dostępna na tym NAS-ie.", "This feature is not available on this NAS."),
        DsmErrorKind.Cancelled => T("Anulowano.", "Cancelled."),
        DsmErrorKind.InsecureTransportRefused => T("Nie zaakceptowano połączenia bez szyfrowania. Nie wysłano danych logowania.",
            "The unencrypted connection was not accepted. No credentials were sent."),
        // A refused redirect never says that nothing changed. Callers that classify a request add whether its outcome is known; an upload
        // refused after the NAS may have received data says so itself.
        DsmErrorKind.RedirectRefused => (ex.Detail is { Length: > 0 } target
            ? T($"NAS odpowiedział przekierowaniem do {target}. Przekierowania nie są wykonywane; jeśli to właściwy adres NAS-a, wpisz go bezpośrednio.",
                $"The NAS answered with a redirect to {target}. Redirects are not followed; if that is the right NAS address, enter it directly.")
            : T("NAS odpowiedział przekierowaniem. Przekierowania nie są wykonywane.",
                "The NAS answered with a redirect. Redirects are not followed."))
            + (ex.OutcomeUnknown ? " " + RedirectOutcomeUnknownNote : string.Empty),
        DsmErrorKind.ResponseTooLarge => T("Odpowiedź NAS-a przekracza limit i nie została wczytana. Wykonaj tę operację w DSM.",
            "The NAS answer exceeds the limit and was not loaded. Perform this operation in DSM."),
        DsmErrorKind.UnusableIdentifier => T("Nazwa lub ścieżka z NAS-a ma nieprawidłowo zakodowane znaki. Nic nie wysłano; wykonaj tę operację w DSM.",
            "A name or path from the NAS has incorrectly encoded characters. Nothing was sent; perform this operation in DSM."),
        DsmErrorKind.SessionExpired => T("Sesja wygasła. Zaloguj się ponownie.", "The session has expired. Sign in again."),
        DsmErrorKind.UnexpectedDownload => UnexpectedDownload(ex.Detail),
        DsmErrorKind.InvalidResponse when ex.Detail == "api-answer" => UnexpectedDownload(ex.Detail),
        // A refused unreadable or incomplete answer, and a version range without a common version, have their own Polish/English text instead
        // of the English diagnostic inside a Polish sentence.
        DsmErrorKind.Decoding => ex.Detail is { Length: > 0 and <= 80 } field && field.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.')
            ? T($"Odpowiedź NAS-a jest niepełna lub nieczytelna (pole „{field}”). Spróbuj ponownie albo wykonaj tę operację w DSM.",
                $"The NAS answer is incomplete or unreadable (field \"{field}\"). Try again or perform this operation in DSM.")
            : T("Odpowiedź NAS-a jest niepełna lub nieczytelna. Spróbuj ponownie albo wykonaj tę operację w DSM.",
                "The NAS answer is incomplete or unreadable. Try again or perform this operation in DSM."),
        // A read-modify-write refused before sending because the NAS changed since the edit was read.
        DsmErrorKind.ConcurrentChange => ex.Detail is { Length: > 0 and <= 300 } fields && fields.All(c => !char.IsControl(c))
            ? T($"Ktoś inny zmienił te dane na NAS-ie po ich wczytaniu ({fields}). Nic nie wysłano. Wczytaj dane ponownie i zapisz jeszcze raz.",
                $"Someone else changed this data on the NAS after it was loaded ({fields}). Nothing was sent. Load the data again and save once more.")
            : T("Ktoś inny zmienił te dane na NAS-ie po ich wczytaniu. Nic nie wysłano. Wczytaj dane ponownie i zapisz jeszcze raz.",
                "Someone else changed this data on the NAS after it was loaded. Nothing was sent. Load the data again and save once more."),
        DsmErrorKind.UnsupportedApiVersion => T("Ten DSM nie oferuje tej funkcji w obsługiwanej wersji interfejsu. Wykonaj tę operację w DSM.",
            "This DSM does not offer this feature in a supported interface version. Perform this operation in DSM."),
        // Exception.Message is an English diagnostic and never part of the UI (DsmException contract). The NAS code is kept, as digits.
        DsmErrorKind.ApiError => ex.Code is { } code
            ? T($"NAS zwrócił błąd o kodzie {DsmException.CodeText(code)}.", $"The NAS returned error code {DsmException.CodeText(code)}.")
            : T("NAS zwrócił błąd.", "The NAS returned an error."),
        DsmErrorKind.ItemOperationFailed => ex is { Code: { } code, ItemCode: { } itemCode }
            ? T($"NAS nie wykonał operacji (kod {DsmException.CodeText(code)}, kod elementu {DsmException.CodeText(itemCode)}).",
                $"The NAS did not perform the operation (code {DsmException.CodeText(code)}, item code {DsmException.CodeText(itemCode)}).")
            : T("NAS nie wykonał operacji.", "The NAS did not perform the operation."),
        DsmErrorKind.InvalidResponse => HttpStatus(ex.Message) is { } status
            ? T($"NAS zwrócił nieoczekiwaną odpowiedź (HTTP {status}).", $"The NAS returned an unexpected response (HTTP {status}).")
            : T("NAS zwrócił nieoczekiwaną odpowiedź.", "The NAS returned an unexpected response."),
        DsmErrorKind.InvalidEndpoint => T("Ten adres nie jest zatwierdzoną trasą do tego NAS-a. Nic nie wysłano.",
            "This address is not an approved route to this NAS. Nothing was sent."),
        _ => T("NAS zwrócił błąd.", "The NAS returned an error."),
    };

    /// <summary>A refused redirect after data was sent: the server or a proxy may have acted on the request before answering.</summary>
    public static string RedirectOutcomeUnknownNote => T(
        "Nie wiadomo, czy NAS przyjął wysłane dane.",
        "It is unknown whether the NAS accepted the data that was sent.");

    /// <summary>The status code of the Core's "HTTP nnn." diagnostic, or null.</summary>
    private static string? HttpStatus(string message) =>
        message.Length == 9 && message.StartsWith("HTTP ", StringComparison.Ordinal) && message[^1] == '.' && message[5..8].All(char.IsAsciiDigit) ? message[5..8] : null;

    // Certificate prompt
    public static string CertTitle => T("Weryfikacja certyfikatu", "Certificate verification");
    public static string CertIntro => T("Certyfikat tego NAS-a nie jest zaufany. Porównaj odcisk SHA-256 z wartością w DSM, zanim go zaakceptujesz. Enter i Esc odrzucają certyfikat.",
        "This NAS certificate is not trusted. Compare the SHA-256 fingerprint with the value in DSM before accepting it. Enter and Esc reject the certificate.");
    public static string CertDetailsLabel => T("Szczegóły &certyfikatu:", "Certificate &details:");
    public static string CertDetailsName => NameOf(CertDetailsLabel);
    public static string CertAccept => T("&Akceptuj certyfikat", "&Accept certificate");
    public static string CertAcceptName => Plain(CertAccept);
    public static string CertReject => T("&Odrzuć", "&Reject");
    public static string CertRejectName => Plain(CertReject);
    public static string CertHost => T("Host", "Host");
    public static string CertPort => T("Port", "Port");
    public static string CertSubject => T("Podmiot", "Subject");
    public static string CertIssuer => T("Wystawca", "Issuer");
    public static string CertFingerprint => T("Odcisk SHA-256", "SHA-256 fingerprint");
    public static string CertUnavailable => T("(niedostępne)", "(unavailable)");
    public static string CertValidFrom => T("Ważny od", "Valid from");
    public static string CertValidTo => T("Ważny do", "Valid until");
    public static string CertProblemsLabel => T("&Powody ostrzeżenia:", "Reasons for the &warning:");
    public static string CertFingerprintLabel => T("Odcis&k SHA-256:", "&SHA-256 fingerprint:");
    public static string CertProblemsName => NameOf(CertProblemsLabel);
    public static string CertExceptionScope(string host, int port) => T(
        $"Akceptacja dotyczy tylko tego certyfikatu i adresu {host}:{port}.",
        $"Accepting applies to this certificate and the address {host}:{port} only.");

    /// <summary>One line per reason, in plain language, for the read-only reasons box of the trust dialog.</summary>
    public static IReadOnlyList<string> CertProblemLines(CertificateProblems problems, CertificateDetails? certificate, string host)
    {
        var lines = new List<string>();
        if (problems.HasFlag(CertificateProblems.UntrustedIssuer))
        {
            lines.Add(T("Wystawca nie jest zaufany przez Windows: certyfikat z podpisem własnym albo prywatny urząd certyfikacji.",
                "The issuer is not trusted by Windows: a self-signed certificate or a private certificate authority."));
        }

        if (problems.HasFlag(CertificateProblems.NameMismatch))
        {
            lines.Add(T($"Certyfikat nie został wystawiony dla adresu {host}.", $"The certificate was not issued for the address {host}."));
        }

        if (problems.HasFlag(CertificateProblems.OutsideValidityPeriod))
        {
            var now = DateTimeOffset.UtcNow;
            lines.Add(certificate is null
                ? T("Certyfikat jest poza okresem ważności.", "The certificate is outside its validity period.")
                : certificate.NotAfter < now
                    ? T($"Certyfikat wygasł {FormatDate(certificate.NotAfter)}.", $"The certificate expired on {FormatDate(certificate.NotAfter)}.")
                    : certificate.NotBefore > now
                        ? T($"Certyfikat będzie ważny dopiero od {FormatDate(certificate.NotBefore)}.", $"The certificate is not valid until {FormatDate(certificate.NotBefore)}.")
                        : T("Certyfikat wystawcy jest poza okresem ważności.", "An issuer certificate is outside its validity period."));
        }

        if (problems.HasFlag(CertificateProblems.Missing))
        {
            lines.Add(T("Serwer nie przedstawił certyfikatu.", "The server presented no certificate."));
        }

        if (problems.HasFlag(CertificateProblems.Revoked))
        {
            lines.Add(T("Certyfikat został unieważniony lub jest jawnie niezaufany.", "The certificate is revoked or explicitly distrusted."));
        }

        if (problems.HasFlag(CertificateProblems.InvalidChain))
        {
            lines.Add(T("Łańcuch certyfikatu jest nieprawidłowy: podpis, przeznaczenie lub ograniczenia.",
                "The certificate chain is invalid: signature, usage or constraints."));
        }

        return lines;
    }

    /// <summary>The reasons as one sentence (for status texts and error messages).</summary>
    public static string CertProblemsSentence(CertificateProblems problems, string host) =>
        string.Join(" ", CertProblemLines(problems, null, host));

    public static string FormatDate(DateTimeOffset value) => value.ToLocalTime().ToString("g", _polish ? CultureInfo.GetCultureInfo("pl-PL") : CultureInfo.GetCultureInfo("en-US"));

    /// <summary>Message for a refused certificate, with the reasons of that handshake when they are known.</summary>
    public static string UntrustedCertificate(DsmException ex)
    {
        if (ex.Certificate is not { } rejection)
        {
            return T("Nie zaakceptowano certyfikatu NAS-a.", "The NAS certificate was not accepted.");
        }

        var reasons = string.Join(" ", CertProblemLines(rejection.Problems, rejection.Certificate, rejection.Host));
        return rejection.CanBeApproved
            ? T($"Nie zaakceptowano certyfikatu {rejection.Host}:{rejection.Port}. {reasons}",
                $"The certificate of {rejection.Host}:{rejection.Port} was not accepted. {reasons}")
            : T($"Odrzucono certyfikat {rejection.Host}:{rejection.Port}; nie można go zaakceptować jako wyjątku. {reasons}",
                $"The certificate of {rejection.Host}:{rejection.Port} was rejected and cannot be accepted as an exception. {reasons}");
    }

    // Unencrypted HTTP confirmation
    public static string HttpTitle => T("Połączenie bez szyfrowania", "Unencrypted connection");
    public static string HttpWarningLabel => T("&Ostrzeżenie:", "&Warning:");
    public static string HttpWarningName => NameOf(HttpWarningLabel);
    public static string HttpWarning(string address) => T(
        $"Adres {address} używa HTTP bez szyfrowania.\r\n" +
        "Hasło, kody 2FA, sesja, pliki i hasła kont będą widoczne w sieci między tym komputerem a NAS-em.\r\n" +
        "Mogą też zostać po drodze zmienione.\r\n" +
        "Używaj tylko w zaufanej sieci lokalnej. Bezpieczniej włączyć HTTPS w DSM i wpisać adres https://.\r\n" +
        "Zgoda dotyczy tylko tego logowania.",
        $"The address {address} uses HTTP without encryption.\r\n" +
        "The password, 2FA codes, session, files and account passwords will be visible on the network between this computer and the NAS.\r\n" +
        "They can also be altered on the way.\r\n" +
        "Use this only on a trusted local network. It is safer to enable HTTPS in DSM and enter an https:// address.\r\n" +
        "This consent applies to the current sign-in only.");
    public static string HttpRemember => T("&Zapamiętaj hasło i sesję dla tego połączenia", "&Remember password and session for this connection");
    public static string HttpRememberName => Plain(HttpRemember);
    public static string HttpRememberHint => T(
        "Zapisana sesja będzie za każdym razem wysyłana bez szyfrowania.",
        "The saved session will be sent unencrypted every time.");
    public static string HttpConnect => T("&Połącz bez szyfrowania", "&Connect without encryption");
    public static string HttpConnectName => Plain(HttpConnect);
    public static string HttpCancel => T("&Anuluj", "C&ancel");
    public static string HttpCancelName => Plain(HttpCancel);

    // 2FA
    public static string TfaTitle => T("Kod 2FA", "2FA code");
    public static string TfaIntro => T("Wpisz kod z aplikacji uwierzytelniającej.", "Enter the code from your authenticator app.");
    public static string TfaWrong => T("Kod nieprawidłowy. Wpisz nowy.", "Incorrect code. Enter a new one.");
    public static string TfaCodeLabel => T("&Kod 2FA:", "2FA &code:");
    public static string TfaCodeName => NameOf(TfaCodeLabel);
    public static string TfaOk => T("&Potwierdź", "C&onfirm");
    public static string TfaOkName => Plain(TfaOk);
    public static string TfaCancel => T("&Anuluj", "C&ancel");
    public static string TfaCancelName => Plain(TfaCancel);

    // Hub: one entry per window, the session box, application preferences
    public static string HubListLabel => T("&Moduły:", "&Modules:");
    public static string HubListName => NameOf(HubListLabel);
    public static string ColModule => T("Moduł", "Module");
    public static string ColGroup => T("Grupa", "Group");
    public static string ColSections => T("Sekcje okna", "Window sections");
    public static string HubOpen => T("&Otwórz", "&Open");
    public static string HubOpenName => Plain(HubOpen);
    public static string HubNoModules => T("Ten NAS nie udostępnia obsługiwanych modułów.", "This NAS exposes no supported modules.");

    public static string MenuFile => T("&Plik", "&File");
    public static string MenuChangeProfile => T("&Zmień profil", "&Change profile");
    public static string MenuSignOut => T("&Wyloguj", "Sign &out");
    public static string MenuExit => T("Za&kończ", "E&xit");
    public static string MenuHelp => T("Pomo&c", "&Help");
    public static string MenuShortcuts => T("&Skróty klawiszowe", "&Keyboard shortcuts");
    public static string MenuAbout => T("&O programie", "&About");
    public static string MenuBarName => T("Menu główne", "Main menu");

    public static string ShortcutsTitle => T("Skróty klawiszowe", "Keyboard shortcuts");
    public static string ShortcutsLabel => T("&Lista skrótów:", "&Shortcut list:");
    public static string ShortcutsText => T(
        string.Join("\r\n",
        [
            "Wszędzie:",
            "Tab / Shift+Tab – następna / poprzednia kontrolka",
            "Alt albo F10 – menu okna; menu „Akcje” zawiera wszystkie polecenia modułu",
            "Shift+F10 albo klawisz menu kontekstowego – polecenia dla zaznaczonych pozycji",
            "Shift+F10, „Sortuj według” – kolumna i kierunek sortowania listy",
            "Odświeżanie nie przestawia wierszy, chyba że wybrano „Sortuj na bieżąco”",
            "Enter – polecenie domyślne",
            "Esc – zamknięcie okna",
            "W potwierdzeniach zmian nieodwracalnych Enter i Esc wybierają Anuluj albo Nie",
            "Ctrl+Shift+T – lista operacji programu i historia zdarzeń sesji",
            "F1 – ta lista skrótów",
            "",
            "Pauza i przerywanie:",
            "„Wstrzymaj odświeżanie” – program przestaje odczytywać dane z NAS-a; F5 odświeża ręcznie",
            "„Wstrzymaj odświeżanie widoku” – zatrzymuje tylko zmiany tekstu okna; operacja trwa",
            "„Anuluj transfer”, „Anuluj zadanie”, „Anuluj operację” – żądanie przerwania pracy",
            "„Zatrzymaj w programie” – kończy wysyłanie albo śledzenie; operacja przyjęta przez NAS może trwać",
            "„Zamknij podgląd” – zamyka tylko okno podglądu; operacja trwa",
            "Zakończenia w tle nie przenoszą fokusu; są ogłaszane i zapisywane w historii",
            "",
            "Lista modułów:",
            "Strzałki, Home, End – zmiana wyboru",
            "Enter – otwarcie okna modułu",
            "Ctrl+, – ustawienia programu",
            "Alt+F4 – zakończenie programu",
            "",
            "Okna modułów z listą:",
            "F5 – odśwież; w Administracji NAS przycisk Odśwież albo Enter poza listą",
            "Ctrl+Shift+N – Download Station: dodaj pobranie; USB Copy: utwórz zadanie",
            "Delete w Download Station – usuń zaznaczone pobrania",
            "Delete w Administracji NAS – usuń konto, grupę albo folder udostępniony; odblokuj adres IP",
            "Delete w module System i pamięć masowa – rozłącz sesję albo wysuń urządzenie",
            "Wyszukiwanie obejmuje tylko wczytaną listę",
            "Pole „Zaznaczenie” podaje liczbę pozycji objętych poleceniem",
            "Po zamknięciu okna fokus wraca na listę modułów",
        ]),
        string.Join("\r\n",
        [
            "Everywhere:",
            "Tab / Shift+Tab – next / previous control",
            "Alt or F10 – the window menu; the \"Actions\" menu holds every command of a module",
            "Shift+F10 or the context menu key – commands for the selected rows",
            "Shift+F10, \"Sort by\" – the column and direction a list is sorted by",
            "Refreshing does not move rows unless \"Keep sorted\" was chosen",
            "Enter – the default command",
            "Esc – close the window",
            "In confirmations of changes that cannot be undone, Enter and Esc choose Cancel or No",
            "Ctrl+Shift+T – the operation list and the session event history",
            "F1 – this list of shortcuts",
            "",
            "Pausing and stopping:",
            "\"Pause refresh\" – the program stops reading data from the NAS; F5 refreshes by hand",
            "\"Pause view refresh\" – only the window text stops changing; the operation goes on",
            "\"Cancel transfer\", \"Cancel task\", \"Cancel operation\" – ask for the work to stop",
            "\"Stop in this program\" – ends sending or following; an operation the NAS accepted may go on",
            "\"Close preview\" – closes only the preview window; the operation goes on",
            "Background completions do not move the focus; they are announced and kept in the history",
            "",
            "Module list:",
            "Arrows, Home, End – change the selection",
            "Enter – open the module window",
            "Ctrl+, – program settings",
            "Alt+F4 – exit the program",
            "",
            "Module windows with a list:",
            "F5 – refresh; in NAS administration, the Refresh button or Enter outside a list",
            "Ctrl+Shift+N – Download Station: add a download; USB Copy: create a task",
            "Delete in Download Station – remove the selected downloads",
            "Delete in NAS administration – delete an account, a group or a shared folder; unblock an IP address",
            "Delete in System and storage – disconnect a session or eject a device",
            "Search covers only the loaded list",
            "The \"Selection\" box says how many rows a command applies to",
            "After a window closes, the focus returns to its entry in the module list",
        ]));
    public static string AboutTitle => T("O programie", "About");
    public static string AboutLabel => T("&Informacje:", "&Information:");
    public static string AboutText => T(
        "DSM Access dla systemu Windows – port aplikacji DSM Access 1.4 autorstwa Mathieu Martina (licencja MIT).\r\nKlient NAS-ów Synology z DSM 7 zaprojektowany dla użytkowników czytników ekranu.",
        "DSM Access for Windows – a port of DSM Access 1.4 by Mathieu Martin (MIT licence).\r\nA Synology DSM 7 client designed for screen reader users.");
    public static string Ok => T("&OK", "&OK");
    public static string OkName => "OK";

    /// <summary>The hub entry's name = the title of the window it opens (an entry is never named after one of the window's sections).</summary>
    public static string HubEntryTitle(HubEntry entry) => entry switch
    {
        HubEntry.SystemStorage => SysTitle,
        HubEntry.Files => T("Pliki", "Files"),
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
        ModuleSection.Overview => T("Przegląd", "Overview"),
        ModuleSection.Files => T("Pliki i udostępnianie", "Files and sharing"),
        ModuleSection.Administration => T("Administracja", "Administration"),
        _ => T("Aplikacje", "Applications"),
    };
}
