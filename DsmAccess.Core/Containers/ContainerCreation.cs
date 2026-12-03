using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;

namespace DsmAccess.Core.Containers;

public sealed record PortBinding(int ContainerPort, int HostPort, bool Udp);

public sealed record VolumeBinding(string HostPath, string MountPoint, bool ReadOnly);

/// <summary>
/// One environment variable of a new container. The program cannot know which values are secrets (a database password is one, a time zone is not),
/// so <c>ToString()</c> never prints a value: a draft in a log line, an exception text or a failing assertion cannot leak one.
/// The user can mark a value secret in the form (it is then typed into a password field); that choice is not part of the request.
/// </summary>
public sealed record EnvironmentVariable(string Key, string Value)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Key = ").Append(Key).Append(", Value = ").Append(Value.Length == 0 ? "(empty)" : Networking.SecretRedaction.Mask);
        return true;
    }
}

/// <summary>Everything the "New container" form collects; <see cref="ToProfile"/> builds the profile DSM wants.</summary>
public sealed record ContainerDraft(
    string Name,
    string Image,
    string Command,
    bool AutoRestart,
    bool LimitMemory,
    int MemoryMegabytes,
    IReadOnlyList<PortBinding> Ports,
    IReadOnlyList<VolumeBinding> Volumes,
    IReadOnlyList<EnvironmentVariable> Environment)
{
    public bool IsComplete => Name.Trim().Length > 0 && Image.Trim().Length > 0;

    /// <summary>All keys are always present except <c>cmd</c>; a host port of 0 is kept (Docker picks one at start).</summary>
    public JsonObject ToProfile()
    {
        var profile = new JsonObject
        {
            ["name"] = Name.Trim(),
            ["image"] = Image.Trim(),
            ["enable_restart_policy"] = AutoRestart,
            ["enable_publish_all_ports"] = false,
            ["privileged"] = false,
            ["use_host_network"] = false,
            ["memory_limit"] = LimitMemory ? (long)MemoryMegabytes * 1024 * 1024 : 0L,
            ["cpu_priority"] = 0,
            ["links"] = new JsonArray(),
            ["network_mode"] = "bridge",
            ["network"] = new JsonArray(new JsonObject { ["driver"] = "bridge", ["name"] = "bridge" }),
            ["port_bindings"] = new JsonArray(Ports.Select(p => (JsonNode?)new JsonObject
            {
                ["container_port"] = p.ContainerPort,
                ["host_port"] = p.HostPort,
                ["type"] = p.Udp ? "udp" : "tcp",
            }).ToArray()),
            ["volume_bindings"] = new JsonArray(Volumes.Select(v => (JsonNode?)new JsonObject
            {
                ["host_volume_file"] = v.HostPath,
                ["is_directory"] = true,
                ["mount_point"] = v.MountPoint,
                ["type"] = v.ReadOnly ? "ro" : "rw",
            }).ToArray()),
            ["env_variables"] = new JsonArray(Environment.Where(e => e.Key.Trim().Length > 0).Select(e => (JsonNode?)new JsonObject
            {
                ["key"] = e.Key.Trim(),
                ["value"] = e.Value,
            }).ToArray()),
        };
        if (Command.Trim().Length > 0)
        {
            profile["cmd"] = Command.Trim();
        }

        return profile;
    }
}

/// <summary>
/// Accessors over the opaque container profile. DSM wants the whole profile back on save, so unknown keys must round-trip untouched
/// and only the editable fields are changed.
/// </summary>
public static class ContainerProfile
{
    /// <summary>
    /// The memory limit in bytes; 0 (no limit) when the profile has none. The settings dialog writes this value back on save, so a value
    /// that is present but not an exact non-negative integer (fraction, NaN, negative, beyond 2^53) is a decoding error rather than a
    /// silent "no limit".
    /// </summary>
    public static long MemoryLimitBytes(JsonObject profile)
    {
        var node = profile["memory_limit"];
        if (node is null)
        {
            return 0;
        }

        long? exact = null;
        if (node is JsonValue value)
        {
            if (value.TryGetValue<long>(out var l))
            {
                exact = l;
            }
            else if (value.TryGetValue<string>(out var text))
            {
                exact = Flex.ExactInteger(text);
            }
            else if (value.TryGetValue<double>(out var d) && double.IsFinite(d) && Math.Floor(d) == d && Math.Abs(d) < Flex.MaxExactDouble)
            {
                exact = (long)d;
            }
        }

        return exact is >= 0
            ? exact.Value
            : throw new Networking.DsmException(Networking.DsmErrorKind.Decoding, "The container memory limit is not a whole number of bytes.") { Detail = "memory_limit" };
    }

    public static void SetMemoryLimitBytes(JsonObject profile, long bytes) => profile["memory_limit"] = Math.Max(0, bytes);

    public static bool RestartPolicy(JsonObject profile) =>
        profile["enable_restart_policy"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    public static void SetRestartPolicy(JsonObject profile, bool enabled) => profile["enable_restart_policy"] = enabled;

    /// <summary>Gives the copy a new name, drops the id and lets Docker choose every published host port again.</summary>
    public static JsonObject PrepareForDuplication(JsonObject profile, string newName)
    {
        var copy = (JsonObject)profile.DeepClone();
        copy["name"] = newName;
        copy.Remove("id");
        if (copy["port_bindings"] is JsonArray ports)
        {
            foreach (var port in ports.OfType<JsonObject>())
            {
                port["host_port"] = 0;
            }
        }

        return copy;
    }
}

/// <summary>Result of <c>get_share_info</c>: whether the folder already holds a compose file.</summary>
public sealed record ProjectShareInfo(bool ComposeExists, string Content, string ComposePath);

public sealed record DockerImageDetail(
    string Id, string? Author, string? DockerVersion, string? Digest, IReadOnlyList<string> Command, IReadOnlyList<string> EntryPoint,
    IReadOnlyList<EnvironmentVariable> Environment, IReadOnlyList<string> Ports, IReadOnlyList<string> Volumes, long? Size, long? VirtualSize)
{
    internal static DockerImageDetail Parse(JsonElement d) => new(
        Flex.String(d, "id") ?? string.Empty,
        Jx.NonBlank(Flex.String(d, "author")),
        Jx.NonBlank(Flex.String(d, "docker_version")),
        Jx.NonBlank(Flex.String(d, "digest")),
        Jx.Strings(d, "cmd"),
        Jx.Strings(d, "entrypoint"),
        Jx.Array(d, "env").Select(e => new EnvironmentVariable(Flex.String(e, "key") ?? string.Empty, Flex.String(e, "value") ?? string.Empty)).ToList(),
        Jx.Array(d, "ports").Select(p => $"{Flex.String(p, "port")}/{Flex.String(p, "protocol") ?? "tcp"}").ToList(),
        Jx.Strings(d, "volumes"),
        Flex.Long(d, "size"),
        Flex.Long(d, "virtual_size"));

    /// <summary>First 12 hex characters after an optional "sha256:" prefix.</summary>
    public static string Shorten(string value)
    {
        var text = value.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? value["sha256:".Length..] : value;
        return text.Length > 12 ? text[..12] : text;
    }
}

public sealed record RegistrySearchResult(string Name, string? Description, long? Downloads, long? Stars, bool IsOfficial);

public sealed record RegistrySearchPage(IReadOnlyList<RegistrySearchResult> Results, int Total);
