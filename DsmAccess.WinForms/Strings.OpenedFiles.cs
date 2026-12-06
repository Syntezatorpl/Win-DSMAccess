using System.Globalization;
using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>Texts of opening NAS files in the programs of this computer, of saving their changes and of the window of opened files.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- File Station commands

    public static string FsOpenedFiles => L("FsOpenedFiles");
    public static string FsOpenOneItem => L("FsOpenOneItem");
    public static string FsOpenChecking(string name) => L("FsOpenChecking", ("name", name));
    public static string FsOpenDownloading(string name) => L("FsOpenDownloading", ("name", name));
    public static string FsOpenFailed(string name, string reason) => L("FsOpenFailed", ("name", name), ("reason", reason));
    public static string FsOpened(string name) => L("FsOpened", ("name", name));
    public static string FsOpenedReadOnly(string name) => L("FsOpenedReadOnly", ("name", name));
    public static string FsOpenedAgain(string name) => L("FsOpenedAgain", ("name", name));
    public static string FsLaunchFailed(string name, string reason, string copy) => L("FsLaunchFailed", ("name", name), ("reason", reason), ("copy", copy));
    public static string FsOpenRunsCodeTitle => L("FsOpenRunsCodeTitle");
    public static string FsOpenRunsCode(string name) => L("FsOpenRunsCode", ("name", name));

    // ---------------------------------------------------------------- reasons

    public static string OpenedNasFileChanged => L("OpenedNasFileChanged");
    public static string OpenedCopyChanging => L("OpenedCopyChanging");

    // ---------------------------------------------------------------- window

    public static string OpenedTitle => L("OpenedTitle");
    public static string OpenedListLabel => L("OpenedListLabel");
    public static string OpenedListName => NameOf(OpenedListLabel);
    public static string OpenedListDescription => L("OpenedListDescription");
    public static string OpenedColFile => L("OpenedColFile");
    public static string OpenedColNasPath => L("OpenedColNasPath");
    public static string OpenedColCopy => L("OpenedColCopy");
    public static string OpenedDetailsLabel => L("OpenedDetailsLabel");
    public static string OpenedDetailsName => NameOf(OpenedDetailsLabel);
    public static string OpenedSave => L("OpenedSave");
    public static string OpenedSaveName => Plain(OpenedSave);
    public static string OpenedOpenAgain => L("OpenedOpenAgain");
    public static string OpenedOpenAgainName => Plain(OpenedOpenAgain);
    public static string OpenedRemove => L("OpenedRemove");
    public static string OpenedRemoveName => Plain(OpenedRemove);
    public static string OpenedEmpty => L("OpenedEmpty");
    public static string OpenedNothingSelected => L("OpenedNothingSelected");

    /// <summary>The state of a copy in a few words, for the first column (read on the arrows) and the details.</summary>
    public static string OpenedState(OpenedFile file) => file.State switch
    {
        OpenedFileState.Unchanged when file.SavedAt is { } saved => L("OpenedState.Saved", ("time", ClockTime(saved))),
        OpenedFileState.Unchanged => L("OpenedState.Unchanged"),
        OpenedFileState.Changed => L("OpenedState.Changed"),
        OpenedFileState.Saving => L("OpenedState.Saving"),
        OpenedFileState.Conflict => L("OpenedState.Conflict"),
        OpenedFileState.Failed => L("OpenedState.Failed"),
        OpenedFileState.Uncertain => L("OpenedState.Uncertain"),
        _ => L("OpenedState.Missing"),
    };

    /// <summary>The first column: name and state ("raport.docx: bez zmian").</summary>
    public static string OpenedRow(OpenedFile file) =>
        file.Name + ": " + OpenedState(file) + (file.ReadOnlyOnNas ? L("OpenedRow.ReadOnly") : string.Empty);

    /// <summary>Everything known about a copy and what the user can do with it.</summary>
    public static string OpenedDetails(OpenedFile file)
    {
        var lines = new List<string>
        {
            L("OpenedDetails.NasPath", ("path", file.NasPath)),
            L("OpenedDetails.Copy", ("path", file.LocalPath)),
            L("OpenedDetails.Opened", ("time", file.OpenedAt.ToLocalTime().ToString("G", CultureInfo.CurrentCulture))),
            L("OpenedDetails.State", ("state", OpenedState(file))),
        };
        if (file.ReadOnlyOnNas)
        {
            lines.Add(L("OpenedDetails.ReadOnly"));
        }

        if (file.LastSave is { } save)
        {
            lines.Add(L("OpenedDetails.LastSave", ("outcome", OpOutcome(save))));
        }

        if (file.LocalError is { } error)
        {
            lines.Add(L("OpenedDetails.CopyError", ("error", FileStationForm.ErrorText(error))));
        }

        var advice = file.State switch
        {
            OpenedFileState.Conflict => L("OpenedDetails.Conflict"),
            OpenedFileState.Uncertain => L("OpenedDetails.Uncertain"),
            OpenedFileState.Failed => L("OpenedDetails.Failed"),
            OpenedFileState.Missing => L("OpenedDetails.Missing"),
            _ => null,
        };
        if (advice is not null)
        {
            lines.Add(advice);
        }

        return string.Join(Environment.NewLine, lines);
    }

    public static string OpenedReplaceTitle => L("OpenedReplaceTitle");
    public static string OpenedReplaceAction => L("OpenedReplaceAction");
    public static string OpenedReplaceQuestion(OpenedFile file) => file.State == OpenedFileState.Uncertain
        ? L("OpenedReplaceQuestion.Uncertain", ("path", file.NasPath))
        : L("OpenedReplaceQuestion.Changed", ("path", file.NasPath));

    public static string OpenedRemoveTitle => L("OpenedRemoveTitle");
    public static string OpenedRemoveAction => L("OpenedRemoveAction");
    public static string OpenedRemoveQuestion(OpenedFile file) => L("OpenedRemoveQuestion", ("name", file.Name), ("copy", file.LocalPath));
    public static string OpenedRemoved(string name) => L("OpenedRemoved", ("name", name));
    public static string OpenedRemovedKept(string name, string copy) => L("OpenedRemovedKept", ("name", name), ("copy", copy));
    public static string OpenedRemoveBusy => L("OpenedRemoveBusy");
    public static string OpenedNothingToSave(string name) => L("OpenedNothingToSave", ("name", name));
    public static string OpenedSaveNotNow => L("OpenedSaveNotNow");
    public static string OpenedCopyUnreadable(string name, string reason) => L("OpenedCopyUnreadable", ("name", name), ("reason", reason));
    public static string OpenedEarlierUncertain => L("OpenedEarlierUncertain");

    // ---------------------------------------------------------------- end of the session

    public static string OpenedExitTitle => L("OpenedExitTitle");
    public static string OpenedExitQuestion(IReadOnlyList<OpenedFile> files, string root) => L("OpenedExitQuestion", ("names", OpenedNames(files)), ("root", root));
    public static string OpenedKeptNotice(IReadOnlyList<OpenedFile> files, string root) => L("OpenedKeptNotice", ("names", OpenedNames(files)), ("root", root));

    private static string OpenedNames(IReadOnlyList<OpenedFile> files)
    {
        const int Listed = 5;
        var names = string.Join(", ", files.Take(Listed).Select(f => f.Name));
        return files.Count > Listed ? names + L("OpenedNames.More", ("more", files.Count - Listed)) : names;
    }

    private static string ClockTime(DateTimeOffset at) => at.ToLocalTime().ToString("T", CultureInfo.CurrentCulture);
}
