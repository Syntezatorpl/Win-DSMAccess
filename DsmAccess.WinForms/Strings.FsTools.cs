using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Strings of the File Station tools: search, properties, favorites, archives, sharing links, background tasks.</summary>
internal static partial class Strings
{
    // Menus
    public static string FsMenuTools => L("FsMenuTools");
    public static string FsSearch => L("FsSearch");
    public static string FsProperties => L("FsProperties");
    public static string FsAddFavorite => L("FsAddFavorite");
    public static string FsRemoveFavorite => L("FsRemoveFavorite");
    public static string FsFavorites => L("FsFavorites");
    public static string FsCompress => L("FsCompress");
    public static string FsExtract => L("FsExtract");
    public static string FsShare => L("FsShare");
    public static string FsShareLinks => L("FsShareLinks");
    public static string FsBackgroundTasks => L("FsBackgroundTasks");

    // Common
    public static string ToolsClose => L("ToolsClose");
    public static string ToolsCloseName => Plain(ToolsClose);
    public static string ToolsRefresh => L("ToolsRefresh");
    public static string ToolsRefreshName => Plain(ToolsRefresh);
    public static string ToolsStatusLabel => L("ToolsStatusLabel");
    public static string ToolsStatusName => NameOf(ToolsStatusLabel);
    public static string ToolsNoFolder => L("ToolsNoFolder");

    // Search
    public static string SearchTitle(string folder) => L("SearchTitle", ("folder", folder));
    public static string SearchPatternLabel => L("SearchPatternLabel");
    public static string SearchPatternName => L("SearchPatternName");
    public static string SearchStart => L("SearchStart");
    public static string SearchStartName => Plain(SearchStart);
    public static string SearchStop => L("SearchStop");
    public static string SearchStopName => Plain(SearchStop);
    public static string SearchResultsLabel => L("SearchResultsLabel");
    public static string SearchResultsName => NameOf(SearchResultsLabel);
    public static string SearchResultsDescription => L("SearchResultsDescription");
    public static string ColLocation => L("ColLocation");
    public static string SearchGoTo => L("SearchGoTo");
    public static string SearchGoToName => Plain(SearchGoTo);
    public static string SearchDownload => L("SearchDownload");
    public static string SearchDownloadName => NameOf(SearchDownload);
    public static string SearchRunning => L("SearchRunning");
    public static string SearchDone(int count) => count == 0
        ? L("SearchDone.1")
        : L("SearchDone.2", ("count", count));
    public static string SearchStopped => L("SearchStopped");
    public static string SearchNeedPattern => L("SearchNeedPattern");

    // Properties
    public static string PropTitle(string name) => L("PropTitle", ("name", name));
    public static string PropDetailsLabel => L("PropDetailsLabel");
    public static string PropDetailsName => NameOf(PropDetailsLabel);
    public static string PropSizeLabel => L("PropSizeLabel");
    public static string PropSizeName => NameOf(PropSizeLabel);
    public static string PropMd5Label => L("PropMd5Label");
    public static string PropMd5Name => NameOf(PropMd5Label);
    public static string PropCalcSize => L("PropCalcSize");
    public static string PropCalcSizeName => Plain(PropCalcSize);
    public static string PropCalcMd5 => L("PropCalcMd5");
    public static string PropCalcMd5Name => Plain(PropCalcMd5);
    public static string PropCancelCalc => L("PropCancelCalc");
    public static string PropCancelCalcName => Plain(PropCancelCalc);
    public static string PropCalculating => L("PropCalculating");
    public static string PropCancelled => L("PropCancelled");
    public static string PropNotApplicable => L("PropNotApplicable");
    public static string PropSizeResult(DirectorySizeResult r) => L("PropSizeResult", ("totalSize", FormatSize(r.TotalSize)), ("totalBytes", r.TotalSize.ToString("N0", CultureInfo.CurrentCulture)), ("fileCount", r.FileCount), ("folderCount", r.FolderCount));
    public static string PropUnknown => L("PropUnknown");
    public static string PropKindFolder => L("PropKindFolder");
    public static string PropKindFile => L("PropKindFile");

