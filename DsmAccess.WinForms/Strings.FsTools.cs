using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Strings of the File Station tools: search, properties, favorites, archives, sharing links, background tasks.</summary>
internal static partial class Strings
{
    // Menus
    public static string FsMenuTools => T("N&arzędzia", "&Tools");
    public static string FsSearch => T("&Szukaj…", "&Search…");
    public static string FsProperties => T("&Właściwości…", "P&roperties…");
    public static string FsAddFavorite => T("&Dodaj bieżący folder do ulubionych", "&Add current folder to favorites");
    public static string FsRemoveFavorite => T("Usuń bieżący &folder z ulubionych", "Remove current folder from &favorites");
    public static string FsFavorites => T("&Ulubione…", "Fa&vorites…");
    public static string FsCompress => T("Utwórz archiwum &ZIP…", "Create &ZIP archive…");
    public static string FsExtract => T("&Rozpakuj archiwum…", "E&xtract archive…");
    public static string FsShare => T("Utwórz &link udostępniania…", "Create sharing &link…");
    public static string FsShareLinks => T("Li&nki udostępniania…", "S&haring links…");
    public static string FsBackgroundTasks => T("Zadania w &tle…", "Background &tasks…");

    // Common
    public static string ToolsClose => T("Za&mknij", "&Close");
    public static string ToolsCloseName => Plain(ToolsClose);
    public static string ToolsRefresh => T("&Odśwież", "&Refresh");
    public static string ToolsRefreshName => Plain(ToolsRefresh);
    public static string ToolsStatusLabel => T("S&tan:", "S&tatus:");
    public static string ToolsStatusName => NameOf(ToolsStatusLabel);
    public static string ToolsNoFolder => T("Ta akcja wymaga otwartego folderu.", "This action requires an open folder.");

    // Search
    public static string SearchTitle(string folder) => T($"Szukaj w {folder}", $"Search in {folder}");
    public static string SearchPatternLabel => T("&Szukana nazwa (można użyć * i ?):", "&Name to find (* and ? wildcards allowed):");
    public static string SearchPatternName => T("Szukana nazwa", "Name to find");
    public static string SearchStart => T("&Szukaj", "&Search");
    public static string SearchStartName => Plain(SearchStart);
    public static string SearchStop => T("&Zatrzymaj", "S&top");
    public static string SearchStopName => Plain(SearchStop);
    public static string SearchResultsLabel => T("&Wyniki:", "&Results:");
    public static string SearchResultsName => NameOf(SearchResultsLabel);
    public static string SearchResultsDescription => T("Enter przechodzi do lokalizacji.", "Enter goes to the location.");
    public static string ColLocation => T("Lokalizacja", "Location");
    public static string SearchGoTo => T("Przejdź do &lokalizacji", "Go to &location");
    public static string SearchGoToName => Plain(SearchGoTo);
    public static string SearchDownload => T("&Pobierz…", "&Download…");
    public static string SearchDownloadName => NameOf(SearchDownload);
    public static string SearchRunning => T("Wyszukiwanie…", "Searching…");
    public static string SearchDone(int count) => count == 0
        ? T("Zakończono. Nic nie znaleziono.", "Finished. Nothing found.")
        : T($"Zakończono. Znaleziono: {count}.", $"Finished. Found: {count}.");
    public static string SearchStopped => T("Wyszukiwanie zatrzymane.", "Search stopped.");
    public static string SearchNeedPattern => T("Wpisz szukaną nazwę.", "Enter a name to find.");

