using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Texts of opening NAS files in the programs of this computer, of saving their changes and of the window of opened files.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- File Station commands

    public static string FsOpenedFiles => T("Pliki &otwarte z NAS-a…", "Files opened from the &NAS…");
    public static string FsOpenOneItem => T(
        "Otwórz działa na jednym elemencie. Aby pobrać kilka elementów naraz, użyj polecenia Pobierz (Ctrl+S).",
        "Open works on one item. To download several items at once, use Download (Ctrl+S).");
    public static string FsOpenChecking(string name) => T($"Sprawdzanie pliku {name} na NAS-ie…", $"Checking {name} on the NAS…");
    public static string FsOpenDownloading(string name) => T($"Pobieranie pliku {name} do otwarcia…", $"Downloading {name} to open it…");
    public static string FsOpenFailed(string name, string reason) => T($"Nie otwarto pliku {name}. {reason}", $"{name} was not opened. {reason}");
    public static string FsOpened(string name) => T(
        $"Otwarto {name}. Zmiany zapisane w tym pliku zostaną wysłane na NAS.",
        $"Opened {name}. Changes saved in it will be uploaded to the NAS.");
    public static string FsOpenedReadOnly(string name) => T(
        $"Otwarto {name} tylko do odczytu: NAS nie pozwala temu kontu zmieniać tego pliku.",
        $"Opened {name} read-only: the NAS does not let this account change this file.");
    public static string FsOpenedAgain(string name) => T(
        $"Otwarto ponownie kopię pliku {name} pobraną w tej sesji.",
        $"Opened again the copy of {name} downloaded in this session.");
    public static string FsLaunchFailed(string name, string reason, string copy) => T(
        $"Windows nie otworzył pliku {name}: {reason} Kopia jest w {copy}.",
        $"Windows did not open {name}: {reason} The copy is in {copy}.");
    public static string FsOpenRunsCodeTitle => T("Otworzyć plik?", "Open the file?");
    public static string FsOpenRunsCode(string name) => T(
        $"Plik {name} może uruchomić program lub skrypt na tym komputerze. Otwórz go tylko wtedy, gdy wiesz, skąd pochodzi. Otworzyć?",
        $"{name} can run a program or a script on this computer. Open it only if you know where it comes from. Open it?");

    // ---------------------------------------------------------------- reasons

    public static string OpenedNasFileChanged => T(
        "Plik na NAS-ie zmienił się, został usunięty lub przeniesiony od chwili otwarcia. Nic nie wysłano.",
        "The file on the NAS was changed, deleted or moved since it was opened. Nothing was sent.");
    public static string OpenedCopyChanging => T(
        "Plik zmieniał się podczas odczytu. Spróbuj ponownie za chwilę.",
        "The file changed while it was being read. Try again in a moment.");

    // ---------------------------------------------------------------- window

    public static string OpenedTitle => T("Pliki otwarte z NAS-a", "Files opened from the NAS");
    public static string OpenedListLabel => T("&Pliki:", "&Files:");
    public static string OpenedListName => NameOf(OpenedListLabel);
    public static string OpenedListDescription => T(
        "Pliki otwarte w programach tego komputera. Zmiany zapisane w nich są wysyłane na NAS.",
        "Files open in programs of this computer. Changes saved in them are uploaded to the NAS.");
    public static string OpenedColFile => T("Plik", "File");
    public static string OpenedColNasPath => T("Plik na NAS-ie", "File on the NAS");
    public static string OpenedColCopy => T("Kopia na tym komputerze", "Copy on this computer");
    public static string OpenedDetailsLabel => T("&Szczegóły:", "&Details:");
    public static string OpenedDetailsName => NameOf(OpenedDetailsLabel);
    public static string OpenedSave => T("&Zapisz na NAS-ie", "&Save to the NAS");
    public static string OpenedSaveName => Plain(OpenedSave);
    public static string OpenedOpenAgain => T("&Otwórz ponownie", "&Open again");
    public static string OpenedOpenAgainName => Plain(OpenedOpenAgain);
    public static string OpenedRemove => T("&Usuń z listy", "&Remove from list");
    public static string OpenedRemoveName => Plain(OpenedRemove);
    public static string OpenedEmpty => T(
        "W tej sesji nie otwarto jeszcze żadnego pliku z NAS-a. Plik otwiera Enter w module Pliki.",
        "No file from the NAS has been opened in this session yet. Enter opens a file in Files.");
    public static string OpenedNothingSelected => T("Najpierw wybierz plik z listy.", "Select a file in the list first.");

    /// <summary>The state of a copy in a few words, for the first column (read on the arrows) and the details.</summary>
    public static string OpenedState(OpenedFile file) => file.State switch
    {
        OpenedFileState.Unchanged when file.SavedAt is { } saved =>
            T($"zapisano na NAS-ie o {ClockTime(saved)}", $"saved to the NAS at {ClockTime(saved)}"),
        OpenedFileState.Unchanged => T("bez zmian", "unchanged"),
        OpenedFileState.Changed => T("zmieniony, czeka na zapis", "changed, waiting to be saved"),
        OpenedFileState.Saving => T("zapisywanie na NAS-ie…", "saving to the NAS…"),
        OpenedFileState.Conflict => T("nie zapisano, plik na NAS-ie się zmienił", "not saved, the file on the NAS changed"),
        OpenedFileState.Failed => T("nie zapisano", "not saved"),
        OpenedFileState.Uncertain => T("wynik zapisu nieznany", "save outcome unknown"),
        _ => T("kopii nie ma na dysku", "the copy is gone"),
    };

    /// <summary>The first column: name and state ("raport.docx: bez zmian").</summary>
    public static string OpenedRow(OpenedFile file) =>
        file.Name + ": " + OpenedState(file) + (file.ReadOnlyOnNas ? T(", tylko do odczytu", ", read-only") : string.Empty);

    /// <summary>Everything known about a copy and what the user can do with it.</summary>
    public static string OpenedDetails(OpenedFile file)
    {
        var lines = new List<string>
        {
            T($"Plik na NAS-ie: {file.NasPath}", $"File on the NAS: {file.NasPath}"),
            T($"Kopia na tym komputerze: {file.LocalPath}", $"Copy on this computer: {file.LocalPath}"),
            T($"Otwarto: {file.OpenedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}",
                $"Opened: {file.OpenedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture)}"),
            T($"Stan: {OpenedState(file)}.", $"State: {OpenedState(file)}."),
        };
        if (file.ReadOnlyOnNas)
        {
            lines.Add(T("NAS nie pozwala temu kontu zmieniać tego pliku, więc kopia jest tylko do odczytu.",
                "The NAS does not let this account change this file, so the copy is read-only."));
        }

        if (file.LastSave is { } save)
        {
            lines.Add(T($"Ostatni zapis: {OpOutcome(save)}", $"Last save: {OpOutcome(save)}"));
        }

        if (file.LocalError is { } error)
        {
            lines.Add(T($"Nie odczytano kopii: {FileStationForm.ErrorText(error)}", $"The copy was not read: {FileStationForm.ErrorText(error)}"));
        }

        var advice = file.State switch
        {
            OpenedFileState.Conflict => T(
                "„Zapisz na NAS-ie” zastąpi plik na NAS-ie tą kopią. Aby zamiast tego zobaczyć wersję z NAS-a, usuń kopię z listy i otwórz plik ponownie w module Pliki.",
                "\"Save to the NAS\" replaces the file on the NAS with this copy. To see the NAS version instead, remove the copy from the list and open the file again in Files."),
            OpenedFileState.Uncertain => T(
                "Sprawdź plik na NAS-ie. „Zapisz na NAS-ie” wyśle kopię jeszcze raz i zastąpi plik na NAS-ie.",
                "Check the file on the NAS. \"Save to the NAS\" sends the copy once more and replaces the file on the NAS."),
            OpenedFileState.Failed => T(
                "Program spróbuje ponownie po następnej zmianie pliku. „Zapisz na NAS-ie” próbuje od razu.",
                "The program tries again after the next change of the file. \"Save to the NAS\" tries at once."),
            OpenedFileState.Missing => T("Kopię usunięto z dysku. Usuń ją z listy.", "The copy was deleted from the disk. Remove it from the list."),
            _ => null,
        };
        if (advice is not null)
        {
            lines.Add(advice);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static string OpenedReplaceTitle => T("Zastąpić plik na NAS-ie?", "Replace the file on the NAS?");
    public static string OpenedReplaceAction => T("Za&stąp", "&Replace");
    public static string OpenedReplaceQuestion(OpenedFile file) => file.State == OpenedFileState.Uncertain
        ? T($"Nie wiadomo, czy poprzedni zapis pliku {file.NasPath} dotarł na NAS. Wysłanie kopii zastąpi plik na NAS-ie, jakikolwiek jest teraz. Zastąpić?",
            $"It is unknown whether the previous save of {file.NasPath} reached the NAS. Sending the copy replaces the file on the NAS, whatever it is now. Replace it?")
        : T($"Plik {file.NasPath} zmienił się na NAS-ie, został usunięty lub przeniesiony od chwili otwarcia. Wysłanie kopii zastąpi go albo utworzy go na nowo w tym miejscu. Zmian wprowadzonych na NAS-ie nie da się przywrócić. Zastąpić?",
            $"{file.NasPath} was changed, deleted or moved on the NAS since it was opened. Sending the copy replaces it or creates it again in that place. Changes made on the NAS cannot be restored. Replace it?");

    public static string OpenedRemoveTitle => T("Usunąć kopię ze zmianami?", "Delete the copy with its changes?");
    public static string OpenedRemoveAction => T("&Usuń kopię", "&Delete the copy");
    public static string OpenedRemoveQuestion(OpenedFile file) => T(
        $"Kopia pliku {file.Name} ma zmiany, których może nie być na NAS-ie. Usunięcie z listy skasuje kopię {file.LocalPath} razem z tymi zmianami. Usunąć?",
        $"The copy of {file.Name} has changes the NAS may not have. Removing it from the list deletes the copy {file.LocalPath} with these changes. Delete it?");
    public static string OpenedRemoved(string name) => T($"Usunięto {name} z listy i skasowano kopię.", $"Removed {name} from the list and deleted the copy.");
    public static string OpenedRemovedKept(string name, string copy) => T(
        $"Usunięto {name} z listy. Kopii nie skasowano, bo jest otwarta w innym programie: {copy}.",
        $"Removed {name} from the list. The copy was not deleted because another program has it open: {copy}.");
    public static string OpenedRemoveBusy => T("Ta kopia jest właśnie zapisywana. Poczekaj na koniec zapisu.", "This copy is being saved. Wait until the save ends.");
    public static string OpenedNothingToSave(string name) => T($"Kopia pliku {name} nie ma zmian do zapisania.", $"The copy of {name} has no changes to save.");
    public static string OpenedSaveNotNow => T("Ta kopia jest właśnie zapisywana.", "This copy is being saved.");
    public static string OpenedCopyUnreadable(string name, string reason) => T(
        $"Nie odczytano kopii pliku {name}. Nic nie wysłano. {reason}",
        $"The copy of {name} was not read. Nothing was sent. {reason}");
    public static string OpenedEarlierUncertain => T(
        "Wynik wcześniejszej operacji na tym pliku jest nieznany. Sprawdź plik na NAS-ie, a potem użyj „Zapisz na NAS-ie”, aby go zastąpić.",
        "The outcome of an earlier operation on this file is unknown. Check the file on the NAS, then use \"Save to the NAS\" to replace it.");

    // ---------------------------------------------------------------- end of the session

    public static string OpenedExitTitle => T("Niezapisane zmiany w plikach z NAS-a", "Unsaved changes in files from the NAS");
    public static string OpenedExitQuestion(IReadOnlyList<OpenedFile> files, string root) => T(
        $"Na NAS-ie może nie być zmian w tych plikach: {OpenedNames(files)}. Po zakończeniu sesji program przestanie je zapisywać, a kopie zostaną w folderze {root}. Zakończyć mimo to?",
        $"The NAS may not have the changes to these files: {OpenedNames(files)}. When the session ends the program stops saving them, and the copies stay in the folder {root}. End anyway?");
    public static string OpenedKeptNotice(IReadOnlyList<OpenedFile> files, string root) => T(
        $"Zmiany w plikach otwartych z NAS-a mogły tam nie trafić: {OpenedNames(files)}. Kopie zostały w folderze {root}.",
        $"Changes to files opened from the NAS may not have reached it: {OpenedNames(files)}. The copies are in the folder {root}.");

    private static string OpenedNames(IReadOnlyList<OpenedFile> files)
    {
        const int Listed = 5;
        var names = string.Join(", ", files.Take(Listed).Select(f => f.Name));
        return files.Count > Listed ? names + T($" i jeszcze {files.Count - Listed}", $" and {files.Count - Listed} more") : names;
    }

    private static string ClockTime(DateTimeOffset at) => at.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
}
