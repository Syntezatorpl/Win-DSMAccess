using System.Text.Json;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.DownloadStation;

/// <summary>
/// One Download Station task. A size, amount or speed DSM did not report (or reported unreadably, negative) is null,
/// never 0; the display says "unknown".
/// </summary>
public sealed record DownloadTask(
    string Id,
    string Title,
    string Status,
    long? Size,
    long? Downloaded,
    long? Uploaded,
    long? DownloadSpeed,
    long? UploadSpeed,
    string? Destination)
{
    private static readonly HashSet<string> Pausable = ["downloading", "waiting", "finishing", "seeding"];
    private static readonly HashSet<string> Resumable = ["paused", "error"];

    /// <summary>Downloaded / size clamped to 0..1, or null when the size (or the amount) is unknown (unknown is not zero).</summary>
    public double? Progress => Size is > 0 && Downloaded is { } done ? Math.Clamp((double)done / Size.Value, 0, 1) : null;

    public bool CanPause => Pausable.Contains(Status);

    public bool CanResume => Resumable.Contains(Status);

    internal static DownloadTask? Parse(JsonElement e)
    {
        if (Flex.String(e, "id") is not { } id)
        {
            return null;
        }

        var additional = Jx.Object(e, "additional");
        var detail = additional is { } a ? Jx.Object(a, "detail") : null;
        var transfer = additional is { } t ? Jx.Object(t, "transfer") : null;
        return new DownloadTask(
            id,
            Jx.NonBlank(Flex.String(e, "title")) ?? string.Empty,
            Flex.String(e, "status") ?? "unknown",
            Flex.NonNegativeLong(e, "size"),
            transfer is { } x ? Flex.NonNegativeLong(x, "size_downloaded") : null,
            transfer is { } y ? Flex.NonNegativeLong(y, "size_uploaded") : null,
            transfer is { } z ? Flex.NonNegativeLong(z, "speed_download") : null,
            transfer is { } w ? Flex.NonNegativeLong(w, "speed_upload") : null,
            detail is { } d ? Jx.NonBlank(Flex.String(d, "destination")) : null);
    }
}

/// <summary>Global speeds; an unreported speed is null.</summary>
public sealed record DownloadStatistic(long? DownloadSpeed, long? UploadSpeed);

/// <summary>
/// Download Station. Each API is capped at the version this client implements (Task 3, Statistic 1), never
/// at the highest version the NAS advertises; the request format follows
/// SYNO.API.Info (normally not JSON on this legacy API). Tasks are created from an address or a local .torrent file.
/// </summary>
public sealed class DownloadStationService
{
    public static readonly DsmApi TaskApi = new("SYNO.DownloadStation.Task", 3);
    public static readonly DsmApi StatisticApi = new("SYNO.DownloadStation.Statistic", 1);

    /// <summary>
    /// The most tasks one list keeps (chosen bound): beyond it the list is cut and marked incomplete, never shown as whole. The
    /// answer itself is bounded by the JSON envelope limit (64 MiB).
    /// </summary>
    public const int MaxListedTasks = 10_000;

    private readonly DsmTransport _transport;
    private readonly TimeProvider _time;

    public DownloadStationService(DsmTransport transport)
        : this(transport, TimeProvider.System)
    {
    }

    public DownloadStationService(DsmTransport transport, TimeProvider time)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Compatibility view of <see cref="ReadListAsync"/>: the tasks only.</summary>
    public async Task<IReadOnlyList<DownloadTask>> ListAsync(CancellationToken cancellationToken = default) =>
        (await ReadListAsync(cancellationToken).ConfigureAwait(false)).Items;

    /// <summary>
    /// Lists every task in one request (the measured shape: <c>offset=0</c>, <c>limit=-1</c>; paging of this API is not measured, so none is
    /// used) and states how complete the answer is: complete only when DSM reports a <c>total</c> equal to the tasks received;
    /// a larger total or more than <see cref="MaxListedTasks"/> tasks is incomplete; no readable total is unconfirmed.
    /// </summary>
    public async Task<ListReading<DownloadTask>> ReadListAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["additional"] = DsmParameter.String("detail,transfer,file"),
        };
        using var envelope = await _transport.ReadAsync(TaskApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var tasks = Jx.Array(data, "tasks").Select(DownloadTask.Parse).OfType<DownloadTask>().ToList();
        return ListReading<DownloadTask>.FromAll(tasks, Flex.NonNegativeLong(data, "total"), MaxListedTasks, _time.GetUtcNow());
    }

    /// <summary>Global speeds. A failure is tolerated and gives null, except an expired session which is rethrown.</summary>
    public async Task<DownloadStatistic?> GetStatisticAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var envelope = await _transport.ReadAsync(StatisticApi, "getinfo", cancellationToken: cancellationToken).ConfigureAwait(false);
            var data = envelope.RequireData();
            return new DownloadStatistic(Flex.NonNegativeLong(data, "speed_download"), Flex.NonNegativeLong(data, "speed_upload"));
        }
        catch (DsmException ex) when (ex.Kind != DsmErrorKind.SessionExpired && ex.Kind != DsmErrorKind.Cancelled)
        {
            return null;
        }
    }

    /// <summary>Adds a URL or magnet link. An empty destination lets DSM use its default folder.</summary>
    public Task CreateAsync(string uri, string? destination, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["uri"] = uri.Trim() };
        if (!string.IsNullOrWhiteSpace(destination))
        {
            parameters["destination"] = destination.Trim();
        }

        return _transport.PerformAsync(TaskApi, "create", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>Adds a task from a local .torrent file (multipart upload of the <c>file</c> part).</summary>
    public async Task CreateFromTorrentAsync(
        string localPath, string? destination, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        var resolved = await _transport.ResolveAsync(TaskApi, cancellationToken).ConfigureAwait(false);
        var fields = new Dictionary<string, string>
        {
            ["api"] = resolved.Name,
            ["version"] = resolved.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["method"] = "create",
        };
        if (!string.IsNullOrWhiteSpace(destination))
        {
            fields["destination"] = destination.Trim();
        }

        await _transport.UploadFileAsync(
            TaskApi, fields, localPath, Path.GetFileName(localPath), progress, cancellationToken, "file", TimeSpan.FromSeconds(120), "create").ConfigureAwait(false);
    }

    public Task PauseAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default) => IdsAsync("pause", ids, null, cancellationToken);

    public Task ResumeAsync(IEnumerable<string> ids, CancellationToken cancellationToken = default) => IdsAsync("resume", ids, null, cancellationToken);

    public Task DeleteAsync(IEnumerable<string> ids, bool forceComplete, CancellationToken cancellationToken = default) =>
        IdsAsync("delete", ids, forceComplete, cancellationToken);

    /// <summary>Ids sorted ascending and joined with commas; nothing is sent for an empty set.</summary>
    public static string JoinIds(IEnumerable<string> ids) => string.Join(',', ids.Distinct().OrderBy(i => i, StringComparer.Ordinal));

    private Task IdsAsync(string method, IEnumerable<string> ids, bool? forceComplete, CancellationToken cancellationToken)
    {
        var joined = JoinIds(ids);
        if (joined.Length == 0)
        {
            return Task.CompletedTask;
        }

        var parameters = new Dictionary<string, DsmParameter> { ["id"] = joined };
        if (forceComplete is { } force)
        {
            parameters["force_complete"] = DsmParameter.Boolean(force);
        }

        return _transport.PerformAsync(TaskApi, method, parameters, cancellationToken: cancellationToken);
    }
}
