namespace DsmAccess.WinForms;

/// <summary>Strings of "System i pamięć masowa".</summary>
internal static partial class Strings
{
    public static string SysTitle => L("SysTitle");
    public static string SysSectionLabel => L("SysSectionLabel");
    public static string SysSectionName => NameOf(SysSectionLabel);
    public static string SysSectionDescription => L("SysSectionDescription");
    public static string SysListLabel => L("SysListLabel");
    public static string SysDetailLabel => L("SysDetailLabel");
    public static string SysDetailName => NameOf(SysDetailLabel);

    public static string SysRefresh => L("SysRefresh");
    public static string SysRefreshName => Plain(SysRefresh);
    public static string SysPause => L("SysPause");
    public static string SysResume => L("SysResume");
    public static string SysResumeName => Plain(SysResume);
    public static string SysAutoOn(int seconds) => L("SysAutoOn", ("seconds", seconds));
    public static string SysAutoOff => L("SysAutoOff");
    public static string SysLoading(string section) => L("SysLoading", ("section", section));
    public static string SysLoadFailed(string reason) => L("SysLoadFailed", ("reason", reason));

    // Sections
    public static string SysSecInfo => L("SysSecInfo");
    public static string SysSecMonitor => L("SysSecMonitor");
    public static string SysSecServices => L("SysSecServices");
    public static string SysSecProcesses => L("SysSecProcesses");
    public static string SysSecConnections => L("SysSecConnections");
    public static string SysSecOpenFiles => L("SysSecOpenFiles");
    public static string SysSecPools => L("SysSecPools");
    public static string SysSecVolumes => L("SysSecVolumes");
    public static string SysSecDisks => L("SysSecDisks");
    public static string SysSecExternal => L("SysSecExternal");

    // Columns
    public static string SysColProperty => L("SysColProperty");
    public static string SysColValue => L("SysColValue");
    public static string SysColMetric => L("SysColMetric");
    public static string SysColService => L("SysColService");
    public static string SysColCpu => L("SysColCpu");
    public static string SysColMemory => L("SysColMemory");
    public static string SysColProcesses => L("SysColProcesses");
    public static string SysColCpuTime => L("SysColCpuTime");
    public static string SysColRead => L("SysColRead");
    public static string SysColWrite => L("SysColWrite");
    public static string SysColProcess => L("SysColProcess");
    public static string SysColAccount => L("SysColAccount");
    public static string SysColProtocol => L("SysColProtocol");
    public static string SysColAddress => L("SysColAddress");
    public static string SysColResource => L("SysColResource");
    public static string SysColOpened => L("SysColOpened");
    public static string SysColClient => L("SysColClient");
    public static string SysColLocation => L("SysColLocation");
    public static string SysColFile => L("SysColFile");
    public static string SysColFolder => L("SysColFolder");
    public static string SysColHost => L("SysColHost");
    public static string SysColName => L("SysColName");
    public static string SysColState => L("SysColState");
    public static string SysColRaid => L("SysColRaid");
    public static string SysColDisks => L("SysColDisks");
    public static string SysColCapacity => L("SysColCapacity");
    public static string SysColFileSystem => L("SysColFileSystem");
    public static string SysColSpace => L("SysColSpace");
    public static string SysColUsage => L("SysColUsage");
    public static string SysColOperation => L("SysColOperation");
    public static string SysColSmart => L("SysColSmart");
    public static string SysColTemperature => L("SysColTemperature");
    public static string SysColBadSectors => L("SysColBadSectors");
    public static string SysColConnection => L("SysColConnection");
    public static string SysColMaker => L("SysColMaker");
    public static string SysColModel => L("SysColModel");

    // NAS information
    public static string SysInfoModel => L("SysInfoModel");
    public static string SysInfoSerial => L("SysInfoSerial");
    public static string SysInfoVersion => L("SysInfoVersion");
    public static string SysInfoMemory => L("SysInfoMemory");
    public static string SysInfoUptime => L("SysInfoUptime");
    public static string SysInfoTemperature => L("SysInfoTemperature");
    public static string SysInfoThermal => L("SysInfoThermal");
    public static string SysThermalNormal => L("SysThermalNormal");
    public static string SysThermalWarning => L("SysThermalWarning");
    public static string SysMegabytes(long mb) => L("SysMegabytes", ("megabytes", mb));
    public static string SysUptimeDays(long d, long h, long m) => L("SysUptimeDays", ("days", d), ("hours", h), ("minutes", m));
    public static string SysUptimeHours(long h, long m) => L("SysUptimeHours", ("hours", h), ("minutes", m));
    public static string SysUptimeMinutes(long m) => L("SysUptimeMinutes", ("minutes", m));
    public static string SysSummaryNas(string model, string version) => L("SysSummaryNas", ("model", model), ("version", version));

