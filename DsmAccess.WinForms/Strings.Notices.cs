using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>Announcement categories, the session's event history, pause names by effect, the progress window's stop command.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- categories and the event history
    public static string NoticeKindWord(NoticeKind kind) => kind switch
    {
        NoticeKind.Progress => L("NoticeKindWord.Progress"),
        NoticeKind.Result => L("NoticeKindWord.Result"),
        NoticeKind.BackgroundCompletion => L("NoticeKindWord.BackgroundCompletion"),
        NoticeKind.Warning => L("NoticeKindWord.Warning"),
        _ => L("NoticeKindWord.Other"),
    };

    /// <summary>One line of the history box: time, category, where it happened, what happened.</summary>
    public static string NoticeLine(Notice notice)
    {
        var time = notice.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        // A text that already starts with its source ("Usuwanie /docs/a.txt: …" from "Usuwanie") does not get the source in front again.
        var where = string.IsNullOrWhiteSpace(notice.Source) || notice.Text.StartsWith(notice.Source, StringComparison.Ordinal) ? string.Empty : " – " + notice.Source;
        return $"{time}, {NoticeKindWord(notice.Kind)}{where}: {notice.Text}";
    }

    public static string HistoryLabel => L("HistoryLabel");
    public static string HistoryName => NameOf(HistoryLabel);
    public static string HistoryDescription => L("HistoryDescription");
    public static string HistoryEmpty => L("HistoryEmpty");
    public static string HistoryTrimmed(int removed) => L("HistoryTrimmed", ("removed", removed));

    /// <summary>The hub's session box line: how many history entries the user has not seen in the operation list yet.</summary>
    public static string HubHistoryLine(int unseen) => unseen == 0
        ? L("HubHistoryLine.1")
        : L("HubHistoryLine.2", ("unseen", unseen));

    /// <summary>The caption of File Station's status box (no access key: the window's letters are taken; Tab reaches the box after the list).</summary>
    public static string FsStatusCaption => L("FsStatusCaption");

    public static string OpsMessageLabel => L("OpsMessageLabel");
    public static string OpsMessageName => NameOf(OpsMessageLabel);

    // ---------------------------------------------------------------- pause names by effect

    /// <summary>A presentation pause: only the text of this window stops changing; the work and its following go on.</summary>
    public static string ViewPause => L("ViewPause");
    public static string ViewPauseName => Plain(ViewPause);
    public static string ViewResume => L("ViewResume");
    public static string ViewResumeName => Plain(ViewResume);
    public static string ViewPauseDescription => L("ViewPauseDescription");
    public static string ViewPaused => L("ViewPaused");

    /// <summary>A data pause in a window that refreshes on F5 (module windows, resource monitor, container tabs): what the button does.</summary>
    public static string DataPauseEffect => L("DataPauseEffect");

    /// <summary>A data pause in a window without F5 (background tasks, container details): the Refresh button refreshes instead.</summary>
    public static string DataPauseEffectButton => L("DataPauseEffectButton");

    // ---------------------------------------------------------------- progress window of package and image operations

    /// <summary>
    /// The stop command of <see cref="LiveOperationForm"/>: it ends a file upload from this computer or the following in this program; an operation the NAS
    /// already accepted may go on (it is not a transfer cancellation).
    /// </summary>
    public static string LiveStop => L("LiveStop");
    public static string LiveStopName => Plain(LiveStop);
    public static string LiveStopDescription => L("LiveStopDescription");
    public static string LiveStopping => L("LiveStopping");

    // ---------------------------------------------------------------- terminal: explicit follow rule
    public static string CtTermHistoryDescription => L("CtTermHistoryDescription");
}
