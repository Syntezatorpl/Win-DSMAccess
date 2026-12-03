using System.Globalization;
using System.Text.Json;
using DsmAccess.Core.Common;

namespace DsmAccess.Core.Containers;

public enum ContainerAction { Start, Stop, Restart }

/// <summary>A container (SYNO.Docker.Container list, merged with the optional resource figures).</summary>
public sealed record ContainerItem(
    string Name,
    string Id,
    string? Image,
    string Status,
    long? CreatedAt,
    string? StartedAt,
    long? UptimeSeconds,
    bool AutoRestart,
    double? CpuPercent,
    long? MemoryBytes)
{
    public bool IsRunning => Status.Equals("running", StringComparison.OrdinalIgnoreCase) || Status.StartsWith("up", StringComparison.OrdinalIgnoreCase);

    internal static ContainerItem? Parse(JsonElement c)
    {
        if (Jx.NonBlank(Flex.String(c, "name")) is not { } name)
        {
            return null;
        }

        var state = Jx.Object(c, "State");
        return new ContainerItem(
            name,
            Jx.NonBlank(Flex.String(c, "id")) ?? name,
            Flex.String(c, "image"),
            Flex.String(c, "status") ?? Flex.String(c, "state") ?? "unknown",
            Flex.Long(c, "created"),
            (state is { } s ? Flex.String(s, "StartedAt") : null) ?? Flex.String(c, "started"),
            Flex.Long(c, "up_time"),
            Flex.Bool(c, "enable_auto_restart") ?? false,
            Jx.Percent(c, "cpu") ?? Jx.Percent(c, "cpu_percent"),
            Flex.Long(c, "memory") ?? Flex.Long(c, "memory_usage"));
    }
}

/// <summary>One line of a container's own log.</summary>
public sealed record ContainerLogEntry(string Id, string? Timestamp, string? Stream, string Message)
{
    internal static ContainerLogEntry Parse(JsonElement e, int index)
    {
        if (e.ValueKind == JsonValueKind.String)
        {
            var text = e.GetString() ?? string.Empty;
            return new ContainerLogEntry($"fallback:{index}::{text.GetHashCode()}", null, null, text);
        }

        var timestamp = Flex.String(e, "created") ?? Flex.String(e, "time") ?? Flex.String(e, "timestamp");
        var message = Flex.String(e, "text") ?? Flex.String(e, "log") ?? Flex.String(e, "message") ?? string.Empty;
        return new ContainerLogEntry(Flex.String(e, "docid") ?? $"fallback:{index}:{timestamp}:{message.GetHashCode()}", timestamp, Flex.String(e, "stream"), message);
    }
}

/// <summary>Live figures of a running container; the percentages are null when they cannot be measured yet.</summary>
public sealed record ContainerStats(double? CpuPercent, long MemoryUsage, long MemoryLimit, double? MemoryPercent, long ReceivedBytes, long SentBytes)
{
    internal static ContainerStats? Parse(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || Jx.Object(e, "cpu_stats") is not { } cpuStats
            || Jx.Object(cpuStats, "cpu_usage") is not { } usage || Flex.Long(usage, "total_usage") is not { } total)
        {
            return null;
        }

        var system = Flex.Long(cpuStats, "system_cpu_usage") ?? 0;
        var cpus = Flex.Long(cpuStats, "online_cpus") ?? 1;
        var pre = Jx.Object(e, "precpu_stats");
        var preTotal = pre is { } p && Jx.Object(p, "cpu_usage") is { } pu ? Flex.Long(pu, "total_usage") ?? 0 : 0;
        var preSystem = pre is { } ps ? Flex.Long(ps, "system_cpu_usage") ?? 0 : 0;
        double? cpu = null;
        var cpuDelta = total - preTotal;
        var systemDelta = system - preSystem;
        if (preTotal > 0 && systemDelta > 0 && cpuDelta >= 0)
        {
            cpu = (double)cpuDelta / systemDelta * cpus * 100;
        }

        var memory = Jx.Object(e, "memory_stats");
        var used = memory is { } m ? Flex.Long(m, "usage") ?? 0 : 0;
        var limit = memory is { } ml ? Flex.Long(ml, "limit") ?? 0 : 0;
        long rx = 0;
        long tx = 0;
        if (Jx.Object(e, "networks") is { } networks)
        {
            foreach (var nic in networks.EnumerateObject())
            {
                rx += Flex.Long(nic.Value, "rx_bytes") ?? 0;
                tx += Flex.Long(nic.Value, "tx_bytes") ?? 0;
            }
        }

        return new ContainerStats(cpu, used, limit, limit > 0 ? (double)used / limit * 100 : null, rx, tx);
    }
}

public sealed record ContainerProcess(string Pid, string Command, double? Cpu, long? Memory, string? Start)
{
    internal static ContainerProcess? Parse(JsonElement e) =>
        Jx.NonBlank(Flex.String(e, "pid")) is { } pid
            ? new ContainerProcess(pid, Flex.String(e, "command") ?? string.Empty, Flex.Double(e, "cpu"), Flex.Long(e, "memory"), Jx.NonBlank(Flex.String(e, "start")))
            : null;
}

public enum ProjectStatus { Running, Stopped, BuildFailed, Unknown }

public enum ProjectAction { Start, Stop, Restart, Build, Clean }

