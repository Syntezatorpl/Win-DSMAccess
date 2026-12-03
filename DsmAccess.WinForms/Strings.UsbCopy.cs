using DsmAccess.Core.Networking;
using DsmAccess.Core.UsbCopy;

namespace DsmAccess.WinForms;

/// <summary>Strings of USB Copy.</summary>
internal static partial class Strings
{
    public static string UsTitle => "USB Copy";
    public static string UsLoading => T("Wczytywanie zadań USB Copy…", "Loading USB Copy tasks…");
    public static string UsSearchName => T("Szukaj", "Search");
    public static string UsSearchWhat => T("nazwa, źródło, miejsce docelowe, stan", "name, source, destination, state");
    public static string UsListLabel => T("&Zadania USB Copy:", "&USB Copy tasks:");
    public static string UsListName => NameOf(UsListLabel);
    public static string UsListDescription => T("Enter otwiera ustawienia zadania.", "Enter opens the task settings.");
    public static string UsColName => T("Nazwa", "Name");
    public static string UsColKind => T("Rodzaj", "Kind");
    public static string UsColState => T("Stan", "State");
    public static string UsColSource => T("Źródło", "Source");
    public static string UsColDestination => T("Miejsce docelowe", "Destination");
    public static string UsColStrategy => T("Strategia", "Strategy");
    public static string UsColLastRun => T("Ostatnie uruchomienie", "Last run");
    public static string UsCreate => T("Utwórz za&danie…", "Create tas&k…");
    public static string UsCreateName => NameOf(UsCreate);
    public static string UsRun => T("U&ruchom", "Ru&n");
    public static string UsRunName => Plain(UsRun);
    public static string UsStop => T("Zatrzymaj &kopiowanie", "Stop c&opy");
    public static string UsStopName => Plain(UsStop);
    public static string UsSettings => T("&Ustawienia zadania…", "Task s&ettings…");
    public static string UsSettingsName => NameOf(UsSettings);
    public static string UsTrigger => T("W&yzwalacz…", "&Trigger…");
    public static string UsTriggerName => NameOf(UsTrigger);
    public static string UsFilter => T("&Filtr plików…", "File &filter…");
    public static string UsFilterName => NameOf(UsFilter);
    public static string UsEditBlocked => T("Zatrzymaj kopiowanie przed edycją zadania.", "Stop the copy before editing this task.");
    public static string UsEnable => T("&Włącz zadanie", "&Enable task");
    public static string UsEnableName => Plain(UsEnable);
    public static string UsDisable => T("Wy&łącz zadanie", "&Disable task");
    public static string UsDisableName => Plain(UsDisable);
    public static string UsDelete => T("U&suń zadanie…", "Dele&te task…");
    public static string UsDeleteName => NameOf(UsDelete);
    public static string UsLogButton => T("&Dziennik…", "&Log…");
    public static string UsLogButtonName => NameOf(UsLogButton);
    public static string UsGlobal => T("Ustawienia &globalne…", "&Global settings…");
    public static string UsGlobalName => NameOf(UsGlobal);
    public static string UsSummary(int total, int active) => T($"Zadania USB Copy: {total}, aktywne: {active}.", $"USB Copy tasks: {total}, active: {active}.");
    public static string UsNoTasks => T("Brak zadań USB Copy. Utwórz zadanie, aby importować lub eksportować pliki.",
        "No USB Copy tasks. Create a task to import or export files.");

    public static string UsType(string raw) => raw switch
    {
        "import_general" => T("Import danych z urządzenia USB", "Import data from a USB device"),
        "export_general" => T("Eksport danych na urządzenie USB", "Export data to a USB device"),
        "import_photo" => T("Import zdjęć i filmów", "Import photos and videos"),
        _ => raw,
    };

    public static string UsStrategy(string raw) => raw switch
    {
        "versioning" => T("Wiele wersji", "Multi-versioned"),
        "mirror" => T("Lustro", "Mirror"),
        "incremental" => T("Kopia przyrostowa", "Incremental copy"),
        _ => raw,
    };

