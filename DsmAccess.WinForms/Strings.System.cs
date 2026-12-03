namespace DsmAccess.WinForms;

/// <summary>Strings of "System i pamięć masowa".</summary>
internal static partial class Strings
{
    public static string SysTitle => T("System i pamięć masowa", "System and storage");
    public static string SysSectionLabel => T("&Sekcja:", "&Section:");
    public static string SysSectionName => NameOf(SysSectionLabel);
    public static string SysSectionDescription => T("F5 odświeża dane.", "F5 refreshes the data.");
    public static string SysListLabel => T("&Dane sekcji:", "Section &data:");
    public static string SysDetailLabel => T("S&zczegóły:", "Deta&ils:");
    public static string SysDetailName => NameOf(SysDetailLabel);

    public static string SysRefresh => T("&Odśwież", "&Refresh");
    public static string SysRefreshName => Plain(SysRefresh);
    public static string SysPause => T("&Wstrzymaj odświeżanie", "&Pause refresh");
    public static string SysResume => T("&Wznów odświeżanie", "&Resume refresh");
    public static string SysResumeName => Plain(SysResume);
    public static string SysAutoOn(int seconds) => T($"Odświeżanie co {seconds} s.", $"Refreshing every {seconds} s.");
    public static string SysAutoOff => T("Odświeżanie wstrzymane.", "Refresh paused.");
    public static string SysLoading(string section) => T($"Wczytywanie: {section}…", $"Loading: {section}…");
    public static string SysLoadFailed(string reason) => T($"Nie udało się wczytać danych: {reason}", $"Could not load the data: {reason}");

    // Sections
    public static string SysSecInfo => T("Informacje o NAS-ie", "NAS information");
    public static string SysSecMonitor => T("Monitor zasobów", "Resource monitor");
    public static string SysSecServices => T("Usługi (grupy procesów)", "Services (process groups)");
    public static string SysSecProcesses => T("Procesy", "Processes");
    public static string SysSecConnections => T("Aktywne połączenia", "Active connections");
    public static string SysSecOpenFiles => T("Otwarte pliki", "Open files");
    public static string SysSecPools => T("Pule pamięci masowej", "Storage pools");
    public static string SysSecVolumes => T("Wolumeny", "Volumes");
    public static string SysSecDisks => T("Dyski fizyczne", "Physical disks");
    public static string SysSecExternal => T("Urządzenia zewnętrzne", "External devices");

    // Columns
    public static string SysColProperty => T("Właściwość", "Property");
    public static string SysColValue => T("Wartość", "Value");
    public static string SysColMetric => T("Wskaźnik", "Metric");
    public static string SysColService => T("Usługa", "Service");
    public static string SysColCpu => T("Procesor", "Processor");
    public static string SysColMemory => T("Pamięć", "Memory");
    public static string SysColProcesses => T("Procesy", "Processes");
    public static string SysColCpuTime => T("Czas procesora", "CPU time");
    public static string SysColRead => T("Odczyt", "Read");
    public static string SysColWrite => T("Zapis", "Write");
    public static string SysColProcess => T("Proces", "Process");
    public static string SysColAccount => T("Konto", "Account");
    public static string SysColProtocol => T("Protokół", "Protocol");
    public static string SysColAddress => T("Adres", "Address");
    public static string SysColResource => T("Zasób", "Resource");
    public static string SysColOpened => T("Otwarto", "Opened");
    public static string SysColClient => T("Klient", "Client");
    public static string SysColLocation => T("Lokalizacja", "Location");
    public static string SysColFile => T("Plik", "File");
    public static string SysColFolder => T("Folder", "Folder");
    public static string SysColHost => T("Host", "Host");
    public static string SysColName => T("Nazwa", "Name");
    public static string SysColState => T("Stan", "Status");
    public static string SysColRaid => T("Typ RAID", "RAID type");
    public static string SysColDisks => T("Dyski", "Disks");
    public static string SysColCapacity => T("Pojemność", "Capacity");
    public static string SysColFileSystem => T("System plików", "File system");
    public static string SysColSpace => T("Miejsce", "Space");
    public static string SysColUsage => T("Użycie", "Usage");
    public static string SysColOperation => T("Operacja", "Operation");
    public static string SysColSmart => T("Kondycja (SMART)", "Health (SMART)");
    public static string SysColTemperature => T("Temperatura", "Temperature");
    public static string SysColBadSectors => T("Uszkodzone sektory", "Bad sectors");
    public static string SysColConnection => T("Połączenie", "Connection");
    public static string SysColMaker => T("Producent", "Maker");
    public static string SysColModel => T("Model", "Model");

