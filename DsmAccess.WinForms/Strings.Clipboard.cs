using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of the one clipboard of the Files module: Copy, Cut and Paste between folders of the NAS and File Explorer, Copy to… and Move to…
/// with a chosen or typed NAS folder, and what a move did with the originals.
/// </summary>
internal static partial class Strings
{
    public static string FsCopy => T("&Kopiuj", "&Copy");
    public static string FsCut => T("Wy&tnij", "Cu&t");
    public static string FsPaste => T("&Wklej", "&Paste");
    public static string FsCopyTo => T("Kopiuj &do…", "Cop&y to…");
    public static string FsMoveTo => T("P&rzenieś do…", "&Move to…");

    /// <summary>The selection is on the Windows clipboard: where it can be pasted, and for a cut when the originals go.</summary>
    public static string FsClipPlaced(int count, bool move) => move
        ? T($"Wycięto do schowka: {count}. Wklej (Ctrl+V) w folderze na NAS-ie albo w Eksploratorze Windows, aby przenieść; oryginały znikną dopiero po potwierdzonym wklejeniu.",
            $"Cut to the clipboard: {count}. Paste (Ctrl+V) into a folder on the NAS or in File Explorer to move them; the originals are deleted only after a confirmed paste.")
        : T($"Skopiowano do schowka: {count}. Wklej (Ctrl+V) w folderze na NAS-ie albo w Eksploratorze Windows.",
            $"Copied to the clipboard: {count}. Paste (Ctrl+V) into a folder on the NAS or in File Explorer.");

    public static string FsClipNotPlaced => T("Schowek jest zajęty przez inny program. Nic do niego nie trafiło; spróbuj ponownie.",
        "The clipboard is held by another program. Nothing was put there; try again.");

    /// <summary>The listing for File Explorer failed: pasting on the NAS still works (it needs no listing).</summary>
    public static string FsClipExplorerUnavailable(string reason) => T(
        $"Tych elementów nie da się wkleić w Eksploratorze Windows. {reason} Wklejenie w folderze na NAS-ie działa.",
        $"These items cannot be pasted in File Explorer. {reason} Pasting into a folder on the NAS works.");

    /// <summary>Items File Explorer will not receive (their names or places do not fit Windows), named before the paste.</summary>
    public static string FsClipExplorerSkips(IReadOnlyList<ExportSkip> skipped)
    {
        var listed = string.Join("; ", skipped.Take(ListedItems).Select(s => s.NasPath + " – " + ExportSkipReasonText(s.Reason)));
        var rest = skipped.Count > ListedItems ? T($"; i jeszcze {skipped.Count - ListedItems}", $"; and {skipped.Count - ListedItems} more") : string.Empty;
        return T($"W Eksploratorze Windows nie zostaną wklejone ({skipped.Count}): {listed}{rest}.",
            $"File Explorer will not receive ({skipped.Count}): {listed}{rest}.");
    }

    /// <summary>File Explorer asked for the description of a paste and the program could not give it: nothing was handed over.</summary>
    public static string ClipPasteInWindowsFailed(string reason) => T(
        $"Wklejenie w Eksploratorze Windows nie powiodło się. {reason} Nic nie przekazano.",
        $"The paste in File Explorer failed. {reason} Nothing was handed over.");

    public static string ExportSkipReasonText(ExportSkipReason reason) => reason switch
    {
        ExportSkipReason.NameNotAllowed => T("nazwa niedozwolona w Windows", "the name is not allowed on Windows"),
        ExportSkipReason.PathTooLong => T("ścieżka dłuższa niż 259 znaków liczonych od wklejanego folderu",
            "the path is longer than 259 characters counted from the pasted folder"),
        ExportSkipReason.SizeUnknown => T("NAS nie podał rozmiaru pliku", "the NAS did not report the size of the file"),
        _ => T("folder zagnieżdżony zbyt głęboko", "the folder is nested too deeply"),
    };

