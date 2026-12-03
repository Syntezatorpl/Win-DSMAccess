using System.Globalization;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of the DSM update: the validated pre-check, the plan, the start and the tracking states. A NAS that answers again is never
/// called a successful update; only <see cref="DsmUpgradeState.Verified"/> says the update is confirmed.
/// </summary>
internal static partial class Strings
{
    public static string UpgTitle => T("Aktualizacja DSM", "DSM update");

    // ---------------------------------------------------------------- buttons

    public static string UpgStop => T("Zatrzymaj ś&ledzenie", "Stop fo&llowing");
    public static string UpgStopName => Plain(UpgStop);
    public static string UpgStopDescription => T("Nie zatrzymuje instalacji na NAS-ie.", "Does not stop the installation on the NAS.");

    public static string UpgCheckResult => T("Sprawdź wynik a&ktualizacji", "Check the update &result");
    public static string UpgCheckResultName => Plain(UpgCheckResult);
    public static string UpgCheckResultDescription => T("Odczytuje wersję DSM; niczego nie instaluje.", "Reads the DSM version; installs nothing.");

    public static string UpgRecheck => T("Ponów kontrolę &DSM", "Check &again with DSM");
    public static string UpgRecheckName => Plain(UpgRecheck);
    public static string UpgRecheckDescription => T("Bez ponownego wysyłania pliku; niczego nie instaluje.", "Does not send the file again; installs nothing.");

    public static string UpgPauseDescription => T("Śledzenie aktualizacji trwa dalej.", "Following the update continues.");

    // ---------------------------------------------------------------- pre-check and plan

    public static string UpgPreCheckClean => T("Kontrola DSM nie wymienia pakietów, których dotyczy ta aktualizacja.",
        "DSM's check names no package affected by this update.");

    public static string UpgPreCheckPackages(IReadOnlyList<string> packages) => T(
        $"DSM ostrzega o pakietach, które mogą przestać działać, stracić obsługę albo zostać usunięte: {string.Join(", ", packages)}.",
        $"DSM warns about packages that may stop working, lose support or be removed: {string.Join(", ", packages)}.");

    public static string UpgPreCheckProblem(PreCheckProblem problem, string? field)
    {
        var name = field ?? string.Empty;
        return problem switch
        {
            PreCheckProblem.NotAnObject => T("odpowiedź nie jest obiektem", "the answer is not an object"),
            PreCheckProblem.DuplicateField => T($"pole „{name}” występuje dwa razy", $"the field \"{name}\" appears twice"),
            PreCheckProblem.UnknownField => T($"nieznane pole „{name}”", $"unknown field \"{name}\""),
            PreCheckProblem.NoKnownList => T("brak listy pakietów", "no list of packages"),
            PreCheckProblem.ListNotArray => T($"pole „{name}” nie jest listą", $"the field \"{name}\" is not a list"),
            PreCheckProblem.EntryUnreadable => T($"nieczytelny wpis listy „{name}”", $"an unreadable entry of the list \"{name}\""),
            PreCheckProblem.EntryUnknownField => T($"nieznane pole we wpisie listy „{name}”", $"an unknown field in an entry of the list \"{name}\""),
            _ => T("nieznany problem", "an unknown problem"),
        };
    }

    public static string UpgPreCheckRefused(UpgradePreCheck? preCheck) => T(
        $"Nie można w pełni odczytać wyniku kontroli DSM ({UpgPreCheckProblem(preCheck?.Problem ?? PreCheckProblem.None, preCheck?.ProblemField)}), więc instalacja z programu jest zablokowana. Aktualizacja jest już na NAS-ie. Zainstaluj ją w Panelu sterowania DSM, w ustawieniach aktualizacji.",
        $"DSM's check cannot be fully read ({UpgPreCheckProblem(preCheck?.Problem ?? PreCheckProblem.None, preCheck?.ProblemField)}), so installing from here is blocked. The update is already on the NAS. Install it from the update settings in the DSM Control Panel.");

