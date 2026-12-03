using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.Containers;

/// <summary>Creation, settings, duplication, export, project editing, image archives, registry search and network membership.</summary>
public sealed partial class ContainerService
{
    public static readonly DsmApi ProfileApi = new("SYNO.Docker.Container.Profile", 1);

    public static string ImageArchiveName(string repository, string tag) =>
        repository.Replace("/", "-", StringComparison.Ordinal) + "(" + tag + ").syno.tar";

    // ---------------------------------------------------------------- containers

    /// <summary>Creates a container. <c>is_run_instantly</c> is mandatory (omitting it answers 114).</summary>
    public Task CreateContainerAsync(ContainerDraft draft, bool runInstantly, CancellationToken cancellationToken = default)
    {
        // The form shows the same findings next to the fields; a caller that bypassed it gets the exception and nothing is sent.
        InvalidInputException.ThrowIfAny(ContainerDraftChecks.Check(draft));
        return CreateFromProfileAsync(draft.ToProfile(), runInstantly, cancellationToken);
    }

    private Task CreateFromProfileAsync(JsonObject profile, bool runInstantly, CancellationToken cancellationToken) =>
        _transport.PerformAsync(
            ContainerApi,
            "create",
            new Dictionary<string, DsmParameter> { ["is_run_instantly"] = DsmParameter.Boolean(runInstantly), ["profile"] = DsmParameter.RawJson(Jx.ToJson(profile)) },
            cancellationToken: cancellationToken);

