using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace DsmAccess.Core.Networking;

public enum AddressParseError
{
    None,
    Empty,
    InvalidScheme,
    InvalidHost,
    InvalidPort,
    InvalidQuickConnectId,
    UserInfoNotAllowed,
}

public readonly record struct AddressParseResult(NasConnectionTarget? Target, AddressParseError Error)
{
    public bool IsSuccess => Target is not null;

    public static AddressParseResult Ok(NasConnectionTarget target) => new(target, AddressParseError.None);
    public static AddressParseResult Fail(AddressParseError error) => new(null, error);
}

/// <summary>
/// Parses the single address field of the login form:
/// bare host/IP -> https:5001, https URL without port -> 443, explicit port honoured, "qc:id" -> QuickConnect.
/// </summary>
public static partial class AddressParser
{
    private const string QuickConnectPrefix = "qc:";

    public static AddressParseResult Parse(string? input)
    {
        var text = input?.Trim() ?? string.Empty;
        if (text.Length == 0)
        {
            return AddressParseResult.Fail(AddressParseError.Empty);
        }

        if (text.StartsWith(QuickConnectPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return ParseQuickConnect(text[QuickConnectPrefix.Length..]);
        }

        var schemeSeparator = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeSeparator >= 0)
        {
            return ParseUrl(text, schemeSeparator);
        }

        if (text.StartsWith("quickconnect.to/", StringComparison.OrdinalIgnoreCase))
        {
            return ParseQuickConnect(FirstPathSegment(text["quickconnect.to/".Length..]));
        }

        return ParseAuthority(text, useHttps: true, defaultPort: DsmEndpoint.DefaultHttpsPort);
    }

    private static AddressParseResult ParseQuickConnect(string rawId)
    {
        var id = rawId.Trim();
        return QuickConnectIdentifier.IsValid(id)
            ? AddressParseResult.Ok(NasConnectionTarget.QuickConnect(id))
            : AddressParseResult.Fail(AddressParseError.InvalidQuickConnectId);
    }

    private static AddressParseResult ParseUrl(string text, int schemeSeparator)
    {
        var scheme = text[..schemeSeparator];
        bool useHttps;
        if (scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            useHttps = true;
        }
        else if (scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
        {
            useHttps = false;
        }
        else
        {
            return AddressParseResult.Fail(AddressParseError.InvalidScheme);
        }

        var rest = text[(schemeSeparator + 3)..];

        // Optional convenience form: https://quickconnect.to/<id>
        var slash = rest.IndexOfAny(['/', '?', '#']);
        var authorityOnly = slash >= 0 ? rest[..slash] : rest;
        if (authorityOnly.Equals("quickconnect.to", StringComparison.OrdinalIgnoreCase) && slash >= 0 && rest[slash] == '/')
        {
            return ParseQuickConnect(FirstPathSegment(rest[(slash + 1)..]));
        }

        return ParseAuthority(rest, useHttps, useHttps ? 443 : 80);
    }

    private static string FirstPathSegment(string path)
    {
        var end = path.IndexOfAny(['/', '?', '#']);
        return end >= 0 ? path[..end] : path;
    }

    /// <summary>Parses "host", "host:port", "[v6]", "[v6]:port" or a bare IPv6 literal; trailing path is ignored.</summary>
    private static AddressParseResult ParseAuthority(string text, bool useHttps, int defaultPort)
    {
        var end = text.IndexOfAny(['/', '?', '#']);
        var authority = (end >= 0 ? text[..end] : text).Trim();

        if (authority.Contains('@'))
        {
            return AddressParseResult.Fail(AddressParseError.UserInfoNotAllowed);
        }

        if (authority.Length == 0)
        {
            return AddressParseResult.Fail(AddressParseError.InvalidHost);
        }

        string host;
        string? portText = null;

        if (authority[0] == '[')
        {
            var close = authority.IndexOf(']');
            if (close < 0)
            {
                return AddressParseResult.Fail(AddressParseError.InvalidHost);
            }

            host = authority[1..close];
            var tail = authority[(close + 1)..];
            if (tail.Length > 0)
            {
                if (tail[0] != ':')
                {
                    return AddressParseResult.Fail(AddressParseError.InvalidHost);
                }

                portText = tail[1..];
            }

            if (!IPAddress.TryParse(host, out var v6) || v6.AddressFamily != System.Net.Sockets.AddressFamily.InterNetworkV6)
            {
                return AddressParseResult.Fail(AddressParseError.InvalidHost);
            }
        }
        else
        {
            var colons = authority.Count(c => c == ':');
            if (colons == 0)
            {
                host = authority;
            }
            else if (colons == 1)
            {
                var idx = authority.IndexOf(':');
                host = authority[..idx];
                portText = authority[(idx + 1)..];
            }
            else
            {
                host = authority;
                if (!IPAddress.TryParse(host, out _))
                {
                    return AddressParseResult.Fail(AddressParseError.InvalidHost);
                }
            }
        }

        if (!IsValidHost(host))
        {
            return AddressParseResult.Fail(AddressParseError.InvalidHost);
        }

        var port = defaultPort;
        if (portText is not null && !TryParsePort(portText, out port))
        {
            return AddressParseResult.Fail(AddressParseError.InvalidPort);
        }

        return AddressParseResult.Ok(NasConnectionTarget.Direct(new DsmEndpoint(useHttps, host, port)));
    }

    /// <summary>Parses a TCP port; digits only, 1..65535.</summary>
    public static bool TryParsePort(string? text, out int port)
    {
        port = 0;
        if (text is { Length: > 0 and <= 5 }
            && int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var value)
            && value is >= 1 and <= 65535)
        {
            port = value;
            return true;
        }

        return false;
    }

    private static bool IsValidHost(string host) =>
        host.Length > 0 && host.Length <= 253 && !host.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || @"\@?#[]".Contains(c));
}

/// <summary>QuickConnect identifier validation.</summary>
public static partial class QuickConnectIdentifier
{
    [GeneratedRegex(@"^[A-Za-z](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex IdRegex();

    [GeneratedRegex(@"^[A-Za-z0-9](?:[A-Za-z0-9-]{0,61}[A-Za-z0-9])?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DnsLabelRegex();

    public static bool IsValid(string? id) => id is not null && IdRegex().IsMatch(id);

    public static bool IsDnsLabel(string? value) => value is not null && DnsLabelRegex().IsMatch(value);

    public static bool IsQuickConnectHost(string? host) =>
        host is not null
        && (host.EndsWith(".quickconnect.to", StringComparison.OrdinalIgnoreCase)
            || host.EndsWith(".quickconnect.cn", StringComparison.OrdinalIgnoreCase));
}