    public static string UpgSource(UpgradeSource source) => source.Kind == UpgradeSourceKind.File
        ? T($"plik {source.FileName} ({Formatters.DecimalBytes(source.FileSize)})", $"the file {source.FileName} ({Formatters.DecimalBytes(source.FileSize)})")
        : T($"aktualizacja online pobrana przez NAS ({Formatters.OrDash(source.OfferedVersion)})", $"the online update downloaded by the NAS ({Formatters.OrDash(source.OfferedVersion)})");

    public static string UpgNas(NasUpgradeIdentity nas) => T($"NAS {nas.Model} (numer seryjny {nas.Serial})", $"the NAS {nas.Model} (serial number {nas.Serial})");

    public static string UpgExpectation(string? expected) => expected is null
        ? T("Wersja w pliku jest nieznana, więc po restarcie zobaczysz wersję NAS-a bez potwierdzenia, że to wersja z pliku.",
            "The version in the file is unknown, so after the restart you see the NAS version without a confirmation that it is the file's version.")
        : T($"Po restarcie NAS powinien zgłosić wersję {expected}.", $"After the restart the NAS should report version {expected}.");

    public static string UpgPlanSummary(DsmUpgradePlan plan) => T(
        $"Sprawdzona aktualizacja: {UpgSource(plan.Source)}. {Capital(UpgNas(plan.Before))}, wersja {plan.Before.Version}. {UpgExpectation(plan.ExpectedVersion)}",
        $"Checked update: {UpgSource(plan.Source)}. {Capital(UpgNas(plan.Before))}, version {plan.Before.Version}. {UpgExpectation(plan.ExpectedVersion)}");

    public static string UpgConsequences(DsmUpgradePlan plan)
    {
        var packages = plan.PreCheck.AffectedPackages.Count == 0 ? UpgPreCheckClean : UpgPreCheckPackages(plan.PreCheck.AffectedPackages);
        // One consequence per line: the text is read with the arrow keys in a read-only box.
        return T(
            string.Join("\r\n",
            [
                $"{Capital(UpgNas(plan.Before))} ma wersję {plan.Before.Version}.",
                $"Źródło aktualizacji: {UpgSource(plan.Source)}.",
                packages,
                "Instalacja trwa zwykle od 10 do 20 minut; NAS i jego usługi są wtedy niedostępne.",
                "Powrotu do poprzedniej wersji nie ma, a instalacji nie można przerwać z tego programu.",
                "Program wyśle polecenie jeden raz i nie powtórzy go.",
                "To, że NAS znów odpowiada, nie oznacza powodzenia; wynik potwierdza dopiero wersja odczytana po restarcie.",
                UpgExpectation(plan.ExpectedVersion),
            ]),
            string.Join("\r\n",
            [
                $"{Capital(UpgNas(plan.Before))} has version {plan.Before.Version}.",
                $"Update source: {UpgSource(plan.Source)}.",
                packages,
                "The installation usually takes 10 to 20 minutes; the NAS and its services are unavailable meanwhile.",
                "There is no way back to the previous version, and the installation cannot be cancelled from this program.",
                "The request is sent once and never repeated.",
                "The NAS answering again does not mean success; only the version read after the restart confirms the result.",
                UpgExpectation(plan.ExpectedVersion),
            ]));
    }

    private static string UpgAlreadyAttempted => T("Tej sprawdzonej aktualizacji użyto już do próby instalacji. Polecenia nie wysyła się ponownie; sprawdź wynik albo ponów kontrolę DSM.",
        "This checked update was already used for an installation attempt. The request is never sent again; check the result or check again with DSM.");

