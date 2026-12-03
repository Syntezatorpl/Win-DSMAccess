using System.Globalization;
using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.FileStation;

/// <summary>One share, folder or file returned by SYNO.FileStation.List.</summary>
public sealed record FileStationItem(string Name, string Path, bool IsDirectory, long? Size, DateTimeOffset? Modified)
{
    /// <summary>Name of the archive DSM produces for this item ("name.zip" for folders).</summary>
    public string PromisedFileName => IsDirectory ? Name + ".zip" : Name;

    public string Extension
    {
        get
        {
            var dot = Name.LastIndexOf('.');
            return IsDirectory || dot <= 0 || dot == Name.Length - 1 ? string.Empty : Name[(dot + 1)..];
        }
    }

    internal static FileStationItem Parse(JsonElement element)
    {
        var name = Flex.String(element, "name") ?? throw new DsmException(DsmErrorKind.Decoding, "Item without name.");
        var path = Flex.String(element, "path") ?? throw new DsmException(DsmErrorKind.Decoding, "Item without path.");

        // Folder or file decides navigation, the archive name and delete semantics: unknown is not "file".
        var isDir = Flex.Bool(element, "isdir") ?? throw new DsmException(DsmErrorKind.Decoding, "Item without a readable \"isdir\".");
        long? size = null;
        DateTimeOffset? modified = null;
        if (element.TryGetProperty("additional", out var additional) && additional.ValueKind == JsonValueKind.Object)
        {
            size = Flex.NonNegativeLong(additional, "size");
            if (additional.TryGetProperty("time", out var time) && time.ValueKind == JsonValueKind.Object)
            {
                modified = Flex.UnixSeconds(time, "mtime");
            }
        }

        return new FileStationItem(name, path, isDir, isDir ? null : size, modified);
    }
}

/// <summary>A window of a listing: <see cref="Total"/> is the full element count on the NAS.</summary>
public sealed record FileStationPage(IReadOnlyList<FileStationItem> Items, int Total, int Offset)
{
    public bool HasPrevious => Offset > 0;
    public bool HasNext => Offset + Items.Count < Total;

    /// <summary>False when DSM sent no readable <c>total</c> (then <see cref="Total"/> is the item count of this page only).</summary>
    public bool TotalReported { get; init; } = true;

    /// <summary>False when DSM sent no readable <c>offset</c> (then <see cref="Offset"/> is 0).</summary>
    public bool OffsetReported { get; init; } = true;
}

/// <summary>Why a scan of a folder for existing names may not have seen every entry.</summary>
public enum FolderScanGap
{
    /// <summary>Every entry of the folder was listed (DSM's total reached).</summary>
    None,

    /// <summary>DSM reported no total; the scan ended at a short page, which nothing confirms is the end.</summary>
    TotalMissing,

    /// <summary>A later page repeated an earlier one or DSM answered another offset: paging was ignored, the rest is unknown.</summary>
    OffsetIgnored,

    /// <summary>The folder's total changed while it was read (entries were added or removed meanwhile).</summary>
    TotalChanged,

    /// <summary>DSM ended the list before its own total.</summary>
    EndedBeforeTotal,

    /// <summary>The program's bound on entries read was reached.</summary>
    LimitReached,
}

/// <summary>
/// Which of the asked names exist in a folder, and whether every entry of the folder was seen. Only a complete scan proves
/// that a name is absent; otherwise <see cref="Listed"/> entries of <see cref="ReportedTotal"/> (if known) were compared.
/// </summary>
public sealed record ExistingNames(IReadOnlySet<string> Found, IReadOnlySet<string> FoundFiles, FolderScanGap Gap, int Listed, int? ReportedTotal)
{
    public bool Complete => Gap == FolderScanGap.None;
}

public enum FileConflictPolicy
{
    Ask,
    Skip,
    Overwrite,
}

/// <summary>Progress of a multi-item transfer; byte counts are for the current file and for the whole batch.</summary>
public readonly record struct FileTransferStatus(
    string CurrentName,
    long FileBytes,
    long? FileTotal,
    long OverallBytes,
    long OverallTotal,
    int FileIndex,
    int FileCount)
{
    public double? OverallFraction => OverallTotal > 0 ? Math.Clamp((double)OverallBytes / OverallTotal, 0, 1) : null;
}

