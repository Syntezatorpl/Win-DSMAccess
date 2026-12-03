using System.Text;
using System.Text.Json;

namespace DsmAccess.Core.Networking;

public sealed record DsmErrorDetail(int? Code, string? Path, string? Name, string? Id, string? Reason, string? Message)
{
    /// <summary>The item the entry is about: its path, else its name, else its id.</summary>
    public string? Identity => Path ?? Name ?? Id;

    /// <summary>Message lines joined by single spaces; null when empty.</summary>
    public string? Explanation
    {
        get
        {
            if (Message is null)
            {
                return null;
            }

            var joined = string.Join(' ', Message.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)).Trim();
            return joined.Length == 0 ? null : joined;
        }
    }
}

public sealed record DsmErrorBody(int Code, IReadOnlyList<DsmErrorDetail>? Errors);

/// <summary>The DSM response envelope: {"success":bool,"data":...,"error":{...}}.</summary>
public sealed class DsmEnvelope : IDisposable
{
    private readonly JsonDocument _document;

    private DsmEnvelope(JsonDocument document, bool success, JsonElement? data, DsmErrorBody? error, bool repairedInvalidUtf8)
    {
        _document = document;
        Success = success;
        Data = data;
        Error = error;
        RepairedInvalidUtf8 = repairedInvalidUtf8;
        OnlyEnvelopeProperties = document.RootElement.EnumerateObject().All(p => p.Name is "success" or "error" or "data");
    }

    public bool Success { get; }
    public JsonElement? Data { get; }
    public DsmErrorBody? Error { get; }

    /// <summary>
    /// True when the top-level object has no property besides <c>success</c>, <c>error</c> and <c>data</c>. A download classifier uses it
    /// to tell a DSM answer from a user's JSON document that merely happens to contain those names.
    /// </summary>
    internal bool OnlyEnvelopeProperties { get; }

    /// <summary>
    /// The session id the request carried (set by <see cref="DsmTransport"/>; null for unauthenticated requests), so that a session end
    /// reported inside the data of a successful answer (a compound sub-result) can end the session exactly like a top-level code.
    /// </summary>
    internal string? SessionIdUsed { get; set; }

    /// <summary>
    /// Parses <paramref name="body"/> when it is a DSM envelope (a JSON object with a boolean <c>success</c> and, when present, a
    /// well-formed <c>error</c>); null for anything else, including malformed JSON. Never throws for content problems.
    /// </summary>
    internal static DsmEnvelope? TryParse(byte[] body)
    {
        try
        {
            return Parse(body);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.Decoding)
        {
            return null;
        }
    }

    /// <summary>
    /// True when the body was not valid UTF-8, or carried a JSON escape of an unpaired UTF-16 surrogate (<c>"\ud800"</c>, which no text
    /// can hold), and was decoded with the tolerant display policy: every malformed sequence became U+FFFD. Such text is fine to show, but
    /// it no longer names the original file or object on the NAS; <see cref="DsmTransport"/> refuses to send a value containing U+FFFD back
    /// (<see cref="DsmErrorKind.UnusableIdentifier"/>), so a repaired path can never become the target of a mutation. Before the
    /// surrogate repair, such an escape made the reader throw <see cref="InvalidOperationException"/> for the whole listing.
    /// </summary>
    public bool RepairedInvalidUtf8 { get; }

    public void Dispose() => _document.Dispose();

    /// <summary>
    /// Parses a response body. Tolerant display policy: invalid UTF-8 is replaced with U+FFFD, like a browser would do, so that one
    /// file name in a legacy encoding does not make a whole folder unreadable; <see cref="RepairedInvalidUtf8"/> records it.
    /// </summary>
    public static DsmEnvelope Parse(byte[] body)
    {
        string text;
        var repaired = false;
        try
        {
            text = new UTF8Encoding(false, true).GetString(body);
        }
        catch (DecoderFallbackException)
        {
            text = Encoding.UTF8.GetString(body);
            repaired = true;
        }

        return Parse(text, repaired);
    }

