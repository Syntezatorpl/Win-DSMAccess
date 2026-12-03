using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Strings of "Container Manager".</summary>
internal static partial class Strings
{
    public static string CtTitle => "Container Manager";
    public static string CtTabsName => T("Sekcje", "Sections");
    public static string CtTabContainers => T("Kontenery", "Containers");
    public static string CtTabProjects => T("Projekty Compose", "Compose projects");
    public static string CtTabImages => T("Obrazy", "Images");
    public static string CtTabRegistries => T("Rejestry", "Registries");
    public static string CtTabNetworks => T("Sieci", "Networks");
    public static string CtTabLog => T("Dziennik", "Log");

    // Shared
    public static string CtRefresh => T("&Odśwież", "&Refresh");
    public static string CtRefreshName => Plain(CtRefresh);
    public static string CtPause => T("&Wstrzymaj odświeżanie", "&Pause refresh");
    public static string CtResume => T("&Wznów odświeżanie", "Resume refres&h");
    public static string CtPauseName => Plain(CtPause);
    public static string CtResumeName => Plain(CtResume);
    public static string CtAutoOn => T("Automatyczne odświeżanie włączone, co 5 s.", "Automatic refresh on, every 5 s.");
    public static string CtAutoOff => T("Automatyczne odświeżanie wstrzymane.", "Automatic refresh paused.");
    public static string CtLoading(string what) => T($"Wczytywanie: {what}…", $"Loading: {what}…");
    public static string CtLoadFailed(string reason) => T($"Nie udało się wczytać danych: {reason}", $"Could not load the data: {reason}");
    public static string CtNothingSelected => T("Najpierw zaznacz element na liście.", "Select an item in the list first.");
    public static string CtStatusLabel => T("S&tan:", "S&tatus:");
    public static string CtSearchLabel => T("&Szukaj:", "&Search:");
    public static string CtDelete => T("&Usuń…", "&Delete…");
    public static string CtDeleteButton => T("&Usuń", "&Delete");
    public static string CtCancel => T("&Anuluj", "&Cancel");
    public static string CtCancelName => Plain(CtCancel);
    public static string CtSave => T("&Zapisz", "&Save");
    public static string CtSaveName => Plain(CtSave);
    public static string CtCreate => T("&Utwórz", "&Create");
    public static string CtCreateName => Plain(CtCreate);
    public static string CtEdit => T("&Edytuj…", "&Edit…");
    public static string CtUse => T("&Użyj", "&Use");
    public static string CtDetails => T("&Szczegóły…", "&Details…");
    public static string CtDetailsName => NameOf(CtDetails);
    public static string CtYes => T("Tak", "Yes");
    public static string CtNo => T("Nie", "No");
    public static string CtEnabled => T("Włączone", "Enabled");
    public static string CtDisabled => T("Wyłączone", "Disabled");
    public static string CtNone => T("Brak", "None");

    // Containers
    public static string CtListLabel => T("&Kontenery:", "&Containers:");
    public static string CtListName => NameOf(CtListLabel);
    public static string CtSearchName => NameOf(CtSearchLabel);
    public static string CtSearchDescription => T("Po nazwie, stanie lub obrazie.", "By name, status or image.");
    public static string CtColContainer => T("Kontener", "Container");
    public static string CtColStatus => T("Stan", "Status");
    public static string CtColImage => T("Obraz", "Image");
    public static string CtColCpu => T("Procesor", "Processor");
    public static string CtColMemory => T("Pamięć", "Memory");
    public static string CtRunning => T("Uruchomiony", "Running");
    public static string CtStopped => T("Zatrzymany", "Stopped");
    public static string CtStart => T("&Uruchom", "&Start");
    public static string CtStartName => Plain(CtStart);
    public static string CtStop => T("Za&trzymaj", "S&top");
    public static string CtStopName => Plain(CtStop);
    public static string CtRestart => T("Uruchom po&nownie", "Re&start");
    public static string CtRestartName => Plain(CtRestart);
    public static string CtForceStop => T("&Wymuś zatrzymanie…", "&Force stop…");
    public static string CtForceStopName => NameOf(CtForceStop);
    public static string CtForceStopDescription => T("Natychmiast, bez czekania na zakończenie pracy.", "At once, without letting it finish.");
    public static string CtReset => T("Rese&tuj…", "Rese&t…");
    public static string CtResetName => NameOf(CtReset);
    public static string CtResetDescription => T("Odtwarza kontener z ustawień i zostawia go zatrzymanego.", "Recreates the container from its settings and leaves it stopped.");
    public static string CtDeleteName => NameOf(CtDelete);
    public static string CtDeleteDescription => T("Razem z ustawieniami kontenera.", "Together with the container's settings.");
    public static string CtTerminal => T("Te&rminal…", "Te&rminal…");
    public static string CtTerminalName => NameOf(CtTerminal);
    public static string CtSummary(int total, int running) => T($"Kontenery: {total}, uruchomione: {running}.", $"Containers: {total}, running: {running}.");
    public static string CtNoContainers => T("Brak kontenerów.", "No containers.");
    public static string CtStartedOk(string name) => T($"Uruchomiono kontener {name}.", $"Container {name} started.");
    public static string CtStoppedOk(string name) => T($"Zatrzymano kontener {name}.", $"Container {name} stopped.");
    public static string CtRestartedOk(string name) => T($"Uruchomiono ponownie kontener {name}.", $"Container {name} restarted.");
    public static string CtForceStoppedOk(string name) => T($"Wymuszono zatrzymanie kontenera {name}.", $"Container {name} force stopped.");
    public static string CtDeletedOk(string name) => T($"Usunięto kontener {name}.", $"Container {name} deleted.");
    public static string CtResetOk(string name) => T($"Zresetowano kontener {name}.", $"Container {name} reset.");
    public static string CtDeleteConfirmTitle(string name) => T($"Usunąć „{name}”?", $"Delete \"{name}\"?");
    public static string CtDeleteConfirm(string name) => T(
        $"Kontener „{name}” zostanie usunięty razem z ustawieniami; dane w zamontowanych folderach zostaną. Tego nie można cofnąć.",
        $"The container \"{name}\" will be deleted with its settings; data in mounted folders stays. This cannot be undone.");
    public static string CtForceConfirmTitle(string name) => T($"Wymusić zatrzymanie „{name}”?", $"Force stop \"{name}\"?");
    public static string CtForceConfirm(string name) => T(
        $"Kontener „{name}” zostanie natychmiast zatrzymany. Niezapisane dane wewnątrz kontenera przepadną.",
        $"\"{name}\" will be stopped at once. Unsaved data inside the container is lost.");
    public static string CtResetConfirmTitle(string name) => T($"Zresetować „{name}”?", $"Reset \"{name}\"?");
    public static string CtResetConfirm(string name) => T(
        $"Kontener „{name}” zostanie odtworzony z ustawień i zatrzymany. Dane zapisane w nim poza zamontowanymi folderami przepadną. Tego nie można cofnąć.",
        $"\"{name}\" will be recreated from its settings and left stopped. Data written inside it outside mounted folders is lost. This cannot be undone.");
    public static string CtForceStopButton => T("&Wymuś zatrzymanie", "&Force stop");
    public static string CtResetButton => T("&Resetuj", "&Reset");

