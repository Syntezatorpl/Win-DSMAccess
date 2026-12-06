using System.Globalization;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of session operations. Every outcome sentence says only what the program knows: a requested cancellation is never
/// called a confirmed one, a finished NAS task is not called a success of every item, and an unknown outcome says what to check.
/// </summary>
internal static partial class Strings
{
    private const int ListedItems = 10;

    // ---------------------------------------------------------------- names

    public static string OpKind(OperationKind kind) => kind switch
    {
        OperationKind.Download => L("OpKind.Download"),
        OperationKind.Upload => L("OpKind.Upload"),
        OperationKind.Copy => L("OpKind.Copy"),
        OperationKind.Move => L("OpKind.Move"),
        OperationKind.Delete => L("OpKind.Delete"),
        OperationKind.Compress => L("OpKind.Compress"),
        OperationKind.Save => L("OpKind.Save"),
        OperationKind.MoveFromComputer => L("OpKind.MoveFromComputer"),
        OperationKind.CopyToComputer => L("OpKind.CopyToComputer"),
        OperationKind.MoveToComputer => L("OpKind.MoveToComputer"),
        _ => L("OpKind.Other"),
    };

    public static string OpState(OperationSnapshot s) => s.Checking ? L("OpState.1") : s.State switch
    {
        OperationState.Queued => L("OpState.Queued"),
        OperationState.Running => L("OpState.Running"),
        OperationState.CancelRequested => L("OpState.CancelRequested"),
        OperationState.Succeeded => L("OpState.Succeeded"),
        OperationState.PartiallySucceeded => L("OpState.PartiallySucceeded"),
        OperationState.Failed when OperationsUi.KeptAllExisting(s) => L("OpState.Failed"),
        OperationState.Failed => L("OpState.Failed_2"),
        OperationState.CancelledConfirmed => L("OpState.CancelledConfirmed"),
        _ => L("OpState.Other"),
    };

    public static string OpItemOutcome(OperationItemOutcome outcome) => outcome switch
    {
        OperationItemOutcome.Succeeded => L("OpItemOutcome.Succeeded"),
        OperationItemOutcome.Failed => L("OpItemOutcome.Failed"),
        OperationItemOutcome.Interrupted => L("OpItemOutcome.Interrupted"),
        OperationItemOutcome.NotAttempted => L("OpItemOutcome.NotAttempted"),
        OperationItemOutcome.Skipped => L("OpItemOutcome.Skipped"),
        _ => L("OpItemOutcome.Other"),
    };

