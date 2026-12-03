namespace DsmAccess.Core.Transfer;

/// <summary>What went wrong on the local disk while a download was written. Used to choose a Polish/English message.</summary>
public enum LocalSaveProblem
{
    /// <summary>Anything that is not one of the specific cases; the system's own message applies.</summary>
    Other,

    /// <summary>The volume is full (ERROR_DISK_FULL, ERROR_HANDLE_DISK_FULL).</summary>
    DiskFull,

    /// <summary>Windows denied access to the folder or to the existing file (permissions, read-only file, antivirus).</summary>
    AccessDenied,

    /// <summary>Another program holds the existing destination open (sharing or lock violation).</summary>
    FileInUse,

    /// <summary>The path is too long for Windows.</summary>
    PathTooLong,
}

public static class LocalSaveErrors
{
    private const int ErrorAccessDenied = 5;
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;
    private const int ErrorHandleDiskFull = 39;
    private const int ErrorDiskFull = 112;
    private const int ErrorFilenameExcedRange = 206;

    public static LocalSaveProblem Classify(Exception ex) => ex switch
    {
        PathTooLongException => LocalSaveProblem.PathTooLong,
        UnauthorizedAccessException => LocalSaveProblem.AccessDenied,
        IOException io => Win32Code(io.HResult) switch
        {
            ErrorDiskFull or ErrorHandleDiskFull => LocalSaveProblem.DiskFull,
            ErrorSharingViolation or ErrorLockViolation => LocalSaveProblem.FileInUse,
            ErrorAccessDenied => LocalSaveProblem.AccessDenied,
            ErrorFilenameExcedRange => LocalSaveProblem.PathTooLong,
            _ => LocalSaveProblem.Other,
        },
        _ => LocalSaveProblem.Other,
    };

    /// <summary>The Win32 error inside an HRESULT of the form 0x8007xxxx (FACILITY_WIN32); -1 for any other HRESULT.</summary>
    private static int Win32Code(int hresult) => ((uint)hresult & 0xFFFF0000u) == 0x80070000u ? hresult & 0xFFFF : -1;
}
