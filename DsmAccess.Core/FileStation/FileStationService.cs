using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.FileStation;

/// <summary>SYNO.FileStation.* calls used by the Files module.</summary>
public sealed partial class FileStationService : IFileStationMutations, IExportSource
{
    public static readonly DsmApi ListApi = new("SYNO.FileStation.List", 2);
    public static readonly DsmApi DownloadApi = new("SYNO.FileStation.Download", 2);
    public static readonly DsmApi CreateFolderApi = new("SYNO.FileStation.CreateFolder", 2);
    public static readonly DsmApi RenameApi = new("SYNO.FileStation.Rename", 2);
    public static readonly DsmApi DeleteApi = new("SYNO.FileStation.Delete", 2);
    public static readonly DsmApi CopyMoveApi = new("SYNO.FileStation.CopyMove", 3);
    public static readonly DsmApi UploadApi = new("SYNO.FileStation.Upload", 3);

    private static readonly string[] FileAdditional = ["real_path", "size", "owner", "time", "perm", "type", "mount_point_type"];
    private static readonly string[] ShareAdditional = ["real_path", "owner", "time", "perm", "mount_point_type", "volume_status"];

    private readonly DsmTransport _transport;

    public FileStationService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    // ---------------------------------------------------------------- listing

    /// <param name="offset">First element of the page.</param>
    /// <param name="limit">Page size; 0 means everything.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    public async Task<FileStationPage> ListSharesAsync(int offset = 0, int limit = 0, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(offset),
            ["limit"] = DsmParameter.Integer(limit),
            ["sort_by"] = "name",
            ["sort_direction"] = "asc",
            ["onlywritable"] = DsmParameter.Boolean(false),
            ["additional"] = DsmParameter.FromJson(ShareAdditional),
        };
        using var envelope = await _transport.ReadAsync(ListApi, "list_share", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParsePage(envelope.RequireData(), "shares");
    }

    public async Task<FileStationPage> ListAsync(string folderPath, int offset = 0, int limit = 0, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["folder_path"] = folderPath,
            ["offset"] = DsmParameter.Integer(offset),
            ["limit"] = DsmParameter.Integer(limit),
            ["sort_by"] = "name",
            ["sort_direction"] = "asc",
            ["filetype"] = "all",
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        using var envelope = await _transport.ReadAsync(ListApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return ParsePage(envelope.RequireData(), "files");
    }

    private static FileStationPage ParsePage(JsonElement data, string arrayName)
    {
        if (!data.TryGetProperty(arrayName, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new DsmException(DsmErrorKind.Decoding, $"Missing \"{arrayName}\".");
        }

        var items = array.EnumerateArray().Select(FileStationItem.Parse).ToList();
        // Checked: an out-of-range total or offset is unknown, never wrapped into a different page position.
        var total = Flex.NonNegativeInt(data, "total");
        var offset = Flex.NonNegativeInt(data, "offset");
        return new FileStationPage(items, total ?? items.Count, offset ?? 0) { TotalReported = total is not null, OffsetReported = offset is not null };
    }

    // ---------------------------------------------------------------- targeted name check

    /// <summary>Entries per page when a folder is scanned for existing names (chosen).</summary>
    public const int NameScanPageSize = 1000;

    /// <summary>The most entries one name scan reads (chosen bound, the same order as the upload plan's 1,000,000 entries).</summary>
    public const int NameScanMaxEntries = 1_000_000;

    /// <summary>
    /// Finds which of <paramref name="names"/> exist directly in <paramref name="folderPath"/> (case-sensitive, like the NAS volume), reading the
    /// folder page by page (the measured offset/limit/total of <c>list</c>, the paging the File Station window already uses) and keeping only the
    /// matches, so memory does not grow with the folder. The scan is complete only when DSM's total was
    /// reached; a missing total, a repeated or ignored offset, a total that changes between pages, an early end and the entry bound are reported
    /// as <see cref="FolderScanGap"/>, never as "no conflict". Errors (a session end included) and cancellation propagate: no page of the window
    /// is ever used instead.
    /// </summary>
    public async Task<ExistingNames> FindExistingNamesAsync(
        string folderPath, IReadOnlyCollection<string> names, CancellationToken cancellationToken = default,
        int pageSize = NameScanPageSize, int maxEntries = NameScanMaxEntries)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxEntries, 1);
        var wanted = names.ToHashSet(StringComparer.Ordinal);
        var found = new HashSet<string>(StringComparer.Ordinal);
        var foundFiles = new HashSet<string>(StringComparer.Ordinal);
        int? reportedTotal = null;
        HashSet<string>? previousPage = null;
        var listed = 0;
        var gap = FolderScanGap.None;
        for (var first = true; ; first = false)
        {
            if (listed >= maxEntries)
            {
                gap = FolderScanGap.LimitReached;
                break;
            }

            var page = await ListAsync(folderPath, listed, pageSize, cancellationToken).ConfigureAwait(false);
            int? total = page.TotalReported ? page.Total : null;
            if (first)
            {
                reportedTotal = total;
            }
            else if (total != reportedTotal)
            {
                gap = FolderScanGap.TotalChanged;
                break;
            }

            if (page.Items.Count == 0)
            {
                gap = reportedTotal is { } t && listed < t ? FolderScanGap.EndedBeforeTotal : reportedTotal is null ? FolderScanGap.TotalMissing : FolderScanGap.None;
                break;
            }

            var paths = page.Items.Select(i => i.Path).ToHashSet(StringComparer.Ordinal);
            if (!first && ((page.OffsetReported && page.Offset != listed) || (previousPage is not null && previousPage.Overlaps(paths))))
            {
                gap = FolderScanGap.OffsetIgnored;
                break;
            }

            foreach (var item in page.Items)
            {
                if (wanted.Contains(item.Name) && found.Add(item.Name) && !item.IsDirectory)
                {
                    foundFiles.Add(item.Name);
                }
            }

            listed += page.Items.Count;
            previousPage = paths;
            if (reportedTotal is { } all && listed >= all)
            {
                break; // DSM's total reached: every entry was seen
            }

            if (page.Items.Count < pageSize)
            {
                gap = reportedTotal is null ? FolderScanGap.TotalMissing : FolderScanGap.EndedBeforeTotal;
                break;
            }
        }

        return new ExistingNames(found, foundFiles, gap, listed, reportedTotal);
    }

    // ---------------------------------------------------------------- mutations

    public async Task CreateFolderAsync(string parentPath, string name, bool forceParent = false, CancellationToken cancellationToken = default)
    {
        // One path component: a separator, a control character or "." / ".." would name something else. The name is judged as typed.
        Common.RemoteNames.Require(name, Common.RemoteNameKind.FolderName);
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["folder_path"] = DsmParameter.FromJson(new[] { parentPath }),
            ["name"] = DsmParameter.FromJson(new[] { name }),
            ["force_parent"] = DsmParameter.Boolean(forceParent),
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        await _transport.PerformAsync(CreateFolderApi, "create", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    public async Task RenameAsync(string path, string newName, CancellationToken cancellationToken = default)
    {
        Common.RemoteNames.Require(newName, Common.RemoteNameKind.FolderName);
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(new[] { path }),
            ["name"] = DsmParameter.FromJson(new[] { newName }),
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        await _transport.PerformAsync(RenameApi, "rename", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- download

    /// <summary>
    /// Downloads one or more items. A single file arrives as is; folders and multiple items arrive as a ZIP archive.
    /// The destination is replaced atomically only after a complete transfer. No total time limit: the download ends with a timeout only
    /// when the NAS does not answer within <see cref="TransferTimeouts"/>.Response or stops sending for its Idle limit.
    /// </summary>
    public Task<long> DownloadAsync(
        IReadOnlyList<string> paths,
        string destinationPath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (paths.Count == 0)
        {
            throw new ArgumentException("Nothing to download.", nameof(paths));
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(paths),
            ["mode"] = "download",
        };
        return _transport.DownloadToFileAsync(DownloadApi, "download", parameters, destinationPath, progress, cancellationToken, TransferTimeouts);
    }

    /// <summary>One file into <paramref name="sink"/> as it arrives (a paste in File Explorer); see <see cref="DsmTransport.DownloadToStreamAsync"/>.</summary>
    public Task<long> DownloadFileToStreamAsync(string path, Stream sink, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(new[] { path }),
            ["mode"] = "download",
        };
        return _transport.DownloadToStreamAsync(DownloadApi, "download", parameters, sink, TransferTimeouts, cancellationToken);
    }

    // ---------------------------------------------------------------- clipboard

    /// <summary>Paths per getinfo request (chosen).</summary>
    public const int InfoBatchSize = 100;

    /// <summary>
    /// The current attributes of <paramref name="paths"/> (SYNO.FileStation.List getinfo, <see cref="InfoBatchSize"/> paths per request).
    /// A path the NAS answers with an error code (it no longer exists or cannot be read) is left out.
    /// </summary>
    public async Task<IReadOnlyList<FileStationItem>> GetItemsAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var items = new List<FileStationItem>();
        foreach (var batch in paths.Chunk(InfoBatchSize))
        {
            var parameters = new Dictionary<string, DsmParameter>
            {
                ["path"] = DsmParameter.FromJson(batch),
                ["additional"] = DsmParameter.FromJson(FileAdditional),
            };
            using var envelope = await _transport.ReadAsync(ListApi, "getinfo", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
            var data = envelope.RequireData();
            if (!data.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
            {
                throw new DsmException(DsmErrorKind.Decoding, "Missing \"files\".");
            }

            foreach (var file in files.EnumerateArray())
            {
                if (file.ValueKind == JsonValueKind.Object && file.TryGetProperty("code", out _))
                {
                    continue;
                }

                var item = FileStationItem.Parse(file);
                if (batch.Contains(item.Path, StringComparer.Ordinal))
                {
                    items.Add(item);
                }
            }
        }

        return items;
    }

    /// <summary>Bounds of the listing for a paste in File Explorer.</summary>
    public ExportPlanOptions ExportPlanning { get; set; } = ExportPlanOptions.Default;

    public Task<ExportPlan> BuildExportPlanAsync(IReadOnlyList<FileStationItem> roots, CancellationToken cancellationToken = default) =>
        ExportPlan.BuildAsync(roots, ListAsync, ExportPlanning, cancellationToken);

    /// <summary>
    /// The deletion after a move to this computer, followed like every NAS task but outside the session's list: it is part of the move,
    /// whose operation holds the paths. The end of the session stops following it (the task is not stopped).
    /// </summary>
    public async Task<Operations.OperationSnapshot> DeleteForMoveAsync(IReadOnlyList<string> paths, CancellationToken abort)
    {
        using var registry = new Operations.OperationRegistry();
        var operation = registry.TryStart(DeleteOperation(paths)).Operation!;
        using (abort.Register(() => _ = registry.ShutdownAsync(TimeSpan.Zero)))
        {
            return await operation.WhenSettledAsync().ConfigureAwait(false);
        }
    }

    private sealed class SynchronousProgress<T> : IProgress<T>
    {
        private readonly Action<T> _handler;

        public SynchronousProgress(Action<T> handler) => _handler = handler;

        public void Report(T value) => _handler(value);
    }
}