    /// <summary>"Kopiowanie do /dest" – the operation and its frozen target in a few words.</summary>
    public static string OpPhrase(OperationTarget t)
    {
        var first = t.Sources.Count > 0 ? t.Sources[0] : string.Empty;
        var more = t.Sources.Count > 1 ? L("OpPhrase.1", ("more", t.Sources.Count - 1)) : string.Empty;
        return t.Kind switch
        {
            OperationKind.Download => L("OpPhrase.Download", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.Upload => L("OpPhrase.Upload", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.Copy => L("OpPhrase.Copy", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.Move => L("OpPhrase.Move", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.Delete => L("OpPhrase.Delete", ("first", first), ("more", more)),
            OperationKind.Compress => L("OpPhrase.Compress", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.Save => L("OpPhrase.Save", ("first", first)),
            OperationKind.MoveFromComputer => L("OpPhrase.MoveFromComputer", ("first", first), ("more", more), ("destination", t.Destination)),
            OperationKind.CopyToComputer => L("OpPhrase.CopyToComputer", ("first", first), ("more", more)),
            OperationKind.MoveToComputer => L("OpPhrase.MoveToComputer", ("first", first), ("more", more)),
            _ => L("OpPhrase.Other", ("first", first), ("destination", t.Destination)),
        };
    }

    /// <summary>
    /// The "Target" column of the operation list: what and where to, without the kind of operation, which the first column of the row
    /// already says ("/docs/a.txt do /backup").
    /// </summary>
    public static string OpTargetCell(OperationTarget t)
    {
        var first = t.Sources.Count > 0 ? t.Sources[0] : string.Empty;
        var more = t.Sources.Count > 1 ? L("OpTargetCell.1", ("more", t.Sources.Count - 1)) : string.Empty;
        return t.Kind is OperationKind.Delete or OperationKind.Save || string.IsNullOrEmpty(t.Destination)
            ? first + more
            : L("OpTargetCell.2", ("first", first), ("more", more), ("destination", t.Destination));
    }

    public static string OpTitle(OperationSnapshot s) => OpKind(s.Target.Kind) + " – " + OpState(s);

    /// <summary>
    /// The first column of the operation list, the only one a screen reader reads on the arrows: kind, item and state
    /// ("Pobieranie notatki.txt: Trwa"). No percentage: a name changing every second would be announced again and again.
    /// </summary>
    public static string OpListItem(OperationSnapshot s)
    {
        var sources = s.Target.Sources;
        var name = sources.Count > 0 ? ShortName(sources[0]) : string.Empty;
        var more = sources.Count > 1 ? L("OpListItem", ("more", sources.Count - 1)) : string.Empty;
        return $"{OpKind(s.Target.Kind)} {name}{more}: {OpState(s)}";
    }

    private static string ShortName(string path)
    {
        var trimmed = path.TrimEnd('/', '\\');
        var slash = trimmed.LastIndexOfAny(['/', '\\']);
        return slash >= 0 && slash < trimmed.Length - 1 ? trimmed[(slash + 1)..] : trimmed;
    }

    // ---------------------------------------------------------------- progress

    /// <summary>The last measured progress, or what the operation is waiting for.</summary>
    public static string OpProgress(OperationSnapshot s)
    {
        if (s.Checking)
        {
            return L("OpProgress.1");
        }

        switch (s.State)
        {
            case OperationState.Queued:
                return L("OpProgress.2");
            case OperationState.CancelRequested:
                return !s.Target.IsTransfer
                    ? L("OpProgress.3")
                    : L("OpProgress.4");
        }

        return MeasuredProgress(s.Progress) ?? L("OpProgress.5");
    }

    private static string? MeasuredProgress(OperationProgress? p)
    {
        if (p is null)
        {
            return null;
        }

        var parts = new List<string>();
        if (p.Fraction is { } fraction)
        {
            parts.Add(L("MeasuredProgress.1", ("percent", Percent(fraction))));
        }

        if (p.ProcessedBytes is { } bytes)
        {
            parts.Add(p.TotalBytes is { } total and > 0
                ? L("MeasuredProgress.2", ("bytes", FormatSize(bytes)), ("total", FormatSize(total)))
                : L("MeasuredProgress.3", ("bytes", FormatSize(bytes))));
        }

        if (p.ProcessedItems is { } items)
        {
            parts.Add(p.TotalItems is { } count and > 0
                ? L("MeasuredProgress.4", ("items", items), ("count", count))
                : L("MeasuredProgress.5", ("items", items)));
        }

        if (!string.IsNullOrEmpty(p.CurrentItem))
        {
            parts.Add(L("MeasuredProgress.6", ("currentItem", p.CurrentItem)));
        }

        return parts.Count == 0 ? null : string.Join(", ", parts) + ".";
    }

    private static string Percent(double fraction) => string.Create(CultureInfo.CurrentCulture, $"{Math.Round(fraction * 100):0}%");

    // ---------------------------------------------------------------- outcome

    /// <summary>The final, truthful sentence of an ended operation (or its progress while active).</summary>
    public static string OpOutcome(OperationSnapshot s)
    {
        if (s.IsActive)
        {
            return OpPhrase(s.Target) + ": " + OpProgress(s);
        }

        var text = s.Target.Kind switch
        {
            OperationKind.Download => DownloadOutcome(s),
            OperationKind.Upload => UploadOutcome(s),
            OperationKind.Save => SaveOutcome(s),
            OperationKind.MoveFromComputer => UploadOutcome(s) + RemovalText(s),
            OperationKind.CopyToComputer or OperationKind.MoveToComputer => ExportOutcome(s) + RemovalText(s),
            _ => TaskOutcome(s),
        };
        if (s.State == OperationState.Succeeded && s.CancelWasRequested)
        {
            text = L("OpOutcome") + text;
        }

        return text;
    }

    private static string Why(Exception? error) => error is null ? string.Empty : " " + FileStationForm.ErrorText(error);

    /// <summary>
    /// The request was answered with a refused redirect: the NAS or a proxy did answer, just not with a confirmation, so an
    /// unknown outcome must not be described as "the NAS did not answer".
    /// </summary>
    private static bool Redirected(Exception? error) => error is DsmException { Kind: DsmErrorKind.RedirectRefused };

    private static string DownloadOutcome(OperationSnapshot s)
    {
        var file = s.Target.Destination;
        var name = ShortName(file ?? string.Empty); // the success names the file only: the user has just chosen the folder, and the details keep the full path
        var unchanged = L("DownloadOutcome.1", ("file", file));
        return s.State switch
        {
            OperationState.Succeeded => s.Progress?.ProcessedBytes is { } bytes
                ? L("DownloadOutcome.Succeeded", ("name", name), ("bytes", FormatSize(bytes)))
                : L("DownloadOutcome.Succeeded_2", ("name", name)),
            OperationState.CancelledConfirmed when s.Reason == OperationReason.SessionEnded =>
                L("DownloadOutcome.CancelledConfirmed") + unchanged,
            OperationState.CancelledConfirmed => L("DownloadOutcome.CancelledConfirmed_2") + unchanged,
            OperationState.Failed => L("DownloadOutcome.Failed") + Why(s.Error) + unchanged,
            _ => Unknown(s),
        };
    }

    private static string UploadOutcome(OperationSnapshot s)
    {
        var target = s.Target.Destination;
        var total = s.Items.Count;
        var confirmed = s.CountItems(OperationItemOutcome.Succeeded);
        var skipped = s.CountItems(OperationItemOutcome.Skipped);
        var interrupted = s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Interrupted);
        var interruptedText = interrupted is null ? string.Empty
            : L("UploadOutcome.1", ("name", interrupted.Name));
        switch (s.State)
        {
            case OperationState.Succeeded:
                return L("UploadOutcome.2", ("target", target), ("confirmed", confirmed));
            case OperationState.PartiallySucceeded:
                return L("UploadOutcome.3", ("confirmed", confirmed), ("total", total), ("target", target))
                    + SkippedText(s) + NotDone(s) + Why(s.Error) + interruptedText;
            case OperationState.Failed when s.Reason != OperationReason.NotStarted && total > 0 && skipped == total:
                return L("UploadOutcome.4", ("target", target))
                    + SkippedText(s);
            case OperationState.Failed when s.Reason == OperationReason.NotStarted || total == 0:
                return L("UploadOutcome.5", ("target", target)) + Why(s.Error);
            case OperationState.Failed:
                return L("UploadOutcome.6", ("target", target)) + Why(s.Error) + interruptedText + SkippedText(s);
            case OperationState.CancelledConfirmed when !s.Sent:
                return L("UploadOutcome.7");
            case OperationState.CancelledConfirmed:
                var why = s.Reason == OperationReason.SessionEnded
                    ? L("UploadOutcome.8")
                    : L("UploadOutcome.9");
                return why + L("UploadOutcome.10", ("confirmed", confirmed), ("total", total), ("target", target)) + interruptedText + SkippedText(s);
            default:
                var unknown = s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Unknown);
                return unknown is null
                    ? Unknown(s)
                    : (Redirected(unknown.Error ?? s.Error)
                        // A redirect may come before the whole file was read, so this text never says the file was sent completely.
                        ? L("UploadOutcome.11", ("name", unknown.Name))
                        : L("UploadOutcome.12", ("name", unknown.Name)))
                        + Why(unknown.Error ?? s.Error)
                        + L("UploadOutcome.13", ("confirmed", confirmed), ("total", total), ("target", target))
                        + SkippedText(s);
        }
    }

    /// <summary>
    /// A local copy saved over its NAS file. A refused save says that nothing was sent and that the changes are still in the copy; a version
    /// conflict says where the user decides.
    /// </summary>
    private static string SaveOutcome(OperationSnapshot s)
    {
        var file = s.Target.Sources.Count > 0 ? s.Target.Sources[0] : string.Empty;
        var kept = L("SaveOutcome.Kept");
        var notCompleted = L("SaveOutcome.NotCompleted");
        switch (s.State)
        {
            case OperationState.Succeeded:
                return L("SaveOutcome.1", ("file", file));
            case OperationState.Failed when s.Error is NasFileChangedException:
                return L("SaveOutcome.2", ("file", file)) + kept + " " + ChooseInOpenedFiles;
            case OperationState.Failed when s.Reason == OperationReason.NotStarted:
                return L("SaveOutcome.3", ("file", file)) + Why(s.Error) + kept;
            case OperationState.Failed:
                return L("SaveOutcome.4", ("file", file)) + Why(s.Error)
                    + (s.Items.Any(i => i.Outcome == OperationItemOutcome.Interrupted) ? notCompleted : string.Empty) + kept;
            case OperationState.CancelledConfirmed when !s.Sent:
                return L("SaveOutcome.5", ("file", file)) + kept;
            case OperationState.CancelledConfirmed:
                return (s.Reason == OperationReason.SessionEnded
                        ? L("SaveOutcome.6", ("file", file))
                        : L("SaveOutcome.7", ("file", file)))
                    + notCompleted + kept;
            default:
                var unknown = s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Unknown);
                return (unknown is not null && Redirected(unknown.Error ?? s.Error)
                        ? L("SaveOutcome.8", ("file", file))
                        : L("SaveOutcome.9", ("file", file)))
                    + Why(unknown?.Error ?? s.Error)
                    + L("SaveOutcome.NotSentAgain")
                    + kept + " " + ChooseInOpenedFiles;
        }
    }

    /// <summary>Where the user decides about a copy that is not saved by itself.</summary>
    private static string ChooseInOpenedFiles => L("ChooseInOpenedFiles");

    /// <summary>
    /// A paste in Windows. The program knows what it handed over (every byte of a file, checked against its size on the NAS), not
    /// what Windows wrote, so the texts say "handed over".
    /// </summary>
    private static string ExportOutcome(OperationSnapshot s)
    {
        var files = s.Items.Count(i => i.Outcome != OperationItemOutcome.Skipped);
        var handed = s.CountItems(OperationItemOutcome.Succeeded);
        var bytes = s.Progress?.ProcessedBytes is { } b ? " (" + FormatSize(b) + ")" : string.Empty;
        var before = L("ExportOutcome.Before", ("handed", handed), ("files", files));
        return s.State switch
        {
            OperationState.Succeeded => L("ExportOutcome.Succeeded", ("handed", handed), ("bytes", bytes)),
            OperationState.PartiallySucceeded => L("ExportOutcome.PartiallySucceeded", ("handed", handed), ("files", files), ("bytes", bytes))
                + NotHandedOver(s) + SkippedText(s),
            OperationState.Failed when s.Items.All(i => i.Outcome is OperationItemOutcome.NotAttempted or OperationItemOutcome.Skipped) =>
                L("ExportOutcome.NothingTaken") + SkippedText(s),
            OperationState.Failed => L("ExportOutcome.Failed") + Why(s.Error) + NotHandedOver(s) + SkippedText(s),
            OperationState.CancelledConfirmed when s.Reason == OperationReason.SessionEnded => L("ExportOutcome.SessionEnded") + before,
            OperationState.CancelledConfirmed => L("ExportOutcome.Cancelled") + before,
            _ => Unknown(s),
        };
    }

    /// <summary>Files Windows did not receive completely: not asked for, interrupted, or failed with the reason.</summary>
    private static string NotHandedOver(OperationSnapshot s)
    {
        var missing = s.Items.Where(i => i.Outcome is not (OperationItemOutcome.Succeeded or OperationItemOutcome.Skipped)).ToList();
        if (missing.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join("; ", missing.Take(ListedItems).Select(i => i.Name + " – " + (i.Error is null ? OpItemOutcome(i.Outcome) : FileStationForm.ErrorText(i.Error))));
        var rest = missing.Count > ListedItems ? L("NotHandedOver.More", ("more", missing.Count - ListedItems)) : string.Empty;
        return L("NotHandedOver.List", ("count", missing.Count), ("listed", listed), ("rest", rest));
    }

    /// <summary>What a move did with the originals: deleted, kept (each with its reason) or unknown.</summary>
    private static string RemovalText(OperationSnapshot s)
    {
        if (s.Removal is not { } removal)
        {
            return string.Empty;
        }

        var local = s.Target.Kind == OperationKind.MoveFromComputer;
        var kept = removal.Kept;
        var listed = string.Join("; ", kept.Take(ListedItems).Select(i => i.Name + " – " + (i.Error is null ? OpItemOutcome(i.Outcome) : FileStationForm.ErrorText(i.Error))));
        var rest = kept.Count > ListedItems ? L("RemovalText.More", ("more", kept.Count - ListedItems)) : string.Empty;
        var keptText = kept.Count == 0 ? "." : L("RemovalText.Kept", ("count", kept.Count), ("listed", listed), ("rest", rest));
        return removal.Outcome switch
        {
            RemovalOutcome.Removed or RemovalOutcome.PartlyRemoved => (local
                ? L("RemovalText.RemovedLocal", ("removed", removal.Removed))
                : L("RemovalText.RemovedNas", ("removed", removal.Removed))) + keptText,
            RemovalOutcome.Unknown => L("RemovalText.Unknown") + Why(removal.Error),
            _ => (local
                ? L("RemovalText.NotRemovedLocal")
                : L("RemovalText.NotRemovedNas")) + keptText + (kept.Count == 0 ? Why(removal.Error) : string.Empty),
        };
    }

    /// <summary>The items not sent because of their local source, each with its reason.</summary>
    private static string SkippedText(OperationSnapshot s)
    {
        var skipped = s.Items.Where(i => i.Outcome == OperationItemOutcome.Skipped).ToList();
        if (skipped.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join("; ", skipped.Take(ListedItems).Select(i => i.Error is null ? i.Name : i.Name + " – " + FileStationForm.ErrorText(i.Error)));
        var rest = skipped.Count > ListedItems ? L("SkippedText.1", ("more", skipped.Count - ListedItems)) : string.Empty;
        return L("SkippedText.2", ("skippedCount", skipped.Count), ("listed", listed), ("rest", rest));
    }

    // ---------------------------------------------------------------- upload sources

    public static string UploadSkipReasonText(UploadSkipReason reason) => reason switch
    {
        UploadSkipReason.Link => L("UploadSkipReasonText.Link"),
        UploadSkipReason.Missing => L("UploadSkipReasonText.Missing"),
        UploadSkipReason.Disappeared => L("UploadSkipReasonText.Disappeared"),
        UploadSkipReason.AccessDenied => L("UploadSkipReasonText.AccessDenied"),
        UploadSkipReason.InUse => L("UploadSkipReasonText.InUse"),
        UploadSkipReason.OutsideSelection => L("UploadSkipReasonText.OutsideSelection"),
        UploadSkipReason.NotAFile => L("UploadSkipReasonText.NotAFile"),
        UploadSkipReason.KeptExisting => L("UploadSkipReasonText.KeptExisting"),
        _ => L("UploadSkipReasonText.Other"),
    };

    /// <summary>A plan refused as a whole: why, and that nothing was sent (no part of the selection is uploaded on its own).</summary>
    public static string UploadPlanTooLarge(UploadPlanTooLargeException ex) => ex.Kind switch
    {
        UploadPlanLimit.TotalBytes => L("UploadPlanTooLarge.TotalBytes"),
        UploadPlanLimit.Depth => L("UploadPlanTooLarge.Depth", ("path", ex.Path), ("limit", ex.Limit)),
        _ => L("UploadPlanTooLarge.Other", ("limit", ex.Limit)),
    };

    private static string NotDone(OperationSnapshot s)
    {
        var missing = s.Items.Where(i => i.Outcome is not (OperationItemOutcome.Succeeded or OperationItemOutcome.Skipped)).Select(i => i.Name).ToList();
        if (missing.Count == 0)
        {
            return string.Empty;
        }

        var listed = string.Join(", ", missing.Take(ListedItems));
        var rest = missing.Count > ListedItems ? L("NotDone.1", ("more", missing.Count - ListedItems)) : string.Empty;
        return L("NotDone.2", ("listed", listed), ("rest", rest));
    }

    private static string TaskOutcome(OperationSnapshot s)
    {
        var phrase = OpPhrase(s.Target);
        var total = s.Items.Count;
        var confirmed = s.CountItems(OperationItemOutcome.Succeeded);
        return s.State switch
        {
            OperationState.Succeeded when s.ItemsReported =>
                L("TaskOutcome.Succeeded", ("phrase", phrase), ("confirmed", confirmed)),
            OperationState.Succeeded => L("TaskOutcome.Succeeded_2", ("phrase", phrase)),
            OperationState.PartiallySucceeded => L("TaskOutcome.PartiallySucceeded", ("phrase", phrase), ("confirmed", confirmed), ("total", total))
                + NotDone(s) + Why(s.Error),
            OperationState.Failed when s.Reason == OperationReason.NotStarted || !s.ItemsReported =>
                L("TaskOutcome.Failed", ("phrase", phrase)) + Why(s.Error),
            OperationState.Failed => L("TaskOutcome.Failed_2", ("phrase", phrase)) + Why(s.Error),
            OperationState.CancelledConfirmed when !s.Sent =>
                L("TaskOutcome.CancelledConfirmed", ("phrase", phrase)),
            OperationState.CancelledConfirmed when s.ItemsReported =>
                L("TaskOutcome.CancelledConfirmed_2", ("phrase", phrase), ("confirmed", confirmed), ("total", total)),
            OperationState.CancelledConfirmed =>
                L("TaskOutcome.CancelledConfirmed_3", ("phrase", phrase)),
            _ => Unknown(s),
        };
    }

    /// <summary>An unknown outcome: why it is unknown, that nothing was repeated, and what to check.</summary>
    private static string Unknown(OperationSnapshot s)
    {
        var phrase = OpPhrase(s.Target);
        var mayRun = L("Unknown.1");
        var text = s.Reason switch
        {
            OperationReason.RequestUnconfirmed when s.Items.FirstOrDefault(i => i.Outcome == OperationItemOutcome.Unknown) is { } item =>
                (Redirected(item.Error ?? s.Error)
                    ? L("Unknown.2", ("phrase", phrase), ("name", item.Name))
                    : L("Unknown.3", ("phrase", phrase), ("name", item.Name)))
                + L("Unknown.RequestUnconfirmed")
                + Why(item.Error ?? s.Error),
            OperationReason.RequestUnconfirmed =>
                (Redirected(s.Error)
                    ? L("Unknown.5", ("phrase", phrase))
                    : L("Unknown.6", ("phrase", phrase)))
                + L("Unknown.RequestUnconfirmed_2")
                + Why(s.Error),
            OperationReason.TaskIdMissing =>
                L("Unknown.TaskIdMissing", ("phrase", phrase)),
            OperationReason.TaskNoLongerAvailable =>
                L("Unknown.TaskNoLongerAvailable", ("phrase", phrase))
                + (s.CancelWasRequested ? L("Unknown.10") : string.Empty),
            OperationReason.StatusUnavailable =>
                L("Unknown.StatusUnavailable", ("phrase", phrase)) + Why(s.Error) + mayRun,
            OperationReason.StatusError =>
                L("Unknown.StatusError", ("phrase", phrase))
                + Why(s.Error) + L("Unknown.StatusError_2"),
            OperationReason.StopNotConfirmed =>
                L("Unknown.StopNotConfirmed", ("phrase", phrase))
                + Why(s.Error) + mayRun,
            OperationReason.EndedAfterStopRequest =>
                L("Unknown.EndedAfterStopRequest", ("phrase", phrase)),
            OperationReason.NoProgress =>
                L("Unknown.NoProgress", ("phrase", phrase), ("noProgressLimit", Duration(TaskTrackingPolicy.Default.NoProgressLimit))) + mayRun,
            OperationReason.TrackingDeadline =>
                L("Unknown.TrackingDeadline", ("phrase", phrase), ("deadline", Duration(TaskTrackingPolicy.Default.Deadline))) + mayRun,
            OperationReason.SessionEnded =>
                L("Unknown.SessionEnded", ("phrase", phrase)),
            _ => L("Unknown.Other", ("phrase", phrase)) + Why(s.Error),
        };

        if (s.TaskId is { } id)
        {
            text += L("Unknown.20", ("id", id));
            if (s.Reason is OperationReason.StatusUnavailable or OperationReason.StatusError or OperationReason.StopNotConfirmed
                or OperationReason.NoProgress or OperationReason.TrackingDeadline or OperationReason.InternalError)
            {
                text += L("Unknown.21");
            }
        }

        return text;
    }

    private static string Duration(TimeSpan span) => span.TotalHours >= 1
        ? L("Duration.1", ("hours", span.TotalHours))
        : L("Duration.2", ("minutes", span.TotalMinutes));

    // ---------------------------------------------------------------- details (inspect)

    public static string OpDetails(OperationSnapshot s)
    {
        var lines = new List<string>
        {
            L("OpDetails.1", ("kind", OpKind(s.Target.Kind))),
            L("OpDetails.2", ("sources", string.Join(", ", s.Target.Sources.Take(ListedItems))))
                + (s.Target.Sources.Count > ListedItems ? L("OpDetails.3", ("more", s.Target.Sources.Count - ListedItems)) : string.Empty),
        };
        if (s.Target.Destination is { } destination)
        {
            lines.Add(L("OpDetails.4", ("destination", destination)));
        }

        lines.Add(L("OpDetails.5", ("state", OpState(s))));
        if (s.TaskId is { } id)
        {
            lines.Add(L("OpDetails.6", ("id", id)));
        }

        if (MeasuredProgress(s.Progress) is { } progress)
        {
            var at = s.ProgressAt is { } when ? when.ToLocalTime().ToString("T", CultureInfo.CurrentCulture) : string.Empty;
            lines.Add(L("OpDetails.7", ("at", at), ("progress", progress)));
        }

        lines.Add(s.IsActive
            ? L("OpDetails.8", ("progress", OpProgress(s))) // no result yet
            : L("OpDetails.9", ("outcome", OpOutcome(s))));
        if (s.Items.Count > 0)
        {
            lines.Add(L("OpDetails.10"));
            lines.AddRange(s.Items.Take(50).Select(i => $"- {i.Name}: {OpItemOutcome(i.Outcome)}" + (i.Error is null ? string.Empty : " (" + FileStationForm.ErrorText(i.Error) + ")")));
            if (s.Items.Count > 50)
            {
                lines.Add(L("OpDetails.11", ("more", s.Items.Count - 50)));
            }
        }
        else if (!s.ItemsReported && !s.Target.IsTransfer)
        {
            lines.Add(L("OpDetails.12"));
        }

        lines.Add(L("OpDetails.13", ("started", s.CreatedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture))));
        if (s.EndedAt is { } ended)
        {
            lines.Add(L("OpDetails.14", ("ended", ended.ToLocalTime().ToString("G", CultureInfo.CurrentCulture))));
        }

        return string.Join(Environment.NewLine, lines);
    }

    // ---------------------------------------------------------------- starts, conflicts, exit

    public static string OpStartedOnNas(OperationTarget t) => L("OpStartedOnNas", ("phrase", OpPhrase(t)));

    public static string OpConflictActive(OperationSnapshot other) => L("OpConflictActive", ("target", OpPhrase(other.Target)));

    public static string OpConflictUncertainTitle => L("OpConflictUncertainTitle");

    public static string OpConflictUncertainQuestion(OperationSnapshot other) => L("OpConflictUncertainQuestion", ("otherOutcome", OpOutcome(other)));

    public static string OpShuttingDown => L("OpShuttingDown");

    public static string OpExitTitle => L("OpExitTitle");

    public static string OpExitQuestion(IReadOnlyList<OperationSnapshot> active) => L("OpExitQuestion", ("activeCount", active.Count), ("active", List(active)));

    private static string List(IReadOnlyList<OperationSnapshot> operations) =>
        string.Join(Environment.NewLine, operations.Take(ListedItems).Select(o => "- " + OpPhrase(o.Target) + " (" + OpState(o) + ")"));

    public static string OpModuleClosedNotice(int count) => L("OpModuleClosedNotice", ("count", count));

    // ---------------------------------------------------------------- operation list and preview

    public static string MenuOperations => L("MenuOperations");
    public static string MenuOperationList => L("MenuOperationList");
    public static string FsOperations => L("FsOperations");

    public static string OpsTitle => L("OpsTitle");
    public static string OpsListLabel => L("OpsListLabel");
    public static string OpsListName => NameOf(OpsListLabel);
    public static string OpsListDescription => L("OpsListDescription");
    public static string OpsColOperation => L("OpsColOperation");
    public static string OpsColTarget => L("OpsColTarget");
    public static string OpsColState => L("OpsColState");
    public static string OpsColProgress => L("OpsColProgress");
    public static string OpsDetailsLabel => L("OpsDetailsLabel");
    public static string OpsDetailsName => NameOf(OpsDetailsLabel);
    public static string OpsShowPreview => L("OpsShowPreview");
    public static string OpsShowPreviewName => Plain(OpsShowPreview);
    public static string OpsCancel => L("OpsCancel");
    public static string OpsCancelName => Plain(OpsCancel);
    public static string OpsReconcile => L("OpsReconcile");
    public static string OpsReconcileName => Plain(OpsReconcile);
    public static string OpsReconcileDescription => L("OpsReconcileDescription");
    public static string OpsEmpty => L("OpsEmpty");
    public static string OpsNothingSelected => L("OpsNothingSelected");
    public static string OpsCancelSent => L("OpsCancelSent");
    public static string OpsCannotCancel => L("OpsCannotCancel");
    public static string OpsReconcileStarted => L("OpsReconcileStarted");
    public static string OpsCannotReconcile => L("OpsCannotReconcile");

    public static string OpStatusLabel => L("OpStatusLabel");
    public static string OpStatusName => NameOf(OpStatusLabel);
    public static string OpProgressName => L("OpProgressName");
    public static string OpCancelTask => L("OpCancelTask");
    public static string OpCancelTaskName => Plain(OpCancelTask);
}
