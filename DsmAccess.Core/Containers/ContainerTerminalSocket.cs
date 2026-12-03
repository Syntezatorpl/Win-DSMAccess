using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;

namespace DsmAccess.Core.Containers;

/// <summary>A socket carries either the session list (monitor) or the I/O of one session (terminal); the role is fixed at "enter".</summary>
public enum TerminalRole { Monitor, Terminal }

public abstract record TerminalEvent;

public sealed record TerminalEntered(bool Accepted) : TerminalEvent;

public sealed record TerminalCreated(bool Accepted) : TerminalEvent;

public sealed record TerminalSessionInfo(string Id, string Title);

public sealed record TerminalSessions(IReadOnlyList<TerminalSessionInfo> Sessions) : TerminalEvent;

public sealed record TerminalAttached(int Code) : TerminalEvent;

public sealed record TerminalOutput(string Text) : TerminalEvent;

public sealed record TerminalRenamed(string Id, string Title) : TerminalEvent;

public sealed record TerminalClosed(int Code) : TerminalEvent;

public sealed record TerminalFailed(string Message) : TerminalEvent;

/// <summary>
/// The connection ended without a protocol <c>close</c> event: the NAS closed the WebSocket, or reading failed. A transport
/// end, distinct from the command exiting (<see cref="TerminalClosed"/>) and from the user closing the session.
/// </summary>
public sealed record TerminalDisconnected(string? Reason) : TerminalEvent;

/// <summary>An incoming message larger than <see cref="TerminalChannelLimits.MaxMessageBytes"/> was discarded unread.</summary>
public sealed record TerminalFrameDropped(long Bytes) : TerminalEvent;

/// <summary>The NAS refused the handshake for this address (it only accepts addresses it recognises as its own).</summary>
public sealed record TerminalAddressRefused(string Host) : TerminalEvent;

/// <summary>The TLS certificate of the real peer was refused; nothing (no cookie) was sent.</summary>
public sealed record TerminalCertificateRejected(CertificateRejection Rejection) : TerminalEvent;

/// <summary>The host is not an approved route of the connection; no connection was opened and no cookie was sent.</summary>
public sealed record TerminalRouteRefused(string Host) : TerminalEvent;

/// <summary>Result codes of the terminal protocol.</summary>
public static class TerminalCodes
{
    public const int ClientAttach = 1500;
    public const int ExecEnded = 1501;
    public const int Unknown = 1502;
    public const int AttachSucceeded = 1503;
    public const int AttachedElsewhere = 1504;
    public const int AttachFailed = 1505;
}

/// <summary>Parsing and building of the JSON-array frames of the Container Manager WebSocket.</summary>
public static class TerminalProtocol
{
    public static string Frame(string name, params object[] arguments)
    {
        var array = new JsonArray { name };
        foreach (var argument in arguments)
        {
            array.Add(argument switch
            {
                string s => JsonValue.Create(s),
                bool b => JsonValue.Create(b),
                int i => JsonValue.Create(i),
                _ => throw new ArgumentException("Unsupported frame argument."),
            });
        }

        return array.ToJsonString();
    }

    /// <summary>Returns null for anything that is not an array with a string first element, and for unknown events.</summary>
    public static TerminalEvent? Parse(string json)
    {
        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Array || root.GetArrayLength() == 0 || root[0].ValueKind != JsonValueKind.String)
            {
                return null;
            }

            var items = root.EnumerateArray().Skip(1).ToList();
            bool Flag(int i) => i < items.Count && items[i].ValueKind == JsonValueKind.True;
            int Code(int i) => i < items.Count && items[i].ValueKind == JsonValueKind.Number && items[i].TryGetInt32(out var c) ? c : TerminalCodes.Unknown;
            string? Text(int i) => i < items.Count && items[i].ValueKind == JsonValueKind.String ? items[i].GetString() : null;

