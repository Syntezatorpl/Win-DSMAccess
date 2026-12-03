using DsmAccess.Core.HyperBackup;

namespace DsmAccess.WinForms;

/// <summary>Strings of Hyper Backup.</summary>
internal static partial class Strings
{
    public static string HbTitle => "Hyper Backup";
    public static string HbLoading => T("Wczytywanie zadań kopii zapasowych…", "Loading backup tasks…");
    public static string HbSearchName => T("Szukaj", "Search");
    public static string HbSearchWhat => T("nazwa, miejsce docelowe, stan", "name, destination, state");
    public static string HbListLabel => T("&Zadania kopii zapasowych:", "&Backup tasks:");
    public static string HbListName => NameOf(HbListLabel);
    public static string HbListDescription => T("Enter otwiera wersje kopii zapasowej.", "Enter opens the backup versions.");
    public static string HbColName => T("Nazwa", "Name");
    public static string HbColDestination => T("Miejsce docelowe", "Destination");
    public static string HbColTarget => T("Cel", "Target");
    public static string HbColState => T("Stan", "State");
    public static string HbColProgress => T("Postęp", "Progress");
    public static string HbColEncryption => T("Szyfrowanie", "Encryption");
    public static string HbBackUp => T("&Utwórz kopię teraz", "Back &up now");
    public static string HbBackUpName => Plain(HbBackUp);
    public static string HbCancel => T("A&nuluj kopię…", "Ca&ncel backup…");
    public static string HbCancelName => NameOf(HbCancel);
    public static string HbVersions => T("W&ersje…", "&Versions…");
    public static string HbVersionsName => NameOf(HbVersions);
    public static string HbLog => T("&Dziennik…", "L&og…");
    public static string HbLogName => NameOf(HbLog);
    public static string HbCancelTitle => T("Anulować tę kopię zapasową?", "Cancel this backup?");
    public static string HbCancelMessage(string name) => T(
        $"Kopia zapasowa „{name}” zostanie zatrzymana. Częściowa wersja zostanie, oznaczona jako anulowana; przesłane dane nie zostaną usunięte.",
        $"The backup \"{name}\" will be stopped. The partial version stays, marked as cancelled; data already transferred is not removed.");
    public static string HbCancelAction => T("&Anuluj kopię", "&Cancel backup");
    public static string HbBackUpStarted(string n) => T($"Rozpoczęto kopię zapasową: {n}.", $"Backup started: {n}.");
    public static string HbCancelRequested(string n) => T($"Zażądano anulowania: {n}.", $"Cancellation requested: {n}.");
    public static string HbFailedWhile(string action, string reason) => T($"Nie udało się {action}: {reason}", $"Could not {action}: {reason}");
    public static string HbActionStart => T("uruchomić kopii zapasowej", "start the backup");
    public static string HbActionCancel => T("anulować kopii zapasowej", "cancel the backup");
    public static string HbSummary(int tasks, int running) => T($"Zadania kopii zapasowych: {tasks}, uruchomione: {running}.", $"Backup tasks: {tasks}, running: {running}.");
    public static string HbNoTasks => T("Brak zadań kopii zapasowych na tym NAS-ie.", "No backup tasks on this NAS.");

    public static string HbStatus(string raw) => raw switch
    {
        "none" => T("Bezczynne", "Idle"),
        "backup" => T("Trwa kopia", "Backing up"),
        "canceling" => T("Anulowanie", "Cancelling"),
        _ => raw,
    };

    public static string HbStep(string raw) => raw switch
    {
        "prebackup" => T("Wstępne sprawdzanie", "Preliminary checks"),
        "backup_prepare" => T("Przygotowanie kopii", "Preparing the backup"),
        "app_backup" => T("Kopiowanie aplikacji", "Backing up applications"),
        "data_backup" => T("Kopiowanie danych", "Backing up data"),
        "config_backup" => T("Kopiowanie konfiguracji", "Backing up the configuration"),
        "backup_complete" => T("Kończenie", "Finalising"),
        _ => raw,
    };

    public static string HbDestination(HyperBackupTask t) => t.DestinationToken switch
    {
        "image_local" or "local" => T("Lokalny folder udostępniony", "Local shared folder"),
        "webdav" => "WebDAV",
        "rsync" or "rsync_ds" => T("Serwer rsync", "rsync server"),
        "image_remote" => T("Zdalny NAS Synology", "Remote Synology NAS"),
        var other => other,
    };