    // Container details
    public static string CtDetailsTitle(string name) => T($"Szczegóły kontenera {name}", $"Details for {name}");
    public static string CtDetailsTabs => T("Sekcje", "Sections");
    public static string CtDetInfo => T("Informacje", "Information");
    public static string CtDetStats => T("Statystyki", "Statistics");
    public static string CtDetLog => T("Dziennik kontenera", "Container log");
    public static string CtDetProcesses => T("Procesy", "Processes");
    public static string CtColProperty => T("Właściwość", "Property");
    public static string CtColValue => T("Wartość", "Value");
    public static string CtColTime => T("Czas", "Time");
    public static string CtColStream => T("Strumień", "Stream");
    public static string CtColMessage => T("Komunikat", "Message");
    public static string CtColPid => "PID";
    public static string CtColCommand => T("Polecenie", "Command");
    public static string CtFieldName => T("Nazwa", "Name");
    public static string CtFieldAutoRestart => T("Automatyczne uruchamianie", "Auto-restart");
    public static string CtFieldUptime => T("Czas działania", "Uptime");
    public static string CtFieldStarted => T("Uruchomiono", "Started");
    public static string CtFieldMemoryLimit => T("Limit pamięci", "Memory limit");
    public static string CtFieldMemoryShare => T("Udział w limicie", "Share of the limit");
    public static string CtFieldReceived => T("Odebrano", "Received");
    public static string CtFieldSent => T("Wysłano", "Sent");
    public static string CtNotMeasurable => T("Jeszcze nie można zmierzyć", "Not measurable yet");
    public static string CtStatsUnavailable => T("NAS nie zgłasza statystyk tego kontenera.", "The NAS reports no statistics for this container.");
    public static string CtEmptyLog => T("Dziennik tego kontenera jest pusty.", "The log of this container is empty.");
    public static string CtNoProcesses => T("NAS nie zgłosił procesów tego kontenera.", "The NAS reported no processes of this container.");
    public static string CtSelectedMessageLabel => T("Pełny &komunikat:", "Full &message:");
    public static string CtSelectedMessageName => NameOf(CtSelectedMessageLabel);
    public static string CtLogLines(int count) => T($"Linie dziennika: {count}.", $"Log lines: {count}.");
    public static string CtProcessCount(int count) => T($"Procesy: {count}.", $"Processes: {count}.");
    public static string CtDetailsRefreshed(string tab) => T($"Odświeżono: {tab}.", $"Refreshed: {tab}.");