    // NAS information
    public static string SysInfoModel => T("Model", "Model");
    public static string SysInfoSerial => T("Numer seryjny", "Serial number");
    public static string SysInfoVersion => T("Wersja DSM", "DSM version");
    public static string SysInfoMemory => T("Pamięć", "Memory");
    public static string SysInfoUptime => T("Czas działania", "Uptime");
    public static string SysInfoTemperature => T("Temperatura", "Temperature");
    public static string SysInfoThermal => T("Stan termiczny", "Thermal status");
    public static string SysThermalNormal => T("Prawidłowy", "Normal");
    public static string SysThermalWarning => T("Ostrzeżenie: temperatura zbyt wysoka", "Warning: temperature too high");
    public static string SysMegabytes(long mb) => $"{mb} MB";
    public static string SysUptimeDays(long d, long h, long m) => T($"{d} d {h} godz. {m} min", $"{d} d {h} h {m} min");
    public static string SysUptimeHours(long h, long m) => T($"{h} godz. {m} min", $"{h} h {m} min");
    public static string SysUptimeMinutes(long m) => $"{m} min";
    public static string SysSummaryNas(string model, string version) => T($"{model}, {version}", $"{model}, {version}");

    // Resource monitor
    public static string SysMonCpu => T("Procesor: obciążenie", "Processor: load");
    public static string SysMonCpuDetail => T("Procesor: szczegóły", "Processor: detail");
    public static string SysMonLoad => T("Procesor: średnie obciążenie", "Processor: load average");
    public static string SysMonMemory => T("Pamięć: użycie", "Memory: usage");
    public static string SysMonMemoryDetail => T("Pamięć: szczegóły", "Memory: detail");
    public static string SysMonSwap => T("Pamięć: plik wymiany", "Memory: swap");
    public static string SysMonReceived => T("Sieć: odbieranie", "Network: receiving");
    public static string SysMonSent => T("Sieć: wysyłanie", "Network: sending");
    public static string SysMonDisk(string name) => T($"Dysk {name}", $"Disk {name}");
    public static string SysMonVolume(string name) => T($"Wolumen {name}", $"Volume {name}");
    public static string SysCpuUserSystem(long user, long system) => T($"użytkownik {user} %, system {system} %", $"user {user} %, system {system} %");
    public static string SysLoadAverage(string a, string b, string c) => T($"{a} (1 min), {b} (5 min), {c} (15 min)", $"{a} (1 min), {b} (5 min), {c} (15 min)");
    public static string SysValueOfTotal(string used, string total) => T($"{used} z {total}", $"{used} of {total}");
    public static string SysActivityWithUsage(string usage, string read, string write) => T($"{usage}, odczyt {read}, zapis {write}", $"{usage}, {read} read, {write} written");
    public static string SysActivity(string read, string write) => T($"odczyt {read}, zapis {write}", $"{read} read, {write} written");
    public static string SysSummaryResources(string cpu, string memory) => T($"Procesor {cpu}, pamięć {memory}", $"Processor {cpu}, memory {memory}");

    // Tasks
    public static string SysNoTerminate => T("Lista tylko do podglądu: DSM nie pozwala kończyć procesów ani usług.",
        "Read-only list: DSM offers no way to end processes or services.");
    public static string SysUnnamedProcess => T("Proces bez nazwy", "Unnamed process");
    public static string SysSummaryServices(int n) => T($"Usługi: {n}.", $"Services: {n}.");
    public static string SysSummaryProcesses(int shown, int total) => T($"Procesy: {shown} najbardziej obciążających z {total}. Ponad 100 % oznacza więcej niż jeden rdzeń.",
        $"Processes: the {shown} busiest of {total}. Above 100 % means more than one core.");

    // Connections
    public static string SysUnknownAccount => T("Nieznane konto", "Unknown account");
    public static string SysUnknownProtocol => T("Nieznany protokół", "Unknown protocol");
    public static string SysUnknownAddress => T("nieznany adres", "unknown address");
    public static string SysUnknownService => T("Nieznana usługa", "Unknown service");
    public static string SysSummaryConnections(int n) => T($"Otwarte połączenia: {n}.", $"Open connections: {n}.");
    public static string SysConnectionDetail(string who, string type, string from, string client, bool kickable) =>
        T($"Konto: {who}. Protokół: {type}. Adres: {from}. Klient: {client}. {(kickable ? "Sesję można rozłączyć." : "Tej sesji nie można rozłączyć.")}",
            $"Account: {who}. Protocol: {type}. Address: {from}. Client: {client}. {(kickable ? "This session can be disconnected." : "This session cannot be disconnected.")}");
    public static string SysDisconnect => T("&Rozłącz sesję…", "&Disconnect session…");
    public static string SysDisconnectName => NameOf(SysDisconnect);
    public static string SysNothingKickable => T("NAS nie pozwala rozłączyć zaznaczonych sesji.", "The NAS does not allow the selected sessions to be disconnected.");
    public static string SysDisconnectTitle(int n) => n == 1 ? T("Rozłączyć tę sesję?", "Disconnect this session?") : T($"Rozłączyć te sesje ({n})?", $"Disconnect these {n} sessions?");
    public static string SysDisconnectConfirm(int n, IReadOnlyList<string> accounts, string from, bool own)
    {
        var text = n == 1
            ? T($"Sesja użytkownika {accounts[0]} z adresu {from} zostanie zamknięta razem z trwającym transferem.",
                $"The session of {accounts[0]} from {from} will be closed together with any transfer in progress.")
            : T($"Te sesje zostaną zamknięte razem z trwającymi transferami. Konta: {string.Join(", ", accounts)}.",
                $"These sessions will be closed together with any transfer in progress. Accounts: {string.Join(", ", accounts)}.");
        return own ? text + " " + T("Może to być sesja tego programu; wtedy stracisz połączenie z NAS-em.", "It may be this program's own session; you would then lose the connection to the NAS.") : text;
    }