    public static string HbEncryption(bool encrypted) => encrypted ? T("Szyfrowana", "Encrypted") : T("Nieszyfrowana", "Not encrypted");

    /// <summary>
    /// The progress cell. A current progress block is shown as read; an unreported percentage is "unknown", never 0. When this read
    /// of the live state failed, the cell says so and an earlier state is shown only as stale, with its read time.
    /// </summary>
    public static string HbProgressCell(HyperBackupTask t)
    {
        if (t.LiveUnavailable)
        {
            return t.PreviousLive?.Progress is { } old && t.PreviousLiveReadAt is { } at
                ? T($"Nieaktualne (odczyt z {Formatters.Date(at.LocalDateTime)}): {HbProgressText(old)}", $"Out of date (read at {Formatters.Date(at.LocalDateTime)}): {HbProgressText(old)}")
                : T("Bieżący stan nieznany, odczyt nieudany", "Current state unknown, the read failed");
        }

        return t.Live?.Progress is { } p ? HbProgressText(p) : T("Nie trwa", "Not running");
    }

    private static string HbProgressText(HyperBackupProgress p) => !p.ShowsPercentage
        ? HbStep(p.Step)
        : p.Percentage is { } percent ? $"{HbStep(p.Step)}, {percent}%" : T($"{HbStep(p.Step)}, postęp nieznany", $"{HbStep(p.Step)}, progress unknown");

    /// <summary>The state cell: DSM's status of this read, marked when the live state could not be read.</summary>
    public static string HbStateCell(HyperBackupTask t) => t.LiveUnavailable
        ? T($"{HbStatus(t.EffectiveStatus)} (z listy zadań; bieżącego stanu nie odczytano)", $"{HbStatus(t.EffectiveStatus)} (from the task list; current state not read)")
        : HbStatus(t.EffectiveStatus);

    public static string HbUnavailableSummary(IReadOnlyList<HyperBackupTask> tasks, string reason) => T(
        $" Nie odczytano bieżącego stanu zadań: {string.Join(", ", tasks.Select(t => t.Name))}. Powód: {reason} Do udanego odczytu nie można ich uruchomić ani anulować.",
        $" The current state of these tasks was not read: {string.Join(", ", tasks.Select(t => t.Name))}. Reason: {reason} Until a read succeeds they cannot be started or cancelled.");

    // ---- observed runs
    public static string HbColLastRun => T("Ostatni przebieg", "Last run");
    public static string HbLastRunNone => T("nie obserwowano w tej sesji", "not observed in this session");
    public static string HbLastRunWatching(DateTimeOffset since) => T(
        $"trwa, obserwowany od {Formatters.Date(since.LocalDateTime)}", $"running, observed since {Formatters.Date(since.LocalDateTime)}");

    public static string HbLastRunCell(HyperBackupRunResult? result, bool watching, DateTimeOffset? since) =>
        watching && since is { } s ? HbLastRunWatching(s) : result is null ? HbLastRunNone : HbRunResult(result);