            switch (root[0].GetString())
            {
                case "enter":
                    return new TerminalEntered(Flag(0));
                case "create":
                    return new TerminalCreated(Flag(0));
                case "list":
                    var flat = items.Count > 0 && items[0].ValueKind == JsonValueKind.Array
                        ? items[0].EnumerateArray().Select(e => e.ValueKind == JsonValueKind.String ? e.GetString() : null).OfType<string>().ToList()
                        : [];
                    var sessions = new List<TerminalSessionInfo>();
                    for (var i = 0; i + 1 < flat.Count; i += 2)
                    {
                        sessions.Add(new TerminalSessionInfo(flat[i], flat[i + 1]));
                    }

                    return new TerminalSessions(sessions);
                case "attach":
                    return new TerminalAttached(Code(0));
                case "data":
                    return Text(0) is { } data ? new TerminalOutput(data) : null;
                case "title":
                    return Text(0) is { } id && Text(1) is { } title ? new TerminalRenamed(id, title) : null;
                case "close":
                    return new TerminalClosed(Code(0));
                default:
                    return null;
            }
        }
    }

    /// <summary>
    /// "192-0-2-10.MY-NAS.direct.quickconnect.to" becomes "MY-NAS.direct.quickconnect.to"; null for any other host.
    /// Container Manager refuses the terminal from the local-route name, so this is the retry address.
    /// </summary>
    public static string? QuickConnectHostWithoutLocalPrefix(string host)
    {
        var labels = host.Split('.');
        if (labels.Length < 5)
        {
            return null;
        }

        var rest = string.Join('.', labels.Skip(1));
        if (!rest.EndsWith(".direct.quickconnect.to", StringComparison.OrdinalIgnoreCase)
            && !rest.EndsWith(".direct.quickconnect.cn", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var first = labels[0];
        return first.Length > 0 && first.All(c => char.IsAsciiDigit(c) || c == '-') && first.Contains('-') ? rest : null;
    }
}

/// <summary>The part of a terminal socket the session logic needs (replaced by a fake in tests).</summary>
public interface ITerminalSocket : IAsyncDisposable
{
    string Host { get; }

    /// <summary>Connects and sends <c>enter</c>; failures are reported as events. Every call returns the same task.</summary>
    Task StartAsync();

    /// <summary>Queues one frame on the socket's single send queue; never throws.</summary>
    Task<TerminalSendResult> SendAsync(string name, params object[] arguments);

    /// <summary>Idempotent and bounded: stops the start, the sends and the receive loop, then releases everything.</summary>
    Task CloseAsync();
}

/// <summary>
/// One WebSocket to <c>/docker/ws</c>. The session id travels as the cookie <c>id</c>, the Origin header is mandatory and carries the
/// lower-cased host. Trust and routes:
/// <list type="bullet">
/// <item>the host must be the connection host or its QuickConnect fallback; any other host is refused before connecting;</item>
/// <item>the certificate is checked by <see cref="TlsPeerValidator"/> for the host and port actually contacted, so a certificate exception
/// saved for the connection host never covers the fallback host (that one needs a certificate Windows trusts for its own name);</item>
/// <item>the socket has its own handler with redirects off, so the cookie only ever goes to the validated host and port;</item>
/// <item>when the system TLS stack fails the handshake for a protocol reason (Windows 10 has no TLS 1.3 client), the socket retries once
/// over the managed TLS client with the same certificate check for the same peer, never through a proxy.</item>
/// </list>
/// Lifecycle: <see cref="StartAsync"/> is one tracked task; once connected, all I/O runs through a
/// <see cref="TerminalFrameChannel"/> (one bounded send queue, one receive loop). <see cref="CloseAsync"/> cancels a connect still in
/// progress, waits for the start task, closes the channel and only then releases the handlers, the managed TLS connections and the
/// connect token. No event is reported after closing started.
/// </summary>
public sealed class ContainerTerminalSocket : ITerminalSocket
{
    /// <summary>Upper bound for waiting on a start that is being cancelled.</summary>
    private static readonly TimeSpan StartStopTimeout = TimeSpan.FromSeconds(2);

    private readonly DsmTransport _transport;
    private readonly string _container;
    private readonly TerminalRole _role;
    private readonly string _host;
    private readonly Action<TerminalEvent> _onEvent;
    private readonly TerminalChannelLimits _limits;
    private readonly object _socketLock = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly ManagedTlsConnectionSet _managedConnections = new();
    private ClientWebSocket _socket = new();
    private HttpMessageInvoker? _invoker;
    private HttpMessageInvoker? _managedInvoker;
    private TerminalFrameChannel? _channel;
    private Task? _startTask;
    private Task? _closeTask;
    private volatile bool _closing;

    public ContainerTerminalSocket(
        DsmTransport transport, string containerName, TerminalRole role, string? hostOverride, Action<TerminalEvent> onEvent,
        TerminalChannelLimits? limits = null)
    {
        _transport = transport;
        _container = containerName;
        _role = role;
        _host = (hostOverride ?? transport.Endpoint.Host).ToLowerInvariant();
        _onEvent = onEvent;
        _limits = limits ?? TerminalChannelLimits.Default;
    }

    public string Host => _host;

    /// <summary>Test seam: replaces only the TCP connect (DNS) step; TLS, the certificate check and the HTTP upgrade stay real.</summary>
    internal Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>? ConnectOverride { get; set; }

    /// <summary>True once the socket switched to the managed TLS client (the system handshake failed for a protocol reason).</summary>
    internal bool UsesManagedTls { get; private set; }

    /// <summary>The managed TLS connections of this socket (test measurements); closed with the socket.</summary>
    internal ManagedTlsConnectionSet ManagedConnections => _managedConnections;

    /// <summary>
    /// Route authorization: the terminal may use the connection host itself or, for a QuickConnect local-route name, the host without
    /// its local prefix. Nothing else, whatever the caller asks for.
    /// </summary>
    public static bool IsApprovedRoute(DsmEndpoint endpoint, string host)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        return string.Equals(host, endpoint.Host, StringComparison.OrdinalIgnoreCase)
            || (TerminalProtocol.QuickConnectHostWithoutLocalPrefix(endpoint.Host) is { } fallback
                && string.Equals(host, fallback, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The WebSocket URI and Origin header for <paramref name="host"/>. An HTTPS connection always gives <c>wss</c>; <c>ws</c> (session
    /// cookie in clear text) is only possible for a transport whose plain-HTTP endpoint the user explicitly accepted.
    /// </summary>
    /// <exception cref="DsmException"><see cref="DsmErrorKind.InsecureTransportRefused"/> for HTTP without consent;
    /// <see cref="DsmErrorKind.InvalidEndpoint"/> for a host that is not an approved route (<see cref="IsApprovedRoute"/>).</exception>
    public static (Uri Url, string Origin) BuildSocketAddress(DsmTransport transport, string host)
    {
        ArgumentNullException.ThrowIfNull(transport);
        var endpoint = transport.Endpoint;
        TransportSecurity.RequireAllowed(endpoint, transport.InsecureHttpConsent);
        if (!IsApprovedRoute(endpoint, host))
        {
            throw new DsmException(DsmErrorKind.InvalidEndpoint, "The terminal host is not an approved route of this connection.");
        }

        var lower = host.ToLowerInvariant();
        var uriHost = lower.Contains(':') && !lower.StartsWith('[') ? $"[{lower}]" : lower;
        var port = endpoint.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return (new Uri($"{(endpoint.UseHttps ? "wss" : "ws")}://{uriHost}:{port}/docker/ws"), $"{endpoint.Scheme}://{uriHost}:{port}");
    }

    /// <summary>
    /// The socket's own HTTP handler: redirects off (the upgrade goes to <paramref name="peerHost"/>:<paramref name="peerPort"/> or nowhere),
    /// no cookie container (the session cookie is the explicit header), and the shared certificate check for exactly that peer.
    /// </summary>
    internal static SocketsHttpHandler CreateHandler(ServerTrustPolicy? policy, string peerHost, int peerPort) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        PooledConnectionLifetime = TimeSpan.Zero,
        SslOptions =
        {
            CertificateRevocationCheckMode = System.Security.Cryptography.X509Certificates.X509RevocationMode.NoCheck, // as every TLS path
            RemoteCertificateValidationCallback = (_, certificate, chain, errors) =>
            {
                // certificate and chain belong to SslStream, which disposes them; TlsPeerValidator only reads them.
                TlsPeerValidator.Validate(policy, peerHost, peerPort, certificate, chain, errors);
                return true;
            },
        },
    };

    /// <summary>
    /// Handler of the managed TLS retry: the WebSocket URI is <c>ws://</c> so SocketsHttpHandler does no TLS of its own, and the connect
    /// callback always opens managed TLS to <paramref name="peerHost"/>:<paramref name="peerPort"/> (the validated peer) with the shared
    /// certificate check. No proxy, no redirects, no cookie container.
    /// </summary>
    internal static SocketsHttpHandler CreateManagedTlsHandler(
        ServerTrustPolicy? policy,
        string peerHost,
        int peerPort,
        ManagedTlsConnectionSet connections,
        Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>? connectOverride) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        PooledConnectionLifetime = TimeSpan.Zero,
        ConnectCallback = (context, token) => ManagedTlsConnector.ConnectAsync(
            peerHost,
            peerPort,
            policy,
            connections,
            connectOverride is null ? null : t => connectOverride(context, t),
            ManagedTlsConnector.DefaultHandshakeTimeout,
            token),
    };

    /// <summary>The system path's proxy decision for the terminal peer (wss is routed like https).</summary>
    private static bool SystemPathUsesProxy(Uri url) =>
        ProxyRouting.Applies(HttpClient.DefaultProxy, new UriBuilder(url) { Scheme = Uri.UriSchemeHttps, Path = "/" }.Uri);

    /// <summary>A fresh WebSocket for the retry, unless the socket was closed meanwhile (then null).</summary>
    private ClientWebSocket? ReplaceSocket()
    {
        lock (_socketLock)
        {
            if (_cts.IsCancellationRequested)
            {
                return null;
            }

            _socket.Dispose(); // a failed ConnectAsync leaves the socket unusable
            _socket = new ClientWebSocket();
            return _socket;
        }
    }

    private ClientWebSocket CurrentSocket
    {
        get
        {
            lock (_socketLock)
            {
                return _socket;
            }
        }
    }

    /// <summary>Connects, sends "enter" and starts the receive loop. Failures are reported through the event callback. Idempotent.</summary>
    public Task StartAsync()
    {
        lock (_socketLock)
        {
            if (_closing)
            {
                return Task.CompletedTask;
            }

            return _startTask ??= Task.Run(StartCoreAsync);
        }
    }

    private async Task StartCoreAsync()
    {
        if (!_transport.HasSession)
        {
            Report(new TerminalFailed("No session."));
            return;
        }

        var endpoint = _transport.Endpoint;
        Uri url;
        string origin;
        try
        {
            (url, origin) = BuildSocketAddress(_transport, _host);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.InsecureTransportRefused)
        {
            Report(new TerminalFailed(ex.Message)); // the session cookie is never sent
            return;
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.InvalidEndpoint)
        {
            Report(new TerminalRouteRefused(_host)); // no connection, no cookie
            return;
        }

        var handler = CreateHandler(_transport.TrustPolicy, url.DnsSafeHost, endpoint.Port);
        if (ConnectOverride is { } connect)
        {
            handler.ConnectCallback = connect;
        }

        _invoker = new HttpMessageInvoker(handler, disposeHandler: true);

        ClientWebSocket connected;
        try
        {
            try
            {
                connected = CurrentSocket;
                await ConnectSocketAsync(connected, url, origin, _invoker).ConfigureAwait(false);
            }
            catch (Exception ex) when (endpoint.UseHttps && !_cts.IsCancellationRequested && TlsFallbackClassifier.IsTlsProtocolFailure(ex))
            {
                // The system TLS stack could not agree on a protocol (Windows 10 has no TLS 1.3 client). Nothing was sent; retry once over
                // the managed client, which checks the certificate of the same peer with the same rules.
                if (SystemPathUsesProxy(url))
                {
                    Report(new TerminalFailed(
                        "The NAS needs a TLS version this Windows TLS stack does not offer, and the managed TLS client cannot reach it through the configured proxy."));
                    return;
                }

                if (ReplaceSocket() is not { } retry)
                {
                    return;
                }

                _managedInvoker = new HttpMessageInvoker(
                    CreateManagedTlsHandler(_transport.TrustPolicy, url.DnsSafeHost, endpoint.Port, _managedConnections, ConnectOverride),
                    disposeHandler: true);
                UsesManagedTls = true;
                connected = retry;
                await ConnectSocketAsync(retry, new UriBuilder(url) { Scheme = "ws" }.Uri, origin, _managedInvoker).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception ex) when (CertificateRejectedException.Find(ex) is { } rejection)
        {
            Report(new TerminalCertificateRejected(rejection));
            return;
        }
        catch (WebSocketException ex) when (ex.WebSocketErrorCode == WebSocketError.NotAWebSocket)
        {
            Report(new TerminalAddressRefused(_host));
            return;
        }
        catch (Exception ex) when (ex is WebSocketException or HttpRequestException or IOException)
        {
            Report(new TerminalFailed(Describe(ex)));
            return;
        }

        TerminalFrameChannel channel;
        lock (_socketLock)
        {
            if (_closing)
            {
                connected.Dispose(); // closed while connecting: the socket is never used
                return;
            }

            channel = new TerminalFrameChannel(connected, Report, Describe, _limits);
            _channel = channel;
        }

        // "enter" is the first frame; the receive loop starts once it was written.
        var entered = await channel.SendAsync(TerminalProtocol.Frame("enter", _container, _role == TerminalRole.Monitor ? "monitor" : "terminal"))
            .ConfigureAwait(false);
        if (!entered.Succeeded)
        {
            if (entered.Status != TerminalSendStatus.NotOpen)
            {
                Report(new TerminalFailed(entered.Error ?? "The terminal could not be entered."));
            }

            return;
        }

        channel.StartReceiving();
    }

    private string Describe(Exception ex) => SecretRedaction.Redact(ex.Message, _transport.SessionId);

    private void Report(TerminalEvent e)
    {
        if (!_closing)
        {
            _onEvent(e);
        }
    }

    private Task ConnectSocketAsync(ClientWebSocket socket, Uri url, string origin, HttpMessageInvoker invoker)
    {
        socket.Options.SetRequestHeader("Origin", origin);
        socket.Options.SetRequestHeader("Cookie", "id=" + _transport.SessionId);
        return socket.ConnectAsync(url, invoker, _cts.Token);
    }

    public Task<TerminalSendResult> SendAsync(string name, params object[] arguments)
    {
        TerminalFrameChannel? channel;
        lock (_socketLock)
        {
            channel = _closing ? null : _channel;
        }

        return channel?.SendAsync(TerminalProtocol.Frame(name, arguments)) ?? Task.FromResult(TerminalSendResult.Closed);
    }

    /// <summary>Idempotent, bounded shutdown (see the type remarks); every call returns the same task.</summary>
    public Task CloseAsync()
    {
        lock (_socketLock)
        {
            if (_closeTask is null)
            {
                _closing = true;
                _cts.Cancel(); // under the lock: no replacement socket and no channel can be created after this point
                _closeTask = CloseCoreAsync();
            }

            return _closeTask;
        }
    }

    private async Task CloseCoreAsync()
    {
        await Task.Yield(); // the caller holds the lock

        if (_startTask is { } start)
        {
            await Task.WhenAny(start, Task.Delay(StartStopTimeout)).ConfigureAwait(false);
        }

        TerminalFrameChannel? channel;
        lock (_socketLock)
        {
            channel = _channel;
        }

        if (channel is not null)
        {
            await channel.CloseAsync().ConfigureAwait(false); // disposes the WebSocket it owns
        }
        else
        {
            CurrentSocket.Dispose(); // never connected, or the connect was cancelled
        }

        _invoker?.Dispose();
        _managedInvoker?.Dispose();
        _managedConnections.AbortAll(); // also ends a managed handshake still in progress
        if (_startTask is null || _startTask.IsCompleted)
        {
            _cts.Dispose();
            StopComplete = true;
        }
    }

    /// <summary>True once the start task ended and every owned resource was released (test measurement).</summary>
    internal bool StopComplete { get; private set; }

    public ValueTask DisposeAsync() => new(CloseAsync());
}
