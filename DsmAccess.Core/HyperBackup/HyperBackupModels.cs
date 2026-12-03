using System.Globalization;
using System.Text.Json;
using DsmAccess.Core.Common;

namespace DsmAccess.Core.HyperBackup;

/// <summary>
/// Progress block of a running task. Sizes and counters arrive as strings. A figure DSM did not report (or
/// reported unreadably) is null, never 0. <see cref="ShowsPercentage"/> and <see cref="CanCancel"/> keep the
/// measured default false: they only decide what is offered, and an absent flag never offers more.
/// </summary>
public sealed record HyperBackupProgress(
    string Step,
    int? Percentage,
    bool ShowsPercentage,
    bool CanCancel,
    long? AverageSpeed,
    long? TotalSize,
    long? ProcessedSize,
    long? TransmittedSize,
    long? ScannedFileCount,
    long? CountedFileCount,
    string? CurrentApplication)
{
    internal static HyperBackupProgress Parse(JsonElement e) => new(
        Flex.String(e, "step") ?? string.Empty,
        Flex.Percent(e, "progress"),
        Flex.Bool(e, "show_progress") ?? false,
        Flex.Bool(e, "can_cancel") ?? false,
        Flex.NonNegativeLong(e, "avg_speed"),
        Flex.NonNegativeLong(e, "total_size"),
        Flex.NonNegativeLong(e, "processed_size"),
        Flex.NonNegativeLong(e, "transmitted_size"),
        Flex.NonNegativeLong(e, "scan_file_count"),
        Flex.NonNegativeLong(e, "counted_file_count"),
        Jx.NonBlank(Flex.String(e, "current_app")));
}

/// <summary>Live answer of <c>SYNO.Backup.Task status</c>.</summary>
public sealed record HyperBackupTaskState(long TaskId, string State, string Status, HyperBackupProgress? Progress)
{
    internal static HyperBackupTaskState? Parse(JsonElement e)
    {
        if (Flex.Long(e, "task_id") is not { } id || Flex.String(e, "state") is not { } state || Flex.String(e, "status") is not { } status)
        {
            return null;
        }

        var progress = Jx.Object(e, "progress") is { } p ? HyperBackupProgress.Parse(p) : null;
        return new HyperBackupTaskState(id, state, status, progress);
    }
}

/// <summary>
/// One Hyper Backup task. <see cref="Live"/> is filled for tasks whose listed status is not "none" when this read of its live state
/// succeeded; when it failed, <see cref="LiveFailure"/> says why and <see cref="PreviousLive"/> keeps the last state read earlier (with
/// <see cref="PreviousLiveReadAt"/>), which is stale and only shown as such.
/// </summary>
public sealed record HyperBackupTask(
    long TaskId,
    string Name,
    long RepositoryId,
    string TargetId,
    string TargetType,
    string TransferType,
    string Type,
    string State,
    string Status,
    string? DataType,
    bool IsEncrypted,
    HyperBackupTaskState? Live = null)
{
    /// <summary>The only listed status that is measured to mean "idle"; a backup may be started only from it.</summary>
    public const string IdleStatus = "none";

    /// <summary>When the task list (and <see cref="Live"/>, if any) was read; null for a task built without a read.</summary>
    public DateTimeOffset? ReadAt { get; init; }

    /// <summary>Why the live state of this read is missing (a listed busy task whose <c>status</c> read failed); null otherwise.</summary>
    public Exception? LiveFailure { get; init; }

    /// <summary>The live state of an earlier read, kept only while the current read failed. Stale: never decides an action.</summary>
    public HyperBackupTaskState? PreviousLive { get; init; }

    public DateTimeOffset? PreviousLiveReadAt { get; init; }

    public bool LiveUnavailable => LiveFailure is not null;

    /// <summary>The current live status, else the listed status of this read (both current); a stale state is never used here.</summary>
    public string EffectiveStatus => Live?.Status ?? Status;

    public string EffectiveState => Live?.State ?? State;

    public bool IsRunning => EffectiveStatus is "backup" or "canceling";

    /// <summary>Never inferred from the status: a running task without a current progress block cannot be cancelled.</summary>
    public bool CanCancel => Live?.Progress?.CanCancel ?? false;

    /// <summary>
    /// Only from the measured idle status, and not while the live state is unknown: an unknown status (for example "defragmenting")
    /// is not proof that nothing runs.
    /// </summary>
    public bool CanBackUp => !LiveUnavailable && EffectiveStatus == IdleStatus;

    /// <summary>Token that selects the destination label: the transfer type, or the target type when it is empty.</summary>
    public string DestinationToken => string.IsNullOrEmpty(TransferType) ? TargetType : TransferType;

    internal static HyperBackupTask? Parse(JsonElement e)
    {
        if (Flex.Long(e, "task_id") is not { } id || Flex.String(e, "name") is not { } name
            || Flex.String(e, "state") is not { } state || Flex.String(e, "status") is not { } status)
        {
            return null;
        }

        return new HyperBackupTask(
            id, name, Flex.Long(e, "repo_id") ?? -1, Flex.String(e, "target_id") ?? string.Empty, Flex.String(e, "target_type") ?? string.Empty,
            Flex.String(e, "transfer_type") ?? string.Empty, Flex.String(e, "type") ?? string.Empty, state, status,
            Flex.String(e, "data_type"), Flex.Bool(e, "data_enc") ?? false);
    }
}