    // Projects
    public static string CtProjectsListLabel => T("&Projekty:", "&Projects:");
    public static string CtProjectsListName => NameOf(CtProjectsListLabel);
    public static string CtColProject => T("Projekt", "Project");
    public static string CtColContainers => T("Kontenery", "Containers");
    public static string CtColPath => T("Ścieżka", "Path");
    public static string CtColUpdated => T("Zaktualizowano", "Updated");
    public static string CtProjectRunning => T("Działa", "Running");
    public static string CtProjectStopped => T("Zatrzymany", "Stopped");
    public static string CtProjectBuildFailed => T("Budowanie nie powiodło się", "Build failed");
    public static string CtProjectUnknown(string raw) => string.IsNullOrWhiteSpace(raw) ? T("Stan nieznany", "Unknown status") : raw;
    public static string CtProjectUp => T("&Uruchom (up)", "&Start (up)");
    public static string CtProjectUpName => Plain(CtProjectUp);
    public static string CtProjectStop => T("Za&trzymaj", "S&top");
    public static string CtProjectStopName => Plain(CtProjectStop);
    public static string CtProjectRestart => T("Uruchom po&nownie", "Re&start");
    public static string CtProjectRestartName => Plain(CtProjectRestart);
    public static string CtProjectBuild => T("&Przebuduj (build)", "Re&build (build)");
    public static string CtProjectBuildName => Plain(CtProjectBuild);
    public static string CtProjectDown => T("&Wyczyść (down)…", "&Clean (down)…");
    public static string CtProjectDownName => NameOf(CtProjectDown);
    public static string CtProjectDelete => T("&Usuń projekt…", "&Delete project…");
    public static string CtProjectDeleteName => NameOf(CtProjectDelete);
    public static string CtProjectDetailsName => T("Szczegóły", "Details");
    public static string CtProjectsSummary(int total, int running) => T($"Projekty: {total}, działające: {running}.", $"Projects: {total}, running: {running}.");
    public static string CtNoProjects => T("Brak projektów Compose na tym NAS-ie.", "No compose projects on this NAS.");
    public static string CtProjectActionLabel(ProjectAction action) => action switch
    {
        ProjectAction.Start => T("Uruchomienie", "Start"),
        ProjectAction.Stop => T("Zatrzymanie", "Stop"),
        ProjectAction.Restart => T("Ponowne uruchomienie", "Restart"),
        ProjectAction.Build => T("Przebudowa", "Rebuild"),
        _ => T("Czyszczenie", "Clean"),
    };
    public static string CtProjectInProgress(ProjectAction action, string project) => T($"{CtProjectActionLabel(action)} projektu {project} w toku…", $"{CtProjectActionLabel(action)} in progress for {project}…");
    public static string CtProjectOk(ProjectAction action, string project) => T($"{CtProjectActionLabel(action)} zakończone dla projektu {project}.", $"{CtProjectActionLabel(action)} finished for {project}.");
    public static string CtProjectFailedExit(ProjectAction action, string project, int code) =>
        T($"{CtProjectActionLabel(action)} nie powiodło się dla projektu {project}, kod wyjścia {code}.", $"{CtProjectActionLabel(action)} failed for {project}, exit code {code}.");
    public static string CtProjectFailedNoExit(ProjectAction action, string project) =>
        T($"{CtProjectActionLabel(action)} nie powiodło się dla projektu {project}.", $"{CtProjectActionLabel(action)} failed for {project}.");
    public static string CtProjectReportTitle(ProjectAction action, string project) => $"{CtProjectActionLabel(action)}: {project}";
    public static string CtProjectReportLabel(string project) => T($"&Wynik docker compose dla {project}:", $"docker compose &output for {project}:");
    public static string CtProjectReportEmpty => T("docker compose niczego nie wypisał.", "docker compose printed nothing.");
    public static string CtProjectCleanTitle(string name) => T($"Wyczyścić „{name}”?", $"Clean \"{name}\"?");
    public static string CtProjectCleanConfirm(string name) => T(
        $"Kontenery projektu „{name}” zostaną zatrzymane i usunięte. Plik compose i folder zostaną; projekt można uruchomić ponownie.",
        $"The containers of \"{name}\" will be stopped and removed. The compose file and its folder stay; the project can be started again.");
    public static string CtProjectDeleteTitle(string name) => T($"Usunąć „{name}”?", $"Delete \"{name}\"?");
    public static string CtProjectDeleteConfirm(string name) => T(
        $"Projekt „{name}” i jego kontenery zostaną usunięte z Container Managera. Tego nie można cofnąć.",
        $"The project \"{name}\" and its containers will be removed from Container Manager. This cannot be undone.");
    public static string CtProjectDeleted(string name) => T($"Usunięto projekt {name}.", $"Project {name} deleted.");
    public static string CtProjectDetailsTitle(string name) => T($"Projekt {name}", $"Project {name}");
    public static string CtFieldStatus => T("Stan", "Status");
    public static string CtFieldPath => T("Ścieżka", "Path");
    public static string CtFieldContainers => T("Kontenery", "Containers");
    public static string CtFieldUpdated => T("Zaktualizowano", "Updated");
    public static string CtCleanButton => T("&Wyczyść", "&Clean");

