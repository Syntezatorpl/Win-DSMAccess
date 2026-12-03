using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>Strings of shared folders, file services, logs, IP blocking and DSM update.</summary>
internal static partial class Strings
{
    // Shared folders
    public static string SharesListLabel => T("&Foldery udostępnione:", "&Shared folders:");
    public static string SharesListName => NameOf(SharesListLabel);
    public static string SharesListDescription => T("Enter edytuje folder, Delete usuwa.", "Enter edits the folder, Delete removes it.");
    public static string SharesColVolume => T("Wolumen", "Volume");
    public static string SharesColRecycle => T("Kosz", "Recycle bin");
    public static string SharesColEncryption => T("Szyfrowanie", "Encryption");
    public static string SharesColQuota => T("Limit rozmiaru", "Size limit");
    public static string SharesEncrypted => T("Zaszyfrowany", "Encrypted");
    public static string SharesEncryptedLocked => T("Zaszyfrowany, zablokowany", "Encrypted, locked");
    public static string SharesCount(int n) => T($"Foldery udostępnione: {n}.", $"Shared folders: {n}.");
    public static string SharesNew => T("&Nowy folder…", "&New folder…");
    public static string SharesNewName => NameOf(SharesNew);
    public static string SharesEdit => T("&Edytuj…", "&Edit…");
    public static string SharesEditName => NameOf(SharesEdit);
    public static string SharesDelete => T("&Usuń…", "&Delete…");
    public static string SharesDeleteName => NameOf(SharesDelete);
    public static string SharesPermissions => T("U&prawnienia…", "&Permissions…");
    public static string SharesPermissionsName => NameOf(SharesPermissions);
    public static string SharesCreateTitle => T("Nowy folder udostępniony", "Create shared folder");
    public static string SharesEditTitle(string name) => T($"Edycja folderu {name}", $"Edit folder {name}");
    public static string SharesFieldName => T("&Nazwa folderu:", "Folder &name:");
    public static string SharesFieldNameName => NameOf(SharesFieldName);
    public static string SharesFieldVolume => T("&Wolumen:", "&Volume:");
    public static string SharesFieldVolumeName => NameOf(SharesFieldVolume);
    public static string SharesFieldRecycle => T("Włącz &kosz", "Enable the &recycle bin");
    public static string SharesFieldRecycleName => Plain(SharesFieldRecycle);
    public static string SharesFieldRecycleAdmin => T("Ogranicz dostęp do kosza do &administratorów", "Restrict the recycle bin to &administrators");
    public static string SharesFieldRecycleAdminName => Plain(SharesFieldRecycleAdmin);
    public static string SharesFieldHidden => T("&Ukryj w Moim otoczeniu sieciowym", "&Hide in My Network Places");
    public static string SharesFieldHiddenName => Plain(SharesFieldHidden);
    public static string SharesFieldHideUnreadable => T("Ukryj &elementy niedostępne dla użytkownika", "Hide items the user &cannot read");
    public static string SharesFieldHideUnreadableName => Plain(SharesFieldHideUnreadable);
    public static string SharesFieldCompression => T("Włącz &kompresję danych", "Enable data &compression");
    public static string SharesFieldCompressionName => Plain(SharesFieldCompression);
    public static string SharesFieldChecksum => T("Włącz sumę &kontrolną danych", "Enable data &checksum");
    public static string SharesFieldChecksumName => Plain(SharesFieldChecksum);
    public static string SharesChecksumHint => T("Można ją ustawić tylko przy tworzeniu folderu.", "It can only be set when the folder is created.");
    public static string SharesFieldDisableList => T("Zabroń &wyświetlania zawartości", "Disable &listing");
    public static string SharesFieldDisableListName => Plain(SharesFieldDisableList);
    public static string SharesFieldDisableModify => T("Zabroń &modyfikowania", "Disable &modification");
    public static string SharesFieldDisableModifyName => Plain(SharesFieldDisableModify);
    public static string SharesFieldDisableDownload => T("Zabroń pobierania &plików", "Disable file &download");
    public static string SharesFieldDisableDownloadName => Plain(SharesFieldDisableDownload);
    public static string SharesFieldKey => T("Klucz s&zyfrowania (puste = bez szyfrowania):", "Encryption &key (empty = not encrypted):");
    public static string SharesFieldKeyName => NameOf(SharesFieldKey);
    public static string SharesKeyHint => T("Minimum 8 znaków; bez tego klucza folderu nie da się odblokować.", "At least 8 characters; the folder cannot be unlocked without this key.");
    public static string SharesFieldKeyConfirm => T("Potwierdź klu&cz szyfrowania:", "Confirm the encryption k&ey:");
    public static string SharesFieldKeyConfirmName => NameOf(SharesFieldKeyConfirm);
    public static string SharesNeedName => T("Wpisz nazwę folderu.", "Enter the folder name.");
    public static string SharesKeyTooShort(int n) => T($"Klucz musi mieć co najmniej {n} znaków.", $"The key must be at least {n} characters long.");
    public static string SharesKeyMismatch => T("Klucze nie są takie same.", "The keys do not match.");
    public static string SharesCreated(string name) => T($"Utworzono folder udostępniony {name}.", $"Shared folder created: {name}.");
    public static string SharesUpdated(string name) => T($"Zapisano zmiany folderu {name}.", $"Saved the changes of folder {name}.");
    public static string SharesDeleteTitle => T("Usunąć ten folder udostępniony?", "Delete this shared folder?");
    public static string SharesDeleteWarning(string name) => T($"Folder „{name}” zostanie usunięty razem z całą zawartością. Tej operacji nie można cofnąć.", $"The “{name}” folder will be deleted together with all its content. This cannot be undone.");
    public static string SharesWasDeleted(string name) => T($"Usunięto folder udostępniony {name}.", $"Shared folder deleted: {name}.");

