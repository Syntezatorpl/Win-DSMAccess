using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.FileStation;

/// <summary>Detailed attributes of one item (SYNO.FileStation.List getinfo).</summary>
public sealed record FileStationDetails(
    string Name,
    string Path,
    bool? IsDirectory,
    long? Size,
    string? RealPath,
    string? Owner,
    string? Group,
    int? Posix,
    DateTimeOffset? Modified,
    DateTimeOffset? Accessed,
    DateTimeOffset? Changed,
    DateTimeOffset? Created,
    bool? AclRead,
    bool? AclWrite,
    bool? AclExecute,
    bool? AclDelete,
    bool? AclAppend)
{
    /// <summary>POSIX permissions as "rwxr-xr-x" text, or null when unknown. DSM sends e.g. 644 as decimal digits.</summary>
    public string? PosixText
    {
        get
        {
            if (Posix is not { } value || value < 0 || value > 777)
            {
                return null;
            }

            var digits = value.ToString("000", System.Globalization.CultureInfo.InvariantCulture);
            var chars = new char[9];
            for (var i = 0; i < 3; i++)
            {
                var d = digits[i] - '0';
                chars[i * 3] = (d & 4) != 0 ? 'r' : '-';
                chars[i * 3 + 1] = (d & 2) != 0 ? 'w' : '-';
                chars[i * 3 + 2] = (d & 1) != 0 ? 'x' : '-';
            }

            return new string(chars);
        }
    }

    internal static FileStationDetails Parse(JsonElement element)
    {
        var name = Flex.String(element, "name") ?? throw new DsmException(DsmErrorKind.Decoding, "Item without name.");
        var path = Flex.String(element, "path") ?? throw new DsmException(DsmErrorKind.Decoding, "Item without path.");
        var isDir = Flex.Bool(element, "isdir"); // a missing flag stays unknown, it is not a file
        long? size = null;
        string? real = null, owner = null, group = null;
        int? posix = null;
        DateTimeOffset? m = null, a = null, c = null, cr = null;
        bool? aclRead = null, aclWrite = null, aclExec = null, aclDel = null, aclAppend = null;

        if (element.TryGetProperty("additional", out var add) && add.ValueKind == JsonValueKind.Object)
        {
            size = Flex.NonNegativeLong(add, "size");
            real = Flex.String(add, "real_path");
            if (add.TryGetProperty("owner", out var o) && o.ValueKind == JsonValueKind.Object)
            {
                owner = Flex.String(o, "user");
                group = Flex.String(o, "group");
            }

            if (add.TryGetProperty("time", out var t) && t.ValueKind == JsonValueKind.Object)
            {
                m = Seconds(t, "mtime");
                a = Seconds(t, "atime");
                c = Seconds(t, "ctime");
                cr = Seconds(t, "crtime");
            }

            if (add.TryGetProperty("perm", out var p) && p.ValueKind == JsonValueKind.Object)
            {
                posix = Flex.Int(p, "posix");
                if (p.TryGetProperty("acl", out var acl) && acl.ValueKind == JsonValueKind.Object)
                {
                    aclRead = Flex.Bool(acl, "read");
                    aclWrite = Flex.Bool(acl, "write");
                    aclExec = Flex.Bool(acl, "exec");
                    aclDel = Flex.Bool(acl, "del");
                    aclAppend = Flex.Bool(acl, "append");
                }
            }
        }

        return new FileStationDetails(name, path, isDir, isDir == true ? null : size, real, owner, group, posix, m, a, c, cr, aclRead, aclWrite, aclExec, aclDel, aclAppend);
    }

    private static DateTimeOffset? Seconds(JsonElement element, string name) => Flex.UnixSeconds(element, name);
}

public readonly record struct DirectorySizeResult(long TotalSize, long FolderCount, long FileCount);

public sealed record FileStationFavorite(string Path, string Name, bool IsAvailable, bool IsDirectory);

public enum ArchiveLevel
{
    Moderate,
    Store,
    Fastest,
    Best,
}

/// <summary>One GoFile sharing link.</summary>
public sealed record SharingLink(
    string Id,
    string Url,
    string? Path,
    string? Name,
    bool IsFolder,
    bool HasPassword,
    string? DateAvailable,
    string? DateExpired,
    string? Status)
{
    // The address is a bearer link: whoever has it can open the shared item. It is never printed; the path and the name are not secrets.
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Id = ").Append(Id).Append(", Url = ").Append(Networking.SecretRedaction.Mask).Append(", Path = ").Append(Path).Append(", IsFolder = ").Append(IsFolder)
            .Append(", HasPassword = ").Append(HasPassword);
        return true;
    }

    internal static SharingLink Parse(JsonElement element)
    {
        var id = Flex.String(element, "id");
        var url = Flex.String(element, "url");
        if (string.IsNullOrEmpty(id) || string.IsNullOrEmpty(url))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "Sharing link without id or url.");
        }

        var path = Flex.String(element, "path");
        return new SharingLink(
            id,
            url,
            path,
            Flex.String(element, "name"),
            Flex.Bool(element, "isFolder") ?? false,
            Flex.Bool(element, "has_password") ?? false,
            NormalizeDate(Flex.String(element, "date_available")),
            NormalizeDate(Flex.String(element, "date_expired")),
            Flex.String(element, "status"));
    }

    /// <summary>DSM uses "0" or empty for "no date".</summary>
    private static string? NormalizeDate(string? value) => string.IsNullOrEmpty(value) || value == "0" ? null : value;
}

/// <summary>A NAS-side File Station task.</summary>
public sealed record BackgroundTaskInfo(
    string Api,
    string TaskId,
    bool Finished,
    DateTimeOffset? Created,
    string? Path,
    string? ProcessingPath,
    double? Progress,
    long? ProcessedSize,
    long? Total)
{
    /// <summary>Short API kind: CopyMove, Delete, Extract, Compress, ...</summary>
    public string Kind => Api.StartsWith("SYNO.FileStation.", StringComparison.Ordinal) ? Api["SYNO.FileStation.".Length..] : Api;

    internal static BackgroundTaskInfo Parse(JsonElement element)
    {
        var api = Flex.String(element, "api") ?? throw new DsmException(DsmErrorKind.Decoding, "Task without api.");
        var id = Flex.String(element, "taskid") ?? throw new DsmException(DsmErrorKind.Decoding, "Task without id.");
        var finished = Flex.Bool(element, "finished") ?? throw new DsmException(DsmErrorKind.Decoding, "Task without finished flag.");
        var created = Flex.UnixSeconds(element, "crtime");
        var total = Flex.NonNegativeLong(element, "total");
        var progress = Flex.Double(element, "progress");
        return new BackgroundTaskInfo(
            api,
            id,
            finished,
            created,
            PathText(element),
            Flex.String(element, "processing_path"),
            progress is >= 0 ? Math.Clamp(progress.Value, 0, 1) : null,
            Flex.NonNegativeLong(element, "processed_size"),
            total);
    }

    private static string? PathText(JsonElement element)
    {
        if (element.TryGetProperty("path", out var p) && p.ValueKind == JsonValueKind.Array)
        {
            return string.Join(", ", p.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.String).Select(e => e.GetString()));
        }

        return Flex.String(element, "path");
    }
}