    public static string UsConflict(string raw) => raw switch
    {
        "rename" => T("Zmień nazwę nowego pliku", "Rename the new file"),
        "overwrite" => T("Zastąp istniejący plik", "Overwrite the existing file"),
        _ => raw,
    };

    public static string UsRotation(string raw) => raw switch
    {
        "oldest_version" => T("Usuwaj najstarsze wersje", "Delete the oldest versions"),
        "smart_recycle" => T("Inteligentny recykling", "Smart Recycle"),
        _ => raw,
    };

    public static string UsStatus(string raw) => raw switch
    {
        "initial" => T("Nigdy nie uruchomione", "Never run"),
        "successful" => T("Ukończone", "Completed"),
        "failed" => T("Niepowodzenie", "Failed"),
        "waiting" => T("Oczekuje", "Waiting"),
        "copying" => T("Kopiowanie", "Copying"),
        "disabled" => T("Wyłączone", "Disabled"),
        "unmounted" => T("Urządzenie odłączone", "Device disconnected"),
        "shareUnavailable" => T("Folder niedostępny", "Folder unavailable"),
        "shareDeleted" => T("Folder usunięty", "Folder deleted"),
        "canceling" => T("Anulowanie", "Cancelling"),
        "na" => T("niedostępne", "not available"),
        _ => raw,
    };

    public static string UsErrorCode(int code) => code switch
    {
        401 => T("USB Copy zgłosiło błąd wewnętrzny.", "USB Copy reported an internal error."),
        402 => T("Ustawienie wysłane do USB Copy jest nieprawidłowe.", "A setting sent to USB Copy is invalid."),
        403 => T("To urządzenie USB jest już używane przez inne zadanie.", "This USB device is already used by another task."),
        404 => T("Repozytorium USB Copy nie jest skonfigurowane.", "The USB Copy repository is not configured."),
        405 => T("USB Copy jest inicjowane.", "USB Copy is initializing."),
        406 => T("USB Copy jest aktualizowane.", "USB Copy is being upgraded."),
        407 => T("Repozytorium USB Copy jest przenoszone.", "The USB Copy repository is being moved."),
        408 => T("Wolumen wybrany dla USB Copy jest nieprawidłowy.", "The volume selected for USB Copy is invalid."),
        409 => T("Na wolumenie brakuje miejsca.", "The volume does not have enough space."),
        410 => T("Miejsce docelowe jest już używane przez inne zadanie.", "The destination is already used by another task."),
        411 => T("USB Copy nie rozpoznaje tego urządzenia.", "USB Copy does not recognize this device."),
        413 => T("Folder docelowy nie istnieje.", "The destination folder does not exist."),
        414 => T("Wybrana ścieżka jest nieprawidłowa.", "The selected path is invalid."),
        415 => T("Nie udało się zaktualizować USB Copy.", "The USB Copy upgrade failed."),
        416 => T("Folder udostępniony nie istnieje.", "The shared folder does not exist."),
        417 => T("Folder udostępniony nie jest zamontowany.", "The shared folder is not mounted."),
        418 => T("Folder udostępniony jest niedostępny.", "The shared folder is unavailable."),
        419 => T("Folder źródłowy nie istnieje.", "The source folder does not exist."),
        420 => T("Wolumen jest zablokowany.", "The volume is locked."),
        _ => string.Empty,
    };

    /// <summary>USB Copy error codes become readable messages; anything else uses the generic text.</summary>
    public static string UsError(Exception ex) => ex is DsmException { Kind: DsmErrorKind.ApiError, Code: { } code } && UsErrorCode(code) is { Length: > 0 } text ? text : FileStationForm.ErrorText(ex);