    // Properties
    public static string PropTitle(string name) => T($"Właściwości – {name}", $"Properties – {name}");
    public static string PropDetailsLabel => T("&Właściwości:", "&Properties:");
    public static string PropDetailsName => NameOf(PropDetailsLabel);
    public static string PropSizeLabel => T("Rozmiar &folderu:", "Folder &size:");
    public static string PropSizeName => NameOf(PropSizeLabel);
    public static string PropMd5Label => T("Suma &MD5:", "&MD5 checksum:");
    public static string PropMd5Name => NameOf(PropMd5Label);
    public static string PropCalcSize => T("Oblicz rozmiar f&olderu", "Calculate folder si&ze");
    public static string PropCalcSizeName => Plain(PropCalcSize);
    public static string PropCalcMd5 => T("Oblicz su&mę MD5", "Calculate M&D5");
    public static string PropCalcMd5Name => Plain(PropCalcMd5);
    public static string PropCancelCalc => T("&Anuluj obliczanie", "&Cancel calculation");
    public static string PropCancelCalcName => Plain(PropCancelCalc);
    public static string PropCalculating => T("Obliczanie…", "Calculating…");
    public static string PropCancelled => T("Obliczanie anulowane.", "Calculation cancelled.");
    public static string PropNotApplicable => T("(nie dotyczy)", "(not applicable)");
    public static string PropSizeResult(DirectorySizeResult r) => T(
        $"{FormatSize(r.TotalSize)} ({r.TotalSize.ToString("N0", CultureInfo.CurrentCulture)} B), plików: {r.FileCount}, folderów: {r.FolderCount}",
        $"{FormatSize(r.TotalSize)} ({r.TotalSize.ToString("N0", CultureInfo.CurrentCulture)} B), files: {r.FileCount}, folders: {r.FolderCount}");
    public static string PropUnknown => T("nieznane", "unknown");
    public static string PropKindFolder => T("Folder", "Folder");
    public static string PropKindFile => T("Plik", "File");

    public static string PropDetails(FileStationDetails d)
    {
        string Date(DateTimeOffset? v) => v is { } x ? Formatters.DateWithZone(x) : PropUnknown;
        string Text(string? v) => string.IsNullOrEmpty(v) ? PropUnknown : v;

        string Kind(bool? isDirectory) => isDirectory is { } folder ? (folder ? PropKindFolder : PropKindFile) : PropUnknown;
        var permissions = d.PosixText is { } posix ? $"{posix} ({d.Posix})" : PropUnknown;
        var lines = new List<string>
        {
            T($"Nazwa: {d.Name}", $"Name: {d.Name}"),
            T($"Ścieżka: {d.Path}", $"Path: {d.Path}"),
            T($"Rodzaj: {Kind(d.IsDirectory)}", $"Kind: {Kind(d.IsDirectory)}"),
        };
        if (d.IsDirectory != true)
        {
            lines.Add(T($"Rozmiar: {(d.Size is { } s ? $"{FormatSize(s)} ({s.ToString("N0", CultureInfo.CurrentCulture)} B)" : PropUnknown)}",
                $"Size: {(d.Size is { } s2 ? $"{FormatSize(s2)} ({s2.ToString("N0", CultureInfo.CurrentCulture)} B)" : PropUnknown)}"));
        }

        lines.Add(T($"Ścieżka rzeczywista: {Text(d.RealPath)}", $"Real path: {Text(d.RealPath)}"));
        lines.Add(T($"Właściciel: {Text(d.Owner)}", $"Owner: {Text(d.Owner)}"));
        lines.Add(T($"Grupa: {Text(d.Group)}", $"Group: {Text(d.Group)}"));
        lines.Add(T($"Uprawnienia POSIX: {permissions}", $"POSIX permissions: {permissions}"));
        if (d.AclRead is not null || d.AclWrite is not null || d.AclExecute is not null || d.AclDelete is not null || d.AclAppend is not null)
        {
            string Flag(bool? v) => v is null ? PropUnknown : v.Value ? T("tak", "yes") : T("nie", "no");
            lines.Add(T(
                $"Uprawnienia ACL: odczyt {Flag(d.AclRead)}, zapis {Flag(d.AclWrite)}, wykonywanie {Flag(d.AclExecute)}, usuwanie {Flag(d.AclDelete)}, dołączanie {Flag(d.AclAppend)}",
                $"ACL permissions: read {Flag(d.AclRead)}, write {Flag(d.AclWrite)}, execute {Flag(d.AclExecute)}, delete {Flag(d.AclDelete)}, append {Flag(d.AclAppend)}"));
        }

        lines.Add(T($"Data modyfikacji: {Date(d.Modified)}", $"Modified: {Date(d.Modified)}"));
        lines.Add(T($"Data ostatniego dostępu: {Date(d.Accessed)}", $"Accessed: {Date(d.Accessed)}"));
        lines.Add(T($"Data zmiany: {Date(d.Changed)}", $"Changed: {Date(d.Changed)}"));
        lines.Add(T($"Data utworzenia: {Date(d.Created)}", $"Created: {Date(d.Created)}"));
        return string.Join(Environment.NewLine, lines);
    }

