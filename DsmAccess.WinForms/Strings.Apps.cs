using DsmAccess.Core.Common;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.Surveillance;
using DsmAccess.Core.VirtualMachines;

namespace DsmAccess.WinForms;

/// <summary>Strings shared by the application modules plus Download Station, Virtual Machine Manager and Surveillance Station.</summary>
internal static partial class Strings
{
    // ---- shared
    public static string ApAutoOn => T("Automatyczne odświeżanie wznowione.", "Automatic refresh resumed.");
    public static string ApAutoOff => T("Automatyczne odświeżanie wstrzymane.", "Automatic refresh paused.");
    public static string ApNothingSelected => T("Nic nie zaznaczono.", "Nothing is selected.");
    /// <summary>The search box filters the list already read from the NAS, nothing else (the filter scope is named).</summary>
    public static string ApSearchLabel(string what) => T($"&Szukaj na wczytanej liście ({what}):", $"&Search the loaded list ({what}):");
    public static string ApUnknown => T("nieznany", "unknown");

    /// <summary>A refresh failed while earlier data is still shown: the data is labelled with its read time, never presented as current.</summary>
    public static string ApStaleData(DateTimeOffset readAt, string reason) => T(
        $"Nie udało się odświeżyć danych: {reason} Dane pochodzą z odczytu o {Formatters.Date(readAt.LocalDateTime)} i mogą być nieaktualne.",
        $"Could not refresh the data: {reason} The data was read at {Formatters.Date(readAt.LocalDateTime)} and may be out of date.");

    public static string ApPausedSince(DateTimeOffset readAt) => T(
        $" Dane z odczytu o {Formatters.Date(readAt.LocalDateTime)}.", $" Data read at {Formatters.Date(readAt.LocalDateTime)}.");

    /// <summary>What the list does not show (empty when the NAS confirmed the whole list).</summary>
    public static string ApCompleteness(ListCompleteness completeness, int shown, long? total, int cap) => completeness switch
    {
        ListCompleteness.Incomplete when total is { } t && t > shown => T(
            $" Pokazano {shown} z {t} pozycji; lista jest niepełna.", $" {shown} of the {t} items are shown; the list is incomplete."),
        ListCompleteness.Incomplete => T(
            $" Pokazano pierwsze {shown} pozycji; NAS ma ich więcej, niż mieści lista ({cap}), więc jest niepełna.",
            $" The first {shown} items are shown; the NAS has more than the list holds ({cap}), so it is incomplete."),
        ListCompleteness.Unconfirmed => T(
            " NAS nie podał liczby pozycji; nie potwierdzono, że lista jest pełna.", " The NAS reported no total; the list is not confirmed to be complete."),
        _ => string.Empty,
    };

    /// <summary>The filter's effect, named only while a filter is typed.</summary>
    public static string ApFilterScope(string query, int shown, int loaded) => query.Length == 0
        ? string.Empty
        : T($" Wyszukiwanie „{query}”: {shown} z {loaded} wczytanych pozycji.", $" Search \"{query}\": {shown} of the {loaded} loaded items.");
    public static string ApUnnamed => T("(bez nazwy)", "(unnamed)");
    public static string ApYes => T("Tak", "Yes");
    public static string ApNo => T("Nie", "No");
    public static string ApCancelButton => T("&Anuluj", "&Cancel");
    public static string ApCancelButtonName => Plain(ApCancelButton);
    public static string ApClosePreview => T("&Zamknij podgląd", "&Close preview");
    public static string ApClosePreviewName => Plain(ApClosePreview);
    public static string ApSave => T("&Zapisz", "&Save");
    public static string ApSaveName => Plain(ApSave);
    public static string ApCreate => T("&Utwórz", "&Create");
    public static string ApCreateName => Plain(ApCreate);

