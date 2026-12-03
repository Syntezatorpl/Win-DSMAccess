using System.Net;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Security;

/// <summary>
/// Uses the operating system TLS stack (SChannel) first. Windows 10 and Windows Server 2019 cannot speak TLS 1.3 as a client, yet
/// DSM can be set to accept TLS 1.3 only; when the system handshake fails for a protocol reason, the request is repeated over a
/// managed TLS 1.2/1.3 client (<see cref="ManagedTlsHandler"/>) and that choice is remembered for the connection.
/// <list type="bullet">
/// <item>Certificate rules are identical on both paths (<see cref="TlsPeerValidator"/> for the real peer, server-authentication purpose,
/// no revocation check); a certificate verdict never triggers the fallback: it travels in the <see cref="CertificateRejectedException"/>.</item>
/// <item>The fallback decision uses error metadata only (<see cref="TlsFallbackClassifier"/>), never the localized message text.</item>
/// <item>Neither path follows redirects (<see cref="Networking.SafeRedirectHandler"/> above decides).</item>
/// <item>Both paths share the primary handler's cookie container; the managed path refuses targets the primary path reaches through a
/// proxy (<see cref="ManagedTlsUnavailableException"/>) instead of connecting around the proxy or doing TLS with the proxy.</item>
/// <item>Plain http requests always use the primary handler.</item>
/// </list>
/// </summary>
public sealed class AdaptiveTlsHandler : HttpMessageHandler
{
    private readonly HttpMessageInvoker _primary;
    private readonly HttpMessageInvoker _fallback;
    private volatile bool _useFallback;

    public AdaptiveTlsHandler(HttpMessageHandler primary, ServerTrustPolicy? policy)
        : this(new HttpMessageInvoker(primary, disposeHandler: true), new ManagedTlsHandler(policy, CookiesOf(primary), ProxyOf(primary)))
    {
    }

    private AdaptiveTlsHandler(HttpMessageInvoker primary, HttpMessageHandler fallback)
    {
        _primary = primary;
        _fallback = new HttpMessageInvoker(fallback, disposeHandler: true);
    }

    /// <summary>Test seam: any fallback handler.</summary>
    internal static AdaptiveTlsHandler WithFallback(HttpMessageHandler primary, HttpMessageHandler fallback) =>
        new(new HttpMessageInvoker(primary, disposeHandler: true), fallback);

