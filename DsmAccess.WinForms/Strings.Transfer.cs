using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>Texts of the local side of downloads: refused destinations, a busy destination, incomplete or unexpected answers, disk errors.</summary>
internal static partial class Strings
{
    public static string DownloadDefaultName => T("plik", "file");

    public static string SaveRefusedTitle => T("Nie można zapisać pliku", "Cannot save the file");

    /// <summary>Why a destination chosen by the user is refused as typed. Nothing was created or changed.</summary>
    public static string DestinationProblemText(DestinationProblem problem, string? component)
    {
        var name = component is null ? string.Empty : SpokenName(component);
        return problem switch
        {
            DestinationProblem.Empty => T("Nie wskazano, gdzie zapisać plik.", "No save location was given."),
            DestinationProblem.NoFileName => T("Brak nazwy pliku. Wybierz plik, a nie folder.", "No file name. Choose a file, not a folder."),
            DestinationProblem.DeviceNamespace => T("Ścieżka urządzenia Windows nie może być miejscem zapisu.", "A Windows device path cannot be a save location."),
            DestinationProblem.InvalidCharacter => component is null
                ? T("Ścieżka zawiera znak niedozwolony w nazwach plików Windows.", "The path contains a character that Windows does not allow in file names.")
                : T($"Nazwa „{name}” zawiera znak niedozwolony w Windows: < > : \" | ? * lub znak sterujący.",
                    $"The name \"{name}\" contains a character that Windows does not allow: < > : \" | ? * or a control character."),
            DestinationProblem.TrailingDotOrSpace => T(
                $"Nazwa „{name}” kończy się kropką lub spacją; nic nie zapisano. Usuń ostatni znak.",
                $"The name \"{name}\" ends with a dot or a space; nothing was saved. Remove the last character."),
            DestinationProblem.ReservedName => T(
                $"„{name}” to zarezerwowana nazwa urządzenia Windows. Wybierz inną nazwę.",
                $"\"{name}\" is a reserved Windows device name. Choose another name."),
            DestinationProblem.NameTooLong => T($"Nazwa „{name}” ma ponad 255 znaków. Wybierz krótszą.", $"The name \"{name}\" is longer than 255 characters. Choose a shorter one."),
            DestinationProblem.PathTooLong => T("Ścieżka jest za długa dla Windows. Wybierz krótszą nazwę lub płytszy folder.",
                "The path is too long for Windows. Choose a shorter name or a shallower folder."),
            DestinationProblem.IsDirectory => T("To jest folder, a nie plik. Wybierz nazwę pliku.", "This is a folder, not a file. Choose a file name."),
            _ => T("Tego miejsca zapisu nie można użyć.", "This save location cannot be used."),
        };
    }

    public static string DestinationBusy(string path) => T(
        $"Inny transfer zapisuje już do pliku {path}. Poczekaj albo wybierz inną nazwę.",
        $"Another transfer is already writing to {path}. Wait or choose another name.");

    public static string TransferIncomplete(long expected, long received) => T(
        $"Pobieranie przerwane: odebrano {FormatSize(received)} z {FormatSize(expected)}. Niepełnego pliku nie zapisano.",
        $"The download ended early: {FormatSize(received)} of {FormatSize(expected)} arrived. The incomplete file was not saved.");

    public static string LocalSaveProblemText(LocalSaveProblem problem) => problem switch
    {
        LocalSaveProblem.DiskFull => T("Brak wolnego miejsca na dysku.", "There is not enough free space on the disk."),
        LocalSaveProblem.AccessDenied => T("Windows odmówił dostępu do pliku lub folderu.", "Windows denied access to the file or folder."),
        LocalSaveProblem.FileInUse => T("Plik jest używany przez inny program. Zamknij go i spróbuj ponownie.", "The file is in use by another program. Close it and try again."),
        LocalSaveProblem.PathTooLong => T("Ścieżka pliku jest za długa dla Windows.", "The file path is too long for Windows."),
        _ => string.Empty,
    };

    /// <summary>NAS answered a download with something other than the file: <paramref name="detail"/> is "page", "empty" or "api-answer".</summary>
    public static string UnexpectedDownload(string? detail) => detail switch
    {
        "page" => T("Zamiast pliku NAS przysłał stronę internetową, zwykle ekran logowania. Zaloguj się ponownie i spróbuj jeszcze raz.",
            "Instead of the file, the NAS sent a web page, usually a sign-in page. Sign in again and try once more."),
        "empty" => T("NAS przysłał pustą odpowiedź zamiast pliku.", "The NAS sent an empty answer instead of the file."),
        _ => T("NAS odpowiedział komunikatem interfejsu API zamiast pliku.", "The NAS answered with an API message instead of the file."),
    };

    /// <summary>A name shortened for speech and dialogs: a 255-character name is not read out in full.</summary>
    private static string SpokenName(string name)
    {
        if (name.Length <= 60)
        {
            return name;
        }

        var elements = new System.Globalization.StringInfo(name);
        return elements.SubstringByTextElements(0, Math.Min(elements.LengthInTextElements, 60)) + "…";
    }
}
