using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>File Station strings for the committed view and frozen targets.</summary>
internal static partial class Strings
{
    private static string Where(string? path) => path ?? FsRootPath;

    // Exact targets in prompts and confirmations
    public static string FsNewFolderTitleIn(string path) => L("FsNewFolderTitleIn", ("path", path));
    public static string FsRenameTitleFor(string path) => L("FsRenameTitleFor", ("path", path));
    public static string FsConfirmDeleteIn(string folder, IReadOnlyList<string> names) => names.Count == 1
        ? L("FsConfirmDeleteIn.1", ("name", names[0]), ("folder", folder))
        : L("FsConfirmDeleteIn.2", ("namesCount", names.Count), ("folder", folder), ("names", string.Join(", ", names.Take(5))), ("ellipsis", (names.Count > 5 ? "…" : string.Empty)));
    public static string FsUploadFilesTitleTo(string path) => L("FsUploadFilesTitleTo", ("path", path));
    public static string FsUploadFolderDescriptionTo(string path) => L("FsUploadFolderDescriptionTo", ("path", path));
    public static string ConflictTitleUploadTo(string path) => L("ConflictTitleUploadTo", ("path", path));

    // Committed view and failures
    public static string FsUnavailableTitle(string? path) => L("FsUnavailableTitle", ("path", Where(path)));
    public static string FsUnavailable(string? path, string reason) => L("FsUnavailable", ("path", Where(path)), ("reason", reason));
    public static string FsLoadFailedKeeping(string? requested, string? shown, string reason) => L("FsLoadFailedKeeping", ("requested", Where(requested)), ("reason", reason), ("shown", Where(shown)));
    public static string FsNothingDisplayed => L("FsNothingDisplayed");
    public static string FsDoneIn(string message, string? path) => L("FsDoneIn", ("message", message), ("path", Where(path)));

    /// <summary>The operation that holds the File Station gate (one at a time).</summary>
    public static string FsOperationBusy(string? operation) => L("FsOperationBusy", ("operation", OperationName(operation)));

    private static string OperationName(string? operation) => operation switch
    {
        "create" => L("OperationName.create"),
        "rename" => L("OperationName.rename"),
        "delete" => L("OperationName.delete"),
        "copy" => L("OperationName.copy"),
        "move" => L("OperationName.move"),
        "upload" => L("OperationName.upload"),
        "download" => L("OperationName.download"),
        "open" => L("OperationName.open"),
        "save" => L("OperationName.save"),
        "archive" => L("OperationName.archive"),
        "favorite" => L("OperationName.favorite"),
        _ => L("OperationName.Other"),
    };

    public static string FsCommandStatus(FileCommandStatus status) => status switch
    {
        FileCommandStatus.NothingDisplayed => FsNothingDisplayed,
        FileCommandStatus.NotInFolder => FsNotAtRoot,
        FileCommandStatus.NothingSelected => FsNothingSelected,
        FileCommandStatus.OneItemNeeded => FsOneItemNeeded,
        FileCommandStatus.SameFolder => FsSameFolder,
        FileCommandStatus.IntoItself => FsIntoItself,
        _ => string.Empty,
    };
}
