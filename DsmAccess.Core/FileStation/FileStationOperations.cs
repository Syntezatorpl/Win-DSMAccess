using System.Runtime.ExceptionServices;
using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.FileStation;

/// <summary>
/// Limits for following a File Station background task. Chosen values, not measured DSM contracts: copies of tens of GB run for
/// hours, so there is no short total limit; following stops (without stopping the task) when nothing measurable changed for
/// <see cref="NoProgressLimit"/> or after <see cref="Deadline"/>, and the operation keeps its task id for an explicit check.
/// </summary>
public sealed record TaskTrackingPolicy
{
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Consecutive transient status failures (network, unreadable answer) tolerated before following stops.</summary>
    public int TolerableStatusFailures { get; init; } = 3;

    /// <summary>
    /// Following stops when the measured status fields (progress, processed size or count, current path) did not change for this long.
    /// Not applied to a task whose status carries none of these fields (Compress may report only "finished").
    /// </summary>
    public TimeSpan NoProgressLimit { get; init; } = TimeSpan.FromHours(1);

    /// <summary>Following stops after this long in any case.</summary>
    public TimeSpan Deadline { get; init; } = TimeSpan.FromHours(24);

    public static TaskTrackingPolicy Default { get; } = new();
}

/// <summary>An operation that did not succeed, raised by the awaitable File Station methods used without a registry.</summary>
public sealed class OperationIncompleteException(OperationSnapshot snapshot)
    : Exception($"The operation ended as {snapshot.State} ({snapshot.Reason}).", snapshot.Error)
{
    public OperationSnapshot Snapshot { get; } = snapshot;
}

/// <summary>Transfers and background tasks as session operations.</summary>
public sealed partial class FileStationService
{
    /// <summary>DSM "no such task": the NAS no longer knows the task. Not a success.</summary>
    public const int NoSuchTaskCode = 599;

    public TaskTrackingPolicy TaskTracking { get; set; } = TaskTrackingPolicy.Default;

    /// <summary>Response and idle limits of downloads and uploads.</summary>
    public TransferTimeouts TransferTimeouts { get; set; } = TransferTimeouts.FileStation;

    /// <summary>Bounds of upload planning.</summary>
    public UploadPlanOptions UploadPlanning { get; set; } = UploadPlanOptions.Default;

    // ---------------------------------------------------------------- operation requests

