using System.Collections.Specialized;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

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

/// <summary>
/// What a paste in the program found on the Windows clipboard: the files, whether they were cut (a paste moves them) and the clipboard's
/// sequence number when it was read, so the clipboard is emptied after the move only if nothing else was put there meanwhile.
/// </summary>
internal sealed record WindowsClipboardFiles(FileClipboardState State, IReadOnlyList<string> Paths, bool Cut, uint Sequence);

/// <summary>Reads the file drop list of the Windows clipboard for Paste (Ctrl+V) and tells the cases apart.</summary>
internal static class WindowsFileClipboard
{
    private const int DropEffectCopy = 1;
    private const int DropEffectMove = 2;

    /// <summary>The files copied or cut in Windows (for example in File Explorer), with how they were put there.</summary>
    public static WindowsClipboardFiles ReadForPaste()
    {
        var sequence = GetClipboardSequenceNumber();
        var (state, paths) = Read();
        return new WindowsClipboardFiles(state, paths, state == FileClipboardState.Files && IsCut(ReadPreferredEffect()), sequence);
    }

    /// <summary>
    /// A cut in File Explorer offers only the move effect (Preferred DropEffect = DROPEFFECT_MOVE); a copy offers copy (with link). A missing
    /// value is a copy: the files are never deleted on a guess.
    /// </summary>
    internal static bool IsCut(uint? preferredEffect) =>
        preferredEffect is { } effect && (effect & (DropEffectCopy | DropEffectMove)) == DropEffectMove;

    /// <summary>
    /// After a cut was pasted, the clipboard no longer offers files that were moved (as after a cut and paste in File Explorer). Left alone
    /// when its content changed since it was read, or when another program holds it.
    /// </summary>
    public static void ClearCutIfUnchanged(uint sequence)
    {
        if (GetClipboardSequenceNumber() != sequence)
        {
            return;
        }

        try
        {
            Clipboard.Clear();
        }
        catch (ExternalException)
        {
            // Held by another program: the files stay listed there; a later paste finds them gone and reports it.
        }
    }

    private static uint? ReadPreferredEffect()
    {
        if (OleGetClipboard(out var data) != 0 || data is null)
        {
            return null;
        }

        try
        {
            var format = new FORMATETC
            {
                cfFormat = ShellFormats.PreferredDropEffect,
                dwAspect = DVASPECT.DVASPECT_CONTENT,
                lindex = -1,
                ptd = IntPtr.Zero,
                tymed = TYMED.TYMED_HGLOBAL,
            };
            if (data.QueryGetData(ref format) != 0)
            {
                return null;
            }

            data.GetData(ref format, out var medium);
            try
            {
                return medium.tymed == TYMED.TYMED_HGLOBAL ? GlobalMemory.ReadDword(medium.unionmember) : null;
            }
            finally
            {
                ReleaseStgMedium(ref medium);
            }
        }
        catch (COMException)
        {
            return null; // not offered, or the clipboard changed meanwhile: treated as a copy
        }
        finally
        {
            Marshal.ReleaseComObject(data);
        }
    }

    [DllImport("user32.dll")]
    private static extern uint GetClipboardSequenceNumber();

    [DllImport("ole32.dll")]
    private static extern int OleGetClipboard(out System.Runtime.InteropServices.ComTypes.IDataObject? data);

    [DllImport("ole32.dll")]
    private static extern void ReleaseStgMedium(ref STGMEDIUM medium);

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
