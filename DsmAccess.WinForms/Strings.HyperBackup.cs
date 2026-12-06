using DsmAccess.Core.HyperBackup;

namespace DsmAccess.WinForms;

/// <summary>Strings of Hyper Backup.</summary>
internal static partial class Strings
{
    public static string HbTitle => "Hyper Backup";
    public static string HbLoading => L("HbLoading");
    public static string HbSearchName => L("HbSearchName");
    public static string HbSearchWhat => L("HbSearchWhat");
    public static string HbListLabel => L("HbListLabel");
    public static string HbListName => NameOf(HbListLabel);
    public static string HbListDescription => L("HbListDescription");
    public static string HbColName => L("HbColName");
    public static string HbColDestination => L("HbColDestination");
    public static string HbColTarget => L("HbColTarget");
    public static string HbColState => L("HbColState");
    public static string HbColProgress => L("HbColProgress");
    public static string HbColEncryption => L("HbColEncryption");
    public static string HbBackUp => L("HbBackUp");
    public static string HbBackUpName => Plain(HbBackUp);
    public static string HbCancel => L("HbCancel");
    public static string HbCancelName => NameOf(HbCancel);
    public static string HbVersions => L("HbVersions");
    public static string HbVersionsName => NameOf(HbVersions);
    public static string HbLog => L("HbLog");
    public static string HbLogName => NameOf(HbLog);
    public static string HbCancelTitle => L("HbCancelTitle");
    public static string HbCancelMessage(string name) => L("HbCancelMessage", ("name", name));
    public static string HbCancelAction => L("HbCancelAction");
    public static string HbBackUpStarted(string n) => L("HbBackUpStarted", ("n", n));
    public static string HbCancelRequested(string n) => L("HbCancelRequested", ("n", n));
    public static string HbFailedWhile(string action, string reason) => L("HbFailedWhile", ("action", action), ("reason", reason));
    public static string HbActionStart => L("HbActionStart");
    public static string HbActionCancel => L("HbActionCancel");
    public static string HbSummary(int tasks, int running) => L("HbSummary", ("tasks", tasks), ("running", running));
    public static string HbNoTasks => L("HbNoTasks");

    public static string HbStatus(string raw) => raw switch
    {
        "none" => L("HbStatus.none"),
        "backup" => L("HbStatus.backup"),
        "canceling" => L("HbStatus.canceling"),
        _ => raw,
    };

    public static string HbStep(string raw) => raw switch
    {
        "prebackup" => L("HbStep.prebackup"),
        "backup_prepare" => L("HbStep.backup_prepare"),
        "app_backup" => L("HbStep.app_backup"),
        "data_backup" => L("HbStep.data_backup"),
        "config_backup" => L("HbStep.config_backup"),
        "backup_complete" => L("HbStep.backup_complete"),
        _ => raw,
    };

    public static string HbDestination(HyperBackupTask t) => t.DestinationToken switch
    {
        "image_local" or "local" => L("HbDestination.image_local"),
        "webdav" => "WebDAV",
        "rsync" or "rsync_ds" => L("HbDestination.rsync"),
        "image_remote" => L("HbDestination.image_remote"),
        var other => other,
    };

    public static string HbEncryption(bool encrypted) => encrypted ? L("HbEncryption.1") : L("HbEncryption.2");

    /// <summary>
    /// The progress cell. A current progress block is shown as read; an unreported percentage is "unknown", never 0. When this read
    /// of the live state failed, the cell says so and an earlier state is shown only as stale, with its read time.
    /// </summary>
    public static string HbProgressCell(HyperBackupTask t)
    {
        if (t.LiveUnavailable)
        {
            return t.PreviousLive?.Progress is { } old && t.PreviousLiveReadAt is { } at
                ? L("HbProgressCell.1", ("date", Formatters.Date(at.LocalDateTime)), ("progress", HbProgressText(old)))
                : L("HbProgressCell.2");
        }

        return t.Live?.Progress is { } p ? HbProgressText(p) : L("HbProgressCell.3");
    }

    private static string HbProgressText(HyperBackupProgress p) => !p.ShowsPercentage
        ? HbStep(p.Step)
        : p.Percentage is { } percent ? $"{HbStep(p.Step)}, {percent}%" : L("HbProgressText", ("step", HbStep(p.Step)));

    /// <summary>The state cell: DSM's status of this read, marked when the live state could not be read.</summary>
    public static string HbStateCell(HyperBackupTask t) => t.LiveUnavailable
        ? L("HbStateCell", ("status", HbStatus(t.EffectiveStatus)))
        : HbStatus(t.EffectiveStatus);

