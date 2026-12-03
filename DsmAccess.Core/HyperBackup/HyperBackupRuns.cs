namespace DsmAccess.Core.HyperBackup;

/// <summary>The task list of one read: every task, when it was read, and which busy tasks have no current live state.</summary>
public sealed record HyperBackupTaskList(IReadOnlyList<HyperBackupTask> Tasks, DateTimeOffset ReadAt)
{
    public IReadOnlyList<HyperBackupTask> Unavailable => Tasks.Where(t => t.LiveUnavailable).ToList();
}

/// <summary>What a finished run of a task is shown as. Only <see cref="Succeeded"/> says that a backup succeeded.</summary>
public enum HyperBackupRunOutcome
{
    /// <summary>DSM recorded the run's version with the status <c>success</c>.</summary>
    Succeeded,

    /// <summary>DSM recorded the run's version with the status <c>cancel</c>.</summary>
    Cancelled,

    /// <summary>DSM logged new error entries for the task and recorded no successful or cancelled version for the run.</summary>
    Failed,

    /// <summary>No evidence decides (see <see cref="HyperBackupRunReason"/>); the program does not guess.</summary>
    Unknown,
}

/// <summary>The evidence behind a <see cref="HyperBackupRunOutcome"/>.</summary>
public enum HyperBackupRunReason
{
    VersionSucceeded,
    VersionCancelled,

    /// <summary>The run's version has another status and new errors were logged.</summary>
    VersionOtherStatusWithErrors,

    /// <summary>No version of the run, and new errors were logged.</summary>
    ErrorsLogged,

    /// <summary>The run's version has a status other than success/cancel/backup and no new errors are known.</summary>
    VersionOtherStatus,

    /// <summary>The run's version is still listed as in progress (<c>backup</c>).</summary>
    VersionStillInProgress,

    /// <summary>No new version and no new logged error: nothing says how the run ended.</summary>
    NoEvidence,

    /// <summary>More than one version could belong to the run.</summary>
    AmbiguousVersions,

    /// <summary>The versions or the log could not be read when the run ended.</summary>
    EvidenceUnreadable,

    /// <summary>The state before the run could not be read, so no version can be attributed to it.</summary>
    BaselineUnavailable,

    /// <summary>The task is no longer listed.</summary>
    TaskGone,
}

/// <summary>
/// The measured evidence of a task at one moment: its versions (<c>version_id</c>, <c>status</c> success / cancel /
/// backup or another raw value) and the log counters DSM reports (<c>error_count</c>, <c>warn_count</c>; null when not reported).
/// </summary>
public sealed record HyperBackupRunEvidence(IReadOnlyList<HyperBackupVersion> Versions, long? LogErrors, long? LogWarnings, DateTimeOffset ReadAt);

/// <summary>The judged end of one observed run, kept for the session so it can be read later.</summary>
public sealed record HyperBackupRunResult(
    long TaskId,
    string TaskName,
    HyperBackupRunOutcome Outcome,
    HyperBackupRunReason Reason,
    string? VersionId,
    string? VersionStatus,
    long? NewErrors,
    bool CancelRequested,
    DateTimeOffset FirstSeenRunning,
    DateTimeOffset EndSeen);

/// <summary>
/// Judges the end of a run from measured evidence only. The run's version is the one version that did not exist before the
/// run was first seen, or that was listed as in progress (<c>backup</c>) then; versions are compared by id, never by clock (NAS and PC clocks are
/// not correlated). New errors are the growth of DSM's <c>error_count</c> since the run was first seen (a smaller count means the log was cleared:
/// unknown). A transition from running to not running alone is never success.
/// </summary>
public static class HyperBackupRunJudge
{
    public static HyperBackupRunResult Judge(
        HyperBackupTask task, HyperBackupRunEvidence? before, HyperBackupRunEvidence? after, bool cancelRequested, DateTimeOffset firstSeen, DateTimeOffset endSeen)
    {
        HyperBackupRunResult Result(HyperBackupRunOutcome outcome, HyperBackupRunReason reason, HyperBackupVersion? version = null, long? errors = null) =>
            new(task.TaskId, task.Name, outcome, reason, version?.VersionId, version?.Status, errors, cancelRequested, firstSeen, endSeen);

        if (before is null)
        {
            return Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.BaselineUnavailable);
        }

        if (after is null)
        {
            return Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.EvidenceUnreadable);
        }

        var known = before.Versions.Select(v => v.VersionId).ToHashSet(StringComparer.Ordinal);
        var inProgress = before.Versions.Where(v => v.Status == "backup").Select(v => v.VersionId).ToHashSet(StringComparer.Ordinal);
        var candidates = after.Versions.Where(v => !known.Contains(v.VersionId) || inProgress.Contains(v.VersionId))
            .DistinctBy(v => v.VersionId, StringComparer.Ordinal).ToList();
        long? newErrors = before.LogErrors is { } b && after.LogErrors is { } a && a >= b ? a - b : null;

        if (candidates.Count > 1)
        {
            return Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.AmbiguousVersions, errors: newErrors);
        }

        if (candidates.Count == 1)
        {
            var version = candidates[0];
            return version.Status switch
            {
                "success" => Result(HyperBackupRunOutcome.Succeeded, HyperBackupRunReason.VersionSucceeded, version, newErrors),
                "cancel" => Result(HyperBackupRunOutcome.Cancelled, HyperBackupRunReason.VersionCancelled, version, newErrors),
                "backup" => Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.VersionStillInProgress, version, newErrors),
                _ when newErrors > 0 => Result(HyperBackupRunOutcome.Failed, HyperBackupRunReason.VersionOtherStatusWithErrors, version, newErrors),
                _ => Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.VersionOtherStatus, version, newErrors),
            };
        }

        return newErrors > 0
            ? Result(HyperBackupRunOutcome.Failed, HyperBackupRunReason.ErrorsLogged, errors: newErrors)
            : Result(HyperBackupRunOutcome.Unknown, HyperBackupRunReason.NoEvidence, errors: newErrors);
    }
}