    public static string PropDetails(FileStationDetails d)
    {
        string Date(DateTimeOffset? v) => v is { } x ? Formatters.DateWithZone(x) : PropUnknown;
        string Text(string? v) => string.IsNullOrEmpty(v) ? PropUnknown : v;

        string Kind(bool? isDirectory) => isDirectory is { } folder ? (folder ? PropKindFolder : PropKindFile) : PropUnknown;
        var permissions = d.PosixText is { } posix ? $"{posix} ({d.Posix})" : PropUnknown;
        var lines = new List<string>
        {
            L("PropDetails.1", ("name", d.Name)),
            L("PropDetails.2", ("path", d.Path)),
            L("PropDetails.3", ("kind", Kind(d.IsDirectory))),
        };
        if (d.IsDirectory != true)
        {
            var size = d.Size is { } s ? $"{FormatSize(s)} ({s.ToString("N0", CultureInfo.CurrentCulture)} B)" : PropUnknown;
            lines.Add(L("PropDetails.4", ("size", size)));
        }

        lines.Add(L("PropDetails.5", ("realPath", Text(d.RealPath))));
        lines.Add(L("PropDetails.6", ("owner", Text(d.Owner))));
        lines.Add(L("PropDetails.7", ("group", Text(d.Group))));
        lines.Add(L("PropDetails.8", ("permissions", permissions)));
        if (d.AclRead is not null || d.AclWrite is not null || d.AclExecute is not null || d.AclDelete is not null || d.AclAppend is not null)
        {
            string Flag(bool? v) => v is null ? PropUnknown : v.Value ? L("PropDetails.9") : L("PropDetails.10");
            lines.Add(L("PropDetails.11", ("aclRead", Flag(d.AclRead)), ("aclWrite", Flag(d.AclWrite)), ("aclExecute", Flag(d.AclExecute)), ("aclDelete", Flag(d.AclDelete)), ("aclAppend", Flag(d.AclAppend))));
        }

        lines.Add(L("PropDetails.12", ("modified", Date(d.Modified))));
        lines.Add(L("PropDetails.13", ("accessed", Date(d.Accessed))));
        lines.Add(L("PropDetails.14", ("changed", Date(d.Changed))));
        lines.Add(L("PropDetails.15", ("created", Date(d.Created))));
        return string.Join(Environment.NewLine, lines);
    }

    // Favorites
    public static string FavTitle => L("FavTitle");
    public static string FavListLabel => L("FavListLabel");
    public static string FavListName => NameOf(FavListLabel);
    public static string FavListDescription => L("FavListDescription");
    public static string ColPath => L("ColPath");
    public static string ColStatus => L("ColStatus");
    public static string FavAvailable => L("FavAvailable");
    public static string FavBroken => L("FavBroken");
    public static string FavGo => L("FavGo");
    public static string FavGoName => Plain(FavGo);
    public static string FavRemove => L("FavRemove");
    public static string FavRemoveName => Plain(FavRemove);
    public static string FavEmpty => L("FavEmpty");
    public static string FavCount(int count) => L("FavCount", ("count", count));
    public static string FavAdded(string name) => L("FavAdded", ("name", name));
    public static string FavRemoved(string name) => L("FavRemoved", ("name", name));

    // Archives
    public static string ZipTitle => L("ZipTitle");
    public static string ZipNameLabel => L("ZipNameLabel");
    public static string ZipNameName => NameOf(ZipNameLabel);
    public static string ExtractTitle(string name) => L("ExtractTitle", ("name", name));
    public static string ExtractGroup => L("ExtractGroup");
    public static string ExtractHere => L("ExtractHere");
    public static string ExtractHereName => Plain(ExtractHere);
    public static string ExtractOther => L("ExtractOther");
    public static string ExtractOtherName => NameOf(ExtractOther);
    public static string ExtractPathLabel => L("ExtractPathLabel");
    public static string ExtractPathName => NameOf(ExtractPathLabel);
    public static string ExtractSubfolder => L("ExtractSubfolder");
    public static string ExtractSubfolderName => Plain(ExtractSubfolder);
    public static string ExtractOverwrite => L("ExtractOverwrite");
    public static string ExtractOverwriteName => Plain(ExtractOverwrite);
    public static string ExtractStart => L("ExtractStart");
    public static string ExtractStartName => Plain(ExtractStart);
    public static string ExtractNeedPath => L("ExtractNeedPath");
    public static string ExtractOneArchive => L("ExtractOneArchive");

