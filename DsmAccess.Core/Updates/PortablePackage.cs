using System.IO.Compression;

namespace DsmAccess.Core.Updates;

/// <summary>
/// The ZIP package of a release and its installation over a copy of the program that was extracted from a ZIP package: the files of the
/// package replace the files of the same name in the program folder, and nothing else there changes (a Languages folder with the user's own
/// translations stays). Every replaced file is first moved into a backup folder, so a failure puts the previous files back.
/// </summary>
public static class PortablePackage
{
    /// <summary>The file every package has at its top level.</summary>
    public const string ExecutableName = "dsm-access.exe";

    /// <summary>The backup folders of an installation are created in the program folder with this prefix and deleted afterwards.</summary>
    public const string BackupPrefix = ".dsmaccess-update-backup-";

    public const int MaxEntries = 2000;

    public const long MaxExtractedBytes = 1024L * 1024 * 1024;

    /// <summary>
    /// Extracts <paramref name="zipPath"/> into the empty or new folder <paramref name="destination"/>. Refused, as
    /// <see cref="UpdateProblem.InvalidPackage"/>: an entry with an absolute path, a drive, ".." or a name Windows does not allow, an entry
    /// outside the folder, more than <see cref="MaxEntries"/> entries or <see cref="MaxExtractedBytes"/> bytes, and a package without
    /// <see cref="ExecutableName"/> at its top level.
    /// </summary>
    public static void Extract(string zipPath, string destination)
    {
        var root = Path.GetFullPath(destination);
        var rootWithSeparator = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
        Directory.CreateDirectory(root);
        try
        {
            using var archive = ZipFile.OpenRead(zipPath);
            if (archive.Entries.Count > MaxEntries)
            {
                throw new UpdateException(UpdateProblem.InvalidPackage);
            }

            long total = 0;
            var hasExecutable = false;
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName.Replace('\\', '/');
                if (!IsSafeRelativePath(name))
                {
                    throw new UpdateException(UpdateProblem.InvalidPackage);
                }

                var target = Path.GetFullPath(Path.Combine(root, name.Replace('/', Path.DirectorySeparatorChar)));
                if (!target.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase))
                {
                    throw new UpdateException(UpdateProblem.InvalidPackage);
                }

                if (name.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                total += entry.Length;
                if (entry.Length < 0 || total > MaxExtractedBytes)
                {
                    throw new UpdateException(UpdateProblem.InvalidPackage);
                }

                hasExecutable |= name.Equals(ExecutableName, StringComparison.OrdinalIgnoreCase);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                entry.ExtractToFile(target, overwrite: false);
            }

            if (!hasExecutable)
            {
                throw new UpdateException(UpdateProblem.InvalidPackage);
            }
        }
        catch (InvalidDataException ex)
        {
            throw new UpdateException(UpdateProblem.InvalidPackage, inner: ex);
        }
        catch (IOException ex)
        {
            throw new UpdateException(UpdateProblem.LocalFile, inner: ex);
        }
        catch (UnauthorizedAccessException ex)
        {
            throw new UpdateException(UpdateProblem.LocalFile, inner: ex);
        }
    }

    /// <summary>
    /// Replaces the files of <paramref name="appDirectory"/> with those of the extracted package in <paramref name="packageDirectory"/>.
    /// Each existing file is moved into <paramref name="backupDirectory"/> (a new folder in the program folder, so the move is a rename on the
    /// same volume) before the new one is copied. On a failure the files already replaced are put back and the exception is rethrown as
    /// <see cref="UpdateException"/> with <see cref="UpdateProblem.LocalFile"/>, or <see cref="UpdateProblem.RestoreFailed"/> when not every
    /// previous file could be put back; <paramref name="failedFile"/> names the file that failed.
    /// The backup folder is left for the caller to delete.
    /// </summary>
    /// <returns>The relative paths of the files that were installed.</returns>
    public static IReadOnlyList<string> Install(string packageDirectory, string appDirectory, string backupDirectory, out string? failedFile)
    {
        failedFile = null;
        var source = Path.GetFullPath(packageDirectory);
        var target = Path.GetFullPath(appDirectory);
        var backup = Path.GetFullPath(backupDirectory);
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(source, f))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();

        var done = new List<(string Target, string? Backup)>();
        string? current = null;
        try
        {
            foreach (var relative in files)
            {
                current = relative;
                var destination = Path.Combine(target, relative);
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                string? saved = null;
                if (File.Exists(destination))
                {
                    saved = Path.Combine(backup, relative);
                    Directory.CreateDirectory(Path.GetDirectoryName(saved)!);
                    File.Move(destination, saved);
                }

                done.Add((destination, saved));
                File.Copy(Path.Combine(source, relative), destination, overwrite: false);
            }

            return files;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            failedFile = current;
            var restored = Restore(done);
            throw new UpdateException(restored ? UpdateProblem.LocalFile : UpdateProblem.RestoreFailed, inner: ex);
        }
    }

    /// <summary>True when a file can be created in <paramref name="directory"/>: the condition for an installation over a ZIP copy.</summary>
    public static bool CanWriteTo(string directory)
    {
        var probe = Path.Combine(directory, BackupPrefix + Guid.NewGuid().ToString("N") + ".probe");
        try
        {
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
            {
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Deletes the backup folders that earlier installations left in <paramref name="appDirectory"/>; one still in use stays.</summary>
    public static void DeleteBackups(string appDirectory)
    {
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(appDirectory, BackupPrefix + "*"))
            {
                try
                {
                    Directory.Delete(folder, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>A relative path of a ZIP entry that stays inside the folder and that Windows can create.</summary>
    internal static bool IsSafeRelativePath(string name)
    {
        if (name.Length == 0 || name.Length > 240 || name.StartsWith('/') || name.Contains(':', StringComparison.Ordinal))
        {
            return false;
        }

        var parts = name.TrimEnd('/').Split('/');
        return parts.All(p => p.Length > 0
            && p != "."
            && p != ".."
            && !p.EndsWith('.')
            && !p.EndsWith(' ')
            && p.IndexOfAny(Path.GetInvalidFileNameChars()) < 0
            && p.IndexOfAny(['<', '>', '"', '|', '?', '*']) < 0);
    }

    private static bool Restore(List<(string Target, string? Backup)> done)
    {
        var complete = true;
        for (var i = done.Count - 1; i >= 0; i--)
        {
            var (destination, saved) = done[i];
            try
            {
                if (File.Exists(destination))
                {
                    File.Delete(destination);
                }

                if (saved is not null)
                {
                    File.Move(saved, destination);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                complete = false;
            }
        }

        return complete;
    }
}
