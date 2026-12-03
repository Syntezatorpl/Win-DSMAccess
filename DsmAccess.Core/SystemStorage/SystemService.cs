using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.SystemStorage;

/// <summary>System information, resource monitor, sessions, storage and external devices.</summary>
public sealed class SystemService
{
    public static readonly DsmApi InfoApi = new("SYNO.DSM.Info", 2);
    public static readonly DsmApi UtilizationApi = new("SYNO.Core.System.Utilization", 1);
    public static readonly DsmApi ProcessApi = new("SYNO.Core.System.Process", 1);
    public static readonly DsmApi ProcessGroupApi = new("SYNO.Core.System.ProcessGroup", 1);
    public static readonly DsmApi ConnectionApi = new("SYNO.Core.CurrentConnection", 1);
    public static readonly DsmApi FileHandleApi = new("SYNO.Core.FileHandle", 1);
    public static readonly DsmApi StorageApi = new("SYNO.Storage.CGI.Storage", 1);
    public static readonly DsmApi UsbApi = new("SYNO.Core.ExternalDevice.Storage.USB", 1);
    public static readonly DsmApi ESataApi = new("SYNO.Core.ExternalDevice.Storage.eSATA", 1);

    /// <summary>Open files page size.</summary>
    public const int OpenFilesLimit = 500;

    private readonly DsmTransport _transport;

    public SystemService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    public async Task<NasInfo> GetInfoAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(InfoApi, "getinfo", cancellationToken: cancellationToken).ConfigureAwait(false);
        return NasInfo.Parse(envelope.RequireData());
    }

    public async Task<ResourceUsage> GetUtilizationAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UtilizationApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return ResourceUsage.Parse(envelope.RequireData());
    }

    /// <summary>All processes; the caller keeps the busiest ones.</summary>
    public async Task<IReadOnlyList<NasProcess>> ListProcessesAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(ProcessApi, "list", cancellationToken: cancellationToken).ConfigureAwait(false);
        var result = new List<NasProcess>();
        foreach (var p in Array(envelope.RequireData(), "process"))
        {
            var pid = Flex.String(p, "pid");
            var command = Flex.String(p, "command");
            result.Add(new NasProcess(pid ?? command ?? string.Empty, string.IsNullOrWhiteSpace(command) ? string.Empty : command, Flex.Long(p, "cpu"), Flex.Long(p, "mem")));
        }

        return result;
    }

    public async Task<IReadOnlyList<ProcessGroup>> ListProcessGroupsAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(ProcessGroupApi, "list", cancellationToken: cancellationToken).ConfigureAwait(false);
        var result = new List<ProcessGroup>();
        foreach (var g in Array(envelope.RequireData(), "slices"))
        {
            var name = Flex.String(g, "name");
            var i18n = Flex.String(g, "name_i18n");
            var unit = Flex.String(g, "unit_name");
            var raw = new[] { name, i18n, unit }.FirstOrDefault(s => !string.IsNullOrEmpty(s)) ?? string.Empty;
            var count = g.TryGetProperty("process", out var proc) && proc.ValueKind == JsonValueKind.Array ? proc.GetArrayLength() : 0;
            var cpu = Flex.Double(g, "cpu_utilization");
            result.Add(new ProcessGroup(
                unit ?? raw, ProcessGroup.Readable(raw), cpu is { } c ? c * 100 : null, Flex.Double(g, "cpu_time"), Flex.Long(g, "memory"),
                Flex.Long(g, "byte_read_per_sec"), Flex.Long(g, "byte_write_per_sec"), count));
        }

        return result;
    }

    public async Task<IReadOnlyList<NasConnection>> ListConnectionsAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(ConnectionApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return Array(envelope.RequireData(), "items").Select(NasConnection.Parse).ToList();
    }

    /// <summary>
    /// Disconnects sessions in one batched call. Web sessions go into <c>http_conn</c>, the rest into <c>service_conn</c>;
    /// a session in the wrong list is silently ignored by DSM. Never replayed; 100 s timeout.
    /// </summary>
    public async Task KickConnectionsAsync(IEnumerable<NasConnection> connections, CancellationToken cancellationToken = default)
    {
        var http = new List<Dictionary<string, object?>>();
        var service = new List<Dictionary<string, object?>>();
        foreach (var c in connections.Where(c => c.IsKickable))
        {
            if (c.IsWebSession)
            {
                http.Add(new() { ["did"] = c.DeviceId ?? string.Empty, ["who"] = c.Who, ["descr"] = c.Resource ?? string.Empty, ["from"] = c.From });
            }
            else
            {
                service.Add(new() { ["pid"] = c.Pid, ["type"] = c.Type, ["who"] = c.Who, ["from"] = c.From });
            }
        }

        if (http.Count == 0 && service.Count == 0)
        {
            throw new InvalidOperationException("Nothing to disconnect.");
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["http_conn"] = DsmParameter.FromJson(http),
            ["service_conn"] = DsmParameter.FromJson(service),
        };
        await _transport.PerformAsync(ConnectionApi, "kick_connection", parameters, timeout: TimeSpan.FromSeconds(100), cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task<OpenedFilesPage> ListOpenedFilesAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["limit"] = DsmParameter.Integer(OpenFilesLimit), ["offset"] = DsmParameter.Integer(0) };
        using var envelope = await _transport.ReadAsync(FileHandleApi, "get", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var files = Array(data, "OpenedFiles").Select(OpenedFile.Parse).ToList();
        return new OpenedFilesPage(files, Flex.NonNegativeInt(data, "total") ?? files.Count);
    }

    public async Task<StorageInfo> LoadStorageAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(StorageApi, "load_info", cancellationToken: cancellationToken).ConfigureAwait(false);
        return StorageInfo.Parse(envelope.RequireData());
    }

    /// <summary>USB devices, plus eSATA when the NAS advertises it. <c>additional=["all"]</c> is required to get maker, size and the formattable flag.</summary>
    public async Task<IReadOnlyList<ExternalDevice>> ListExternalDevicesAsync(CancellationToken cancellationToken = default)
    {
        var devices = new List<ExternalDevice>();
        devices.AddRange(await ListDevicesAsync(UsbApi, ExternalConnection.Usb, cancellationToken).ConfigureAwait(false));
        if (_transport.Capabilities.Supports(ESataApi.Name))
        {
            devices.AddRange(await ListDevicesAsync(ESataApi, ExternalConnection.ESata, cancellationToken).ConfigureAwait(false));
        }

        return devices;
    }

    private async Task<IEnumerable<ExternalDevice>> ListDevicesAsync(DsmApi api, ExternalConnection connection, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["additional"] = DsmParameter.FromJson(new[] { "all" }) };
        using var envelope = await _transport.ReadAsync(api, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Array(envelope.RequireData(), "devices").Select(d => ExternalDevice.Parse(d, connection)).OfType<ExternalDevice>().ToList();
    }

    /// <summary>Ejects a whole device. Single attempt: a timeout is never replayed.</summary>
    public Task EjectAsync(ExternalDevice device, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            device.Connection == ExternalConnection.Usb ? UsbApi : ESataApi,
            "eject",
            new Dictionary<string, DsmParameter> { ["dev_id"] = DsmParameter.String(device.Id) },
            cancellationToken: cancellationToken);

    private static IEnumerable<JsonElement> Array(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array ? array.EnumerateArray() : [];
}
