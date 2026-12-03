using System.Globalization;
using System.Text.Json;

namespace DsmAccess.Core.SystemStorage;

/// <summary>SYNO.DSM.Info getinfo.</summary>
public sealed record NasInfo(string Model, string Serial, string VersionString, long? RamMb, long? UptimeSeconds, long? TemperatureC, bool? TemperatureWarn)
{
    internal static NasInfo Parse(JsonElement data) => new(
        Flex.String(data, "model") ?? string.Empty,
        Flex.String(data, "serial") ?? string.Empty,
        Flex.String(data, "version_string") ?? string.Empty,
        Flex.Long(data, "ram"),
        Flex.Long(data, "uptime"),
        Flex.Long(data, "temperature"),
        Flex.Bool(data, "temperature_warn"));
}

public sealed record DeviceActivity(string Name, double? Utilization, long? ReadBytesPerSecond, long? WriteBytesPerSecond);

/// <summary>SYNO.Core.System.Utilization get. Every value may be missing.</summary>
public sealed record ResourceUsage(
    int? CpuPercent,
    long? UserLoad,
    long? SystemLoad,
    double? Load1,
    double? Load5,
    double? Load15,
    long? MemoryPercent,
    long? MemoryTotalKiB,
    long? MemoryUsedKiB,
    long? SwapPercent,
    long? NetworkReceivedBytes,
    long? NetworkSentBytes,
    IReadOnlyList<DeviceActivity> Disks,
    IReadOnlyList<DeviceActivity> Volumes)
{
    internal static ResourceUsage Parse(JsonElement data)
    {
        int? cpu = null;
        long? user = null, system = null;
        double? l1 = null, l5 = null, l15 = null;
        if (data.TryGetProperty("cpu", out var c) && c.ValueKind == JsonValueKind.Object)
        {
            user = Flex.Long(c, "user_load");
            system = Flex.Long(c, "system_load");
            var parts = new[] { user, system, Flex.Long(c, "other_load") }.Where(v => v is >= 0 and <= 100).Select(v => v!.Value).ToList();
            cpu = parts.Count == 0 ? null : (int)Math.Min(100, parts.Sum());
            l1 = Flex.Double(c, "1min_load") / 100;
            l5 = Flex.Double(c, "5min_load") / 100;
            l15 = Flex.Double(c, "15min_load") / 100;
        }

        long? memPct = null, total = null, used = null, swap = null;
        if (data.TryGetProperty("memory", out var m) && m.ValueKind == JsonValueKind.Object)
        {
            memPct = Flex.Long(m, "real_usage");
            total = Flex.Long(m, "total_real");
            swap = Flex.Long(m, "swap_usage");
            if (total is { } t && Flex.Long(m, "avail_real") is { } avail)
            {
                // DSM's own definition: cache and buffers do not count as used.
                var u = t - avail - (Flex.Long(m, "cached") ?? 0) - (Flex.Long(m, "buffer") ?? 0);
                used = u >= 0 ? u : null;
            }
        }

        long? rx = null, tx = null;
        if (data.TryGetProperty("network", out var n) && n.ValueKind == JsonValueKind.Array)
        {
            JsonElement? pick = null;
            foreach (var item in n.EnumerateArray())
            {
                pick ??= item;
                if (Flex.String(item, "device") == "total")
                {
                    pick = item;
                    break;
                }
            }

            if (pick is { } p)
            {
                rx = Flex.Long(p, "rx");
                tx = Flex.Long(p, "tx");
            }
        }

        return new ResourceUsage(cpu, user, system, l1, l5, l15, memPct, total, used, swap, rx, tx,
            Activity(data, "disk", "disk"), Activity(data, "space", "volume"));
    }

    private static List<DeviceActivity> Activity(JsonElement data, string block, string listKey)
    {
        var result = new List<DeviceActivity>();
        if (!data.TryGetProperty(block, out var b) || b.ValueKind != JsonValueKind.Object || !b.TryGetProperty(listKey, out var list) || list.ValueKind != JsonValueKind.Array)
        {
            return result;
        }

        foreach (var d in list.EnumerateArray())
        {
            var name = Flex.String(d, "display_name") ?? Flex.String(d, "device") ?? string.Empty;
            if (name.Length == 0 || name == "total")
            {
                continue;
            }

            result.Add(new DeviceActivity(name, Flex.Double(d, "utilization"), Flex.Long(d, "read_byte"), Flex.Long(d, "write_byte")));
        }

        return result;
    }
}

public sealed record NasProcess(string Id, string Name, long? CpuPercent, long? MemoryKiB);