    public static string HbUnavailableSummary(IReadOnlyList<HyperBackupTask> tasks, string reason) => L("HbUnavailableSummary", ("tasks", string.Join(", ", tasks.Select(t => t.Name))), ("reason", reason));

    // ---- observed runs
    public static string HbColLastRun => L("HbColLastRun");
    public static string HbLastRunNone => L("HbLastRunNone");
    public static string HbLastRunWatching(DateTimeOffset since) => L("HbLastRunWatching", ("since", Formatters.Date(since.LocalDateTime)));

    public static string HbLastRunCell(HyperBackupRunResult? result, bool watching, DateTimeOffset? since) =>
        watching && since is { } s ? HbLastRunWatching(s) : result is null ? HbLastRunNone : HbRunResult(result);

    /// <summary>
    /// How an observed run ended, with its evidence. Only a version DSM recorded as successful is called a success; the end of
    /// the "running" state alone is never one.
    /// </summary>
    public static string HbRunResult(HyperBackupRunResult r)
    {
        var at = Formatters.Date(r.EndSeen.LocalDateTime);
        var errors = r.NewErrors is > 0
            ? L("HbRunResult.1", ("newErrors", r.NewErrors))
            : string.Empty;
        var cancel = r.CancelRequested && r.Outcome != HyperBackupRunOutcome.Cancelled
            ? L("HbRunResult.2")
            : string.Empty;
        return r.Outcome switch
        {
            HyperBackupRunOutcome.Succeeded => L("HbRunResult.Succeeded", ("taskName", r.TaskName), ("at", at), ("versionId", r.VersionId), ("errors", errors)),
            HyperBackupRunOutcome.Cancelled => L("HbRunResult.Cancelled", ("taskName", r.TaskName), ("at", at), ("versionId", r.VersionId), ("errors", errors)),
            HyperBackupRunOutcome.Failed when r.Reason == HyperBackupRunReason.VersionOtherStatusWithErrors => L("HbRunResult.Failed", ("taskName", r.TaskName), ("at", at), ("versionId", r.VersionId), ("versionStatus", r.VersionStatus), ("newErrors", r.NewErrors), ("cancel", cancel)),
            HyperBackupRunOutcome.Failed => L("HbRunResult.Failed_2", ("taskName", r.TaskName), ("at", at), ("newErrors", r.NewErrors), ("cancel", cancel)),
            _ => L("HbRunResult.Other", ("taskName", r.TaskName), ("at", at), ("runReason", HbRunReason(r)), ("cancel", cancel)),
        };
    }

    private static string HbRunReason(HyperBackupRunResult r) => r.Reason switch
    {
        HyperBackupRunReason.VersionOtherStatus => L("HbRunReason.VersionOtherStatus", ("versionId", r.VersionId), ("versionStatus", r.VersionStatus)),
        HyperBackupRunReason.VersionStillInProgress => L("HbRunReason.VersionStillInProgress", ("versionId", r.VersionId)),
        HyperBackupRunReason.AmbiguousVersions => L("HbRunReason.AmbiguousVersions"),
        HyperBackupRunReason.EvidenceUnreadable => L("HbRunReason.EvidenceUnreadable"),
        HyperBackupRunReason.BaselineUnavailable => L("HbRunReason.BaselineUnavailable"),
        HyperBackupRunReason.TaskGone => L("HbRunReason.TaskGone"),
        _ => L("HbRunReason.Other"),
    };

    // ---- versions
    public static string HbVersionsTitle(string name) => L("HbVersionsTitle", ("name", name));
    public static string HbVersionsLoading => L("HbVersionsLoading");
    public static string HbTabsName => L("HbTabsName");
    public static string HbTabVersions => L("HbTabVersions");
    public static string HbTabDestination => L("HbTabDestination");
    public static string HbVersionListLabel => L("HbVersionListLabel");
    public static string HbVersionListName => NameOf(HbVersionListLabel);
    public static string HbColCompleted => L("HbColCompleted");
    public static string HbColDuration => L("HbColDuration");
    public static string HbColLock => L("HbColLock");
    public static string HbBrowse => L("HbBrowse");
    public static string HbBrowseName => NameOf(HbBrowse);
    public static string HbDestinationLabel => L("HbDestinationLabel");
    public static string HbDestinationName => NameOf(HbDestinationLabel);
    public static string HbNoVersions => L("HbNoVersions");
    public static string HbVersionsSummary(int n) => L("HbVersionsSummary", ("n", n));
    public static string HbVersionStatus(string raw) => raw switch
    {
        "success" => L("HbVersionStatus.success"),
        "cancel" => L("HbVersionStatus.cancel"),
        "backup" => L("HbVersionStatus.backup"),
        _ => raw,
    };

