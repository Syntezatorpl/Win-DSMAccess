using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Strings of the Files module (File Station form, prompts and transfer progress dialog).</summary>
internal static partial class Strings
{
    public static string FsTitle(string? path) => path is null
        ? T("Pliki – foldery udostępnione", "Files – shared folders")
        : T($"Pliki – {path}", $"Files – {path}");
    public static string FsPathLabel => T("&Bieżąca ścieżka:", "Current &path:");
    public static string FsPathName => NameOf(FsPathLabel);
    public static string FsRootPath => T("(foldery udostępnione)", "(shared folders)");
    public static string FsListLabel => T("&Elementy:", "&Items:");
    public static string FsListName => NameOf(FsListLabel);
    public static string ColName => T("Nazwa", "Name");
    public static string ColSize => T("Rozmiar", "Size");
    public static string ColType => T("Typ", "Type");
    public static string ColModified => T("Data modyfikacji", "Date modified");
    public static string TypeFolder => T("Folder plików", "File folder");
    public static string TypeFile => T("Plik", "File");
    public static string TypeShare => T("Folder udostępniony", "Shared folder");

    public static string FsMenuBarName => T("Menu modułu Pliki", "Files module menu");
    public static string FsMenuActions => T("&Akcje", "&Actions");
    public static string FsMenuNavigate => T("&Nawigacja", "&Navigate");
    public static string FsOpen => T("&Otwórz", "&Open");
    public static string FsOpenName => Plain(FsOpen);
    public static string FsDownload => T("&Pobierz…", "Do&wnload…");
    public static string FsUploadFiles => T("Wyślij pl&iki…", "Upload &files…");
    public static string FsUploadFolder => T("Wyślij &folder…", "Upload f&older…");
    public static string FsPasteClipboard => T("&Wklej pliki z Windows", "&Paste files from Windows");
    public static string FsNewFolder => T("&Nowy folder…", "&New folder…");
    public static string FsRename => T("Zmień n&azwę…", "&Rename…");
    public static string FsDelete => T("&Usuń", "&Delete");
    public static string FsCopyNas => T("&Kopiuj na NAS-ie", "&Copy on the NAS");
    public static string FsMoveNas => T("P&rzenieś na NAS-ie", "Mo&ve on the NAS");
    public static string FsPasteNas => T("Wklej na NA&S-ie", "Paste on the N&AS");
    public static string FsRefresh => T("O&dśwież", "&Refresh");
    public static string FsParent => T("Folder &nadrzędny", "Parent &folder");
    public static string FsPrevPage => T("&Poprzednia strona", "&Previous page");
    public static string FsPrevPageName => Plain(FsPrevPage);
    public static string FsNextPage => T("Następna &strona", "Ne&xt page");
    public static string FsNextPageName => Plain(FsNextPage);

    public static string FsLoading => T("Wczytywanie…", "Loading…");
    public static string FsPageInfo(int from, int to, int total, int page, int pages) =>
        total == 0
            ? T("Brak elementów.", "No items.")
            : T($"Elementy {from}–{to} z {total}. Strona {page} z {pages}.", $"Items {from}–{to} of {total}. Page {page} of {pages}.");
    public static string FsStatusName => NameOf(FsStatusCaption);
    public static string FsNotAtRoot => T("Najpierw otwórz folder udostępniony.",
        "Open a shared folder first.");
    public static string FsNothingSelected => T("Nic nie zaznaczono.", "Nothing selected.");
    public static string FsOneItemNeeded => T("Zaznacz dokładnie jeden element.", "Select exactly one item.");
    public static string FsClipboardEmpty => T("Schowek nie zawiera plików ani folderów.", "The clipboard contains no files or folders.");
    public static string FsNasClipboardEmpty => T("Najpierw skopiuj lub przenieś elementy na NAS-ie.", "First copy or move items on the NAS.");
    public static string FsNasClipboardSet(int count, bool move) => move
        ? T($"Do przeniesienia: {count}. Wklej w folderze docelowym.", $"To move: {count}. Paste in the target folder.")
        : T($"Do skopiowania: {count}. Wklej w folderze docelowym.", $"To copy: {count}. Paste in the target folder.");

