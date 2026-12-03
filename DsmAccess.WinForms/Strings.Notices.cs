using System.Globalization;

namespace DsmAccess.WinForms;

/// <summary>Announcement categories, the session's event history, pause names by effect, the progress window's stop command.</summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- categories and the event history
    public static string NoticeKindWord(NoticeKind kind) => kind switch
    {
        NoticeKind.Progress => T("postęp", "progress"),
        NoticeKind.Result => T("wynik", "result"),
        NoticeKind.BackgroundCompletion => T("zakończone w tle", "completed in the background"),
        NoticeKind.Warning => T("ostrzeżenie", "warning"),
        _ => T("błąd", "failure"),
    };

    /// <summary>One line of the history box: time, category, where it happened, what happened.</summary>
    public static string NoticeLine(Notice notice)
    {
        var time = notice.At.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        // A text that already starts with its source ("Usuwanie /docs/a.txt: …" from "Usuwanie") does not get the source in front again.
        var where = string.IsNullOrWhiteSpace(notice.Source) || notice.Text.StartsWith(notice.Source, StringComparison.Ordinal) ? string.Empty : " – " + notice.Source;
        return $"{time}, {NoticeKindWord(notice.Kind)}{where}: {notice.Text}";
    }

    public static string HistoryLabel => T("&Historia zdarzeń sesji:", "Session &events:");
    public static string HistoryName => NameOf(HistoryLabel);
    public static string HistoryDescription => T("Najstarsze na górze; nowe wpisy są dopisywane na końcu.", "Oldest first; new entries are added at the end.");
    public static string HistoryEmpty => T("Brak zdarzeń w tej sesji.", "No events in this session yet.");
    public static string HistoryTrimmed(int removed) => T($"[Usunięto najstarsze wpisy: {removed}.]", $"[Oldest entries removed: {removed}.]");

    /// <summary>The hub's session box line: how many history entries the user has not seen in the operation list yet.</summary>
    public static string HubHistoryLine(int unseen) => unseen == 0
        ? T("Historia zdarzeń: brak nowych wpisów (Ctrl+Shift+T).", "Session events: nothing new (Ctrl+Shift+T).")
        : T($"Historia zdarzeń: nowe wpisy: {unseen} (Ctrl+Shift+T).", $"Session events: new entries: {unseen} (Ctrl+Shift+T).");

    /// <summary>The caption of File Station's status box (no access key: the window's letters are taken; Tab reaches the box after the list).</summary>
    public static string FsStatusCaption => T("Stan listy:", "List status:");

    public static string OpsMessageLabel => T("&Komunikat:", "&Message:");
    public static string OpsMessageName => NameOf(OpsMessageLabel);

    // ---------------------------------------------------------------- pause names by effect

    /// <summary>A presentation pause: only the text of this window stops changing; the work and its following go on.</summary>
    public static string ViewPause => T("Wstrzymaj odświ&eżanie widoku", "Pause &view refresh");
    public static string ViewPauseName => Plain(ViewPause);
    public static string ViewResume => T("Wznów odświ&eżanie widoku", "Resume &view refresh");
    public static string ViewResumeName => Plain(ViewResume);
    public static string ViewPauseDescription => T("Zatrzymuje tylko zmiany tekstu w oknie; operacja trwa.", "Stops only the window text from changing; the operation goes on.");
    public static string ViewPaused => T("Odświeżanie widoku wstrzymane; operacja trwa.", "View refresh paused; the operation goes on.");

    /// <summary>A data pause in a window that refreshes on F5 (module windows, resource monitor, container tabs): what the button does.</summary>
    public static string DataPauseEffect => T("Niczego nie zatrzymuje na NAS-ie; F5 odświeża ręcznie.", "Stops nothing on the NAS; F5 refreshes by hand.");

    /// <summary>A data pause in a window without F5 (background tasks, container details): the Refresh button refreshes instead.</summary>
    public static string DataPauseEffectButton => T("Niczego nie zatrzymuje na NAS-ie; Odśwież wczytuje dane ręcznie.", "Stops nothing on the NAS; Refresh loads the data by hand.");

    // ---------------------------------------------------------------- progress window of package and image operations

    /// <summary>
    /// The stop command of <see cref="LiveOperationForm"/>: it ends a file upload from this computer or the following in this program; an operation the NAS
    /// already accepted may go on (it is not a transfer cancellation).
    /// </summary>
    public static string LiveStop => T("Zatrzymaj w &programie", "Stop in this &program");
    public static string LiveStopName => Plain(LiveStop);
    public static string LiveStopDescription => T("Operacja przyjęta już przez NAS może trwać dalej.", "An operation the NAS already accepted may go on.");
    public static string LiveStopping => T("Zatrzymywanie w programie…", "Stopping in this program…");

    // ---------------------------------------------------------------- terminal: explicit follow rule
    public static string CtTermHistoryDescription => T(
        "Kursor na końcu śledzi nowe wiersze; w innym miejscu nic się nie przesuwa.",
        "With the cursor at the end, new lines are followed; elsewhere nothing moves.");
}