    // ---- Download Station
    public static string DsTitle => "Download Station";
    public static string DsLoading => T("Wczytywanie pobrań…", "Loading downloads…");
    public static string DsSearchName => T("Szukaj", "Search");
    public static string DsSearchWhat => T("nazwa, stan, folder", "name, state, folder");
    public static string DsListLabel => T("&Pobrania:", "&Downloads:");
    public static string DsListName => NameOf(DsListLabel);
    public static string DsListDescription => T("Delete usuwa zaznaczone pobrania.", "Delete removes the selected downloads.");
    public static string DsColName => T("Nazwa", "Name");
    public static string DsColState => T("Stan", "State");
    public static string DsColProgress => T("Postęp", "Progress");
    public static string DsColSize => T("Rozmiar", "Size");
    public static string DsColDownRate => T("Szybkość pobierania", "Download rate");
    public static string DsColUpRate => T("Szybkość wysyłania", "Upload rate");
    public static string DsColDestination => T("Folder docelowy", "Destination");
    public static string DsAdd => T("&Dodaj pobranie…", "Add do&wnload…");
    public static string DsAddName => NameOf(DsAdd);
    public static string DsAddTorrent => T("Dodaj plik &torrent…", "Add &torrent file…");
    public static string DsAddTorrentName => NameOf(DsAddTorrent);
    public static string DsPause => T("Wstrzymaj po&branie", "Pa&use download");
    public static string DsPauseName => Plain(DsPause);
    public static string DsResume => T("Wznów pobra&nie", "R&esume download");
    public static string DsResumeName => Plain(DsResume);
    public static string DsDelete => T("&Usuń…", "Re&move…");
    public static string DsDeleteName => NameOf(DsDelete);
    public static string DsAddTitle => T("Dodaj pobranie", "Add download");
    public static string DsAddressLabel => T("&Adres pliku lub link magnet:", "File &address or magnet link:");
    public static string DsAddressName => NameOf(DsAddressLabel);
    public static string DsAddressHint => T("Na przykład https://example.com/plik lub magnet:?xt=…", "For example https://example.com/file or magnet:?xt=…");
    public static string DsDestinationLabel => T("&Folder docelowy (opcjonalnie):", "&Destination folder (optional):");
    public static string DsDestinationName => NameOf(DsDestinationLabel);
    public static string DsDestinationHint => T("Puste: domyślny folder Download Station.", "Empty: the Download Station default folder.");
    public static string DsNeedAddress => T("Wpisz adres pliku lub link magnet.", "Enter a file address or magnet link.");
    public static string DsAddOk => T("&Dodaj", "&Add");
    public static string DsAddOkName => Plain(DsAddOk);
    public static string DsTorrentTitle => T("Wybierz plik .torrent", "Choose a .torrent file");
    public static string DsTorrentFilter => T("Pliki torrent (*.torrent)|*.torrent|Wszystkie pliki (*.*)|*.*", "Torrent files (*.torrent)|*.torrent|All files (*.*)|*.*");
    public static string DsAdded => T("Dodano pobranie.", "Download added.");
    public static string DsTorrentAdded(string file) => T($"Dodano pobranie z pliku {file}.", $"Download added from {file}.");
    public static string DsPaused(int n) => T($"Wstrzymano pobrania: {n}.", $"Downloads paused: {n}.");
    public static string DsResumed(int n) => T($"Wznowiono pobrania: {n}.", $"Downloads resumed: {n}.");
    public static string DsRemoved(int n) => T($"Usunięto pobrania: {n}.", $"Downloads removed: {n}.");
    public static string DsDeleteTitle => T("Usunąć zaznaczone pobrania?", "Remove the selected downloads?");
    public static string DsDeleteMessage(int n) => T(
        $"Pobrania do usunięcia z Download Station: {n}. Pobrane już pliki zostaną.",
        $"Downloads to remove from Download Station: {n}. Files already downloaded stay.");
    public static string DsDeleteAction => T("&Usuń", "&Remove");
    public static string DsDeleteForceAction => T("Usuń i &oznacz jako ukończone", "Remove and mar&k as completed"); // U is "Usuń", C is "Cancel"
    public static string DsSummary(int total, int active) => T($"Pobrania: {total}, aktywne: {active}.", $"Downloads: {total}, active: {active}.");
    public static string DsNoDownloads => T("Brak pobrań. Dodaj adres, aby rozpocząć pobieranie.", "No downloads. Add an address to start a download.");
    public static string DsSpeeds(string down, string up) => T($"Szybkość pobierania: {down}, wysyłania: {up}.", $"Download rate: {down}, upload rate: {up}.");