    public static string FsRenameLabel => T("&Nowa nazwa:", "&New name:");
    public static string FsRenameName => NameOf(FsRenameLabel);
    public static string FsNewFolderLabel => T("&Nazwa folderu:", "Folder &name:");
    public static string FsNewFolderName => NameOf(FsNewFolderLabel);
    public static string PromptOk => T("&OK", "&OK");
    public static string PromptOkName => "OK";
    /// <summary>No access key: Esc is the key of Cancel, and a shared letter collided with another control in most dialogs.</summary>
    public static string PromptCancel => T("Anuluj", "Cancel");
    public static string PromptCancelName => Plain(PromptCancel);

    public static string FsConfirmDeleteTitle => T("Potwierdź usunięcie", "Confirm deletion");
    public static string FsDeleted(int count) => T($"Usunięto elementów: {count}.", $"Deleted items: {count}.");
    public static string FsRenamed(string name) => T($"Zmieniono nazwę na „{name}”.", $"Renamed to \"{name}\".");
    public static string FsFolderCreated(string name) => T($"Utworzono folder „{name}”.", $"Created folder \"{name}\".");
    public static string FsCopied(int count) => T($"Skopiowano elementów: {count}.", $"Copied items: {count}.");
    public static string FsMoved(int count) => T($"Przeniesiono elementów: {count}.", $"Moved items: {count}.");
    public static string FsItemError(string item, string reason) => T($"{reason} Element: {item}.", $"{reason} Item: {item}.");

    /// <summary>Several failed items: the first <paramref name="items"/> are listed, <paramref name="more"/> counts the rest.</summary>
    public static string FsItemErrors(IReadOnlyList<string> items, int more, string reason)
    {
        var list = string.Join("; ", items);
        return more > 0
            ? T($"{reason} Elementy z błędem ({items.Count + more}): {list}; oraz {more} innych.",
                $"{reason} Failed items ({items.Count + more}): {list}; and {more} more.")
            : T($"{reason} Elementy z błędem ({items.Count}): {list}.", $"{reason} Failed items ({items.Count}): {list}.");
    }

    public static string FsSaveTitle => T("Zapisz pobrany plik", "Save downloaded file");
    public static string FsSaveFilterZip => T("Archiwum ZIP (*.zip)|*.zip", "ZIP archive (*.zip)|*.zip");
    public static string FsSaveFilterAll => T("Wszystkie pliki (*.*)|*.*", "All files (*.*)|*.*");
    public static string FsMultipleArchiveName => T("Pliki", "Files");

    // Transfer progress dialog
    public static string TransferStatusLabel => T("&Stan transferu:", "Transfer &status:");
    public static string TransferStatusName => NameOf(TransferStatusLabel);
    public static string TransferProgressName => T("Postęp transferu", "Transfer progress");
    public static string TransferCancel => T("&Anuluj transfer", "&Cancel transfer");
    public static string TransferCancelName => Plain(TransferCancel);
    public static string TransferClose => T("&Zamknij podgląd", "Cl&ose preview"); // "&Cancel" had the same key in English
    public static string TransferCloseName => Plain(TransferClose);
    public static string TransferPreparing => T("Przygotowywanie transferu…", "Preparing the transfer…");
    public static string TransferCancelling => T("Anulowanie transferu…", "Cancelling the transfer…");
    public static string TransferCurrent(string name, int index, int count) => count > 1
        ? T($"Bieżący plik: {name} ({index} z {count})", $"Current file: {name} ({index} of {count})")
        : T($"Bieżący plik: {name}", $"Current file: {name}");
    public static string TransferBytes(long done, long? total, double? percent)
    {
        var pct = percent is { } p ? string.Create(CultureInfo.CurrentCulture, $"{Math.Round(p * 100):0}%") : "?";
        return total is { } t && t > 0
            ? T($"Postęp: {pct} ({FormatSize(done)} z {FormatSize(t)})", $"Progress: {pct} ({FormatSize(done)} of {FormatSize(t)})")
            : T($"Przesłano: {FormatSize(done)}", $"Transferred: {FormatSize(done)}");
    }

