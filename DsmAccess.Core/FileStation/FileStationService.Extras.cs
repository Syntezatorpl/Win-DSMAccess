using System.Globalization;
using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.FileStation;

/// <summary>Search, properties, favorites, archives, sharing links and background tasks.</summary>
public sealed partial class FileStationService
{
    public static readonly DsmApi SearchApi = new("SYNO.FileStation.Search", 2);
    public static readonly DsmApi DirSizeApi = new("SYNO.FileStation.DirSize", 2);
    public static readonly DsmApi Md5Api = new("SYNO.FileStation.MD5", 2);
    public static readonly DsmApi FavoriteApi = new("SYNO.FileStation.Favorite", 2);
    public static readonly DsmApi CompressApi = new("SYNO.FileStation.Compress", 3);
    public static readonly DsmApi ExtractApi = new("SYNO.FileStation.Extract", 2);
    public static readonly DsmApi SharingApi = new("SYNO.FileStation.Sharing", 3);
    public static readonly DsmApi BackgroundTaskApi = new("SYNO.FileStation.BackgroundTask", 3);

    private static readonly TimeSpan[] PollSchedule =
        [TimeSpan.Zero, TimeSpan.FromMilliseconds(500), TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)];

    private static TimeSpan PollDelay(int attempt) => PollSchedule[Math.Min(attempt, PollSchedule.Length - 1)];

    // ---------------------------------------------------------------- properties

    public async Task<FileStationDetails> GetDetailsAsync(string path, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["path"] = DsmParameter.FromJson(new[] { path }),
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        using var envelope = await _transport.ReadAsync(ListApi, "getinfo", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        if (!data.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array || files.GetArrayLength() == 0)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "No item information returned.");
        }

        return FileStationDetails.Parse(files[0]);
    }

    /// <summary>Starts a task, then polls status until it finishes. Cancellation sends a best-effort stop.</summary>
    private async Task<EnvelopeOwner> RunStatusTaskAsync(DsmApi api, Dictionary<string, DsmParameter> startParameters, CancellationToken cancellationToken)
    {
        string taskId;
        using (var started = await _transport.SendAsync(api, "start", startParameters, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            started.RequireSuccess();
            taskId = Flex.String(started.RequireData(), "taskid") ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task id.");
        }

        var idParameter = new Dictionary<string, DsmParameter> { ["taskid"] = taskId };
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await Task.Delay(PollDelay(attempt), cancellationToken).ConfigureAwait(false);
                var status = await _transport.ReadAsync(api, "status", idParameter, cancellationToken: cancellationToken).ConfigureAwait(false);
                if (Flex.Bool(status.RequireData(), "finished") == true)
                {
                    return new EnvelopeOwner(status);
                }

                status.Dispose();
            }
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            await TryStopAsync(api, idParameter).ConfigureAwait(false);
            throw;
        }
    }

    private async Task TryStopAsync(DsmApi api, Dictionary<string, DsmParameter> parameters)
    {
        try
        {
            using var stop = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await _transport.PerformAsync(api, "stop", parameters, cancellationToken: stop.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Best effort.
        }
    }

    /// <summary>Keeps the envelope alive while its data is read.</summary>
    private sealed class EnvelopeOwner(DsmEnvelope envelope) : IDisposable
    {
        public JsonElement Data => envelope.RequireData();

        public void Dispose() => envelope.Dispose();
    }

    public async Task<DirectorySizeResult> CalculateDirectorySizeAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken = default)
    {
        using var result = await RunStatusTaskAsync(
            DirSizeApi, new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.FromJson(paths) }, cancellationToken).ConfigureAwait(false);
        var data = result.Data;
        if (Flex.Long(data, "total_size") is not { } size || Flex.Long(data, "num_dir") is not { } dirs || Flex.Long(data, "num_file") is not { } files)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Incomplete directory size result.");
        }

        return new DirectorySizeResult(size, dirs, files);
    }

    public async Task<string> CalculateMd5Async(string filePath, CancellationToken cancellationToken = default)
    {
        using var result = await RunStatusTaskAsync(
            Md5Api, new Dictionary<string, DsmParameter> { ["file_path"] = filePath }, cancellationToken).ConfigureAwait(false);
        var md5 = Flex.String(result.Data, "md5");
        return string.IsNullOrEmpty(md5) ? throw new DsmException(DsmErrorKind.InvalidResponse, "Empty MD5.") : md5;
    }

    // ---------------------------------------------------------------- search

    /// <summary>Recursive search below the folder; the pattern may contain wildcards.</summary>
    public async Task<IReadOnlyList<FileStationItem>> SearchAsync(
        string folderPath,
        string pattern,
        IProgress<int>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var start = new Dictionary<string, DsmParameter>
        {
            ["folder_path"] = DsmParameter.FromJson(new[] { folderPath }),
            ["recursive"] = DsmParameter.Boolean(true),
            ["filetype"] = "all",
            ["pattern"] = pattern,
        };
        string taskId;
        using (var started = await _transport.SendAsync(SearchApi, "start", start, cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            started.RequireSuccess();
            taskId = Flex.String(started.RequireData(), "taskid") ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task id.");
        }

        var list = new Dictionary<string, DsmParameter>
        {
            ["taskid"] = taskId,
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(-1),
            ["sort_by"] = "name",
            ["sort_direction"] = "asc",
            ["filetype"] = "all",
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        var ids = new Dictionary<string, DsmParameter> { ["taskid"] = DsmParameter.FromJson(new[] { taskId }) };
        try
        {
            for (var attempt = 0; ; attempt++)
            {
                await Task.Delay(PollDelay(attempt), cancellationToken).ConfigureAwait(false);
                using var envelope = await _transport.ReadAsync(SearchApi, "list", list, cancellationToken: cancellationToken).ConfigureAwait(false);
                var data = envelope.RequireData();
                if (!data.TryGetProperty("files", out var files) || files.ValueKind != JsonValueKind.Array)
                {
                    throw new DsmException(DsmErrorKind.Decoding, "Missing \"files\".");
                }

                var items = files.EnumerateArray().Select(FileStationItem.Parse).ToList();
                progress?.Report(items.Count);
                if (Flex.Bool(data, "finished") == true)
                {
                    await TryCleanSearchAsync(ids, stop: false).ConfigureAwait(false);
                    return items;
                }
            }
        }
        catch (Exception)
        {
            await TryCleanSearchAsync(ids, stop: true).ConfigureAwait(false);
            throw;
        }
    }

    private async Task TryCleanSearchAsync(Dictionary<string, DsmParameter> ids, bool stop)
    {
        foreach (var method in stop ? new[] { "stop", "clean" } : new[] { "clean" })
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await _transport.PerformAsync(SearchApi, method, ids, cancellationToken: cts.Token).ConfigureAwait(false);
            }
            catch (Exception)
            {
                // Best effort.
            }
        }
    }

    // ---------------------------------------------------------------- favorites

    public async Task<IReadOnlyList<FileStationFavorite>> ListFavoritesAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(0),
            ["status_filter"] = "all",
            ["additional"] = DsmParameter.FromJson(FileAdditional),
        };
        using var envelope = await _transport.ReadAsync(FavoriteApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        if (!data.TryGetProperty("favorites", out var array) || array.ValueKind != JsonValueKind.Array)
        {
            throw new DsmException(DsmErrorKind.Decoding, "Missing \"favorites\".");
        }

        return array.EnumerateArray()
            .Select(e => new FileStationFavorite(
                Flex.String(e, "path") ?? throw new DsmException(DsmErrorKind.Decoding, "Favorite without path."),
                Flex.String(e, "name") ?? throw new DsmException(DsmErrorKind.Decoding, "Favorite without name."),
                !string.Equals(Flex.String(e, "status"), "broken", StringComparison.OrdinalIgnoreCase),
                Flex.Bool(e, "isdir") ?? true))
            .ToList();
    }

    public Task AddFavoriteAsync(string path, string name, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            FavoriteApi,
            "add",
            new Dictionary<string, DsmParameter> { ["path"] = path, ["name"] = name, ["index"] = DsmParameter.Integer(-1) },
            cancellationToken: cancellationToken);

    public Task DeleteFavoriteAsync(string path, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(FavoriteApi, "delete", new Dictionary<string, DsmParameter> { ["path"] = path }, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- archives: CompressOperation / ExtractOperation (FileStationOperations.cs)

    // ---------------------------------------------------------------- sharing

    /// <param name="path">Item to share.</param>
    /// <param name="password">Optional password; null or empty means none.</param>
    /// <param name="expires">Local calendar date the link stops working; null for no expiration. It must be a later day than <paramref name="today"/>.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <param name="today">The current day on this computer (tests pass a fixed day; null is <see cref="DateTime.Today"/>).</param>
    public async Task<SharingLink> CreateSharingLinkAsync(
        string path,
        string? password,
        DateTime? expires,
        CancellationToken cancellationToken = default,
        DateTime? today = null)
    {
        if (expires is { } day && Common.SharingLinkExpiry.Check(day, today ?? DateTime.Today) is { } expired)
        {
            throw new Common.InvalidInputException([expired]);
        }

        var parameters = new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.FromJson(new[] { path }) };
        var carriesSecret = !string.IsNullOrEmpty(password);
        if (carriesSecret)
        {
            parameters["password"] = password!;
        }

        if (expires is { } date)
        {
            parameters["date_expired"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // A link password travels in a POST form body, never in the URL. Single attempt either way.
        using var envelope = await _transport.SendAsync(SharingApi, "create", parameters,
            httpMethod: carriesSecret ? DsmHttpMethod.Post : DsmHttpMethod.Get, policy: DsmRequestPolicy.SingleAttempt,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        envelope.RequireSuccess();
        var data = envelope.RequireData();
        if (!data.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Missing \"links\".");
        }

        foreach (var link in links.EnumerateArray())
        {
            if (link.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null && Flex.Int(link, "error") is not 0)
            {
                // An unreadable or out-of-range error code is still a failure, not success.
                var code = Flex.Int(link, "error");
                var item = Flex.String(link, "path") ?? path;
                throw new DsmException(DsmErrorKind.ItemOperationFailed, "Sharing link creation failed.")
                {
                    Code = code,
                    ItemCode = code,
                    Item = item,
                    ItemErrors = [new DsmErrorDetail(code, item, null, null, null, null)],
                };
            }
        }

        return links.GetArrayLength() == 0
            ? throw new DsmException(DsmErrorKind.InvalidResponse, "No link returned.")
            : SharingLink.Parse(links[0]);
    }

    public async Task<IReadOnlyList<SharingLink>> ListSharingLinksAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(0),
            ["sort_by"] = "name",
            ["sort_direction"] = "asc",
            ["force_clean"] = DsmParameter.Boolean(forceRefresh),
        };
        using var envelope = await _transport.ReadAsync(SharingApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        if (!data.TryGetProperty("links", out var links) || links.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return links.EnumerateArray().Select(SharingLink.Parse).ToList();
    }

    public Task DeleteSharingLinksAsync(IReadOnlyList<string> ids, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            SharingApi, "delete", new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.FromJson(ids) }, cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- background tasks

    public async Task<IReadOnlyList<BackgroundTaskInfo>> ListBackgroundTasksAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(0),
            ["sort_by"] = "crtime",
            ["sort_direction"] = "desc",
        };
        using var envelope = await _transport.ReadAsync(BackgroundTaskApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        if (!data.TryGetProperty("tasks", out var tasks) || tasks.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return tasks.EnumerateArray().Select(BackgroundTaskInfo.Parse).ToList();
    }

    /// <summary>
    /// Stops a running NAS task, using the API that created it. The API name comes from the NAS listing, so only the File Station task
    /// contracts this client implements are accepted; any other name is refused before a request is sent.
    /// </summary>
    public Task StopBackgroundTaskAsync(BackgroundTaskInfo task, CancellationToken cancellationToken = default)
    {
        DsmApi? api = task.Api switch
        {
            "SYNO.FileStation.CopyMove" => CopyMoveApi,
            "SYNO.FileStation.Compress" => CompressApi,
            "SYNO.FileStation.Delete" => DeleteApi,
            "SYNO.FileStation.Extract" => ExtractApi,
            "SYNO.FileStation.DirSize" => DirSizeApi,
            "SYNO.FileStation.MD5" => Md5Api,
            "SYNO.FileStation.Search" => SearchApi,
            _ => null,
        };
        if (api is null)
        {
            return Task.FromException(new DsmException(DsmErrorKind.UnsupportedApi, "This background task cannot be stopped from this application.")
            {
                ApiName = task.Api,
            });
        }

        return _transport.PerformAsync(
            api,
            "stop",
            new Dictionary<string, DsmParameter> { ["taskid"] = task.TaskId },
            cancellationToken: cancellationToken);
    }

    public Task ClearFinishedBackgroundTasksAsync(IReadOnlyList<string> taskIds, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>();
        if (taskIds.Count > 0)
        {
            parameters["taskid"] = DsmParameter.FromJson(taskIds);
        }

        return _transport.PerformAsync(BackgroundTaskApi, "clear_finished", parameters, cancellationToken: cancellationToken);
    }
}