/// <summary>Destination information of a task (<c>SYNO.Backup.Target get</c>).</summary>
public sealed record HyperBackupTarget(
    bool SupportsDownload,
    bool SupportsFilter,
    bool SupportsStatistics,
    string? HostName,
    string? FormatType,
    bool IsCompressed,
    bool IsEncrypted,
    bool SupportsMultipleVersions,
    DateTimeOffset? LastIntegrityCheck)
{
    internal static HyperBackupTarget Parse(JsonElement e)
    {
        var capability = Jx.Object(e, "capability");
        return new HyperBackupTarget(
            capability is { } c && (Flex.Bool(c, "support_download") ?? false),
            capability is { } f && (Flex.Bool(f, "support_filter") ?? false),
            capability is { } s && (Flex.Bool(s, "support_statistics") ?? false),
            Flex.String(e, "host_name"),
            Flex.String(e, "format_type"),
            Flex.Bool(e, "data_comp") ?? false,
            Flex.Bool(e, "data_enc") ?? false,
            Flex.Bool(e, "support_multi_version") ?? false,
            Flex.UnixSeconds(e, "last_detect_time"));
    }
}

/// <summary>One stored backup version. The version id is a string and is sent back as a string.</summary>
public sealed record HyperBackupVersion(string VersionId, string Status, bool IsLocked, bool HasHistory, DateTimeOffset? Started, DateTimeOffset? Completed)
{
    /// <summary>Completion minus start; null when either is missing or the result would be negative.</summary>
    public TimeSpan? Duration => Started is { } s && Completed is { } c && c >= s ? c - s : null;

    internal static HyperBackupVersion? Parse(JsonElement e)
    {
        if (Flex.String(e, "version_id") is not { } id || Flex.String(e, "status") is not { } status)
        {
            return null;
        }

        return new HyperBackupVersion(
            id, status, Flex.Bool(e, "locked") ?? false, Flex.Bool(e, "has_history") ?? false, Flex.UnixSeconds(e, "timestamp"), Flex.UnixSeconds(e, "complete_time"));
    }
}

/// <summary>An entry of a backup version's folder tree. <see cref="Path"/> is relative to the backup root, without a leading slash.</summary>
public sealed record HyperBackupEntry(string Name, string Path, bool IsFolder, long? Size, DateTimeOffset? Modified, bool IsDamaged, bool WarnsAgainstRestore)
{
    internal static HyperBackupEntry? Parse(JsonElement e)
    {
        if (Flex.String(e, "name") is not { } name || Flex.String(e, "path") is not { } path)
        {
            return null;
        }

        var folder = string.Equals(Flex.String(e, "type") ?? "File", "Folder", StringComparison.OrdinalIgnoreCase);
        return new HyperBackupEntry(
            name, path, folder, Flex.NonNegativeLong(e, "size"), Flex.UnixSeconds(e, "mtime"),
            Flex.Bool(e, "is_bad") ?? false, Flex.Bool(e, "restore_unsafe_warn") ?? false);
    }
}

public sealed record HyperBackupLogEntry(string Time, string Level, string Event, string? User)
{
    private static readonly string[] TimeFormats = ["yyyy/MM/dd HH:mm:ss"];