    public static DsmEnvelope Parse(string json) => Parse(json, repairedInvalidUtf8: false);

    private static DsmEnvelope Parse(string json, bool repairedInvalidUtf8)
    {
        json = RepairUnpairedSurrogates(json, out var repairedSurrogates);
        repairedInvalidUtf8 |= repairedSurrogates;
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException ex)
        {
            throw new DsmException(DsmErrorKind.Decoding, "The NAS response is not valid JSON.", ex) { Detail = "invalid JSON" };
        }

        try
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("success", out var success)
                || success.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
            {
                throw Decoding("missing boolean 'success'");
            }

            JsonElement? data = root.TryGetProperty("data", out var d) && d.ValueKind != JsonValueKind.Null ? d : null;
            DsmErrorBody? error = root.TryGetProperty("error", out var e) && e.ValueKind != JsonValueKind.Null ? ParseError(e) : null;
            return new DsmEnvelope(document, success.GetBoolean(), data, error, repairedInvalidUtf8);
        }
        catch
        {
            document.Dispose();
            throw;
        }
    }

    /// <summary>
    /// The display policy for UTF-16: a JSON escape <c>\uD800</c>-<c>\uDFFF</c> that is not part of a high-low pair, and a raw
    /// unpaired surrogate character, become the six-character escape of U+FFFD, exactly as malformed UTF-8 does. Valid pairs, other escapes
    /// (an escaped backslash included) and malformed escapes are left for the JSON parser. Returns <paramref name="json"/> itself when nothing
    /// had to be repaired.
    /// </summary>
    internal static string RepairUnpairedSurrogates(string json, out bool repaired)
    {
        repaired = false;
        StringBuilder? result = null;
        var copied = 0;
        void Replace(int start, int length, ref bool changed)
        {
            result ??= new StringBuilder(json.Length);
            result.Append(json, copied, start - copied).Append("\\ufffd");
            copied = start + length;
            changed = true;
        }

        for (var i = 0; i < json.Length; i++)
        {
            var c = json[i];
            if (char.IsSurrogate(c))
            {
                if (char.IsHighSurrogate(c) && i + 1 < json.Length && char.IsLowSurrogate(json[i + 1]))
                {
                    i++;
                }
                else
                {
                    Replace(i, 1, ref repaired);
                }

                continue;
            }

            if (c != '\\' || i + 1 >= json.Length)
            {
                continue;
            }

            if (json[i + 1] != 'u' || !TryHex4(json, i + 2, out var unit))
            {
                i++; // another escape (\\, \", \n...) or a malformed one: skip its second character
                continue;
            }

            if (!char.IsSurrogate(unit))
            {
                i += 5;
            }
            else if (char.IsHighSurrogate(unit) && i + 11 < json.Length && json[i + 6] == '\\' && json[i + 7] == 'u'
                && TryHex4(json, i + 8, out var low) && char.IsLowSurrogate(low))
            {
                i += 11;
            }
            else
            {
                Replace(i, 6, ref repaired);
                i += 5;
            }
        }

        return result is null ? json : result.Append(json, copied, json.Length - copied).ToString();
    }

    private static bool TryHex4(string text, int start, out char value)
    {
        value = '\0';
        if (start + 4 > text.Length)
        {
            return false;
        }

        var code = 0;
        for (var k = start; k < start + 4; k++)
        {
            var digit = HexValue(text[k]);
            if (digit < 0)
            {
                return false;
            }

            code = (code << 4) | digit;
        }

        value = (char)code;
        return true;
    }

    private static int HexValue(char c) => c switch
    {
        >= '0' and <= '9' => c - '0',
        >= 'a' and <= 'f' => c - 'a' + 10,
        >= 'A' and <= 'F' => c - 'A' + 10,
        _ => -1,
    };

    private static DsmException Decoding(string detail) =>
        new(DsmErrorKind.Decoding, "The NAS response could not be read: " + detail) { Detail = detail };

    private static DsmErrorBody ParseError(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty("code", out var code) || code.ValueKind != JsonValueKind.Number || !code.TryGetInt32(out var codeValue))
        {
            throw Decoding("malformed 'error.code'");
        }

        List<DsmErrorDetail>? details = null;
        if (e.TryGetProperty("errors", out var errors) && errors.ValueKind != JsonValueKind.Null)
        {
            details = new List<DsmErrorDetail>();
            if (errors.ValueKind == JsonValueKind.Array)
            {
                details.AddRange(errors.EnumerateArray().Select(ParseDetail));
            }
            else
            {
                // DSM sends a bare dictionary for some APIs.
                details.Add(ParseDetail(errors));
            }
        }

        return new DsmErrorBody(codeValue, details);
    }

    private static DsmErrorDetail ParseDetail(JsonElement d)
    {
        if (d.ValueKind != JsonValueKind.Object)
        {
            throw Decoding("malformed 'error.errors' entry");
        }

        return new DsmErrorDetail(
            OptionalInt(d, "code"),
            OptionalString(d, "path"),
            OptionalString(d, "name"),
            OptionalString(d, "id"),
            OptionalString(d, "reason"),
            OptionalString(d, "message"));
    }

    private static int? OptionalInt(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : throw Decoding($"'{name}' is not an integer");
    }

    private static string? OptionalString(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : throw Decoding($"'{name}' is not a string");
    }

    /// <summary>DSM common codes that end the session for every API: 106 timeout, 107 duplicate login, 119 SID not found.</summary>
    public static bool IsSessionEndCode(int code) => code is 106 or 107 or 119;

    /// <summary>
    /// Maps a failed envelope to an exception. Precedence: a global session end (106/107/119) first, because
    /// it invalidates every later request; then per-item failures; then the plain code. Every entry of <c>error.errors</c> is kept in
    /// <see cref="DsmException.ItemErrors"/> whichever kind wins; <see cref="DsmException.Item"/>/<see cref="DsmException.ItemCode"/>
    /// describe the first failed item.
    /// </summary>
    public static DsmException MapError(DsmErrorBody? body)
    {
        if (body is null)
        {
            return new DsmException(DsmErrorKind.InvalidResponse, "Unexpected response from the NAS.");
        }

        var details = body.Errors ?? [];
        if (IsSessionEndCode(body.Code))
        {
            return new DsmException(DsmErrorKind.SessionExpired, "The session has expired.") { Code = body.Code, ItemErrors = details };
        }

        var failures = details.Where(d => d.Code is { } c && (d.Identity is not null || c != body.Code)).ToList();
        if (failures.Count > 0)
        {
            var first = failures[0];
            var more = failures.Count > 1 ? $" and {failures.Count - 1} more item(s)" : string.Empty;
            return new DsmException(DsmErrorKind.ItemOperationFailed, $"Operation failed (code {body.Code}, item code {first.Code}{more}).")
            {
                Code = body.Code,
                ItemCode = first.Code,
                Item = first.Identity,
                ItemErrors = details,
            };
        }

        return body.Code == 105
            ? new DsmException(DsmErrorKind.PermissionDenied, "Permission denied.") { Code = 105, ItemErrors = details }
            : new DsmException(DsmErrorKind.ApiError, $"NAS error (code {DsmException.CodeText(body.Code)}).")
            {
                Code = body.Code,
                Detail = details.FirstOrDefault()?.Explanation,
                ItemErrors = details,
            };
    }

    /// <summary>Returns "data" or throws the mapped error when the call failed or carries no data.</summary>
    public JsonElement RequireData()
    {
        if (!Success || Data is null)
        {
            throw MapError(Error);
        }

        return Data.Value;
    }

    public void RequireSuccess()
    {
        if (!Success)
        {
            throw MapError(Error);
        }
    }
}