    // Images
    public static string CtImagesListLabel => T("&Obrazy:", "&Images:");
    public static string CtImagesListName => NameOf(CtImagesListLabel);
    public static string CtColImageName => T("Nazwa", "Name");
    public static string CtColTag => T("Tag", "Tag");
    public static string CtColSize => T("Rozmiar", "Size");
    public static string CtColCreated => T("Data utworzenia", "Creation date");
    public static string CtColUpdate => T("Aktualizacja", "Update");
    public static string CtUpdateAvailable => T("Dostępna aktualizacja", "Update available");
    public static string CtUpToDate => T("Aktualny", "Up to date");
    public static string CtPull => T("&Pobierz obraz…", "&Download an image…");
    public static string CtPullName => NameOf(CtPull);
    public static string CtImageUpdate => T("&Aktualizuj", "&Update");
    public static string CtImageUpdateName => Plain(CtImageUpdate);
    public static string CtImageUpdateDescription => T("Kontenery zachowują starą wersję, dopóki nie zostaną odtworzone.", "Containers keep the old build until they are recreated.");
    public static string CtImageDeleteName => T("Usuń", "Delete");
    public static string CtPrune => T("Usuń &nieużywane…", "Delete u&nused…");
    public static string CtPruneName => NameOf(CtPrune);
    public static string CtImagesSummary(int count, string size) => T($"Obrazy: {count}, razem {size}.", $"Images: {count}, {size} in total.");
    public static string CtNoImages => T("Brak obrazów na tym NAS-ie.", "No images on this NAS.");
    public static string CtPullTitle => T("Pobierz obraz", "Download an image");
    public static string CtPullNameLabel => T("&Nazwa obrazu:", "Image &name:");
    public static string CtPullNameName => NameOf(CtPullNameLabel);
    public static string CtPullTagLabel => T("&Tag (domyślnie latest):", "&Tag (latest if empty):");
    public static string CtPullTagName => NameOf(CtPullTagLabel);
    public static string CtPullRegistryNote(string registry) => T($"Z rejestru {registry}.", $"From the registry {registry}.");
    public static string CtPullButton => T("&Pobierz", "&Download");
    public static string CtPullButtonName => Plain(CtPullButton);
    public static string CtPullNeedName => T("Wpisz nazwę obrazu.", "Enter the image name.");
    public static string CtPullProgress(string image) => T($"Pobieranie {image}…", $"Downloading {image}…");
    public static string CtPullProgressBytes(string image, string bytes) => T($"Pobieranie {image}: {bytes}", $"Downloading {image}: {bytes}");
    public static string CtPullDone(string image) => T($"Pobrano obraz {image}.", $"Image {image} downloaded.");
    public static string CtUpgradeProgress(string image) => T($"Aktualizowanie {image}…", $"Updating {image}…");
    public static string CtUpgradeDone(string image) => T($"Zaktualizowano obraz {image}.", $"Image {image} updated.");
    public static string CtImageDeleted(string image) => T($"Usunięto obraz {image}.", $"Image {image} deleted.");
    public static string CtImageDeleteTitle(string image) => T($"Usunąć „{image}”?", $"Delete \"{image}\"?");
    public static string CtImageDeleteConfirm(string image) => T(
        $"Obraz „{image}” zostanie usunięty z NAS-a; kontenery, które go potrzebują, go nie znajdą. Tego nie można cofnąć, ale obraz można pobrać ponownie.",
        $"The image \"{image}\" will be removed from the NAS; containers that need it will not find it. This cannot be undone, but the image can be downloaded again.");
    public static string CtPruneTitle => T("Usunąć wszystkie nieużywane obrazy?", "Delete every unused image?");
    public static string CtPruneConfirm => T("Wszystkie obrazy nieużywane przez żaden kontener zostaną usunięte z NAS-a. Tego nie można cofnąć, ale obrazy można pobrać ponownie.",
        "Every image that no container uses will be removed from the NAS. This cannot be undone, but the images can be downloaded again.");
    public static string CtPruned => T("Usunięto nieużywane obrazy.", "Unused images deleted.");

    // Registries
    public static string CtRegistriesListLabel => T("&Rejestry:", "&Registries:");
    public static string CtRegistriesListName => NameOf(CtRegistriesListLabel);
    public static string CtColRegistry => T("Rejestr", "Registry");
    public static string CtColUrl => "URL";
    public static string CtColInUse => T("Używany", "In use");
    public static string CtColAccount => T("Konto", "Account");
    public static string CtInUse => T("Używany", "In use");
    public static string CtNotInUse => T("Nieużywany", "Not in use");
    public static string CtRegistryAdd => T("&Dodaj…", "&Add…");
    public static string CtRegistryAddName => NameOf(CtRegistryAdd);
    public static string CtRegistryEditName => T("Edytuj", "Edit");
    public static string CtRegistryUseName => T("Użyj", "Use");
    public static string CtRegistryUseDescription => T("Obrazy będą pobierane z zaznaczonego rejestru.", "Images will be downloaded from the selected registry.");
    public static string CtRegistryDeleteName => T("Usuń", "Delete");
    public static string CtRegistriesSummary(int count) => T($"Rejestry: {count}.", $"Registries: {count}.");
    public static string CtRegistriesSummaryUsing(int count, string name) => T($"Rejestry: {count}, obrazy pobierane z: {name}.", $"Registries: {count}, downloading from: {name}.");
    public static string CtRegistryTitleAdd => T("Dodaj rejestr", "Add a registry");
    public static string CtRegistryTitleEdit => T("Edytuj rejestr", "Edit registry");
    public static string CtRegistryNameLabel => T("&Nazwa:", "&Name:");
    public static string CtRegistryNameName => NameOf(CtRegistryNameLabel);
    public static string CtRegistryUrlLabel => T("&Adres URL:", "&URL:");
    public static string CtRegistryUrlName => NameOf(CtRegistryUrlLabel);
    public static string CtRegistryUserLabel => T("Nazwa &użytkownika:", "&Username:");