    public static string SourceKeptReasonText(SourceKeptReason reason) => reason switch
    {
        SourceKeptReason.NotConfirmedOnNas => T("NAS nie potwierdził pliku w tym samym rozmiarze", "the NAS did not confirm the file with the same size"),
        SourceKeptReason.ChangedSinceTransfer => T("zmienił się po przesłaniu", "it changed after the transfer"),
        SourceKeptReason.PasteNotConfirmed => T("Windows nie potwierdził wklejenia jako przeniesienia", "Windows did not confirm the paste as a move"),
        SourceKeptReason.FolderNotEmpty => T("folder nie jest pusty", "the folder is not empty"),
        _ => T("usuwanie nie powiodło się", "the deletion failed"),
    };

    public static string ExportPlanTooLarge(int limit) => T(
        $"Zaznaczono za dużo elementów, by wkleić je w Windows (limit: {limit} plików i folderów). Skopiuj mniejsze części.",
        $"Too many items were selected to paste them in Windows (limit: {limit} files and folders). Copy smaller parts.");

    public static string ExportListingIncomplete(string folder, FolderScanGap gap) => T(
        $"Nie udało się odczytać całej zawartości folderu {folder}.", $"The whole content of the folder {folder} could not be read.") + " " + ScanGapText(gap);

    /// <summary>Why a listing of a folder did not see every entry.</summary>
    public static string ScanGapText(FolderScanGap gap) => gap switch
    {
        FolderScanGap.TotalMissing => T("Nic nie potwierdza, że to cały folder.", "Nothing confirms that this is the whole folder."),
        FolderScanGap.OffsetIgnored => T("NAS powtórzył wcześniejszą stronę listy, więc reszty folderu nie da się odczytać.",
            "The NAS repeated an earlier page of the list, so the rest of the folder cannot be read."),
        FolderScanGap.TotalChanged => T("Zawartość folderu zmieniła się w trakcie sprawdzania.", "The folder's content changed while it was being checked."),
        FolderScanGap.EndedBeforeTotal => T("NAS zakończył listę przed podaną przez siebie liczbą elementów.", "The NAS ended the list before the number of entries it reported."),
        FolderScanGap.LimitReached => T("Folder jest większy niż granica sprawdzania tego programu.", "The folder is larger than this program's checking limit."),
        _ => string.Empty,
    };

    public static string FsSameFolder => T("Elementy są już w tym folderze. Nic nie zmieniono.", "The items are already in this folder. Nothing was changed.");
    public static string FsIntoItself => T(
        "Folderu nie można skopiować ani przenieść do niego samego ani do jego podfolderu. Nic nie zmieniono.",
        "A folder cannot be copied or moved into itself or into one of its subfolders. Nothing was changed.");

    // ---------------------------------------------------------------- Copy to… / Move to… (the NAS folder picker)

    public static string FsCopyToTitle(int count) => T($"Kopiuj do folderu na NAS-ie (elementy: {count})", $"Copy to a folder on the NAS (items: {count})");
    public static string FsMoveToTitle(int count) => T($"Przenieś do folderu na NAS-ie (elementy: {count})", $"Move to a folder on the NAS (items: {count})");
    public static string FsCopyHere => T("&Kopiuj tutaj", "&Copy here");
    public static string FsMoveHere => T("P&rzenieś tutaj", "&Move here");

    public static string PickGo => T("&Przejdź", "&Go to");
    public static string PickGoName => Plain(PickGo);
    public static string PickPathDescription => T(
        "Wpisz ścieżkę folderu, np. /dane/zdjęcia. Enter wybiera wpisany folder, Przejdź pokazuje jego podfoldery.",
        "Type a folder path, for example /data/photos. Enter chooses the typed folder; Go to shows its subfolders.");
    public static string PickPathInvalid => T(
        "Wpisz ścieżkę folderu na NAS-ie zaczynającą się od /, np. /dane/zdjęcia (bez \\, pustych części, . i ..).",
        "Type a folder path on the NAS that starts with /, for example /data/photos (without \\, empty parts, . or ..).");
}
