using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Strings of the Files module (File Station form, prompts and transfer progress dialog).</summary>
internal static partial class Strings
{
    public static string FsTitle(string? path) => path is null
        ? L("FsTitle.1")
        : L("FsTitle.2", ("path", path));
    public static string FsPathLabel => L("FsPathLabel");
    public static string FsPathName => NameOf(FsPathLabel);
    public static string FsRootPath => L("FsRootPath");
    public static string FsListLabel => L("FsListLabel");
    public static string FsListName => NameOf(FsListLabel);
    public static string ColName => L("ColName");
    public static string ColSize => L("ColSize");
    public static string ColType => L("ColType");
    public static string ColModified => L("ColModified");
    public static string TypeFolder => L("TypeFolder");
    public static string TypeFile => L("TypeFile");
    public static string TypeShare => L("TypeShare");

    public static string FsMenuBarName => L("FsMenuBarName");
    public static string FsMenuActions => L("FsMenuActions");
    public static string FsMenuNavigate => L("FsMenuNavigate");
    public static string FsOpen => L("FsOpen");
    public static string FsOpenName => Plain(FsOpen);
    public static string FsDownload => L("FsDownload");
    public static string FsUploadFiles => L("FsUploadFiles");
    public static string FsUploadFolder => L("FsUploadFolder");
    public static string FsPasteClipboard => L("FsPasteClipboard");
    public static string FsNewFolder => L("FsNewFolder");
    public static string FsRename => L("FsRename");
    public static string FsDelete => L("FsDelete");
    public static string FsCopyNas => L("FsCopyNas");
    public static string FsMoveNas => L("FsMoveNas");
    public static string FsPasteNas => L("FsPasteNas");
    public static string FsRefresh => L("FsRefresh");
    public static string FsParent => L("FsParent");
    public static string FsPrevPage => L("FsPrevPage");
    public static string FsPrevPageName => Plain(FsPrevPage);
    public static string FsNextPage => L("FsNextPage");
    public static string FsNextPageName => Plain(FsNextPage);

    public static string FsLoading => L("FsLoading");
    public static string FsPageInfo(int from, int to, int total, int page, int pages) =>
        total == 0
            ? L("FsPageInfo.1")
            : L("FsPageInfo.2", ("from", from), ("to", to), ("total", total), ("page", page), ("pages", pages));
    public static string FsStatusName => NameOf(FsStatusCaption);
    public static string FsNotAtRoot => L("FsNotAtRoot");
    public static string FsNothingSelected => L("FsNothingSelected");
    public static string FsOneItemNeeded => L("FsOneItemNeeded");
    public static string FsClipboardEmpty => L("FsClipboardEmpty");
    public static string FsNasClipboardEmpty => L("FsNasClipboardEmpty");
    public static string FsNasClipboardSet(int count, bool move) => move
        ? L("FsNasClipboardSet.1", ("count", count))
        : L("FsNasClipboardSet.2", ("count", count));

    public static string FsRenameLabel => L("FsRenameLabel");
    public static string FsRenameName => NameOf(FsRenameLabel);
    public static string FsNewFolderLabel => L("FsNewFolderLabel");
    public static string FsNewFolderName => NameOf(FsNewFolderLabel);
    public static string PromptOk => L("PromptOk");
    public static string PromptOkName => Plain(PromptOk);
    /// <summary>No access key: Esc is the key of Cancel, and a shared letter collided with another control in most dialogs.</summary>
    public static string PromptCancel => L("PromptCancel");
    public static string PromptCancelName => Plain(PromptCancel);

    public static string FsConfirmDeleteTitle => L("FsConfirmDeleteTitle");
    public static string FsDeleted(int count) => L("FsDeleted", ("count", count));
    public static string FsRenamed(string name) => L("FsRenamed", ("name", name));
    public static string FsFolderCreated(string name) => L("FsFolderCreated", ("name", name));
    public static string FsCopied(int count) => L("FsCopied", ("count", count));
    public static string FsMoved(int count) => L("FsMoved", ("count", count));
    public static string FsItemError(string item, string reason) => L("FsItemError", ("reason", reason), ("item", item));

    /// <summary>Several failed items: the first <paramref name="items"/> are listed, <paramref name="more"/> counts the rest.</summary>
    public static string FsItemErrors(IReadOnlyList<string> items, int more, string reason)
    {
        var list = string.Join("; ", items);
        return more > 0
            ? L("FsItemErrors.1", ("reason", reason), ("failedCount", items.Count + more), ("list", list), ("more", more))
            : L("FsItemErrors.2", ("reason", reason), ("itemsCount", items.Count), ("list", list));
    }

    public static string FsSaveTitle => L("FsSaveTitle");
    public static string FsSaveFilterZip => L("FsSaveFilterZip");
    public static string FsSaveFilterAll => L("FsSaveFilterAll");
    public static string FsMultipleArchiveName => L("FsMultipleArchiveName");

