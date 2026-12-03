using System.Collections.Specialized;
using System.Runtime.InteropServices;

namespace DsmAccess.WinForms;

/// <summary>What reading the files copied in Windows (for example with Copy in File Explorer) found.</summary>
internal enum FileClipboardState
{
    /// <summary>The clipboard gave at least one path.</summary>
    Files,

    /// <summary>The clipboard holds no files or folders.</summary>
    Empty,

    /// <summary>Another program holds the clipboard open; WinForms reported it as an <see cref="ExternalException"/> (CLIPBRD_E_CANT_OPEN).</summary>
    Busy,

    /// <summary>
    /// The clipboard lists files but gave none. Measured on .NET 10.0.15: after a successful read, OLE
    /// answers later reads of the same clipboard content from what it remembered for this process; while another program holds the clipboard,
    /// <c>ContainsFileDropList</c> is then true and <c>GetFileDropList</c> silently returns an empty list, without an exception.
    /// </summary>
    Unreadable,
}

/// <summary>Reads the file drop list of the Windows clipboard for "Paste files from Windows" and tells the cases apart.</summary>
internal static class WindowsFileClipboard
{
    public static (FileClipboardState State, IReadOnlyList<string> Paths) Read() =>
        Read(Clipboard.ContainsFileDropList, Clipboard.GetFileDropList);

    internal static (FileClipboardState State, IReadOnlyList<string> Paths) Read(Func<bool> contains, Func<StringCollection?> get)
    {
        ArgumentNullException.ThrowIfNull(contains);
        ArgumentNullException.ThrowIfNull(get);
        try
        {
            if (!contains())
            {
                return (FileClipboardState.Empty, []);
            }

            var paths = (get() ?? []).Cast<string?>().Where(p => !string.IsNullOrEmpty(p)).Select(p => p!).ToList();
            return paths.Count == 0 ? (FileClipboardState.Unreadable, []) : (FileClipboardState.Files, paths);
        }
        catch (ExternalException)
        {
            // Nothing was read, so nothing is sent.
            return (FileClipboardState.Busy, []);
        }
    }
}