    /// <summary>The parsed local time, or null when DSM sent something else (the raw text is then shown).</summary>
    public DateTime? ParsedTime =>
        DateTime.TryParseExact(Time, TimeFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var t) ? t : null;

    internal static HyperBackupLogEntry? Parse(JsonElement e) =>
        Flex.String(e, "event") is { } ev
            ? new HyperBackupLogEntry(Flex.String(e, "time") ?? string.Empty, Flex.String(e, "level") ?? string.Empty, ev, Jx.NonBlank(Flex.String(e, "user")))
            : null;
}

/// <summary>
/// One page of a task log. The positional counters keep the measured display defaults; <see cref="ReportedErrors"/> and
/// <see cref="ReportedWarnings"/> are the counters exactly as DSM reported them (null when absent or unreadable), the only form that may be
/// used as evidence.
/// </summary>
public sealed record HyperBackupLogPage(IReadOnlyList<HyperBackupLogEntry> Entries, long Total, long ErrorCount, long WarningCount, long InfoCount)
{
    public long? ReportedTotal { get; init; }

    public long? ReportedErrors { get; init; }

    public long? ReportedWarnings { get; init; }
}

/// <summary>Size and change counters of one run.</summary>
public sealed record HyperBackupRun(DateTimeOffset? EndTime, long? NewFiles, long? ModifiedFiles, long? DeletedFiles, long? SourceSize, long? TargetSize);

/// <summary>Statistics of the latest and the previous run (index 0 is the previous run, the last item the latest).</summary>
public sealed record HyperBackupStatistics(HyperBackupRun? LatestRun, HyperBackupRun? PreviousRun)
{
    internal static HyperBackupStatistics Parse(JsonElement data)
    {
        var sources = Jx.Array(data, "source_previous_next_list").ToList();
        var targets = Jx.Array(data, "target_previous_next_list").ToList();

        HyperBackupRun? Run(int index)
        {
            if (index < 0 || index >= sources.Count)
            {
                return null;
            }

            var s = sources[index];
            if (Flex.UnixSeconds(s, "end_time") is not { } end)
            {
                return null;
            }

            long? targetSize = index < targets.Count ? Flex.NonNegativeLong(targets[index], "target_size") : null;
            return new HyperBackupRun(
                end, Flex.NonNegativeLong(s, "new_count"), Flex.NonNegativeLong(s, "modify_count"), Flex.NonNegativeLong(s, "delete_count"),
                Flex.NonNegativeLong(s, "source_size"), targetSize);
        }

        return new HyperBackupStatistics(Run(sources.Count - 1), sources.Count >= 2 ? Run(0) : null);
    }
}

/// <summary>A shared folder that can receive restored data; <see cref="RealPath"/> is the physical path such as /volume1/Documents.</summary>
public sealed record HyperBackupDestination(string Name, string SharePath, string RealPath);

/// <summary>Pure helpers shared by the service and the tests.</summary>
public static class HyperBackupPaths
{
    /// <summary>
    /// Maps a share path (/Documents/2026) to the physical path (/volume1/Documents/2026). The match is on "/name" exactly or "/name/" as a prefix.
    /// Returns null when the path is not inside a known share.
    /// </summary>
    public static string? PhysicalPath(string sharePath, IEnumerable<HyperBackupDestination> destinations)
    {
        foreach (var d in destinations)
        {
            var prefix = "/" + d.Name;
            if (sharePath.Equals(prefix, StringComparison.Ordinal))
            {
                return d.RealPath;
            }

            if (sharePath.StartsWith(prefix + "/", StringComparison.Ordinal))
            {
                return d.RealPath.TrimEnd('/') + sharePath[prefix.Length..];
            }
        }

        return null;
    }

    /// <summary>Folders first, then by name (natural order).</summary>
    public static IOrderedEnumerable<HyperBackupEntry> Order(IEnumerable<HyperBackupEntry> entries) =>
        entries.OrderByDescending(e => e.IsFolder).ThenBy(e => e.Name, NaturalComparer.Instance);

    /// <summary>The parent of a relative node ("a/b" becomes "a", "a" becomes the root "").</summary>
    public static string Parent(string node)
    {
        var slash = node.LastIndexOf('/');
        return slash < 0 ? string.Empty : node[..slash];
    }
}