    public static string HbLock(bool locked) => locked ? L("HbLock.1") : L("HbLock.2");

    public static string HbDestinationText(HyperBackupTask task, HyperBackupTarget target, HyperBackupStatistics? stats)
    {
        var lines = new List<string>
        {
            L("HbDestinationText.1") + ": " + HbDestination(task),
        };
        if (!string.IsNullOrWhiteSpace(target.HostName))
        {
            lines.Add(L("HbDestinationText.2") + ": " + target.HostName);
        }

        if (!string.IsNullOrWhiteSpace(target.FormatType))
        {
            lines.Add(L("HbDestinationText.3") + ": " + target.FormatType);
        }

        lines.Add(L("HbDestinationText.4") + ": " + HbEncryption(target.IsEncrypted));
        lines.Add(L("HbDestinationText.5") + ": " + (target.IsCompressed ? L("HbDestinationText.6") : L("HbDestinationText.7")));
        lines.Add(L("HbDestinationText.8") + ": " + (target.SupportsMultipleVersions ? ApYes : ApNo));
        lines.Add(L("HbDestinationText.9") + ": " + Formatters.Date(target.LastIntegrityCheck?.LocalDateTime));
        lines.Add(string.Empty);
        if (!target.SupportsStatistics)
        {
            lines.Add(L("HbDestinationText.10"));
        }
        else if (stats?.LatestRun is { } run)
        {
            lines.Add(L("HbDestinationText.11"));
            lines.Add(L("HbDestinationText.12") + ": " + Formatters.Date(run.EndTime?.LocalDateTime));
            lines.Add(L("HbDestinationText.13") + ": " + Formatters.Number(run.NewFiles));
            lines.Add(L("HbDestinationText.14") + ": " + Formatters.Number(run.ModifiedFiles));
            lines.Add(L("HbDestinationText.15") + ": " + Formatters.Number(run.DeletedFiles));
            lines.Add(L("HbDestinationText.16") + ": " + Formatters.DecimalBytesExact(run.SourceSize));
            lines.Add(L("HbDestinationText.17") + ": " + Formatters.DecimalBytesExact(run.TargetSize));
        }

        return string.Join("\r\n", lines);
    }

    // ---- log
    public static string HbLogTitle(string name) => L("HbLogTitle", ("name", name));
    public static string HbLogLoading => L("HbLogLoading");
    public static string HbLogListLabel => L("HbLogListLabel");
    public static string HbLogListName => NameOf(HbLogListLabel);
    public static string HbColTime => L("HbColTime");
    public static string HbColLevel => L("HbColLevel");
    public static string HbColEvent => L("HbColEvent");
    public static string HbColUser => L("HbColUser");
    public static string HbNoLog => L("HbNoLog");
    public static string HbLogSummary(long total, long errors, long warnings) =>
        L("HbLogSummary", ("total", total), ("errors", errors), ("warnings", warnings));
    public static string HbLogLevel(string raw) => raw.ToLowerInvariant() switch
    {
        "info" => L("HbLogLevel.info"),
        "warn" or "warning" => L("HbLogLevel.warn"),
        "err" or "error" => L("HbLogLevel.err"),
        _ => raw,
    };