    /// <summary>"Could not {action}: {reason}"; the actions below are written to follow "Nie udało się" / "Could not".</summary>
    public static string UsFailedWhile(string action, string reason) => T($"Nie udało się {action}: {reason}", $"Could not {action}: {reason}");
    public static string UsActionRun => T("uruchomić zadania", "run the task");
    public static string UsActionCancel => T("zatrzymać zadania", "stop the task");
    public static string UsActionEnable => T("włączyć zadania", "enable the task");
    public static string UsActionDisable => T("wyłączyć zadania", "disable the task");
    public static string UsActionDelete => T("usunąć zadania", "delete the task");
    public static string UsActionSave => T("zapisać ustawień zadania", "save the task settings");
    public static string UsActionCreate => T("utworzyć zadania", "create the task");
    public static string UsActionTrigger => T("zapisać wyzwalacza", "save the trigger");
    public static string UsActionFilter => T("zapisać filtra", "save the filter");
    public static string UsActionLoad => T("wczytać zadania", "load the task");
    public static string UsStarted(string n) => T($"Uruchomiono zadanie: {n}.", $"Task started: {n}.");
    public static string UsCancelRequested(string n) => T($"Zażądano zatrzymania: {n}.", $"Stop requested: {n}.");
    public static string UsEnabled(string n) => T($"Włączono zadanie: {n}.", $"Task enabled: {n}.");
    public static string UsDisabled(string n) => T($"Wyłączono zadanie: {n}.", $"Task disabled: {n}.");
    public static string UsDeleted(string n) => T($"Usunięto zadanie: {n}.", $"Task deleted: {n}.");
    public static string UsCreated(string n) => T($"Utworzono zadanie USB Copy: {n}.", $"USB Copy task created: {n}.");
    public static string UsUpdated(string n) => T($"Zaktualizowano zadanie USB Copy: {n}.", $"USB Copy task updated: {n}.");
    public static string UsTriggerUpdated(string n) => T($"Zaktualizowano wyzwalacz: {n}.", $"Trigger updated for {n}.");
    public static string UsFilterUpdated(string n) => T($"Zaktualizowano filtr: {n}.", $"Filter updated for {n}.");
    public static string UsSavedAndEnabled(string n) => T($"Zapisano i włączono zadanie: {n}.", $"Task saved and enabled: {n}.");
    public static string UsSavedNotEnabled(string reason) => T($"Zapisano folder, ale nie udało się włączyć zadania: {reason}", $"The folder was saved, but the task could not be enabled: {reason}");

    public static string UsRunTitle => T("Uruchomić to zadanie USB Copy?", "Run this USB Copy task?");
    public static string UsRunAction => T("&Uruchom zadanie", "&Run task");
    public static string UsRunMirrorMessage(string n) => T($"Zadanie „{n}” usunie z miejsca docelowego pliki, których nie ma już w źródle.", $"The task \"{n}\" will delete files from the destination that are no longer at the source.");
    public static string UsRunMoveMessage(string n) => T($"Zadanie „{n}” usunie pliki źródłowe po ich skopiowaniu.", $"The task \"{n}\" will delete the source files after copying them.");

    // A copy mode or a delete-source setting the program cannot read is not taken for a safe one.
    public static string UsRunUnknownMessage(string n) => T(
        $"Nie rozpoznano trybu kopiowania lub ustawienia usuwania źródła zadania „{n}”; nie wiadomo, czy usunie ono pliki. Najpierw sprawdź ustawienia w DSM.",
        $"The copy mode or delete-source setting of the task \"{n}\" is not recognised; it is unknown whether it deletes files. Check its settings in DSM first.");