    public static string DsStatus(string raw) => raw switch
    {
        "waiting" => T("Oczekuje", "Waiting"),
        "downloading" => T("Pobieranie", "Downloading"),
        "paused" => T("Wstrzymane", "Paused"),
        "finishing" => T("Kończenie", "Finishing"),
        "finished" => T("Ukończone", "Done"),
        "hash_checking" => T("Sprawdzanie", "Checking"),
        "seeding" => T("Udostępnianie", "Sharing"),
        "filehosting_waiting" => T("Oczekiwanie na host", "Waiting for host"),
        "extracting" => T("Rozpakowywanie", "Extracting"),
        "error" => T("Błąd", "Error"),
        _ => T("Nieznany", "Unknown"),
    };

    /// <summary>"downloaded of size"; an amount DSM did not report is "unknown", never 0.</summary>
    public static string DsSize(DownloadTask t)
    {
        var done = t.Downloaded is { } d ? FormatSize(d) : ApUnknown;
        return t.Size is > 0 and var size ? T($"{done} z {FormatSize(size)}", $"{done} of {FormatSize(size)}") : done;
    }

    /// <summary>A transfer rate: "unknown" when DSM did not report it, a dash for 0 (the macOS display), else the rate.</summary>
    public static string DsRate(long? bytesPerSecond) => bytesPerSecond switch
    {
        null => T("nieznana", "unknown"), // "szybkość" is feminine in Polish
        0 => Formatters.Dash,
        var rate => Formatters.BinaryRate(rate),
    };

    // ---- Virtual Machine Manager
    public static string VmTitle => T("Menedżer maszyn wirtualnych", "Virtual Machine Manager");
    public static string VmLoading => T("Wczytywanie maszyn wirtualnych…", "Loading virtual machines…");
    public static string VmSearchName => T("Szukaj", "Search");
    public static string VmSearchWhat => T("nazwa, stan, opis, magazyn", "name, state, description, storage");
    public static string VmListLabel => T("Maszyny wi&rtualne:", "&Virtual machines:");
    public static string VmListName => NameOf(VmListLabel);
    public static string VmListDescription => T("Enter pokazuje informacje o maszynie.", "Enter shows the machine information.");
    public static string VmColName => T("Nazwa", "Name");
    public static string VmColState => T("Stan", "State");
    public static string VmColCpu => T("Procesory wirtualne", "Virtual processors");
    public static string VmColMemory => T("Pamięć", "Memory");
    public static string VmColIp => T("Adres IP", "IP address");
    public static string VmColStorage => T("Magazyn", "Storage");
    public static string VmColAutoStart => T("Autostart", "Auto-start");
    public static string VmColDescription => T("Opis", "Description");
    public static string VmStart => T("&Uruchom", "Po&wer on");
    public static string VmStartName => Plain(VmStart);
    public static string VmShutdown => T("Zamknij s&ystem", "Shut &down (ACPI)");
    public static string VmShutdownName => Plain(VmShutdown);
    public static string VmForceOff => T("&Wymuś wyłączenie…", "&Force off…");
    public static string VmForceOffName => NameOf(VmForceOff);
    public static string VmRestart => T("Uruchom po&nownie", "&Restart");
    public static string VmRestartName => Plain(VmRestart);
    public static string VmRestartDescription => T("Zamyka system przez ACPI, czeka na zatrzymanie i uruchamia maszynę ponownie.",
        "Shuts down through ACPI, waits for the stop and starts the machine again.");
    public static string VmInfo => T("&Informacje…", "&Information…");
    public static string VmInfoName => NameOf(VmInfo);
    public static string VmForceTitle => T("Wymusić wyłączenie maszyny?", "Force this machine to power off?");
    public static string VmForceMessage(string name) => T(
        $"Maszyna „{name}” zostanie wyłączona bez zamknięcia systemu operacyjnego. Dane mogą zostać utracone.",
        $"\"{name}\" will be powered off without shutting down its operating system. Data may be lost.");
    public static string VmForceAction(string name) => T($"&Wymuś wyłączenie: {name}", $"&Force {name} to power off");
    public static string VmStartRequested(string n) => T($"Zażądano uruchomienia: {n}.", $"Start requested for {n}.");
    public static string VmShutdownRequested(string n) => T($"Zażądano zamknięcia systemu: {n}.", $"Graceful shutdown requested for {n}.");
    public static string VmForceRequested(string n) => T($"Zażądano wymuszonego wyłączenia: {n}.", $"Forced power off requested for {n}.");
    public static string VmRestarted(string n) => T($"Uruchomiono ponownie: {n}.", $"Restarted: {n}.");
    public static string VmRestartTimeout(string n) => T(
        $"Maszyna „{n}” nie zatrzymała się w 3 minuty i nie została uruchomiona ponownie. W razie potrzeby użyj „Wymuś wyłączenie”.",
        $"\"{n}\" did not stop within 3 minutes and was not started again. Use \"Force off\" if needed.");
    public static string VmSummary(int total, int running) => T($"Maszyny wirtualne: {total}, uruchomione: {running}.", $"Virtual machines: {total}, running: {running}.");
    public static string VmListRefused => T(
        "Virtual Machine Manager nie podał listy maszyn (kod 402). Jeśli nie był jeszcze skonfigurowany, otwórz go w DSM i dokończ pierwsze uruchomienie.",
        "Virtual Machine Manager did not return the list of machines (code 402). If it has not been set up yet, open it in DSM and finish its first start.");
    public static string VmNoMachines => T("Brak maszyn wirtualnych. Utwórz maszynę w Virtual Machine Manager.",
        "No virtual machines. Create one in Virtual Machine Manager.");
    public static string VmInfoTitle(string name) => T($"Informacje: {name}", $"Information for {name}");
    public static string VmInfoLabel => T("&Szczegóły:", "&Details:");