    public static string UpgIssue(DsmUpgradeException ex) => ex.Issue switch
    {
        DsmUpgradeIssue.PreCheckNotUnderstood => UpgPreCheckRefused(ex.PreCheck),
        DsmUpgradeIssue.IdentityUnreadable => T("NAS nie podał modelu, numeru seryjnego i wersji DSM, więc wyniku nie dałoby się sprawdzić. Zainstaluj aktualizację w DSM.",
            "The NAS did not report its model, serial number and DSM version, so the result could not be checked. Install the update in DSM."),
        DsmUpgradeIssue.AlreadyInstalled => T("Ta wersja jest już zainstalowana na NAS-ie.", "This version is already installed on the NAS."),
        DsmUpgradeIssue.NasChanged => T(
            $"NAS zmienił się od kontroli aktualizacji (teraz: {Describe(ex.Found)}; wcześniej: {Describe(ex.Expected)}). Polecenia instalacji nie wysłano. Ponów kontrolę DSM.",
            $"The NAS changed since the update was checked (now: {Describe(ex.Found)}; before: {Describe(ex.Expected)}). The installation request was not sent. Check again with DSM."),
        DsmUpgradeIssue.PreCheckChanged => T("Wynik kontroli DSM zmienił się od Twojego potwierdzenia. Polecenia instalacji nie wysłano. Ponów kontrolę DSM i przeczytaj nowe skutki.",
            "DSM's check changed since you confirmed it. The installation request was not sent. Check again with DSM and read the new consequences."),
        DsmUpgradeIssue.PreflightUnreadable => T(
            $"Nie udało się odczytać stanu NAS-a przed instalacją{Because(ReasonOf(ex.InnerException))} Polecenia instalacji nie wysłano. Ponów kontrolę DSM.",
            $"Could not read the NAS state before the installation{Because(ReasonOf(ex.InnerException))} The installation request was not sent. Check again with DSM."),
        DsmUpgradeIssue.StartAlreadyAttempted => UpgAlreadyAttempted,
        DsmUpgradeIssue.WrongNas => T("Ta sprawdzona aktualizacja dotyczy innego połączenia z NAS-em. Polecenia instalacji nie wysłano.",
            "This checked update belongs to another NAS connection. The installation request was not sent."),
        DsmUpgradeIssue.DownloadFailed => T("NAS zgłosił, że nie udało się pobrać aktualizacji.", "The NAS reported that downloading the update failed."),
        DsmUpgradeIssue.DownloadStalled => T("Pobieranie aktualizacji przez NAS nie postępuje od 15 minut. Zatrzymano śledzenie, a nie pobieranie na NAS-ie.",
            "The NAS's download of the update has made no progress for 15 minutes. Following stopped; the download on the NAS did not."),
        DsmUpgradeIssue.DownloadDeadline => T("Pobieranie aktualizacji przez NAS trwa ponad 3 godziny. Zatrzymano śledzenie, a nie pobieranie na NAS-ie.",
            "The NAS's download of the update has taken more than 3 hours. Following stopped; the download on the NAS did not."),
        _ => T("Nie można kontynuować aktualizacji.", "The update cannot continue."),
    };

    // ---------------------------------------------------------------- start

    public static string UpgStartRefusal(DsmUpgradeStartRefusal refusal) => refusal switch
    {
        DsmUpgradeStartRefusal.Busy => T("Aktualizacja DSM tego NAS-a jest już uruchamiana lub śledzona. Nic nie wysłano.",
            "A DSM update of this NAS is already being started or followed. Nothing was sent."),
        DsmUpgradeStartRefusal.AlreadyAttempted => UpgAlreadyAttempted,
        DsmUpgradeStartRefusal.WrongNas => T("Ta sprawdzona aktualizacja dotyczy innego połączenia z NAS-em. Nic nie wysłano.",
            "This checked update belongs to another NAS connection. Nothing was sent."),
        DsmUpgradeStartRefusal.SessionEnding => T("Sesja się kończy. Nic nie wysłano.", "The session is ending. Nothing was sent."),
        _ => T("Nie można rozpocząć aktualizacji. Nic nie wysłano.", "The update cannot be started. Nothing was sent."),
    };

