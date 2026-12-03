using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// A disposable folder tree under %TEMP% for upload tests. Links are created without administrator rights: junctions with
/// <c>mklink /J</c>, and "linked files" as files carrying a third-party reparse tag (measured 2026-11-21: symbolic links need a privilege
/// this account does not have; a reparse-tagged file is a reparse point that a normal open cannot read, like a link without its
/// target). Disposing removes the tree; junctions are removed as links, never followed.
/// </summary>
public sealed class LinkFixture : IDisposable
{
    private readonly List<string> _denied = [];

    public LinkFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "dsmaccess-links-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Root);
    }

    public string Root { get; }

    public string Dir(params string[] parts)
    {
        var path = Path.Combine([Root, .. parts]);
        Directory.CreateDirectory(path);
        return path;
    }

    public string File(string content, params string[] parts)
    {
        var path = Path.Combine([Root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        System.IO.File.WriteAllText(path, content);
        return path;
    }

    /// <summary>A directory junction at <paramref name="link"/> pointing to <paramref name="target"/>.</summary>
    public static void Junction(string link, string target)
    {
        using var process = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{target}\"")
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        })!;
        process.WaitForExit();
        Assert.True(process.ExitCode == 0 && Directory.Exists(link), "mklink /J failed: " + process.StandardError.ReadToEnd());
    }

    /// <summary>Turns an existing file into a reparse point with a third-party tag (no privilege needed).</summary>
    public static void MarkAsReparsePoint(string file)
    {
        using var handle = CreateFileW(file, 0x80000000 | 0x40000000, 0, IntPtr.Zero, 3, 0x00200000 | 0x02000000, IntPtr.Zero);
        Assert.False(handle.IsInvalid, "open for reparse failed: " + Marshal.GetLastWin32Error());
        byte[] data = [1, 2, 3, 4];
        var buffer = new byte[24 + data.Length];
        BitConverter.GetBytes(0x00001234u).CopyTo(buffer, 0); // a non-Microsoft tag
        BitConverter.GetBytes((ushort)data.Length).CopyTo(buffer, 4);
        Guid.NewGuid().ToByteArray().CopyTo(buffer, 8);
        data.CopyTo(buffer, 24);
        Assert.True(DeviceIoControl(handle, 0x000900A4, buffer, buffer.Length, IntPtr.Zero, 0, out _, IntPtr.Zero),
            "FSCTL_SET_REPARSE_POINT failed: " + Marshal.GetLastWin32Error());
        Assert.True((System.IO.File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0);
    }

    /// <summary>Denies the current user the listing of <paramref name="directory"/> (restored on dispose).</summary>
    public void DenyListing(string directory)
    {
        var info = new DirectoryInfo(directory);
        var security = info.GetAccessControl();
        security.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
        info.SetAccessControl(security);
        _denied.Add(directory);
    }

    public void Dispose()
    {
        foreach (var directory in _denied)
        {
            var info = new DirectoryInfo(directory);
            if (!info.Exists)
            {
                continue;
            }

            var security = info.GetAccessControl();
            security.RemoveAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny));
            info.SetAccessControl(security);
        }

        // A recursive delete that meets a junction removes the link but can report "access denied" on the way (measured on .NET 10);
        // a second pass finds nothing left to follow. The folder is in %TEMP% and holds only test data.
        for (var attempt = 0; attempt < 3 && Directory.Exists(Root); attempt++)
        {
            try
            {
                Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(50);
            }
        }
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(SafeFileHandle handle, uint code, byte[] input, int inputSize, IntPtr output, int outputSize, out int returned, IntPtr overlapped);
}