    // Favorites
    public static string FavTitle => T("Ulubione", "Favorites");
    public static string FavListLabel => T("&Ulubione foldery:", "&Favorite folders:");
    public static string FavListName => NameOf(FavListLabel);
    public static string FavListDescription => T("Enter otwiera folder, Delete usuwa z ulubionych.", "Enter opens the folder, Delete removes it from favorites.");
    public static string ColPath => T("Ścieżka", "Path");
    public static string ColStatus => T("Stan", "Status");
    public static string FavAvailable => T("Dostępny", "Available");
    public static string FavBroken => T("Niedostępny", "Unavailable");
    public static string FavGo => T("&Przejdź", "&Go to");
    public static string FavGoName => Plain(FavGo);
    public static string FavRemove => T("&Usuń z ulubionych", "&Remove from favorites");
    public static string FavRemoveName => Plain(FavRemove);
    public static string FavEmpty => T("Brak ulubionych folderów.", "No favorite folders.");
    public static string FavCount(int count) => T($"Ulubione foldery: {count}.", $"Favorite folders: {count}.");
    public static string FavAdded(string name) => T($"Dodano „{name}” do ulubionych.", $"Added \"{name}\" to favorites.");
    public static string FavRemoved(string name) => T($"Usunięto „{name}” z ulubionych.", $"Removed \"{name}\" from favorites.");

    // Archives
    public static string ZipTitle => T("Utwórz archiwum ZIP", "Create ZIP archive");
    public static string ZipNameLabel => T("&Nazwa archiwum w bieżącym folderze:", "Archive &name in the current folder:");
    public static string ZipNameName => NameOf(ZipNameLabel);
    public static string ExtractTitle(string name) => T($"Rozpakuj – {name}", $"Extract – {name}");
    public static string ExtractGroup => T("Miejsce docelowe", "Destination");
    public static string ExtractHere => T("&Bieżący folder", "&Current folder");
    public static string ExtractHereName => Plain(ExtractHere);
    public static string ExtractOther => T("&Wybrany folder:", "&Chosen folder:");
    public static string ExtractOtherName => NameOf(ExtractOther);
    public static string ExtractPathLabel => T("&Ścieżka folderu docelowego:", "Destination folder &path:");
    public static string ExtractPathName => NameOf(ExtractPathLabel);
    public static string ExtractSubfolder => T("Utwórz &podfolder o nazwie archiwum", "Create a &subfolder named after the archive");
    public static string ExtractSubfolderName => Plain(ExtractSubfolder);
    public static string ExtractOverwrite => T("&Zastąp istniejące pliki", "&Replace existing files");
    public static string ExtractOverwriteName => Plain(ExtractOverwrite);
    public static string ExtractStart => T("&Rozpakuj", "&Extract");
    public static string ExtractStartName => Plain(ExtractStart);
    public static string ExtractNeedPath => T("Podaj ścieżkę folderu docelowego, na przykład /dokumenty/nowy.", "Enter a destination folder path, for example /documents/new.");
    public static string ExtractOneArchive => T("Zaznacz jeden plik archiwum.", "Select one archive file.");

    // Sharing
    public static string ShareTitle(string name) => T($"Link udostępniania – {name}", $"Sharing link – {name}");
    public static string SharePasswordLabel => T("&Hasło (opcjonalne):", "&Password (optional):");
    public static string SharePasswordName => NameOf(SharePasswordLabel);
    public static string ShareExpireCheck => T("Ustaw &datę wygaśnięcia", "Set an e&xpiration date");
    public static string ShareExpireCheckName => Plain(ShareExpireCheck);
    public static string ShareExpireLabel => T("Data &wygaśnięcia:", "Expiration &date:");
    public static string ShareExpireName => NameOf(ShareExpireLabel);
    public static string ShareCreate => T("&Utwórz link", "&Create link");
    public static string ShareCreateName => Plain(ShareCreate);
    public static string ShareUrlLabel => T("Adres &linku:", "Link &URL:");
    public static string ShareUrlName => NameOf(ShareUrlLabel);
    public static string ShareCopy => T("&Kopiuj adres", "Co&py URL");
    public static string ShareCopyName => Plain(ShareCopy);
    public static string ShareCreated => T("Utworzono link. Adres jest w polu poniżej.", "Link created. The URL is in the field below.");
    public static string ShareCopied => T("Skopiowano adres.", "URL copied.");
    public static string ShareCreating => T("Tworzenie linku…", "Creating the link…");
    public static string ShareNeedOne => T("Zaznacz dokładnie jeden element do udostępnienia.", "Select exactly one item to share.");
    public static string LinksTitle => T("Linki udostępniania", "Sharing links");
    public static string LinksListLabel => T("&Linki:", "&Links:");
    public static string LinksListName => NameOf(LinksListLabel);
    public static string LinksListDescription => T("Delete usuwa zaznaczone linki; daty ważności podaje NAS, bez strefy czasowej.", "Delete removes the selected links; NAS expiry dates come without a time zone.");