    public static string SysDisconnected(int n) => T($"Rozłączono sesje: {n}.", $"Sessions disconnected: {n}.");

    // Open files
    public static string SysOpenFilesNote => T("Kreska w kolumnie konta lub hosta oznacza usługę samego NAS-a. Lista tylko do odczytu.",
        "A dash in the account or host column means a service of the NAS itself. Read-only list.");
    public static string SysSummaryOpenFiles(int n) => T($"Otwarte pliki: {n}.", $"Open files: {n}.");
    public static string SysSummaryOpenFilesTruncated(int shown, int total) => T($"Pokazano {shown} z {total} otwartych plików.", $"{shown} of {total} open files shown.");

    // Storage
    public static string SysPoolName(int n) => T($"Pula pamięci {n}", $"Storage pool {n}");
    public static string SysVolumeName(int n) => T($"Wolumen {n}", $"Volume {n}");
    public static string SysRaidBasic => T("Podstawowy", "Basic");
    public static string SysUsedOfTotal(string used, string total) => T($"{used} z {total}", $"{used} used of {total}");
    public static string SysBadSectors(long n) => T($"Nieodwracalnie uszkodzone sektory: {n}", $"{n} uncorrectable sectors");
    public static string SysStatusNormal => T("Prawidłowy", "Normal");
    public static string SysStatusDegraded => T("Obniżona wydajność", "Degraded");
    public static string SysStatusRebuilding => T("Odbudowa", "Rebuilding");
    public static string SysStatusExpanding => T("Rozszerzanie", "Expanding");
    public static string SysStatusCritical => T("Krytyczny", "Critical");
    public static string SysStatusAttention => T("Wymaga uwagi", "Attention");
    public static string SysSummaryPools(int n) => T($"Pule pamięci: {n}.", $"Storage pools: {n}.");
    public static string SysSummaryVolumes(int n) => T($"Wolumeny: {n}.", $"Volumes: {n}.");
    public static string SysSummaryDisks(int n) => T($"Dyski: {n}.", $"Disks: {n}.");
    public static string SysDiskDetail(string name, string status, string smart, string temperature, long bad) =>
        T($"Dysk: {name}. Stan: {status}. Status SMART: {smart}. Temperatura: {temperature}. Nieodwracalnie uszkodzone sektory: {bad}.",
            $"Disk: {name}. Status: {status}. SMART status: {smart}. Temperature: {temperature}. Uncorrectable sectors: {bad}.");

    // External devices
    public static string SysEject => T("&Wysuń urządzenie", "&Eject device");
    public static string SysEjected(string name) => T($"Wysunięto {name}. Możesz je odłączyć.", $"{name} ejected. You can unplug it.");
    public static string SysNoDevices => T("Brak urządzeń zewnętrznych.", "No external devices.");
    public static string SysSummaryDevices(int n) => T($"Urządzenia zewnętrzne: {n}.", $"External devices: {n}.");
    public static string SysDeviceReady => T("Gotowe", "Ready");
    public static string SysDeviceFormatting => T("Formatowanie", "Formatting");
    public static string SysDeviceUnknown => T("Nieznany stan", "Unknown status");
    public static string SysDeviceOther(string status) => T($"Stan DSM: {status}", $"DSM status: {status}");
    public static string SysNoPartitions(string name) => T($"Urządzenie {name} nie ma czytelnej partycji.", $"{name} has no readable partition.");
    public static string SysPartitionsOf(string name) => T($"Partycje urządzenia {name}:", $"Partitions of {name}:");
    public static string SysPartitionLine(string name, string share, string fs, string used, string total) =>
        T($"{name}: folder udostępniony {share}, system plików {fs}, użyto {used} z {total}", $"{name}: shared folder {share}, file system {fs}, {used} used of {total}");
}