    public static string UpgPreviousUncertainQuestion(DsmUpgradeSnapshot previous) => T(
        $"Wynik poprzedniej aktualizacji DSM nie jest potwierdzony: {UpgState(previous)} Sprawdź go w DSM przed kolejną. Rozpocząć mimo to?",
        $"The result of the previous DSM update is not confirmed: {UpgState(previous)} Check it in DSM before another one. Start anyway?");

    public static string UpgStartRequested => T("Rozpoczęto: sprawdzanie NAS-a i wysyłanie polecenia instalacji.",
        "Started: checking the NAS and sending the installation request.");

    // ---------------------------------------------------------------- states

    /// <summary>The single text of a tracking state, for the status box, the information box, announcements and messages.</summary>
    public static string UpgState(DsmUpgradeSnapshot s)
    {
        var text = s.State switch
        {
            DsmUpgradeState.Starting => T("Sprawdzanie NAS-a i wysyłanie polecenia instalacji…", "Checking the NAS and sending the installation request…"),
            DsmUpgradeState.Installing => Installing(s),
            DsmUpgradeState.Disconnected => s.Reason == DsmUpgradeReason.ConnectionLost
                ? T("NAS nie odpowiada, a przebiegu instalacji jeszcze nie widziano. NAS może się restartować albo połączenie jest przerwane. Kolejne próby co 15 do 60 sekund.",
                    "The NAS does not answer, and the installation has not been seen running yet. The NAS may be restarting, or the connection is broken. Next checks every 15 to 60 seconds.")
                : T("NAS nie odpowiada, czego należy się spodziewać podczas restartu po instalacji. Kolejne próby co 15 do 60 sekund.",
                    "The NAS does not answer, which is expected while it restarts after the installation. Next checks every 15 to 60 seconds."),
            DsmUpgradeState.Reachable => T("NAS znów odpowiada. To nie potwierdza, że aktualizacja się udała. Trwa odczyt wersji DSM; może to potrwać kilka minut.",
                "The NAS answers again. This does not confirm that the update succeeded. Reading the DSM version; this may take a few minutes."),
            DsmUpgradeState.VerificationRequired => Verification(s),
            DsmUpgradeState.Verified => T(
                $"Aktualizacja potwierdzona: {UpgNas(s.Before)} zgłasza po restarcie oczekiwaną wersję {Found(s)} (wcześniej {s.Before.Version}).",
                $"Update confirmed: after the restart {UpgNas(s.Before)} reports the expected version {Found(s)} (before: {s.Before.Version})."),
            DsmUpgradeState.Failed => Failure(s),
            _ => Unknown(s),
        };

        // A lost start answer stays visible in every later state (nothing was resent), except where the text already says it.
        if (s.StartAnswerLost && s.State is not (DsmUpgradeState.Verified or DsmUpgradeState.Failed)
            && !(s.State == DsmUpgradeState.Installing && s.Reason == DsmUpgradeReason.StartUnconfirmed))
        {
            text += " " + UpgStartAnswerLost;
        }

        // A new check (button or after a sign-in) keeps the last result until it has read something new.
        return s.Running && s.State is DsmUpgradeState.VerificationRequired or DsmUpgradeState.Verified or DsmUpgradeState.Failed or DsmUpgradeState.OutcomeUnknown
            ? T($"Trwa ponowny odczyt wersji DSM; niczego się nie instaluje. Ostatni stan: {text}",
                $"Reading the DSM version again; nothing is installed. Last state: {text}")
            : text;
    }

    public static string UpgStartAnswerLost => T("Odpowiedź na polecenie instalacji nie dotarła; polecenia nie wysłano ponownie.",
        "The answer to the installation request did not arrive; the request was not sent again.");