    // The settings editor writes every field back, so a value it cannot represent would be replaced by a default.
    public static string UsEditUnsupported(string n, string field) => T(
        $"Zadanie „{n}” ma nierozpoznane ustawienie „{field}”. Zapis stąd by je zmienił, więc edytor się nie otworzy. Zmień ustawienia w DSM, w USB Copy.",
        $"The task \"{n}\" has an unrecognised setting \"{field}\". Saving from here would change it, so the editor stays closed. Change it in DSM, in USB Copy.");
    public static string UsDeleteTitle => T("Usunąć zadanie USB Copy?", "Delete USB Copy task?");
    public static string UsDeleteAction => T("&Usuń zadanie", "&Delete task");
    public static string UsDeleteMessage(string n) => T(
        $"Zadanie „{n}” zostanie trwale usunięte z USB Copy razem z konfiguracją i historią. Tego nie można cofnąć.",
        $"The task \"{n}\" will be permanently removed from USB Copy with its configuration and history. This cannot be undone.");

    // ---- task editor
    public static string UsEditorCreateTitle => T("Utwórz zadanie USB Copy", "Create USB Copy task");
    public static string UsEditorEditTitle => T("Edytuj zadanie USB Copy", "Edit USB Copy task");
    public static string UsDirectionLabel => T("&Kierunek:", "&Direction:");
    public static string UsDirectionName => NameOf(UsDirectionLabel);
    public static string UsNameLabel => T("&Nazwa zadania:", "Task &name:");
    public static string UsNameName => NameOf(UsNameLabel);
    public static string UsSourceLabel => T("Folder ź&ródłowy:", "S&ource folder:");
    public static string UsSourceName => NameOf(UsSourceLabel);
    public static string UsChooseSource => T("Wybierz folder ź&ródłowy…", "Choose sou&rce folder…");
    public static string UsChooseSourceName => NameOf(UsChooseSource);
    public static string UsDestinationLabel => T("Folder &docelowy:", "Destination &folder:");
    public static string UsDestinationName => NameOf(UsDestinationLabel);
    public static string UsChooseDestination => T("Wybierz folder doce&lowy…", "Choose &destination folder…");
    public static string UsChooseDestinationName => NameOf(UsChooseDestination);
    public static string UsModeLabel => T("&Tryb kopiowania:", "Copy &mode:");
    public static string UsModeName => NameOf(UsModeLabel);
    public static string UsRotationCheck => T("Włącz &rotację wersji", "Enable version &rotation");
    public static string UsRotationName => Plain(UsRotationCheck);
    public static string UsRotationPolicyLabel => T("&Zasada rotacji:", "Rotation &policy:");
    public static string UsRotationPolicyName => NameOf(UsRotationPolicyLabel);
    public static string UsMaxVersionsLabel => T("&Maksymalna liczba wersji:", "Ma&ximum versions:");
    public static string UsMaxVersionsName => NameOf(UsMaxVersionsLabel);
    public static string UsRemoveSourceCheck => T("&Usuń pliki źródłowe po skopiowaniu", "Delete &source files after copying");
    public static string UsRemoveSourceName => Plain(UsRemoveSourceCheck);
    public static string UsFlatCheck => T("Nie &zachowuj struktury folderów", "Do not preserve folder &structure");
    public static string UsFlatName => Plain(UsFlatCheck);
    public static string UsOrganizationLabel => T("&Organizacja:", "&Organization:");
    public static string UsOrganizationName => NameOf(UsOrganizationLabel);
    public static string UsOrgFolders => T("Twórz foldery według daty", "Create folders by date");
    public static string UsOrgRename => T("Zmieniaj nazwy zdjęć i filmów według daty", "Rename photos and videos by date");
    public static string UsOrgBoth => T("Twórz foldery i zmieniaj nazwy zdjęć i filmów według daty", "Create folders and rename photos and videos by date");
    public static string UsConflictLabel => T("Gdy wystąpi &konflikt:", "If a &conflict occurs:");
    public static string UsConflictName => NameOf(UsConflictLabel);
    public static string UsEditTrigger => T("Wyzwalacz i &harmonogram…", "Trigger and &schedule…");
    public static string UsEditFilterButton => T("Filtr &plików…", "File &filter…");
    public static string UsEditorNoShares => T("Nie zamontowano żadnego folderu USB ani karty SD. Zadanie zwykle wymaga podłączonego urządzenia.",
        "No USB or SD card folder is mounted. A task normally requires a connected device.");
    public static string UsEditorDeviceMissing => T("Urządzenie tego zadania nie jest podłączone, więc folderu docelowego nie można zmienić.",
        "The device of this task is not connected, so the destination folder cannot be changed.");
    public static string UsSaveAndEnable => T("Zapisz i &włącz", "Save and &enable");
    public static string UsSaveAndEnableHint => T("Wybierz folder na urządzeniu USB; zadanie zostanie zapisane i włączone.", "Choose a folder on the USB device; the task is saved and enabled.");
    public static string UsNeedName => T("Wpisz nazwę zadania liczącą od 1 do 64 znaków.", "Enter a task name between 1 and 64 characters.");
    public static string UsNeedFolders => T("Wybierz folder źródłowy i folder docelowy.", "Choose a source folder and a destination folder.");
    public static string UsNoWeekday => T("Wybierz co najmniej jeden dzień uruchamiania.", "Select at least one run day.");
    public static string UsBadDate => T("Podaj poprawną datę odniesienia w formacie RRRR/MM/DD.", "Enter a valid reference date in the format YYYY/MM/DD.");
    public static string UsBadVersions => T("Maksymalna liczba wersji: od 1 do 65 535.", "Maximum versions: 1 to 65,535.");
    public static string UsFolderOutsideShares => T("Folder nie leży w folderze udostępnionym dozwolonym dla tego kierunku.", "The folder is not in a shared folder allowed for this direction.");
    public static string UsMirrorTitle => T("Utworzyć kopię lustrzaną?", "Create a mirror copy?");
    public static string UsMirrorAction => T("&Utwórz zadanie lustrzane", "&Create mirror task");
    public static string UsMirrorMessage => T("USB Copy będzie usuwać z miejsca docelowego pliki, których nie ma już w źródle. Sprawdź dokładnie folder docelowy.",
        "USB Copy will delete files from the destination that are no longer at the source. Check the destination folder carefully.");
    public static string UsLoadingTask => T("Wczytywanie zadania USB Copy…", "Loading USB Copy task…");