/// <summary>An entry of SYNO.Core.System.ProcessGroup list: one systemd slice.</summary>
public sealed record ProcessGroup(string Id, string DisplayName, double? CpuPercent, double? CpuTimeSeconds, long? MemoryBytes, long? ReadBytesPerSecond, long? WriteBytesPerSecond, int ProcessCount)
{
    /// <summary>"storage_pool:raid_process" becomes "Raid process"; names without ':' or '_' are kept.</summary>
    public static string Readable(string raw)
    {
        if (!raw.Contains(':') && !raw.Contains('_'))
        {
            return raw;
        }

        var part = raw[(raw.LastIndexOf(':') + 1)..].Replace('_', ' ');
        return part.Length == 0 ? raw : char.ToUpperInvariant(part[0]) + part[1..];
    }
}

/// <summary>An open session of SYNO.Core.CurrentConnection.</summary>
public sealed record NasConnection(string? Who, string? From, string? Type, string? Resource, DateTime? Opened, bool CanBeKicked, long? Pid, string? DeviceId, string? Client, string? Location)
{
    public string Id => string.Join('|', new[] { Who, From, Type, Opened?.ToString("s", CultureInfo.InvariantCulture), DeviceId }.Where(s => !string.IsNullOrEmpty(s)));

    public bool IsWebSession => Type == "HTTP/HTTPS";

    public bool IsKickable => CanBeKicked && !string.IsNullOrEmpty(Who) && !string.IsNullOrEmpty(From) && (IsWebSession || (Pid is not null && Type is not null));

    internal static NasConnection Parse(JsonElement item)
    {
        DateTime? opened = null;
        if (Flex.String(item, "time") is { } text
            && DateTime.TryParseExact(text, ["yyyy/MM/dd HH:mm:ss", "yyyy/M/d H:m:s"], CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var parsed))
        {
            opened = parsed;
        }

        static string? NonEmpty(string? v) => string.IsNullOrWhiteSpace(v) ? null : v;
        return new NasConnection(
            NonEmpty(Flex.String(item, "who")), NonEmpty(Flex.String(item, "from")), NonEmpty(Flex.String(item, "type")),
            NonEmpty(Flex.String(item, "descr")), opened, Flex.Bool(item, "can_be_kicked") == true, Flex.Long(item, "pid"),
            NonEmpty(Flex.String(item, "did")), NonEmpty(Flex.String(item, "user_agent")), NonEmpty(Flex.String(item, "location")));
    }
}

public sealed record OpenedFile(string Id, string Name, string? Folder, string? Service, string? User, string? Host)
{
    internal static OpenedFile Parse(JsonElement item)
    {
        static string? Clean(string? v) => string.IsNullOrWhiteSpace(v) || v == "-" ? null : v;
        var path = Flex.String(item, "path") ?? string.Empty;
        var slash = path.LastIndexOf('/');
        var folder = slash > 0 ? path[..slash] : null;
        var name = Flex.String(item, "filename");
        if (string.IsNullOrEmpty(name))
        {
            name = slash >= 0 ? path[(slash + 1)..] : path;
        }

        return new OpenedFile(Clean(Flex.String(item, "pid")) + "|" + path, name!, folder, Clean(Flex.String(item, "service")),
            Clean(Flex.String(item, "user")), Clean(Flex.String(item, "host")));
    }
}

public sealed record OpenedFilesPage(IReadOnlyList<OpenedFile> Files, int Total);

public sealed record StoragePool(string Id, int? Number, string? Description, string? DeviceType, string? Status, int DiskCount, long? TotalBytes);

public sealed record StorageVolume(string Id, int? Number, string? Status, string? FileSystem, long? TotalBytes, long? UsedBytes, string? Path, string? ProgressStep, int? ProgressPercent)
{
    public int? UsagePercent => TotalBytes is > 0 && UsedBytes is >= 0 && UsedBytes <= TotalBytes ? (int)Math.Round((double)UsedBytes.Value / TotalBytes.Value * 100) : null;
}

public sealed record StorageDisk(string Id, string? Name, string? Model, string? Status, string? SmartStatus, long? TemperatureC, long? SizeBytes, long? UncorrectableSectors, int Order)
{
    public string DisplayName
    {
        get
        {
            var parts = new[] { Name?.Trim(), Model?.Trim() }.Where(s => !string.IsNullOrEmpty(s)).ToList();
            return parts.Count == 0 ? Id : string.Join(" — ", parts);
        }
    }

    /// <summary>The SMART verdict wins over the generic disk status.</summary>
    public string? Health => string.IsNullOrEmpty(SmartStatus) ? Status : SmartStatus;
}

