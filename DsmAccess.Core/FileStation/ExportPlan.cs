using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.FileStation;

/// <summary>
/// One file or folder of the NAS as File Explorer receives it when it pastes from the clipboard: its NAS path, its path relative to the
/// folder it is pasted into (Windows separators), and for a file its size, which is checked against every byte that is handed over.
/// </summary>
public sealed record ExportEntry(string NasPath, string RelativePath, bool IsDirectory, long Size, DateTimeOffset? Modified)
{
    public string Name => RelativePath[(RelativePath.LastIndexOf('\\') + 1)..];
}

/// <summary>Why an item of the NAS is not handed over to Windows.</summary>
public enum ExportSkipReason
{
    /// <summary>The name cannot exist on Windows (a reserved character, a trailing dot or space, a device name such as CON).</summary>
    NameNotAllowed,

    /// <summary>The path relative to the pasted folder is longer than the 259 characters the clipboard format can carry.</summary>
    PathTooLong,

    /// <summary>The NAS did not report the size of the file, so a complete transfer could not be told from a cut one.</summary>
    SizeUnknown,

    /// <summary>The folder is nested deeper than <see cref="ExportPlanOptions.MaxDepth"/>.</summary>
    TooDeep,
}

/// <summary>An item left out of the plan, with its whole content when it is a folder.</summary>
public sealed record ExportSkip(string NasPath, ExportSkipReason Reason);

/// <summary>The bounds of one plan. Chosen values: about 30 MB of clipboard description at most.</summary>
public sealed record ExportPlanOptions
{
    /// <summary>The most files and folders one plan holds; a larger selection is refused as a whole.</summary>
    public int MaxEntries { get; init; } = 50_000;

    /// <summary>The deepest folder level that is listed.</summary>
    public int MaxDepth { get; init; } = 64;

    /// <summary>Entries read per listing request.</summary>
    public int PageSize { get; init; } = 1000;

    public static ExportPlanOptions Default { get; } = new();
}

/// <summary>The selection is larger than <see cref="ExportPlanOptions.MaxEntries"/>; nothing is handed over.</summary>
public sealed class ExportPlanTooLargeException(int limit) : Exception($"More than {limit} items.")
{
    public int Limit { get; } = limit;
}

/// <summary>A folder could not be listed completely; nothing is handed over, because a part would be missing without notice.</summary>
public sealed class ExportListingIncompleteException(string folder, FolderScanGap gap) : Exception($"The folder {folder} could not be listed completely ({gap}).")
{
    public string Folder { get; } = folder;

    public FolderScanGap Gap { get; } = gap;
}

/// <summary>
/// The items copied or cut on the NAS, listed to the last file, as File Explorer receives them on paste. Folders come before their content
/// (pre-order), so a folder exists before its files arrive.
/// </summary>
public sealed class ExportPlan
{
    /// <summary>Longest relative path the clipboard description (FILEDESCRIPTORW, 260 characters with the terminator) carries.</summary>
    public const int MaxRelativePath = 259;

    private ExportPlan(IReadOnlyList<string> roots, IReadOnlyList<ExportEntry> entries, IReadOnlyList<ExportSkip> skipped)
    {
        Roots = roots;
        Entries = entries;
        Skipped = skipped;
        TotalBytes = entries.Where(e => !e.IsDirectory).Aggregate(0L, (sum, e) => sum > long.MaxValue - e.Size ? long.MaxValue : sum + e.Size);
        FileCount = entries.Count(e => !e.IsDirectory);
    }

    /// <summary>The NAS paths that were copied or cut.</summary>
    public IReadOnlyList<string> Roots { get; }

    public IReadOnlyList<ExportEntry> Entries { get; }

    public IReadOnlyList<ExportSkip> Skipped { get; }

    public long TotalBytes { get; }

    public int FileCount { get; }

    /// <summary>
    /// Lists <paramref name="roots"/> and every folder below them through <paramref name="list"/> (folder path, offset, limit, token).
    /// A folder is read page by page to DSM's own total; any gap (see <see cref="FolderScanGap"/>) fails the whole plan.
    /// </summary>
    public static async Task<ExportPlan> BuildAsync(
        IReadOnlyList<FileStationItem> roots,
        Func<string, int, int, CancellationToken, Task<FileStationPage>> list,
        ExportPlanOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(roots);
        ArgumentNullException.ThrowIfNull(list);
        options ??= ExportPlanOptions.Default;
        var entries = new List<ExportEntry>();
        var skipped = new List<ExportSkip>();
        foreach (var root in roots)
        {
            await AddAsync(root, string.Empty, 0).ConfigureAwait(false);
        }

        return new ExportPlan(roots.Select(r => r.Path).ToList(), entries, skipped);

        async Task AddAsync(FileStationItem item, string parent, int depth)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var relative = parent.Length == 0 ? item.Name : parent + "\\" + item.Name;
            if (!IsWindowsName(item.Name))
            {
                skipped.Add(new ExportSkip(item.Path, ExportSkipReason.NameNotAllowed));
                return;
            }

            if (relative.Length > MaxRelativePath)
            {
                skipped.Add(new ExportSkip(item.Path, ExportSkipReason.PathTooLong));
                return;
            }

            if (!item.IsDirectory)
            {
                if (item.Size is not { } size)
                {
                    skipped.Add(new ExportSkip(item.Path, ExportSkipReason.SizeUnknown));
                    return;
                }

                Add(new ExportEntry(item.Path, relative, false, size, item.Modified));
                return;
            }

            if (depth >= options.MaxDepth)
            {
                skipped.Add(new ExportSkip(item.Path, ExportSkipReason.TooDeep));
                return;
            }

            Add(new ExportEntry(item.Path, relative, true, 0, item.Modified));
            foreach (var child in await ListAllAsync(item.Path).ConfigureAwait(false))
            {
                await AddAsync(child, relative, depth + 1).ConfigureAwait(false);
            }
        }