    /// <summary>The expiry cell: no date at all means the link never expires; a date the program cannot read is shown as it came, so it is not mistaken for none.</summary>
    public static string LinkExpiry(string? reported)
    {
        if (string.IsNullOrWhiteSpace(reported))
        {
            return T("bez terminu", "never expires");
        }

        return DateTime.TryParse(reported, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? (date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            : T($"nieczytelna data: {reported}", $"unreadable date: {reported}");
    }
    public static string ColExpires => T("Wygasa", "Expires");
    public static string ColPassword => T("Hasło", "Password");
    public static string LinksDeleteConfirm(int count) => count == 1
        ? T("Usunąć zaznaczony link?", "Delete the selected link?")
        : T($"Usunąć zaznaczone linki ({count})?", $"Delete the selected links ({count})?");
    public static string LinksDeleted(int count) => T($"Usunięto linki: {count}.", $"Deleted links: {count}.");
    public static string LinksCount(int count) => T($"Linki udostępniania: {count}.", $"Sharing links: {count}.");
    public static string Yes => T("tak", "yes");
    public static string No => T("nie", "no");
    public static string None => T("brak", "none");

    // Background tasks
    public static string TasksTitle => T("Zadania File Station w tle", "File Station background tasks");
    public static string TasksListLabel => T("&Zadania na NAS-ie:", "&Tasks on the NAS:");
    public static string TasksListName => NameOf(TasksListLabel);
    public static string ColKind => T("Rodzaj", "Kind");
    public static string ColState => T("Stan", "State");
    public static string ColProgress => T("Postęp", "Progress");
    public static string ColItems => T("Elementy", "Items");
    public static string ColStarted => T("Rozpoczęto", "Started");
    public static string TaskKind(string kind) => kind switch
    {
        "CopyMove" => T("Kopiowanie lub przenoszenie", "Copy or move"),
        "Delete" => T("Usuwanie", "Delete"),
        "Extract" => T("Rozpakowywanie", "Extract"),
        "Compress" => T("Kompresja", "Compress"),
        "DirSize" => T("Obliczanie rozmiaru", "Size calculation"),
        "MD5" => T("Obliczanie MD5", "MD5 calculation"),
        _ => kind,
    };
    public static string TaskRunning => T("W toku", "Running");
    public static string TaskFinished => T("Zakończone", "Finished");
    public static string TaskStop => T("&Zatrzymaj zadanie", "&Stop task");
    public static string TaskStopName => Plain(TaskStop);
    public static string TaskClear => T("&Wyczyść zakończone", "Clear &finished");
    public static string TaskClearName => Plain(TaskClear);
    public static string TaskPause => T("&Wstrzymaj odświeżanie", "&Pause refresh");
    public static string TaskPauseName => Plain(TaskPause);
    public static string TaskResume => T("&Wznów odświeżanie", "&Resume refresh");
    public static string TaskResumeName => Plain(TaskResume);
    public static string TaskStopConfirm(int count) => count == 1
        ? T("Zatrzymać zaznaczone zadanie na NAS-ie?", "Stop the selected task on the NAS?")
        : T($"Zatrzymać zaznaczone zadania na NAS-ie ({count})?", $"Stop the selected tasks on the NAS ({count})?");
    public static string TaskStopped(int count) => T($"Wysłano żądanie zatrzymania zadań: {count}.", $"Stop requested for tasks: {count}.");
    public static string TaskNoneSelected => T("Zaznacz zadanie, które jest w toku.", "Select a task that is running.");
    public static string TasksSummary(int running, int total) => T(
        $"Zadania: {total}, w toku: {running}.", $"Tasks: {total}, running: {running}.");
    public static string TasksPaused => T("Odświeżanie wstrzymane.", "Refresh paused.");
    public static string TasksAutoStopped => T("Automatyczne odświeżanie zatrzymane z powodu błędu. Użyj przycisku Odśwież.",
        "Automatic refresh stopped because of an error. Use the Refresh button.");
    public static string TasksAllDone => T("Wszystkie zadania zakończone.", "All tasks have finished.");
}