    // Not the bare label: the word "registry" is what marks this box as a credential for the UI test diagnostics (UiaSecretPolicy).
    public static string CtRegistryUserName => T("Nazwa użytkownika rejestru", "Registry username");
    public static string CtRegistryUserHint => T("Zostaw puste, jeśli rejestr jest publiczny.", "Leave empty if the registry is public.");
    public static string CtRegistryPasswordLabel => T("&Hasło:", "&Password:");
    public static string CtRegistryPasswordName => NameOf(CtRegistryPasswordLabel);
    public static string CtRegistryPasswordHintEdit => T("Zostaw puste, aby nie zmieniać hasła.", "Leave empty to keep the password.");
    public static string CtRegistryTrust => T("Ufaj certyfikatom &samopodpisanym", "Trust &self-signed certificates");
    public static string CtRegistryTrustName => Plain(CtRegistryTrust);
    public static string CtRegistryNeedFields => T("Wpisz nazwę i adres URL rejestru.", "Enter the name and the URL of the registry.");
    public static string CtRegistryNameTaken => T("Tej nazwy używa już inny rejestr.", "Another registry already uses this name.");
    public static string CtRegistryAdded(string name) => T($"Dodano rejestr {name}.", $"Registry {name} added.");
    public static string CtRegistrySaved(string name) => T($"Zapisano rejestr {name}.", $"Registry {name} saved.");
    public static string CtRegistryRemoved(string name) => T($"Usunięto rejestr {name}.", $"Registry {name} removed.");
    public static string CtRegistryNowUsing(string name) => T($"Obrazy są teraz pobierane z rejestru {name}.", $"Images are now downloaded from {name}.");
    public static string CtRegistryDeleteTitle(string name) => T($"Usunąć „{name}”?", $"Remove \"{name}\"?");
    public static string CtRegistryDeleteConfirm(string name) => T($"Rejestr „{name}” zostanie usunięty z listy. Pobrane z niego obrazy zostaną.",
        $"The registry \"{name}\" will be removed from the list. Images downloaded from it stay.");
    public static string CtRegistryDeleteConfirmActive(string name) => T(
        $"Z rejestru „{name}” są teraz pobierane obrazy. Po usunięciu żaden rejestr nie będzie używany, dopóki nie wybierzesz innego.",
        $"Images are currently downloaded from \"{name}\". After removing it no registry is in use until you choose another one.");

    // Networks
    public static string CtNetworksListLabel => T("&Sieci:", "&Networks:");
    public static string CtNetworksListName => NameOf(CtNetworksListLabel);
    public static string CtColNetwork => T("Nazwa", "Name");
    public static string CtColDriver => T("Sterownik", "Driver");
    public static string CtColSubnet => T("Podsieć", "Subnet");
    public static string CtColGateway => T("Brama", "Gateway");
    public static string CtColIpv6 => "IPv6";
    public static string CtNetworkCreate => T("&Utwórz sieć…", "Create &network…");
    public static string CtNetworkCreateName => NameOf(CtNetworkCreate);
    public static string CtNetworkDeleteName => T("Usuń", "Delete");
    public static string CtNetworksSummary(int count) => T($"Sieci: {count}.", $"Networks: {count}.");
    public static string CtNetworkCreateTitle => T("Nowa sieć", "New network");
    public static string CtNetworkNameLabel => T("&Nazwa sieci:", "Network &name:");
    public static string CtNetworkNameName => NameOf(CtNetworkNameLabel);
    public static string CtNetworkAddressingLabel => T("&Adresowanie IPv4:", "IPv4 &addressing:");
    public static string CtNetworkAddressingName => NameOf(CtNetworkAddressingLabel);
    public static string CtNetworkAuto => T("Automatyczne", "Automatic");
    public static string CtNetworkManual => T("Ręczne", "Manual");
    public static string CtNetworkSubnetLabel => T("Pod&sieć (CIDR, tylko ręcznie):", "&Subnet (CIDR, manual only):");
    public static string CtNetworkSubnetName => NameOf(CtNetworkSubnetLabel);
    public static string CtNetworkRangeLabel => T("Za&kres adresów IP (CIDR, tylko ręcznie):", "IP &range (CIDR, manual only):");
    public static string CtNetworkRangeName => NameOf(CtNetworkRangeLabel);
    public static string CtNetworkGatewayLabel => T("&Brama (tylko ręcznie):", "&Gateway (manual only):");
    public static string CtNetworkGatewayName => NameOf(CtNetworkGatewayLabel);
    public static string CtNetworkIpv6 => T("Włącz &IPv6", "Enable &IPv6");
    public static string CtNetworkIpv6Name => Plain(CtNetworkIpv6);
    public static string CtNetworkMasquerade => T("Wyłącz &maskaradę IP", "Disable IP &masquerade");
    public static string CtNetworkMasqueradeName => Plain(CtNetworkMasquerade);
    public static string CtNetworkNeedName => T("Wpisz nazwę sieci.", "Enter the network name.");
    public static string CtNetworkNameTaken => T("Tej nazwy używa już inna sieć.", "Another network already uses this name.");
    public static string CtNetworkCreated(string name) => T($"Utworzono sieć {name}.", $"Network {name} created.");
    public static string CtNetworkRemoved(string name) => T($"Usunięto sieć {name}.", $"Network {name} removed.");
    public static string CtNetworkRemoveFailed(string name, string? message) => message is null ? T($"Nie udało się usunąć sieci {name}.", $"Could not remove {name}.")
        : T($"Nie udało się usunąć sieci {name}: {message}", $"Could not remove {name}: {message}");
    public static string CtNetworkDeleteTitle(string name) => T($"Usunąć „{name}”?", $"Remove \"{name}\"?");
    public static string CtNetworkDeleteConfirm(string name) => T($"Sieć „{name}” zostanie usunięta z Container Managera.", $"The network \"{name}\" will be removed from Container Manager.");
    public static string CtNetworkDeleteConfirmInUse(string name, string containers) => T(
        $"Do sieci „{name}” są podłączone: {containers}. Docker nie usunie używanej sieci; najpierw je odłącz.",
        $"The network \"{name}\" still has connected: {containers}. Docker does not remove a network in use; disconnect them first.");
    public static string CtNetworkExists(string name) => T($"Sieć {name} już istnieje.", $"The network {name} already exists.");
    public static string CtNetworkGatewayUsed => T("Ta brama jest już używana przez inną sieć. Wybierz inną podsieć.", "This gateway is already used by another network. Choose another subnet.");
    public static string CtNetworkGatewayOutside => T("Brama leży poza podsiecią. Wybierz adres wewnątrz niej.", "The gateway is outside the subnet. Choose an address inside it.");

