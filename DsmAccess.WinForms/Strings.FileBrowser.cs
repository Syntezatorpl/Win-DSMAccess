using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>File Station strings for the committed view and frozen targets.</summary>
internal static partial class Strings
{
    private static string Where(string? path) => path ?? FsRootPath;

    // Exact targets in prompts and confirmations
    public static string FsNewFolderTitleIn(string path) => T($"Nowy folder w {path}", $"New folder in {path}");
    public static string FsRenameTitleFor(string path) => T($"Zmiana nazwy: {path}", $"Rename: {path}");
    public static string FsConfirmDeleteIn(string folder, IReadOnlyList<string> names) => names.Count == 1
        ? T($"Trwale usunąć „{names[0]}” z folderu {folder}?", $"Permanently delete \"{names[0]}\" from {folder}?")
        : T($"Trwale usunąć zaznaczone elementy ({names.Count}) z folderu {folder}: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? "…" : string.Empty)}?",
            $"Permanently delete the selected items ({names.Count}) from {folder}: {string.Join(", ", names.Take(5))}{(names.Count > 5 ? "…" : string.Empty)}?");
    public static string FsUploadFilesTitleTo(string path) => T($"Wybierz pliki do wysłania do {path}", $"Choose files to upload to {path}");
    public static string FsUploadFolderDescriptionTo(string path) => T($"Wybierz folder do wysłania do {path} na NAS-ie.", $"Choose a folder to upload to {path} on the NAS.");
    public static string ConflictTitleUploadTo(string path) => T($"Elementy już istnieją w {path}", $"Items already exist in {path}");

    // Committed view and failures
    public static string FsUnavailableTitle(string? path) => T($"Pliki – {Where(path)} (niedostępny)", $"Files – {Where(path)} (unavailable)");
    public static string FsUnavailable(string? path, string reason) => T(
        $"Folder {Where(path)} jest niedostępny. {reason}",
        $"The folder {Where(path)} is unavailable. {reason}");
    public static string FsLoadFailedKeeping(string? requested, string? shown, string reason) => T(
        $"Nie udało się wczytać {Where(requested)}. {reason} Nadal wyświetlany jest {Where(shown)}.",
        $"Could not load {Where(requested)}. {reason} Still showing {Where(shown)}.");
    public static string FsNothingDisplayed => T("Najpierw musi się wczytać folder.", "A folder must be loaded first.");
    public static string FsDoneIn(string message, string? path) => T($"{message} (w {Where(path)})", $"{message} (in {Where(path)})");

    /// <summary>The operation that holds the File Station gate (one at a time).</summary>
    public static string FsOperationBusy(string? operation) => T(
        $"Trwa inna operacja: {OperationName(operation)}.",
        $"Another operation is running: {OperationName(operation)}.");

    private static string OperationName(string? operation) => operation switch
    {
        "create" => T("tworzenie folderu", "creating a folder"),
        "rename" => T("zmiana nazwy", "renaming"),
        "delete" => T("usuwanie", "deleting"),
        "copy" => T("kopiowanie", "copying"),
        "move" => T("przenoszenie", "moving"),
        "upload" => T("wysyłanie", "uploading"),
        "download" => T("pobieranie", "downloading"),
        "open" => T("otwieranie pliku", "opening a file"),
        "save" => T("zapisywanie zmian na NAS-ie", "saving changes to the NAS"),
        "archive" => T("zadanie archiwum", "archive task"),
        "favorite" => T("ulubione", "favorites"),
        _ => T("operacja na plikach", "file operation"),
    };

    public static string FsCommandStatus(FileCommandStatus status) => status switch
    {
        FileCommandStatus.NothingDisplayed => FsNothingDisplayed,
        FileCommandStatus.NotInFolder => FsNotAtRoot,
        FileCommandStatus.NothingSelected => FsNothingSelected,
        FileCommandStatus.OneItemNeeded => FsOneItemNeeded,
        _ => string.Empty,
    };
}
