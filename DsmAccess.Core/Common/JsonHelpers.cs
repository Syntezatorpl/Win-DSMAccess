using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DsmAccess.Core.Common;

/// <summary>Tolerant JSON readers shared by the Package Center and Container Manager models.</summary>
internal static class Jx
{
    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    public static IEnumerable<JsonElement> Array(JsonElement data, string name) =>
        data.ValueKind == JsonValueKind.Object && data.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array ? array.EnumerateArray() : [];

    public static JsonElement? Prop(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var value) ? value : null;

    public static JsonElement? Object(JsonElement element, string name) =>
        Prop(element, name) is { ValueKind: JsonValueKind.Object } o ? o : null;

    /// <summary>False for null, blank text, an empty array and an empty object (DSMJSONValue.hasContent).</summary>
    public static bool HasContent(JsonElement? value) => value is { } v && v.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => false,
        JsonValueKind.String => !string.IsNullOrWhiteSpace(v.GetString()),
        JsonValueKind.Array => v.GetArrayLength() > 0,
        JsonValueKind.Object => v.EnumerateObject().Any(),
        _ => true,
    };

    public static JsonNode? Clone(JsonElement? value) =>
        value is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } v ? JsonNode.Parse(v.GetRawText()) : null;

    public static string ToJson(JsonNode? node) => node is null ? "null" : node.ToJsonString(Relaxed);

    public static List<string> Strings(JsonElement element, string name) =>
        Array(element, name).Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : e.ValueKind == JsonValueKind.Number ? e.GetRawText() : null)
            .OfType<string>().ToList();

    public static string? NonBlank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    /// <summary>Reads a percentage that may be "2.5", "2.5 %" or a number; NaN, infinities and negative values are unknown (null).</summary>
    public static double? Percent(JsonElement element, string name)
    {
        if (Prop(element, name) is not { } v)
        {
            return null;
        }

        double d;
        if (v.ValueKind == JsonValueKind.Number)
        {
            d = v.GetDouble();
        }
        else
        {
            var text = v.ValueKind == JsonValueKind.String ? v.GetString()?.Replace("%", string.Empty, StringComparison.Ordinal).Trim() : null;
            if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d))
            {
                return null;
            }
        }

        return double.IsFinite(d) && d >= 0 ? d : null;
    }

    public static string? FlexString(JsonElement element, string name) => Flex.String(element, name);
}

/// <summary>Natural, culture-aware, case-insensitive ordering ("a2" before "a10"), like localizedStandardCompare.</summary>
public sealed class NaturalComparer : IComparer<string?>
{
    public static readonly NaturalComparer Instance = new();

    public int Compare(string? x, string? y)
    {
        x ??= string.Empty;
        y ??= string.Empty;
        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsDigit(x[i]) && char.IsDigit(y[j]))
            {
                var si = i;
                var sj = j;
                while (i < x.Length && char.IsDigit(x[i]))
                {
                    i++;
                }

                while (j < y.Length && char.IsDigit(y[j]))
                {
                    j++;
                }

                var a = x[si..i].TrimStart('0');
                var b = y[sj..j].TrimStart('0');
                if (a.Length != b.Length)
                {
                    return a.Length < b.Length ? -1 : 1;
                }

                var cmp = string.CompareOrdinal(a, b);
                if (cmp != 0)
                {
                    return cmp < 0 ? -1 : 1;
                }
            }
            else
            {
                var cmp = string.Compare(x.Substring(i, 1), y.Substring(j, 1), StringComparison.CurrentCultureIgnoreCase);
                if (cmp != 0)
                {
                    return cmp < 0 ? -1 : 1;
                }

                i++;
                j++;
            }
        }

        return (x.Length - i).CompareTo(y.Length - j);
    }
}