    // Log
    public static string CtLogLevelLabel => T("&Poziom:", "&Level:");
    public static string CtLogLevelName => NameOf(CtLogLevelLabel);
    public static string CtLogAll => T("Wszystkie", "All");
    public static string CtLogInfo => T("Informacja", "Information");
    public static string CtLogWarning => T("Ostrzeżenie", "Warning");
    public static string CtLogError => T("Błąd", "Error");
    public static string CtLogSearchName => T("Szukaj", "Search");
    public static string CtLogSearchDescription => T("Enter uruchamia wyszukiwanie na NAS-ie.", "Enter runs the search on the NAS.");
    public static string CtLogListLabel => T("&Zdarzenia:", "&Events:");
    public static string CtLogListName => NameOf(CtLogListLabel);
    public static string CtColLevel => T("Poziom", "Level");
    public static string CtColUser => T("Użytkownik", "User");
    public static string CtColEvent => T("Zdarzenie", "Event");
    public static string CtLogDetailLabel => T("&Treść zdarzenia:", "Text of the &event:");
    public static string CtLogDetailName => NameOf(CtLogDetailLabel);
    public static string CtLogExportCsv => T("Eksportuj &CSV…", "Export &CSV…");
    public static string CtLogExportCsvName => NameOf(CtLogExportCsv);
    public static string CtLogExportHtml => T("Eksportuj &HTML…", "Export &HTML…");
    public static string CtLogExportHtmlName => NameOf(CtLogExportHtml);
    public static string CtLogExportNote => T("Cały dziennik, nie tylko wyświetlone wpisy.", "The whole log, not only the entries shown.");
    public static string CtLogClear => T("&Wyczyść dziennik…", "Clear the lo&g…");
    public static string CtLogClearName => NameOf(CtLogClear);
    public static string CtLogSummary(int count) => T($"Zdarzenia: {count}.", $"Events: {count}.");
    public static string CtLogSummaryPartial(int shown, int total) => T($"Zdarzenia: {shown} z {total}.", $"Events: {shown} of {total}.");
    public static string CtLogEmpty => T("Brak zdarzeń spełniających te kryteria.", "No events match these filters.");
    public static string CtLogClearTitle => T("Wyczyścić dziennik Container Managera?", "Clear the Container Manager log?");
    public static string CtLogClearConfirm => T("Wszystkie zdarzenia wszystkich kontenerów zostaną usunięte. Tego nie można cofnąć; najpierw wyeksportuj dziennik, jeśli chcesz kopię.",
        "Every event of all containers will be removed. This cannot be undone; export the log first if you want a copy.");
    public static string CtLogClearButton => T("&Wyczyść dziennik", "Clear the lo&g");
    public static string CtLogCleared => T("Wyczyszczono dziennik.", "Log cleared.");
    public static string CtLogExported(string file) => T($"Wyeksportowano dziennik do pliku {file}.", $"Log exported to {file}.");
    public static string CtLogExporting => T("Eksportowanie…", "Exporting…");
    public static string CtLogExportFailed(string reason) => T($"Nie udało się wyeksportować: {reason}", $"Could not export: {reason}");
    public static string CtLogLevelText(string raw) => raw.ToLowerInvariant() switch
    {
        "info" or "information" => CtLogInfo,
        "warn" or "warning" => CtLogWarning,
        "err" or "error" => CtLogError,
        _ => raw,
    };

