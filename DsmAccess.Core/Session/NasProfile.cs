using System.Text.Json;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Session;

/// <summary>
/// Saved NAS profile: non-secret metadata. The identity of a profile is (canonical target, exact account name),
/// the same key the secrets use. The profile does not copy the certificate pin (a copy would go stale after a later approval);
/// the pin is read from the store when needed, and a legacy <c>pinnedCertificateSha256</c> field is ignored.
/// </summary>
public sealed record NasProfile(
    Guid Id,
    string Name,
    NasConnectionTarget Connection,
    string Account,
    bool RemembersPassword)
{
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Connection.DefaultProfileName : Name.Trim();

    /// <summary>True when this profile has the identity (target, account): canonical target, ordinal account name.</summary>
    public bool Matches(NasConnectionTarget target, string account) =>
        Connection.Equals(target) && string.Equals(Account, account, StringComparison.Ordinal);

    public string ToJson()
    {
        var connection = new Dictionary<string, object?>();
        if (Connection.Kind == NasConnectionKind.Direct)
        {
            connection["kind"] = "direct";
            connection["useHTTPS"] = Connection.Endpoint!.UseHttps;
            connection["host"] = Connection.Endpoint.Host;
            connection["port"] = Connection.Endpoint.Port;
        }
        else
        {
            connection["kind"] = "quickConnect";
            connection["quickConnectID"] = Connection.QuickConnectId;
        }

        var root = new Dictionary<string, object?>
        {
            ["id"] = Id.ToString("D").ToUpperInvariant(),
            ["name"] = Name,
            ["connection"] = connection,
            ["account"] = Account,
            ["remembersPassword"] = RemembersPassword,
        };

        return JsonSerializer.Serialize(root);
    }

    /// <summary>Reads the current shape and the legacy flat shape {host, port, useHTTPS}. Returns null when unusable.</summary>
    public static NasProfile? TryParse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !Guid.TryParse(GetString(root, "id"), out var id)
                || GetString(root, "account") is not { } account)
            {
                return null;
            }

            var target = root.TryGetProperty("connection", out var connection) && connection.ValueKind == JsonValueKind.Object
                ? ParseConnection(connection)
                : ParseConnection(root);
            if (target is null)
            {
                return null;
            }

            var remembers = root.TryGetProperty("remembersPassword", out var r) && r.ValueKind == JsonValueKind.True;
            return new NasProfile(id, GetString(root, "name") ?? string.Empty, target, account, remembers);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static NasConnectionTarget? ParseConnection(JsonElement e)
    {
        if (GetString(e, "kind") == "quickConnect")
        {
            return GetString(e, "quickConnectID") is { } id && QuickConnectIdentifier.IsValid(id) ? NasConnectionTarget.QuickConnect(id) : null;
        }

        if (GetString(e, "host") is not { Length: > 0 } host
            || !e.TryGetProperty("port", out var portElement) || portElement.ValueKind != JsonValueKind.Number || !portElement.TryGetInt32(out var port) || port is < 1 or > 65535)
        {
            return null;
        }

        var useHttps = !e.TryGetProperty("useHTTPS", out var https) || https.ValueKind != JsonValueKind.False;
        return NasConnectionTarget.Direct(new DsmEndpoint(useHttps, host, port));
    }

    private static string? GetString(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