        void Add(ExportEntry entry)
        {
            if (entries.Count >= options.MaxEntries)
            {
                throw new ExportPlanTooLargeException(options.MaxEntries);
            }

            entries.Add(entry);
        }

        async Task<List<FileStationItem>> ListAllAsync(string folder)
        {
            var items = new List<FileStationItem>();
            int? total = null;
            HashSet<string>? previous = null;
            while (true)
            {
                var page = await list(folder, items.Count, options.PageSize, cancellationToken).ConfigureAwait(false);
                if (!page.TotalReported)
                {
                    throw new ExportListingIncompleteException(folder, FolderScanGap.TotalMissing);
                }

                if (total is null)
                {
                    total = page.Total;
                }
                else if (total != page.Total)
                {
                    throw new ExportListingIncompleteException(folder, FolderScanGap.TotalChanged);
                }

                var paths = page.Items.Select(i => i.Path).ToHashSet(StringComparer.Ordinal);
                if ((page.OffsetReported && page.Offset != items.Count) || (previous is not null && previous.Overlaps(paths)))
                {
                    throw new ExportListingIncompleteException(folder, FolderScanGap.OffsetIgnored);
                }

                items.AddRange(page.Items);
                previous = paths;
                if (items.Count >= total)
                {
                    return items;
                }

                if (page.Items.Count == 0)
                {
                    throw new ExportListingIncompleteException(folder, FolderScanGap.EndedBeforeTotal);
                }

                if (items.Count + entries.Count > options.MaxEntries)
                {
                    throw new ExportPlanTooLargeException(options.MaxEntries);
                }
            }
        }
    }

    /// <summary>A name Windows creates as it is: no reserved or control character, no trailing dot or space, not a device name.</summary>
    public static bool IsWindowsName(string name) =>
        name.Length is > 0 and <= WindowsFileNames.MaxComponentLength
        && !name.Any(WindowsFileNames.IsForbiddenInName)
        && !name.EndsWith('.') && !name.EndsWith(' ')
        && !WindowsFileNames.IsReservedDeviceName(name);

    /// <summary>
    /// The NAS paths a move may delete after the paste: the top-most items whose every file was handed over completely. A folder with a
    /// file that was not handed over, or with an item left out of the plan, is kept, and only its handed-over content is listed.
    /// </summary>
    public IReadOnlyList<string> RemovableAfter(Func<int, bool> delivered)
    {
        ArgumentNullException.ThrowIfNull(delivered);
        var incomplete = new HashSet<string>(StringComparer.Ordinal);
        void MarkAncestors(string path)
        {
            for (var parent = NasPasteRules.ParentOf(path); parent.Length > 0 && incomplete.Add(parent); parent = NasPasteRules.ParentOf(parent))
            {
            }
        }

        for (var i = 0; i < Entries.Count; i++)
        {
            if (!Entries[i].IsDirectory && !delivered(i))
            {
                incomplete.Add(Entries[i].NasPath);
                MarkAncestors(Entries[i].NasPath);
            }
        }

        foreach (var skip in Skipped)
        {
            incomplete.Add(skip.NasPath);
            MarkAncestors(skip.NasPath);
        }

        var planned = Entries.Select(e => e.NasPath).ToHashSet(StringComparer.Ordinal);
        return Entries
            .Where(e => !incomplete.Contains(e.NasPath))
            .Where(e => NasPasteRules.ParentOf(e.NasPath) is var parent && (!planned.Contains(parent) || incomplete.Contains(parent)))
            .Select(e => e.NasPath)
            .ToList();
    }

    /// <summary>
    /// The paths of <paramref name="removable"/> whose content on the NAS is still exactly what was handed over, judged by a new
    /// listing (<paramref name="now"/>, built from the same paths): the same files and folders with the same sizes and modification
    /// times. A folder that gained, lost or changed anything since the copy is not deleted.
    /// </summary>
    public IReadOnlyList<string> UnchangedSince(IReadOnlyList<string> removable, ExportPlan now)
    {
        ArgumentNullException.ThrowIfNull(removable);
        ArgumentNullException.ThrowIfNull(now);
        static IEnumerable<ExportEntry> Under(ExportPlan plan, string root) =>
            plan.Entries.Where(e => e.NasPath == root || e.NasPath.StartsWith(root + "/", StringComparison.Ordinal));

        var result = new List<string>();
        foreach (var root in removable)
        {
            if (now.Skipped.Any(s => s.NasPath == root || s.NasPath.StartsWith(root + "/", StringComparison.Ordinal)))
            {
                continue;
            }

            var before = Under(this, root).Select(Key).ToHashSet();
            var after = Under(now, root).Select(Key).ToHashSet();
            if (before.Count > 0 && before.SetEquals(after))
            {
                result.Add(root);
            }
        }

        return result;

        static (string, bool, long, DateTimeOffset?) Key(ExportEntry e) => (e.NasPath, e.IsDirectory, e.Size, e.IsDirectory ? null : e.Modified);
    }
}