    // Terminal
    public static string CtTerminalTitle(string name) => T($"Terminal: {name}", $"Terminal: {name}");
    public static string CtTermHistoryLabel => T("&Historia poleceń i wynik:", "Command &history and output:");
    public static string CtTermHistoryName => NameOf(CtTermHistoryLabel);
    public static string CtTermInputLabel => T("&Polecenie:", "&Command:");
    public static string CtTermInputName => NameOf(CtTermInputLabel);
    public static string CtTermInputDescription => T("Enter wykonuje polecenie; wynik trafia do historii.", "Enter runs the command; the output goes to the history.");
    public static string CtTermStateLabel => T("S&tan:", "S&tatus:");
    public static string CtTermStateName => NameOf(CtTermStateLabel);
    public static string CtTermSend => T("&Wykonaj", "&Run");
    public static string CtTermSendName => Plain(CtTermSend);
    public static string CtTermInterrupt => T("&Zatrzymaj polecenie (Ctrl+C)", "&Stop command (Ctrl+C)");
    public static string CtTermInterruptName => Plain(CtTermInterrupt);
    public static string CtTermClear => T("Wy&czyść historię", "Clear &history");
    public static string CtTermClearName => Plain(CtTermClear);
    public static string CtTermCopy => T("&Kopiuj wynik", "&Copy output");
    public static string CtTermCopyName => Plain(CtTermCopy);
    public static string CtTermReopen => T("&Otwórz sesję ponownie", "Re&open the session");
    public static string CtTermReopenName => Plain(CtTermReopen);
    public static string CtTermCopied => T("Skopiowano wynik do schowka.", "Output copied to the clipboard.");
    public static string CtTermNothingToCopy => T("Nie ma nic do skopiowania.", "There is nothing to copy.");
    public static string CtTermCleared => T("Wyczyszczono historię.", "History cleared.");
    public static string CtTermSent(string line) => T($"Ty: {line}", $"You: {line}");
    public static string CtTermReceived => T("Terminal:", "Terminal:");
    public static string CtTermInterruptBlock => "Control-C";
    public static string CtTermPausedNote => T(
        "Odświeżanie historii wstrzymane. Polecenie w kontenerze działa dalej, a wynik jest zbierany.",
        "History refresh paused. The command in the container keeps running and its output is collected.");
    public static string CtTermPauseDescription => T(
        "Nie zatrzymuje polecenia; nowy wynik pojawi się po wznowieniu.",
        "Does not stop the command; new output appears after resuming.");

    // Truncation markers of the bounded terminal history
    public static string CtTermHistoryTrimmed => T(
        "[Usunięto starsze wiersze historii, aby ograniczyć zużycie pamięci.]",
        "[Older lines of the history were removed to limit memory use.]");
    public static string CtTermFrameDropped(long bytes) => T(
        $"[Pominięto zbyt duży fragment wyniku: {Math.Ceiling(bytes / 1024.0).ToString(System.Globalization.CultureInfo.CurrentCulture)} KB.]",
        $"[A too large part of the output was skipped: {Math.Ceiling(bytes / 1024.0).ToString(System.Globalization.CultureInfo.CurrentCulture)} KB.]");
    public static string CtTermStateIdle => T("Brak sesji.", "No session.");
    public static string CtTermStateOpening => T("Otwieranie sesji…", "Opening the session…");
    public static string CtTermStateRunning => T("Sesja otwarta. Wpisz polecenie i naciśnij Enter.", "Session open. Type a command and press Enter.");
    public static string CtTermStateExited => T("Polecenie się zakończyło. Sesja zakończona.", "The command ended. Session ended.");
    public static string CtTermStateClosed => T("Sesja zamknięta.", "Session closed.");
    public static string CtTermStateEndedRemotely => T(
        "NAS zakończył sesję: polecenie się zakończyło albo sesję zamknięto gdzie indziej.",
        "The NAS ended the session: the command ended, or the session was closed elsewhere.");
    public static string CtTermStateRunningUnconfirmed => T(
        "Sesja otwarta, ale echo może być włączone: polecenia mogą pojawiać się w wyniku dwukrotnie. Wpisz polecenie i naciśnij Enter.",
        "Session open, but echo may be on: commands may appear twice in the output. Type a command and press Enter.");
    public static string CtTermClosing => T("Kończenie sesji na NAS-ie…", "Ending the session on the NAS…");
    public static string CtTermCloseDescription => T(
        "Kończy sesję; procesy w tle w kontenerze mogą działać dalej.",
        "Ends the session; background processes in the container may keep running.");

    /// <summary>What happened to the NAS session, appended to the state of an ended session.</summary>
    public static string CtTermCleanup(TerminalCleanup cleanup) => cleanup.Outcome switch
    {
        TerminalCleanupOutcome.Deleted => T("Usunięto sesję z NAS-a.", "The session was deleted from the NAS."),
        TerminalCleanupOutcome.DeleteUnconfirmed => T(
            "NAS nie potwierdził usunięcia sesji.",
            "The NAS did not confirm deleting the session."),
        TerminalCleanupOutcome.DeleteNotSent => T(
            "Nie udało się poprosić o usunięcie sesji, bo połączenie z usługą terminala zostało przerwane.",
            "Deleting the session could not be requested because the connection to the terminal service was lost."),
        TerminalCleanupOutcome.HeldByAnotherClient => T(
            "Sesji nie usunięto, bo używa jej inny klient.", "The session was not deleted because another client is using it."),
        TerminalCleanupOutcome.NotIdentified => T(
            "Nie rozpoznano sesji utworzonej przez program, więc niczego nie podłączono ani nie usunięto.",
            "The session created by the program could not be identified, so nothing was attached or deleted."),
        _ => string.Empty,
    };