    // File services
    public static string FsvListLabel => T("&Usługi plików:", "&File services:");
    public static string FsvListName => NameOf(FsvListLabel);
    public static string FsvListDescription => T("Enter otwiera ustawienia SMB.", "Enter opens the SMB settings.");
    public static string FsvColService => T("Usługa", "Service");
    public static string FsvOn => T("Włączona", "Enabled");
    public static string FsvOff => T("Wyłączona", "Disabled");
    public static string FsvUnknown => T("Stan niedostępny", "Status unavailable");
    public static string FsvName(FileService service) => service switch
    {
        FileService.Smb => T("SMB (Windows, macOS)", "SMB (Windows, macOS)"),
        FileService.Nfs => T("NFS (Linux, wirtualizacja)", "NFS (Linux, virtualization)"),
        FileService.Ftp => "FTP",
        _ => T("rsync (kopie zapasowe w sieci)", "rsync (network backup)"),
    };

    public static string FsvEnable => T("&Włącz usługę", "&Enable service");
    public static string FsvDisable => T("&Wyłącz usługę", "&Disable service");
    public static string FsvSettings => T("&Ustawienia SMB…", "SMB &settings…");
    public static string FsvSettingsName => NameOf(FsvSettings);
    public static string FsvSummary(int on, int count) => T($"Usługi plików włączone: {on} z {count}.", $"File services: {on} of {count} enabled.");
    public static string FsvDisableTitle => T("Wyłączyć tę usługę?", "Disable this service?");
    public static string FsvDisableSmbWarning => T("Wyłączenie SMB odetnie dostęp do plików z Eksploratora Windows i Findera, także z tego komputera.",
        "Disabling SMB cuts off file access from Windows Explorer and Finder, including from this computer.");
    public static string FsvDisableWarning => T("Usługa zostanie zatrzymana, a aktywne połączenia zerwane.", "The service will be stopped and any active connections dropped.");
    public static string FsvWasEnabled(string name) => T($"Włączono: {name}.", $"{name} enabled.");
    public static string FsvWasDisabled(string name) => T($"Wyłączono: {name}.", $"{name} disabled.");
    public static string FsvFailedFor(string name, string reason) => T($"Nie udało się wykonać operacji na usłudze {name}: {reason}", $"Could not complete the operation on {name}: {reason}");

