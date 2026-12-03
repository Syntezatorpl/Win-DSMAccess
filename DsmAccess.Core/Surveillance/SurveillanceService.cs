using System.Text.Json;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Surveillance;

/// <summary>One camera of Surveillance Station. The status is DSM's numeric connection code.</summary>
public sealed record SurveillanceCamera(
    string Id,
    string Name,
    int Status,
    bool Enabled,
    string? Address,
    int? Port,
    string? Vendor,
    string? Model,
    int? VideoCodec,
    string? Resolution,
    int? FramesPerSecond,
    bool? Recording)
{
    /// <summary>Enabled and status Normal (1) or Ready (5).</summary>
    public bool IsAvailable => Enabled && Status is 1 or 5;

    public string? AddressWithPort => Address is null ? null : Port is { } p ? $"{Address}:{p}" : Address;

    public static string? CodecName(int? codec) => codec switch
    {
        1 => "MJPEG",
        2 => "MPEG-4",
        3 => "H.264",
        5 => "MXPEG",
        6 => "H.265",
        7 => "H.264+",
        _ => null,
    };

    internal static SurveillanceCamera? Parse(JsonElement e)
    {
        if (Flex.String(e, "id") is not { } id)
        {
            return null;
        }

        var status = Flex.Int(e, "status") ?? 0;
        var stream1 = Jx.Object(e, "stream1");
        int? port = Flex.Int(e, "port") is { } p and >= 1 and <= 65535 ? p : null;
        int? codec = Flex.Int(e, "videoCodec");
        int? fps = Flex.NonNegativeInt(e, "fps") ?? (stream1 is { } s1 ? Flex.NonNegativeInt(s1, "fps") : null);

        // "recStatus" is the DSM recording state: 0 = not recording, anything else = a recording of some kind is running.
        bool? recording = Flex.Long(e, "recStatus") is { } rec ? rec != 0 : null;
        return new SurveillanceCamera(
            id,
            Flex.String(e, "name") ?? string.Empty,
            status,
            Flex.Bool(e, "enabled") ?? status != 7,
            Jx.NonBlank(Flex.String(e, "ip")) ?? Jx.NonBlank(Flex.String(e, "host")),
            port,
            Jx.NonBlank(Flex.String(e, "vendor")),
            Jx.NonBlank(Flex.String(e, "model")),
            codec,
            Jx.NonBlank(Flex.String(e, "resolution")) ?? (stream1 is { } s2 ? Jx.NonBlank(Flex.String(s2, "resolution")) : null),
            fps,
            recording);
    }
}

/// <summary>
/// Surveillance Station: camera inventory, enable / disable, snapshot, and manual recording. Method names are PascalCase.
/// The camera API is capped at version 9, the contract implemented here: a NAS advertising more is still sent
/// v9. The version actually negotiated (at most 9) decides the enable parameter name and the snapshot.
/// </summary>
public sealed class SurveillanceService
{
    public static readonly DsmApi CameraApi = new("SYNO.SurveillanceStation.Camera", ModernVersion);
    public static readonly DsmApi RecordingApi = new("SYNO.SurveillanceStation.ExternalRecording", 1);

    /// <summary>First version that takes <c>idList</c> and supports <c>GetSnapshot</c>.</summary>
    public const int ModernVersion = 9;

    /// <summary>The most cameras one list keeps (chosen bound); beyond it the list is cut and marked incomplete.</summary>
    public const int MaxListedCameras = 2_000;

    private readonly DsmTransport _transport;
    private readonly TimeProvider _time;

    public SurveillanceService(DsmTransport transport)
        : this(transport, TimeProvider.System)
    {
    }

    public SurveillanceService(DsmTransport transport, TimeProvider time)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Compatibility view of <see cref="ReadListAsync"/>: the cameras only.</summary>
    public async Task<IReadOnlyList<SurveillanceCamera>> ListAsync(CancellationToken cancellationToken = default) =>
        (await ReadListAsync(cancellationToken).ConfigureAwait(false)).Items;