    /// <summary>The whole profile of a container, kept verbatim (unknown keys survive a save).</summary>
    public async Task<JsonObject> GetProfileAsync(string name, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(ContainerApi, "get", Name(name), cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        return Jx.Object(data, "profile") is { } profile && Jx.Clone(profile) is JsonObject node
            ? node
            : throw new DsmException(DsmErrorKind.Decoding, "Missing 'profile'.");
    }

    /// <summary>Saves the whole profile; a different <paramref name="newName"/> renames the container.</summary>
    public Task SaveProfileAsync(string currentName, string newName, JsonObject profile, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ContainerApi,
            "set",
            new Dictionary<string, DsmParameter>
            {
                ["name"] = DsmParameter.String(currentName),
                ["edit_name"] = DsmParameter.String(newName),
                ["profile"] = DsmParameter.RawJson(Jx.ToJson(profile)),
            },
            cancellationToken: cancellationToken);

    /// <summary>There is no DSM call for this: reads the profile, adjusts name and ports, creates the copy stopped.</summary>
    public async Task DuplicateContainerAsync(string sourceName, string newName, CancellationToken cancellationToken = default)
    {
        var profile = await GetProfileAsync(sourceName, cancellationToken).ConfigureAwait(false);
        await CreateFromProfileAsync(ContainerProfile.PrepareForDuplication(profile, newName.Trim()), runInstantly: false, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Writes the creation settings to a share-relative folder of the NAS; DSM names the file after the container.</summary>
    public Task ExportContainerProfileAsync(string name, string folder, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ProfileApi,
            "export",
            new Dictionary<string, DsmParameter> { ["name"] = DsmParameter.String(name), ["path"] = DsmParameter.String(folder) },
            cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- projects

    public Task<ProjectShareInfo> GetProjectShareInfoAsync(string path, CancellationToken cancellationToken = default) =>
        ReadAsync(
            ProjectApi, "get_share_info", new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.String(path) },
            d => new ProjectShareInfo(Flex.Bool(d, "is_docker_compose_yml_exist") ?? false, Flex.String(d, "content") ?? string.Empty, Flex.String(d, "compose_path") ?? string.Empty),
            cancellationToken);

    /// <summary>Creates a project; the four service-portal fields are always sent with neutral values. Starting is a separate build call.</summary>
    public Task<string> CreateProjectAsync(string name, string content, string sharePath, CancellationToken cancellationToken = default) =>
        ValueAsync(
            ProjectApi,
            "create",
            new Dictionary<string, DsmParameter>
            {
                ["name"] = DsmParameter.String(name.Trim()),
                ["content"] = DsmParameter.String(content),
                ["share_path"] = DsmParameter.String(sharePath.Trim()),
                ["enable_service_portal"] = DsmParameter.Boolean(false),
                ["service_portal_name"] = DsmParameter.String(string.Empty),
                ["service_portal_port"] = DsmParameter.Integer(0),
                ["service_portal_protocol"] = DsmParameter.String(string.Empty),
            },
            d => Jx.NonBlank(Flex.String(d, "id")) ?? throw new DsmException(DsmErrorKind.Decoding, "Missing project id."),
            cancellationToken);

    /// <summary>Saves the compose text only; it is not applied until the project is rebuilt.</summary>
    public Task UpdateProjectAsync(string id, string content, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ProjectApi, "update", new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.String(id), ["content"] = DsmParameter.String(content) },
            cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- images

    /// <summary>Details are fetched by image id; "image" and "tag" come back empty, the name belongs to the list entry.</summary>
    public Task<DockerImageDetail> GetImageDetailAsync(string identity, CancellationToken cancellationToken = default) =>
        ReadAsync(ImageApi, "get", new Dictionary<string, DsmParameter> { ["identity"] = DsmParameter.String(identity) }, DockerImageDetail.Parse, cancellationToken);

    /// <summary>Exports to a <em>folder</em> (a file path answers 117); DSM names the archive.</summary>
    public Task ExportImageAsync(string repository, string tag, string folder, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            ImageApi,
            "export",
            new Dictionary<string, DsmParameter>
            {
                ["repo"] = DsmParameter.String(repository),
                ["tag"] = DsmParameter.String(string.IsNullOrWhiteSpace(tag) ? "latest" : tag),
                ["path"] = DsmParameter.String(folder),
            },
            cancellationToken: cancellationToken);

    /// <summary>Imports an archive that already sits on the NAS (share-relative path of the .syno.tar).</summary>
    public Task ImportImageFromNasAsync(string archivePath, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(ImageApi, "import", new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.String(archivePath) }, cancellationToken: cancellationToken);

    /// <summary>Uploads an archive from this computer: no form fields, one file part named <c>filename</c>, 900 s timeout.</summary>
    public Task ImportImageUploadAsync(string localPath, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default) =>
        _transport.UploadFileAsync(
            ImageApi, new Dictionary<string, string>(), localPath, Path.GetFileName(localPath), progress, cancellationToken, "filename", TimeSpan.FromSeconds(900));

    // ---------------------------------------------------------------- registry search

    /// <summary>Searches the active registry only. Results sit under a second <c>data</c> key. Registries without search answer 1052 or 1053.</summary>
    public Task<RegistrySearchPage> SearchRegistryAsync(string keyword, CancellationToken cancellationToken = default) =>
        ReadAsync(
            RegistryApi,
            "search",
            new Dictionary<string, DsmParameter>
            {
                ["q"] = DsmParameter.String(keyword.Trim()),
                ["offset"] = DsmParameter.Integer(0),
                ["limit"] = DsmParameter.Integer(50),
                ["page_size"] = DsmParameter.Integer(50),
            },
            d =>
            {
                var results = Jx.Array(d, "data")
                    .Where(r => Jx.NonBlank(Flex.String(r, "name")) is not null)
                    .Select(r => new RegistrySearchResult(
                        Flex.String(r, "name")!, Jx.NonBlank(Flex.String(r, "description")), Flex.Long(r, "downloads"), Flex.Long(r, "star_count"), Flex.Bool(r, "is_official") ?? false))
                    .ToList();
                return new RegistrySearchPage(results, Flex.NonNegativeInt(d, "total") ?? results.Count);
            },
            cancellationToken);

    /// <summary>Tags of a repository; the key must be <c>repo</c> (<c>repository</c> answers 1052). The answer is a bare array.</summary>
    public async Task<IReadOnlyList<string>> GetTagsAsync(string repository, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(
            RegistryApi, "tags", new Dictionary<string, DsmParameter> { ["repo"] = DsmParameter.String(repository) }, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        return data.ValueKind == JsonValueKind.Array
            ? data.EnumerateArray().Select(t => Flex.String(t, "tag")).OfType<string>().ToList()
            : [];
    }

    // ---------------------------------------------------------------- network membership

    /// <summary>Names of the containers that <em>can</em> be attached; the current members come from the network list.</summary>
    public Task<IReadOnlyList<string>> ListAttachableContainersAsync(CancellationToken cancellationToken = default) =>
        ReadAsync(
            NetworkApi,
            "list_container",
            new Dictionary<string, DsmParameter> { ["limit"] = DsmParameter.Integer(-1), ["offset"] = DsmParameter.Integer(0) },
            d => (IReadOnlyList<string>)Jx.Array(d, "containers").Select(c => Flex.String(c, "name")).OfType<string>().ToList(),
            cancellationToken);

    /// <summary>Sets the wanted final set of containers on a network; DSM attaches and detaches as needed. The key is camelCase <c>networkName</c>.</summary>
    public Task SetNetworkContainersAsync(string network, IEnumerable<string> containers, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            NetworkApi,
            "set",
            new Dictionary<string, DsmParameter>
            {
                ["networkName"] = DsmParameter.String(network),
                ["containers"] = DsmParameter.FromJson(containers.OrderBy(c => c, StringComparer.Ordinal).ToArray()),
            },
            cancellationToken: cancellationToken);
}
