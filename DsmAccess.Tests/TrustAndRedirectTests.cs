using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>One redirect gate for every HTTP path, and terminal trust scoped to the peer actually contacted.</summary>
public class TrustAndRedirectTests
{
    private static readonly DsmEndpoint Https = new(true, "nas.local", 5001);
    private const string Info = """{"success":true,"data":{"SYNO.Example":{"path":"entry.cgi","minVersion":1,"maxVersion":1}}}""";

    private static HttpResponseMessage Redirect(int status, string location)
    {
        var response = new HttpResponseMessage((HttpStatusCode)status);
        response.Headers.Location = new Uri(location, UriKind.RelativeOrAbsolute);
        return response;
    }

    /// <summary>Records every request that reaches the network layer (i.e. every hop actually sent).</summary>
    private sealed class Wire(Func<HttpRequestMessage, string, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, Uri Uri, string Body, string? Cookie)> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            lock (Sent)
            {
                Sent.Add((request.Method, request.RequestUri!, body, request.Headers.TryGetValues("Cookie", out var c) ? string.Join(";", c) : null));
            }

            return respond(request, body);
        }
    }

    private static (Wire Wire, DsmTransport Transport) DsmSetup(Func<HttpRequestMessage, string, HttpResponseMessage> api, DsmEndpoint? endpoint = null)
    {
        var wire = new Wire((request, body) => request.RequestUri!.AbsolutePath.EndsWith("query.cgi", StringComparison.Ordinal)
            ? FakeNas.Json(Info)
            : api(request, body));
        var transport = new DsmTransport(endpoint ?? Https, wire);
        transport.AdoptSession("sid-secret-1", "token-secret-1");
        return (wire, transport);
    }

    private static IEnumerable<(HttpMethod Method, Uri Uri, string Body, string? Cookie)> ApiCalls(Wire wire) =>
        wire.Sent.Where(s => !s.Uri.AbsolutePath.EndsWith("query.cgi", StringComparison.Ordinal));

    // ------------------------------------------------------------ pure decision

    [Theory]
    [InlineData("GET", 302, "/webapi/other.cgi", null)]
    [InlineData("GET", 302, "https://NAS.local:5001/x", null)]
    [InlineData("HEAD", 301, "/x", null)]
    [InlineData("GET", 302, "https://evil.example:5001/x", RedirectRefusalReason.CrossOrigin)]
    [InlineData("GET", 302, "https://nas.local:5002/x", RedirectRefusalReason.CrossOrigin)]
    [InlineData("GET", 302, "http://nas.local:5001/x", RedirectRefusalReason.Downgrade)]
    [InlineData("GET", 302, "http://nas.local:5000/x", RedirectRefusalReason.Downgrade)]
    [InlineData("POST", 307, "/webapi/entry.cgi", RedirectRefusalReason.MethodNotRedirectable)]
    [InlineData("POST", 308, "/webapi/entry.cgi", RedirectRefusalReason.MethodNotRedirectable)]
    [InlineData("POST", 303, "/webapi/entry.cgi", RedirectRefusalReason.MethodNotRedirectable)]
    [InlineData("POST", 307, "https://evil.example/x", RedirectRefusalReason.CrossOrigin)]
    [InlineData("GET", 302, "ftp://nas.local/x", RedirectRefusalReason.InvalidLocation)]
    [InlineData("GET", 302, "https://user:pw@nas.local:5001/x", RedirectRefusalReason.InvalidLocation)]
    [InlineData("GET", 302, "/webapi/entry.cgi?a=1", RedirectRefusalReason.Loop)]
    public void Each_hop_is_decided_by_origin_method_and_history_before_it_is_sent(string method, int status, string location, RedirectRefusalReason? expected)
    {
        var origin = new Uri("https://nas.local:5001/webapi/entry.cgi?a=1");
        var visited = new HashSet<string> { origin.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped) };

        var refusal = SafeRedirectHandler.Decide(origin, origin, new HttpMethod(method), status, new Uri(location, UriKind.RelativeOrAbsolute), 0, 3, visited, out var target);

        Assert.Equal(expected, refusal?.Reason);
        Assert.Equal(expected is null, target is not null);
    }

    [Fact]
    public void The_hop_limit_is_enforced()
    {
        var origin = new Uri("https://nas.local:5001/a");

        var refusal = SafeRedirectHandler.Decide(origin, origin, HttpMethod.Get, 302, new Uri("/b", UriKind.Relative), 3, 3, new HashSet<string>(), out _);

        Assert.Equal(RedirectRefusalReason.TooManyHops, refusal?.Reason);
    }

    // ------------------------------------------------------------ DSM transport

    [Theory]
    [InlineData(307)]
    [InlineData(308)]
    public async Task A_cross_origin_307_or_308_answer_to_a_post_is_refused_and_the_body_never_reaches_the_other_origin(int status)
    {
        var (wire, transport) = DsmSetup((_, _) => Redirect(status, "https://evil.example:8443/webapi/entry.cgi"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(
            new DsmApi("SYNO.Example", 3), "create", new Dictionary<string, DsmParameter> { ["password"] = "Body-Secret-9" }, true, DsmHttpMethod.Post));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal(status, ex.HttpStatus); // the HTTP status is not a DSM code
        Assert.Null(ex.Code);
        Assert.False(DsmException.ProvesNotApplied(ex));
        Assert.Equal("https://evil.example:8443", ex.Detail);
        Assert.Contains("CrossOrigin", ex.Message, StringComparison.Ordinal);
        Assert.Single(ApiCalls(wire));
        Assert.DoesNotContain(wire.Sent, s => s.Uri.Host == "evil.example");
    }

    [Fact]
    public async Task A_same_origin_307_answer_to_a_post_is_refused_so_the_mutation_body_is_sent_exactly_once()
    {
        var (wire, transport) = DsmSetup((_, _) => Redirect(307, "/webapi/entry2.cgi"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.PerformAsync(
            new DsmApi("SYNO.Example", 3), "create", new Dictionary<string, DsmParameter> { ["password"] = "Body-Secret-9" }, true, DsmHttpMethod.Post));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Contains("MethodNotRedirectable", ex.Message, StringComparison.Ordinal);
        Assert.Single(ApiCalls(wire), s => s.Body.Contains("Body-Secret-9", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_same_origin_get_redirect_is_followed_to_the_same_origin_without_copying_cookie_headers()
    {
        var (wire, transport) = DsmSetup((request, _) => request.RequestUri!.AbsolutePath.EndsWith("/entry.cgi", StringComparison.Ordinal)
            ? Redirect(302, "/webapi/moved.cgi")
            : FakeNas.Json("""{"success":true,"data":{"ok":1}}"""));
        using var _ = transport;

        using var envelope = await transport.ReadAsync(new DsmApi("SYNO.Example", 3), "list");

        Assert.Equal(1, envelope.Data!.Value.GetProperty("ok").GetInt32());
        var calls = ApiCalls(wire).ToList();
        Assert.Equal(2, calls.Count);
        Assert.Equal("https://nas.local:5001/webapi/moved.cgi", calls[1].Uri.GetLeftPart(UriPartial.Path));
        Assert.Equal(HttpMethod.Get, calls[1].Method);
    }

    [Fact]
    public async Task A_redirect_from_https_to_http_on_the_same_host_is_refused_before_it_is_sent()
    {
        var (wire, transport) = DsmSetup((_, _) => Redirect(301, "http://nas.local:5001/webapi/entry.cgi"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "list"));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Contains("Downgrade", ex.Message, StringComparison.Ordinal);
        Assert.Equal("http://nas.local:5001", ex.Detail);
        Assert.DoesNotContain(wire.Sent, s => s.Uri.Scheme == "http");
    }

    [Fact]
    public async Task A_redirect_loop_is_stopped_and_every_target_is_contacted_at_most_once()
    {
        string? original = null;
        var (wire, transport) = DsmSetup((request, _) =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/entry.cgi", StringComparison.Ordinal))
            {
                original ??= request.RequestUri.ToString();
                return Redirect(302, "/webapi/b.cgi");
            }

            return Redirect(302, original!); // back to A, query included: A -> B -> A
        });
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(
            new DsmApi("SYNO.Example", 3), "list", null, true, DsmHttpMethod.Get, DsmRequestPolicy.SingleAttempt));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal(2, ApiCalls(wire).Count());
        Assert.Equal(2, ApiCalls(wire).Select(c => c.Uri.AbsolutePath).Distinct().Count());
    }

    [Fact]
    public async Task An_endless_chain_of_same_origin_redirects_is_bounded()
    {
        var hop = 0;
        var (wire, transport) = DsmSetup((_, _) => Redirect(302, $"/webapi/hop{Interlocked.Increment(ref hop)}.cgi"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "list"));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Contains("TooManyHops", ex.Message, StringComparison.Ordinal);
        Assert.Equal(1 + SafeRedirectHandler.DefaultMaxHops, ApiCalls(wire).Count());
    }

    [Fact]
    public async Task The_redirect_gate_never_copies_cookie_or_authorization_headers_to_a_hop()
    {
        var wire = new Wire((request, _) => request.RequestUri!.AbsolutePath == "/a" ? Redirect(302, "/b") : FakeNas.Json("{}"));
        using var client = new HttpClient(new SafeRedirectHandler(wire));
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://nas.local:5001/a");
        request.Headers.TryAddWithoutValidation("Cookie", "id=sid-secret-1");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "x");
        request.Headers.Accept.ParseAdd("application/json");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("id=sid-secret-1", wire.Sent[0].Cookie);
        Assert.Null(wire.Sent[1].Cookie);
        Assert.Equal("https://nas.local:5001/b", response.RequestMessage!.RequestUri!.ToString());
    }

    [Fact]
    public async Task Real_http_stack_follows_a_same_origin_redirect_and_refuses_a_cross_origin_one_on_loopback()
    {
        using var other = new TcpListener(IPAddress.Loopback, 0);
        other.Start();
        var otherPort = ((IPEndPoint)other.LocalEndpoint).Port;
        var otherAccepted = other.AcceptTcpClientAsync();

        using var server = new PlainHttpServer(head => head.Contains("query.cgi", StringComparison.Ordinal)
            ? Http200(Info)
            : head.Contains("/webapi/entry.cgi", StringComparison.Ordinal) && head.Contains("method=list", StringComparison.Ordinal)
                ? "HTTP/1.1 302 Found\r\nLocation: /webapi/moved.cgi\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                : head.Contains("/webapi/moved.cgi", StringComparison.Ordinal)
                    ? Http200("""{"success":true,"data":{"ok":2}}""")
                    : $"HTTP/1.1 307 Temporary Redirect\r\nLocation: http://127.0.0.1:{otherPort}/webapi/entry.cgi\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        var endpoint = new DsmEndpoint(false, "127.0.0.1", server.Port);
        using var transport = new DsmTransport(endpoint, insecureHttpConsent: TestConsent.For(endpoint));
        transport.AdoptSession("sid-secret-1", "token-secret-1");

        using (var envelope = await transport.ReadAsync(new DsmApi("SYNO.Example", 3), "list"))
        {
            Assert.Equal(2, envelope.Data!.Value.GetProperty("ok").GetInt32());
        }

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(
            new DsmApi("SYNO.Example", 3), "create", new Dictionary<string, DsmParameter> { ["password"] = "Body-Secret-9" }, true, DsmHttpMethod.Post));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal($"http://127.0.0.1:{otherPort}", ex.Detail);
        await Task.Delay(200);
        Assert.False(otherAccepted.IsCompleted);
    }

    private static string Http200(string body) =>
        $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Encoding.UTF8.GetByteCount(body)}\r\nConnection: close\r\n\r\n{body}";

    /// <summary>Minimal HTTP/1.1 server on 127.0.0.1 answering each request head (bodies are ignored).</summary>
    private sealed class PlainHttpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();

        public PlainHttpServer(Func<string, string> respond)
        {
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    TcpClient client;
                    try
                    {
                        client = await _listener.AcceptTcpClientAsync(_cts.Token);
                    }
                    catch (Exception)
                    {
                        return;
                    }

                    _ = Task.Run(async () =>
                    {
                        using (client)
                        {
                            try
                            {
                                var stream = client.GetStream();
                                var text = new StringBuilder();
                                var buffer = new byte[4096];
                                int end;
                                while ((end = text.ToString().IndexOf("\r\n\r\n", StringComparison.Ordinal)) < 0)
                                {
                                    var read = await stream.ReadAsync(buffer, _cts.Token);
                                    if (read == 0)
                                    {
                                        return;
                                    }

                                    text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                                }

                                // Drain the body so closing the socket does not reset the connection before the answer is read.
                                var head = text.ToString(0, end + 4);
                                var length = head.Split("\r\n").Select(l => l.Split(':', 2)).Where(p => p.Length == 2 && p[0].Trim().Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                                    .Select(p => int.Parse(p[1].Trim(), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
                                var remaining = length - (text.Length - head.Length);
                                while (remaining > 0)
                                {
                                    var read = await stream.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), _cts.Token);
                                    if (read == 0)
                                    {
                                        break;
                                    }

                                    remaining -= read;
                                }

                                await stream.WriteAsync(Encoding.UTF8.GetBytes(respond(head)), _cts.Token);
                            }
                            catch (Exception)
                            {
                                // client went away
                            }
                        }
                    });
                }
            });
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }

    // ------------------------------------------------------------ QuickConnect

    private const string ServerId = "077000111";

    private static string Md5Hex(string text) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static readonly string QcInfo = JsonSerializer.Serialize(new object[]
    {
        new Dictionary<string, object?>
        {
            ["command"] = "get_server_info",
            ["errno"] = 0,
            ["server"] = new Dictionary<string, object?> { ["serverID"] = ServerId },
            ["service"] = new { port = 5001, ext_port = 0 },
            ["env"] = new { control_host = "global.quickconnect.to", relay_region = "eu1" },
            ["smartdns"] = new { host = "syn4-my-nas.direct.quickconnect.to" },
        },
    });

    [Fact]
    public async Task A_quickconnect_control_post_answered_with_a_cross_origin_307_is_never_resent()
    {
        var wire = new Wire((request, _) => Redirect(307, "https://evil.example/Serv.php"));
        using var resolver = new QuickConnectResolver(wire);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.InvalidResponse, ex.Kind);
        Assert.Contains("CrossOrigin", ex.Details, StringComparison.Ordinal);
        var only = Assert.Single(wire.Sent);
        Assert.Equal("global.quickconnect.to", only.Uri.Host);
    }

    [Fact]
    public async Task A_quickconnect_probe_redirected_to_another_origin_is_refused_before_contacting_it()
    {
        var wire = new Wire((request, body) => request.Method == HttpMethod.Post
            ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? """[{"errno":19}]""" : QcInfo)
            : Redirect(302, "https://evil.example/webman/pingpong.cgi"));
        using var resolver = new QuickConnectResolver(wire);

        await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.DoesNotContain(wire.Sent, s => s.Uri.Host == "evil.example");
    }

    [Fact]
    public async Task A_quickconnect_probe_redirected_within_its_own_origin_is_followed_and_still_verified()
    {
        var wire = new Wire((request, _) => request.Method == HttpMethod.Post
            ? FakeNas.Json(QcInfo)
            : request.RequestUri!.AbsolutePath == "/webman/pingpong.cgi"
                ? Redirect(302, "/webman/pingpong2.cgi?action=cors")
                : FakeNas.Json($$"""{"ezid":"{{Md5Hex(ServerId)}}"}"""));
        using var resolver = new QuickConnectResolver(wire);

        var route = await resolver.ResolveAsync("my-nas");

        Assert.Equal(new DsmEndpoint(true, "syn4-my-nas.direct.quickconnect.to", 5001), route.Endpoint);
        Assert.Equal(3, wire.Sent.Count);
        Assert.All(wire.Sent.Skip(1), s => Assert.Equal("syn4-my-nas.direct.quickconnect.to", s.Uri.Host));
    }

    // ------------------------------------------------------------ terminal: routes and trust of the real peer

    private const string LocalRouteHost = "192-0-2-10.my-nas.direct.quickconnect.to";
    private const string FallbackHost = "my-nas.direct.quickconnect.to";

    [Theory]
    [InlineData(LocalRouteHost, true)]
    [InlineData("192-0-2-10.MY-NAS.direct.quickconnect.to", true)]
    [InlineData(FallbackHost, true)]
    [InlineData("localhost", false)]
    [InlineData("evil.example", false)]
    [InlineData("other.direct.quickconnect.to", false)]
    public void Only_the_connection_host_and_its_quickconnect_fallback_are_approved_terminal_routes(string host, bool approved)
    {
        Assert.Equal(approved, ContainerTerminalSocket.IsApprovedRoute(new DsmEndpoint(true, LocalRouteHost, 5001), host));
    }

    [Fact]
    public void A_terminal_address_for_an_unapproved_host_is_never_built()
    {
        using var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), new FakeNas());

        var ex = Assert.Throws<DsmException>(() => ContainerTerminalSocket.BuildSocketAddress(transport, "evil.example"));

        Assert.Equal(DsmErrorKind.InvalidEndpoint, ex.Kind);
    }

    /// <summary>
    /// Regression: the socket used to evaluate every certificate as if it came from the connection host, so the exception
    /// saved for host A also accepted that certificate on the fallback host B despite the name mismatch.
    /// </summary>
    [Fact]
    public void The_terminal_certificate_check_uses_the_host_actually_contacted()
    {
        using var certificate = CertificatePinningTests.CreateSelfSigned();
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, LocalRouteHost, 5001), CertificateFingerprint.Compute(certificate));
        const SslPolicyErrors Errors = SslPolicyErrors.RemoteCertificateChainErrors | SslPolicyErrors.RemoteCertificateNameMismatch;

        using var onA = ContainerTerminalSocket.CreateHandler(policy, LocalRouteHost, 5001);
        using var onB = ContainerTerminalSocket.CreateHandler(policy, FallbackHost, 5001);

        Assert.True(onA.SslOptions.RemoteCertificateValidationCallback!(new object(), certificate, null, Errors));
        var ex = Assert.Throws<CertificateRejectedException>(() => onB.SslOptions.RemoteCertificateValidationCallback!(new object(), certificate, null, Errors));
        Assert.Equal(FallbackHost, ex.Rejection.Host);
        Assert.False(ex.Rejection.CanBeApproved);
        Assert.False(onB.AllowAutoRedirect);
        Assert.False(onB.UseCookies);
    }

    private static (ContainerTerminalSocket Socket, Task<TerminalEvent> FirstEvent, Func<int> Connects) TerminalAgainst(
        DsmTransport transport, string? hostOverride, int loopbackPort)
    {
        var first = new TaskCompletionSource<TerminalEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connects = 0;
        var socket = new ContainerTerminalSocket(transport, "web", TerminalRole.Monitor, hostOverride, e => first.TrySetResult(e))
        {
            ConnectOverride = async (_, token) =>
            {
                Interlocked.Increment(ref connects);
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, loopbackPort, token);
                return tcp.GetStream();
            },
        };
        return (socket, first.Task, () => Volatile.Read(ref connects));
    }

    private static string Forbidden(string _) => "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";

    [Fact]
    public async Task Real_terminal_handshake_on_the_fallback_host_is_refused_despite_the_pin_of_the_connection_host_and_no_cookie_is_sent()
    {
        using var certificate = CertificatePinningTests.CreateSelfSigned();
        using var server = new CertificatePinningTests.LoopbackTlsServer(_ => certificate, Forbidden);
        var endpoint = new DsmEndpoint(true, LocalRouteHost, 5001);
        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate));
        using var transport = new DsmTransport(endpoint, new FakeNas(), policy);
        transport.AdoptSession("sid-secret-1", null);

        var (socket, firstEvent, _) = TerminalAgainst(transport, FallbackHost, server.Port);
        await using var __ = socket;
        await socket.StartAsync();
        var e = await firstEvent.WaitAsync(TimeSpan.FromSeconds(10));

        var rejected = Assert.IsType<TerminalCertificateRejected>(e);
        Assert.Equal((FallbackHost, 5001), (rejected.Rejection.Host, rejected.Rejection.Port));
        Assert.True(rejected.Rejection.Problems.HasFlag(CertificateProblems.NameMismatch));
        Assert.False(rejected.Rejection.CanBeApproved);
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Real_terminal_handshake_on_the_connection_host_uses_its_pin_and_sends_the_cookie_only_there()
    {
        using var certificate = CertificatePinningTests.CreateSelfSigned();
        using var server = new CertificatePinningTests.LoopbackTlsServer(_ => certificate, Forbidden);
        var endpoint = new DsmEndpoint(true, LocalRouteHost, 5001);
        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate));
        using var transport = new DsmTransport(endpoint, new FakeNas(), policy);
        transport.AdoptSession("sid-secret-1", null);

        var (socket, firstEvent, _) = TerminalAgainst(transport, null, server.Port);
        await using var __ = socket;
        await socket.StartAsync();
        var e = await firstEvent.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.IsType<TerminalAddressRefused>(e); // the 403 of the fixture; the handshake itself was accepted
        var upgrade = Assert.Single(server.Requests);
        Assert.StartsWith("GET /docker/ws ", upgrade, StringComparison.Ordinal);
        Assert.Contains("Cookie: id=sid-secret-1", upgrade, StringComparison.OrdinalIgnoreCase);
        Assert.Contains($"Host: {LocalRouteHost.ToLowerInvariant()}:5001", upgrade, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_terminal_for_an_unapproved_host_never_connects()
    {
        using var certificate = CertificatePinningTests.CreateSelfSigned();
        using var server = new CertificatePinningTests.LoopbackTlsServer(_ => certificate, Forbidden);
        var endpoint = new DsmEndpoint(true, LocalRouteHost, 5001);
        using var transport = new DsmTransport(endpoint, new FakeNas(), new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate)));
        transport.AdoptSession("sid-secret-1", null);

        var (socket, firstEvent, connects) = TerminalAgainst(transport, "localhost", server.Port);
        await using var __ = socket;
        await socket.StartAsync();
        var e = await firstEvent.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(new TerminalRouteRefused("localhost"), e);
        Assert.Equal(0, connects());
        Assert.Equal(0, server.Connections);
    }

    [Fact]
    public void A_refused_terminal_certificate_ends_the_session_with_its_reasons_and_does_not_retry_another_host()
    {
        using var transport = new DsmTransport(new DsmEndpoint(true, LocalRouteHost, 5001), new FakeNas());
        transport.AdoptSession("sid", null);
        var hosts = new List<string?>();
        var sockets = new List<ScriptedTerminalSocket>();
        using var session = new ContainerTerminalSession(
            transport, "web", new TerminalTexts(l => l, "T", "C"), new TerminalTimings { Opening = TimeSpan.FromMinutes(5) },
            (role, host, emit) =>
            {
                hosts.Add(host);
                var socket = new ScriptedTerminalSocket(role, emit);
                sockets.Add(socket);
                return socket;
            });

        _ = session.OpenAsync();
        sockets[0].Emit(new TerminalCertificateRejected(new CertificateRejection(
            LocalRouteHost, 5001, CertificateProblems.UntrustedIssuer | CertificateProblems.NameMismatch, null, CanBeApproved: false)));

        var snapshot = session.Snapshot;
        Assert.Equal(TerminalPhase.Ended, snapshot.Phase);
        Assert.Equal(TerminalError.CertificateRejected, snapshot.Error);
        Assert.Equal($"{LocalRouteHost}:5001", snapshot.ErrorDetail);
        Assert.Equal(CertificateProblems.UntrustedIssuer | CertificateProblems.NameMismatch, snapshot.CertificateProblems);
        Assert.Equal(new string?[] { null }, hosts);
    }
}