    public static string VmStatus(string raw) => raw switch
    {
        "running" => T("Działa", "Running"),
        "shutdown" => T("Zatrzymana", "Stopped"),
        "booting" => T("Uruchamianie", "Starting"),
        "shutting_down" => T("Zatrzymywanie", "Stopping"),
        "inaccessible" => T("Niedostępna", "Unreachable"),
        "moving" => T("Przenoszenie", "Moving"),
        "stor_migrating" => T("Migracja magazynu", "Migrating storage"),
        "creating" => T("Tworzenie", "Creating"),
        "importing" => T("Importowanie", "Importing"),
        "preparing" => T("Przygotowywanie", "Preparing"),
        "ha_standby" => T("Przełączenie awaryjne wysokiej dostępności", "High-availability failover"),
        "crashed" => T("Nieoczekiwane zatrzymanie", "Unexpected shutdown"),
        _ => T("Nieznany", "Unknown"),
    };

    public static string VmDetails(VirtualMachine v)
    {
        var lines = new List<string>
        {
            T($"Nazwa: {v.Name}", $"Name: {v.Name}"),
            T($"Stan: {VmStatus(v.Status)}", $"State: {VmStatus(v.Status)}"),
        };
        if (!string.IsNullOrWhiteSpace(v.Description))
        {
            lines.Add(T($"Opis: {v.Description}", $"Description: {v.Description}"));
        }

        lines.Add(T($"Autostart: {(v.AutoRun ? ApYes : ApNo)}", $"Auto-start: {(v.AutoRun ? ApYes : ApNo)}"));
        lines.Add(T($"Procesory wirtualne: {Formatters.OrDash(v.VCpuCount > 0 ? v.VCpuCount.ToString() : null)}", $"Virtual processors: {Formatters.OrDash(v.VCpuCount > 0 ? v.VCpuCount.ToString() : null)}"));
        lines.Add(T($"Pamięć: {Formatters.BinaryBytes(v.MemoryBytes)}", $"Memory: {Formatters.BinaryBytes(v.MemoryBytes)}"));
        lines.Add(T($"Adres IP: {Formatters.OrDash(v.IpAddress)}", $"IP address: {Formatters.OrDash(v.IpAddress)}"));
        lines.Add(T($"Magazyn: {Formatters.OrDash(v.StorageName)}", $"Storage: {Formatters.OrDash(v.StorageName)}"));
        lines.Add(T($"Dyski wirtualne: {v.Disks.Count}", $"Virtual disks: {v.Disks.Count}"));
        lines.Add(T($"Interfejsy sieciowe: {v.Interfaces.Count}", $"Network interfaces: {v.Interfaces.Count}"));
        for (var i = 0; i < v.Disks.Count; i++)
        {
            var d = v.Disks[i];
            var size = d.SizeBytes is { } b ? FormatSize(b) : T("nieznany rozmiar", "unknown size");
            lines.Add(T($"Dysk {d.Name ?? $"Dysk {i + 1}"}: {size}", $"Disk {d.Name ?? $"Disk {i + 1}"}: {size}"));
        }

        for (var i = 0; i < v.Interfaces.Count; i++)
        {
            var n = v.Interfaces[i];
            lines.Add(T($"Interfejs {n.NetworkName ?? $"Interfejs {i + 1}"}: {n.Mac ?? "nieznany adres"}", $"Interface {n.NetworkName ?? $"Interface {i + 1}"}: {n.Mac ?? "unknown address"}"));
        }

        return string.Join("\r\n", lines);
    }

