namespace DsmAccess.Core.Transfer;

/// <summary>
/// Another transfer of this program is already writing to the same destination. Nothing was requested from the NAS and nothing
/// was written; the earlier transfer is unaffected.
/// </summary>
public sealed class DestinationBusyException : IOException
{
    public DestinationBusyException(string path)
        : base($"Another transfer in this program is already writing to \"{path}\".")
    {
        DestinationText = path;
    }

    public string DestinationText { get; }
}

/// <summary>Holds the exclusive right to write one destination until disposed. Obtained from <see cref="DestinationRegistry.Reserve"/>.</summary>
public sealed class DestinationReservation : IDisposable
{
    private readonly string _key;
    private int _released;

    internal DestinationReservation(string key, string fullPath)
    {
        _key = key;
        FullPath = fullPath;
    }

    /// <summary>The absolute destination path as given when it was reserved.</summary>
    public string FullPath { get; }

    /// <summary>True when <paramref name="fullPath"/> is the same destination (Windows spelling rules: case-insensitive).</summary>
    public bool Covers(string fullPath) => string.Equals(DestinationRegistry.KeyOf(fullPath), _key, StringComparison.Ordinal);

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) == 0)
        {
            DestinationRegistry.Release(_key);
        }
    }
}

/// <summary>
/// Process-wide list of destinations that are being written, so that two transfers (two windows, two modules, a retry started
/// before the first ended) never write the same file at once. A second reservation fails immediately with
/// <see cref="DestinationBusyException"/> instead of waiting: queueing would let a later transfer silently overwrite an earlier
/// result the user never saw. The key is the absolute path compared without regard to case, which is how NTFS and the Windows API
/// treat names. Other spellings of the same file (8.3 short names, junctions, hard links, another share name) are not unified; they
/// still end in an atomic replace, so the file is never half-written, but the last transfer to finish wins.
/// </summary>
public static class DestinationRegistry
{
    private static readonly object Gate = new();
    private static readonly HashSet<string> Held = new(StringComparer.Ordinal);

    /// <exception cref="DestinationBusyException">The destination is being written by another transfer.</exception>
    public static DestinationReservation Reserve(string destinationFullPath)
    {
        var key = KeyOf(destinationFullPath);
        lock (Gate)
        {
            if (!Held.Add(key))
            {
                throw new DestinationBusyException(destinationFullPath);
            }
        }

        return new DestinationReservation(key, destinationFullPath);
    }

    /// <summary>True while a transfer holds the destination (diagnostics and tests).</summary>
    public static bool IsReserved(string destinationFullPath)
    {
        lock (Gate)
        {
            return Held.Contains(KeyOf(destinationFullPath));
        }
    }

    internal static void Release(string key)
    {
        lock (Gate)
        {
            Held.Remove(key);
        }
    }

    /// <summary>Absolute path without the extended-length prefix, trailing separators removed, upper-cased with the invariant rules.</summary>
    internal static string KeyOf(string path)
    {
        var full = Path.GetFullPath(path);
        if (full.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            full = @"\\" + full[8..];
        }
        else if (full.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            full = full[4..];
        }

        return full.TrimEnd('\\').ToUpperInvariant();
    }
}
