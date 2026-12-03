using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Containers;

/// <summary>
/// Container Manager. Every call is a GET with all parameters in the query string; strings are
/// JSON-quoted because the NAS declares requestFormat JSON. Mutations are never replayed.
/// </summary>
public sealed partial class ContainerService
{
    public static readonly DsmApi ContainerApi = new("SYNO.Docker.Container", 1);
    public static readonly DsmApi ResourceApi = new("SYNO.Docker.Container.Resource", 1);
    public static readonly DsmApi ContainerLogApi = new("SYNO.Docker.Container.Log", 1);
    public static readonly DsmApi ProjectApi = new("SYNO.Docker.Project", 1);
    public static readonly DsmApi ImageApi = new("SYNO.Docker.Image", 1);
    public static readonly DsmApi NetworkApi = new("SYNO.Docker.Network", 1);
    public static readonly DsmApi RegistryApi = new("SYNO.Docker.Registry", 1);
    public static readonly DsmApi LogApi = new("SYNO.Docker.Log", 1);

    public const int RegistrySearchUnsupportedCode1 = 1052;
    public const int RegistrySearchUnsupportedCode2 = 1053;
    public const int LogPageLimit = 1000;

    private readonly DsmTransport _transport;

    public ContainerService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    /// <summary>Polling interval of image pulls (2 s in production).</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(2);

    public ContainerManagerCapabilities GetCapabilities()
    {
        var caps = _transport.Capabilities;
        return new ContainerManagerCapabilities(
            caps.Supports(ProjectApi), caps.Supports(ImageApi), caps.Supports(RegistryApi), caps.Supports(NetworkApi), caps.Supports(LogApi), caps.Supports(ContainerApi));
    }

    private static Dictionary<string, DsmParameter> Name(string name) => new() { ["name"] = DsmParameter.String(name) };

    private async Task<T> ReadAsync<T>(DsmApi api, string method, Dictionary<string, DsmParameter>? parameters, Func<JsonElement, T> map, CancellationToken cancellationToken)
    {
        using var envelope = await _transport.ReadAsync(api, method, parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return map(envelope.RequireData());
    }

    private async Task<T> ValueAsync<T>(DsmApi api, string method, Dictionary<string, DsmParameter> parameters, Func<JsonElement, T> map, CancellationToken cancellationToken)
    {
        using var envelope = await _transport.SendAsync(api, method, parameters, policy: DsmRequestPolicy.SingleAttempt, cancellationToken: cancellationToken).ConfigureAwait(false);
        return map(envelope.RequireData());
    }

    // ---------------------------------------------------------------- containers

    /// <summary>Lists containers and replaces their CPU and memory with the resource figures when that API exists.</summary>
    public async Task<IReadOnlyList<ContainerItem>> ListContainersAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["type"] = DsmParameter.String("all"),
        };
        var items = await ReadAsync(ContainerApi, "list", parameters, d => Jx.Array(d, "containers").Select(ContainerItem.Parse).OfType<ContainerItem>().ToList(), cancellationToken)
            .ConfigureAwait(false);

        if (_transport.Capabilities.Supports(ResourceApi.Name))
        {
            var resources = await ReadAsync(
                ResourceApi, "get", null,
                d => Jx.Array(d, "resources").Select(r => (Name: Flex.String(r, "name"), Cpu: Jx.Percent(r, "cpu"), Memory: Flex.Long(r, "memory"))).Where(r => r.Name is not null).ToList(),
                cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < items.Count; i++)
            {
                var match = resources.FirstOrDefault(r => r.Name == items[i].Name);
                if (match.Name is not null)
                {
                    items[i] = items[i] with { CpuPercent = match.Cpu ?? items[i].CpuPercent, MemoryBytes = match.Memory ?? items[i].MemoryBytes };
                }
            }
        }