    private static string Installing(DsmUpgradeSnapshot s)
    {
        var percent = s.Percent is { } p ? T($", {p} %", $", {p} %") : string.Empty;
        var status = s.DsmStatus is { } st ? T($" DSM zgłasza stan: {st}.", $" DSM reports the status: {st}.") : string.Empty;
        return s.Reason switch
        {
            DsmUpgradeReason.StartUnconfirmed => UpgStartAnswerLost + T($" Sprawdzanie, czy instalacja trwa{percent}.{status}",
                $" Checking whether the installation is running{percent}.{status}"),
            DsmUpgradeReason.WaitingForRestart => T($"DSM zgłosił koniec instalacji albo nie podaje postępu. Oczekiwanie na restart NAS-a, do 20 minut; to jeszcze nie potwierdza aktualizacji.{status}",
                $"DSM reported the end of the installation, or gives no progress. Waiting for the NAS to restart, up to 20 minutes; this does not confirm the update yet.{status}"),
            DsmUpgradeReason.ProgressUnavailable => T("DSM nie podaje postępu instalacji. Oczekiwanie na restart NAS-a, potem odczyt wersji.",
                "DSM gives no installation progress. Waiting for the NAS to restart, then reading the version."),
            _ => T($"Trwa instalacja na NAS-ie{percent}.{status}", $"Installation under way on the NAS{percent}.{status}"),
        };
    }

    private static string Verification(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.SessionEnded => T("Sesja się zakończyła, bo DSM kończy sesje przy restarcie. Zaloguj się ponownie bez zamykania programu, a wersja DSM zostanie sprawdzona. Do tego czasu aktualizacja nie jest potwierdzona.",
            "The session ended, because DSM ends sessions when it restarts. Sign in again without closing the program and the DSM version will be checked. Until then the update is not confirmed."),
        DsmUpgradeReason.PermissionDenied => T("To konto nie może odczytać wersji DSM, więc aktualizacji nie da się potwierdzić. Sprawdź wersję w DSM albo zaloguj się kontem administratora.",
            "This account may not read the DSM version, so the update cannot be confirmed. Check the version in DSM or sign in with an administrator account."),
        DsmUpgradeReason.ExpectedVersionUnknown => T(
            $"Po restarcie NAS zgłasza wersję {Found(s)} (wcześniej {s.Before.Version}). Wersja w pliku {s.Source.FileName} jest nieznana, więc aktualizacja nie jest potwierdzona. Porównaj wersje.",
            $"After the restart the NAS reports version {Found(s)} (before: {s.Before.Version}). The version in the file {s.Source.FileName} is unknown, so the update is not confirmed. Compare the versions."),
        DsmUpgradeReason.VersionNotConfirmed => T(
            $"Po restarcie NAS zgłasza wersję {Found(s)} (wcześniej {s.Before.Version}), a oczekiwano {s.ExpectedVersion}. Aktualizacja nie jest potwierdzona; sprawdź wersję w DSM.",
            $"After the restart the NAS reports version {Found(s)} (before: {s.Before.Version}), while {s.ExpectedVersion} was expected. The update is not confirmed; check the version in DSM."),
        DsmUpgradeReason.RestartNotObserved => T(
            $"NAS zgłasza wersję {Found(s)} (wcześniej {s.Before.Version}), ale nie zauważono restartu, którym DSM kończy aktualizację. Aktualizacja nie jest potwierdzona; sprawdź ją w DSM.",
            $"The NAS reports version {Found(s)} (before: {s.Before.Version}), but the restart that completes an update was not seen. The update is not confirmed; check it in DSM."),
        DsmUpgradeReason.CertificateChanged => UpgCertificateChanged(s),
        _ => T("Wynik aktualizacji wymaga sprawdzenia w DSM.", "The result of the update must be checked in DSM."),
    };

