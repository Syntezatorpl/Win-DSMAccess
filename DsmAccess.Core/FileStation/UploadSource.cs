using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DsmAccess.Core.FileStation;

/// <summary>Why a local item is not uploaded. Every reason is reported; nothing is left out silently.</summary>
public enum UploadSkipReason
{
    /// <summary>A symbolic link, junction or other reparse point: never followed, at any depth, selected roots included.</summary>
    Link,

    /// <summary>The selected path does not exist.</summary>
    Missing,

    /// <summary>The item existed when it was listed and is gone when it is read or sent.</summary>
    Disappeared,

    AccessDenied,

    /// <summary>Another error of the file system.</summary>
    Unreadable,


    /// <summary>Another program has the file open for writing: no consistent copy can be read now.</summary>
    InUse,

    /// <summary>When it is opened for sending it lies outside the selected tree (a folder on the way became a link).</summary>
    OutsideSelection,

    /// <summary>When it is opened for sending it is no longer a regular file (a folder or a device took its name).</summary>
    NotAFile,

    /// <summary>
    /// A file of that name was found in the target folder before the upload and the user chose to keep existing items: it is not sent, so the
    /// result names it instead of counting DSM's silent skip as "uploaded".
    /// </summary>
    KeptExisting,
}

/// <summary>A local item that is not uploaded, and why. Shown per item; it never touched the NAS.</summary>
public sealed class UploadSourceException(UploadSkipReason reason, string localPath, Exception? inner = null)
    : IOException($"Upload source skipped ({reason}): {localPath}", inner)
{
    public UploadSkipReason Reason { get; } = reason;

    public string LocalPath { get; } = localPath;
}

/// <summary>Which bound of <see cref="UploadPlanOptions"/> refused a plan.</summary>
public enum UploadPlanLimit
{
    /// <summary>More entries than <see cref="UploadPlanOptions.MaxEntries"/>.</summary>
    Entries,

    /// <summary>A folder deeper than <see cref="UploadPlanOptions.MaxDepth"/> levels (<see cref="UploadPlanTooLargeException.Path"/>).</summary>
    Depth,

    /// <summary>A byte total beyond <see cref="long.MaxValue"/>.</summary>
    TotalBytes,
}

/// <summary>The selection is beyond a planning bound; the whole plan is refused and nothing was sent.</summary>
public sealed class UploadPlanTooLargeException(UploadPlanLimit kind, long limit, string? path = null)
    : IOException($"The selection is beyond the {kind} limit ({limit}).")
{
    public UploadPlanLimit Kind { get; } = kind;

    public long Limit { get; } = limit;

    /// <summary>The first folder beyond the depth limit.</summary>
    public string? Path { get; } = path;
}

/// <summary>
/// A file opened for upload so that what is sent is one consistent version of it: the handle lets other programs
/// read but not write or delete while it is held, so the content cannot change during the transfer and the length taken from this same
/// handle is the Content-Length. Opening fails (<see cref="UploadSkipReason.InUse"/>) when another program already has the file open for
/// writing. The file is opened without following a link (<c>FILE_FLAG_OPEN_REPARSE_POINT</c>), and its final path must lie inside the
/// boundary recorded when the upload was planned, so a folder replaced by a junction after planning cannot redirect the read.
/// </summary>
public sealed class LockedUploadSource : IDisposable
{
    private LockedUploadSource(SafeFileHandle handle, long length, string finalPath)
    {
        Handle = handle;
        Length = length;
        FinalPath = finalPath;
    }

    public SafeFileHandle Handle { get; }

    public long Length { get; }

    /// <summary>The path the handle really refers to (<c>\\?\C:\...</c>).</summary>
    public string FinalPath { get; }