    // SMB
    public static string SmbTitle => T("Ustawienia SMB", "SMB settings");
    public static string SmbLoadFailed(string reason) => T($"Nie udało się odczytać ustawień SMB: {reason}", $"Could not read the SMB settings: {reason}");
    public static string SmbEnable => T("&Włącz usługę SMB", "&Enable the SMB service");
    public static string SmbEnableName => Plain(SmbEnable);
    public static string SmbEnableHint => T("Udostępnia foldery w Eksploratorze Windows i Finderze.", "Makes the shared folders reachable from Windows Explorer and Finder.");
    public static string SmbWorkgroupLabel => T("Grupa ro&bocza:", "Work&group:");
    public static string SmbWorkgroupName => NameOf(SmbWorkgroupLabel);
    public static string SmbWorkgroupEmpty => T("Grupa robocza nie może być pusta.", "The workgroup cannot be empty.");
    public static string SmbDenyPrevious => T("&Odmów dostępu do poprzednich wersji", "Deny access to &previous versions");
    public static string SmbDenyPreviousName => Plain(SmbDenyPrevious);
    public static string SmbDenyPreviousHint => T("Uniemożliwia klientom Windows przywracanie pliku z migawki.", "Stops Windows clients from restoring a file from a snapshot.");
    public static string SmbHideUnauthorized => T("&Ukryj foldery, których użytkownik nie może otworzyć", "&Hide the folders a user cannot open");
    public static string SmbHideUnauthorizedName => Plain(SmbHideUnauthorized);
    public static string SmbLogTransfers => T("&Rejestruj transfery SMB", "&Log SMB transfers");
    public static string SmbLogTransfersName => Plain(SmbLogTransfers);
    public static string SmbAdvanced => T("Ustawienia za&awansowane…", "&Advanced settings…");
    public static string SmbAdvancedName => NameOf(SmbAdvanced);
    public static string SmbAdvancedHint => T("Zmiany wysyła dopiero przycisk Zastosuj.", "Changes are sent only by the Apply button.");
    public static string SmbApply => T("&Zastosuj", "&Apply");
    public static string SmbApplyName => Plain(SmbApply);
    public static string SmbNoChange => T("Brak zmian do zastosowania.", "No change to apply.");
    public static string SmbApplied => T("Zastosowano ustawienia SMB.", "SMB settings applied.");
    public static string SmbAdvancedTitle => T("Ustawienia zaawansowane SMB", "Advanced SMB settings");
    public static string SmbAdvancedSave => T("&Zachowaj", "&Keep");
    public static string SmbAdvancedSaveName => Plain(SmbAdvancedSave);
    public static string SmbMinLabel => T("&Minimalny protokół SMB:", "&Minimum SMB protocol:");
    public static string SmbMinName => NameOf(SmbMinLabel);
    public static string SmbMaxLabel => T("Ma&ksymalny protokół SMB:", "Ma&ximum SMB protocol:");
    public static string SmbMaxName => NameOf(SmbMaxLabel);
    public static string SmbProto1 => "SMB1";
    public static string SmbProto2 => "SMB2";
    public static string SmbProto2Mtu => T("SMB2 i Large MTU", "SMB2 and Large MTU");
    public static string SmbProto3 => "SMB3";
    public static string SmbEncLabel => T("Szyfrowanie &transportu:", "&Transport encryption:");
    public static string SmbEncName => NameOf(SmbEncLabel);
    public static string SmbEncDisabled => T("Wyłączone", "Disabled");
    public static string SmbEncClient => T("Określane przez klienta", "Client-defined");
    public static string SmbEncForced => T("Wymuszone", "Forced");
    public static string SmbSignLabel => T("&Podpisywanie serwera:", "Server &signing:");
    public static string SmbSignName => NameOf(SmbSignLabel);
    public static string SmbSignSmb1 => T("Wyłącz tylko podpisywanie SMB1", "Disable SMB1 signing only");
    public static string SmbSignClient => T("Określane przez klienta", "Client-defined");
    public static string SmbSignForced => T("Wymuszone", "Forced");
    public static string SmbWinsLabel => T("Serwer &WINS:", "&WINS server:");
    public static string SmbWinsName => NameOf(SmbWinsLabel);
    public static string SmbForceEncMessage => T("Wymuszone szyfrowanie wyłącza blokady oportunistyczne. Klienty bez obsługi szyfrowania stracą dostęp do SMB.",
        "Forced encryption turns off opportunistic locking. Clients without encryption support lose access to SMB.");