/// <summary>
/// Lenient JSON accessors: DSM may send numbers and booleans as strings. Lenient about the JSON type, strict about
/// the value: a number is only returned when it is exactly what the NAS sent. Fractions, NaN/Infinity, values outside the target
/// range and integers beyond 2^53 written as floating point are "unknown" (null), never truncated, rounded or wrapped into a different
/// valid number. Callers decide what unknown means; identities must not default it.
/// </summary>
internal static class Flex
{
    /// <summary>2^53: from here on, a floating-point literal no longer identifies a single integer (2^53 + 1 parses as 2^53).</summary>
    public const double MaxExactDouble = 9007199254740992d;

    /// <summary>9999-12-31T23:59:59Z, the last second <see cref="DateTimeOffset"/> can represent.</summary>
    public const long MaxUnixSeconds = 253402300799;

    public static string? String(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => value.GetRawText(),
            _ => null,
        };
    }

    /// <summary>An exact integer (JSON number or numeric string), or null when absent, fractional, non-finite or out of range.</summary>
    public static long? Long(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.Number => value.TryGetInt64(out var l) ? l : ExactIntegerFromFloat(value.GetRawText()),
            JsonValueKind.String => ExactInteger(value.GetString()),
            _ => null,
        };
    }

    /// <summary>Parses an exact integer from text ("42", " -7 ", "100.0", "1e3"); null otherwise.</summary>
    public static long? ExactInteger(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        return long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : ExactIntegerFromFloat(text);
    }

    private static long? ExactIntegerFromFloat(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
        && double.IsFinite(d) && Math.Abs(d) < MaxExactDouble && Math.Floor(d) == d
            ? (long)d
            : null;

    /// <summary>An exact integer that fits in <see cref="int"/> (checked, never wrapped); null otherwise.</summary>
    public static int? Int(JsonElement element, string name) => Long(element, name) is { } l and >= int.MinValue and <= int.MaxValue ? (int)l : null;

    /// <summary>Sizes, counts, totals and offsets: an exact integer &gt;= 0; a negative value is unknown (null).</summary>
    public static long? NonNegativeLong(JsonElement element, string name) => Long(element, name) is { } l and >= 0 ? l : null;

    /// <summary>Like <see cref="NonNegativeLong"/>, also fitting in <see cref="int"/>.</summary>
    public static int? NonNegativeInt(JsonElement element, string name) => Long(element, name) is { } l and >= 0 and <= int.MaxValue ? (int)l : null;

    /// <summary>A percentage in [0, 100] (integer or decimal); anything else is unknown.</summary>
    public static int? Percent(JsonElement element, string name) =>
        Double(element, name) is { } d and >= 0 and <= 100 ? (int)Math.Round(d, MidpointRounding.AwayFromZero) : null;

    /// <summary>Unix seconds as a date; zero, negative and beyond-year-9999 values are unknown (null) instead of throwing.</summary>
    public static DateTimeOffset? UnixSeconds(JsonElement element, string name) => FromUnixSeconds(Long(element, name));

    /// <summary>See <see cref="UnixSeconds"/>.</summary>
    public static DateTimeOffset? FromUnixSeconds(long? seconds) =>
        seconds is > 0 and <= MaxUnixSeconds ? DateTimeOffset.FromUnixTimeSeconds(seconds.Value) : null;

    /// <summary>A finite number (JSON number or numeric string); NaN and infinities are unknown (null).</summary>
    public static double? Double(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        double d;
        if (value.ValueKind == JsonValueKind.Number)
        {
            d = value.GetDouble();
        }
        else if (value.ValueKind != JsonValueKind.String
            || !double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
        {
            return null;
        }

        return double.IsFinite(d) ? d : null;
    }

    /// <summary>
    /// true/false, 1/0 (any non-zero integer is true) and the strings "true"/"false", "1"/"0", "yes"/"no", "on"/"off". Anything else,
    /// including an empty string or a fraction, is unknown (null) rather than false.
    /// </summary>
    public static bool? Bool(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.Number => Long(element, name) is { } n ? n != 0 : null,
            JsonValueKind.String => value.GetString()?.Trim().ToLowerInvariant() switch
            {
                "true" or "1" or "yes" or "on" => true,
                "false" or "0" or "no" or "off" => false,
                _ => null,
            },
            _ => null,
        };
    }

    /// <summary>A boolean that a later write will send back: absent or unreadable is a decoding error, never false.</summary>
    public static bool RequiredBool(JsonElement element, string name) =>
        Bool(element, name) ?? throw new DsmException(DsmErrorKind.Decoding, $"Missing or unreadable \"{name}\".") { Detail = name };

    /// <summary>A string that a later write will send back: absent or not a string is a decoding error, never empty.</summary>
    public static string RequiredString(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()!
            : throw new DsmException(DsmErrorKind.Decoding, $"Missing or unreadable \"{name}\".") { Detail = name };
}
