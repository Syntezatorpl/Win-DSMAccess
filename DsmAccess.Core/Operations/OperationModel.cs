namespace DsmAccess.Core.Operations;

/// <summary>What an operation does (the File Station transfers and background tasks).</summary>
public enum OperationKind
{
    Download,
    Upload,
    Copy,
    Move,
    Delete,
    Compress,
    Extract,

    /// <summary>Upload of items cut in Windows: the originals on this computer are deleted once the NAS holds them.</summary>
    MoveFromComputer,

    /// <summary>Items copied in the program and pasted in Windows (File Explorer reads them through the clipboard).</summary>
    CopyToComputer,

    /// <summary>Items cut in the program and pasted in Windows: the originals on the NAS are deleted once Windows confirms the paste.</summary>
    MoveToComputer,

    /// <summary>A local copy of a NAS file, opened in a program of this computer, written back over that file.</summary>
    Save,
}

/// <summary>
/// Lifecycle of one operation. The first three states are active; the others are final for a run (an explicit reconciliation of an
/// <see cref="OutcomeUnknown"/> operation may start tracking again).
/// </summary>
public enum OperationState
{
    /// <summary>Registered; nothing has been sent yet.</summary>
    Queued,

    /// <summary>Requests are being sent or the NAS task is being followed.</summary>
    Running,

    /// <summary>The user asked to cancel; whether and how the NAS stopped is not known yet. Never shown as "cancelled".</summary>
    CancelRequested,

    /// <summary>
    /// Completed. For a transfer every item was confirmed (all bytes of the download written and verified, every upload answered with
    /// success). For a NAS task, the NAS reported the task finished without an error; it reports no per-item results
    /// (<see cref="OperationSnapshot.ItemsReported"/> is false), so this is not proof that every item was processed.
    /// </summary>
    Succeeded,

    /// <summary>Some items were confirmed, others failed or were not attempted.</summary>
    PartiallySucceeded,

    /// <summary>The operation did not complete and nothing about it is uncertain (see <see cref="OperationSnapshot.Reason"/>).</summary>
    Failed,

    /// <summary>
    /// Ended by a cancellation that was confirmed: the NAS acknowledged the stop request, the transfer was aborted locally (the existing
    /// local file is untouched), or nothing had been sent yet. Items processed before the cancellation stay processed.
    /// </summary>
    CancelledConfirmed,

    /// <summary>
    /// It is not known whether the operation took effect, completed or is still running on the NAS (see
    /// <see cref="OperationSnapshot.Reason"/>). The mutation was not repeated; the operation keeps its task id for reconciliation.
    /// </summary>
    OutcomeUnknown,
}

/// <summary>Why an operation is in its state.</summary>
public enum OperationReason
{
    None,

    /// <summary>The user cancelled.</summary>
    CancelledByUser,

    /// <summary>The session ended (exit, sign-out, change of profile or expiry): transfers were aborted, NAS tasks are no longer followed.</summary>
    SessionEnded,

    /// <summary>Refused before anything changed: by the NAS (DSM error code), or locally (no session, unusable path, local file error).</summary>
    NotStarted,

    /// <summary>A mutation was sent but its answer never arrived (timeout, broken connection): it may or may not have taken effect.</summary>
    RequestUnconfirmed,

    /// <summary>The NAS accepted the start but returned no task id: the task cannot be followed.</summary>
    TaskIdMissing,

    /// <summary>The NAS answered that the task does not exist (DSM 599): it ended in an unknown way.</summary>
    TaskNoLongerAvailable,

    /// <summary>The task status could not be read repeatedly (network); the task may still be running.</summary>
    StatusUnavailable,

    /// <summary>The NAS answered the status request with an error; the task may have failed or may still be running.</summary>
    StatusError,

    /// <summary>The stop request was not acknowledged; the task may still be running.</summary>
    StopNotConfirmed,

    /// <summary>The task ended after a stop request: the NAS does not say whether it was stopped or completed.</summary>
    EndedAfterStopRequest,

    /// <summary>The task reported no progress for <see cref="FileStation.TaskTrackingPolicy.NoProgressLimit"/>; following stopped.</summary>
    NoProgress,

    /// <summary>Following stopped after <see cref="FileStation.TaskTrackingPolicy.Deadline"/>.</summary>
    TrackingDeadline,

    /// <summary>The program failed unexpectedly while running the operation.</summary>
    InternalError,
}

/// <summary>Result of one item (a file, a folder or the downloaded archive).</summary>
public enum OperationItemOutcome
{
    /// <summary>Confirmed: the NAS answered with success for it, or the downloaded file was written and verified.</summary>
    Succeeded,

    /// <summary>Not done: the NAS refused it, or a local error stopped it.</summary>
    Failed,

    /// <summary>Its transfer was aborted before all of its data was sent or received.</summary>
    Interrupted,

    /// <summary>Not started because the operation ended earlier.</summary>
    NotAttempted,

    /// <summary>
    /// Deliberately not sent because of the local source (a link, a missing or unreadable item, a file open for writing elsewhere); the
    /// NAS was not asked anything about it. The error says why.
    /// </summary>
    Skipped,