    public static string SmbFlagLabel(string key) => key switch
    {
        "enable_op_lock" => T("Blokady &oportunistyczne", "&Opportunistic locking"),
        "enable_smb2_leases" => T("Dzierżawy plików SMB2 (wymagają blokad oportunistycznych)", "SMB2 file leases (need opportunistic locking)"),
        "enable_smb3_directory_leasing" => T("Dzierżawy folderów SMB3 (wymagają dzierżaw SMB2)", "SMB3 directory leasing (needs SMB2 leases)"),
        "enable_durable_handles" => T("Trwałe uchwyty SMB", "SMB durable handles"),
        "enable_syno_catia" => T("Konwertuj specjalne znaki systemu Mac", "Convert Mac special characters"),
        "enable_fruit_locking" => T("Blokowanie międzyprotokołowe z AFP", "Cross-protocol locking with AFP"),
        "enable_local_master_browser" => T("Lokalna przeglądarka główna", "Local master browser"),
        "enable_synotify" => T("Obserwuj zmiany w podfolderach", "Watch changes in subfolders"),
        "enable_dirsort" => T("Sortuj foldery przed wysłaniem", "Sort directories before sending them"),
        "syno_wildcard_search" => T("Pamięć podręczna wyszukiwania z symbolami wieloznacznymi", "Wildcard search cache"),
        "enable_symlink" => T("Zezwalaj na dowiązania symboliczne w obrębie folderu", "Allow symbolic links within a shared folder"),
        "enable_widelink" => T("Zezwalaj na dowiązania symboliczne między folderami (wymaga dowiązań)", "Allow symbolic links across shared folders (needs symbolic links)"),
        "enable_mask" => T("Stosuj domyślne uprawnienia UNIX", "Apply the default UNIX permissions"),
        "enable_aio_read" => T("Odczyt asynchroniczny", "Asynchronous read"),
        "enable_multichannel" => T("Wiele kanałów SMB3", "SMB3 multichannel"),
        "disable_strict_allocate" => T("Nie rezerwuj miejsca na dysku przy tworzeniu pliku", "Do not reserve disk space when creating a file"),
        "enable_strict_sync" => T("Zapisuj na dysk na żądanie klienta", "Write to disk when the client asks"),
        "enable_perf_chart" => T("Analiza wydajności", "Performance analysis"),
        "enable_ntlmv1_auth" => T("Zezwalaj na uwierzytelnianie NTLMv1", "Allow NTLMv1 authentication"),
        "enable_reset_on_zero_vc" => T("Wyłącz wiele połączeń z jednego adresu", "Disable multiple connections from one address"),
        _ => T("Zbieraj dzienniki diagnostyczne", "Collect debugging logs"),
    };

