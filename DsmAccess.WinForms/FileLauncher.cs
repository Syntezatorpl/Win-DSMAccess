using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace DsmAccess.WinForms;

/// <summary>
/// Opens a local file in the program Windows associates with its type, as a double click in File Explorer does. A type with no program gets
/// the "Open with" dialog of Windows instead of an error.
/// </summary>
internal static class FileLauncher
{
    private const int ErrorNoAssociation = 1155;
    private const int ErrorCancelled = 1223;

    /// <summary>Null when Windows started a program, or the user closed a dialog of Windows on the way; otherwise why the file was not opened.</summary>
    public static Exception? Open(string path)
    {
        try
        {
            Start(path, null);
            return null;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorNoAssociation)
        {
            try
            {
                Start(path, "openas");
                return null;
            }
            catch (Win32Exception inner) when (inner.NativeErrorCode == ErrorCancelled)
            {
                return null;
            }
            catch (Exception inner) when (inner is Win32Exception or InvalidOperationException)
            {
                return inner;
            }
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return null; // for example the user answered No to the elevation prompt
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return ex;
        }
    }

    private static void Start(string path, string? verb)
    {
        // A document handed to a program that is already running may start no process at all: Process.Start then returns null.
        using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true, Verb = verb ?? string.Empty });
    }

    /// <summary>
    /// True when Windows counts the file's type as one that can run code (programs, scripts, shortcuts, installers and similar types that Windows
    /// lists as dangerous): opening such a file asks first. A type Windows cannot judge is treated as dangerous.
    /// </summary>
    public static bool MayRunCode(string fileName)
    {
        var extension = Path.GetExtension(fileName);
        if (extension.Length < 2)
        {
            return false; // no type: Windows offers "Open with", it runs nothing by itself
        }

        try
        {
            return AssocIsDangerous(extension);
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return true;
        }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssocIsDangerous(string association);
}
