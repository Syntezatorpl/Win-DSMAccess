using System.Text.Json;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.HyperBackup;

/// <summary>
/// Hyper Backup. Every API advertises requestFormat JSON, so strings are JSON-quoted by <see cref="DsmParameter"/>.
/// Task, Target and the explorer APIs are pinned to version 1; Version works only on version 2. The app monitors and restores backups:
/// it does not create, edit or delete tasks.
/// </summary>
public sealed class HyperBackupService
{
    public static readonly DsmApi TaskApi = new("SYNO.Backup.Task", 1);
    public static readonly DsmApi TargetApi = new("SYNO.Backup.Target", 1);
    public static readonly DsmApi VersionApi = new("SYNO.Backup.Version", 2, 2);
    public static readonly DsmApi LogApi = new("SYNO.SDS.Backup.Client.Common.Log", 1);
    public static readonly DsmApi StatisticApi = new("SYNO.SDS.Backup.Client.Common.Statistic", 1);
    public static readonly DsmApi ExploreFolderApi = new("SYNO.SDS.Backup.Client.Explore.Folder", 1);
    public static readonly DsmApi ExploreFileApi = new("SYNO.SDS.Backup.Client.Explore.File", 1);

    /// <summary><c>copy</c> fails with error 4401 without it; it is sent on every explorer mutation and on download.</summary>
    public const string ExploreBackend = "HyperBackup-backend";

    /// <summary>DSM may take minutes to prepare a file before the first byte; any received byte restarts the timer.</summary>
    public static readonly TimeSpan DownloadIdleTimeout = TimeSpan.FromSeconds(300);

    public const int LogPageSize = 200;

    private static readonly DsmApi FileStationListApi = new("SYNO.FileStation.List", 2);

    /// <summary>Status reads in flight at most while the task list is read (chosen bound).</summary>
    public const int StatusConcurrency = BoundedReads.DefaultConcurrency;

    private readonly DsmTransport _transport;
    private readonly TimeProvider _time;

    public HyperBackupService(DsmTransport transport)
        : this(transport, TimeProvider.System)
    {
    }

    public HyperBackupService(DsmTransport transport, TimeProvider time)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    /// <summary>Compatibility view of <see cref="ReadTasksAsync"/> (no earlier read to carry over).</summary>
    public async Task<IReadOnlyList<HyperBackupTask>> ListTasksAsync(CancellationToken cancellationToken = default) =>
        (await ReadTasksAsync(null, cancellationToken).ConfigureAwait(false)).Tasks;