    public OperationRequest CopyMoveOperation(IReadOnlyList<string> sourcePaths, string destinationFolder, bool move, FileConflictPolicy policy)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(sourcePaths),
            ["dest_folder_path"] = destinationFolder,
            ["remove_src"] = DsmParameter.Boolean(move),
            ["accurate_progress"] = DsmParameter.Boolean(true),
        };
        if (policy != FileConflictPolicy.Ask)
        {
            parameters["overwrite"] = DsmParameter.Boolean(policy == FileConflictPolicy.Overwrite);
        }

        var resources = sourcePaths.Select(p => move ? OperationResource.NasWrite(p) : OperationResource.NasRead(p))
            .Concat(sourcePaths.Select(p => OperationResource.NasWrite(Child(destinationFolder, LastSegment(p)))));
        return new OperationRequest(
            new OperationTarget(move ? OperationKind.Move : OperationKind.Copy, sourcePaths, destinationFolder, resources),
            new TaskWork(this, CopyMoveApi, parameters, null));
    }

    public OperationRequest DeleteOperation(IReadOnlyList<string> paths)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(paths),
            ["recursive"] = DsmParameter.Boolean(true),
            ["accurate_progress"] = DsmParameter.Boolean(true),
        };
        return new OperationRequest(
            new OperationTarget(OperationKind.Delete, paths, null, paths.Select(OperationResource.NasWrite)),
            new TaskWork(this, DeleteApi, parameters, paths.ToArray()));
    }

    public OperationRequest CompressOperation(IReadOnlyList<string> sourcePaths, string destinationFile, ArchiveLevel level = ArchiveLevel.Moderate)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(sourcePaths),
            ["dest_file_path"] = destinationFile,
            ["level"] = level.ToString().ToLowerInvariant(),
            ["mode"] = "add",
            ["format"] = "zip",
        };
        var resources = sourcePaths.Select(OperationResource.NasRead).Append(OperationResource.NasWrite(destinationFile));
        return new OperationRequest(
            new OperationTarget(OperationKind.Compress, sourcePaths, destinationFile, resources),
            new TaskWork(this, CompressApi, parameters, null));
    }

    public OperationRequest ExtractOperation(string archivePath, string destinationFolder, bool createSubfolder, FileConflictPolicy policy)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["file_path"] = archivePath,
            ["dest_folder_path"] = destinationFolder,
            ["keep_dir"] = DsmParameter.Boolean(true),
            ["create_subfolder"] = DsmParameter.Boolean(createSubfolder),
        };
        if (policy != FileConflictPolicy.Ask)
        {
            parameters["overwrite"] = DsmParameter.Boolean(policy == FileConflictPolicy.Overwrite);
        }

        return new OperationRequest(
            new OperationTarget(OperationKind.Extract, [archivePath], destinationFolder,
                [OperationResource.NasRead(archivePath), OperationResource.NasWrite(destinationFolder)]),
            new TaskWork(this, ExtractApi, parameters, null));
    }

    /// <summary>One file as is, folders and several items as one ZIP; the destination is replaced only after a verified transfer.</summary>
    public OperationRequest DownloadOperation(IReadOnlyList<string> paths, string destinationPath)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("Nothing to download.", nameof(paths));
        }

        // A destination Windows would change (reserved name, trailing dot...) is refused here, before an operation exists.
        DestinationPath.Require(destinationPath);
        var resources = paths.Select(OperationResource.NasRead).Append(OperationResource.LocalWrite(destinationPath));
        return new OperationRequest(
            new OperationTarget(OperationKind.Download, paths, destinationPath, resources),
            new DownloadWork(this, paths.ToArray(), destinationPath));
    }

    /// <summary>
    /// Files and folders below <paramref name="localPaths"/> into <paramref name="targetFolder"/>, one request per file. With
    /// <see cref="FileConflictPolicy.Skip"/>, a selected file whose name is in <paramref name="existingFiles"/> (found by
    /// <see cref="FileStationService.FindExistingNamesAsync"/>) is not sent and is reported as <see cref="UploadSkipReason.KeptExisting"/>.
    /// </summary>
    /// <param name="moveSources">
    /// A move from this computer (items cut in Windows): after the upload, every file the NAS confirmed and now shows with the size that was
    /// sent is deleted here, if it did not change meanwhile, and so is every selected folder the move emptied (<see cref="SourceRemoval"/>).
    /// </param>
    public OperationRequest UploadOperation(
        IReadOnlyList<string> localPaths, string targetFolder, FileConflictPolicy policy, IReadOnlySet<string>? existingFiles = null, bool moveSources = false)
    {
        var resources = localPaths.Select(p => moveSources ? OperationResource.LocalWrite(p) : OperationResource.LocalRead(p))
            .Concat(localPaths.Select(p => OperationResource.NasWrite(Child(targetFolder, Path.GetFileName(p.TrimEnd('\\', '/'))))));
        var keep = policy == FileConflictPolicy.Skip && existingFiles is { Count: > 0 } ? existingFiles.ToHashSet(StringComparer.Ordinal) : null;
        return new OperationRequest(
            new OperationTarget(moveSources ? OperationKind.MoveFromComputer : OperationKind.Upload, localPaths, targetFolder, resources),
            new UploadWork(this, localPaths.ToArray(), targetFolder, policy, keep, moveSources));
    }

    /// <summary>
    /// Writes <paramref name="localFile"/> over the NAS file <paramref name="nasPath"/> it is a copy of. Unless <paramref name="replace"/> is set,
    /// the NAS file is read first and nothing is sent when it is not <paramref name="expected"/> (changed, gone or a folder since the copy was made,
    /// or no version to compare): the operation fails with <see cref="NasFileChangedException"/>. The version written is put in
    /// <paramref name="receipt"/>. The caller keeps <paramref name="localFile"/> unchanged until the operation settles.
    /// </summary>
    public OperationRequest SaveCopyOperation(string localFile, string nasPath, NasFileStamp? expected, bool replace, SaveCopyReceipt? receipt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(localFile);
        ArgumentException.ThrowIfNullOrWhiteSpace(nasPath);
        var slash = nasPath.LastIndexOf('/');
        if (slash <= 0 || slash == nasPath.Length - 1)
        {
            throw new ArgumentException("A NAS file path inside a shared folder is required.", nameof(nasPath));
        }

        return new OperationRequest(
            new OperationTarget(OperationKind.Save, [nasPath], nasPath, [OperationResource.LocalRead(localFile), OperationResource.NasWrite(nasPath)]),
            new SaveCopyWork(this, localFile, nasPath[..slash], nasPath[(slash + 1)..], expected, replace, receipt ?? new SaveCopyReceipt()));
    }

    private static string LastSegment(string path) => path[(path.TrimEnd('/').LastIndexOf('/') + 1)..].TrimEnd('/');

    private static string Child(string folder, string name) => folder.TrimEnd('/') + "/" + name;

    // ---------------------------------------------------------------- awaitable wrappers


    public Task DeleteAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default) =>
        paths.Count == 0 ? Task.CompletedTask : RunToCompletionAsync(DeleteOperation(paths), cancellationToken);


    /// <summary>
    /// Runs an operation outside any session registry. A failure is rethrown as the error that proves it; cancellation as
    /// <see cref="OperationCanceledException"/>; anything else (partial or unknown outcome) as <see cref="OperationIncompleteException"/>.
    /// </summary>
    private static async Task RunToCompletionAsync(OperationRequest request, CancellationToken cancellationToken)
    {
        using var registry = new OperationRegistry();
        var operation = registry.TryStart(request).Operation!;
        OperationSnapshot final;
        using (cancellationToken.Register(() => operation.RequestCancel()))
        {
            final = await operation.WhenSettledAsync().ConfigureAwait(false);
        }

        switch (final.State)
        {
            case OperationState.Succeeded:
                return;
            case OperationState.CancelledConfirmed:
                throw new OperationCanceledException(cancellationToken);
            case OperationState.Failed when final.Error is { } error:
                ExceptionDispatchInfo.Capture(error).Throw();
                break;
        }

        throw new OperationIncompleteException(final);
    }

    // ---------------------------------------------------------------- task status

    /// <summary>Measured fields of a task status; every value may be absent.</summary>
    internal static OperationProgress ParseTaskProgress(JsonElement data)
    {
        var total = Flex.Long(data, "total") is { } t and >= 0 ? t : (long?)null; // -1 = unknown
        var processedSize = Flex.NonNegativeLong(data, "processed_size");
        var processedCount = Flex.NonNegativeInt(data, "processed_num");
        double? fraction = Flex.Double(data, "progress") is { } p and >= 0 ? Math.Clamp(p, 0, 1) : null;
        fraction ??= processedSize is { } size && total is > 0 ? Math.Clamp((double)size / total.Value, 0, 1)
            : processedCount is { } count && total is > 0 ? Math.Clamp((double)count / total.Value, 0, 1)
            : null;
        return new OperationProgress(
            fraction,
            processedSize,
            processedSize is null ? null : total,
            processedCount,
            processedCount is null || total is null or > int.MaxValue ? null : (int)total,
            Flex.String(data, "processing_path") ?? Flex.String(data, "path"));
    }

    private static bool IsTransient(Exception ex) =>
        ex is DsmException { Code: null, Kind: DsmErrorKind.Network or DsmErrorKind.Decoding or DsmErrorKind.InvalidResponse };

    private static IReadOnlyList<OperationItemResult>? NamedFailures(Exception ex) =>
        ex is DsmException { ItemErrors.Count: > 0 } dsm
            ? dsm.ItemErrors.Where(d => d.Identity is not null).Select(d => new OperationItemResult(d.Identity!, OperationItemOutcome.Failed, ex)).ToList()
            : null;

    /// <summary>
    /// A File Station background task (CopyMove, Delete, Compress, Extract): start once, follow its status, stop it on cancellation.
    /// The start is not aborted by the user's cancellation: its answer carries the task id needed to stop the task, and an aborted start
    /// would leave a task that may run without anyone knowing its id. The stop is sent once; its acknowledgement is the confirmation.
    /// </summary>
    private sealed class TaskWork(FileStationService service, DsmApi api, IReadOnlyDictionary<string, DsmParameter> start, string[]? oneByOne)
        : OperationWork
    {
        private readonly DsmTransport _transport = service._transport;
        private int _stopSent;

        public override async Task<OperationResult> RunAsync(OperationControl control)
        {
            if (control.CancelRequested || control.Aborted)
            {
                return OperationResult.EndedBeforeStart(control);
            }

            if (oneByOne is not null)
            {
                ResolvedDsmApi resolved;
                try
                {
                    resolved = await _transport.ResolveAsync(api, control.Abort).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return control.Aborted ? OperationResult.EndedBeforeStart(control) : new OperationResult(OperationState.Failed, OperationReason.NotStarted, ex);
                }

                if (resolved.Version < 2)
                {
                    return await DeleteOneByOneAsync(control, oneByOne).ConfigureAwait(false);
                }
            }

            control.MarkSent();
            string? taskId;
            try
            {
                using var started = await _transport.SendAsync(api, "start", start, cancellationToken: control.Abort).ConfigureAwait(false);
                started.RequireSuccess();
                taskId = Flex.String(started.RequireData(), "taskid");
            }
            catch (Exception ex) when (DsmException.ProvesNotApplied(ex))
            {
                return new OperationResult(OperationState.Failed, OperationReason.NotStarted, ex);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Sent once, answer lost: the task may exist. Never sent again.
                return OperationResult.Unknown(control.Aborted ? OperationReason.SessionEnded : OperationReason.RequestUnconfirmed, ex);
            }

            if (string.IsNullOrEmpty(taskId))
            {
                return OperationResult.Unknown(OperationReason.TaskIdMissing);
            }

            control.ReportTaskId(taskId);
            return await FollowAsync(control, taskId, reconciling: false).ConfigureAwait(false);
        }

        public override bool CanReconcile(OperationSnapshot snapshot) =>
            snapshot.TaskId is not null
            && snapshot.Reason is not (OperationReason.TaskNoLongerAvailable or OperationReason.EndedAfterStopRequest or OperationReason.SessionEnded);

        /// <summary>Reads the status of the same task id; a task still running is followed again. Nothing is started or repeated.</summary>
        public override Task<OperationResult> ReconcileAsync(OperationControl control) =>
            FollowAsync(control, control.Current.TaskId!, reconciling: true);

        private async Task<OperationResult> FollowAsync(OperationControl control, string taskId, bool reconciling)
        {
            var policy = service.TaskTracking;
            var time = control.Time;
            var startedAt = time.GetTimestamp();
            var changedAt = startedAt;
            string? signature = null;
            var measurable = false;
            var failures = 0;
            var id = new Dictionary<string, DsmParameter> { ["taskid"] = taskId };
            for (var poll = 0; ; poll++)
            {
                if (control.Aborted)
                {
                    return OperationResult.Unknown(OperationReason.SessionEnded);
                }

                if (control.CancelRequested)
                {
                    return await StopAsync(control, id).ConfigureAwait(false);
                }

                if (poll > 0)
                {
                    try
                    {
                        await Task.Delay(policy.PollInterval, time, control.Stopping).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException)
                    {
                        continue; // cancellation or end of session, handled above
                    }
                }

                try
                {
                    using var status = await _transport.ReadAsync(api, "status", id, cancellationToken: control.Stopping).ConfigureAwait(false);
                    var data = status.RequireData();
                    failures = 0;
                    var progress = ParseTaskProgress(data);
                    control.ReportProgress(progress);
                    if (Flex.Bool(data, "finished") == true)
                    {
                        // "finished" says the task ended, not how every item fared: the measured status has no per-item results.
                        return Volatile.Read(ref _stopSent) == 1
                            ? OperationResult.Unknown(OperationReason.EndedAfterStopRequest)
                            : new OperationResult(OperationState.Succeeded);
                    }

                    if (reconciling)
                    {
                        control.MarkResumed();
                        reconciling = false;
                    }

                    measurable |= progress.Fraction is not null || progress.ProcessedBytes is not null
                        || progress.ProcessedItems is not null || progress.CurrentItem is not null;
                    var current = string.Join('|', progress.Fraction, progress.ProcessedBytes, progress.ProcessedItems, progress.CurrentItem);
                    if (current != signature)
                    {
                        signature = current;
                        changedAt = time.GetTimestamp();
                    }
                }
                catch (Exception ex) when (DsmException.IsCancellation(ex) && control.Stopping.IsCancellationRequested)
                {
                    continue;
                }
                catch (DsmException ex) when (ex.Code == NoSuchTaskCode)
                {
                    return OperationResult.Unknown(OperationReason.TaskNoLongerAvailable, ex);
                }
                catch (DsmException ex) when (ex.Kind == DsmErrorKind.SessionExpired)
                {
                    return OperationResult.Unknown(OperationReason.SessionEnded, ex);
                }
                catch (Exception ex) when (IsTransient(ex))
                {
                    if (++failures > policy.TolerableStatusFailures)
                    {
                        return OperationResult.Unknown(OperationReason.StatusUnavailable, ex);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    // An error answer to "status" does not say whether the task failed or only the status read did.
                    return OperationResult.Unknown(OperationReason.StatusError, ex, NamedFailures(ex));
                }

                if (time.GetElapsedTime(startedAt) >= policy.Deadline)
                {
                    return OperationResult.Unknown(OperationReason.TrackingDeadline);
                }

                if (measurable && time.GetElapsedTime(changedAt) >= policy.NoProgressLimit)
                {
                    return OperationResult.Unknown(OperationReason.NoProgress);
                }
            }
        }

        private async Task<OperationResult> StopAsync(OperationControl control, IReadOnlyDictionary<string, DsmParameter> id)
        {
            Volatile.Write(ref _stopSent, 1);
            try
            {
                // Sent although the user's cancellation is signalled; only the end of the session aborts it.
                await _transport.PerformAsync(api, "stop", id, cancellationToken: control.Abort).ConfigureAwait(false);
                return new OperationResult(OperationState.CancelledConfirmed, OperationReason.CancelledByUser);
            }
            catch (DsmException ex) when (ex.Code == NoSuchTaskCode)
            {
                return OperationResult.Unknown(OperationReason.TaskNoLongerAvailable, ex);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return OperationResult.Unknown(control.Aborted ? OperationReason.SessionEnded : OperationReason.StopNotConfirmed, ex);
            }
        }

        /// <summary>SYNO.FileStation.Delete v1: one request per path, each answered on its own (measured per-item results).</summary>
        private async Task<OperationResult> DeleteOneByOneAsync(OperationControl control, string[] paths)
        {
            var items = paths.Select(p => new OperationItemResult(p, OperationItemOutcome.NotAttempted)).ToArray();
            var end = ItemRunEnd.Completed;
            Exception? error = null;
            for (var i = 0; i < paths.Length; i++)
            {
                if (control.Aborted || control.CancelRequested)
                {
                    end = control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Cancelled;
                    break;
                }

                control.MarkSent();
                control.ReportProgress(new OperationProgress((double)i / paths.Length, ProcessedItems: i, TotalItems: paths.Length, CurrentItem: paths[i]));
                try
                {
                    await _transport.PerformAsync(
                        api,
                        "delete",
                        new Dictionary<string, DsmParameter> { ["path"] = paths[i], ["recursive"] = DsmParameter.Boolean(true) },
                        cancellationToken: control.Abort).ConfigureAwait(false);
                    items[i] = items[i] with { Outcome = OperationItemOutcome.Succeeded };
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    items[i] = items[i] with { Outcome = DsmException.ProvesNotApplied(ex) ? OperationItemOutcome.Failed : OperationItemOutcome.Unknown, Error = ex };
                    error = ex;
                    end = control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Failed;
                    break;
                }
            }

            var done = items.Count(i => i.Outcome == OperationItemOutcome.Succeeded);
            control.ReportProgress(new OperationProgress((double)done / paths.Length, ProcessedItems: done, TotalItems: paths.Length));
            return OperationResult.FromItems(items, end, error);
        }
    }

    /// <summary>A download: the destination is replaced only after every byte was received and the length verified.</summary>
    private sealed class DownloadWork(FileStationService service, string[] paths, string destination) : OperationWork
    {
        public override async Task<OperationResult> RunAsync(OperationControl control)
        {
            if (control.CancelRequested || control.Aborted)
            {
                return OperationResult.EndedBeforeStart(control);
            }

            control.MarkSent();
            var name = Path.GetFileName(destination);
            var progress = new SynchronousProgress<TransferProgress>(p =>
                control.ReportProgress(new OperationProgress(p.Fraction, p.CompletedBytes, p.TotalBytes, CurrentItem: name)));
            try
            {
                await service.DownloadAsync(paths, destination, progress, control.Stopping).ConfigureAwait(false);
                return OperationResult.FromItems([new OperationItemResult(destination, OperationItemOutcome.Succeeded)], ItemRunEnd.Completed);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex) && control.Stopping.IsCancellationRequested)
            {
                return OperationResult.FromItems(
                    [new OperationItemResult(destination, OperationItemOutcome.Interrupted)], control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Cancelled);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return OperationResult.FromItems([new OperationItemResult(destination, OperationItemOutcome.Failed, ex)], ItemRunEnd.Failed, ex);
            }
        }
    }

    /// <summary>
    /// A save of a local copy over its NAS file: the version check (one read, nothing sent when the NAS file is not the expected version), then one
    /// upload that replaces the file, confirmed by its own answer, then a read of the version it wrote. A file sent completely without an answer
    /// has an unknown outcome and is never sent again.
    /// </summary>
    private sealed class SaveCopyWork(
        FileStationService service, string localFile, string folder, string name, NasFileStamp? expected, bool replace, SaveCopyReceipt receipt)
        : OperationWork
    {
        /// <summary>DSM File Station: no such file or folder.</summary>
        private const int NoSuchFileCode = 408;

        private string NasPath => folder + "/" + name;

        public override async Task<OperationResult> RunAsync(OperationControl control)
        {
            if (control.CancelRequested || control.Aborted)
            {
                return OperationResult.EndedBeforeStart(control);
            }

            ResolvedDsmApi resolved;
            try
            {
                if (!replace && await ChangedOnNasAsync(control).ConfigureAwait(false) is { } changed)
                {
                    return NotSent(changed);
                }

                resolved = await service._transport.ResolveAsync(UploadApi, control.Abort).ConfigureAwait(false);
            }
            catch (Exception) when (control.Stopping.IsCancellationRequested)
            {
                return OperationResult.EndedBeforeStart(control);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return NotSent(ex);
            }

            long length;
            try
            {
                length = new FileInfo(localFile).Length;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return NotSent(ex);
            }

            // The folder must still exist: a save never creates folders. The file is replaced, never kept beside a new one.
            var fields = new Dictionary<string, string>
            {
                ["create_parents"] = "false",
                ["overwrite"] = resolved.Version >= 3 ? "overwrite" : "true",
                ["path"] = folder,
            };
            var progress = new SynchronousProgress<TransferProgress>(p => control.ReportProgress(
                new OperationProgress(length > 0 ? Math.Clamp((double)p.CompletedBytes / length, 0, 1) : null, p.CompletedBytes, length, CurrentItem: name)));
            control.MarkSent();
            control.ReportProgress(new OperationProgress(length > 0 ? 0 : null, 0, length, CurrentItem: name));
            try
            {
                await service._transport.UploadFileAsync(
                    UploadApi, fields, localFile, name, progress, control.Stopping, transferTimeouts: service.TransferTimeouts).ConfigureAwait(false);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex) && control.Stopping.IsCancellationRequested)
            {
                var outcome = ex is DsmException { OutcomeUnknown: true } ? OperationItemOutcome.Unknown : OperationItemOutcome.Interrupted;
                return OperationResult.FromItems([new OperationItemResult(NasPath, outcome, ex)], control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Cancelled);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                var outcome = DsmException.ProvesNotApplied(ex) ? OperationItemOutcome.Failed
                    : ex is DsmException { OutcomeUnknown: true } ? OperationItemOutcome.Unknown
                    : ex is DsmException ? OperationItemOutcome.Interrupted
                    : OperationItemOutcome.Failed; // local read error while sending
                return OperationResult.FromItems([new OperationItemResult(NasPath, outcome, ex)], ItemRunEnd.Failed, ex);
            }

            try
            {
                receipt.NewVersion = NasFileStamp.From(await service.GetDetailsAsync(NasPath, control.Abort).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                receipt.NewVersion = null; // saved; the next save cannot confirm the version and asks
            }

            return OperationResult.FromItems([new OperationItemResult(NasPath, OperationItemOutcome.Succeeded)], ItemRunEnd.Completed);
        }

        /// <summary>Null when the NAS file is the expected version; otherwise the error that says it is not (nothing is sent).</summary>
        private async Task<Exception?> ChangedOnNasAsync(OperationControl control)
        {
            NasFileStamp? current;
            try
            {
                current = NasFileStamp.From(await service.GetDetailsAsync(NasPath, control.Stopping).ConfigureAwait(false));
            }
            catch (DsmException ex) when (ex.Code == NoSuchFileCode || ex.ItemCode == NoSuchFileCode)
            {
                current = null;
            }

            return expected is not null && current == expected ? null : new NasFileChangedException(NasPath);
        }

        private OperationResult NotSent(Exception error) =>
            new(OperationState.Failed, OperationReason.NotStarted, error, [new OperationItemResult(NasPath, OperationItemOutcome.Failed, error)], true);
    }

    /// <summary>
    /// An upload: the plan (no links followed, every skip reported, bounded, cancellable), then empty folders, then one request
    /// per file, each confirmed by its own answer. Each file is sent from a <see cref="LockedUploadSource"/>: one consistent version, its
    /// length from the same handle, inside the selected tree. A local problem with one file (gone, open for writing elsewhere, turned
    /// into a link) skips that file and the upload goes on; a NAS failure stops it. The user's cancellation aborts the file being sent;
    /// a file whose body was sent completely before a failure has an unknown outcome.
    /// </summary>
    private sealed class UploadWork(
        FileStationService service, string[] localPaths, string target, FileConflictPolicy policy, HashSet<string>? keepExisting, bool moveSources)
        : OperationWork
    {
        public override async Task<OperationResult> RunAsync(OperationControl control)
        {
            if (control.CancelRequested || control.Aborted)
            {
                return OperationResult.EndedBeforeStart(control);
            }

            UploadPlan plan;
            ResolvedDsmApi resolved;
            try
            {
                plan = await Task.Run(() => UploadPlan.Build(localPaths, target, service.UploadPlanning, control.Stopping), control.Stopping)
                    .ConfigureAwait(false);
                resolved = await service._transport.ResolveAsync(UploadApi, control.Abort).ConfigureAwait(false);
            }
            catch (Exception) when (control.Stopping.IsCancellationRequested)
            {
                return OperationResult.EndedBeforeStart(control);
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                return new OperationResult(OperationState.Failed, OperationReason.NotStarted, ex);
            }

            var folders = plan.EmptyFolders;
            var files = plan.Files;
            var items = new UploadItems(plan);
            var end = ItemRunEnd.Completed;
            Exception? error = null;

            for (var i = 0; i < folders.Count && end == ItemRunEnd.Completed; i++)
            {
                if (Stopped(control, ref end))
                {
                    break;
                }

                control.MarkSent();
                try
                {
                    await service.CreateFolderAsync(folders[i].RemoteParent, folders[i].Name, forceParent: true, control.Abort).ConfigureAwait(false);
                    items.Set(i, OperationItemOutcome.Succeeded);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    items.Set(i, DsmException.ProvesNotApplied(ex) ? OperationItemOutcome.Failed : OperationItemOutcome.Unknown, ex);
                    error = ex;
                    end = control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Failed;
                }
            }

            var total = plan.TotalBytes;
            long before = 0;
            var sentFiles = 0;
            var moved = new List<MovedFile>();
            for (var j = 0; j < files.Count && end == ItemRunEnd.Completed; j++)
            {
                if (Stopped(control, ref end))
                {
                    break;
                }

                var file = files[j];
                var index = folders.Count + j;
                if (keepExisting is not null && file.RemoteFolder == target && keepExisting.Contains(file.Name))
                {
                    // Found in the target before the upload and "keep existing" chosen: not sent, reported as kept.
                    items.Set(index, OperationItemOutcome.Skipped, new UploadSourceException(UploadSkipReason.KeptExisting, file.LocalPath));
                    total = Math.Max(0, total - file.Size);
                    continue;
                }

                LockedUploadSource source;
                try
                {
                    source = LockedUploadSource.Open(file.LocalPath, file.Boundary ?? file.LocalPath);
                }
                catch (UploadSourceException ex)
                {
                    items.Set(index, OperationItemOutcome.Skipped, ex);
                    total = Math.Max(0, total - file.Size);
                    continue; // nothing was sent for it
                }

                using (source)
                {
                    // The length of the locked handle is what is announced and sent; the plan only estimated it.
                    total = UploadPlan.AddBytes(total, source.Length - file.Size);
                    var writtenAt = moveSources ? File.GetLastWriteTimeUtc(source.Handle) : default;
                    var fields = new Dictionary<string, string> { ["create_parents"] = "true", ["path"] = file.RemoteFolder };
                    if (policy != FileConflictPolicy.Ask)
                    {
                        var overwrite = policy == FileConflictPolicy.Overwrite;
                        fields["overwrite"] = resolved.Version >= 3 ? (overwrite ? "overwrite" : "skip") : (overwrite ? "true" : "false");
                    }

                    var done = before;
                    var current = total;
                    var fileProgress = new SynchronousProgress<TransferProgress>(p => control.ReportProgress(new OperationProgress(
                        current > 0 ? Math.Clamp((double)(done + p.CompletedBytes) / current, 0, 1) : null, done + p.CompletedBytes, current, sentFiles, files.Count, file.Name)));
                    control.MarkSent();
                    control.ReportProgress(new OperationProgress(current > 0 ? (double)done / current : null, done, current, sentFiles, files.Count, file.Name));
                    try
                    {
                        await service._transport.UploadFileAsync(
                            UploadApi, fields, new UploadContentSource(source.Handle, source.Length), file.Name, fileProgress, control.Stopping,
                            transferTimeouts: service.TransferTimeouts).ConfigureAwait(false);
                        items.Set(index, OperationItemOutcome.Succeeded);
                        before += source.Length;
                        sentFiles++;
                        if (moveSources)
                        {
                            moved.Add(new MovedFile(file.LocalPath, UploadPlan.JoinRemote(file.RemoteFolder, file.Name), source.Length, writtenAt));
                        }
                    }
                    catch (Exception ex) when (DsmException.IsCancellation(ex) && control.Stopping.IsCancellationRequested)
                    {
                        items.Set(index, ex is DsmException { OutcomeUnknown: true } ? OperationItemOutcome.Unknown : OperationItemOutcome.Interrupted);
                        end = control.Aborted ? ItemRunEnd.Aborted : ItemRunEnd.Cancelled;
                    }
                    catch (Exception ex) when (ex is not OutOfMemoryException)
                    {
                        var outcome = DsmException.ProvesNotApplied(ex) ? OperationItemOutcome.Failed
                            : ex is DsmException { OutcomeUnknown: true } ? OperationItemOutcome.Unknown
                            : ex is DsmException ? OperationItemOutcome.Interrupted
                            : OperationItemOutcome.Failed; // local read error while sending
                        items.Set(index, outcome, ex);
                        error = ex;
                        end = ItemRunEnd.Failed;
                    }
                }
            }

            control.ReportProgress(new OperationProgress(total > 0 ? Math.Clamp((double)before / total, 0, 1) : null, before, total, sentFiles, files.Count));
            var result = OperationResult.FromItems(items, end, error);
            return moveSources ? result with { Removal = await RemoveOriginalsAsync(moved, end == ItemRunEnd.Completed, control).ConfigureAwait(false) } : result;
        }

        private readonly record struct MovedFile(string Local, string Remote, long Length, DateTime WrittenUtc);

        /// <summary>
        /// The second half of a move from this computer. A file is deleted here only when the NAS confirmed its upload, shows it now with
        /// exactly the size that was sent, and the file here still has that size and modification time; a selected folder only when the move
        /// emptied it (its subfolders first), and only after a run that reached its end: a folder the NAS may not have created (a failed or
        /// stopped run) stays, even when empty. Links are never followed. Everything else is kept, with its reason.
        /// </summary>
        private async Task<SourceRemoval> RemoveOriginalsAsync(List<MovedFile> moved, bool completed, OperationControl control)
        {
            if (control.Aborted)
            {
                return SourceRemoval.From(0, []);
            }

            var kept = new List<OperationItemResult>();
            var removed = 0;
            if (moved.Count > 0)
            {
                Dictionary<string, long?> onNas;
                try
                {
                    var found = await service.GetItemsAsync(moved.Select(m => m.Remote).ToList(), control.Abort).ConfigureAwait(false);
                    onNas = found.Where(i => !i.IsDirectory).GroupBy(i => i.Path, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Size, StringComparer.Ordinal);
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    return SourceRemoval.From(0, moved.Select(m => Kept(m.Local, SourceKeptReason.NotConfirmedOnNas, ex)).ToList(), ex);
                }

                foreach (var file in moved)
                {
                    if (!onNas.TryGetValue(file.Remote, out var size) || size != file.Length)
                    {
                        kept.Add(Kept(file.Local, SourceKeptReason.NotConfirmedOnNas));
                        continue;
                    }

                    try
                    {
                        var info = new FileInfo(file.Local);
                        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.Length != file.Length || info.LastWriteTimeUtc != file.WrittenUtc)
                        {
                            kept.Add(Kept(file.Local, SourceKeptReason.ChangedSinceTransfer));
                            continue;
                        }

                        info.Delete();
                        removed++;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        kept.Add(Kept(file.Local, SourceKeptReason.DeleteFailed, ex));
                    }
                }
            }

            foreach (var root in localPaths.Select(p => p.TrimEnd('\\', '/')))
            {
                DirectoryInfo top;
                try
                {
                    top = new DirectoryInfo(root);
                    if (!top.Exists || top.Attributes.HasFlag(FileAttributes.ReparsePoint))
                    {
                        continue;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
                {
                    continue;
                }

                if (!completed)
                {
                    kept.Add(Kept(root, SourceKeptReason.NotConfirmedOnNas));
                    continue;
                }

                // Deepest first, so a folder is judged after its subfolders; links and junctions are neither entered nor deleted.
                var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
                List<string> folders;
                try
                {
                    folders = [.. top.EnumerateDirectories("*", options).Select(d => d.FullName).OrderByDescending(d => d.Length), top.FullName];
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    kept.Add(Kept(root, SourceKeptReason.DeleteFailed, ex));
                    continue;
                }

                foreach (var folder in folders)
                {
                    try
                    {
                        if (!Directory.EnumerateFileSystemEntries(folder).Any())
                        {
                            Directory.Delete(folder, recursive: false);
                            removed += folder == top.FullName ? 1 : 0;
                        }
                        else if (folder == top.FullName)
                        {
                            kept.Add(Kept(root, SourceKeptReason.FolderNotEmpty));
                        }
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        if (folder == top.FullName)
                        {
                            kept.Add(Kept(root, SourceKeptReason.DeleteFailed, ex));
                        }
                    }
                }
            }

            return SourceRemoval.From(removed, kept);
        }

        private static OperationItemResult Kept(string path, SourceKeptReason reason, Exception? inner = null) =>
            new(path, OperationItemOutcome.NotAttempted, new SourceKeptException(reason, path, inner));

        /// <summary>
        /// The per-item results of an upload, kept for the whole session (measured 2026-11-21): one byte of state per item and the
        /// plan it refers to; an <see cref="OperationItemResult"/> (with its NAS path) is built only when a view reads it. Errors are kept
        /// only for the items that have one. Written by the upload run, read after it has settled.
        /// </summary>
        private sealed class UploadItems : IReadOnlyList<OperationItemResult>
        {
            private readonly UploadPlan _plan;
            private readonly byte[] _outcomes;
            private readonly Dictionary<int, Exception> _errors = [];
            private readonly int _files;

            public UploadItems(UploadPlan plan)
            {
                _plan = plan;
                _files = plan.EmptyFolders.Count + plan.Files.Count;
                _outcomes = new byte[_files + plan.Skipped.Count];
                Array.Fill(_outcomes, (byte)OperationItemOutcome.NotAttempted);
                for (var k = 0; k < plan.Skipped.Count; k++)
                {
                    _outcomes[_files + k] = (byte)OperationItemOutcome.Skipped;
                }
            }

            public int Count => _outcomes.Length;

            public OperationItemResult this[int index]
            {
                get
                {
                    var folders = _plan.EmptyFolders.Count;
                    string name;
                    Exception? error = _errors.GetValueOrDefault(index);
                    if (index < folders)
                    {
                        var folder = _plan.EmptyFolders[index];
                        name = Child(folder.RemoteParent, folder.Name);
                    }
                    else if (index < _files)
                    {
                        var file = _plan.Files[index - folders];
                        name = Child(file.RemoteFolder, file.Name);
                    }
                    else
                    {
                        var skip = _plan.Skipped[index - _files];
                        name = skip.RemotePath;
                        error ??= new UploadSourceException(skip.Reason, skip.LocalPath);
                    }

                    return new OperationItemResult(name, (OperationItemOutcome)_outcomes[index], error);
                }
            }

            public void Set(int index, OperationItemOutcome outcome, Exception? error = null)
            {
                _outcomes[index] = (byte)outcome;
                if (error is null)
                {
                    _errors.Remove(index);
                }
                else
                {
                    _errors[index] = error;
                }
            }

            public IEnumerator<OperationItemResult> GetEnumerator()
            {
                for (var i = 0; i < Count; i++)
                {
                    yield return this[i];
                }
            }

            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
        }

        private static bool Stopped(OperationControl control, ref ItemRunEnd end)
        {
            if (control.Aborted)
            {
                end = ItemRunEnd.Aborted;
                return true;
            }

            if (control.CancelRequested)
            {
                end = ItemRunEnd.Cancelled;
                return true;
            }

            return false;
        }
    }
}