    public static string CtTermCleanupWarning(TerminalCleanup cleanup) => T(
        $"{CtTermCleanup(cleanup)} W kontenerze mogła zostać sesja terminala; zamkniesz ją w Container Managerze w DSM. Procesy w tle mogą działać dalej.",
        $"{CtTermCleanup(cleanup)} A terminal session may remain in the container; close it in Container Manager in DSM. Background processes may keep running.");
    /// <summary>
    /// The terminal (a WebSocket) has no certificate dialog of its own and "Otwórz sesję ponownie" sends no request that could
    /// show one, so a certificate that may be approved is accepted where the session asks: the container list, refreshed after the modal terminal
    /// window is closed. Nothing is added for a certificate that cannot be approved (another host or port, or a defect no exception covers).
    /// </summary>
    private static string CtTermCertificateHint(TerminalSnapshot s, bool rejectedInSession) => s.RejectedCertificate switch
    {
        { CanBeApproved: true } when rejectedInSession => " " + T(
            "Ten certyfikat odrzucono w tej sesji, więc program nie zapyta o niego ponownie. Aby go zweryfikować, zaloguj się ponownie.",
            "This certificate was rejected in this session, so the program does not ask about it again. To verify it, sign in again."),
        { CanBeApproved: true } => " " + T(
            "Jeśli ufasz temu certyfikatowi, zamknij okno terminala i odśwież listę kontenerów (F5). Po akceptacji certyfikatu otwórz terminal ponownie.",
            "If you trust this certificate, close the terminal window and refresh the container list (F5). After accepting the certificate, open the terminal again."),
        _ => string.Empty,
    };

    public static string CtTermStateFailed(string reason) => T($"Sesja nie powiodła się: {reason}", $"Session failed: {reason}");
    public static string CtTermEmpty => T("Brak sesji. Otwórz sesję, aby wykonywać polecenia.", "No session. Open one to run commands.");
    /// <param name="certificateRejectedInSession">True when the user rejected the terminal's certificate in this session, so no dialog asks again.</param>
    public static string CtTermError(TerminalSnapshot s, string container, bool certificateRejectedInSession = false) => s.Error switch
    {
        TerminalError.EnterRefused => T($"Usługa terminala odmówiła dostępu do {container}.", $"The terminal service refused {container}."),
        TerminalError.CreateFailed => T("Nie udało się otworzyć sesji w kontenerze.", "The session could not be opened in the container."),
        TerminalError.AnotherClientHoldsSession => T("Inny klient już zajmuje tę sesję.", "Another client already holds this session."),
        TerminalError.AmbiguousSession => T(
            "W kontenerze powstało naraz kilka nowych sesji i nie wiadomo, która jest Twoja. Żadnej nie podłączono ani nie usunięto. Spróbuj ponownie za chwilę.",
            "Several new sessions appeared in the container at once, so it is unknown which one is yours. None was attached or deleted. Try again in a moment."),
        TerminalError.SendQueueFull => T(
            "Za dużo danych czeka na wysłanie; polecenia nie wysłano. Spróbuj ponownie za chwilę.",
            "Too much data is waiting to be sent; the command was not sent. Try again in a moment."),
        TerminalError.ConnectionLost => s.ErrorDetail is { Length: > 0 } reason
            ? T($"Połączenie z usługą terminala zostało przerwane: {reason}", $"The connection to the terminal service was lost: {reason}")
            : T("Połączenie z usługą terminala zostało przerwane.", "The connection to the terminal service was lost."),
        TerminalError.AttachRefused => T("Kontener odmówił podłączenia sesji.", "The container refused to attach the session."),
        TerminalError.OpenTimeout => T("Usługa terminala nie odpowiedziała.", "The terminal service did not answer."),
        TerminalError.SendFailed => T($"Nie udało się wysłać polecenia: {s.ErrorDetail}", $"The command could not be sent: {s.ErrorDetail}"),
        TerminalError.AddressRefused => T(
            $"DSM odmówił terminala dla adresu „{s.ErrorDetail}”. Połącz się adresem, którego używasz w przeglądarce.",
            $"DSM refused the terminal for the address \"{s.ErrorDetail}\". Connect with the address you use in your browser."),
        TerminalError.CertificateRejected => T(
            $"Certyfikat serwera {s.ErrorDetail} został odrzucony. {CertProblemsSentence(s.CertificateProblems, s.ErrorDetail ?? string.Empty)} Identyfikator sesji nie został wysłany.",
            $"The certificate of {s.ErrorDetail} was rejected. {CertProblemsSentence(s.CertificateProblems, s.ErrorDetail ?? string.Empty)} The session ID was not sent.")
            + CtTermCertificateHint(s, certificateRejectedInSession),
        TerminalError.RouteRefused => T(
            $"Adres „{s.ErrorDetail}” nie należy do tego połączenia. Terminala nie otwarto, a identyfikatora sesji nie wysłano.",
            $"The address \"{s.ErrorDetail}\" does not belong to this connection. The terminal was not opened and the session ID was not sent."),
        _ => s.ErrorDetail ?? string.Empty,
    };
}
