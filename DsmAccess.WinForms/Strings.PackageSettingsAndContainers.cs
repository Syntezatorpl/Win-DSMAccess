namespace DsmAccess.WinForms;

/// <summary>Strings of the Package Center settings and update all, table sorting, and the Container Manager editors: new container, settings, projects, images, registry search and networks.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- sorting
    public static string SortAscendingSuffix => T(" (rosnąco)", " (ascending)");
    public static string SortDescendingSuffix => T(" (malejąco)", " (descending)");

    // ---------------------------------------------------------------- Package Center: settings
    public static string PkgSettings => T("Us&tawienia…", "Setti&ngs…");
    public static string PkgSettingsName => NameOf(PkgSettings);
    public static string PkgSettingsTitle => T("Ustawienia Centrum pakietów", "Package Center settings");
    public static string PkgSettingsModeLabel => T("&Automatyczne aktualizacje:", "&Automatic updates:");
    public static string PkgSettingsModeName => NameOf(PkgSettingsModeLabel);
    public static string PkgSettingsModeDescription => T("„Pakiet po pakiecie”: każdy pakiet ma własne ustawienie.", "\"Package by package\": each package has its own setting.");
    public static string PkgModeOff => T("Wyłączone", "Disabled");
    public static string PkgModeImportant => T("Ważne wersje", "Important versions");
    public static string PkgModeLatest => T("Najnowsze wersje", "Latest versions");
    public static string PkgModeCustom => T("Pakiet po pakiecie", "Package by package");
    public static string PkgSettingsBeta => T("Pokazuj wersje &beta", "Show &beta versions");
    public static string PkgSettingsBetaName => Plain(PkgSettingsBeta);
    public static string PkgSettingsDesktop => T("Włącz powiadomienia na &pulpicie DSM", "Enable DSM &desktop notifications");
    public static string PkgSettingsDesktopName => Plain(PkgSettingsDesktop);
    public static string PkgSettingsEmail => T("Włącz powiadomienia e-&mail", "Enable e-&mail notifications");
    public static string PkgSettingsEmailName => Plain(PkgSettingsEmail);
    public static string PkgSettingsDone => T("&Gotowe", "&Done");
    public static string PkgSettingsDoneName => Plain(PkgSettingsDone);
    public static string PkgSettingsLoading => T("Wczytywanie ustawień…", "Loading the settings…");
    public static string PkgSettingsLoaded => T("Wczytano ustawienia. Zmiany są zapisywane od razu.", "Settings loaded. Changes are saved at once.");
    public static string PkgSettingsSaving => T("Zapisywanie ustawień…", "Saving the settings…");
    public static string PkgSettingSaved => T("Zapisano ustawienie.", "Setting saved.");
    public static string PkgSettingsSaveFailed(string reason) => T($"Nie udało się zapisać: {reason}", $"Could not save: {reason}");

    // ---------------------------------------------------------------- Package Center: per-package auto update, update all
    public static string PkgAutoUpdate => T("Automatyczna aktualizacja", "Automatic update");
    public static string PkgAutoNone => T("&Brak", "&None");
    public static string PkgAutoImportant => T("&Ważne wersje", "&Important versions");
    public static string PkgAutoLatest => T("&Najnowsze wersje", "&Latest versions");
    public static string PkgOpAutoUpdate(string name) => T($"Zmiana automatycznej aktualizacji pakietu {name}…", $"Changing the automatic update of {name}…");
    public static string PkgAutoUpdateDone(string name, string choice) => T($"Automatyczna aktualizacja pakietu {name}: {choice}.", $"Automatic update of {name}: {choice}.");
    public static string PkgUpdateAll => T("Aktualizuj &wszystkie…", "Update a&ll…");
    public static string PkgUpdateAllName => NameOf(PkgUpdateAll);
    public static string PkgUpdateAllTitle => T("Zaktualizować wszystkie pakiety?", "Update all packages?");
    public static string PkgUpdateAllConfirm(int count) => T($"Pakiety do aktualizacji: {count}, po kolei.", $"Packages to update: {count}, one at a time.");
    public static string PkgUpdateAllButton => T("&Aktualizuj wszystkie", "&Update all");
    public static string PkgNoUpdates => T("Brak dostępnych aktualizacji.", "No updates available.");
    public static string PkgUpdateAllStep(string name, int index, int count) => T($"Aktualizowanie pakietu {name}, {index} z {count}.", $"Updating {name}, {index} of {count}.");
    public static string PkgUpdateAllDone(int count) => T($"Zaktualizowano pakiety: {count}.", $"Packages updated: {count}.");

    // ---------------------------------------------------------------- shared
    public static string CtRetry => T("&Spróbuj ponownie", "&Retry");
    public static string CtRetryName => Plain(CtRetry);

    // ---------------------------------------------------------------- NAS folder picker
    public static string PickTitle => T("Wybierz folder na NAS-ie", "Choose a folder on the NAS");
    public static string PickPathLabel => T("&Otwarty folder:", "&Open folder:");
    public static string PickPathName => NameOf(PickPathLabel);
    public static string PickListLabel => T("&Foldery:", "&Folders:");
    public static string PickListName => NameOf(PickListLabel);
    public static string PickListDescription => T("Enter otwiera folder; „Wybierz ten folder” wybiera otwarty folder.", "Enter opens a folder; \"Choose this folder\" picks the open one.");
    public static string PickRoot => T("(foldery udostępnione)", "(shared folders)");
    public static string PickOpen => T("&Otwórz", "&Open");
    public static string PickOpenName => Plain(PickOpen);
    public static string PickUp => T("W &górę", "&Up");
    public static string PickUpName => Plain(PickUp);
    public static string PickNewFolder => T("&Nowy folder…", "&New folder…");
    public static string PickNewFolderName => NameOf(PickNewFolder);
    public static string PickNewFolderLabel => T("&Nazwa folderu:", "Folder &name:");
    public static string PickNewFolderFieldName => T("Nazwa folderu", "Folder name");
    public static string PickChoose => T("&Wybierz ten folder", "&Choose this folder");
    public static string PickChooseName => Plain(PickChoose);
    public static string PickNeedFolder => T("Najpierw otwórz folder udostępniony.", "Open a shared folder first.");
    public static string PickFolderCount(int count) => T($"Foldery: {count}.", $"Folders: {count}.");

    // ---------------------------------------------------------------- new container
    public static string CtNewContainer => T("&Nowy kontener…", "&New container…");
    public static string CtNewContainerName => NameOf(CtNewContainer);
    public static string CtCreateTitle => T("Nowy kontener", "New container");
    public static string CtCreateSectionImage => T("Obraz i nazwa", "Image and name");
    public static string CtCreateSectionBehavior => T("Zachowanie", "Behavior");
    public static string CtCreateSectionPorts => T("Porty", "Ports");
    public static string CtCreateSectionFolders => T("Foldery", "Folders");
    public static string CtCreateSectionEnvironment => T("Zmienne środowiskowe", "Environment variables");
    public static string CtCreateImageLabel => T("&Obraz:", "&Image:");
    public static string CtCreateImageName => NameOf(CtCreateImageLabel);
    public static string CtCreateChooseImage => T("Wybierz obraz", "Choose an image");
    public static string CtCreateNameLabel => T("Nazwa &kontenera:", "&Container name:");
    public static string CtCreateNameName => NameOf(CtCreateNameLabel);
    public static string CtCreateCommandLabel => T("&Polecenie:", "Co&mmand:");
    public static string CtCreateCommandName => NameOf(CtCreateCommandLabel);
    public static string CtCreateCommandHint => T("Puste: polecenie domyślne obrazu.", "Empty: the image's default command.");
    public static string CtCreateRestart => T("Uruchamiaj &automatycznie ponownie", "Restart &automatically");
    public static string CtCreateRestartName => Plain(CtCreateRestart);
    public static string CtCreateRestartHint => T("Po zatrzymaniu kontenera lub restarcie NAS-a.", "After the container stops or the NAS restarts.");
    public static string CtCreateStart => T("Uruchom po &utworzeniu", "Start once &created");
    public static string CtCreateStartName => Plain(CtCreateStart);
    public static string CtCreateLimit => T("&Ogranicz pamięć", "&Limit memory");
    public static string CtCreateLimitName => Plain(CtCreateLimit);
    public static string CtCreateMegabytesLabel => T("Limit w &MB:", "Limit in &MB:");
    public static string CtCreateMegabytesName => NameOf(CtCreateMegabytesLabel);
    public static string CtCreateAddPort => T("Dodaj &port", "Add a &port");
    public static string CtCreateAddPortName => Plain(CtCreateAddPort);
    public static string CtCreateRemovePort => T("Usuń ostatni po&rt", "Remove the last po&rt");
    public static string CtCreateRemovePortName => Plain(CtCreateRemovePort);
    public static string CtCreateAddFolder => T("Dodaj &folder", "Add a &folder");
    public static string CtCreateAddFolderName => Plain(CtCreateAddFolder);
    public static string CtCreateRemoveFolder => T("Usuń ostatni fol&der", "Remove the last fol&der");
    public static string CtCreateRemoveFolderName => Plain(CtCreateRemoveFolder);
    public static string CtCreateAddVariable => T("Dodaj &zmienną", "Add a &variable");
    public static string CtCreateAddVariableName => Plain(CtCreateAddVariable);
    public static string CtCreateRemoveVariable => T("Usuń ostatnią zmienną", "Remove the last variable");
    public static string CtCreateRemoveVariableName => Plain(CtCreateRemoveVariable);
    public static string CtCreatePortNote => T("Port NAS-a 0: wybiera Docker przy uruchomieniu kontenera.", "NAS port 0: Docker chooses it when the container starts.");
    public static string CtCreatePortContainerLabel(int n) => T($"Port &kontenera {n}:", $"Container &port {n}:");
    public static string CtCreatePortContainerName(int n) => T($"Port kontenera {n}", $"Container port {n}");
    public static string CtCreatePortHostLabel(int n) => T($"Port &NAS-a {n}:", $"&NAS port {n}:");
    public static string CtCreatePortHostName(int n) => T($"Port NAS-a {n}", $"NAS port {n}");
    public static string CtCreatePortProtocolLabel(int n) => T($"Pro&tokół {n}:", $"Pro&tocol {n}:");
    public static string CtCreatePortProtocolName(int n) => T($"Protokół {n}", $"Protocol {n}");
    public static string CtCreateFolderHostLabel(int n) => T($"Folder na &NAS-ie {n}:", $"&NAS folder {n}:");
    public static string CtCreateFolderHostName(int n) => T($"Folder na NAS-ie {n}", $"NAS folder {n}");
    public static string CtCreateFolderMountLabel(int n) => T($"Ścieżka w &kontenerze {n}:", $"Path in the &container {n}:");
    public static string CtCreateFolderMountName(int n) => T($"Ścieżka w kontenerze {n}", $"Path in the container {n}");
    public static string CtCreateReadOnly => T("Tylko do odczytu", "Read only");
    public static string CtCreateReadOnlyName(int n) => T($"Tylko do odczytu, folder {n}", $"Read only, folder {n}");
    public static string CtCreateVariableKeyLabel(int n) => T($"&Nazwa zmiennej {n}:", $"&Name of variable {n}:");
    public static string CtCreateVariableKeyName(int n) => T($"Nazwa zmiennej {n}", $"Name of variable {n}");
    public static string CtCreateVariableValueLabel(int n) => T($"&Wartość zmiennej {n}:", $"&Value of variable {n}:");
    public static string CtCreateVariableValueName(int n) => T($"Wartość zmiennej {n}", $"Value of variable {n}");
    public static string CtCreateVariableSecret => T("Ukryj wartość", "Hide the value");
    public static string CtCreateVariableSecretName(int n) => T($"Ukryj wartość zmiennej {n}", $"Hide the value of variable {n}");
    public static string CtCreateVariableSecretHint => T(
        "Znaki nie są pokazywane ani odczytywane; do NAS-a trafia ta sama wartość.",
        "Characters are neither shown nor read aloud; the NAS gets the same value.");
    public static string SecretStoreChoiceInvalid => T(
        "Zmienna DSMACCESS_SECRET_STORE ma niedozwoloną wartość. Dozwolone: pusta, credential-manager, memory. Uruchamianie przerwano.",
        "The variable DSMACCESS_SECRET_STORE has an invalid value. Allowed: empty, credential-manager, memory. Startup was stopped.");
    public static string CtCreatedOk(string name) => T($"Utworzono kontener {name}.", $"Container {name} created.");
    public static string CtCreateFailed(string name, string reason) => T($"Nie udało się utworzyć {name}: {reason}", $"Could not create {name}: {reason}");

    // ---------------------------------------------------------------- container settings
    public static string CtSettings => T("U&stawienia…", "Setti&ngs…");
    public static string CtSettingsName => NameOf(CtSettings);
    public static string CtSettingsTitle(string name) => T($"Ustawienia kontenera {name}", $"Settings of {name}");
    public static string CtSettingsNameLabel => T("Nazwa &kontenera:", "&Container name:");
    public static string CtSettingsNameName => NameOf(CtSettingsNameLabel);
    public static string CtSettingsLoading => T("Wczytywanie ustawień…", "Loading the settings…");
    public static string CtSettingsLoaded => T("Wczytano ustawienia.", "Settings loaded.");
    public static string CtSettingsSaving => T("Zapisywanie…", "Saving…");
    public static string CtSettingsSaved(string name) => T($"Zapisano ustawienia kontenera {name}.", $"Settings of {name} saved.");

    // ---------------------------------------------------------------- duplicate and export of settings
    public static string CtDuplicate => T("D&uplikuj…", "Dup&licate…");
    public static string CtDuplicateName => NameOf(CtDuplicate);
    public static string CtDuplicateTitle(string name) => T($"Zduplikować „{name}”?", $"Duplicate \"{name}\"?");
    public static string CtDuplicateNoteLabel => T("&Informacja:", "&Information:");
    public static string CtDuplicateNoteName => NameOf(CtDuplicateNoteLabel);
    public static string CtDuplicateMessage => T("Kopia powstaje zatrzymana. Jej porty NAS-a wybiera Docker.", "The copy is created stopped. Docker chooses its NAS ports.");
    public static string CtDuplicateNameLabel => T("Nazwa &kopii:", "&Copy name:");
    public static string CtDuplicateNameName => NameOf(CtDuplicateNameLabel);
    public static string CtDuplicateNeedName => T("Wpisz nazwę kopii.", "Enter the name of the copy.");
    public static string CtDuplicatedOk(string name) => T($"Utworzono kopię {name}; jest zatrzymana.", $"Copy {name} created; it is stopped.");
    public static string CtDuplicateFailed(string name, string reason) => T($"Nie udało się zduplikować {name}: {reason}", $"Could not duplicate {name}: {reason}");
    public static string CtExportSettings => T("&Eksportuj ustawienia…", "&Export settings…");
    public static string CtExportSettingsName => NameOf(CtExportSettings);
    public static string CtExportSettingsDescription => T("Do folderu na NAS-ie.", "To a folder on the NAS.");
    public static string CtExportedOk(string path) => T($"Wyeksportowano ustawienia do {path}.", $"Settings exported to {path}.");

    // ---------------------------------------------------------------- projects: create and edit
    public static string CtProjectCreate => T("&Nowy projekt…", "&New project…");
    public static string CtProjectCreateName => NameOf(CtProjectCreate);
    public static string CtProjectCreateTitle => T("Nowy projekt", "New project");
    public static string CtProjectNameLabel => T("&Nazwa projektu:", "Project &name:");
    public static string CtProjectNameName => NameOf(CtProjectNameLabel);
    public static string CtProjectNameHint => T("Małe litery, cyfry, myślnik, podkreślenie; na początku litera lub cyfra.", "Lowercase letters, digits, hyphen, underscore; first a letter or digit.");
    public static string CtProjectNameRule => T("Nazwa projektu: małe litery, cyfry, myślnik, podkreślenie; na początku litera lub cyfra.", "Project name: lowercase letters, digits, hyphen, underscore; first a letter or digit.");
    public static string CtProjectNameTaken => T("Tej nazwy używa już inny projekt.", "Another project already uses this name.");
    public static string CtProjectNameInvalid => T("Nieprawidłowa nazwa. Dozwolone: małe litery, cyfry, myślnik, podkreślenie; na początku litera lub cyfra.",
        "Invalid name. Allowed: lowercase letters, digits, hyphen, underscore; first a letter or digit.");
    public static string CtProjectFolderLabel => T("&Folder na NAS-ie:", "&Folder on the NAS:");
    public static string CtProjectFolderName => NameOf(CtProjectFolderLabel);
    public static string CtProjectFolderHint => T("Ścieżka, na przykład /docker/moj-projekt.", "Path, for example /docker/my-project.");
    public static string CtProjectBrowse => T("&Przeglądaj…", "&Browse…");
    public static string CtProjectBrowseName => NameOf(CtProjectBrowse);
    public static string CtProjectComposeLabel => T("Plik &compose:", "&Compose file:");
    public static string CtProjectComposeName => NameOf(CtProjectComposeLabel);
    public static string CtProjectLoadFile => T("Wczytaj z &pliku…", "Load from a &file…");
    public static string CtProjectLoadFileName => NameOf(CtProjectLoadFile);
    public static string CtProjectLoadFileTitle => T("Wybierz plik compose", "Select a compose file");
    public static string CtProjectComposeFilter => T("Pliki YAML (*.yml;*.yaml)|*.yml;*.yaml|Wszystkie pliki (*.*)|*.*", "YAML files (*.yml;*.yaml)|*.yml;*.yaml|All files (*.*)|*.*");
    public static string CtProjectUseExisting => T("Użyj i&stniejącego pliku", "Use the e&xisting file");
    public static string CtProjectUseExistingName => Plain(CtProjectUseExisting);
    public static string CtProjectExistingWarning(string file) => T(
        $"Folder zawiera już plik {file}. Utworzenie projektu go nadpisze.",
        $"The folder already holds {file}. Creating the project overwrites it.");
    public static string CtProjectExistingLoaded => T("Wczytano istniejący plik compose.", "Existing compose file loaded.");
    public static string CtProjectFileLoaded(string file) => T($"Wczytano plik {file}.", $"File {file} loaded.");
    public static string CtProjectFileUnreadable => T("Nie udało się odczytać pliku jako tekstu. Wybierz plik w kodowaniu UTF-8.",
        "Could not read the file as text. Choose a UTF-8 file.");
    public static string CtProjectStartAfter => T("&Uruchom po utworzeniu", "&Start once created");
    public static string CtProjectStartAfterName => Plain(CtProjectStartAfter);
    public static string CtProjectCreating => T("Tworzenie projektu…", "Creating the project…");
    public static string CtProjectExists(string name) => T($"Projekt {name} już istnieje.", $"Project {name} already exists.");
    public static string CtProjectFolderUsed => T("Folder należy do innego projektu. Wybierz inny.", "The folder belongs to another project. Choose another one.");
    public static string CtProjectCreated(string name) => T($"Utworzono projekt {name}.", $"Project {name} created.");
    public static string CtProjectCreatedStarted(string name) => T($"Utworzono i uruchomiono projekt {name}.", $"Project {name} created and started.");
    public static string CtProjectCreatedNotStarted(string name) => T($"Utworzono projekt {name}, ale nie udało się go uruchomić. Wynik jest w raporcie.",
        $"Project {name} created, but it could not be started. Its output is in the report.");
    public static string CtProjectInfoLabel => T("&Informacje o projekcie:", "Project &information:");
    public static string CtProjectInfoName => NameOf(CtProjectInfoLabel);
    public static string CtProjectComposeLoading => T("Wczytywanie pliku compose…", "Loading the compose file…");
    public static string CtProjectComposeLoaded => T("Wczytano plik compose. Zapis jest możliwy po zmianie tekstu.", "Compose file loaded. Saving is possible once the text changes.");
    public static string CtProjectSaveName => T("Zapisz", "Save");
    public static string CtProjectSaveDescription => T("Bez przebudowy projektu.", "Does not rebuild the project.");
    public static string CtProjectSaveRebuild => T("Zapisz i &przebuduj", "Save and re&build");
    public static string CtProjectSaveRebuildName => Plain(CtProjectSaveRebuild);
    public static string CtProjectSaving => T("Zapisywanie pliku compose…", "Saving the compose file…");
    public static string CtProjectSavingRebuild => T("Zapisywanie pliku compose, potem przebudowa…", "Saving the compose file, then rebuilding…");
    public static string CtProjectSaved(string name) => T($"Zapisano plik compose projektu {name}.", $"Compose file of {name} saved.");

    // ---------------------------------------------------------------- images: details, archives
    public static string CtImageDetailsName => T("Szczegóły", "Details");
    public static string CtImageDetailsLoading => T("Wczytywanie szczegółów obrazu…", "Loading the image details…");
    public static string CtImageDetailsLabel(string name) => T($"&Informacje o obrazie {name}:", $"&Information for {name}:");
    public static string CtImageId => T("Identyfikator", "Identifier");
    public static string CtImageVirtualSize => T("Rozmiar wirtualny", "Virtual size");
    public static string CtImageAuthor => T("Autor", "Author");
    public static string CtImageDockerVersion => T("Wersja Dockera", "Docker version");
    public static string CtImageDigest => T("Skrót (digest)", "Digest");
    public static string CtImageEntryPoint => T("Punkt wejścia", "Entry point");
    public static string CtImagePorts => T("Wystawione porty", "Exposed ports");
    public static string CtImageNoPorts => T("Obraz nie wystawia portów.", "The image exposes no ports.");
    public static string CtImageVolumes => T("Wolumeny", "Volumes");
    public static string CtImageNoVolumes => T("Obraz nie oczekuje wolumenów.", "The image expects no volumes.");
    public static string CtImageEnvironment => T("Zmienne środowiskowe", "Environment variables");
    public static string CtImageNoEnvironment => T("Obraz nie ma zmiennych środowiskowych.", "The image has no environment variables.");
    public static string CtExport => T("E&ksportuj…", "E&xport…");
    public static string CtExportName => NameOf(CtExport);
    public static string CtExportTitle => T("Eksportuj obraz", "Export the image");
    public static string CtExportButton => T("&Eksportuj", "&Export");
    public static string CtExportButtonName => Plain(CtExportButton);
    public static string CtExportedImage(string path) => T($"Wyeksportowano obraz do {path}.", $"Image exported to {path}.");
    public static string CtExportImageFailed(string name, string reason) => T($"Nie udało się wyeksportować {name}: {reason}", $"Could not export {name}: {reason}");
    public static string CtImportNas => T("Importuj z &NAS-a…", "Import from the &NAS…");
    public static string CtImportNasName => NameOf(CtImportNas);
    public static string CtImportNasTitle => T("Importuj z NAS-a", "Import from the NAS");
    public static string CtImportButton => T("&Importuj", "&Import");
    public static string CtImportButtonName => Plain(CtImportButton);
    public static string CtImportLocal => T("Importuj z &komputera…", "Import from this &computer…");
    public static string CtImportLocalName => NameOf(CtImportLocal);
    public static string CtImportLocalTitle => T("Wybierz archiwum obrazu", "Select an image archive");
    public static string CtImported => T("Zaimportowano obraz.", "Image imported.");
    public static string CtImportFailed(string reason) => T($"Nie udało się zaimportować obrazu: {reason}", $"Could not import the image: {reason}");
    public static string CtUploadTitle(string file) => T($"Wysyłanie archiwum {file}", $"Sending the archive {file}");
    public static string CtUploadStart(string file) => T($"Wysyłanie archiwum {file}…", $"Sending the archive {file}…");
    public static string CtUploadProgress(string file, string progress) => T($"Wysyłanie archiwum {file}: {progress}", $"Sending the archive {file}: {progress}");
    public static string CtArchiveFolderLabel => T("&Folder:", "&Folder:");
    public static string CtArchiveFolderName => NameOf(CtArchiveFolderLabel);
    public static string CtArchiveChoose => T("&Wybierz folder udostępniony…", "&Choose a shared folder…");
    public static string CtArchiveChooseName => NameOf(CtArchiveChoose);
    public static string CtArchiveFolderHint => T("Folder domyślny: /docker.", "Default folder: /docker.");
    public static string CtArchiveNameLabel => T("&Archiwum do zapisania:", "&Archive to write:");
    public static string CtArchiveNameName => NameOf(CtArchiveNameLabel);
    public static string CtArchivePickLabel => T("&Archiwum:", "&Archive:");
    public static string CtArchivePickName => NameOf(CtArchivePickLabel);
    public static string CtArchiveLooking => T("Szukanie archiwów…", "Looking for archives…");
    public static string CtArchiveNone => T("Folder nie zawiera archiwum obrazu.", "The folder holds no image archive.");
    public static string CtArchiveCount(int count) => T($"Archiwa: {count}.", $"Archives: {count}.");

    // ---------------------------------------------------------------- registry image search
    public static string CtSearchImage => T("Szukaj &obrazu…", "Search for an &image…");
    public static string CtSearchImageName => NameOf(CtSearchImage);
    public static string CtSearchImageDescription => T("W aktywnym rejestrze.", "In the active registry.");
    public static string CtSearchTitle => T("Szukaj obrazu", "Search for an image");
    public static string CtSearchQueryLabel => T("&Szukaj:", "&Search:");
    public static string CtSearchQueryName => NameOf(CtSearchQueryLabel);
    public static string CtSearchQueryHint => T("Enter uruchamia wyszukiwanie.", "Enter runs the search.");
    public static string CtSearchButton => T("Szuka&j", "&Search");
    public static string CtSearchButtonName => Plain(CtSearchButton);
    public static string CtSearchResultsLabel => T("&Znalezione obrazy:", "Images &found:");
    public static string CtSearchResultsName => NameOf(CtSearchResultsLabel);
    public static string CtSearchColDescription => T("Opis", "Description");
    public static string CtSearchColDownloads => T("Pobrania", "Downloads");
    public static string CtSearchColStars => T("Gwiazdki", "Stars");
    public static string CtSearchColOfficial => T("Oficjalny", "Official");
    public static string CtSearchOfficial => CtSearchColOfficial;
    public static string CtSearchVersionLabel => T("&Wersja:", "&Version:");
    public static string CtSearchVersionName => NameOf(CtSearchVersionLabel);
    public static string CtSearchDownload => T("&Pobierz", "&Download");
    public static string CtSearchDownloadName => Plain(CtSearchDownload);
    public static string CtSearchDownloadHint => T("Pobiera wybraną wersję obrazu na NAS.", "Downloads the chosen version to the NAS.");
    public static string CtSearchEnter => T("Wpisz szukane słowo i naciśnij Enter.", "Type a keyword and press Enter.");
    public static string CtSearching => T("Wyszukiwanie…", "Searching…");
    public static string CtSearchNone(string registry) => T($"Nie znaleziono obrazu w rejestrze {registry}.", $"No image found in the registry {registry}.");
    public static string CtSearchFound(int count, string registry) => T($"Obrazy: {count}, rejestr {registry}.", $"Images: {count}, registry {registry}.");
    public static string CtSearchPartial(int shown, int total, string registry) => T($"Obrazy: pierwsze {shown} z {total}, rejestr {registry}.", $"Images: first {shown} of {total}, registry {registry}.");
    public static string CtSearchUnsupported(string registry) => T($"Rejestr {registry} nie obsługuje wyszukiwania. Pobierz obraz po nazwie na karcie Obrazy.",
        $"The registry {registry} has no image search. Download the image by name in the Images tab.");
    public static string CtSearchFailed(string reason) => T($"Nie udało się przeszukać rejestru: {reason}", $"Could not search the registry: {reason}");
    public static string CtSearchLoadingVersions => T("Wczytywanie wersji…", "Loading versions…");
    public static string CtSearchNoVersions => T("Rejestr nie ma wersji tego obrazu.", "The registry has no version of this image.");
    public static string CtSearchVersionsReady(string name, int count) => T($"{name}, wersje: {count}. Wybierz wersję i pobierz.", $"{name}, versions: {count}. Choose one and download.");
    public static string CtSearchVersionsFailed(string name, string reason) => T($"Nie udało się odczytać wersji obrazu {name}: {reason}", $"Could not read the versions of {name}: {reason}");

    // ---------------------------------------------------------------- networks: containers
    public static string CtNetManage => T("Zarządzaj &kontenerami…", "Manage &containers…");
    public static string CtNetManageName => NameOf(CtNetManage);
    public static string CtNetContainersTitle(string name) => T($"Kontenery sieci {name}", $"Containers of {name}");
    public static string CtNetContainersLabel => T("&Podłączone kontenery:", "&Connected containers:");
    public static string CtNetContainersListName => T("Podłączone kontenery", "Connected containers");
    public static string CtNetContainersLoading => T("Wczytywanie kontenerów…", "Loading the containers…");
    public static string CtNetContainersNone => T("Żadnego kontenera nie można podłączyć do tej sieci.", "No container can be connected to this network.");
    public static string CtNetContainersReady(int count) => T($"Kontenery: {count}. Zaznacz te, które mają być w sieci.", $"Containers: {count}. Check the ones to connect.");
    public static string CtNetApply => T("&Zastosuj", "&Apply");
    public static string CtNetApplyName => Plain(CtNetApply);
    public static string CtNetApplying => T("Stosowanie połączeń…", "Applying the connections…");
    public static string CtNetConnectionsUpdated(string name) => T($"Zaktualizowano połączenia sieci {name}.", $"Connections of {name} updated.");
}
