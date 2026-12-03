using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DsmAccess.Core.Security;

namespace DsmAccess.Core.Networking;

public enum QuickConnectErrorKind
{
    InvalidId,
    UnknownId,
    NasUnavailable,
    ServiceUnavailable,
    RelayDisabled,
    SecureRouteUnavailable,
    InvalidResponse,
    Server,
    Network,
}

public sealed class QuickConnectException : Exception
{
    public QuickConnectException(QuickConnectErrorKind kind, string? message = null, int? code = null, Exception? inner = null, string? details = null)
        : base(message ?? kind.ToString(), inner)
    {
        Kind = kind;
        Code = code;
        Details = details;
    }

    /// <summary>Technical, non-secret reason per probed route (host:port and why it was rejected), for diagnostics.</summary>
    public string? Details { get; }

    public QuickConnectErrorKind Kind { get; }
    public int? Code { get; }
}

public enum QuickConnectRouteKind
{
    SmartDns,
    Relay,
}

public sealed record QuickConnectRoute(DsmEndpoint Endpoint, QuickConnectRouteKind Kind);

/// <summary>
/// Resolves a QuickConnect ID to a verified HTTPS endpoint. No credentials are ever sent here.
/// Every candidate must pass the "request address restriction": it has to prove it is the requested NAS through the
/// pingpong "ezid" check, with the same origin after redirects, before the caller may transmit credentials.
/// </summary>
public sealed class QuickConnectResolver : IDisposable
{
    public const string GlobalControlHost = "global.quickconnect.to";
    public const string DefaultPingPath = "/webman/pingpong.cgi?action=cors&quickconnect=true";
    public static readonly TimeSpan InfoTimeout = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan TunnelTimeout = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Largest pingpong answer read into memory; the real one is a few dozen bytes.</summary>
    public const long MaxPingBytes = 64 * 1024;

    /// <summary>Largest control-server answer read into memory.</summary>
    public const long MaxControlBytes = 1024 * 1024;

    private const int MaxSmartDnsHosts = 8;

    private readonly HttpClient _http;

    /// <param name="handler">Network handler (tests); always placed below a <see cref="SafeRedirectHandler"/>.</param>
    public QuickConnectResolver(HttpMessageHandler? handler = null)
    {
        // Own client with system TLS validation only (no pin, no prompt): an invalid certificate on a QuickConnect host fails that probe.
        // Redirects: the handlers below never follow them; the gate refuses every hop of a control POST and allows only
        // same-origin GET hops for a probe, decided before the hop is sent.
        _http = new HttpClient(new SafeRedirectHandler(handler ?? CreateDefaultHandler()), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
    }

    /// <summary>System TLS (managed TLS 1.3 fallback) with system certificate validation only and auto-redirect off on both paths.</summary>
    internal static HttpMessageHandler CreateDefaultHandler() => new AdaptiveTlsHandler(new PinningHttpClientHandler(null), null);

    public static bool IsValid(string? id) => QuickConnectIdentifier.IsValid(id);

    public void Dispose() => _http.Dispose();

    public async Task<QuickConnectRoute> ResolveAsync(string proposedId, CancellationToken cancellationToken = default)
    {
        var id = proposedId?.Trim() ?? string.Empty;
        if (!IsValid(id))
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidId);
        }

        var initial = Validated(await ControlAsync("get_server_info", id, new Uri($"https://{GlobalControlHost}/Serv.php"), InfoTimeout, cancellationToken)
            .ConfigureAwait(false));

        var trail = new List<string>();
        var direct = await FirstReachableSmartDnsRouteAsync(initial, trail, cancellationToken).ConfigureAwait(false);
        if (direct is not null)
        {
            return direct;
        }

