using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>
/// The two halves of choosing where a downloaded file goes: the name PROPOSED in a save dialog (made safe for Windows, because
/// the user sees it and decides), and the path the user CHOSE (never adjusted; refused with the reason when Windows would change it).
/// </summary>
internal static class SaveTargets
{
    /// <summary>A file name for <see cref="SaveFileDialog.FileName"/> made from a name given by the NAS, a camera or the program.</summary>
    public static string Suggest(string? name, string? fallback = null) =>
        WindowsFileNames.Suggest(name, fallback ?? Strings.DownloadDefaultName);

    /// <summary>
    /// True when the path returned by the dialog can be used exactly as it is. Otherwise an error dialog names the problem and nothing
    /// is started, so the file never lands under a name other than the one that was confirmed.
    /// </summary>
    public static bool Accept(IWin32Window? owner, string path)
    {
        var check = DestinationPath.Check(path);
        if (check.IsValid)
        {
            return true;
        }

        DialogUi.ShowError(owner, Strings.SaveRefusedTitle, Strings.DestinationProblemText(check.Problem!.Value, check.Component));
        return false;
    }
}