        return items.OrderBy(c => c.Name, NaturalComparer.Instance).ToList();
    }

    public Task ControlAsync(string name, ContainerAction action, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(ContainerApi, action.ToString().ToLowerInvariant(), Name(name), cancellationToken: cancellationToken);

    /// <summary>Kills the container at once. The signal must be the integer 9 (a name or a string is refused with 114).</summary>
    public Task ForceStopAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ContainerApi, "signal", new Dictionary<string, DsmParameter> { ["name"] = DsmParameter.String(name), ["signal"] = DsmParameter.Integer(9) },
            cancellationToken: cancellationToken);

    /// <summary>Deletes the container, or with <paramref name="preserveProfile"/> recreates it stopped from its settings (Reset).</summary>
    public Task DeleteAsync(string name, bool preserveProfile = false, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ContainerApi,
            "delete",
            new Dictionary<string, DsmParameter>
            {
                ["name"] = DsmParameter.String(name),
                ["force"] = DsmParameter.Boolean(false),
                ["preserve_profile"] = DsmParameter.Boolean(preserveProfile),
            },
            cancellationToken: cancellationToken);

    /// <summary>The newest 300 log lines of a container; empty without a request when the log API is missing.</summary>
    public async Task<IReadOnlyList<ContainerLogEntry>> GetContainerLogAsync(string name, CancellationToken cancellationToken = default)
    {
        if (!_transport.Capabilities.Supports(ContainerLogApi.Name))
        {
            return [];
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["name"] = DsmParameter.String(name),
            ["from"] = DsmParameter.String(string.Empty),
            ["to"] = DsmParameter.String(string.Empty),
            ["level"] = DsmParameter.String(string.Empty),
            ["keyword"] = DsmParameter.String(string.Empty),
            ["sort_by"] = DsmParameter.String("time"),
            ["sort_dir"] = DsmParameter.String("DESC"),
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(300),
        };
        return await ReadAsync(ContainerLogApi, "get", parameters, d => Jx.Array(d, "logs").Select(ContainerLogEntry.Parse).ToList(), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Statistics keyed by container id (the API ignores a name); null when the NAS reports none for it.</summary>
    public async Task<ContainerStats?> GetStatsAsync(string containerId, CancellationToken cancellationToken = default) =>
        await ReadAsync(
            ContainerApi, "stats", null,
            d => d.ValueKind == JsonValueKind.Object && d.TryGetProperty(containerId, out var entry) ? ContainerStats.Parse(entry) : null,
            cancellationToken).ConfigureAwait(false);

    public Task<IReadOnlyList<ContainerProcess>> GetProcessesAsync(string name, CancellationToken cancellationToken = default) =>
        ReadAsync(ContainerApi, "get_process", Name(name), d => (IReadOnlyList<ContainerProcess>)Jx.Array(d, "processes").Select(ContainerProcess.Parse).OfType<ContainerProcess>().ToList(), cancellationToken);

    // ---------------------------------------------------------------- projects

    public Task<IReadOnlyList<DockerProject>> ListProjectsAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(
            ProjectApi, "list", null,
            d => (IReadOnlyList<DockerProject>)(d.ValueKind == JsonValueKind.Object ? d.EnumerateObject().Select(p => DockerProject.Parse(p.Value)).OfType<DockerProject>() : [])
                .OrderBy(p => p.Name, NaturalComparer.Instance).ToList(),
            cancellationToken);

    /// <summary>One project including its compose file text.</summary>
    public Task<DockerProject?> GetProjectAsync(string id, CancellationToken cancellationToken = default) =>
        ReadAsync(ProjectApi, "get", new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.String(id) }, DockerProject.Parse, cancellationToken);

    /// <summary>
    /// Runs a compose action and awaits the whole plain-text answer (up to 300 s). Start is "up", Clean is "down"; Build recreates
    /// the containers from the compose file.
    /// </summary>
    public async Task<DockerStreamResult> RunProjectActionAsync(string id, ProjectAction action, CancellationToken cancellationToken = default)
    {
        var method = action switch
        {
            ProjectAction.Start => "start_stream",
            ProjectAction.Stop => "stop_stream",
            ProjectAction.Restart => "restart_stream",
            ProjectAction.Build => "build_stream",
            _ => "clean_stream",
        };
        var text = await _transport.GetTextAsync(
            ProjectApi, method, new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.String(id) }, TimeSpan.FromSeconds(300), cancellationToken).ConfigureAwait(false);
        return DockerStreamResult.Parse(text);
    }

    public Task DeleteProjectAsync(string id, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(ProjectApi, "delete", new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.String(id) }, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- images

    public Task<IReadOnlyList<DockerImage>> ListImagesAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(
            ImageApi,
            "list",
            new Dictionary<string, DsmParameter> { ["limit"] = DsmParameter.Integer(-1), ["offset"] = DsmParameter.Integer(0), ["show_dsm"] = DsmParameter.Boolean(false) },
            d => (IReadOnlyList<DockerImage>)Jx.Array(d, "images").Select(DockerImage.Parse).OfType<DockerImage>().OrderBy(i => i.DisplayName, NaturalComparer.Instance).ToList(),
            cancellationToken);

    /// <summary>Deletes the image with all its tags (one target carrying every tag).</summary>
    public Task DeleteImageAsync(DockerImage image, CancellationToken cancellationToken = default)
    {
        var targets = new JsonArray(new JsonObject { ["repository"] = image.Repository, ["tags"] = new JsonArray(image.Tags.Select(t => (JsonNode?)JsonValue.Create(t)).ToArray()) });
        return _transport.PerformAsync(ImageApi, "delete", new Dictionary<string, DsmParameter> { ["images"] = DsmParameter.RawJson(Jx.ToJson(targets)) }, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Downloads an image: starts the task, then polls every 2 s until it is finished. Cancelling only abandons the tracking;
    /// the NAS keeps downloading. <paramref name="progress"/> receives the downloaded byte count when known.
    /// </summary>
    public async Task PullImageAsync(string repository, string? tag, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        var start = new Dictionary<string, DsmParameter>
        {
            ["repository"] = DsmParameter.String(repository.Trim()),
            ["tag"] = DsmParameter.String(string.IsNullOrWhiteSpace(tag) ? "latest" : tag.Trim()),
        };
        var taskId = await ValueAsync(ImageApi, "pull_start", start, d => Jx.NonBlank(Flex.String(d, "task_id")) ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task_id."), cancellationToken)
            .ConfigureAwait(false);
        await PollImageTaskAsync("pull_status", taskId, progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Downloads the newer build of an image (no tag parameter).</summary>
    public async Task UpgradeImageAsync(string repository, IProgress<long>? progress = null, CancellationToken cancellationToken = default)
    {
        var start = new Dictionary<string, DsmParameter> { ["repository"] = DsmParameter.String(repository) };
        var taskId = await ValueAsync(ImageApi, "upgrade_start", start, d => Jx.NonBlank(Flex.String(d, "task_id")) ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task_id."), cancellationToken)
            .ConfigureAwait(false);
        await PollImageTaskAsync("upgrade_status", taskId, progress, cancellationToken).ConfigureAwait(false);
    }

    private async Task PollImageTaskAsync(string method, string taskId, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var (finished, downloaded) = await ReadAsync(
                ImageApi, method, new Dictionary<string, DsmParameter> { ["task_id"] = DsmParameter.String(taskId) },
                d => (Flex.Bool(d, "finished") ?? false, Flex.Long(d, "downloaded") ?? 0), cancellationToken).ConfigureAwait(false);
            if (finished)
            {
                return;
            }

            if (downloaded > 0)
            {
                progress?.Report(downloaded);
            }

            await Task.Delay(PollInterval, cancellationToken).ConfigureAwait(false);
        }
    }

    public Task PruneImagesAsync(CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(ImageApi, "prune", null, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- registries

    public Task<DockerRegistryList> GetRegistriesAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(
            RegistryApi, "get", null,
            d => new DockerRegistryList(
                Flex.String(d, "using"),
                Jx.Array(d, "registries").Select(DockerRegistry.Parse).OfType<DockerRegistry>().OrderBy(r => r.Name, NaturalComparer.Instance).ToList()),
            cancellationToken);

    /// <summary>A registry password is sent in a POST form body, never in the URL.</summary>
    public Task CreateRegistryAsync(string name, string url, bool trustSelfSigned, string username, string password, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(RegistryApi, "create", RegistryParameters(name, url, trustSelfSigned, username, password, null),
            httpMethod: RegistryMethod(password), cancellationToken: cancellationToken);

    /// <summary>
    /// Saves a registry. <paramref name="oldName"/> is mandatory; an empty password is not sent so the stored one is kept.
    /// A new password is sent in a POST form body, never in the URL.
    /// </summary>
    public Task SaveRegistryAsync(string oldName, string name, string url, bool trustSelfSigned, string username, string password, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(RegistryApi, "set", RegistryParameters(name, url, trustSelfSigned, username, password, oldName),
            httpMethod: RegistryMethod(password), cancellationToken: cancellationToken);

    private static DsmHttpMethod RegistryMethod(string password) => password.Length > 0 ? DsmHttpMethod.Post : DsmHttpMethod.Get;

    public Task DeleteRegistryAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(RegistryApi, "delete", Name(name), cancellationToken: cancellationToken);

    /// <summary>Makes a registry the one images are downloaded from.</summary>
    public Task UseRegistryAsync(string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(RegistryApi, "using", Name(name), cancellationToken: cancellationToken);

    private static Dictionary<string, DsmParameter> RegistryParameters(string name, string url, bool trust, string username, string password, string? oldName)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["name"] = DsmParameter.String(name.Trim()),
            ["url"] = DsmParameter.String(url.Trim()),
            ["enable_trust_SSC"] = DsmParameter.Boolean(trust),
        };
        if (oldName is not null)
        {
            parameters["oldname"] = DsmParameter.String(oldName);
        }

        if (username.Trim().Length > 0)
        {
            parameters["username"] = DsmParameter.String(username.Trim());
        }

        if (password.Length > 0)
        {
            parameters["password"] = DsmParameter.String(password);
        }

        return parameters;
    }

    // ---------------------------------------------------------------- networks

    public Task<IReadOnlyList<DockerNetwork>> ListNetworksAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(
            NetworkApi, "list", null,
            d => (IReadOnlyList<DockerNetwork>)Jx.Array(d, "network").Select(DockerNetwork.Parse).OfType<DockerNetwork>().OrderBy(n => n.Name, NaturalComparer.Instance).ToList(),
            cancellationToken);

    /// <summary>Creates a bridge network. With automatic addressing the three address fields are omitted, not empty.</summary>
    public Task CreateNetworkAsync(string name, bool ipv6, bool disableMasquerade, string? subnet, string? ipRange, string? gateway, CancellationToken cancellationToken = default)
    {
        // Automatic addressing sends none of the three, so giving only some of them is refused, not dropped silently. Manual addressing is
        // checked as a whole.
        if (subnet is not null || ipRange is not null || gateway is not null)
        {
            InvalidInputException.ThrowIfAny(NetworkAddressing.Check(subnet, ipRange, gateway));
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["name"] = DsmParameter.String(name.Trim()),
            ["disable_masquerade"] = DsmParameter.Boolean(disableMasquerade),
            ["enable_ipv6"] = DsmParameter.Boolean(ipv6),
        };
        if (subnet is not null && ipRange is not null && gateway is not null)
        {
            parameters["subnet"] = DsmParameter.String(subnet.Trim());
            parameters["iprange"] = DsmParameter.String(ipRange.Trim());
            parameters["gateway"] = DsmParameter.String(gateway.Trim());
        }

        return _transport.PerformAsync(NetworkApi, "create", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>Removes a network. DSM answers success even when it refused: the refusals come back as <see cref="NetworkRemovalFailure"/>.</summary>
    public async Task<NetworkRemovalFailure?> RemoveNetworkAsync(string name, CancellationToken cancellationToken = default)
    {
        var networks = new JsonArray(new JsonObject { ["name"] = name });
        var parameters = new Dictionary<string, DsmParameter> { ["networks"] = DsmParameter.RawJson(Jx.ToJson(networks)) };
        using var envelope = await _transport.SendAsync(NetworkApi, "remove", parameters, policy: DsmRequestPolicy.SingleAttempt, cancellationToken: cancellationToken).ConfigureAwait(false);
        envelope.RequireSuccess();
        if (envelope.Data is not { } data)
        {
            return null;
        }

        var failed = Jx.Array(data, "failed").FirstOrDefault();
        if (failed.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return new NetworkRemovalFailure(Flex.String(failed, "network") ?? name, Flex.Int(failed, "statusCode"), UnwrapMessage(Flex.String(failed, "errMsg")));
    }

    private static string? UnwrapMessage(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(raw);
            if (doc.RootElement.ValueKind == JsonValueKind.Object && Flex.String(doc.RootElement, "message") is { } message)
            {
                return message;
            }
        }
        catch (JsonException)
        {
            // Not JSON: keep the raw text.
        }

        return raw;
    }

    // ---------------------------------------------------------------- Container Manager log

    private static string LevelText(DockerLogLevel level) => level switch
    {
        DockerLogLevel.Information => "information",
        DockerLogLevel.Warning => "warning",
        DockerLogLevel.Error => "error",
        _ => string.Empty,
    };

    public Task<DockerLogPage> ListLogAsync(DockerLogLevel level, string keyword, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["action"] = DsmParameter.String("load"),
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(LogPageLimit),
            ["sort_by"] = DsmParameter.String("time"),
            ["sort_dir"] = DsmParameter.String("DESC"),
            ["loglevel"] = DsmParameter.String(LevelText(level)),
            ["filter_content"] = DsmParameter.String(keyword),
            ["datefrom"] = DsmParameter.Integer(0),
            ["dateto"] = DsmParameter.Integer(0),
        };
        return ReadAsync(
            LogApi, "list", parameters,
            d =>
            {
                var entries = Jx.Array(d, "logs").Select(DockerLogEntry.Parse).OfType<DockerLogEntry>().ToList();
                return new DockerLogPage(entries, Flex.NonNegativeInt(d, "total") ?? entries.Count);
            },
            cancellationToken);
    }

    public Task ClearLogAsync(CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(LogApi, "clear", null, cancellationToken: cancellationToken);

    /// <summary>Downloads the whole log (the NAS ignores the on-screen filter) as "csv" or "html"; atomic replace of the destination.</summary>
    public Task ExportLogAsync(string format, string destinationPath, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["format"] = DsmParameter.String(format),
            ["loglevel"] = DsmParameter.String(string.Empty),
            ["filter_content"] = DsmParameter.String(string.Empty),
            ["datefrom"] = DsmParameter.Integer(0),
            ["dateto"] = DsmParameter.Integer(0),
        };
        return _transport.DownloadToFileAsync(
            LogApi, "export", parameters, destinationPath, null, cancellationToken, expectation: DownloadExpectation.ForExport(format));
    }
}