    // ---- restore browser
    public static string HbRestoreTitle(string task, DateTimeOffset? completed) => completed is { } c
        ? L("HbRestoreTitle", ("task", task), ("date", Formatters.DateShort(c.LocalDateTime)))
        : task;
    public static string HbRestoreLoading => L("HbRestoreLoading");
    public static string HbLocationLabel => L("HbLocationLabel");
    public static string HbLocationName => NameOf(HbLocationLabel);
    public static string HbEntriesLabel => L("HbEntriesLabel");
    public static string HbEntriesName => NameOf(HbEntriesLabel);
    public static string HbEntriesDescription => L("HbEntriesDescription");
    public static string HbColKind => L("HbColKind");
    public static string HbColSize => L("HbColSize");
    public static string HbColModified => L("HbColModified");
    public static string HbKindFolder => L("HbKindFolder");
    public static string HbKindFile => L("HbKindFile");
    public static string HbRoot => L("HbRoot");
    public static string HbSortAscending => L("HbSortAscending");
    public static string HbSortDescending => L("HbSortDescending");
    public static string HbCondition(HyperBackupEntry e) => e.IsDamaged
        ? L("HbCondition.1")
        : e.WarnsAgainstRestore ? L("HbCondition.2") : string.Empty;
    public static string HbOpen => L("HbOpen");
    public static string HbOpenName => Plain(HbOpen);
    public static string HbUp => L("HbUp");
    public static string HbUpName => Plain(HbUp);
    public static string HbTop => L("HbTop");
    public static string HbTopName => Plain(HbTop);
    public static string HbRestoreTo => L("HbRestoreTo");
    public static string HbRestoreToName => NameOf(HbRestoreTo);
    public static string HbRestoreToDescription => L("HbRestoreToDescription");
    public static string HbRestoreInPlace => L("HbRestoreInPlace");
    public static string HbRestoreInPlaceName => NameOf(HbRestoreInPlace);
    public static string HbRestoreInPlaceDescription => L("HbRestoreInPlaceDescription");
    public static string HbDownload => L("HbDownload");
    public static string HbDownloadName => NameOf(HbDownload);
    public static string HbDownloadDescription => L("HbDownloadDescription");
    public static string HbEmptyFolder => L("HbEmptyFolder");
    public static string HbBrowseSummary(int folders, int files, string where) =>
        L("HbBrowseSummary", ("folders", folders), ("files", files), ("where", where));
    public static string HbNoDestination => L("HbNoDestination");
    public static string HbNotInShare(string path) => L("HbNotInShare", ("path", path));
    public static string HbOptionsTitle => L("HbOptionsTitle");
    public static string HbOptionsStatement(string items, string where) => L("HbOptionsStatement", ("items", items), ("where", where));
    public static string HbItems(IReadOnlyList<HyperBackupEntry> e) => e.Count == 1 ? e[0].Name : L("HbItems", ("count", e.Count));
    public static string HbOverwriteLabel => L("HbOverwriteLabel");
    public static string HbOverwriteName => Plain(HbOverwriteLabel);
    public static string HbOptionsNoteLabel => L("HbOptionsNoteLabel");
    public static string HbOptionsNoteName => NameOf(HbOptionsNoteLabel);
    public static string HbOptionsNote(string where) => L("HbOptionsNote", ("where", where));
    public static string HbRestoreButton => L("HbRestoreButton");
    public static string HbRestoreButtonName => Plain(HbRestoreButton);
    public static string HbRestored(IReadOnlyList<HyperBackupEntry> e, string where) => e.Count == 1
        ? L("HbRestored.1", ("name", e[0].Name), ("where", where))
        : L("HbRestored.2", ("count", e.Count), ("where", where));
    public static string HbRestoreExists(string where) => L("HbRestoreExists", ("where", where));
    public static string HbRestoreFailed(string where, string reason) => L("HbRestoreFailed", ("where", where), ("reason", reason));
    public static string HbInPlaceTitle => L("HbInPlaceTitle");
    public static string HbInPlaceAction(IReadOnlyList<HyperBackupEntry> e) => L("HbInPlaceAction", ("items", HbItems(e)));
    public static string HbInPlaceMessage(IReadOnlyList<HyperBackupEntry> e, string node) => node.Length == 0
        ? L("HbInPlaceMessage.1", ("items", HbItems(e)))
        : L("HbInPlaceMessage.2", ("items", HbItems(e)), ("node", node));
    public static string HbRestoringInPlace(string items) => L("HbRestoringInPlace", ("items", items));
    public static string HbRestoredInPlace(IReadOnlyList<HyperBackupEntry> e) => e.Count == 1
        ? L("HbRestoredInPlace.1", ("name", e[0].Name))
        : L("HbRestoredInPlace.2", ("count", e.Count));
    public static string HbInPlaceFailed(string reason) => L("HbInPlaceFailed", ("reason", reason));
    public static string HbSaveTitle => L("HbSaveTitle");
    public static string HbDownloadTitle(string name) => L("HbDownloadTitle", ("name", name));
    public static string HbDownloading(string name) => L("HbDownloading", ("name", name));
    public static string HbDownloaded(string name) => L("HbDownloaded", ("name", name));
    public static string HbDownloadFailed(string name, string reason) => L("HbDownloadFailed", ("name", name), ("reason", reason));
    public static string HbDownloadCancelled(string name) => L("HbDownloadCancelled", ("name", name));
    public static string HbRestoreBusy => L("HbRestoreBusy");
    public static string HbNoSelection => L("HbNoSelection");
}