    /// <summary>
    /// Lists every camera in one request (the measured shape: <c>offset=0</c>, <c>limit=-1</c>; paging is not measured) and states how complete
    /// the answer is: complete only with a readable <c>total</c> equal to the cameras received, incomplete when DSM reports
    /// more or more than <see cref="MaxListedCameras"/> arrive, unconfirmed without a total. The cut keeps the first cameras in name order.
    /// </summary>
    public async Task<ListReading<SurveillanceCamera>> ReadListAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["privCamType"] = DsmParameter.Integer(1),
            ["basic"] = DsmParameter.Boolean(true),
            ["streamInfo"] = DsmParameter.Boolean(true),
            ["blIncludeDeletedCam"] = DsmParameter.Boolean(false),
        };
        using var envelope = await _transport.ReadAsync(CameraApi, "List", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        // The array is under the first key present among "cameras" and "camera".
        var key = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("cameras", out _) ? "cameras" : "camera";
        var cameras = Jx.Array(data, key).Select(SurveillanceCamera.Parse).OfType<SurveillanceCamera>()
            .OrderBy(c => c.Name, NaturalComparer.Instance).ToList();
        var total = data.ValueKind == JsonValueKind.Object ? Flex.NonNegativeLong(data, "total") : null;
        return ListReading<SurveillanceCamera>.FromAll(cameras, total, MaxListedCameras, _time.GetUtcNow());
    }

    /// <summary>The parameter that carries the id list depends on the resolved API version.</summary>
    public static string IdParameterName(int apiVersion) => apiVersion >= ModernVersion ? "idList" : "cameraIds";

    public async Task SetEnabledAsync(IEnumerable<string> ids, bool enabled, CancellationToken cancellationToken = default)
    {
        var joined = string.Join(',', ids.Distinct().OrderBy(i => i, StringComparer.Ordinal));
        if (joined.Length == 0)
        {
            return;
        }

        var resolved = await _transport.ResolveAsync(CameraApi, cancellationToken).ConfigureAwait(false);
        var parameters = new Dictionary<string, DsmParameter> { [IdParameterName(resolved.Version)] = joined };
        await _transport.PerformAsync(CameraApi, enabled ? "Enable" : "Disable", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Fetches the current JPEG. Needs API version 9 or higher; anything that is not a JPEG (e.g. a JSON error body) is rejected.</summary>
    public async Task<byte[]> GetSnapshotAsync(string cameraId, CancellationToken cancellationToken = default)
    {
        var resolved = await _transport.ResolveAsync(CameraApi, cancellationToken).ConfigureAwait(false);
        if (resolved.Version < ModernVersion)
        {
            throw new DsmException(DsmErrorKind.UnsupportedApiVersion, "SYNO.SurveillanceStation.Camera") { ApiName = CameraApi.Name };
        }

        var parameters = new Dictionary<string, DsmParameter> { ["id"] = cameraId, ["profileType"] = DsmParameter.Integer(1) };
        var body = await _transport.GetBytesAsync(CameraApi, "GetSnapshot", parameters, TimeSpan.FromSeconds(30), cancellationToken).ConfigureAwait(false);
        if (!IsJpeg(body))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "The camera did not return a JPEG image.");
        }

        return body;
    }

    /// <summary>True when the body is longer than two bytes and starts with the JPEG start-of-image marker FF D8.</summary>
    public static bool IsJpeg(byte[] body) => body.Length > 2 && body[0] == 0xFF && body[1] == 0xD8;

    /// <summary>Starts or stops a manual recording on one camera (<c>SYNO.SurveillanceStation.ExternalRecording Record</c>).</summary>
    public Task SetRecordingAsync(string cameraId, bool start, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            RecordingApi,
            "Record",
            new Dictionary<string, DsmParameter> { ["cameraId"] = cameraId, ["action"] = start ? "start" : "stop" },
            cancellationToken: cancellationToken);
}
