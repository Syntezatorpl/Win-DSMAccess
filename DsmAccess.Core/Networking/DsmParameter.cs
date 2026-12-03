using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DsmAccess.Core.Networking;

/// <summary>A DSM request parameter; encoding depends on the API's requestFormat.</summary>
public readonly record struct DsmParameter
{
    private static readonly JsonSerializerOptions JsonOptions = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private enum ParameterKind
    {
        String,
        Integer,
        Boolean,
        Json,
    }

    private readonly ParameterKind _kind;
    private readonly string _text;

    private DsmParameter(ParameterKind kind, string text)
    {
        _kind = kind;
        _text = text;
    }

    public static DsmParameter String(string value) => new(ParameterKind.String, value);
    public static DsmParameter Integer(long value) => new(ParameterKind.Integer, value.ToString(CultureInfo.InvariantCulture));
    public static DsmParameter Boolean(bool value) => new(ParameterKind.Boolean, value ? "true" : "false");

    /// <summary>Raw JSON text, sent unchanged.</summary>
    public static DsmParameter RawJson(string json) => new(ParameterKind.Json, json);

    public static DsmParameter FromJson<T>(T value) => new(ParameterKind.Json, JsonSerializer.Serialize(value, JsonOptions));

    public static implicit operator DsmParameter(string value) => String(value);

    public string Encoded(string? requestFormat)
    {
        var isJsonFormat = string.Equals(requestFormat, "JSON", StringComparison.OrdinalIgnoreCase);
        return _kind == ParameterKind.String && isJsonFormat ? JsonSerializer.Serialize(_text, JsonOptions) : _text;
    }
}