    /// <summary>
    /// File and transfer size with binary units written as IEC (1 KiB = 1024 B). Disk and package sizes use MB/GB for powers of 1000; KB/MB/GB for
    /// 1024-based values as well would make "1 GB" mean two different sizes in one program; <see cref="Formatters"/> holds both rules.
    /// </summary>
    public static string FormatSize(long bytes) => Formatters.BinaryBytes(bytes);

    /// <summary>The rounded size followed by the exact count of bytes ("1,5 MiB (1 572 864 B)"), for detail texts that show a rounded cell.</summary>
    public static string FormatSizeExact(long bytes) =>
        bytes < 1024 ? FormatSize(bytes) : FormatSize(bytes) + " (" + bytes.ToString("N0", CultureInfo.CurrentCulture) + " B)";

    public static string FsShortcutsText => T(
        string.Join("\r\n",
        [
            "Pliki (File Station):",
            "Enter – otwórz folder albo plik: plik otwiera się w programie domyślnym, a zmiany zapisane w nim trafiają na NAS",
            "Ctrl+S – pobierz zaznaczone elementy na ten komputer; kilka elementów albo folder jako jeden ZIP",
            "Backspace – folder nadrzędny",
            "F5 – odśwież",
            "F2 – zmień nazwę",
            "Delete – usuń zaznaczone elementy",
            "Ctrl+A – zaznacz wszystko na tej stronie listy",
            "Ctrl+Spacja – przełącz zaznaczenie bieżącego elementu",
            "Shift+strzałki – rozszerz zaznaczenie",
            "Shift+F10 – menu podręczne",
            "Ctrl+V – Wklej pliki z Windows: wysyła je na NAS",
            "Ctrl+Shift+C / Ctrl+Shift+X – zaznacz do skopiowania / przeniesienia na NAS-ie",
            "Ctrl+Shift+V – Wklej na NAS-ie: do bieżącego folderu",
            "Ctrl+N – nowy folder",
            "Ctrl+O / Ctrl+Shift+O – wyślij pliki / folder z komputera",
            "Alt+Enter – właściwości",
            "Ctrl+F – szukaj w bieżącym folderze",
            "Ctrl+D / Ctrl+Shift+D – dodaj / usuń bieżący folder w ulubionych",
            "Ctrl+B – lista ulubionych",
            "Ctrl+E – pliki otwarte z NAS-a",
            "Ctrl+Shift+Z / Ctrl+Shift+E – spakuj / rozpakuj",
            "Ctrl+L / Ctrl+Shift+L – utwórz link udostępniania / lista linków",
            "Ctrl+T – zadania w tle na NAS-ie",
            "Alt+PageUp / Alt+PageDown – poprzednia / następna strona listy",
            "Ctrl+Shift+T – lista operacji programu",
        ]),
        string.Join("\r\n",
        [
            "Files (File Station):",
            "Enter – open a folder or a file: a file opens in its default program, and changes saved in it go to the NAS",
            "Ctrl+S – download the selected items to this computer; several items or a folder as one ZIP",
            "Backspace – parent folder",
            "F5 – refresh",
            "F2 – rename",
            "Delete – delete the selected items",
            "Ctrl+A – select everything on this page of the list",
            "Ctrl+Space – toggle selection of the current item",
            "Shift+arrows – extend the selection",
            "Shift+F10 – context menu",
            "Ctrl+V – Paste files from Windows: uploads them to the NAS",
            "Ctrl+Shift+C / Ctrl+Shift+X – mark items to copy / move on the NAS",
            "Ctrl+Shift+V – Paste on the NAS: into the current folder",
            "Ctrl+N – new folder",
            "Ctrl+O / Ctrl+Shift+O – upload files / a folder from this computer",
            "Alt+Enter – properties",
            "Ctrl+F – search in the current folder",
            "Ctrl+D / Ctrl+Shift+D – add / remove the current folder in favorites",
            "Ctrl+B – list of favorites",
            "Ctrl+E – files opened from the NAS",
            "Ctrl+Shift+Z / Ctrl+Shift+E – compress / extract",
            "Ctrl+L / Ctrl+Shift+L – create a sharing link / list of links",
            "Ctrl+T – background tasks on the NAS",
            "Alt+PageUp / Alt+PageDown – previous / next page of the list",
            "Ctrl+Shift+T – program operation list",
        ]));
}

