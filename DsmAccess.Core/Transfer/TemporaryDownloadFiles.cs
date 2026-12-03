using System.Security.Cryptography;
using System.Text;

namespace DsmAccess.Core.Transfer;

/// <summary>
/// The temporary file of a download and the recovery of such files after a crash.
/// <para>
/// Name: <c>&lt;destination file name&gt;.part-&lt;32 hex digits&gt;</c> in the destination folder (the same volume, so the final step is
/// a rename). The 32 digits are 16 random digits followed by 16 check digits derived from the random part and a fixed label of this
/// program: a file is recognised as ours only when the name has exactly that shape AND the check digits fit, so another program's
/// "x.part-..." file does not qualify (a chance match has a probability of 2^-64). A destination file name that would make the
/// temporary name longer than a Windows path component is shortened inside the temporary name only.
/// </para>
/// <para>
/// A crash (or a killed process) leaves the file behind because no <c>finally</c> ran. <see cref="RemoveStale"/> deletes only files that
/// satisfy ALL of: our name shape, a regular file (no folder, no reparse point), last written more than <paramref name="minimumAge"/>
/// ago, and openable exclusively (a download that is still running holds its file with FileShare.None and refuses the open). It looks
/// at one folder, never below it. It is run once per process for the destination folder of a download that is about to start; folders
/// the user never writes to again are not visited.
/// </para>
/// </summary>
public static class TemporaryDownloadFiles
{
    private const string Marker = ".part-";
    private const int RandomDigits = 16;
    private const int TokenLength = 32;
    private const string OwnershipLabel = "DSMAccess.AtomicFileDownloader.part.v1:";

    /// <summary>A temporary file untouched for this long is treated as abandoned.</summary>
    public static readonly TimeSpan DefaultStaleAfter = TimeSpan.FromHours(24);

    private static readonly object SweepGate = new();
    private static readonly HashSet<string> Swept = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A new, unique temporary path next to <paramref name="destinationFullPath"/>.</summary>
    public static string CreatePath(string destinationFullPath)
    {
        var directory = Path.GetDirectoryName(destinationFullPath)
            ?? throw new ArgumentException("The destination has no folder.", nameof(destinationFullPath));
        var name = Path.GetFileName(destinationFullPath);
        var room = WindowsFileNames.MaxComponentLength - Marker.Length - TokenLength;
        if (name.Length > room)
        {
            name = WindowsFileNames.TakeTextElements(name, room);
        }

        return Path.Combine(directory, name + Marker + NewToken());
    }

    /// <summary>True when <paramref name="fileName"/> (a name without folders) was produced by <see cref="CreatePath"/> of this program.</summary>
    public static bool IsOwnedName(string fileName)
    {
        if (fileName.Length <= Marker.Length + TokenLength)
        {
            return false;
        }

        var tokenStart = fileName.Length - TokenLength;
        if (!fileName.AsSpan(tokenStart - Marker.Length, Marker.Length).SequenceEqual(Marker.AsSpan()))
        {
            return false;
        }

        var token = fileName.AsSpan(tokenStart);
        foreach (var c in token)
        {
            if (!(c is >= '0' and <= '9' || c is >= 'a' and <= 'f'))
            {
                return false;
            }
        }

        var random = new string(token[..RandomDigits]);
        return token[RandomDigits..].SequenceEqual(Tag(random).AsSpan());
    }

    /// <summary>
    /// Deletes the abandoned temporary files of this program in <paramref name="directory"/> (see the class remarks for the rule).
    /// Never throws for file system problems; returns the number of files removed.
    /// </summary>
    /// <param name="now">The current time; the clock of the machine by default (tests pass a fixed one).</param>
    public static int RemoveStale(string directory, TimeSpan minimumAge, DateTimeOffset? now = null)
    {
        var removed = 0;
        var cutoff = (now ?? DateTimeOffset.UtcNow) - minimumAge;
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory, "*" + Marker + "*", SearchOption.TopDirectoryOnly))
            {
                if (!IsOwnedName(Path.GetFileName(path)))
                {
                    continue;
                }

                try
                {
                    var info = new FileInfo(path);
                    if (!info.Exists || (info.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 || info.LastWriteTimeUtc > cutoff)
                    {
                        continue;
                    }

                    // An exclusive open proves that no download holds the file; closing it deletes it.
                    using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
                    {
                    }

                    removed++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // In use, no permission or already gone: leave it.
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The folder cannot be listed; the download itself reports any real problem with it.
        }

        return removed;
    }

    /// <summary>Runs <see cref="RemoveStale"/> with <see cref="DefaultStaleAfter"/> the first time a folder is used by this process.</summary>
    internal static void RemoveStaleOnce(string directory)
    {
        lock (SweepGate)
        {
            if (!Swept.Add(directory))
            {
                return;
            }
        }

        RemoveStale(directory, DefaultStaleAfter);
    }

    private static string NewToken()
    {
        var random = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(RandomDigits / 2));
        return random + Tag(random);
    }

    private static string Tag(string random) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OwnershipLabel + random)).AsSpan(0, (TokenLength - RandomDigits) / 2));
}