    // ---- trigger
    public static string UsTriggerTitle(string n) => T($"Wyzwalacz: {n}", $"Trigger for {n}");
    public static string UsRunOnPlugLabel => T("Uruchom zadanie po podłączeniu urządzenia", "Run task when the device is connected");
    public static string UsRunOnPlugName => Plain(UsRunOnPlugLabel);
    public static string UsEjectLabel => T("Wysuń urządzenie po zakończeniu zadania", "Eject device when the task finishes");
    public static string UsEjectName => Plain(UsEjectLabel);
    public static string UsScheduleLabel => T("Włącz harmonogram", "Enable schedule");
    public static string UsScheduleName => Plain(UsScheduleLabel);
    public static string UsDaysLabel => T("&Dni uruchamiania:", "Run &days:");
    public static string UsDaysName => NameOf(UsDaysLabel);
    public static string UsDateLabel => T("Data &odniesienia (RRRR/MM/DD):", "Reference &date (YYYY/MM/DD):");
    public static string UsDateName => NameOf(UsDateLabel);
    public static string UsHourLabel => T("Godzina &startu (0–23):", "Start &hour (0–23):");
    public static string UsHourName => NameOf(UsHourLabel);
    public static string UsMinuteLabel => T("Minuta s&tartu (0–59):", "Start &minute (0–59):");
    public static string UsMinuteName => NameOf(UsMinuteLabel);
    public static string UsRepeatDaysLabel => T("Odstęp powtórzeń w &dniach (0–365):", "Repeat interval in &days (0–365):");
    public static string UsRepeatDaysName => NameOf(UsRepeatDaysLabel);
    public static string UsRepeatHoursLabel => T("Odstęp powtórzeń w &godzinach (0–23):", "Repeat interval in &hours (0–23):");
    public static string UsRepeatHoursName => NameOf(UsRepeatHoursLabel);
    public static string UsLastHourLabel => T("Godzina &ostatniego uruchomienia (0–23):", "&Last run hour (0–23):");
    public static string UsLastHourName => NameOf(UsLastHourLabel);
    public static string[] UsWeekdays => T("Niedziela|Poniedziałek|Wtorek|Środa|Czwartek|Piątek|Sobota", "Sunday|Monday|Tuesday|Wednesday|Thursday|Friday|Saturday").Split('|');