    public static string SmbFlagHint(string key) => key switch
    {
        "enable_op_lock" => T("Pozwala klientowi buforować plik, gdy jest jedynym, który go otworzył.", "Lets a client cache a file while it is the only one holding it open."),
        "enable_widelink" => T("Dowiązanie może wskazywać poza folder i ujawnić cel użytkownikom bez uprawnień.", "A link can point outside its folder and expose its target to unauthorized users."),
        "enable_local_master_browser" => T("Wyłącza też hibernację dysków i włącza konto gościa bez hasła.", "Also disables drive hibernation and enables the guest account with no password."),
        "enable_ntlmv1_auth" => T("Potrzebne bardzo starym klientom, kosztem słabego uwierzytelniania.", "Needed by very old clients, at the cost of weak authentication."),
        "enable_mask" => T("Tworzy pliki z uprawnieniami 744, a foldery z 755 zamiast 777.", "Creates files as 744 and folders as 755 instead of 777."),
        "enable_fruit_locking" => T("Nie działa, gdy włączone są trwałe uchwyty.", "Has no effect while durable handles are enabled."),
        _ => string.Empty,
    };

    // Logs
    public static string LogsKindLabel => T("&Dziennik:", "&Log:");
    public static string LogsKindName => NameOf(LogsKindLabel);
    public static string LogsKindTitle(string kind) => kind switch
    {
        "system" => T("Dziennik systemowy", "System log"),
        "connection" => T("Dziennik połączeń", "Connection log"),
        "afp" => "AFP",
        "cifs" => "SMB",
        "filestation" => "File Station",
        "ftp" => "FTP",
        "tftp" => "TFTP",
        "webdav" => "WebDAV",
        _ => kind,
    };

    public static string LogsKeywordLabel => T("Szu&kaj w dzienniku:", "&Search the log:");
    public static string LogsKeywordName => NameOf(LogsKeywordLabel);
    public static string LogsKeywordDescription => T("Obejmuje cały dziennik na NAS-ie; Enter wyszukuje.", "Covers the whole log on the NAS; Enter searches.");
    public static string LogsLevelLabel => T("&Poziom:", "Le&vel:");
    public static string LogsLevelName => NameOf(LogsLevelLabel);
    public static string LogsLevelAll => T("Wszystkie poziomy", "All levels");
    public static string LogsLevelError => T("Błędy", "Errors");
    public static string LogsLevelWarning => T("Ostrzeżenia", "Warnings");
    public static string LogsLevelInfo => T("Informacje", "Information");
    public static string LogsLevelErrorText => T("Błąd", "Error");
    public static string LogsLevelWarningText => T("Ostrzeżenie", "Warning");
    public static string LogsLevelUnknown => T("Nieznany poziom", "Unknown level");
    public static string LogsListLabel => T("&Wpisy dziennika:", "Log &entries:");
    public static string LogsListName => NameOf(LogsListLabel);
    public static string LogsListDescription => T("Najnowsze na górze.", "Newest first.");
    public static string LogsColTime => T("Czas", "Time");
    public static string LogsColLevel => T("Poziom", "Level");
    public static string LogsColCategory => T("Kategoria", "Category");
    public static string LogsColEvent => T("Zdarzenie", "Event");
    public static string LogsColOperation => T("Operacja", "Operation");
    public static string LogsColSize => T("Rozmiar", "Size");
    public static string LogsFolder => T("Folder", "Folder");
    public static string LogsCatSystem => T("System", "System");
    public static string LogsCatConnection => T("Połączenie", "Connection");
    public static string LogsCatTransfer => T("Transfer plików", "File transfer");
    public static string LogsOpRead => T("Odczyt", "Read");
    public static string LogsOpWrite => T("Zapis", "Write");
    public static string LogsOpDelete => T("Usunięcie", "Delete");
    public static string LogsOpRename => T("Zmiana nazwy", "Rename");
    public static string LogsOpMove => T("Przeniesienie", "Moving");
    public static string LogsOpCopy => T("Kopiowanie", "Copy");
    public static string LogsOpCreate => T("Utworzenie", "Created");
    public static string LogsOpMkdir => T("Utworzenie folderu", "Folder creation");
    public static string LogsSearch => T("&Szukaj", "&Search");
    public static string LogsSearchName => Plain(LogsSearch);
    public static string LogsMore => T("Wczytaj &starsze wpisy", "Load &older entries");
    public static string LogsMoreName => Plain(LogsMore);
    public static string LogsMoreDescription => T("Dopisuje je na końcu listy.", "Adds them at the end of the list.");
    public static string LogsExport => T("&Eksportuj…", "&Export…");
    public static string LogsExportName => NameOf(LogsExport);
    public static string LogsExportDescription => T("Cały dziennik, nie tylko wyświetlone wpisy.", "The whole log, not only the entries shown.");
    public static string LogsExportTitle => T("Eksport dziennika", "Export the log");
    public static string LogsExportFilter => T("Plik CSV (*.csv)|*.csv|Plik HTML (*.html)|*.html", "CSV file (*.csv)|*.csv|HTML file (*.html)|*.html");
    public static string LogsExporting => T("Eksportowanie dziennika…", "Exporting the log…");
    public static string LogsExported(string file) => T($"Wyeksportowano dziennik do pliku {file}.", $"Log exported to {file}.");
    public static string LogsExportFailed(string reason) => T($"Nie udało się wyeksportować dziennika: {reason}", $"Could not export the log: {reason}");
    public static string LogsLoading(string kind) => T($"Wczytywanie dziennika: {kind}…", $"Loading the log: {kind}…");
    public static string LogsSummary(int n, int errors, int warnings) => T($"Wpisów: {n}, w tym błędów: {errors} i ostrzeżeń: {warnings}.", $"{n} log entries, including {errors} errors and {warnings} warnings.");
    public static string LogsSummaryTruncated(int n, int total, int errors, int warnings) => T($"Pokazano {n} z {total} wpisów, w tym błędów: {errors} i ostrzeżeń: {warnings}.", $"{n} of {total} entries shown, including {errors} errors and {warnings} warnings.");
    public static string LogsSummaryTransfer(int n) => T($"Wpisów: {n}.", $"{n} log entries.");
    public static string LogsSummaryTransferTruncated(int n, int total) => T($"Pokazano {n} z {total} wpisów.", $"{n} entries shown out of {total}.");