    /// <summary>
    /// How an observed run ended, with its evidence. Only a version DSM recorded as successful is called a success; the end of
    /// the "running" state alone is never one.
    /// </summary>
    public static string HbRunResult(HyperBackupRunResult r)
    {
        var at = Formatters.Date(r.EndSeen.LocalDateTime);
        var errors = r.NewErrors is > 0
            ? T($" W dzienniku są nowe błędy ({r.NewErrors}); sprawdź dziennik.", $" The task log has new errors ({r.NewErrors}); check the log.")
            : string.Empty;
        var cancel = r.CancelRequested && r.Outcome != HyperBackupRunOutcome.Cancelled
            ? T(" Wcześniej zażądano anulowania.", " A cancellation had been requested.")
            : string.Empty;
        return r.Outcome switch
        {
            HyperBackupRunOutcome.Succeeded => T(
                $"Kopia „{r.TaskName}” zakończona powodzeniem ({at}); NAS zapisał udaną wersję {r.VersionId}.{errors}",
                $"Backup \"{r.TaskName}\" succeeded ({at}); the NAS recorded version {r.VersionId} as successful.{errors}"),
            HyperBackupRunOutcome.Cancelled => T(
                $"Kopia „{r.TaskName}” anulowana ({at}); NAS zapisał wersję {r.VersionId} jako anulowaną.{errors}",
                $"Backup \"{r.TaskName}\" cancelled ({at}); the NAS recorded version {r.VersionId} as cancelled.{errors}"),
            HyperBackupRunOutcome.Failed when r.Reason == HyperBackupRunReason.VersionOtherStatusWithErrors => T(
                $"Kopia „{r.TaskName}” nie powiodła się ({at}): wersja {r.VersionId} ma stan „{r.VersionStatus}”, a w dzienniku są nowe błędy ({r.NewErrors}). Sprawdź dziennik.{cancel}",
                $"Backup \"{r.TaskName}\" failed ({at}): version {r.VersionId} has the status \"{r.VersionStatus}\" and the task log has new errors ({r.NewErrors}). Check the log.{cancel}"),
            HyperBackupRunOutcome.Failed => T(
                $"Kopia „{r.TaskName}” nie powiodła się ({at}): w dzienniku są nowe błędy ({r.NewErrors}), a NAS nie zapisał nowej wersji. Sprawdź dziennik.{cancel}",
                $"Backup \"{r.TaskName}\" failed ({at}): the task log has new errors ({r.NewErrors}) and the NAS recorded no new version. Check the log.{cancel}"),
            _ => T(
                $"Zadanie „{r.TaskName}” przestało działać ({at}), ale wynik kopii jest niepotwierdzony: {HbRunReason(r)}. Sprawdź wersje i dziennik zadania.{cancel}",
                $"Task \"{r.TaskName}\" stopped running ({at}), but the result of the backup is not confirmed: {HbRunReason(r)}. Check the versions and the task log.{cancel}"),
        };
    }

    private static string HbRunReason(HyperBackupRunResult r) => r.Reason switch
    {
        HyperBackupRunReason.VersionOtherStatus => T($"wersja {r.VersionId} ma nierozpoznany stan „{r.VersionStatus}”",
            $"version {r.VersionId} has the unrecognised status \"{r.VersionStatus}\""),
        HyperBackupRunReason.VersionStillInProgress => T($"NAS nadal pokazuje wersję {r.VersionId} jako trwającą", $"the NAS still shows version {r.VersionId} as in progress"),
        HyperBackupRunReason.AmbiguousVersions => T("do tego przebiegu może należeć więcej niż jedna nowa wersja", "more than one new version could belong to this run"),
        HyperBackupRunReason.EvidenceUnreadable => T("nie udało się odczytać wersji ani dziennika po przebiegu", "the versions or the task log could not be read after the run"),
        HyperBackupRunReason.BaselineUnavailable => T("nie odczytano wersji i dziennika przed przebiegiem, więc nie można przypisać mu wersji",
            "the versions and the log were not read before the run, so no version can be attributed to it"),
        HyperBackupRunReason.TaskGone => T("zadanie zniknęło z listy", "the task is no longer listed"),
        _ => T("NAS nie zapisał nowej wersji ani nowych błędów w dzienniku", "the NAS recorded neither a new version nor new errors in the log"),
    };

    // ---- versions
    public static string HbVersionsTitle(string name) => T($"Wersje: {name}", $"Versions: {name}");
    public static string HbVersionsLoading => T("Wczytywanie wersji…", "Loading versions…");
    public static string HbTabsName => T("Sekcje", "Sections");
    public static string HbTabVersions => T("Wersje", "Versions");
    public static string HbTabDestination => T("Miejsce docelowe", "Destination");
    public static string HbVersionListLabel => T("&Wersje kopii zapasowej:", "Backup &versions:");
    public static string HbVersionListName => NameOf(HbVersionListLabel);
    public static string HbColCompleted => T("Zakończona", "Completed");
    public static string HbColDuration => T("Czas trwania", "Duration");
    public static string HbColLock => T("Blokada", "Lock");
    public static string HbBrowse => T("&Przeglądaj i przywróć…", "&Browse and restore…");
    public static string HbBrowseName => NameOf(HbBrowse);
    public static string HbDestinationLabel => T("&Miejsce docelowe i ostatnia kopia:", "&Destination and latest backup:");
    public static string HbDestinationName => NameOf(HbDestinationLabel);
    public static string HbNoVersions => T("Brak wersji. Zadanie nie utworzyło jeszcze żadnej.", "No versions. This task has not produced any yet.");
    public static string HbVersionsSummary(int n) => T($"Wersje: {n}.", $"Versions: {n}.");
    public static string HbVersionStatus(string raw) => raw switch
    {
        "success" => T("Udana", "Successful"),
        "cancel" => T("Anulowana", "Cancelled"),
        "backup" => T("W toku", "In progress"),
        _ => raw,
    };