    // Resource monitor
    public static string SysMonCpu => L("SysMonCpu");
    public static string SysMonCpuDetail => L("SysMonCpuDetail");
    public static string SysMonLoad => L("SysMonLoad");
    public static string SysMonMemory => L("SysMonMemory");
    public static string SysMonMemoryDetail => L("SysMonMemoryDetail");
    public static string SysMonSwap => L("SysMonSwap");
    public static string SysMonReceived => L("SysMonReceived");
    public static string SysMonSent => L("SysMonSent");
    public static string SysMonDisk(string name) => L("SysMonDisk", ("name", name));
    public static string SysMonVolume(string name) => L("SysMonVolume", ("name", name));
    public static string SysCpuUserSystem(long user, long system) => L("SysCpuUserSystem", ("user", user), ("system", system));
    public static string SysLoadAverage(string a, string b, string c) => L("SysLoadAverage", ("load1", a), ("load5", b), ("load15", c));
    public static string SysValueOfTotal(string used, string total) => L("SysValueOfTotal", ("used", used), ("total", total));
    public static string SysActivityWithUsage(string usage, string read, string write) => L("SysActivityWithUsage", ("usage", usage), ("read", read), ("write", write));
    public static string SysActivity(string read, string write) => L("SysActivity", ("read", read), ("write", write));
    public static string SysSummaryResources(string cpu, string memory) => L("SysSummaryResources", ("cpu", cpu), ("memory", memory));

    // Tasks
    public static string SysNoTerminate => L("SysNoTerminate");
    public static string SysUnnamedProcess => L("SysUnnamedProcess");
    public static string SysSummaryServices(int n) => L("SysSummaryServices", ("n", n));
    public static string SysSummaryProcesses(int shown, int total) => L("SysSummaryProcesses", ("shown", shown), ("total", total));

    // Connections
    public static string SysUnknownAccount => L("SysUnknownAccount");
    public static string SysUnknownProtocol => L("SysUnknownProtocol");
    public static string SysUnknownAddress => L("SysUnknownAddress");
    public static string SysUnknownService => L("SysUnknownService");
    public static string SysSummaryConnections(int n) => L("SysSummaryConnections", ("n", n));
    public static string SysConnectionDetail(string who, string type, string from, string client, bool kickable) =>
        kickable
            ? L("SysConnectionDetail.1", ("who", who), ("type", type), ("from", from), ("client", client))
            : L("SysConnectionDetail.2", ("who", who), ("type", type), ("from", from), ("client", client));
    public static string SysDisconnect => L("SysDisconnect");
    public static string SysDisconnectName => NameOf(SysDisconnect);
    public static string SysNothingKickable => L("SysNothingKickable");
    public static string SysDisconnectTitle(int n) => n == 1 ? L("SysDisconnectTitle.1") : L("SysDisconnectTitle.2", ("n", n));
    public static string SysDisconnectConfirm(int n, IReadOnlyList<string> accounts, string from, bool own)
    {
        var text = n == 1
            ? L("SysDisconnectConfirm.1", ("account", accounts[0]), ("from", from))
            : L("SysDisconnectConfirm.2", ("accounts", string.Join(", ", accounts)));
        return own ? text + " " + L("SysDisconnectConfirm.3") : text;
    }

    public static string SysDisconnected(int n) => L("SysDisconnected", ("n", n));

    // Open files
    public static string SysOpenFilesNote => L("SysOpenFilesNote");
    public static string SysSummaryOpenFiles(int n) => L("SysSummaryOpenFiles", ("n", n));
    public static string SysSummaryOpenFilesTruncated(int shown, int total) => L("SysSummaryOpenFilesTruncated", ("shown", shown), ("total", total));

    // Storage
    public static string SysPoolName(int n) => L("SysPoolName", ("n", n));
    public static string SysVolumeName(int n) => L("SysVolumeName", ("n", n));
    public static string SysRaidBasic => L("SysRaidBasic");
    public static string SysUsedOfTotal(string used, string total) => L("SysUsedOfTotal", ("used", used), ("total", total));
    public static string SysBadSectors(long n) => L("SysBadSectors", ("n", n));
    public static string SysStatusNormal => L("SysStatusNormal");
    public static string SysStatusDegraded => L("SysStatusDegraded");
    public static string SysStatusRebuilding => L("SysStatusRebuilding");
    public static string SysStatusExpanding => L("SysStatusExpanding");
    public static string SysStatusCritical => L("SysStatusCritical");
    public static string SysStatusAttention => L("SysStatusAttention");
    public static string SysSummaryPools(int n) => L("SysSummaryPools", ("n", n));
    public static string SysSummaryVolumes(int n) => L("SysSummaryVolumes", ("n", n));
    public static string SysSummaryDisks(int n) => L("SysSummaryDisks", ("n", n));
    public static string SysDiskDetail(string name, string status, string smart, string temperature, long bad) =>
        L("SysDiskDetail", ("name", name), ("status", status), ("smart", smart), ("temperature", temperature), ("bad", bad));

    // External devices
    public static string SysEject => L("SysEject");
    public static string SysEjected(string name) => L("SysEjected", ("name", name));
    public static string SysNoDevices => L("SysNoDevices");
    public static string SysSummaryDevices(int n) => L("SysSummaryDevices", ("n", n));
    public static string SysDeviceReady => L("SysDeviceReady");
    public static string SysDeviceFormatting => L("SysDeviceFormatting");
    public static string SysDeviceUnknown => L("SysDeviceUnknown");
    public static string SysDeviceOther(string status) => L("SysDeviceOther", ("status", status));
    public static string SysNoPartitions(string name) => L("SysNoPartitions", ("name", name));
    public static string SysPartitionsOf(string name) => L("SysPartitionsOf", ("name", name));
    public static string SysPartitionLine(string name, string share, string fs, string used, string total) =>
        L("SysPartitionLine", ("name", name), ("share", share), ("fileSystem", fs), ("used", used), ("total", total));
}