    // ---- filter
    public static string UsFilterTitle(string n) => T($"Filtr plików: {n}", $"File filter for {n}");
    public static string UsOtherFiles => T("Uwzględnij &inne typy plików", "Include &other file types");
    public static string UsOtherFilesName => Plain(UsOtherFiles);
    public static string UsOtherFilesHint => T("Typy spoza kategorii poniżej.", "Types outside the categories below.");
    public static string UsCategoryLabel(string id) => id switch
    {
        "audio" => T("&Audio:", "&Audio:"),
        "video" => T("&Wideo:", "&Video:"),
        "image" => T("O&braz:", "&Image:"),
        _ => T("&Dokument:", "&Document:"),
    };

    public static string UsCategoryName(string id) => id switch
    {
        "audio" => T("Rozszerzenia audio", "Audio extensions"),
        "video" => T("Rozszerzenia wideo", "Video extensions"),
        "image" => T("Rozszerzenia obrazów", "Image extensions"),
        _ => T("Rozszerzenia dokumentów", "Document extensions"),
    };

    public static string UsCategoryAll(string id) => id switch
    {
        "audio" => T("Zaznacz wszystko w kategorii Audio", "Include everything in Audio"),
        "video" => T("Zaznacz wszystko w kategorii Wideo", "Include everything in Video"),
        "image" => T("Zaznacz wszystko w kategorii Obraz", "Include everything in Image"),
        _ => T("Zaznacz wszystko w kategorii Dokument", "Include everything in Document"),
    };

    public static string UsCustomLabel => T("Reguły &niestandardowe:", "&Custom rules:");
    public static string UsCustomName => NameOf(UsCustomLabel);
    public static string UsCustomHint => T("Wpisz *.rozszerzenie dla rozszerzenia lub dokładną nazwę pliku.", "Enter *.extension for an extension, or an exact file name.");
    public static string UsRuleLabel => T("Nowa &reguła (*.rozszerzenie lub nazwa pliku):", "New &rule (*.extension or file name):");
    public static string UsRuleName => NameOf(UsRuleLabel);
    public static string UsRuleAdd => T("D&odaj regułę", "Add r&ule");
    public static string UsRuleAddName => Plain(UsRuleAdd);
    public static string UsRuleRemove => T("Usuń r&egułę", "Remo&ve rule");
    public static string UsRuleRemoveName => Plain(UsRuleRemove);
    public static string UsRuleListLabel => T("&Dodane reguły:", "Added &rules:");
    public static string UsRuleListName => NameOf(UsRuleListLabel);
    public static string UsRuleColumn => T("Reguła", "Rule");
    public static string UsRuleProblem(string code) => code switch
    {
        "character" => T("Ta reguła zawiera niedozwolony znak.", "This rule contains a disallowed character."),
        "extension" => T("Wpisz rozszerzenie po *.", "Enter an extension after *."),
        _ => T("Użyj *.rozszerzenie, aby filtrować rozszerzenie.", "Use *.extension to filter an extension."),
    };