    // Transfer progress dialog
    public static string TransferStatusLabel => L("TransferStatusLabel");
    public static string TransferStatusName => NameOf(TransferStatusLabel);
    public static string TransferProgressName => L("TransferProgressName");
    public static string TransferCancel => L("TransferCancel");
    public static string TransferCancelName => Plain(TransferCancel);
    public static string TransferClose => L("TransferClose"); // "&Cancel" had the same key in English
    public static string TransferCloseName => Plain(TransferClose);
    public static string TransferPreparing => L("TransferPreparing");
    public static string TransferCancelling => L("TransferCancelling");
    public static string TransferCurrent(string name, int index, int count) => count > 1
        ? L("TransferCurrent.1", ("name", name), ("index", index), ("count", count))
        : L("TransferCurrent.2", ("name", name));
    public static string TransferBytes(long done, long? total, double? percent)
    {
        var pct = percent is { } p ? string.Create(CultureInfo.CurrentCulture, $"{Math.Round(p * 100):0}%") : "?";
        return total is { } t && t > 0
            ? L("TransferBytes.1", ("pct", pct), ("done", FormatSize(done)), ("size", FormatSize(t)))
            : L("TransferBytes.2", ("done", FormatSize(done)));
    }

    /// <summary>
    /// File and transfer size with binary units written as IEC (1 KiB = 1024 B). Disk and package sizes use MB/GB for powers of 1000; KB/MB/GB for
    /// 1024-based values as well would make "1 GB" mean two different sizes in one program; <see cref="Formatters"/> holds both rules.
    /// </summary>
    public static string FormatSize(long bytes) => Formatters.BinaryBytes(bytes);

    /// <summary>The rounded size followed by the exact count of bytes ("1,5 MiB (1 572 864 B)"), for detail texts that show a rounded cell.</summary>
    public static string FormatSizeExact(long bytes) =>
        bytes < 1024 ? FormatSize(bytes) : FormatSize(bytes) + " (" + bytes.ToString("N0", CultureInfo.CurrentCulture) + " B)";

    public static string FsShortcutsText => L("FsShortcutsText");
}

internal static partial class Strings
{
    public static string ConflictTitlePaste(string path) => L("ConflictTitlePaste", ("path", path));
    public static string ConflictTitleMove(string path) => L("ConflictTitleMove", ("path", path));
    public static string ConflictSummary(int count) => count switch
    {
        0 => L("ConflictSummary.0"),
        1 => L("ConflictSummary.1"),
        _ => L("ConflictSummary.Other", ("count", count)),
    };

    public static string ConflictNoneFound => L("ConflictNoneFound");
    public static string ConflictScanLabel => L("ConflictScanLabel");
    public static string ConflictScanName => NameOf(ConflictScanLabel);

    /// <summary>Why the check of <paramref name="folder"/> did not see every entry, how many it saw, and what each choice then means.</summary>
    public static string ConflictScanIncomplete(ExistingNames scan, string folder)
    {
        var seen = scan.ReportedTotal is { } total
            ? L("ConflictScanIncomplete.1", ("listed", scan.Listed), ("total", total), ("folder", folder))
            : L("ConflictScanIncomplete.2", ("listed", scan.Listed), ("folder", folder));
        var why = scan.Gap switch
        {
            FolderScanGap.TotalMissing => L("ConflictScanIncomplete.TotalMissing"),
            FolderScanGap.OffsetIgnored => L("ConflictScanIncomplete.OffsetIgnored"),
            FolderScanGap.TotalChanged => L("ConflictScanIncomplete.TotalChanged"),
            FolderScanGap.EndedBeforeTotal => L("ConflictScanIncomplete.EndedBeforeTotal"),
            FolderScanGap.LimitReached => L("ConflictScanIncomplete.LimitReached"),
            _ => string.Empty,
        };
        return seen + " " + why + " " + L("ConflictScanIncomplete.8");
    }

    public static string ConflictCheckFailed(string folder, string reason) => L("ConflictCheckFailed", ("folder", folder), ("reason", reason));
    public static string ConflictListLabel => L("ConflictListLabel");
    public static string ConflictListName => NameOf(ConflictListLabel);
    public static string ConflictGroup => L("ConflictGroup");
    public static string ConflictKeep => L("ConflictKeep");
    public static string ConflictKeepName => Plain(ConflictKeep);
    public static string ConflictReplace => L("ConflictReplace");
    public static string ConflictReplaceName => Plain(ConflictReplace);
    public static string ConflictUploadButton => L("ConflictUploadButton");
    public static string ConflictUploadButtonName => Plain(ConflictUploadButton);
    public static string ConflictPasteButton => L("ConflictPasteButton");
    public static string ConflictPasteButtonName => Plain(ConflictPasteButton);
    public static string ConflictMoveButton => L("ConflictMoveButton");
    public static string ConflictMoveButtonName => Plain(ConflictMoveButton);
}