        return await ResolveRelayAsync(id, initial, trail, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- SmartDNS

    private async Task<QuickConnectRoute?> FirstReachableSmartDnsRouteAsync(ControlResponse initial, List<string> trail, CancellationToken cancellationToken)
    {
        if (initial.Service is null || initial.SmartDns is null)
        {
            return null;
        }

        var ports = new[] { initial.Service.Port, initial.Service.ExtPort }.Where(p => p is >= 1 and <= 65535).Distinct().ToList();
        var hosts = initial.SmartDns.Lan.Concat(initial.SmartDns.Lanv6)
            .Concat(initial.SmartDns.Host is null ? [] : [initial.SmartDns.Host])
            .Where(QuickConnectIdentifier.IsQuickConnectHost)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSmartDnsHosts)
            .ToList();

        foreach (var host in hosts)
        {
            foreach (var port in ports)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var endpoint = new DsmEndpoint(true, host, port);
                if (await VerifiesAsync(endpoint, initial, trail, cancellationToken).ConfigureAwait(false))
                {
                    return new QuickConnectRoute(endpoint, QuickConnectRouteKind.SmartDns);
                }
            }
        }

        return null;
    }

    // ---------------------------------------------------------------- relay

    private async Task<QuickConnectRoute> ResolveRelayAsync(string id, ControlResponse initial, List<string> trail, CancellationToken cancellationToken)
    {
        var controlHost = initial.Env?.ControlHost;
        if (controlHost is null || !QuickConnectIdentifier.IsQuickConnectHost(controlHost))
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse);
        }

        var tunnel = Validated(await ControlAsync("request_tunnel", id, new Uri($"https://{controlHost}/Serv.php"), TunnelTimeout, cancellationToken)
            .ConfigureAwait(false));

        if (tunnel.Service is not { } service
            || string.IsNullOrEmpty(service.RelayIp)
            || service.RelayPort is not (>= 1 and <= 65535)
            || tunnel.Env is not { } env)
        {
            throw new QuickConnectException(QuickConnectErrorKind.SecureRouteUnavailable);
        }

        // Candidates in preference order. relay_dn comes first (it is what the control server announces) but some relays serve a
        // certificate that cannot match it (for example "*.re.cs.quickconnect.to" for "synr-fr1.<id>.direct.quickconnect.to").
        // The historical "<id>.<region>.quickconnect.<tld>" name is therefore a verified fallback: every candidate still has to
        // present a system-trusted certificate for its own name and prove through the pingpong ezid that it is the requested NAS.
        var candidates = new List<string>();
        if (service.RelayDn is { } relayDn && QuickConnectIdentifier.IsQuickConnectHost(relayDn))
        {
            candidates.Add(relayDn);
        }

        if (QuickConnectIdentifier.IsValid(id) && QuickConnectIdentifier.IsDnsLabel(env.RelayRegion))
        {
            var suffix = env.ControlHost.EndsWith(".quickconnect.to", StringComparison.OrdinalIgnoreCase) ? "to"
                : env.ControlHost.EndsWith(".quickconnect.cn", StringComparison.OrdinalIgnoreCase) ? "cn"
                : null;
            if (suffix is not null)
            {
                var historical = $"{id}.{env.RelayRegion}.quickconnect.{suffix}";
                if (!candidates.Contains(historical, StringComparer.OrdinalIgnoreCase))
                {
                    candidates.Add(historical);
                }
            }
        }

        if (candidates.Count == 0)
        {
            throw new QuickConnectException(QuickConnectErrorKind.SecureRouteUnavailable);
        }

        // relay_ip and relay_port are presence checks only; they are never contacted.
        foreach (var candidate in candidates)
        {
            var endpoint = new DsmEndpoint(true, candidate, 443);
            if (await VerifiesAsync(endpoint, tunnel, trail, cancellationToken).ConfigureAwait(false))
            {
                return new QuickConnectRoute(endpoint, QuickConnectRouteKind.Relay);
            }
        }

        throw new QuickConnectException(QuickConnectErrorKind.SecureRouteUnavailable, details: string.Join("; ", trail));
    }


    // ---------------------------------------------------------------- request address restriction

    private async Task<bool> VerifiesAsync(DsmEndpoint endpoint, ControlResponse response, List<string> trail, CancellationToken cancellationToken)
    {
        var serverId = response.Server?.ServerId;
        if (!QuickConnectIdentifier.IsDnsLabel(serverId) || BuildPingUri(endpoint, response.Server!.PingpongPath) is not { } pingUri)
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse);
        }

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(PingTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, pingUri);
            using var reply = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            if (SafeRedirectHandler.GetRefusal(reply) is { } refusal)
            {
                trail.Add($"{endpoint.Host}:{endpoint.Port} HTTP {refusal.StatusCode} redirect to {refusal.TargetOrigin ?? "(invalid)"} refused ({refusal.Reason})");
                return false;
            }

            if (!reply.IsSuccessStatusCode)
            {
                trail.Add($"{endpoint.Host}:{endpoint.Port} HTTP {(int)reply.StatusCode}");
                return false;
            }

            if (!HasSameOrigin(reply.RequestMessage?.RequestUri ?? pingUri, endpoint))
            {
                trail.Add($"{endpoint.Host}:{endpoint.Port} redirected to {reply.RequestMessage?.RequestUri?.Host}:{reply.RequestMessage?.RequestUri?.Port}");
                return false;
            }

            var body = await DsmTransport.ReadBoundedAsync(reply.Content, MaxPingBytes, linked.Token).ConfigureAwait(false);
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.ValueKind != JsonValueKind.Object
                || !document.RootElement.TryGetProperty("ezid", out var ezid)
                || ezid.ValueKind != JsonValueKind.String)
            {
                trail.Add($"{endpoint.Host}:{endpoint.Port} reply without ezid");
                return false;
            }

            var expected = Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(serverId!))).ToLowerInvariant();
            if (string.Equals(ezid.GetString(), expected, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            trail.Add($"{endpoint.Host}:{endpoint.Port} ezid does not match");
            return false;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or DsmException { Kind: DsmErrorKind.ResponseTooLarge })
        {
            trail.Add($"{endpoint.Host}:{endpoint.Port} {DsmException.Chain(ex)}");
            return false;
        }
    }

    private static Uri? BuildPingUri(DsmEndpoint endpoint, string? pingPath)
    {
        var path = pingPath ?? DefaultPingPath;
        if (!path.StartsWith('/') || path.StartsWith("//", StringComparison.Ordinal) || path.Contains("://", StringComparison.Ordinal))
        {
            return null;
        }

        return Uri.TryCreate($"https://{endpoint.UriHost}:{endpoint.Port.ToString(CultureInfo.InvariantCulture)}{path}", UriKind.Absolute, out var uri)
            ? uri
            : null;
    }

    private static bool HasSameOrigin(Uri finalUri, DsmEndpoint endpoint) =>
        string.Equals(finalUri.Scheme, endpoint.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(finalUri.DnsSafeHost, endpoint.Host, StringComparison.OrdinalIgnoreCase)
        && finalUri.Port == endpoint.Port;

    // ---------------------------------------------------------------- control channel

    private async Task<List<ControlResponse>> ControlAsync(
        string command, string serverId, Uri url, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var body = JsonSerializer.Serialize(new[]
        {
            new Dictionary<string, object>
            {
                ["version"] = 1,
                ["command"] = command,
                ["stop_when_error"] = false,
                ["stop_when_success"] = command == "request_tunnel",
                ["id"] = "mainapp_https",
                ["serverID"] = serverId,
                ["is_gofile"] = false,
                ["path"] = "/",
            },
        });

        try
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            linked.CancelAfter(timeout);
            using var request = new HttpRequestMessage(HttpMethod.Post, url)
            {
                // Historical web-portal content type; the body is JSON.
                Content = new StringContent(body, Encoding.UTF8, "application/x-www-form-urlencoded"),
            };
            request.Headers.Accept.ParseAdd("application/json");

            using var reply = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, linked.Token).ConfigureAwait(false);
            if (SafeRedirectHandler.GetRefusal(reply) is { } refusal)
            {
                // The control POST is never re-sent elsewhere: its redirect is refused before any hop.
                throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse,
                    details: $"{url.Host}: HTTP {refusal.StatusCode} redirect to {refusal.TargetOrigin ?? "(invalid)"} refused ({refusal.Reason})");
            }

            if (!reply.IsSuccessStatusCode)
            {
                throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse);
            }

            var bytes = await DsmTransport.ReadBoundedAsync(reply.Content, MaxControlBytes, linked.Token).ConfigureAwait(false);
            return ParseControlResponses(bytes);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.ResponseTooLarge)
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse, ex.Message, inner: ex);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException ex)
        {
            throw new QuickConnectException(QuickConnectErrorKind.Network, "Timed out.", inner: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new QuickConnectException(QuickConnectErrorKind.Network, ex.Message, inner: ex);
        }
    }

    /// <summary>First element with errno 0 and server/service/env; otherwise the first element's error.</summary>
    private static ControlResponse Validated(List<ControlResponse> responses)
    {
        var good = responses.FirstOrDefault(r => r.Errno == 0 && r.Server is not null && r.Service is not null && r.Env is not null);
        if (good is not null)
        {
            return good;
        }

        var first = responses.FirstOrDefault() ?? throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse);
        if (first.Errno == 0)
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse);
        }

        if (first.Errno == 19)
        {
            throw new QuickConnectException(QuickConnectErrorKind.RelayDisabled, code: 19);
        }

        throw first.Suberrno switch
        {
            0 => new QuickConnectException(QuickConnectErrorKind.NasUnavailable, code: first.Errno),
            1 => new QuickConnectException(QuickConnectErrorKind.UnknownId, code: first.Errno),
            3 => new QuickConnectException(QuickConnectErrorKind.ServiceUnavailable, code: first.Errno),
            _ => new QuickConnectException(QuickConnectErrorKind.Server, code: first.Errno),
        };
    }

    // ---------------------------------------------------------------- parsing

    private sealed record ServerInfo(string ServerId, string? PingpongPath);

    private sealed record ServiceInfo(int Port, int ExtPort, string? RelayIp, int? RelayPort, string? RelayDn);

    private sealed record EnvInfo(string ControlHost, string RelayRegion);

    private sealed record SmartDnsInfo(List<string> Lan, List<string> Lanv6, string? Host);

    private sealed record ControlResponse(int Errno, int? Suberrno, ServerInfo? Server, ServiceInfo? Service, EnvInfo? Env, SmartDnsInfo? SmartDns);

    private static List<ControlResponse> ParseControlResponses(byte[] bytes)
    {
        try
        {
            using var document = JsonDocument.Parse(bytes);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
            {
                throw Invalid();
            }

            return document.RootElement.EnumerateArray().Select(ParseControlResponse).ToList();
        }
        catch (JsonException ex)
        {
            throw new QuickConnectException(QuickConnectErrorKind.InvalidResponse, inner: ex);
        }
    }

    private static QuickConnectException Invalid() => new(QuickConnectErrorKind.InvalidResponse);

    private static ControlResponse ParseControlResponse(JsonElement e)
    {
        if (e.ValueKind != JsonValueKind.Object)
        {
            throw Invalid();
        }

        var errno = RequiredInt(e, "errno");
        var suberrno = OptionalInt(e, "suberrno");

        var server = OptionalObject(e, "server") is { } s ? new ServerInfo(RequiredString(s, "serverID"), OptionalString(s, "pingpong_path")) : null;
        var service = OptionalObject(e, "service") is { } v
            ? new ServiceInfo(RequiredInt(v, "port"), RequiredInt(v, "ext_port"), OptionalString(v, "relay_ip"), OptionalInt(v, "relay_port"), OptionalString(v, "relay_dn"))
            : null;
        var env = OptionalObject(e, "env") is { } n ? new EnvInfo(RequiredString(n, "control_host"), RequiredString(n, "relay_region")) : null;
        var dns = OptionalObject(e, "smartdns") is { } d
            ? new SmartDnsInfo(StringList(d, "lan"), StringList(d, "lanv6"), OptionalString(d, "host"))
            : null;

        return new ControlResponse(errno, suberrno, server, service, env, dns);
    }

    private static JsonElement? OptionalObject(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.Object ? v : throw Invalid();
    }

    private static int RequiredInt(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : throw Invalid();

    private static int? OptionalInt(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : throw Invalid();
    }

    private static string RequiredString(JsonElement o, string name) =>
        o.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString()! : throw Invalid();

    private static string? OptionalString(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return v.ValueKind == JsonValueKind.String ? v.GetString() : throw Invalid();
    }

    private static List<string> StringList(JsonElement o, string name)
    {
        if (!o.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null)
        {
            return [];
        }

        if (v.ValueKind != JsonValueKind.Array || v.EnumerateArray().Any(x => x.ValueKind != JsonValueKind.String))
        {
            throw Invalid();
        }

        return v.EnumerateArray().Select(x => x.GetString()!).ToList();
    }
}