    /// <summary>True once the system TLS stack failed for a protocol reason and the managed client took over.</summary>
    public bool UsesManagedTls => _useFallback;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!IsHttps(request))
        {
            return await _primary.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        if (_useFallback)
        {
            return await _fallback.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }

        try
        {
            return await _primary.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (TlsFallbackClassifier.IsTlsProtocolFailure(ex))
        {
            // The handshake failed before any request data was written, so repeating the request is safe.
            try
            {
                var response = await _fallback.SendAsync(request, cancellationToken).ConfigureAwait(false);
                _useFallback = true;
                return response;
            }
            catch (HttpRequestException fallbackError)
            {
                if (CertificateRejectedException.Find(fallbackError) is not null)
                {
                    throw; // an untrusted certificate of this attempt: the caller may ask the user, then retries
                }

                throw new HttpRequestException(
                    $"{DsmException.Chain(ex)} | TLS 1.3 fallback: {DsmException.Chain(fallbackError)}", fallbackError);
            }
        }
    }

    private static bool IsHttps(HttpRequestMessage request) =>
        request.RequestUri?.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>The cookie container of the system path, so a session cookie survives the switch in either direction.</summary>
    internal static CookieContainer? CookiesOf(HttpMessageHandler primary) => primary switch
    {
        HttpClientHandler { UseCookies: true } handler => handler.CookieContainer,
        SocketsHttpHandler { UseCookies: true } handler => handler.CookieContainer,
        _ => null,
    };

    /// <summary>The proxy the system path uses (null: it connects directly). Unknown handlers are assumed to use the system proxy.</summary>
    internal static IWebProxy? ProxyOf(HttpMessageHandler primary) => primary switch
    {
        HttpClientHandler handler => handler.UseProxy ? handler.Proxy ?? HttpClient.DefaultProxy : null,
        SocketsHttpHandler handler => handler.UseProxy ? handler.Proxy ?? HttpClient.DefaultProxy : null,
        _ => HttpClient.DefaultProxy,
    };

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _primary.Dispose();
            _fallback.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Decides from error metadata (stage and exception type, never message text) whether the managed TLS client may retry.</summary>
internal static class TlsFallbackClassifier
{
    /// <summary>
    /// True only for a failed TLS handshake while establishing the connection (<see cref="HttpRequestError.SecureConnectionError"/>) that
    /// the TLS layer itself refused (<see cref="AuthenticationException"/>), and that is not a certificate verdict. Connection, proxy, name
    /// resolution and transport errors, end of stream during the handshake and anything after the handshake are not retried.
    /// Works for HttpClient and ClientWebSocket (whose WebSocketException wraps the HttpRequestException).
    /// </summary>
    public static bool IsTlsProtocolFailure(Exception error)
    {
        if (CertificateRejectedException.Find(error) is not null)
        {
            return false;
        }

        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is HttpRequestException http)
            {
                if (http.HttpRequestError != HttpRequestError.SecureConnectionError)
                {
                    return false;
                }

                for (var inner = http.InnerException; inner is not null; inner = inner.InnerException)
                {
                    if (inner is AuthenticationException)
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        return false;
    }
}

/// <summary>
/// HTTP over the managed (BouncyCastle) TLS 1.2/1.3 client of <see cref="ManagedTlsConnector"/>. HTTPS requests are sent as plain HTTP
/// requests over a connection that this class has already wrapped in TLS, so SocketsHttpHandler does no TLS of its own; the connect
/// callback always connects to the request's own host and port (no proxy), and plain http requests are refused.
/// Lifetime: every TCP connect and handshake is bounded by the handshake timeout and the caller's token, reads and writes use the
/// caller's token, and disposing the handler aborts every connection it opened.
/// </summary>
public sealed class ManagedTlsHandler : HttpMessageHandler
{
    private readonly HttpMessageInvoker _invoker;
    private readonly ServerTrustPolicy? _policy;
    private readonly CookieContainer _cookies;
    private readonly IWebProxy? _proxy;
    private readonly TimeSpan _handshakeTimeout;

    /// <summary>Own cookie container; refuses targets the system proxy settings would route through a proxy.</summary>
    public ManagedTlsHandler(ServerTrustPolicy? policy)
        : this(policy, null, HttpClient.DefaultProxy)
    {
    }

    /// <param name="cookies">Container shared with the system path; null for an own one.</param>
    /// <param name="proxy">The system path's proxy; a request it would send through a proxy is refused here.</param>
    /// <param name="handshakeTimeout">Bound for TCP connect plus TLS handshake (default <see cref="ManagedTlsConnector.DefaultHandshakeTimeout"/>).</param>
    internal ManagedTlsHandler(ServerTrustPolicy? policy, CookieContainer? cookies, IWebProxy? proxy, TimeSpan? handshakeTimeout = null)
    {
        _policy = policy;
        _cookies = cookies ?? new CookieContainer();
        _proxy = proxy;
        _handshakeTimeout = handshakeTimeout ?? ManagedTlsConnector.DefaultHandshakeTimeout;
        _invoker = new HttpMessageInvoker(new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            UseProxy = false, // the connect callback goes to the request's own host; proxied targets are refused in SendCoreAsync
            ConnectCallback = ConnectAsync,
        }, disposeHandler: true);
    }

    /// <summary>The live connections of this handler and their resources (test measurements).</summary>
    internal ManagedTlsConnectionSet Connections { get; } = new();

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        SendCoreAsync(request, cancellationToken);

    internal async Task<HttpResponseMessage> SendCoreAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var original = request.RequestUri ?? throw new InvalidOperationException("The request has no URI.");
        if (!original.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The managed TLS handler only sends https requests.");
        }

        if (ProxyRouting.Applies(_proxy, original))
        {
            throw new ManagedTlsUnavailableException(
                ManagedTlsUnavailableReason.ProxyNotSupported,
                $"{original.Scheme}://{original.Authority} is reached through a proxy; the managed TLS 1.3 client connects only directly and does not tunnel through proxies.");
        }

        request.RequestUri = new UriBuilder(original) { Scheme = Uri.UriSchemeHttp }.Uri;
        request.Headers.Host = original.Authority; // as for https: the default port is not repeated
        var cookieHeader = _cookies.GetCookieHeader(original);
        if (cookieHeader.Length > 0)
        {
            request.Headers.Remove("Cookie");
            request.Headers.TryAddWithoutValidation("Cookie", cookieHeader);
        }

        try
        {
            var response = await _invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (response.Headers.TryGetValues("Set-Cookie", out var setCookies))
            {
                foreach (var value in setCookies)
                {
                    try
                    {
                        _cookies.SetCookies(original, value);
                    }
                    catch (CookieException)
                    {
                        // A malformed cookie is ignored; the API session travels in _sid / SynoToken anyway.
                    }
                }
            }

            return response;
        }
        finally
        {
            request.RequestUri = original;
        }
    }

    private ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancellationToken) =>
        ManagedTlsConnector.ConnectAsync(
            context.DnsEndPoint.Host, context.DnsEndPoint.Port, _policy, Connections, null, _handshakeTimeout, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Connections.AbortAll();
            _invoker.Dispose();
        }

        base.Dispose(disposing);
    }
}