    // ---- Surveillance Station
    public static string SvTitle => "Surveillance Station";
    public static string SvLoading => T("Wczytywanie kamer…", "Loading cameras…");
    public static string SvSearchName => T("Szukaj", "Search");
    public static string SvSearchWhat => T("nazwa, IP, producent, model", "name, IP, manufacturer, model");
    public static string SvListLabel => T("&Kamery:", "Ca&meras:");
    public static string SvListName => NameOf(SvListLabel);
    public static string SvListDescription => T("Enter pokazuje zrzut z kamery.", "Enter shows the camera snapshot.");
    public static string SvColName => T("Nazwa", "Name");
    public static string SvColState => T("Stan połączenia", "Connection state");
    public static string SvColRecording => T("Nagrywanie", "Recording");
    public static string SvColEnabled => T("Włączona", "Enabled");
    public static string SvColAddress => T("Adres IP", "IP address");
    public static string SvColVendor => T("Producent", "Manufacturer");
    public static string SvColModel => T("Model", "Model");
    public static string SvColResolution => T("Rozdzielczość", "Resolution");
    public static string SvColCodec => T("Kodek", "Codec");
    public static string SvEnable => T("Włącz kam&erę", "&Enable camera");
    public static string SvEnableName => Plain(SvEnable);
    public static string SvDisable => T("Wy&łącz kamerę…", "&Disable camera…");
    public static string SvDisableName => NameOf(SvDisable);
    public static string SvStartRec => T("&Rozpocznij nagrywanie", "Start &recording");
    public static string SvStartRecName => Plain(SvStartRec);
    public static string SvStopRec => T("&Zatrzymaj nagrywanie", "Stop re&cording");
    public static string SvStopRecName => Plain(SvStopRec);
    public static string SvSnapshot => T("&Zrzut z kamery…", "S&napshot…");
    public static string SvSnapshotName => NameOf(SvSnapshot);
    public static string SvDisableTitle => T("Wyłączyć zaznaczone kamery?", "Disable the selected cameras?");
    public static string SvDisableMessage(int n) => T(
        $"Kamery do wyłączenia: {n}. Przestaną nagrywać i będą niedostępne, dopóki ich nie włączysz.",
        $"Cameras to disable: {n}. They stop recording and stay unavailable until you enable them.");
    public static string SvDisableAction => T("&Wyłącz", "&Disable");
    public static string SvEnabledOk(int n) => T($"Włączono kamery: {n}.", $"Cameras enabled: {n}.");
    public static string SvDisabledOk(int n) => T($"Wyłączono kamery: {n}.", $"Cameras disabled: {n}.");
    public static string SvRecStarted(string n) => T($"Rozpoczęto nagrywanie: {n}.", $"Recording started: {n}.");
    public static string SvRecStopped(string n) => T($"Zatrzymano nagrywanie: {n}.", $"Recording stopped: {n}.");
    public static string SvSummary(int total, int available) => T($"Kamery: {total}, dostępne: {available}.", $"Cameras: {total}, available: {available}.");
    public static string SvNoCameras => T("Brak kamer. Dodaj kamerę w Surveillance Station.", "No cameras. Add one in Surveillance Station.");
    public static string SvRecordingUnknown => T("brak danych", "unknown");
    public static string SvRecordingOn => T("Nagrywa", "Recording");
    public static string SvRecordingOff => T("Nie nagrywa", "Not recording");