    // IP blocking
    public static string BlockListLabel => T("&Zablokowane adresy:", "&Blocked addresses:");
    public static string BlockListName => NameOf(BlockListLabel);
    public static string BlockListDescription => T("Delete odblokowuje zaznaczone adresy.", "Delete unblocks the selected addresses.");
    public static string BlockColAddress => T("Adres", "Address");
    public static string BlockColBlockedOn => T("Zablokowano", "Blocked on");
    public static string BlockColExpiration => T("Wygasa", "Expiration");
    public static string BlockPermanent => T("Bezterminowo", "Permanently");
    public static string BlockUnknownLocation => T("Nieznana lokalizacja", "Unknown location");
    public static string BlockEmpty => T("Brak zablokowanych adresów.", "No blocked addresses.");
    public static string BlockCount(int n) => T($"Zablokowane adresy: {n}.", $"Blocked addresses: {n}.");
    public static string BlockAdd => T("&Dodaj adres…", "&Add address…");
    public static string BlockAddName => NameOf(BlockAdd);
    public static string BlockRemove => T("&Odblokuj", "&Unblock");
    public static string BlockRemoveName => Plain(BlockRemove);
    public static string BlockAddTitle => T("Blokowanie adresu IP", "Block an IP address");
    public static string BlockFieldAddress => T("&Adres IP:", "&IP address:");
    public static string BlockFieldAddressName => NameOf(BlockFieldAddress);
    public static string BlockFieldDays => T("&Liczba dni blokady (0 = bezterminowo):", "&Days of blocking (0 = permanently):");
    public static string BlockFieldDaysName => NameOf(BlockFieldDays);
    public static string BlockAddConfirm => T("&Zablokuj", "&Block");
    public static string BlockAddConfirmName => Plain(BlockAddConfirm);
    public static string BlockInvalidAddress => T("Wpisz poprawny adres IPv4 lub IPv6.", "Enter a valid IPv4 or IPv6 address.");
    public static string BlockAdded(string address) => T($"Zablokowano adres {address}.", $"Address blocked: {address}.");
    public static string BlockRemoveTitle(string what, int n) => n == 1 ? T($"Odblokować adres {what}?", $"Unblock the address {what}?") : T($"Odblokować adresy ({n})?", $"Unblock {n} addresses?");
    public static string BlockRemoveConfirm => T("NAS znów przyjmie połączenia z tych adresów. Automatyczne blokowanie może zablokować je ponownie.",
        "The NAS will accept connections from these addresses again. Auto block may block them once more.");
    public static string BlockRemoved(int n) => T($"Odblokowano adresy: {n}.", $"Addresses unblocked: {n}.");
    public static string BlockRemoveFailed(string reason) => T($"Nie udało się odblokować: {reason}", $"Could not unblock: {reason}");