    /// <summary>
    /// The NAS answers with a certificate that was not accepted. Not "the NAS does not answer": the reasons and the
    /// fingerprint of that handshake, and what to do (verify it and sign in again; the version is then checked by itself).
    /// </summary>
    private static string UpgCertificateChanged(DsmUpgradeSnapshot s)
    {
        var rejection = (s.Error as DsmException)?.Certificate;
        var reasons = rejection is null ? string.Empty : " " + string.Join(" ", CertProblemLines(rejection.Problems, rejection.Certificate, rejection.Host));
        var fingerprint = rejection?.Fingerprint is { Length: > 0 } value
            ? T($" Odcisk SHA-256 przedstawionego certyfikatu: {value}.", $" SHA-256 fingerprint of the presented certificate: {value}.")
            : string.Empty;
        var action = rejection is { CanBeApproved: false }
            ? T(" Tego certyfikatu nie można zaakceptować jako wyjątku; sprawdź go w DSM, zanim połączysz się ponownie.",
                " This certificate cannot be accepted as an exception; check it in DSM before connecting again.")
            : T(" Porównaj odcisk z wartością w DSM i zaloguj się ponownie bez zamykania programu; program wtedy sam sprawdzi wersję DSM i poda wynik.",
                " Compare the fingerprint with the value in DSM and sign in again without closing the program; it then checks the DSM version itself and reports the result.");
        return T(
            $"NAS przedstawił certyfikat, który nie został zaakceptowany, więc nie można odczytać wyniku aktualizacji. Nie oznacza to, że NAS nie odpowiada: DSM mógł utworzyć nowy certyfikat podczas aktualizacji.{reasons}{fingerprint} Aktualizacja nie jest potwierdzona.{action}",
            $"The NAS presented a certificate that was not accepted, so the result of the update cannot be read. This does not mean that the NAS does not answer: DSM may have created a new certificate during the update.{reasons}{fingerprint} The update is not confirmed.{action}");
    }

    private static string Failure(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.VersionUnchanged => T(
            $"Aktualizacji nie zainstalowano: po restarcie NAS nadal zgłasza wersję {s.Before.Version}. Polecenia nie powtórzono. Sprawdź powiadomienia i dziennik w DSM.",
            $"The update was not installed: after the restart the NAS still reports version {s.Before.Version}. The request was not repeated. Check the notifications and the log in DSM."),
        _ => s.Error is DsmUpgradeException refused
            ? T($"Instalacji nie rozpoczęto. {UpgIssue(refused)}", $"The installation was not started. {UpgIssue(refused)}")
            : T($"Instalacji nie rozpoczęto{Because(ReasonOf(s.Error))} Niczego nie zainstalowano.", $"The installation was not started{Because(ReasonOf(s.Error))} Nothing was installed."),
    };