    public static string HbLock(bool locked) => locked ? T("Zablokowana", "Locked") : T("Odblokowana", "Unlocked");

    public static string HbDestinationText(HyperBackupTask task, HyperBackupTarget target, HyperBackupStatistics? stats)
    {
        var lines = new List<string>
        {
            T("Miejsce docelowe", "Destination") + ": " + HbDestination(task),
        };
        if (!string.IsNullOrWhiteSpace(target.HostName))
        {
            lines.Add(T("Serwer", "Server") + ": " + target.HostName);
        }

        if (!string.IsNullOrWhiteSpace(target.FormatType))
        {
            lines.Add(T("Format", "Format") + ": " + target.FormatType);
        }

        lines.Add(T("Szyfrowanie", "Encryption") + ": " + HbEncryption(target.IsEncrypted));
        lines.Add(T("Kompresja", "Compression") + ": " + (target.IsCompressed ? T("Włączona", "Enabled") : T("Wyłączona", "Disabled")));
        lines.Add(T("Wiele wersji", "Multiple versions") + ": " + (target.SupportsMultipleVersions ? ApYes : ApNo));
        lines.Add(T("Ostatnie sprawdzenie integralności", "Last integrity check") + ": " + Formatters.Date(target.LastIntegrityCheck?.LocalDateTime));
        lines.Add(string.Empty);
        if (!target.SupportsStatistics)
        {
            lines.Add(T("To miejsce docelowe nie udostępnia statystyk.", "This destination does not report statistics."));
        }
        else if (stats?.LatestRun is { } run)
        {
            lines.Add(T("Ostatnia kopia", "Latest backup"));
            lines.Add(T("Zakończona", "Completed") + ": " + Formatters.Date(run.EndTime?.LocalDateTime));
            lines.Add(T("Nowe pliki", "New files") + ": " + Formatters.Number(run.NewFiles));
            lines.Add(T("Zmienione pliki", "Modified files") + ": " + Formatters.Number(run.ModifiedFiles));
            lines.Add(T("Usunięte pliki", "Deleted files") + ": " + Formatters.Number(run.DeletedFiles));
            lines.Add(T("Rozmiar w źródle", "Size at source") + ": " + Formatters.DecimalBytesExact(run.SourceSize));
            lines.Add(T("Rozmiar w miejscu docelowym", "Size at destination") + ": " + Formatters.DecimalBytesExact(run.TargetSize));
        }

        return string.Join("\r\n", lines);
    }

    // ---- log
    public static string HbLogTitle(string name) => T($"Dziennik: {name}", $"Log: {name}");
    public static string HbLogLoading => T("Wczytywanie dziennika…", "Loading the log…");
    public static string HbLogListLabel => T("&Zdarzenia zadania:", "Task &events:");
    public static string HbLogListName => NameOf(HbLogListLabel);
    public static string HbColTime => T("Czas", "Time");
    public static string HbColLevel => T("Poziom", "Level");
    public static string HbColEvent => T("Zdarzenie", "Event");
    public static string HbColUser => T("Użytkownik", "User");
    public static string HbNoLog => T("Dziennik jest pusty.", "The log is empty.");
    public static string HbLogSummary(long total, long errors, long warnings) =>
        T($"Wpisy: {total}, błędy: {errors}, ostrzeżenia: {warnings}.", $"Entries: {total}, errors: {errors}, warnings: {warnings}.");
    public static string HbLogLevel(string raw) => raw.ToLowerInvariant() switch
    {
        "info" => T("Informacja", "Information"),
        "warn" or "warning" => T("Ostrzeżenie", "Warning"),
        "err" or "error" => T("Błąd", "Error"),
        _ => raw,
    };