    // ---- global settings
    public static string UsGlobalTitle => T("Ustawienia globalne USB Copy", "USB Copy global settings");
    public static string UsGlobalLoading => T("Wczytywanie ustawień USB Copy…", "Loading USB Copy settings…");
    public static string UsVolumeLabel => T("&Wolumen repozytorium:", "&Repository volume:");
    public static string UsVolumeName => NameOf(UsVolumeLabel);
    public static string UsVolumeHint => T("Zawiera bazę danych i wersje USB Copy.", "Holds the USB Copy database and versions.");
    public static string UsLogCountLabel => T("&Maksymalna liczba wpisów dziennika (5–100000):", "&Maximum log entries (5–100000):");
    public static string UsLogCountName => NameOf(UsLogCountLabel);
    public static string UsBeepLabel => T("&Sygnał dźwiękowy przy starcie i końcu zadań", "&Beep when tasks start and finish");
    public static string UsBeepName => Plain(UsBeepLabel);
    public static string UsLogCountRange => T("Liczba wpisów dziennika: od 5 do 100 000.", "Log entries: 5 to 100,000.");
    public static string UsMoveTitle => T("Przenieść repozytorium USB Copy?", "Move the USB Copy repository?");
    public static string UsMoveAction => T("&Przenieś i zapisz", "&Move and save");
    public static string UsMoveMessage(string from, string to) => T(
        $"Repozytorium USB Copy zostanie przeniesione z „{from}” do „{to}”. W tym czasie USB Copy może być niedostępne.",
        $"The USB Copy repository will be moved from \"{from}\" to \"{to}\". USB Copy may be unavailable during the move.");
    public static string UsGlobalSaved => T("Zapisano ustawienia globalne USB Copy.", "USB Copy global settings saved.");
    public static string UsVolumeText(string path) => UsbCopyGlobalSettings.VolumeNumber(path) is { } n ? T($"Wolumen {n}", $"Volume {n}") : path;

    // ---- log
    public static string UsLogTitle => T("Dziennik USB Copy", "USB Copy log");
    public static string UsLogLoading => T("Wczytywanie dziennika USB Copy…", "Loading USB Copy log…");
    public static string UsKeywordLabel => T("&Szukaj w dzienniku:", "&Search log:");
    public static string UsKeywordName => NameOf(UsKeywordLabel);
    public static string UsEventTypeLabel => T("&Typ zdarzeń:", "Event &type:");
    public static string UsEventTypeName => NameOf(UsEventTypeLabel);
    public static string UsLogTypeInfo => T("Informacje", "Information");
    public static string UsLogTypeErrors => T("Błędy", "Errors");
    public static string UsLogTypeWarnings => T("Ostrzeżenia", "Warnings");
    public static string UsLogTypeAll => T("Wszystkie zdarzenia", "All events");
    public static string UsRangeCheck => T("&Ogranicz do zakresu dat", "&Limit to a date range");
    public static string UsRangeName => Plain(UsRangeCheck);
    public static string UsFromLabel => T("&Od:", "&From:");
    public static string UsFromName => NameOf(UsFromLabel);
    public static string UsToLabel => T("&Do:", "&To:");
    public static string UsToName => NameOf(UsToLabel);
    public static string UsApplyFilter => T("&Zastosuj filtr", "&Apply filter");
    public static string UsApplyFilterName => Plain(UsApplyFilter);
    public static string UsLoadMore => T("Wczytaj &więcej wpisów", "Load &more entries");
    public static string UsLoadMoreName => Plain(UsLoadMore);
    public static string UsLogListLabel => T("&Zdarzenia:", "&Events:");
    public static string UsLogListName => NameOf(UsLogListLabel);
    public static string UsColDate => T("Data", "Date");
    public static string UsColTask => T("Zadanie", "Task");
    public static string UsColEvent => T("Zdarzenie", "Event");
    public static string UsColMessage => T("Komunikat", "Message");
    public static string UsNoLog => T("Brak wpisów pasujących do filtru.", "No entries match the filter.");
    public static string UsLogShown(int shown, int total) => T($"Wpisy: {shown} z {total}.", $"Entries: {shown} of {total}.");
    public static string UsLogLoaded(int n) => T($"Wczytane wpisy: {n}.", $"Entries loaded: {n}.");
    public static string UsBadRange => T("Data początkowa nie może być późniejsza niż końcowa.", "The start date cannot be after the end date.");
    public static string UsLogType(int type) => type switch
    {
        1 => UsLogTypeInfo,
        2 => UsLogTypeErrors,
        4 => UsLogTypeWarnings,
        7 => UsLogTypeAll,
        _ => type.ToString(),
    };