    // DSM update
    public static string UpdWarning => T("Funkcja niesprawdzona na NAS-ie z oczekującą aktualizacją. Wykonaj kopię zapasową przed instalacją.",
        "This feature has not been tried on a NAS with an update waiting. Make a backup before installing.");
    public static string UpdInfoLabel => T("&Informacje o aktualizacji:", "Update &information:");
    public static string UpdInfoName => NameOf(UpdInfoLabel);
    public static string UpdModelVersion(string model, string version) => T($"Model: {model}. Zainstalowana wersja: {version}.", $"Model: {model}. Installed version: {version}.");
    public static string UpdOnlineAvailable(string version) => T($"Dostępna nowa wersja: {version}.", $"New version available: {version}.");
    public static string UpdOnlineNone => T("NAS nie zgłasza dostępnej aktualizacji.", "The NAS reports no update available.");
    public static string UpdOnlineUnsupported => T("Ten NAS nie udostępnia aktualizacji online. Wybierz plik .pat.", "This NAS offers no online update. Choose a .pat file.");
    public static string UpdOnlineFailed(string reason) => T($"Aktualizacja online nie powiodła się: {reason} Możesz użyć pliku .pat.", $"The online update failed: {reason} You can use a .pat file instead.");
    public static string UpdOnlineUnreachable(string reason) => T($"Aktualizacja online nie powiodła się: {reason}", $"The online update failed: {reason}");
    public static string UpdOnlineDownloadUnavailable => T(
        "Ten DSM nie pozwala programowi pobrać aktualizacji (kod 103). Pobierz ją w DSM albo wybierz plik .pat.",
        "This DSM does not let the program download the update (code 103). Download it in DSM or choose a .pat file.");
    public static string UpdOnlineStagedNote => T(
        "DSM pobrał już tę aktualizację. Zainstaluj ją w Panelu sterowania DSM, w ustawieniach aktualizacji, albo użyj pliku .pat.",
        "DSM has already downloaded this update. Install it from the update settings in the DSM Control Panel, or use a .pat file.");
    public static string UpdFileLabel => T("Wybrany plik &.pat:", "Selected &.pat file:");
    public static string UpdFileName => NameOf(UpdFileLabel);
    public static string UpdNoFile => T("Nie wybrano pliku.", "No file selected.");
    public static string UpdProgressLabel => T("Po&stęp:", "Pro&gress:");
    public static string UpdProgressName => NameOf(UpdProgressLabel);
    public static string UpdCheck => T("Sprawdź aktualizację &online", "Check for an &online update");
    public static string UpdCheckName => Plain(UpdCheck);
    public static string UpdDownload => T("&Pobierz aktualizację na NAS", "&Download the update to the NAS");
    public static string UpdDownloadName => Plain(UpdDownload);
    public static string UpdDownloadDescription => T("NAS pobiera ją od Synology; potem sprawdzane są skutki.", "The NAS downloads it from Synology; then the consequences are checked.");
    public static string UpdChoose => T("Wybierz plik .&pat…", "Choose a .&pat file…");
    public static string UpdChooseName => NameOf(UpdChoose);
    public static string UpdChooseTitle => T("Wybierz plik aktualizacji DSM", "Choose the DSM update file");
    public static string UpdChooseFilter => T("Aktualizacja DSM (*.pat)|*.pat|Wszystkie pliki (*.*)|*.*", "DSM update (*.pat)|*.pat|All files (*.*)|*.*");
    public static string UpdNotPat => T("Ten plik nie jest aktualizacją DSM. Wybierz plik .pat.", "This file is not a DSM update. Choose a .pat file.");
    public static string UpdUpload => T("&Wyślij na NAS i sprawdź", "&Send to the NAS and check");
    public static string UpdUploadName => Plain(UpdUpload);
    public static string UpdUploadFailed(string reason) => T($"Wysyłanie nie powiodło się: {reason}", $"Sending failed: {reason}");
    public static string UpdInstall => T("&Zainstaluj i uruchom ponownie NAS…", "&Install and restart the NAS…");
    public static string UpdInstallName => NameOf(UpdInstall);
    public static string UpdInstallDescription => T("Najpierw pokazuje skutki i prosi o potwierdzenie.", "Shows the consequences first and asks you to confirm.");
    public static string UpdCancel => T("&Anuluj transfer", "&Cancel transfer");
    public static string UpdCancelName => Plain(UpdCancel);
    public static string UpdStageNoFile => T("Nie wybrano aktualizacji. Sprawdź aktualizację online albo wybierz plik .pat.", "No update selected. Check for an online update or choose a .pat file.");
    public static string UpdStageOnlineReady => T("Dostępna aktualizacja online; możesz ją pobrać na NAS.", "An online update is available; you can download it to the NAS.");
    public static string UpdStageFileReady(string file) => T($"Plik gotowy: {file}.", $"File ready: {file}.");
    public static string UpdStageChecking => T("Sprawdzanie dostępności aktualizacji…", "Checking for an update…");
    public static string UpdStageDownloading => T("NAS pobiera aktualizację.", "The NAS is downloading the update.");
    public static string UpdStageDownloadingPercent(int p) => T($"NAS pobiera aktualizację, {p} %.", $"The NAS is downloading the update, {p} %.");
    public static string UpdStageUploading => T("Wysyłanie pliku na NAS.", "Sending the file to the NAS.");
    public static string UpdStageUploadingPercent(int p) => T($"Wysyłanie pliku na NAS, {p} %.", $"Sending the file to the NAS, {p} %.");
    public static string UpdStagePreChecking => T("NAS sprawdza plik aktualizacji.", "The NAS is checking the update file.");
    public static string UpdStageAccepted => T("DSM sprawdził aktualizację. Przeczytaj skutki i potwierdź instalację.",
        "DSM checked the update. Read the consequences and confirm the installation.");
    public static string UpdConfirmTitle => T("Zainstalować tę aktualizację?", "Install this update?");
    public static string UpdConfirmLabel => T("&Skutki aktualizacji:", "&Consequences:");
    public static string UpdConfirmName => NameOf(UpdConfirmLabel);
    public static string UpdConfirmCheck => T("&Przeczytałem skutki", "I have &read the consequences");
    public static string UpdConfirmCheckName => Plain(UpdConfirmCheck);
    public static string UpdConfirmNeedCheck => T("Zaznacz, że przeczytałeś skutki, aby rozpocząć instalację.", "Tick that you have read the consequences to start the installation.");
    public static string UpdConfirmInstall => T("&Zainstaluj i uruchom ponownie", "&Install and restart");
    public static string UpdConfirmInstallName => Plain(UpdConfirmInstall);
}