    /// <param name="path">The planned local path.</param>
    /// <param name="boundary">Final path of the selected folder (the file must lie below it) or of the selected file itself.</param>
    /// <exception cref="UploadSourceException">The file cannot be sent consistently; nothing was read.</exception>
    public static LockedUploadSource Open(string path, string boundary)
    {
        var handle = Native.CreateFileW(
            Extended(path), Native.GenericRead, Native.FileShareRead, IntPtr.Zero, Native.OpenExisting,
            // A synchronous handle: RandomAccess reads it on the thread pool (no I/O completion port binding needed for a foreign handle).
            Native.FlagOpenReparsePoint | Native.FlagSequentialScan, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            handle.Dispose();
            throw new UploadSourceException(ReasonOf(error), path, new IOException($"CreateFile failed ({error}).", error));
        }

        try
        {
            if (!Native.GetFileInformationByHandle(handle, out var info))
            {
                throw new UploadSourceException(UploadSkipReason.Unreadable, path, new IOException($"GetFileInformationByHandle failed ({Marshal.GetLastWin32Error()})."));
            }

            if ((info.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0)
            {
                throw new UploadSourceException(UploadSkipReason.Link, path);
            }

            if ((info.FileAttributes & ((uint)FileAttributes.Directory | (uint)FileAttributes.Device)) != 0)
            {
                throw new UploadSourceException(UploadSkipReason.NotAFile, path);
            }

            var finalPath = FinalPathOf(handle) ?? throw new UploadSourceException(UploadSkipReason.Unreadable, path);
            if (!IsWithin(finalPath, boundary))
            {
                throw new UploadSourceException(UploadSkipReason.OutsideSelection, path);
            }

            var length = ((long)info.FileSizeHigh << 32) | info.FileSizeLow;
            return new LockedUploadSource(handle, length, finalPath);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    /// <summary>
    /// Final path of a selected folder or file, opened without following a link; null when the item is itself a link (the caller skips
    /// it). Used as the boundary of everything planned below it.
    /// </summary>
    internal static string? BoundaryOf(string path, bool directory)
    {
        using var handle = Native.CreateFileW(
            Extended(path), 0, Native.FileShareRead | Native.FileShareWrite | Native.FileShareDelete, IntPtr.Zero, Native.OpenExisting,
            Native.FlagOpenReparsePoint | (directory ? Native.FlagBackupSemantics : 0), IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            throw new UploadSourceException(ReasonOf(error), path, new IOException($"CreateFile failed ({error}).", error));
        }

        if (!Native.GetFileInformationByHandle(handle, out var info) || (info.FileAttributes & (uint)FileAttributes.ReparsePoint) != 0)
        {
            return null;
        }

        return FinalPathOf(handle);
    }

    /// <summary>Equal, or below with a separator: compared on final paths, which have no links, short names or relative parts left.</summary>
    internal static bool IsWithin(string finalPath, string boundary) =>
        string.Equals(finalPath, boundary, StringComparison.OrdinalIgnoreCase)
        || (finalPath.Length > boundary.Length
            && finalPath.StartsWith(boundary, StringComparison.OrdinalIgnoreCase)
            && (boundary.EndsWith('\\') || finalPath[boundary.Length] == '\\'));

    /// <summary>
    /// The extended-length form (<c>\\?\C:\...</c>, <c>\\?\UNC\server\share\...</c>) for the native call: deep trees exceed 260 characters,
    /// which .NET handles itself but a direct CreateFileW does not.
    /// </summary>
    internal static string Extended(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\", StringComparison.Ordinal) || full.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return full;
        }

        return full.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + full[2..] : @"\\?\" + full;
    }

    private static string? FinalPathOf(SafeFileHandle handle)
    {
        var buffer = new char[512];
        while (true)
        {
            var length = Native.GetFinalPathNameByHandleW(handle, buffer, (uint)buffer.Length, 0);
            if (length == 0)
            {
                return null;
            }

            if (length < buffer.Length)
            {
                return new string(buffer, 0, (int)length);
            }

            buffer = new char[length + 1];
        }
    }

    private static UploadSkipReason ReasonOf(int error) => error switch
    {
        2 or 3 => UploadSkipReason.Disappeared, // file or path not found
        5 => UploadSkipReason.AccessDenied,
        32 or 33 => UploadSkipReason.InUse, // sharing or lock violation: another program writes it
        1920 => UploadSkipReason.Link, // ERROR_CANT_ACCESS_FILE: a reparse point no driver handles
        _ => UploadSkipReason.Unreadable,
    };

    public void Dispose() => Handle.Dispose();

    private static class Native
    {
        public const uint GenericRead = 0x80000000;
        public const uint FileShareRead = 0x1;
        public const uint FileShareWrite = 0x2;
        public const uint FileShareDelete = 0x4;
        public const uint OpenExisting = 3;
        public const uint FlagOpenReparsePoint = 0x00200000;
        public const uint FlagBackupSemantics = 0x02000000;
        public const uint FlagSequentialScan = 0x08000000;

        [StructLayout(LayoutKind.Sequential)]
        public struct ByHandleFileInformation
        {
            public uint FileAttributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME CreationTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastAccessTime;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWriteTime;
            public uint VolumeSerialNumber;
            public uint FileSizeHigh;
            public uint FileSizeLow;
            public uint NumberOfLinks;
            public uint FileIndexHigh;
            public uint FileIndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern SafeFileHandle CreateFileW(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GetFileInformationByHandle(SafeFileHandle handle, out ByHandleFileInformation information);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern uint GetFinalPathNameByHandleW(SafeFileHandle handle, [Out] char[] buffer, uint length, uint flags);
    }
}
