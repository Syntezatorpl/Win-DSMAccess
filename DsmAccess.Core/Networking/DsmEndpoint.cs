using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace DsmAccess.Core.Networking;

/// <summary>
/// A direct DSM endpoint (scheme, host, port). Mirrors DSMEndpoint of the macOS app. The host is canonical: trimmed, without
/// IPv6 brackets, IPv6 literals in their standard text form, internationalized names in their ASCII (punycode) form and lower case.
/// Record equality, the profile identity and both store keys therefore use one rule: "NAS.Local" and "nas.local" are the same endpoint.
/// </summary>
public sealed record DsmEndpoint(bool UseHttps, string Host, int Port)
{
    public const int DefaultHttpsPort = 5001;

    private readonly string _host = CanonicalHost(Host);

    /// <summary>Canonical host name or address (see the type remarks).</summary>
    public string Host
    {
        get => _host;
        init => _host = CanonicalHost(value);
    }

    public string Scheme => UseHttps ? "https" : "http";

    /// <summary>Key of a pinned certificate: "host:port" (canonical host, no scheme, no account).</summary>
    public string TrustStoreKey => string.Create(CultureInfo.InvariantCulture, $"{Host}:{Port}");

    /// <summary>Key of per-account secrets: "account@scheme://host:port".</summary>
    public string CredentialStoreKey(string account) =>
        string.Create(CultureInfo.InvariantCulture, $"{account}@{Scheme}://{Host}:{Port}");


    /// <summary>Host formatted for use inside a URI (IPv6 literals get brackets).</summary>
    public string UriHost => Host.Contains(':') ? $"[{Host}]" : Host;

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Scheme}://{UriHost}:{Port}");

    /// <summary>The canonical form of a host; see the type remarks. Unconvertible names keep their lower-case text.</summary>
    public static string CanonicalHost(string host)
    {
        ArgumentNullException.ThrowIfNull(host);
        var text = Security.HostNames.WithoutBrackets(host.Trim());

        if (text.Contains(':'))
        {
            // Only IPv6 literals contain a colon; "0:0::1" and "::1" are the same address. The zone ("%eth0") is kept as text because
            // IPAddress drops a non-numeric zone. IPv4 text is left alone: IPAddress.Parse also accepts forms such as "1" or "010.1"
            // that a user would not mean as an address.
            var percent = text.IndexOf('%');
            var address = percent >= 0 ? text[..percent] : text;
            var zone = percent >= 0 ? text[percent..] : string.Empty;
            return IPAddress.TryParse(address, out var parsed) && parsed.AddressFamily == AddressFamily.InterNetworkV6
                ? (parsed.ToString() + zone).ToLowerInvariant()
                : text.ToLowerInvariant();
        }

        // DNS names: the same A-label form the certificate check uses (HostNames.ToAscii); text that is not a valid name keeps its
        // lower-case form and fails later with a clear network error.
        return text.Any(c => c > 0x7F) ? Security.HostNames.ToAscii(text) ?? text.ToLowerInvariant() : text.ToLowerInvariant();
    }
}