    /// <summary>Sent completely, but the answer never arrived: the NAS may or may not have applied it.</summary>
    Unknown,
}

public sealed record OperationItemResult(string Name, OperationItemOutcome Outcome, Exception? Error = null);

/// <summary>
/// Last progress actually measured: read from the NAS task status, or bytes that moved over the connection. Every value may be unknown.
/// </summary>
public sealed record OperationProgress(
    double? Fraction = null,
    long? ProcessedBytes = null,
    long? TotalBytes = null,
    int? ProcessedItems = null,
    int? TotalItems = null,
    string? CurrentItem = null);

public enum ResourceLocation
{
    Nas,
    Local,
}

/// <summary>A path an operation reads or writes; two operations conflict when they overlap and at least one of them writes.</summary>
public sealed record OperationResource(ResourceLocation Location, string Path, bool Writes)
{
    public static OperationResource NasRead(string path) => new(ResourceLocation.Nas, path, false);

    public static OperationResource NasWrite(string path) => new(ResourceLocation.Nas, path, true);

    public static OperationResource LocalRead(string path) => new(ResourceLocation.Local, Normalize(path), false);

    public static OperationResource LocalWrite(string path) => new(ResourceLocation.Local, Normalize(path), true);

    /// <summary>Equal paths, or one inside the other. NAS paths compare case-sensitively (like the volume), local paths do not.</summary>
    public bool Overlaps(OperationResource other)
    {
        if (Location != other.Location || (!Writes && !other.Writes))
        {
            return false;
        }

        var (separator, comparison) = Location == ResourceLocation.Nas
            ? ('/', StringComparison.Ordinal)
            : ('\\', StringComparison.OrdinalIgnoreCase);
        var a = Path.TrimEnd(separator);
        var b = other.Path.TrimEnd(separator);
        return string.Equals(a, b, comparison)
            || b.StartsWith(a + separator, comparison)
            || a.StartsWith(b + separator, comparison)
            || a.Length == 0
            || b.Length == 0;
    }

    private static string Normalize(string path) => System.IO.Path.GetFullPath(path).TrimEnd('\\');
}

/// <summary>The fixed target of an operation, frozen when it is registered.</summary>
public sealed record OperationTarget
{
    public OperationTarget(OperationKind kind, IEnumerable<string> sources, string? destination, IEnumerable<OperationResource> resources)
    {
        Kind = kind;
        Sources = sources.ToArray();
        Destination = destination;
        Resources = resources.ToArray();
    }

    public OperationKind Kind { get; }

    /// <summary>NAS paths (download, save, NAS tasks) or local paths (upload) the operation works on.</summary>
    public IReadOnlyList<string> Sources { get; }

    /// <summary>NAS folder, archive or file (save), or local file; null for a delete.</summary>
    public string? Destination { get; }

    public IReadOnlyList<OperationResource> Resources { get; }

    /// <summary>True when the operation changes the NAS (everything but a download and a copy to this computer).</summary>
    public bool ChangesNas => Kind is not (OperationKind.Download or OperationKind.CopyToComputer);

    /// <summary>True for the transfers between this computer and the NAS (a save of an opened file included), which move bytes rather than run a task on the NAS.</summary>
    public bool IsTransfer => Kind is OperationKind.Download or OperationKind.Upload or OperationKind.Save or OperationKind.MoveFromComputer
        or OperationKind.CopyToComputer or OperationKind.MoveToComputer;

    public bool ConflictsWith(OperationTarget other) => Resources.Any(a => other.Resources.Any(a.Overlaps));
}

/// <summary>Immutable view of an operation at one moment.</summary>
public sealed record OperationSnapshot
{
    public required int Id { get; init; }
    public required OperationTarget Target { get; init; }
    public required OperationState State { get; init; }
    public OperationReason Reason { get; init; }

    /// <summary>Id of the NAS background task, kept after any failure so the task can be checked again.</summary>
    public string? TaskId { get; init; }

    public OperationProgress? Progress { get; init; }
    public DateTimeOffset? ProgressAt { get; init; }

    /// <summary>Per-item results; empty when there are none.</summary>
    public IReadOnlyList<OperationItemResult> Items { get; init; } = [];

    /// <summary>True when <see cref="Items"/> are measured results; false for NAS tasks, whose status has no per-item result.</summary>
    public bool ItemsReported { get; init; }