    public static string SvStatus(int code) => code switch
    {
        1 => T("Normalny", "Normal"),
        2 => T("Usunięta", "Deleted"),
        3 => T("Rozłączona", "Disconnected"),
        4 => T("Niedostępna", "Unavailable"),
        5 => T("Gotowa", "Ready"),
        6 => T("Nieosiągalna", "Unreachable"),
        7 => T("Wyłączona", "Disabled"),
        8 => T("Nierozpoznana", "Unrecognized"),
        9 => T("Konfiguracja", "Configuration"),
        10 => T("Serwer rozłączony", "Server disconnected"),
        11 => T("Migracja", "Migrating"),
        13 => T("Usunięto magazyn", "Storage removed"),
        14 => T("Zatrzymywanie", "Stopping"),
        15 => T("Historia połączeń niedostępna", "Connection history unavailable"),
        16 => T("Brak autoryzacji", "Unauthorized"),
        17 => T("Błąd RTSP", "RTSP error"),
        18 => T("Brak obrazu", "No video"),
        _ => T("Nieznany", "Unknown"),
    };

    public static string SvSnapshotTitle(string name) => T($"Zrzut z kamery: {name}", $"Snapshot from camera: {name}");
    public static string SvSnapshotImageName(string name) => T($"Bieżący zrzut z kamery {name}", $"Current snapshot from camera {name}");
    public static string SvSnapshotInfoLabel => T("&Informacje o kamerze:", "Camera &information:");
    public static string SvSnapshotInfoName => NameOf(SvSnapshotInfoLabel);
    public static string SvSnapshotLoading => T("Pobieranie zrzutu…", "Loading snapshot…");
    public static string SvSnapshotLoaded(string n) => T($"Pobrano zrzut z kamery {n}.", $"Snapshot loaded for {n}.");
    public static string SvSnapshotFailed(string r) => T($"Nie udało się pobrać zrzutu: {r}", $"Could not load the snapshot: {r}");
    public static string SvSnapshotNone => T("Brak zrzutu. Odśwież, aby poprosić kamerę o obraz.", "No snapshot. Refresh to request an image from the camera.");
    public static string SvSnapshotRefresh => T("&Odśwież zrzut", "&Refresh snapshot");
    public static string SvSnapshotRefreshName => Plain(SvSnapshotRefresh);
    public static string SvSnapshotSave => T("&Zapisz zrzut…", "&Save snapshot…");
    public static string SvSnapshotSaveName => NameOf(SvSnapshotSave);
    public static string SvSaveFilter => T("Obraz JPEG (*.jpg)|*.jpg", "JPEG image (*.jpg)|*.jpg");
    public static string SvSaved(string path) => T($"Zapisano zrzut: {path}", $"Snapshot saved: {path}");

    public static string SvDetails(SurveillanceCamera c)
    {
        var lines = new List<string>
        {
            T($"Nazwa: {c.Name}", $"Name: {c.Name}"),
            T($"Stan połączenia: {SvStatus(c.Status)}", $"Connection state: {SvStatus(c.Status)}"),
            T($"Włączona: {(c.Enabled ? ApYes : ApNo)}", $"Enabled: {(c.Enabled ? ApYes : ApNo)}"),
            T($"Nagrywanie: {Recording(c)}", $"Recording: {Recording(c)}"),
        };
        if (c.AddressWithPort is { } a)
        {
            lines.Add(T($"Adres: {a}", $"Address: {a}"));
        }

        if (c.Vendor is { } v)
        {
            lines.Add(T($"Producent: {v}", $"Manufacturer: {v}"));
        }

        if (c.Model is { } m)
        {
            lines.Add($"Model: {m}");
        }

        if (c.Resolution is { } r)
        {
            lines.Add(T($"Rozdzielczość: {r}", $"Resolution: {r}"));
        }

        if (c.FramesPerSecond is { } f)
        {
            lines.Add(T($"Liczba klatek na sekundę: {f}", $"Frame rate: {f} frames per second"));
        }

        if (SurveillanceCamera.CodecName(c.VideoCodec) is { } codec)
        {
            lines.Add(T($"Kodek: {codec}", $"Codec: {codec}"));
        }

        return string.Join("\r\n", lines);
    }

    public static string Recording(SurveillanceCamera c) => c.Recording is { } r ? r ? SvRecordingOn : SvRecordingOff : SvRecordingUnknown;
}