    // ---- restore browser
    public static string HbRestoreTitle(string task, DateTimeOffset? completed) => completed is { } c
        ? T($"{task} — kopia z {Formatters.DateShort(c.LocalDateTime)}", $"{task} — backup of {Formatters.DateShort(c.LocalDateTime)}")
        : task;
    public static string HbRestoreLoading => T("Odczytywanie kopii zapasowej…", "Reading the backup…");
    public static string HbLocationLabel => T("&Położenie w kopii zapasowej:", "&Location in the backup:");
    public static string HbLocationName => NameOf(HbLocationLabel);
    public static string HbEntriesLabel => T("&Zawartość kopii zapasowej:", "Backup &contents:");
    public static string HbEntriesName => NameOf(HbEntriesLabel);
    public static string HbEntriesDescription => T("Enter otwiera folder lub pobiera plik, Backspace przechodzi wyżej.",
        "Enter opens a folder or downloads a file, Backspace goes up.");
    public static string HbColKind => T("Rodzaj", "Kind");
    public static string HbColSize => T("Rozmiar", "Size");
    public static string HbColModified => T("Data modyfikacji", "Date modified");
    public static string HbKindFolder => T("Folder", "Folder");
    public static string HbKindFile => T("Plik", "File");
    public static string HbRoot => T("Początek kopii zapasowej", "Root of the backup");
    public static string HbSortAscending => T(" (rosnąco)", " (ascending)");
    public static string HbSortDescending => T(" (malejąco)", " (descending)");
    public static string HbCondition(HyperBackupEntry e) => e.IsDamaged
        ? T("Uszkodzony", "Damaged")
        : e.WarnsAgainstRestore ? T("Niebezpieczny do przywrócenia w miejscu", "Unsafe to put back in place") : string.Empty;
    public static string HbOpen => T("&Otwórz", "&Open");
    public static string HbOpenName => Plain(HbOpen);
    public static string HbUp => T("Folder &nadrzędny", "&Enclosing folder");
    public static string HbUpName => Plain(HbUp);
    public static string HbTop => T("&Początek kopii", "Back to the &top");
    public static string HbTopName => Plain(HbTop);
    public static string HbRestoreTo => T("Przywróć &do…", "&Restore to…");
    public static string HbRestoreToName => NameOf(HbRestoreTo);
    public static string HbRestoreToDescription => T("Kopiuje zaznaczony element do wybranego folderu; oryginały zostają.", "Copies the selected item to a folder you choose; the originals stay.");
    public static string HbRestoreInPlace => T("Przywróć w &oryginalnym miejscu…", "Restore to &original location…");
    public static string HbRestoreInPlaceName => NameOf(HbRestoreInPlace);
    public static string HbRestoreInPlaceDescription => T("Zastępuje oryginał wersją z kopii zapasowej.", "Replaces the original with the backed-up version.");
    public static string HbDownload => T("Pobierz &plik…", "&Download file…");
    public static string HbDownloadName => NameOf(HbDownload);
    public static string HbDownloadDescription => T("Na ten komputer; nie dotyczy folderów i uszkodzonych plików.", "To this PC; not for folders or damaged files.");
    public static string HbEmptyFolder => T("Folder był pusty w chwili tworzenia kopii.", "The folder was empty when the backup was taken.");
    public static string HbBrowseSummary(int folders, int files, string where) =>
        T($"Foldery: {folders}, pliki: {files}. Położenie: {where}.", $"Folders: {folders}, files: {files}. Location: {where}.");
    public static string HbNoDestination => T("Żaden folder udostępniony nie może przyjąć kopii.", "No shared folder can receive the copy.");
    public static string HbNotInShare(string path) => T($"Ścieżka {path} nie leży w folderze udostępnionym, do którego można przywracać.", $"{path} is not inside a shared folder you can restore to.");
    public static string HbOptionsTitle => T("Przywróć do", "Restore to");
    public static string HbOptionsStatement(string items, string where) => T($"{items} zostanie przywrócone do {where}.", $"{items} will be restored to {where}.");
    public static string HbItems(IReadOnlyList<HyperBackupEntry> e) => e.Count == 1 ? e[0].Name : T($"Elementy ({e.Count})", $"{e.Count} items");
    public static string HbOverwriteLabel => T("&Zastąp istniejące elementy", "&Replace existing items");
    public static string HbOverwriteName => Plain(HbOverwriteLabel);
    public static string HbOptionsNoteLabel => T("&Skutki:", "&Consequence:");
    public static string HbOptionsNoteName => NameOf(HbOptionsNoteLabel);
    public static string HbOptionsNote(string where) => T(
        $"Bez zastępowania: jeśli „{where}” ma elementy o tych samych nazwach, nic nie zostanie przywrócone. Z zastępowaniem: ich zawartość przepadnie bezpowrotnie.",
        $"Without replacing: if \"{where}\" already holds items of the same name, nothing is restored. With replacing: their current contents are lost for good.");
    public static string HbRestoreButton => T("&Przywróć", "&Restore");
    public static string HbRestoreButtonName => Plain(HbRestoreButton);
    public static string HbRestored(IReadOnlyList<HyperBackupEntry> e, string where) => e.Count == 1
        ? T($"Przywrócono {e[0].Name} do {where}.", $"{e[0].Name} restored to {where}.")
        : T($"Przywrócono elementy ({e.Count}) do {where}.", $"{e.Count} items restored to {where}.");
    public static string HbRestoreExists(string where) => T(
        $"Nic nie przywrócono: „{where}” zawiera już te elementy, a zastępowanie było wyłączone.",
        $"Nothing was restored: \"{where}\" already holds these items and replacing was off.");
    public static string HbRestoreFailed(string where, string reason) => T($"Nie udało się przywrócić do {where}: {reason}", $"Could not restore to {where}: {reason}");
    public static string HbInPlaceTitle => T("Przywrócić w oryginalne miejsce?", "Restore to the original location?");
    public static string HbInPlaceAction(IReadOnlyList<HyperBackupEntry> e) => T($"&Zastąp: {HbItems(e)}", $"&Replace {HbItems(e)}");
    public static string HbInPlaceMessage(IReadOnlyList<HyperBackupEntry> e, string node) => T(
        $"{HbItems(e)} zostanie przywrócone w {(node.Length == 0 ? "folderach udostępnionych, z których wykonano kopię" : "/" + node)} i zastąpi to, co jest tam teraz. Obecnej zawartości nie będzie można odzyskać.",
        $"{HbItems(e)} will be restored to {(node.Length == 0 ? "the shared folders they were backed up from" : "/" + node)} and replace what is there now. The current contents cannot be recovered.");
    public static string HbRestoringInPlace(string items) => T($"Przywracanie w oryginalnym miejscu: {items}", $"Restoring {items} to its original location");
    public static string HbRestoredInPlace(IReadOnlyList<HyperBackupEntry> e) => e.Count == 1
        ? T($"Przywrócono w oryginalnym miejscu: {e[0].Name}.", $"{e[0].Name} restored to its original location.")
        : T($"Przywrócono w oryginalnym miejscu elementy: {e.Count}.", $"Items restored to their original location: {e.Count}.");
    public static string HbInPlaceFailed(string reason) => T($"Nie udało się przywrócić w oryginalnym miejscu: {reason}", $"Could not restore to the original location: {reason}");
    public static string HbSaveTitle => T("Zapisz plik z kopii zapasowej", "Save the file from the backup");
    public static string HbDownloadTitle(string name) => T($"Pobieranie: {name}", $"Downloading: {name}");
    public static string HbDownloading(string name) => T($"Pobieranie: {name}", $"Downloading {name}");
    public static string HbDownloaded(string name) => T($"Pobrano: {name}.", $"{name} downloaded.");
    public static string HbDownloadFailed(string name, string reason) => T($"Nie udało się pobrać {name}: {reason}", $"Could not download {name}: {reason}");
    public static string HbDownloadCancelled(string name) => T($"Anulowano pobieranie: {name}. Istniejący plik został zachowany.", $"Download cancelled: {name}. Any existing file was kept.");
    public static string HbRestoreBusy => T("Przywracanie…", "Restoring…");
    public static string HbNoSelection => T("Zaznacz jeden element.", "Select one item.");
}
