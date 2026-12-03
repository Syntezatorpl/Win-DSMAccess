using System.Globalization;
using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// Polish/English texts of field-targeted validation, the error summary, saving with a retained draft, leaving a changed form and the sizing
/// of dialogs. None of them takes a password or any other secret as an argument.
/// </summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- the error summary of a form

    public static string FormSummaryLabel => T("Błędy formularza:", "Form errors:");
    public static string FormSummaryName => NameOf(FormSummaryLabel);
    public static string FormProblemsHeading(int count) => T($"Błędy w formularzu: {count}. Wpisane wartości zachowano.", $"Form errors: {count}. The values you typed were kept.");
    public static string FieldProblemLine(string field, string message) => $"{field}: {message}";
    public static string FieldErrorDescription(string message) => T($"Błąd: {message}", $"Error: {message}");
    public static string FieldNoChoicesItem => T("(brak dostępnych wartości)", "(no values available)");
    public static string FieldNoChoices(string field) => T($"Pole „{field}” nie ma wartości do wyboru, więc nie można zapisać. Otwórz okno ponownie.",
        $"The field \"{field}\" has no value to choose from, so the form cannot be saved. Open the window again.");

    // ---------------------------------------------------------------- saving from an open form

    public static string FormSaving => T("Zapisywanie na NAS-ie… Esc przerywa oczekiwanie, ale nie cofa zapisu.",
        "Saving on the NAS… Esc stops waiting but does not undo the save.");
    public static string SaveCancelledUnknown => T("Przerwano oczekiwanie; nie wiadomo, czy NAS zapisał zmianę. Sprawdź stan na liście, zanim spróbujesz ponownie.",
        "Waiting was stopped; it is unknown whether the NAS saved the change. Check the list before you try again.");
    public static string SaveOutcomeUnknownNote => T("Nie wiadomo, czy NAS zapisał zmianę. Sprawdź stan na liście, zanim spróbujesz ponownie.",
        "It is unknown whether the NAS saved the change. Check the list before you try again.");
    public static string SaveNotAppliedNote => T("Zmiany nie zapisano. Wpisane wartości zostały w oknie.", "The change was not saved. The values you typed are still in the window.");

    // ---------------------------------------------------------------- leaving a changed form

    public static string DiscardQuestion => T("Odrzucić niezapisane zmiany?", "Discard the unsaved changes?");
    public static string DiscardQuestionUnknown => T("Nie wiadomo, czy NAS zapisał ostatnią zmianę. Zamknięcie okna jej nie cofnie. Zamknąć okno?",
        "It is unknown whether the NAS saved the last change. Closing the window does not undo it. Close the window?");

    // ---------------------------------------------------------------- image references and other single-field rules

    public static string ImageReferenceNoSpaces(string field) => T($"{field} nie może zawierać spacji. Przykład: registry.example/aplikacja.", $"{field} cannot contain spaces. Example: registry.example/app.");
    public static string ImageTagNoSpaces => T("Tag nie może zawierać spacji ani dwukropka. Przykład: latest.", "The tag cannot contain spaces or a colon. Example: latest.");

    public static string SharesVolumesUnreadable(string reason) => T($"Nie udało się odczytać wolumenów NAS-a: {Sentence(reason)} Odśwież listę i spróbuj ponownie.",
        $"Could not read the NAS volumes: {Sentence(reason)} Refresh the list and try again.");

    public static string SmbForceEncAgain => T(SmbForceEncMessage + " Naciśnij „Zachowaj” ponownie, aby potwierdzić.",
        SmbForceEncMessage + " Press Keep again to confirm.");

    public static string ShareExpireHint => T("Musi być późniejszy niż dzisiejszy; godzinę wygaśnięcia ustala NAS.",
        "Must be later than today; the NAS sets the expiry hour.");
    public static string CtCreateNeedName => T("Wpisz nazwę kontenera.", "Enter the container name.");
    public static string CtCreateNeedImage => T("Wybierz obraz kontenera z listy.", "Choose the container image from the list.");

    // ---------------------------------------------------------------- Core input findings

    /// <summary>The row number of a key such as "port.2.host" (0 when the key has none).</summary>
    private static int RowOf(string? key)
    {
        var parts = key?.Split('.');
        return parts is { Length: >= 2 } && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var row) ? row : 0;
    }

    /// <summary>The sentence for a finding of a local input check. The numbers are rows and ports, never secret values.</summary>
    public static string Input(InputProblem p)
    {
        var row = RowOf(p.Key);
        var first = RowOf(p.RelatedKey);
        return p.Issue switch
        {
            InputIssue.NameMissing => T("Wpisz nazwę.", "Enter a name."),
            InputIssue.NameHasSeparator => T("Nazwa nie może zawierać ukośnika.", "The name cannot contain a slash."),
            InputIssue.NameHasControlCharacter => T("Nazwa nie może zawierać znaków sterujących.", "The name cannot contain control characters."),
            InputIssue.NameIsDotEntry => T("„.” i „..” nie są nazwami.", "\".\" and \"..\" are not names."),
            InputIssue.ImageMissing => T("Wybierz obraz kontenera.", "Choose the container image."),
            InputIssue.ContainerPortOutOfRange => T($"Port kontenera w mapowaniu {row} musi być liczbą od 1 do 65535 (jest {p.Number}).", $"The container port of mapping {row} must be a number from 1 to 65535 (it is {p.Number})."),
            InputIssue.HostPortOutOfRange => T($"Port NAS-a w mapowaniu {row} musi być liczbą od 0 do 65535; 0 oznacza, że Docker wybierze port sam.", $"The NAS port of mapping {row} must be a number from 0 to 65535; 0 lets Docker choose the port."),
            InputIssue.HostPortRepeated => T($"Port NAS-a {p.Number} jest użyty w mapowaniach {first} i {row} z tym samym protokołem.",
                $"NAS port {p.Number} is used by mappings {first} and {row} with the same protocol."),
            InputIssue.HostFolderMissing => T($"Wybierz lub wpisz folder NAS-a w wierszu folderu {row}.", $"Choose or enter the NAS folder in folder row {row}."),
            InputIssue.MountPointNotAbsolute => T($"Punkt montowania w wierszu folderu {row} musi zaczynać się od „/”.", $"The mount point of folder row {row} must start with \"/\"."),
            InputIssue.MountPointRepeated => T($"Punkt montowania z wiersza {row} jest już użyty w wierszu {first}.", $"The mount point of row {row} is already used by row {first}."),
            InputIssue.EnvironmentKeyMissing => T($"Zmienna środowiskowa {row} ma wartość, ale nie ma nazwy. Wpisz nazwę albo wyczyść wartość.", $"Environment variable {row} has a value but no name. Enter a name or clear the value."),
            InputIssue.EnvironmentKeyPadded => T($"Nazwa zmiennej środowiskowej {row} zaczyna się lub kończy spacją. Popraw nazwę.", $"The name of environment variable {row} starts or ends with a space. Correct the name."),
            InputIssue.EnvironmentKeyHasEquals => T($"Nazwa zmiennej środowiskowej {row} nie może zawierać znaku „=”.", $"The name of environment variable {row} cannot contain \"=\"."),
            InputIssue.EnvironmentKeyRepeated => T($"Nazwa zmiennej środowiskowej {row} powtarza się z wierszem {first}.", $"The name of environment variable {row} repeats row {first}."),
            InputIssue.AddressesIncomplete => T("Przy adresowaniu ręcznym wpisz podsieć, zakres adresów IP i bramę.", "With manual addressing, enter the subnet, the IP range and the gateway."),
            InputIssue.SubnetInvalid => T("Podsieć musi mieć postać adres/długość prefiksu, na przykład 172.31.0.0/16.", "The subnet must be an address with a prefix length, for example 172.31.0.0/16."),
            InputIssue.RangeInvalid => T("Zakres adresów IP musi mieć postać adres/długość prefiksu, na przykład 172.31.0.0/17.", "The IP range must be an address with a prefix length, for example 172.31.0.0/17."),
            InputIssue.GatewayInvalid => T("Brama musi być adresem IP, na przykład 172.31.0.1.", "The gateway must be an IP address, for example 172.31.0.1."),
            InputIssue.RangeOutsideSubnet => T("Zakres adresów IP musi leżeć wewnątrz podsieci.", "The IP range must lie inside the subnet."),
            InputIssue.GatewayOutsideSubnet => T("Brama musi leżeć wewnątrz podsieci.", "The gateway must lie inside the subnet."),
            InputIssue.ProtocolRangeInverted => T("Minimalny protokół SMB nie może być wyższy niż maksymalny.", "The minimum SMB protocol cannot be higher than the maximum."),
            InputIssue.ExpiryNotInFuture => T("Data ważności linku musi być późniejsza niż dzisiejsza.", "The link's expiration date must be later than today."),
            InputIssue.ScheduleNoWeekday => UsNoWeekday,
            InputIssue.ScheduleDateInvalid => UsBadDate,
            _ => T("Wartość jest niepoprawna.", "The value is not valid."),
        };
    }

    /// <summary>All findings of a refused request as one text (a caller that bypassed the form's own checks).</summary>
    public static string InputSummary(IReadOnlyList<InputProblem> problems) =>
        string.Join(" ", problems.Select(Input)) + " " + T("Nic nie wysłano do NAS-a.", "Nothing was sent to the NAS.");
}
