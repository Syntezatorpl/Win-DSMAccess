using System.Text.Json;

namespace DsmAccess.Core.Networking;

/// <summary>One entry of the SYNO.API.Info answer.</summary>
public sealed record ApiInfoEntry(string Path, int MinVersion, int MaxVersion, string? RequestFormat);

/// <summary>
/// An implemented API contract: its name and the version range this client was written for. The request uses the highest
/// version inside both this range and the range the NAS advertises, so a NAS advertising a future version (say 999) is still spoken to
/// in the version whose parameters and answers the client actually knows.
/// </summary>
public sealed record DsmApi
{
    /// <param name="name">API name, e.g. <c>SYNO.FileStation.List</c>.</param>
    /// <param name="maximumVersion">Highest version the implemented contract supports; required for every contract.</param>
    /// <param name="minimumVersion">Lowest version the implemented contract supports.</param>
    public DsmApi(string name, int maximumVersion, int minimumVersion = 1)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        ArgumentOutOfRangeException.ThrowIfLessThan(minimumVersion, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumVersion, minimumVersion);
        Name = name;
        MaximumVersion = maximumVersion;
        MinimumVersion = minimumVersion;
    }

    public string Name { get; }

    /// <summary>Highest version this client implements for the API (never more than the NAS advertises).</summary>
    public int MaximumVersion { get; }

    /// <summary>Lowest version this client implements for the API.</summary>
    public int MinimumVersion { get; }

    public static readonly DsmApi Info = new("SYNO.API.Info", 1);
    public static readonly DsmApi Auth = new("SYNO.API.Auth", 7, 3);
    public static readonly DsmApi AuthReset = new("SYNO.API.Auth", 6, 6);
    public static readonly DsmApi SecureSignIn = new("SYNO.SecureSignIn.Authenticator.Request", 1, 1);
}

public sealed record ResolvedDsmApi(string Name, string Path, int Version, string? RequestFormat);

/// <summary>Capabilities negotiated through SYNO.API.Info.</summary>
public sealed class DsmCapabilities
{
    /// <summary>Longest CGI path accepted from discovery.</summary>
    public const int MaxApiPathLength = 256;

    private readonly Dictionary<string, ApiInfoEntry> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _rejected = new(StringComparer.Ordinal);

    public IReadOnlyCollection<string> Names => _entries.Keys;

    public ApiInfoEntry? Entry(string name) => _entries.GetValueOrDefault(name);

    public bool Supports(string name) => _entries.ContainsKey(name);

    public bool SupportsPrefix(string prefix) => _entries.Keys.Any(k => k.StartsWith(prefix, StringComparison.Ordinal));

    public bool Supports(DsmApi api) => TryResolve(api, out _) is null;

    /// <summary>True when discovery named the API but its entry was refused (unsafe path or impossible version range).</summary>
    public bool IsRejected(string name) => _rejected.ContainsKey(name);

    public void Merge(IEnumerable<KeyValuePair<string, ApiInfoEntry>> entries)
    {
        foreach (var (name, entry) in entries)
        {
            if (DescribeInvalidEntry(entry) is { } reason)
            {
                _entries.Remove(name);
                _rejected[name] = reason;
                continue;
            }

            _entries[name] = entry;
            _rejected.Remove(name);
        }
    }

    /// <summary>Picks the highest version allowed by both the client contract and the NAS.</summary>
    public ResolvedDsmApi Resolve(DsmApi api)
    {
        var error = TryResolve(api, out var resolved);
        if (error is null)
        {
            return resolved!;
        }

        if (error == DsmErrorKind.Decoding && _rejected.TryGetValue(api.Name, out var reason))
        {
            throw new DsmException(DsmErrorKind.Decoding, $"The NAS described {api.Name} with an unusable entry ({reason}).") { ApiName = api.Name, Detail = reason };
        }

        throw new DsmException(error.Value, $"{error.Value}: {api.Name}") { ApiName = api.Name };
    }

    private DsmErrorKind? TryResolve(DsmApi api, out ResolvedDsmApi? resolved)
    {
        resolved = null;
        if (!_entries.TryGetValue(api.Name, out var entry))
        {
            return _rejected.ContainsKey(api.Name) ? DsmErrorKind.Decoding : DsmErrorKind.UnsupportedApi;
        }

        var highest = Math.Min(api.MaximumVersion, entry.MaxVersion);
        var lowest = Math.Max(api.MinimumVersion, entry.MinVersion);
        if (highest < lowest)
        {
            return DsmErrorKind.UnsupportedApiVersion;
        }

        resolved = new ResolvedDsmApi(api.Name, entry.Path, highest, entry.RequestFormat);
        return null;
    }

    /// <summary>
    /// Strictly parses the "data" object of a SYNO.API.Info answer. A malformed document fails as a whole; an entry whose path is not a
    /// safe relative CGI path (see <see cref="IsSafeApiPath"/>) or whose version range is impossible is kept out of the capabilities by
    /// <see cref="Merge"/>, so that one odd third-party API cannot block the rest of the NAS.
    /// </summary>
    public static Dictionary<string, ApiInfoEntry> ParseInfo(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object)
        {
            throw new DsmException(DsmErrorKind.Decoding, "SYNO.API.Info data is not an object.");
        }

        var result = new Dictionary<string, ApiInfoEntry>(StringComparer.Ordinal);
        foreach (var property in data.EnumerateObject())
        {
            var v = property.Value;
            if (v.ValueKind != JsonValueKind.Object
                || !v.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String
                || !v.TryGetProperty("minVersion", out var min) || min.ValueKind != JsonValueKind.Number || !min.TryGetInt32(out var minVersion)
                || !v.TryGetProperty("maxVersion", out var max) || max.ValueKind != JsonValueKind.Number || !max.TryGetInt32(out var maxVersion))
            {
                throw new DsmException(DsmErrorKind.Decoding, $"Malformed SYNO.API.Info entry for {property.Name}.");
            }

            string? format = v.TryGetProperty("requestFormat", out var rf) && rf.ValueKind == JsonValueKind.String ? rf.GetString() : null;
            result[property.Name] = new ApiInfoEntry(path.GetString()!, minVersion, maxVersion, format);
        }

        return result;
    }

    /// <summary>
    /// A CGI path below <c>/webapi/</c> as DSM publishes it (<c>entry.cgi</c>, <c>DownloadStation/task.cgi</c>,
    /// <c>_______________________________________________________entry.cgi</c>): relative, one or more segments of ASCII letters, digits,
    /// <c>_</c>, <c>-</c> and <c>.</c>, no <c>.</c>/<c>..</c> segment, and therefore no query, fragment, escape, backslash, colon or space.
    /// </summary>
    public static bool IsSafeApiPath(string? path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > MaxApiPathLength)
        {
            return false;
        }

        foreach (var segment in path.Split('/'))
        {
            if (segment.Length == 0 || segment is "." or "..")
            {
                return false;
            }

            foreach (var c in segment)
            {
                if (!(char.IsAsciiLetterOrDigit(c) || c is '_' or '-' or '.'))
                {
                    return false;
                }
            }
        }

        return true;
    }

    private static string? DescribeInvalidEntry(ApiInfoEntry entry)
    {
        if (!IsSafeApiPath(entry.Path))
        {
            return "unsafe path";
        }

        return entry.MinVersion < 1 || entry.MaxVersion < entry.MinVersion ? "invalid version range" : null;
    }
}
