using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>
/// Shows the result of a multi-step administration write: one line per request with its state (applied, refused with the reason, not
/// sent, unknown, session ended) and the objects held back because they changed on the NAS. Never shown after the session ended (the sign-in
/// form explains that once) or for a closed owner.
/// </summary>
internal static class AdminWriteUi
{
    public static IReadOnlyList<string> Lines(AdminWriteResult result)
    {
        var lines = result.Steps.Select(Strings.AdmStepLine).ToList();
        if (result.Conflicts.Count > 0)
        {
            lines.Add(Strings.AdmConflictLine(result.Conflicts));
        }

        return lines;
    }

    /// <summary>
    /// Shows <paramref name="message"/> and the step lines. With <paramref name="retryText"/> the dialog offers that action besides "Zamknij";
    /// Enter and Esc close (a retry sends requests, so it is never the default). Returns true when the user chose the retry.
    /// </summary>
    public static bool ShowResult(IWin32Window? owner, string title, string message, AdminWriteResult result, string? retryText = null)
    {
        if (SessionUi.Ended || owner is null || owner is Control { IsDisposed: true } or Control { Disposing: true })
        {
            return false;
        }

        var lines = Lines(result);
        // The result of an administration write is kept in the session's history (a partial or unknown one as a warning).
        SessionWindows.NoticesOf(owner)?.Record(result.IsComplete ? NoticeKind.Result : NoticeKind.Warning,
            lines.Count == 0 ? message : message + " " + string.Join(" ", lines), title);
        if (retryText is null)
        {
            var text = lines.Count == 0 ? message : message + Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, lines);
            MessageBox.Show(owner, text, title, MessageBoxButtons.OK, result.IsComplete ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            return false;
        }

        return ConfirmDialog.Ask(owner, title, message, [retryText], destructive: true, cancelText: Strings.AdmResultClose,
            listLabel: Strings.AdmResultListLabel, listName: Strings.AdmResultListName, listItems: lines) == 0;
    }
}