    // Sharing
    public static string ShareTitle(string name) => L("ShareTitle", ("name", name));
    public static string SharePasswordLabel => L("SharePasswordLabel");
    public static string SharePasswordName => NameOf(SharePasswordLabel);
    public static string ShareExpireCheck => L("ShareExpireCheck");
    public static string ShareExpireCheckName => Plain(ShareExpireCheck);
    public static string ShareExpireLabel => L("ShareExpireLabel");
    public static string ShareExpireName => NameOf(ShareExpireLabel);
    public static string ShareCreate => L("ShareCreate");
    public static string ShareCreateName => Plain(ShareCreate);
    public static string ShareUrlLabel => L("ShareUrlLabel");
    public static string ShareUrlName => NameOf(ShareUrlLabel);
    public static string ShareCopy => L("ShareCopy");
    public static string ShareCopyName => Plain(ShareCopy);
    public static string ShareCreated => L("ShareCreated");
    public static string ShareCopied => L("ShareCopied");
    public static string ShareCreating => L("ShareCreating");
    public static string ShareNeedOne => L("ShareNeedOne");
    public static string LinksTitle => L("LinksTitle");
    public static string LinksListLabel => L("LinksListLabel");
    public static string LinksListName => NameOf(LinksListLabel);
    public static string LinksListDescription => L("LinksListDescription");

    /// <summary>The expiry cell: no date at all means the link never expires; a date the program cannot read is shown as it came, so it is not mistaken for none.</summary>
    public static string LinkExpiry(string? reported)
    {
        if (string.IsNullOrWhiteSpace(reported))
        {
            return L("LinkExpiry.1");
        }

        return DateTime.TryParse(reported, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            ? (date.TimeOfDay == TimeSpan.Zero ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : date.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture))
            : L("LinkExpiry.2", ("reported", reported));
    }
    public static string ColExpires => L("ColExpires");
    public static string ColPassword => L("ColPassword");
    public static string LinksDeleteConfirm(int count) => count == 1
        ? L("LinksDeleteConfirm.1")
        : L("LinksDeleteConfirm.2", ("count", count));
    public static string LinksDeleted(int count) => L("LinksDeleted", ("count", count));
    public static string LinksCount(int count) => L("LinksCount", ("count", count));
    public static string Yes => L("Yes");
    public static string No => L("No");
    public static string None => L("None");

    // Background tasks
    public static string TasksTitle => L("TasksTitle");
    public static string TasksListLabel => L("TasksListLabel");
    public static string TasksListName => NameOf(TasksListLabel);
    public static string ColKind => L("ColKind");
    public static string ColState => L("ColState");
    public static string ColProgress => L("ColProgress");
    public static string ColItems => L("ColItems");
    public static string ColStarted => L("ColStarted");
    public static string TaskKind(string kind) => kind switch
    {
        "CopyMove" => L("TaskKind.CopyMove"),
        "Delete" => L("TaskKind.Delete"),
        "Extract" => L("TaskKind.Extract"),
        "Compress" => L("TaskKind.Compress"),
        "DirSize" => L("TaskKind.DirSize"),
        "MD5" => L("TaskKind.MD5"),
        _ => kind,
    };
    public static string TaskRunning => L("TaskRunning");
    public static string TaskFinished => L("TaskFinished");
    public static string TaskStop => L("TaskStop");
    public static string TaskStopName => Plain(TaskStop);
    public static string TaskClear => L("TaskClear");
    public static string TaskClearName => Plain(TaskClear);
    public static string TaskPause => L("TaskPause");
    public static string TaskPauseName => Plain(TaskPause);
    public static string TaskResume => L("TaskResume");
    public static string TaskResumeName => Plain(TaskResume);
    public static string TaskStopConfirm(int count) => count == 1
        ? L("TaskStopConfirm.1")
        : L("TaskStopConfirm.2", ("count", count));
    public static string TaskStopped(int count) => L("TaskStopped", ("count", count));
    public static string TaskNoneSelected => L("TaskNoneSelected");
    public static string TasksSummary(int running, int total) => L("TasksSummary", ("total", total), ("running", running));
    public static string TasksPaused => L("TasksPaused");
    public static string TasksAutoStopped => L("TasksAutoStopped");
    public static string TasksAllDone => L("TasksAllDone");
}