public sealed record StorageInfo(IReadOnlyList<StoragePool> Pools, IReadOnlyList<StorageVolume> Volumes, IReadOnlyList<StorageDisk> Disks)
{
    internal static StorageInfo Parse(JsonElement data)
    {
        var pools = new List<StoragePool>();
        var volumes = new List<StorageVolume>();
        var disks = new List<StorageDisk>();

        foreach (var p in Items(data, "storagePools"))
        {
            if (Flex.String(p, "id") is not { Length: > 0 } id)
            {
                continue;
            }

            var members = p.TryGetProperty("disks", out var d) && d.ValueKind == JsonValueKind.Array ? d.GetArrayLength() : 0;
            pools.Add(new StoragePool(id, Flex.Int(p, "num_id"), Flex.String(p, "desc"), Flex.String(p, "device_type"), Flex.String(p, "status"), members, SizeOf(p, "total")));
        }

        foreach (var v in Items(data, "volumes"))
        {
            if (Flex.String(v, "id") is not { Length: > 0 } id)
            {
                continue;
            }

            string? step = null;
            int? percent = null;
            if (v.TryGetProperty("progress", out var pr) && pr.ValueKind == JsonValueKind.Object)
            {
                step = Flex.String(pr, "step");
                percent = Flex.Long(pr, "percent") is >= 0 and <= 100 and var pc ? (int)pc : null;
            }

            volumes.Add(new StorageVolume(id, Flex.Int(v, "num_id"), Flex.String(v, "status"), Flex.String(v, "fs_type"),
                SizeOf(v, "total"), SizeOf(v, "used"), Flex.String(v, "vol_path"), step, percent));
        }

        foreach (var k in Items(data, "disks"))
        {
            if (Flex.String(k, "id") is not { Length: > 0 } id)
            {
                continue;
            }

            var order = Flex.Int(k, "order") ?? Flex.Int(k, "num_id") ?? int.MaxValue;
            disks.Add(new StorageDisk(id, Flex.String(k, "name"), Flex.String(k, "model"), Flex.String(k, "status"), Flex.String(k, "smart_status"),
                Flex.Long(k, "temp"), Flex.Long(k, "size_total"), Flex.Long(k, "unc"), order));
        }

        return new StorageInfo(
            pools.OrderBy(p => p.Number ?? int.MaxValue).ToList(),
            volumes.OrderBy(v => v.Id, StringComparer.OrdinalIgnoreCase).ToList(),
            disks.OrderBy(k => k.Order).ThenBy(k => k.Id, StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static long? SizeOf(JsonElement element, string key)
    {
        if (!element.TryGetProperty("size", out var size) || size.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return Flex.Long(size, key) is >= 0 and var v ? v : null;
    }

    private static IEnumerable<JsonElement> Items(JsonElement data, string name) =>
        data.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array ? array.EnumerateArray() : [];
}

public enum ExternalConnection { Usb, ESata }

public sealed record ExternalPartition(string Name, string? ShareName, string? FileSystem, long? TotalMb, long? UsedMb);

public sealed record ExternalDevice(string Id, string? Title, string? Producer, string? Product, string Status, long? TotalMb, bool Formattable, ExternalConnection Connection, IReadOnlyList<ExternalPartition> Partitions)
{
    public string DisplayName => string.IsNullOrEmpty(Title) ? Id : Title;

    /// <summary>Synology spells it "formating".</summary>
    public bool IsFormatting => Status.Equals("formating", StringComparison.OrdinalIgnoreCase);

    internal static ExternalDevice? Parse(JsonElement item, ExternalConnection connection)
    {
        static string? NonEmpty(string? v) => string.IsNullOrWhiteSpace(v) ? null : v;
        if (NonEmpty(Flex.String(item, "dev_id")) is not { } id)
        {
            return null;
        }

        var partitions = new List<ExternalPartition>();
        if (item.TryGetProperty("partitions", out var parts) && parts.ValueKind == JsonValueKind.Array)
        {
            foreach (var p in parts.EnumerateArray())
            {
                if (NonEmpty(Flex.String(p, "name_id")) is { } name)
                {
                    partitions.Add(new ExternalPartition(NonEmpty(Flex.String(p, "partition_title")) ?? name, NonEmpty(Flex.String(p, "share_name")),
                        NonEmpty(Flex.String(p, "filesystem")), Flex.Long(p, "total_size_mb"), Flex.Long(p, "used_size_mb")));
                }
            }
        }

        return new ExternalDevice(id, NonEmpty(Flex.String(item, "dev_title")), NonEmpty(Flex.String(item, "producer")), NonEmpty(Flex.String(item, "product")),
            Flex.String(item, "status") ?? string.Empty, Flex.Long(item, "total_size_mb"), Flex.Bool(item, "formatable") == true, connection, partitions);
    }
}
