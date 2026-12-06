using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of the one clipboard of the Files module: Copy, Cut and Paste between folders of the NAS and File Explorer, Copy to… and Move to…
/// with a chosen or typed NAS folder, and what a move did with the originals.
/// </summary>
internal static partial class Strings
{
    public static string FsCopy => L("FsCopy");
    public static string FsCut => L("FsCut");
    public static string FsPaste => L("FsPaste");
    public static string FsCopyTo => L("FsCopyTo");
    public static string FsMoveTo => L("FsMoveTo");

    /// <summary>The selection is on the Windows clipboard: where it can be pasted, and for a cut when the originals go.</summary>
    public static string FsClipPlaced(int count, bool move) => move
        ? L("FsClipPlaced.Cut", ("count", count))
        : L("FsClipPlaced.Copied", ("count", count));

    public static string FsClipNotPlaced => L("FsClipNotPlaced");

    /// <summary>The listing for File Explorer failed: pasting on the NAS still works (it needs no listing).</summary>
    public static string FsClipExplorerUnavailable(string reason) => L("FsClipExplorerUnavailable", ("reason", reason));

    /// <summary>Items File Explorer will not receive (their names or places do not fit Windows), named before the paste.</summary>
    public static string FsClipExplorerSkips(IReadOnlyList<ExportSkip> skipped)
    {
        var listed = string.Join("; ", skipped.Take(ListedItems).Select(s => s.NasPath + " – " + ExportSkipReasonText(s.Reason)));
        var rest = skipped.Count > ListedItems ? L("FsClipExplorerSkips.More", ("more", skipped.Count - ListedItems)) : string.Empty;
        return L("FsClipExplorerSkips.List", ("count", skipped.Count), ("listed", listed), ("rest", rest));
    }

    /// <summary>File Explorer asked for the description of a paste and the program could not give it: nothing was handed over.</summary>
    public static string ClipPasteInWindowsFailed(string reason) => L("ClipPasteInWindowsFailed", ("reason", reason));

    public static string ExportSkipReasonText(ExportSkipReason reason) => reason switch
    {
        ExportSkipReason.NameNotAllowed => L("ExportSkipReasonText.NameNotAllowed"),
        ExportSkipReason.PathTooLong => L("ExportSkipReasonText.PathTooLong"),
        ExportSkipReason.SizeUnknown => L("ExportSkipReasonText.SizeUnknown"),
        _ => L("ExportSkipReasonText.Other"),
    };

    public static string SourceKeptReasonText(SourceKeptReason reason) => reason switch
    {
        SourceKeptReason.NotConfirmedOnNas => L("SourceKeptReasonText.NotConfirmedOnNas"),
        SourceKeptReason.ChangedSinceTransfer => L("SourceKeptReasonText.ChangedSinceTransfer"),
        SourceKeptReason.PasteNotConfirmed => L("SourceKeptReasonText.PasteNotConfirmed"),
        SourceKeptReason.FolderNotEmpty => L("SourceKeptReasonText.FolderNotEmpty"),
        _ => L("SourceKeptReasonText.Other"),
    };

    public static string ExportPlanTooLarge(int limit) => L("ExportPlanTooLarge", ("limit", limit));

    public static string ExportListingIncomplete(string folder, FolderScanGap gap) =>
        L("ExportListingIncomplete", ("folder", folder)) + " " + ScanGapText(gap);

    /// <summary>Why a listing of a folder did not see every entry.</summary>
    public static string ScanGapText(FolderScanGap gap) => gap switch
    {
        FolderScanGap.TotalMissing => L("ScanGapText.TotalMissing"),
        FolderScanGap.OffsetIgnored => L("ScanGapText.OffsetIgnored"),
        FolderScanGap.TotalChanged => L("ScanGapText.TotalChanged"),
        FolderScanGap.EndedBeforeTotal => L("ScanGapText.EndedBeforeTotal"),
        FolderScanGap.LimitReached => L("ScanGapText.LimitReached"),
        _ => string.Empty,
    };

    public static string FsSameFolder => L("FsSameFolder");
    public static string FsIntoItself => L("FsIntoItself");

    // ---------------------------------------------------------------- Copy to… / Move to… (the NAS folder picker)

    public static string FsCopyToTitle(int count) => L("FsCopyToTitle", ("count", count));
    public static string FsMoveToTitle(int count) => L("FsMoveToTitle", ("count", count));
    public static string FsCopyHere => L("FsCopyHere");
    public static string FsMoveHere => L("FsMoveHere");

    public static string PickGo => L("PickGo");
    public static string PickGoName => Plain(PickGo);
    public static string PickPathDescription => L("PickPathDescription");
    public static string PickPathInvalid => L("PickPathInvalid");
}