    public static string UsTaskCell(UsbCopyLogEntry e) => e.TaskId is { } id ? T($"Zadanie {id}", $"Task {id}") : Formatters.Dash;

    public static string UsEvent(UsbCopyLogEntry e)
    {
        var items = e.ParameterItems;
        var parameter = items.Count == 0
            ? T("brak szczegółów", "no details")
            : items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + T(" i ", " and ") + items[^1];
        return e.DescriptionId switch
        {
            0 => T($"Utworzono zadanie: {parameter}", $"Task created: {parameter}"),
            1 => T($"Usunięto zadanie: {parameter}", $"Task deleted: {parameter}"),
            2 => T($"Włączono zadanie: {parameter}", $"Task enabled: {parameter}"),
            3 => T($"Wyłączono zadanie: {parameter}", $"Task disabled: {parameter}"),
            10 => T($"Zmieniono nazwę zadania: {parameter}", $"Task name changed: {parameter}"),
            11 => T($"Zmieniono ustawienia zadania: {parameter}", $"Task settings changed: {parameter}"),
            100 => T($"Uruchomiono zadanie: {parameter}", $"Task started: {parameter}"),
            101 => T($"Ukończono zadanie: {parameter}", $"Task completed: {parameter}"),
            102 => T($"Anulowano zadanie: {parameter}", $"Task cancelled: {parameter}"),
            103 => T($"Zadanie nie powiodło się: {parameter}", $"Task failed: {parameter}"),
            104 => T($"Rotacja wersji: {parameter}", $"Version rotation: {parameter}"),
            105 => T($"Zadanie ukończone z błędami: {parameter}", $"Task completed with errors: {parameter}"),
            1000 => T($"Błąd pliku: {parameter}", $"File error: {parameter}"),
            var other => T($"Zdarzenie USB Copy {other}: {parameter}", $"USB Copy event {other}: {parameter}"),
        };
    }

    public static string UsMessageCell(UsbCopyLogEntry e)
    {
        if (!e.HasError)
        {
            return Formatters.Dash;
        }

        return e.ErrorCode is not { } code
            ? e.Error!
            : code switch
            {
                -1 => T("anulowanie", "cancellation"),
                -4 => T("nieprawidłowy parametr", "invalid parameter"),
                -9 => T("odmowa dostępu", "permission denied"),
                -10 => T("błąd pliku", "file error"),
                -11 => T("plik zbyt duży", "file too large"),
                -12 => T("nieobsługiwana nazwa pliku", "unsupported file name"),
                -13 => T("folder odmontowany", "folder unmounted"),
                -14 => T("nie można wznowić", "unable to resume"),
                -15 => T("brak pliku źródłowego", "source file missing"),
                -16 => T("plik docelowy już istnieje", "destination file already exists"),
                -17 => T("konflikt w miejscu docelowym", "destination conflict"),
                -18 => T("niezgodny typ miejsca docelowego", "incompatible destination type"),
                -19 => T("miejsce docelowe pełne", "destination full"),
                -20 => T("brak folderu głównego miejsca docelowego", "destination root folder missing"),
                -21 => T("brak folderu nadrzędnego miejsca docelowego", "destination parent folder missing"),
                -22 => T("brak folderu głównego źródła", "source root folder missing"),
                -24 => T("konflikt folderu wersji", "version folder conflict"),
                _ => T($"kod błędu {code}", $"error code {code}"),
            };
    }
}