    private static string Unknown(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.Unreachable => T("NAS nie odpowiadał do końca śledzenia (60 minut). Wynik aktualizacji jest nieznany: instalacja może trwać, mogła się zakończyć albo połączenie jest przerwane. Polecenia nie powtórzono. Sprawdź NAS bezpośrednio, zanim cokolwiek ponowisz.",
            "The NAS did not answer until following ended (60 minutes). The result of the update is unknown: the installation may still run, may have ended, or the connection is broken. The request was not repeated. Check the NAS directly before repeating anything."),
        DsmUpgradeReason.InstallationNotFinished => T("DSM nadal zgłaszał instalację, gdy zakończono śledzenie. Wynik jest nieznany; sprawdź go później przyciskiem „Sprawdź wynik aktualizacji” albo w DSM.",
            "DSM still reported the installation running when following ended. The result is unknown; check it later with \"Check the update result\" or in DSM."),
        DsmUpgradeReason.NoRestartObserved => T(
            $"NAS cały czas odpowiadał i nadal zgłasza wersję {Found(s, s.Before.Version)}; restartu nie zauważono. Nie wiadomo, czy aktualizacja się rozpoczęła. Polecenia nie powtórzono. Sprawdź w DSM.",
            $"The NAS kept answering and still reports version {Found(s, s.Before.Version)}; no restart was seen. It is unknown whether the update started. The request was not repeated. Check in DSM."),
        DsmUpgradeReason.VersionNotReadable => T("NAS odpowiada po restarcie, ale wersji DSM nie udało się odczytać do końca śledzenia. Aktualizacja nie jest potwierdzona; sprawdź wynik później albo w DSM.",
            "The NAS answers after its restart, but the DSM version could not be read before following ended. The update is not confirmed; check the result later or in DSM."),
        DsmUpgradeReason.OtherNas => T(
            $"Pod tym adresem odpowiada teraz inny NAS ({Describe(s.Found)}) niż aktualizowany ({Describe(s.Before)}). Wyniku nie da się sprawdzić; sprawdź połączenie i NAS w DSM.",
            $"Another NAS ({Describe(s.Found)}) now answers at this address than the one being updated ({Describe(s.Before)}). The result cannot be checked; check the connection and the NAS in DSM."),
        DsmUpgradeReason.TrackingStopped => T("Zatrzymano śledzenie. Instalacja na NAS-ie może trwać dalej. Wynik sprawdzisz przyciskiem „Sprawdź wynik aktualizacji” albo w DSM.",
            "Following stopped. The installation on the NAS may still run. Check the result with \"Check the update result\" or in DSM."),
        DsmUpgradeReason.InternalError => T("Błąd programu podczas śledzenia aktualizacji. Wynik jest nieznany; polecenia nie powtórzono. Sprawdź wynik w DSM.",
            "Internal error while following the update. The result is unknown; the request was not repeated. Check the result in DSM."),
        _ => T("Wynik aktualizacji jest nieznany. Polecenia nie powtórzono. Sprawdź wynik w DSM.", "The result of the update is unknown. The request was not repeated. Check the result in DSM."),
    };

    // ---------------------------------------------------------------- session and windows

    public static string UpgExitQuestion => T(
        "Trwa śledzenie aktualizacji DSM tego NAS-a. Zakończenie sesji zatrzyma tylko śledzenie; instalacja na NAS-ie trwa dalej. Zakończyć sesję?",
        "A DSM update of this NAS is being followed. Ending the session stops only the following; the installation on the NAS keeps running. End the session?");

    public static string UpgWindowClosedNotice => T(
        $"Śledzenie aktualizacji DSM trwa w tle. Stan jest w oknie „{AdminTitle}”, sekcja „{AdminSecUpdate}”.",
        $"Following the DSM update continues in the background. The state is in the \"{AdminTitle}\" window, section \"{AdminSecUpdate}\".");

    public static string UpgCheckAfterSignInNotice => T(
        "Aktualizacja DSM: po ponownym zalogowaniu do tego NAS-a wersja DSM zostanie sprawdzona.",
        "DSM update: after you sign in to this NAS again, the DSM version is checked.");

    public static string UpgNotCheckedOnExitNotice => T(
        "Aktualizacja DSM nie jest potwierdzona: wersji po restarcie NAS-a nie sprawdzono. Sprawdź ją w DSM.",
        "The DSM update is not confirmed: the version after the NAS restart was not checked. Check it in DSM.");

    // ---------------------------------------------------------------- helpers

    private static string Found(DsmUpgradeSnapshot s, string? fallback = null) => s.Found?.Version ?? fallback ?? Formatters.OrDash(null);

    private static string Describe(NasUpgradeIdentity? nas) => nas is null
        ? Formatters.OrDash(null)
        : T($"model {nas.Model}, numer seryjny {nas.Serial}, wersja {nas.Version}", $"model {nas.Model}, serial number {nas.Serial}, version {nas.Version}");

    private static string ReasonOf(Exception? ex) => ex is null ? T("brak szczegółów.", "no details.") : AdminText.Reason(ex);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