/// <summary>A docker-compose project of Container Manager.</summary>
public sealed record DockerProject(string Id, string Name, string Path, string StatusRaw, int ContainerCount, string? UpdatedAt, string? Content)
{
    public ProjectStatus Status => StatusRaw.Trim().ToUpperInvariant() switch
    {
        "RUNNING" => ProjectStatus.Running,
        "STOPPED" => ProjectStatus.Stopped,
        "BUILD_FAILED" => ProjectStatus.BuildFailed,
        _ => ProjectStatus.Unknown,
    };

    public bool IsRunning => Status == ProjectStatus.Running;

    public DateTime? UpdatedAtLocal =>
        DateTime.TryParse(UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime() : null;

    internal static DockerProject? Parse(JsonElement p)
    {
        if (Jx.NonBlank(Flex.String(p, "id")) is not { } id || Jx.NonBlank(Flex.String(p, "name")) is not { } name)
        {
            return null;
        }

        return new DockerProject(
            id, name, Flex.String(p, "path") ?? string.Empty, Flex.String(p, "status") ?? string.Empty,
            Jx.Array(p, "containerIds").Count(), Flex.String(p, "updated_at"), Jx.NonBlank(Flex.String(p, "content")));
    }

    /// <summary>Lowercase letters, digits, hyphen and underscore, starting with a letter or digit (ASCII only).</summary>
    public static bool IsValidName(string name) =>
        name.Length > 0 && (char.IsAsciiDigit(name[0]) || char.IsAsciiLetterLower(name[0]))
        && name.All(c => char.IsAsciiDigit(c) || char.IsAsciiLetterLower(c) || c is '_' or '-');
}

/// <summary>Plain-text result of a compose action: output lines and the "Exit Code:" trailer. No exit line means failure.</summary>
public sealed record DockerStreamResult(IReadOnlyList<string> Lines, int? ExitCode)
{
    public bool Succeeded => ExitCode == 0;

    public static DockerStreamResult Parse(string text)
    {
        var lines = new List<string>();
        int? exit = null;
        foreach (var raw in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var line = raw.Trim(' ', '\t');
            if (line.Length == 0)
            {
                continue;
            }

            if (line.StartsWith("Exit Code:", StringComparison.Ordinal))
            {
                if (int.TryParse(line["Exit Code:".Length..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var code))
                {
                    exit = code;
                }

                continue;
            }

            lines.Add(line);
        }

        return new DockerStreamResult(lines, exit);
    }
}

public sealed record DockerImage(string Repository, string Id, IReadOnlyList<string> Tags, long? SizeBytes, long? CreatedAt, bool IsUpgradable, string? Description)
{
    public string DisplayName => Tags.Count > 0 ? $"{Repository}:{Tags[0]}" : Repository;

    internal static DockerImage? Parse(JsonElement i)
    {
        if (Jx.NonBlank(Flex.String(i, "repository")) is not { } repository)
        {
            return null;
        }

        return new DockerImage(
            repository, Jx.NonBlank(Flex.String(i, "id")) ?? repository, Jx.Strings(i, "tags"), Flex.Long(i, "size"), Flex.Long(i, "created"),
            Flex.Bool(i, "upgradable") ?? false, Jx.NonBlank(Flex.String(i, "description")));
    }
}

public sealed record DockerRegistry(string Name, string Url, bool IsSynology, string Username, bool TrustSelfSigned)
{
    public bool IsDockerHub => Name.Equals("Docker Hub", StringComparison.OrdinalIgnoreCase);

    internal static DockerRegistry? Parse(JsonElement r) =>
        Jx.NonBlank(Flex.String(r, "name")) is { } name
            ? new DockerRegistry(name, Flex.String(r, "url") ?? string.Empty, Flex.Bool(r, "syno") ?? false, Flex.String(r, "username") ?? string.Empty, Flex.Bool(r, "enable_trust_SSC") ?? false)
            : null;
}

public sealed record DockerRegistryList(string? Using, IReadOnlyList<DockerRegistry> Registries);

public sealed record DockerNetwork(string Name, string Id, string Driver, string? Subnet, string? Gateway, string? IpRange, bool Ipv6, IReadOnlyList<string> Containers)
{
    public bool IsBuiltIn => Name is "bridge" or "host";

    internal static DockerNetwork? Parse(JsonElement n) =>
        Jx.NonBlank(Flex.String(n, "name")) is { } name
            ? new DockerNetwork(
                name, Jx.NonBlank(Flex.String(n, "id")) ?? name, Flex.String(n, "driver") ?? string.Empty, Jx.NonBlank(Flex.String(n, "subnet")),
                Jx.NonBlank(Flex.String(n, "gateway")), Jx.NonBlank(Flex.String(n, "iprange")), Flex.Bool(n, "enable_ipv6") ?? false, Jx.Strings(n, "containers"))
            : null;
}

/// <summary>DSM answers success even when a network was not removed; refusals are listed here.</summary>
public sealed record NetworkRemovalFailure(string Network, int? StatusCode, string? Message);

public enum DockerLogLevel { All, Information, Warning, Error }

public sealed record DockerLogEntry(string Time, string Level, string? User, string Event)
{
    internal static DockerLogEntry? Parse(JsonElement e) =>
        Flex.String(e, "event") is { } text
            ? new DockerLogEntry(Flex.String(e, "time") ?? string.Empty, Flex.String(e, "level") ?? string.Empty, Jx.NonBlank(Flex.String(e, "user")), text)
            : null;
}

public sealed record DockerLogPage(IReadOnlyList<DockerLogEntry> Entries, int Total);

public sealed record ContainerManagerCapabilities(bool Projects, bool Images, bool Registries, bool Networks, bool Log, bool Terminal);