/// <summary>A run being watched: when it was first seen running, the evidence before it, and whether a cancellation was seen.</summary>
public sealed record HyperBackupRunWatch(long TaskId, string TaskName, DateTimeOffset FirstSeen, bool CancelRequested, bool BaselineRead, HyperBackupRunEvidence? Baseline);

/// <summary>What one observation of the task list changed.</summary>
public sealed record HyperBackupRunTransitions(IReadOnlyList<HyperBackupTask> Started, IReadOnlyList<(HyperBackupTask Task, HyperBackupRunWatch Watch)> Ended);

/// <summary>
/// Follows runs across refreshes and keeps the last judged result of every task for the session (memory only), so they can be read later.
/// One per session (WinForms <c>AppSession.HyperBackupRuns</c>), so closing and reopening the Hyper Backup
/// window keeps both the watched runs and the results. Thread-safe. Only tasks whose running state is known take part: a listed task that is
/// running is observed even when its live read failed (the list itself is current), a task that is no longer listed ends as
/// <see cref="HyperBackupRunReason.TaskGone"/>.
/// </summary>
public sealed class HyperBackupRunTracker
{
    private readonly object _gate = new();
    private readonly Dictionary<long, HyperBackupRunWatch> _watching = [];
    private readonly Dictionary<long, HyperBackupRunResult> _results = [];

    public HyperBackupRunTransitions Observe(IReadOnlyList<HyperBackupTask> tasks, DateTimeOffset now)
    {
        var started = new List<HyperBackupTask>();
        var ended = new List<(HyperBackupTask, HyperBackupRunWatch)>();
        lock (_gate)
        {
            var listed = new HashSet<long>();
            foreach (var task in tasks)
            {
                listed.Add(task.TaskId);
                if (task.IsRunning)
                {
                    var cancelling = task.EffectiveStatus == "canceling";
                    if (_watching.TryGetValue(task.TaskId, out var watch))
                    {
                        if (cancelling && !watch.CancelRequested)
                        {
                            _watching[task.TaskId] = watch with { CancelRequested = true };
                        }
                    }
                    else
                    {
                        _watching[task.TaskId] = new HyperBackupRunWatch(task.TaskId, task.Name, now, cancelling, false, null);
                        started.Add(task);
                    }
                }
                else if (_watching.Remove(task.TaskId, out var finished))
                {
                    ended.Add((task, finished));
                }
            }

            foreach (var id in _watching.Keys.Where(id => !listed.Contains(id)).ToList())
            {
                var watch = _watching[id];
                _watching.Remove(id);
                _results[id] = new HyperBackupRunResult(
                    id, watch.TaskName, HyperBackupRunOutcome.Unknown, HyperBackupRunReason.TaskGone,
                    null, null, null, watch.CancelRequested, watch.FirstSeen, now);
            }
        }

        return new HyperBackupRunTransitions(started, ended);
    }

    /// <summary>Records the evidence before a run (null = the read failed). Ignored when the run is no longer watched.</summary>
    public void SetBaseline(long taskId, HyperBackupRunEvidence? baseline)
    {
        lock (_gate)
        {
            if (_watching.TryGetValue(taskId, out var watch) && !watch.BaselineRead)
            {
                _watching[taskId] = watch with { BaselineRead = true, Baseline = baseline };
            }
        }
    }

    /// <summary>Judges an ended run with the evidence read after it (null = the read failed) and keeps the result.</summary>
    public HyperBackupRunResult Complete(HyperBackupTask task, HyperBackupRunWatch watch, HyperBackupRunEvidence? after, DateTimeOffset now)
    {
        var result = HyperBackupRunJudge.Judge(task, watch.Baseline, after, watch.CancelRequested, watch.FirstSeen, now);
        lock (_gate)
        {
            _results[task.TaskId] = result;
        }

        return result;
    }

    public bool IsWatching(long taskId)
    {
        lock (_gate)
        {
            return _watching.ContainsKey(taskId);
        }
    }

    /// <summary>When the watched run of the task was first seen running, or null when none is watched.</summary>
    public DateTimeOffset? WatchedSince(long taskId)
    {
        lock (_gate)
        {
            return _watching.TryGetValue(taskId, out var watch) ? watch.FirstSeen : null;
        }
    }

    public HyperBackupRunResult? LastResult(long taskId)
    {
        lock (_gate)
        {
            return _results.GetValueOrDefault(taskId);
        }
    }

    public IReadOnlyList<HyperBackupRunResult> Results
    {
        get
        {
            lock (_gate)
            {
                return _results.Values.OrderBy(r => r.EndSeen).ToList();
            }
        }
    }
}