internal static partial class Strings
{
    public static string ConflictTitlePaste(string path) => T($"Wklej do {path}", $"Paste into {path}");
    public static string ConflictTitleMove(string path) => T($"Przenieś do {path}", $"Move into {path}");
    public static string ConflictSummary(int count) => count switch
    {
        0 => T("W sprawdzonej części folderu nie znaleziono elementów o tych nazwach.", "No item with these names was found in the part of the folder that was checked."),
        1 => T("Element o tej nazwie już istnieje w tym folderze.", "An item with this name already exists in this folder."),
        _ => T($"Elementy o tych nazwach już istnieją w tym folderze: {count}.", $"Items with these names already exist in this folder: {count}."),
    };

    public static string ConflictNoneFound => T("(nie znaleziono w sprawdzonej części folderu)", "(none found in the part of the folder that was checked)");
    public static string ConflictScanLabel => T("&Uwaga dotycząca sprawdzenia:", "Note on the &scope of the check:");
    public static string ConflictScanName => NameOf(ConflictScanLabel);

    /// <summary>Why the check of <paramref name="folder"/> did not see every entry, how many it saw, and what each choice then means.</summary>
    public static string ConflictScanIncomplete(ExistingNames scan, string folder)
    {
        var seen = scan.ReportedTotal is { } total
            ? T($"Sprawdzono {scan.Listed} z {total} elementów folderu {folder}.", $"{scan.Listed} of the {total} entries of {folder} were checked.")
            : T($"Sprawdzono {scan.Listed} elementów folderu {folder}; NAS nie podał ich łącznej liczby.", $"{scan.Listed} entries of {folder} were checked; the NAS did not report how many it holds.");
        var why = scan.Gap switch
        {
            FolderScanGap.TotalMissing => T("Nic nie potwierdza, że to cały folder.", "Nothing confirms that this is the whole folder."),
            FolderScanGap.OffsetIgnored => T("NAS powtórzył wcześniejszą stronę listy, więc reszty folderu nie da się odczytać.",
                "The NAS repeated an earlier page of the list, so the rest of the folder cannot be read."),
            FolderScanGap.TotalChanged => T("Zawartość folderu zmieniła się w trakcie sprawdzania.", "The folder's content changed while it was being checked."),
            FolderScanGap.EndedBeforeTotal => T("NAS zakończył listę przed podaną przez siebie liczbą elementów.", "The NAS ended the list before the number of entries it reported."),
            FolderScanGap.LimitReached => T("Folder jest większy niż granica sprawdzania tego programu.", "The folder is larger than this program's checking limit."),
            _ => string.Empty,
        };
        return seen + " " + why + " " + T(
            "Lista może nie zawierać wszystkich powtarzających się nazw. „Zachowaj” pozostawi także niewykryte, „Zastąp” je zastąpi.",
            "The list may miss conflicting names. \"Keep\" also keeps those not found; \"Replace\" replaces them.");
    }

    public static string ConflictCheckFailed(string folder, string reason) => T(
        $"Nie udało się sprawdzić, czy w {folder} istnieją już elementy o tych nazwach: {reason} Nic nie wysłano.",
        $"Could not check whether {folder} already holds items with these names: {reason} Nothing was sent.");
    public static string ConflictListLabel => T("&Powtarzające się nazwy:", "&Conflicting names:");
    public static string ConflictListName => NameOf(ConflictListLabel);
    public static string ConflictGroup => T("Jeśli element już istnieje", "If an item already exists");
    public static string ConflictKeep => T("&Zachowaj istniejący element", "&Keep existing item");
    public static string ConflictKeepName => Plain(ConflictKeep);
    public static string ConflictReplace => T("Za&stąp istniejący element", "&Replace existing item");
    public static string ConflictReplaceName => Plain(ConflictReplace);
    public static string ConflictUploadButton => T("&Wyślij", "&Upload");
    public static string ConflictUploadButtonName => Plain(ConflictUploadButton);
    public static string ConflictPasteButton => T("&Wklej", "&Paste");
    public static string ConflictPasteButtonName => Plain(ConflictPasteButton);
    public static string ConflictMoveButton => T("&Przenieś", "&Move");
    public static string ConflictMoveButtonName => Plain(ConflictMoveButton);
}