    public Exception? Error { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? EndedAt { get; init; }

    /// <summary>True once a request that may change the NAS was sent (or, for a download, once the request was sent).</summary>
    public bool Sent { get; init; }

    /// <summary>True when the user asked to cancel during the current or an earlier run.</summary>
    public bool CancelWasRequested { get; init; }

    /// <summary>For a move between this computer and the NAS: what happened to the originals; null for every other operation.</summary>
    public SourceRemoval? Removal { get; init; }

    /// <summary>True while an explicit reconciliation reads the NAS task status.</summary>
    public bool Checking { get; init; }

    public bool IsActive => State is OperationState.Queued or OperationState.Running or OperationState.CancelRequested || Checking;

    public int CountItems(OperationItemOutcome outcome) => Items.Count(i => i.Outcome == outcome);
}

/// <summary>What an <see cref="OperationWork"/> run concluded.</summary>
public sealed record OperationResult(
    OperationState State,
    OperationReason Reason = OperationReason.None,
    Exception? Error = null,
    IReadOnlyList<OperationItemResult>? Items = null,
    bool ItemsReported = false)
{
    /// <summary>For a move between this computer and the NAS: what happened to the originals.</summary>
    public SourceRemoval? Removal { get; init; }

    public static OperationResult Unknown(OperationReason reason, Exception? error = null, IReadOnlyList<OperationItemResult>? items = null) =>
        new(OperationState.OutcomeUnknown, reason, error, items, items is not null);

    /// <summary>Cancelled or ended before anything was sent.</summary>
    public static OperationResult EndedBeforeStart(OperationControl control) =>
        new(OperationState.CancelledConfirmed, control.Aborted ? OperationReason.SessionEnded : OperationReason.CancelledByUser);

    /// <summary>
    /// Aggregates per-item results. Any unknown item makes the whole outcome unknown; otherwise a cancellation (or the end of the session)
    /// that stopped the run is confirmed, all confirmed items are a success, some are a partial success, none is a failure.
    /// </summary>
    public static OperationResult FromItems(IReadOnlyList<OperationItemResult> items, ItemRunEnd end, Exception? error = null)
    {
        if (items.Any(i => i.Outcome == OperationItemOutcome.Unknown))
        {
            return new(OperationState.OutcomeUnknown, end == ItemRunEnd.Aborted ? OperationReason.SessionEnded : OperationReason.RequestUnconfirmed, error, items, true);
        }

        var succeeded = items.Count(i => i.Outcome == OperationItemOutcome.Succeeded);
        return end switch
        {
            _ when succeeded == items.Count && end == ItemRunEnd.Completed => new(OperationState.Succeeded, OperationReason.None, null, items, true),
            ItemRunEnd.Cancelled => new(OperationState.CancelledConfirmed, OperationReason.CancelledByUser, null, items, true),
            ItemRunEnd.Aborted => new(OperationState.CancelledConfirmed, OperationReason.SessionEnded, null, items, true),
            _ when succeeded > 0 => new(OperationState.PartiallySucceeded, OperationReason.None, error, items, true),
            _ => new(OperationState.Failed, OperationReason.None, error, items, true),
        };
    }
}

/// <summary>Why a run over several items stopped.</summary>
public enum ItemRunEnd
{
    /// <summary>Every item was attempted.</summary>
    Completed,

    /// <summary>An item failed; the rest was not attempted.</summary>
    Failed,

    /// <summary>The user cancelled.</summary>
    Cancelled,

    /// <summary>The session ended.</summary>
    Aborted,
}

/// <summary>What happened to the originals of a move between this computer and the NAS, after the transfer.</summary>
public enum RemovalOutcome
{
    /// <summary>Every original whose copy was confirmed was deleted (originals that were not transferred stay, as the items say).</summary>
    Removed,

    /// <summary>Some originals were deleted, others kept (see <see cref="SourceRemoval.Kept"/>).</summary>
    PartlyRemoved,

    /// <summary>No original was deleted.</summary>
    NotRemoved,

    /// <summary>The deletion was requested on the NAS, but its outcome is not known.</summary>
    Unknown,
}

/// <summary>Why an original of a move was kept.</summary>
public enum SourceKeptReason
{
    /// <summary>The NAS did not show the copy with the size that was sent, or could not be asked.</summary>
    NotConfirmedOnNas,

    /// <summary>The original changed after it was transferred (size or modification time).</summary>
    ChangedSinceTransfer,

    /// <summary>Windows did not confirm the paste, so the paste may not have completed.</summary>
    PasteNotConfirmed,

    /// <summary>The folder still holds items that were not moved.</summary>
    FolderNotEmpty,

    /// <summary>Deleting it failed (see the inner exception).</summary>
    DeleteFailed,
}

/// <summary>An original that a move kept, and why.</summary>
public sealed class SourceKeptException(SourceKeptReason reason, string path, Exception? inner = null)
    : Exception($"Kept: {reason}.", inner)
{
    public SourceKeptReason Reason { get; } = reason;

    public string Path { get; } = path;
}

/// <summary>
/// The deletion of the originals after a move: how many were deleted, which were kept and why (<see cref="SourceKeptException"/> as the
/// error of each kept item), and the error of a deletion that failed as a whole.
/// </summary>
public sealed record SourceRemoval(RemovalOutcome Outcome, int Removed, IReadOnlyList<OperationItemResult> Kept, Exception? Error = null)
{
    public static SourceRemoval From(int removed, IReadOnlyList<OperationItemResult> kept, Exception? error = null) => new(
        removed == 0 ? RemovalOutcome.NotRemoved : kept.Count == 0 ? RemovalOutcome.Removed : RemovalOutcome.PartlyRemoved, removed, kept, error);
}