/// <summary>
/// RFC 6125 host name check for a leaf certificate: IP literals (with or without IPv6 brackets) only against IP SAN entries; DNS names
/// compared in A-label form (IDN), case-insensitively, without a trailing dot; a wildcard only as the whole left-most label and only with
/// at least two labels after it; the subject CN only when the certificate has no SAN extension.
/// </summary>
internal static class CertificateHostName
{
    public static bool Matches(X509Certificate2 certificate, string host)
    {
        var san = certificate.Extensions.OfType<X509SubjectAlternativeNameExtension>().FirstOrDefault();
        if (HostNames.AsAddress(host) is { } address)
        {
            return san is not null && san.EnumerateIPAddresses().Any(a => SameAddress(a, address));
        }

        if (HostNames.ToAscii(host) is not { } name)
        {
            return false;
        }

        var presented = san is null
            ? [certificate.GetNameInfo(X509NameType.DnsName, forIssuer: false)] // without SAN: the subject CN
            : san.EnumerateDnsNames().ToList();
        return presented.Any(pattern => !string.IsNullOrEmpty(pattern) && MatchesName(pattern, name));
    }

    private static bool SameAddress(IPAddress presented, IPAddress host) =>
        presented.AddressFamily == host.AddressFamily && presented.GetAddressBytes().AsSpan().SequenceEqual(host.GetAddressBytes()); // scope id ignored

    private static bool MatchesName(string pattern, string asciiHost)
    {
        if (pattern.Any(c => c > 0x7F))
        {
            return false; // dNSName is IA5String: a U-label in a certificate is malformed
        }

        var normalized = (pattern.EndsWith('.') ? pattern[..^1] : pattern).ToLowerInvariant();
        if (!normalized.StartsWith("*.", StringComparison.Ordinal))
        {
            return !normalized.Contains('*') && string.Equals(normalized, asciiHost, StringComparison.Ordinal);
        }

        var suffix = normalized[1..]; // ".example.com"
        if (suffix.Count(c => c == '.') < 2 || suffix.Contains('*'))
        {
            return false; // "*.com" or a second wildcard
        }

        var dot = asciiHost.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && string.Equals(asciiHost[dot..], suffix, StringComparison.Ordinal);
    }
}