    /// <summary>
    /// Lists the tasks sorted by name and reads the live state of every task whose listed status is not "none", at most
    /// <see cref="StatusConcurrency"/> at a time. A session end (106/107/119) in any status read ends the whole read and propagates
    /// instead of being swallowed. Any other failure belongs to its task: <see cref="HyperBackupTask.LiveFailure"/>
    /// is set and the live state of <paramref name="previous"/> (if any) is kept as <see cref="HyperBackupTask.PreviousLive"/> with its time,
    /// so a stale value is shown as stale, never as current.
    /// </summary>
    public async Task<HyperBackupTaskList> ReadTasksAsync(IReadOnlyList<HyperBackupTask>? previous, CancellationToken cancellationToken = default)
    {
        List<HyperBackupTask> tasks;
        using (var envelope = await _transport.ReadAsync(TaskApi, "list", cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            tasks = Jx.Array(envelope.RequireData(), "task_list").Select(HyperBackupTask.Parse).OfType<HyperBackupTask>()
                .OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
        }

        var readAt = _time.GetUtcNow();
        var busy = tasks.Where(t => t.Status != HyperBackupTask.IdleStatus).ToList();
        var states = await BoundedReads.ReadEachAsync(busy, (t, token) => GetStateAsync(t.TaskId, token), StatusConcurrency, cancellationToken)
            .ConfigureAwait(false);
        var byId = new Dictionary<long, ObjectRead<HyperBackupTaskState?>>();
        for (var i = 0; i < busy.Count; i++)
        {
            byId[busy[i].TaskId] = states[i];
        }

        var earlier = previous?.GroupBy(t => t.TaskId).ToDictionary(g => g.Key, g => g.First()) ?? [];
        for (var i = 0; i < tasks.Count; i++)
        {
            var task = tasks[i] with { ReadAt = readAt };
            if (byId.TryGetValue(task.TaskId, out var read))
            {
                if (read.Succeeded)
                {
                    task = task with { Live = read.Value };
                }
                else
                {
                    var old = earlier.GetValueOrDefault(task.TaskId);
                    var (stale, staleAt) = old?.Live is { } live ? (live, old.ReadAt) : (old?.PreviousLive, old?.PreviousLiveReadAt);
                    task = task with { LiveFailure = read.Failure, PreviousLive = stale, PreviousLiveReadAt = stale is null ? null : staleAt };
                }
            }

            tasks[i] = task;
        }

        return new HyperBackupTaskList(tasks, readAt);
    }

    /// <summary>
    /// The measured evidence of a task now: its versions and the log counters of the first log page. A session end and a cancellation
    /// propagate; the caller decides what any other failure means (the run is then <see cref="HyperBackupRunReason.EvidenceUnreadable"/>).
    /// </summary>
    public async Task<HyperBackupRunEvidence> ReadRunEvidenceAsync(long taskId, CancellationToken cancellationToken = default)
    {
        var versions = await ListVersionsAsync(taskId, cancellationToken).ConfigureAwait(false);
        var log = await GetLogAsync(taskId, 0, 1, cancellationToken).ConfigureAwait(false);
        return new HyperBackupRunEvidence(versions, log.ReportedErrors, log.ReportedWarnings, _time.GetUtcNow());
    }

    public async Task<HyperBackupTaskState?> GetStateAsync(long taskId, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(TaskApi, "status", TaskParams(taskId), cancellationToken: cancellationToken).ConfigureAwait(false);
        return HyperBackupTaskState.Parse(envelope.RequireData());
    }

    public async Task<HyperBackupTarget> GetTargetAsync(long taskId, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(TargetApi, "get", TaskParams(taskId), cancellationToken: cancellationToken).ConfigureAwait(false);
        return HyperBackupTarget.Parse(envelope.RequireData());
    }

    public async Task<IReadOnlyList<HyperBackupVersion>> ListVersionsAsync(long taskId, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(VersionApi, "list", TaskParams(taskId), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "version_info_list").Select(HyperBackupVersion.Parse).OfType<HyperBackupVersion>().ToList();
    }

    /// <summary>Statistics are optional: only call it when the target reports <see cref="HyperBackupTarget.SupportsStatistics"/>; failures are tolerated by the caller.</summary>
    public async Task<HyperBackupStatistics> GetStatisticsAsync(long taskId, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(StatisticApi, "get", TaskParams(taskId), cancellationToken: cancellationToken).ConfigureAwait(false);
        return HyperBackupStatistics.Parse(envelope.RequireData());
    }

    public async Task<HyperBackupLogPage> GetLogAsync(long taskId, int offset = 0, int limit = LogPageSize, CancellationToken cancellationToken = default)
    {
        var parameters = TaskParams(taskId);
        parameters["offset"] = DsmParameter.Integer(offset);
        parameters["limit"] = DsmParameter.Integer(limit);
        using var envelope = await _transport.ReadAsync(LogApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var entries = Jx.Array(data, "log_list").Select(HyperBackupLogEntry.Parse).OfType<HyperBackupLogEntry>().ToList();
        var total = Flex.NonNegativeLong(data, "total");
        var errors = Flex.NonNegativeLong(data, "error_count");
        var warnings = Flex.NonNegativeLong(data, "warn_count");
        return new HyperBackupLogPage(entries, total ?? entries.Count, errors ?? 0, warnings ?? 0, Flex.Long(data, "info_count") ?? 0)
        {
            ReportedTotal = total,
            ReportedErrors = errors,
            ReportedWarnings = warnings,
        };
    }

    // ---------------------------------------------------------------- run control

    /// <summary>Starts a backup. Only <c>task_id</c> is sent (no task_state).</summary>
    public Task BackUpAsync(long taskId, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(TaskApi, "backup", TaskParams(taskId), cancellationToken: cancellationToken);

    /// <summary>Cancels a run. DSM answers 4400 when <c>task_state</c> is missing, so the effective state is always sent.</summary>
    public Task CancelAsync(HyperBackupTask task, CancellationToken cancellationToken = default)
    {
        var parameters = TaskParams(task.TaskId);
        parameters["task_state"] = DsmParameter.String(task.EffectiveState);
        return _transport.PerformAsync(TaskApi, "cancel", parameters, cancellationToken: cancellationToken);
    }

    // ---------------------------------------------------------------- explorer

    /// <summary>The backup root comes from Folder.list (File.list refuses the root with 4400). The reply data is a bare array.</summary>
    public async Task<IReadOnlyList<HyperBackupEntry>> GetRootAsync(long taskId, string versionId, CancellationToken cancellationToken = default)
    {
        var parameters = Explore(taskId, versionId);
        using var envelope = await _transport.ReadAsync(ExploreFolderApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var items = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray() : Jx.Array(data, "files");
        return HyperBackupPaths.Order(items.Select(HyperBackupEntry.Parse).OfType<HyperBackupEntry>()).ToList();
    }

    /// <summary>Lists a folder; <paramref name="node"/> is relative to the backup root and has no leading slash.</summary>
    public async Task<IReadOnlyList<HyperBackupEntry>> ListEntriesAsync(long taskId, string versionId, string node, CancellationToken cancellationToken = default)
    {
        if (node.Length == 0)
        {
            return await GetRootAsync(taskId, versionId, cancellationToken).ConfigureAwait(false);
        }

        var parameters = Explore(taskId, versionId);
        parameters["node"] = DsmParameter.String(node.TrimStart('/'));
        using var envelope = await _transport.ReadAsync(ExploreFileApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return HyperBackupPaths.Order(Jx.Array(envelope.RequireData(), "files").Select(HyperBackupEntry.Parse).OfType<HyperBackupEntry>()).ToList();
    }

    /// <summary>
    /// "Restore to": copies the entry directly under <paramref name="physicalDestination"/> (a /volumeN/... path). Error 4462 means it already
    /// exists. Exactly one source: the request was measured with one entry only; what DSM does with several in one request is
    /// not measured, so several are refused before anything is sent (<see cref="ArgumentException"/>).
    /// </summary>
    public Task CopyAsync(
        long taskId, string versionId, string node, IReadOnlyList<string> sourcePaths, string physicalDestination, bool overwrite,
        CancellationToken cancellationToken = default)
    {
        RequireSingleSource(sourcePaths);
        var parameters = Explore(taskId, versionId);
        parameters["action"] = DsmParameter.String("copy");
        parameters["backend"] = DsmParameter.String(ExploreBackend);
        parameters["node"] = DsmParameter.String(node);
        parameters["source_path"] = DsmParameter.FromJson(sourcePaths);
        parameters["dest_path"] = DsmParameter.String(physicalDestination);
        parameters["overwrite"] = DsmParameter.Boolean(overwrite);
        return _transport.PerformAsync(ExploreFileApi, "copy", parameters, timeout: TimeSpan.FromSeconds(900), cancellationToken: cancellationToken);
    }

    /// <summary>
    /// "Restore to original location" of exactly one entry: the measured request (the DSM explorer's own "Restore") carries the
    /// entry as the one-element <c>source_path</c> and its own relative path as <c>dest_path</c>, with overwrite=true forced (the confirmation is
    /// the only safeguard). Several entries are refused before anything is sent: the first selected path as <c>dest_path</c> for a whole set
    /// has a multi-item meaning nobody measured (with overwrite forced, other entries could land on the first one's location).
    /// </summary>
    public Task RestoreInPlaceAsync(long taskId, string versionId, string node, string sourcePath, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrEmpty(sourcePath))
        {
            throw new ArgumentException("A backup entry is required.", nameof(sourcePath));
        }

        var parameters = Explore(taskId, versionId);
        parameters["action"] = DsmParameter.String("restore");
        parameters["backend"] = DsmParameter.String(ExploreBackend);
        parameters["node"] = DsmParameter.String(node);
        parameters["source_path"] = DsmParameter.FromJson(new[] { sourcePath });
        parameters["dest_path"] = DsmParameter.String(sourcePath);
        parameters["overwrite"] = DsmParameter.Boolean(true);
        return _transport.PerformAsync(ExploreFileApi, "restore", parameters, timeout: TimeSpan.FromSeconds(900), cancellationToken: cancellationToken);
    }

    /// <summary>The list form kept for callers: exactly one path, otherwise <see cref="ArgumentException"/> and nothing is sent.</summary>
    public Task RestoreInPlaceAsync(
        long taskId, string versionId, string node, IReadOnlyList<string> sourcePaths, CancellationToken cancellationToken = default)
    {
        RequireSingleSource(sourcePaths);
        return RestoreInPlaceAsync(taskId, versionId, node, sourcePaths[0], cancellationToken);
    }

    /// <summary>Restoring several entries in one request is not measured; the program restores one entry at a time.</summary>
    public static void RequireSingleSource(IReadOnlyList<string> sourcePaths)
    {
        ArgumentNullException.ThrowIfNull(sourcePaths);
        if (sourcePaths.Count != 1 || string.IsNullOrEmpty(sourcePaths[0]))
        {
            throw new ArgumentException(
                $"Exactly one backup entry can be restored per request (got {sourcePaths.Count}); several entries in one request are not a measured DSM contract.",
                nameof(sourcePaths));
        }
    }

    /// <summary>Builds the download parameters (also used by the tests): a single path as a JSON string, a fresh download id and the backend.</summary>
    public static Dictionary<string, DsmParameter> DownloadParameters(long taskId, string versionId, string node, string sourcePath, string downloadId)
    {
        var parameters = Explore(taskId, versionId);
        parameters["node"] = DsmParameter.String(node);
        parameters["source_path"] = DsmParameter.String(sourcePath);
        parameters["support_utf8_name"] = DsmParameter.Boolean(true);
        parameters["backend"] = DsmParameter.String(ExploreBackend);
        parameters["download_id"] = DsmParameter.String(downloadId);
        return parameters;
    }

    /// <summary>
    /// Downloads one file atomically (temporary file, then replace). The file name is appended to the CGI path; a 300 s idle timeout
    /// restarts with every received byte. Cancelling keeps any existing destination.
    /// </summary>
    public Task<long> DownloadAsync(
        long taskId, string versionId, string node, string sourcePath, string fileName, string destinationPath,
        IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default) =>
        _transport.DownloadNamedFileAsync(
            ExploreFileApi,
            "download",
            DownloadParameters(taskId, versionId, node, sourcePath, Guid.NewGuid().ToString("D")),
            fileName, // percent-encoded as one path segment by the transport
            destinationPath,
            DownloadIdleTimeout,
            progress,
            cancellationToken);

    // ---------------------------------------------------------------- restore destinations (File Station)

    /// <summary>Shared folders with a non-empty physical path, sorted by name.</summary>
    public async Task<IReadOnlyList<HyperBackupDestination>> ListDestinationsAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(0),
            ["sort_by"] = "name",
            ["sort_direction"] = "asc",
            ["onlywritable"] = DsmParameter.Boolean(true),
            ["additional"] = DsmParameter.FromJson(new[] { "real_path" }),
        };
        using var envelope = await _transport.ReadAsync(FileStationListApi, "list_share", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var result = new List<HyperBackupDestination>();
        foreach (var share in Jx.Array(envelope.RequireData(), "shares"))
        {
            var name = Flex.String(share, "name");
            var path = Flex.String(share, "path") ?? (name is null ? null : "/" + name);
            var real = Jx.Object(share, "additional") is { } a ? Flex.String(a, "real_path") : null;
            if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(path) && !string.IsNullOrWhiteSpace(real))
            {
                result.Add(new HyperBackupDestination(name, path, real));
            }
        }

        return result.OrderBy(d => d.Name, NaturalComparer.Instance).ToList();
    }


    public Task CreateFolderAsync(string parentPath, string name, CancellationToken cancellationToken = default) =>
        new FileStationService(_transport).CreateFolderAsync(parentPath, name, false, cancellationToken);

    // ---------------------------------------------------------------- helpers

    private static Dictionary<string, DsmParameter> TaskParams(long taskId) => new() { ["task_id"] = DsmParameter.Integer(taskId) };

    private static Dictionary<string, DsmParameter> Explore(long taskId, string versionId) => new()
    {
        ["task_id"] = DsmParameter.Integer(taskId),
        ["version_id"] = DsmParameter.String(versionId),
    };
}
