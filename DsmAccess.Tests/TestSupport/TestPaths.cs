using System.Collections.Concurrent;
using System.Text.RegularExpressions;

namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// Temporary folders of the non-UI tests. Without this, every <c>dotnet test</c> left about 26 folders
/// <c>%TEMP%\dsmaccess-tests-&lt;guid&gt;</c> behind and nothing deleted them.
/// <para>
/// Each folder sits directly in the temp folder and is named <see cref="Prefix"/> plus 32 hex digits. Its owner marker is a file NEXT TO the
/// folder (<c>dsmaccess-tests-&lt;guid&gt;.owned</c>, holding the token of the test process that created it), so the folder itself starts
/// empty: tests assert its exact content, and the code under test may delete files in it. The creating process deletes its folders and markers
/// when it exits (also the marker of a folder a test already deleted itself, which most tests do); at its first use it also deletes folders
/// whose marker is older than <see cref="StaleAfter"/> (left by a run that was killed,
/// for example by the hang guard). A folder without a marker, with another name or that is a link itself is never touched, and deleting never
/// follows a link inside a folder: a junction, symbolic link or reparse-tagged file is removed as the link itself. Same ownership rule as
/// <see cref="DsmAccess.Tests.UiAutomation.OwnedFolder"/>.
/// </para>
/// </summary>
public static class TestPaths
{
    public const string Prefix = "dsmaccess-tests-";
    public const string MarkerSuffix = ".owned";

    /// <summary>A folder of another test process is deleted only after this time, so a test that is still running keeps its folder.</summary>
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private static readonly Regex OwnedName = new("^" + Prefix + "[0-9a-f]{32}$", RegexOptions.CultureInvariant);
    private static readonly Regex MarkerName = new("^" + Prefix + "[0-9a-f]{32}" + Regex.Escape(MarkerSuffix) + "$", RegexOptions.CultureInvariant);
    private static readonly string ProcessToken = Guid.NewGuid().ToString("N");
    private static readonly ConcurrentQueue<string> CreatedByThisProcess = new();
    private static int _started;

    /// <summary>A new, empty folder for one test. It is deleted (with its marker) when the test process exits.</summary>
    public static string NewTempDirectory()
    {
        StartOnce();
        var path = CreateOwnedFolder(Path.GetTempPath(), ProcessToken);
        CreatedByThisProcess.Enqueue(path);
        return path;
    }

    /// <summary>The owner marker of <paramref name="folder"/>: a file next to it.</summary>
    internal static string MarkerOf(string folder) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + MarkerSuffix;

    /// <summary>
    /// Creates an empty folder in <paramref name="parent"/> and, first, its marker holding <paramref name="token"/> (an interruption leaves at
    /// most a marker without a folder, never an unmarked folder).
    /// </summary>
    internal static string CreateOwnedFolder(string parent, string token)
    {
        var path = Path.Combine(Path.GetFullPath(parent), Prefix + Guid.NewGuid().ToString("N"));
        File.WriteAllText(MarkerOf(path), token);
        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// True for a real folder (not a link) with the owned name whose marker next to it is a regular file. With a token the marker must hold
    /// exactly that token; without one any marked folder counts (used for folders of earlier, interrupted runs).
    /// </summary>
    internal static bool IsOwnedFolder(string path, string? token)
    {
        try
        {
            var folder = new DirectoryInfo(path);
            if (!folder.Exists || !OwnedName.IsMatch(folder.Name) || folder.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return false;
            }

            var marker = new FileInfo(MarkerOf(folder.FullName));
            if (!marker.Exists || marker.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return false;
            }

            return token is null || File.ReadAllText(marker.FullName) == token;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Deletes an owned folder (see <see cref="IsOwnedFolder"/>) and then its marker. Returns false, and keeps both, when the folder is not
    /// owned or something in it cannot be deleted (the marker stays, so a later run can still recognise and remove the folder).
    /// </summary>
    internal static bool DeleteOwnedFolder(string path, string? token)
    {
        if (!IsOwnedFolder(path, token))
        {
            return false;
        }

        try
        {
            DeleteTree(new DirectoryInfo(path));
            File.Delete(MarkerOf(path));
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // a file still in use
        }
    }

    /// <summary>
    /// Deletes the folders directly in <paramref name="parent"/> whose marker was written more than <paramref name="maxAge"/> before
    /// <paramref name="nowUtc"/>, and such stale markers whose folder is gone. Returns how many folders were deleted.
    /// </summary>
    internal static int DeleteStaleFolders(string parent, DateTime nowUtc, TimeSpan maxAge)
    {
        List<FileInfo> markers;
        try
        {
            markers = new DirectoryInfo(parent).EnumerateFiles(Prefix + "*" + MarkerSuffix).Where(m => MarkerName.IsMatch(m.Name)).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }

        var deleted = 0;
        foreach (var marker in markers)
        {
            try
            {
                if (marker.Attributes.HasFlag(FileAttributes.ReparsePoint) || nowUtc - marker.LastWriteTimeUtc <= maxAge)
                {
                    continue;
                }

                var folder = marker.FullName[..^MarkerSuffix.Length];
                if (Directory.Exists(folder))
                {
                    if (DeleteOwnedFolder(folder, token: null))
                    {
                        deleted++;
                    }
                }
                else if (!File.Exists(folder))
                {
                    marker.Delete(); // the folder is already gone
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // an unreadable candidate is left alone
            }
        }

        return deleted;
    }

    private static void StartOnce()
    {
        if (Interlocked.Exchange(ref _started, 1) != 0)
        {
            return;
        }

        AppDomain.CurrentDomain.ProcessExit += (_, _) => DeleteFoldersOfThisProcess();
        DeleteStaleFolders(Path.GetTempPath(), DateTime.UtcNow, StaleAfter);
    }

    /// <summary>
    /// Deletes the marker of <paramref name="folder"/> when the folder is gone (many tests delete their own folder) and the marker holds
    /// <paramref name="token"/>. Returns false, and keeps the marker, otherwise.
    /// </summary>
    internal static bool DeleteOrphanedMarker(string folder, string token)
    {
        try
        {
            var marker = new FileInfo(MarkerOf(folder));
            if (Directory.Exists(folder) || File.Exists(folder) || !marker.Exists || marker.Attributes.HasFlag(FileAttributes.ReparsePoint)
                || File.ReadAllText(marker.FullName) != token)
            {
                return false;
            }

            marker.Delete();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static void DeleteFoldersOfThisProcess()
    {
        while (CreatedByThisProcess.TryDequeue(out var path))
        {
            if (!DeleteOwnedFolder(path, ProcessToken))
            {
                DeleteOrphanedMarker(path, ProcessToken);
            }
        }
    }

    // Removes a tree without following links: a reparse point (junction, symbolic link, tagged file) is deleted as the link itself.
    private static void DeleteTree(DirectoryInfo directory)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo child && !child.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                DeleteTree(child);
                continue;
            }

            if (entry.Attributes.HasFlag(FileAttributes.ReadOnly))
            {
                entry.Attributes &= ~FileAttributes.ReadOnly;
            }

            entry.Delete(); // a directory link is removed by a non-recursive delete, which never enters its target
        }

        if (directory.Attributes.HasFlag(FileAttributes.ReadOnly))
        {
            directory.Attributes &= ~FileAttributes.ReadOnly;
        }

        directory.Delete();
    }
}
