namespace DsmAccess.Core.FileStation;

/// <summary>Why items of the NAS cannot be copied or moved into a folder of the same NAS.</summary>
public enum NasPasteProblem
{
    None,

    /// <summary>
    /// An item is already in the destination folder. Copying it there would meet the item itself as the existing item of the same name, and
    /// "Replace existing item" would copy it over itself; moving it there changes nothing.
    /// </summary>
    SameFolder,

    /// <summary>The destination is one of the folders or lies inside one of them: a folder cannot be copied or moved into itself.</summary>
    IntoItself,
}

/// <summary>The checks of a copy or move on the NAS, made before anything is sent (paths are case-sensitive, like the volume).</summary>
public static class NasPasteRules
{
    /// <summary>The folder that contains <paramref name="path"/> ("/docs/a.txt" is in "/docs"; a shared folder has none: empty).</summary>
    public static string ParentOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var trimmed = path.TrimEnd('/');
        var slash = trimmed.LastIndexOf('/');
        return slash <= 0 ? string.Empty : trimmed[..slash];
    }

    /// <summary>The name of the last component of <paramref name="path"/>.</summary>
    public static string NameOf(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var trimmed = path.TrimEnd('/');
        return trimmed[(trimmed.LastIndexOf('/') + 1)..];
    }

    /// <summary>The first problem of copying or moving <paramref name="sources"/> into <paramref name="destinationFolder"/>, or None.</summary>
    public static NasPasteProblem Check(IReadOnlyCollection<string> sources, string destinationFolder)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(destinationFolder);
        var destination = destinationFolder.TrimEnd('/');
        foreach (var source in sources)
        {
            var item = source.TrimEnd('/');
            if (string.Equals(item, destination, StringComparison.Ordinal) || destination.StartsWith(item + "/", StringComparison.Ordinal))
            {
                return NasPasteProblem.IntoItself;
            }
        }

        return sources.Any(s => string.Equals(ParentOf(s), destination, StringComparison.Ordinal)) ? NasPasteProblem.SameFolder : NasPasteProblem.None;
    }

    /// <summary>
    /// A folder path typed by the user, in the form the NAS uses: it starts with "/", has no empty, "." or ".." component and no
    /// backslash, and has no "/" at the end. Null when the text cannot be such a path (the user is told; nothing is guessed).
    /// </summary>
    public static string? NormalizeTypedFolder(string? typed)
    {
        var text = typed?.Trim();
        if (string.IsNullOrEmpty(text) || text[0] != '/' || text.Contains('\\', StringComparison.Ordinal))
        {
            return null;
        }

        var trimmed = text.TrimEnd('/');
        if (trimmed.Length == 0)
        {
            return null; // "/" alone is the list of shared folders, not a folder
        }

        var parts = trimmed[1..].Split('/');
        return parts.Any(p => p.Length == 0 || p == "." || p == ".." || p.Any(char.IsControl)) ? null : trimmed;
    }
}
