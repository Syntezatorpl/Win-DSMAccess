using System.Net;
using System.Net.Sockets;
using System.Text;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Secrets stay out of request URIs, mutations are single attempts, redirects are never
/// followed by credential-bearing requests, diagnostic text is redacted, and plain HTTP needs an explicit consent that profiles,
/// QuickConnect and the container terminal cannot bypass. All tests use in-memory fakes or loopback sockets; no real NAS is contacted.
/// </summary>
public class SecretTransportTests
{
    private const string Sid = "SID-7f3a9c2e";
    private const string Token = "TOK-51d0b8aa";
    private static readonly DsmEndpoint Https = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params string[] jsonApis)
    {
        var nas = new FakeNas();
        foreach (var api in jsonApis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 3, "JSON");
        }

        var transport = new DsmTransport(Https, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession(Sid, Token);
        return (nas, transport);
    }

    /// <summary>The secret must not appear in the URI in any form: raw, percent-encoded, or JSON-quoted and percent-encoded.</summary>
    private static void AssertNotInUri(RecordedRequest request, string secret)
    {
        var uri = request.Uri.ToString();
        var original = request.Uri.OriginalString;
        foreach (var form in new[] { secret, Uri.EscapeDataString(secret), Uri.EscapeDataString("\"" + secret + "\"") })
        {
            Assert.DoesNotContain(form, uri, StringComparison.Ordinal);
            Assert.DoesNotContain(form, original, StringComparison.Ordinal);
        }
    }

    /// <summary>Authenticated POST: routing and session in the query (measured upload shape), caller parameters only in the body.</summary>
    private static void AssertSessionPost(RecordedRequest request, string api, string method)
    {
        Assert.Equal(HttpMethod.Post, request.Method);
        var query = System.Web.HttpUtility.ParseQueryString(request.Uri.Query);
        Assert.Equal(api, query["api"]);
        Assert.Equal(method, query["method"]);
        Assert.Equal(Sid, query["_sid"]);
        Assert.Equal(Token, query["SynoToken"]);
        Assert.Equal(new[] { "SynoToken", "_sid", "api", "method", "version" }, query.AllKeys.OfType<string>().Order(StringComparer.Ordinal));
        var body = System.Web.HttpUtility.ParseQueryString(request.Body);
        foreach (var routing in new[] { "api", "method", "version", "_sid", "SynoToken" })
        {
            Assert.Null(body[routing]);
        }
    }

    // ------------------------------------------------------------ passwords leave the URI (fails on the old GET behaviour)

    [Fact]
    public async Task Create_user_sends_the_password_in_a_POST_body_never_in_the_uri()
    {
        var (nas, transport) = Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        using var _ = transport;

        await new AdministrationService(transport).CreateUserAsync(new UserDraft("martine", "Pa ss+w/rd&1", "d", "m@x.y", []));

        var create = nas.For("SYNO.Core.User", "create").Single();
        AssertSessionPost(create, "SYNO.Core.User", "create");
        AssertNotInUri(create, "Pa ss+w/rd&1");
        Assert.Equal("\"Pa ss+w/rd&1\"", create.Params["password"]); // same JSON encoding as before, now in the body
        Assert.Equal("\"martine\"", create.Params["name"]);
    }

    [Fact]
    public async Task Update_user_with_a_password_uses_POST_and_without_one_stays_GET()
    {
        var (nas, transport) = Setup("SYNO.Core.User");
        nas.On("SYNO.Core.User", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        await service.UpdateUserAsync(new UserEdit("bob", "N3w+Pass", null, null));
        await service.UpdateUserAsync(new UserEdit("bob", null, "b@x.y", null));

        var sets = nas.For("SYNO.Core.User", "set").ToList();
        AssertSessionPost(sets[0], "SYNO.Core.User", "set");
        AssertNotInUri(sets[0], "N3w+Pass");
        Assert.Equal("\"N3w+Pass\"", sets[0].Params["password"]);
        Assert.Equal(HttpMethod.Get, sets[1].Method);
        Assert.False(sets[1].Params.ContainsKey("password"));
    }

    [Fact]
    public async Task Encrypted_share_key_travels_in_a_POST_body_never_in_the_uri()
    {
        var (nas, transport) = Setup("SYNO.Core.Share");
        nas.On("SYNO.Core.Share", "create", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        await service.CreateShareAsync(new ShareDraft("vault", "/volume1", "", true, true, false, false, false, false, 0, false, false, false, "Key-12345678"));
        await service.CreateShareAsync(new ShareDraft("photo", "/volume1", "", true, true, false, false, false, false, 0, false, false, false, null));

        var requests = nas.For("SYNO.Core.Share", "create").ToList();
        AssertSessionPost(requests[0], "SYNO.Core.Share", "create");
        AssertNotInUri(requests[0], "Key-12345678");
        Assert.Contains("\"enc_passwd\":\"Key-12345678\"", requests[0].Params["shareinfo"]);
        Assert.Equal(HttpMethod.Get, requests[1].Method);
    }

    [Fact]
    public async Task Registry_password_travels_in_a_POST_body_and_an_unchanged_password_keeps_GET()
    {
        var (nas, transport) = Setup("SYNO.Docker.Registry");
        nas.On("SYNO.Docker.Registry", "create", """{"success":true}""");
        nas.On("SYNO.Docker.Registry", "set", """{"success":true}""");
        using var _ = transport;
        var service = new ContainerService(transport);

        await service.CreateRegistryAsync("Mine", "https://r.example", false, "bob", "reg-Secret!");
        await service.SaveRegistryAsync("Mine", "Mine", "https://r.example", false, "bob", "reg-Other?");
        await service.SaveRegistryAsync("Mine", "Mine", "https://r.example", false, "bob", string.Empty);

        var create = nas.For("SYNO.Docker.Registry", "create").Single();
        AssertSessionPost(create, "SYNO.Docker.Registry", "create");
        AssertNotInUri(create, "reg-Secret!");
        Assert.Equal("\"reg-Secret!\"", create.Params["password"]);
        var sets = nas.For("SYNO.Docker.Registry", "set").ToList();
        AssertSessionPost(sets[0], "SYNO.Docker.Registry", "set");
        AssertNotInUri(sets[0], "reg-Other?");
        Assert.Equal(HttpMethod.Get, sets[1].Method);
        Assert.False(sets[1].Params.ContainsKey("password"));
    }

    [Fact]
    public async Task Sharing_link_password_travels_in_a_POST_body_never_in_the_uri()
    {
        var (nas, transport) = Setup();
        nas.Apis["SYNO.FileStation.Sharing"] = new FakeApi("entry.cgi", 1, 3);
        nas.On("SYNO.FileStation.Sharing", "create", """{"success":true,"data":{"links":[{"id":"L1","url":"https://gofile.me/x","path":"/a"}]}}""");
        using var _ = transport;
        var service = new FileStationService(transport);

        await service.CreateSharingLinkAsync("/a", "link pass#1", null);
        await service.CreateSharingLinkAsync("/a", null, null);

        var requests = nas.For("SYNO.FileStation.Sharing", "create").ToList();
        AssertSessionPost(requests[0], "SYNO.FileStation.Sharing", "create");
        AssertNotInUri(requests[0], "link pass#1");
        Assert.Equal("link pass#1", requests[0].Params["password"]);
        Assert.Equal(HttpMethod.Get, requests[1].Method);
    }

    [Fact]
    public async Task Login_with_otp_challenge_is_POST_and_keeps_password_and_code_out_of_every_uri()
    {
        var nas = new FakeNas();
        nas.On("SYNO.API.Auth", "login",
            """{"success":false,"error":{"code":403}}""",
            """{"success":true,"data":{"sid":"S","did":"D","synotoken":"T"}}""");
        using var transport = new DsmTransport(Https, nas) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport);

        await auth.SignInAsync("alex", "Login-Pass&1", null, null, false, (_, _) => Task.FromResult<string?>("654321"));

        var logins = nas.For("SYNO.API.Auth", "login").ToList();
        Assert.Equal(2, logins.Count);
        Assert.All(logins, l =>
        {
            Assert.Equal(HttpMethod.Post, l.Method);
            Assert.Equal(string.Empty, l.Uri.Query);
            AssertNotInUri(l, "Login-Pass&1");
            AssertNotInUri(l, "654321");
        });
    }

    // ------------------------------------------------------------ mutations are never replayed

    [Fact]
    public async Task Timed_out_user_creation_is_sent_exactly_once()
    {
        var (nas, transport) = Setup("SYNO.Core.User");
        nas.OnFunc("SYNO.Core.User", "create", _ => throw new TaskCanceledException("simulated timeout"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() =>
            new AdministrationService(transport).CreateUserAsync(new UserDraft("martine", "pw-123456", "", "", [])));

        Assert.True(ex.IsTimeout);
        Assert.Single(nas.For("SYNO.Core.User", "create"));
    }

    [Fact]
    public async Task Timed_out_sharing_link_creation_is_sent_exactly_once()
    {
        var (nas, transport) = Setup();
        nas.Apis["SYNO.FileStation.Sharing"] = new FakeApi("entry.cgi", 1, 3);
        nas.OnFunc("SYNO.FileStation.Sharing", "create", _ => throw new TaskCanceledException("simulated timeout"));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new FileStationService(transport).CreateSharingLinkAsync("/a", "pw-123456", null));

        Assert.True(ex.IsTimeout);
        Assert.Single(nas.For("SYNO.FileStation.Sharing", "create"));
    }

    // ------------------------------------------------------------ redirects

    [Fact]
    public void Default_dsm_handler_does_not_follow_redirects()
    {
        using var handler = new PinningHttpClientHandler(null);
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public async Task Redirect_on_loopback_is_refused_and_the_password_never_reaches_the_other_origin()
    {
        using var other = new LoopbackHttpServer(_ => """{"success":true}""");
        using var nasServer = new LoopbackHttpServer(request => request.Contains("query.cgi", StringComparison.Ordinal)
            ? """{"success":true,"data":{"SYNO.Core.User":{"path":"entry.cgi","minVersion":1,"maxVersion":1}}}"""
            : LoopbackHttpServer.Redirect(307, $"http://127.0.0.1:{other.Port}/webapi/entry.cgi"));
        var endpoint = new DsmEndpoint(false, "127.0.0.1", nasServer.Port);
        using var transport = new DsmTransport(endpoint, insecureHttpConsent: TestConsent.For(endpoint));
        transport.AdoptSession(Sid, Token);

        var ex = await Assert.ThrowsAsync<DsmException>(() =>
            new AdministrationService(transport).CreateUserAsync(new UserDraft("eve", "Redirected-Secret", "", "", [])));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal($"http://127.0.0.1:{other.Port}", ex.Detail);
        Assert.Empty(other.Requests);
        Assert.DoesNotContain(nasServer.Requests, r => r.StartsWith("GET", StringComparison.Ordinal) && r.Contains("Redirected-Secret", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Answer_from_another_origin_is_refused_even_if_a_handler_followed_a_redirect()
    {
        var handler = new DelegateHandler((request, _) =>
        {
            var reply = FakeNas.Json(request.RequestUri!.AbsolutePath.EndsWith("query.cgi", StringComparison.Ordinal)
                ? """{"success":true,"data":{"SYNO.Core.User":{"path":"entry.cgi","minVersion":1,"maxVersion":1}}}"""
                : """{"success":true}""");
            if (!request.RequestUri.AbsolutePath.EndsWith("query.cgi", StringComparison.Ordinal))
            {
                reply.RequestMessage = new HttpRequestMessage(HttpMethod.Post, "https://evil.example:443/webapi/entry.cgi?x=1");
            }

            return Task.FromResult(reply);
        });
        using var transport = new DsmTransport(Https, handler);
        transport.AdoptSession(Sid, Token);

        var ex = await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).UpdateUserAsync(new UserEdit("bob", "pw-123456", null, null)));

        Assert.Equal(DsmErrorKind.RedirectRefused, ex.Kind);
        Assert.Equal("https://evil.example:443", ex.Detail);
    }

    // ------------------------------------------------------------ redaction

    [Fact]
    public async Task Network_errors_echoing_the_url_are_redacted()
    {
        var handler = new DelegateHandler((request, _) =>
            throw new HttpRequestException("Failure for " + request.RequestUri, new IOException("inner " + request.RequestUri + " password=Inner-Pw")));
        using var transport = new DsmTransport(Https, handler);
        transport.AdoptSession(Sid, Token);
        transport.Capabilities.Merge(new Dictionary<string, ApiInfoEntry> { ["SYNO.Example"] = new("entry.cgi", 1, 1, null) });

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.PerformAsync(new DsmApi("SYNO.Example", 3), "get"));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        foreach (var text in new[] { ex.Message, DsmException.Chain(ex) })
        {
            Assert.DoesNotContain(Sid, text, StringComparison.Ordinal);
            Assert.DoesNotContain(Token, text, StringComparison.Ordinal);
            Assert.DoesNotContain("Inner-Pw", text, StringComparison.Ordinal);
            Assert.Contains("nas.local", text, StringComparison.Ordinal); // the host stays useful for diagnosis
        }
    }

    [Theory]
    [InlineData("https://n:1/webapi/entry.cgi?api=A&_sid=abc123&SynoToken=tok999&x=1", "abc123", "tok999")]
    [InlineData("passwd=hunter22 and new_passwd=hunter33", "hunter22", "hunter33")]
    [InlineData("{\"password\":\"q\\\"uoted-pw\",\"enc_passwd\":\"keykeykey\"}", "uoted-pw", "keykeykey")]
    [InlineData("Cookie: id=cookie-sid-1; Path=/", "cookie-sid-1", "cookie-sid-1")]
    public void Redaction_masks_sensitive_values(string text, string secretA, string secretB)
    {
        var redacted = SecretRedaction.Redact(text);
        Assert.DoesNotContain(secretA, redacted, StringComparison.Ordinal);
        Assert.DoesNotContain(secretB, redacted, StringComparison.Ordinal);
        Assert.Contains(SecretRedaction.Mask, redacted, StringComparison.Ordinal);
    }

    [Fact]
    public void Redaction_keeps_non_secret_parameters_and_masks_literal_secrets()
    {
        Assert.Equal("api=A&request_id=7&_sid=***", SecretRedaction.Redact("api=A&request_id=7&_sid=s1"));
        Assert.Equal("value *** and ***", SecretRedaction.Redact("value p@ss w0rd and p%40ss%20w0rd", "p@ss w0rd"));
    }

    // ------------------------------------------------------------ HTTPS by default, explicit HTTP consent

    [Fact]
    public void Plain_http_transport_without_consent_is_refused_before_anything_is_sent()
    {
        var nas = new FakeNas();
        var ex = Assert.Throws<DsmException>(() => new DsmTransport(new DsmEndpoint(false, "nas.local", 5000), nas));
        Assert.Equal(DsmErrorKind.InsecureTransportRefused, ex.Kind);
        Assert.Empty(nas.Requests);
    }

    [Fact]
    public void A_consent_covers_only_its_own_http_endpoint()
    {
        var consent = TestConsent.For(new DsmEndpoint(false, "NAS.local", 5000));

        using (new DsmTransport(new DsmEndpoint(false, "nas.local", 5000), new FakeNas(), insecureHttpConsent: consent))
        {
        }

        Assert.Equal(DsmErrorKind.InsecureTransportRefused,
            Assert.Throws<DsmException>(() => new DsmTransport(new DsmEndpoint(false, "nas.local", 5080), new FakeNas(), insecureHttpConsent: consent)).Kind);
        Assert.Equal(DsmErrorKind.InsecureTransportRefused,
            Assert.Throws<DsmException>(() => new DsmTransport(new DsmEndpoint(false, "other.local", 5000), new FakeNas(), insecureHttpConsent: consent)).Kind);
        using var https = new DsmTransport(Https, new FakeNas(), insecureHttpConsent: consent);
        Assert.Null(https.InsecureHttpConsent); // an HTTP consent never attaches to an HTTPS transport
    }

    [Fact]
    public async Task Https_needs_no_consent_and_never_asks()
    {
        var asked = 0;
        var consent = await TransportSecurity.AuthorizeAsync(NasConnectionTarget.Direct(Https), Https, true, (_, _, _) =>
        {
            asked++;
            return Task.FromResult(InsecureHttpDecision.ConnectAndRemember);
        });

        Assert.Null(consent);
        Assert.Equal(0, asked);
        Assert.True(TransportSecurity.MayPersistSecrets(Https, null));
    }

    [Fact]
    public async Task Http_consent_is_refused_without_a_prompt_and_cancelled_when_the_user_declines()
    {
        var http = new DsmEndpoint(false, "nas.local", 5000);
        var target = NasConnectionTarget.Direct(http);

        var noPrompt = await Assert.ThrowsAsync<DsmException>(() => TransportSecurity.AuthorizeAsync(target, http, false, null));
        Assert.Equal(DsmErrorKind.InsecureTransportRefused, noPrompt.Kind);

        var declined = await Assert.ThrowsAsync<DsmException>(() =>
            TransportSecurity.AuthorizeAsync(target, http, false, (_, _, _) => Task.FromResult(InsecureHttpDecision.Refuse)));
        Assert.Equal(DsmErrorKind.Cancelled, declined.Kind);
    }

    [Theory]
    [InlineData(false, InsecureHttpDecision.ConnectWithoutRemembering, false)]
    [InlineData(true, InsecureHttpDecision.ConnectWithoutRemembering, false)]
    [InlineData(false, InsecureHttpDecision.ConnectAndRemember, false)]
    [InlineData(true, InsecureHttpDecision.ConnectAndRemember, true)]
    public async Task Secrets_are_stored_for_http_only_after_a_separate_explicit_choice(bool rememberRequested, InsecureHttpDecision decision, bool expected)
    {
        var http = new DsmEndpoint(false, "nas.local", 5000);
        var consent = await TransportSecurity.AuthorizeAsync(NasConnectionTarget.Direct(http), http, rememberRequested, (_, _, _) => Task.FromResult(decision));

        Assert.NotNull(consent);
        Assert.Equal(expected, TransportSecurity.MayPersistSecrets(http, consent));
        Assert.False(TransportSecurity.MayPersistSecrets(new DsmEndpoint(false, "nas.local", 5001), consent));
        Assert.False(TransportSecurity.MayPersistSecrets(http, null));
    }

    [Fact]
    public async Task Quickconnect_can_never_be_downgraded_to_http_even_with_an_accepting_prompt()
    {
        var asked = 0;
        var target = NasConnectionTarget.QuickConnect("my-nas");
        var http = new DsmEndpoint(false, "my-nas.direct.quickconnect.to", 5000);

        var ex = await Assert.ThrowsAsync<DsmException>(() => TransportSecurity.AuthorizeAsync(target, http, false, (_, _, _) =>
        {
            asked++;
            return Task.FromResult(InsecureHttpDecision.ConnectAndRemember);
        }));

        Assert.Equal(DsmErrorKind.InsecureTransportRefused, ex.Kind);
        Assert.Equal(0, asked);
    }

    [Fact]
    public async Task Consent_is_only_for_the_typed_endpoint_not_a_different_resolved_one()
    {
        var typed = new DsmEndpoint(false, "nas.local", 5000);
        var other = new DsmEndpoint(false, "nas.local", 80);

        var ex = await Assert.ThrowsAsync<DsmException>(() => TransportSecurity.AuthorizeAsync(NasConnectionTarget.Direct(typed), other, false,
            (_, _, _) => Task.FromResult(InsecureHttpDecision.ConnectWithoutRemembering)));

        Assert.Equal(DsmErrorKind.InsecureTransportRefused, ex.Kind);
    }

    [Fact]
    public async Task Saved_http_profile_asks_again_and_legacy_profiles_default_to_https()
    {
        var store = new CredentialStore(new InMemorySecretStore());
        var httpProfile = new NasProfile(Guid.NewGuid(), "Old", NasConnectionTarget.Direct(new DsmEndpoint(false, "nas.local", 5000)), "alex", true);
        Assert.True(store.SaveProfile(httpProfile).Succeeded);

        var loaded = Assert.Single(store.ListProfiles().Profiles);
        var endpoint = loaded.Connection.Endpoint!;
        Assert.False(endpoint.UseHttps);
        Assert.Equal(DsmErrorKind.InsecureTransportRefused, Assert.Throws<DsmException>(() => new DsmTransport(endpoint, new FakeNas())).Kind);

        var asked = 0;
        for (var signIn = 0; signIn < 2; signIn++)
        {
            await TransportSecurity.AuthorizeAsync(loaded.Connection, endpoint, true, (_, _, _) =>
            {
                asked++;
                return Task.FromResult(InsecureHttpDecision.ConnectWithoutRemembering);
            });
        }

        Assert.Equal(2, asked); // the consent is never persisted with the profile
        Assert.DoesNotContain("consent", httpProfile.ToJson(), StringComparison.OrdinalIgnoreCase);

        var legacy = NasProfile.TryParse("""{"id":"6F9619FF-8B86-D011-B42D-00C04FC964FF","account":"alex","host":"nas.local","port":5001}""");
        Assert.True(legacy!.Connection.Endpoint!.UseHttps);
    }

    [Fact]
    public void Terminal_uses_wss_for_https_including_a_host_override()
    {
        using var transport = new DsmTransport(new DsmEndpoint(true, "192-0-2-10.my-nas.direct.quickconnect.to", 5001), new FakeNas());

        var (url, origin) = ContainerTerminalSocket.BuildSocketAddress(transport, "MY-NAS.direct.quickconnect.to");

        Assert.Equal("wss", url.Scheme);
        Assert.Equal("wss://my-nas.direct.quickconnect.to:5001/docker/ws", url.ToString());
        Assert.Equal("https://my-nas.direct.quickconnect.to:5001", origin);
    }

    [Fact]
    public void Terminal_uses_ws_only_on_a_transport_whose_http_endpoint_was_explicitly_accepted()
    {
        var http = new DsmEndpoint(false, "nas.local", 5000);
        using var transport = new DsmTransport(http, new FakeNas(), insecureHttpConsent: TestConsent.For(http));

        var (url, _) = ContainerTerminalSocket.BuildSocketAddress(transport, "nas.local");

        Assert.Equal("ws://nas.local:5000/docker/ws", url.ToString());
    }

    // ------------------------------------------------------------ loopback fixture

    /// <summary>Minimal HTTP/1.1 server on 127.0.0.1 (one request per connection). Records request heads and bodies.</summary>
    private sealed class LoopbackHttpServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly CancellationTokenSource _cts = new();
        private readonly Func<string, string> _respond;
        private readonly List<string> _requests = [];

        public LoopbackHttpServer(Func<string, string> respond)
        {
            _respond = respond;
            _listener.Start();
            _ = Task.Run(AcceptLoopAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        public IReadOnlyList<string> Requests
        {
            get
            {
                lock (_requests)
                {
                    return _requests.ToList();
                }
            }
        }

        /// <summary>A marker the responder returns to send a redirect instead of a JSON body.</summary>
        public static string Redirect(int status, string location) => $"\u0001{status} {location}";

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or SocketException)
                {
                    return;
                }

                _ = Task.Run(() => ServeAsync(client));
            }
        }

        private async Task ServeAsync(TcpClient client)
        {
            using (client)
            {
                try
                {
                    var stream = client.GetStream();
                    var buffer = new MemoryStream();
                    var chunk = new byte[4096];
                    int headerEnd;
                    while ((headerEnd = IndexOfHeaderEnd(buffer)) < 0)
                    {
                        var read = await stream.ReadAsync(chunk, _cts.Token);
                        if (read == 0)
                        {
                            return;
                        }

                        buffer.Write(chunk, 0, read);
                    }

                    var head = Encoding.ASCII.GetString(buffer.GetBuffer(), 0, headerEnd);
                    var length = head.Split("\r\n").Where(l => l.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase))
                        .Select(l => int.Parse(l["Content-Length:".Length..].Trim(), System.Globalization.CultureInfo.InvariantCulture)).FirstOrDefault();
                    while (buffer.Length < headerEnd + 4 + length)
                    {
                        var read = await stream.ReadAsync(chunk, _cts.Token);
                        if (read == 0)
                        {
                            break;
                        }

                        buffer.Write(chunk, 0, read);
                    }

                    var request = Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
                    lock (_requests)
                    {
                        _requests.Add(request);
                    }

                    var answer = _respond(request);
                    string response;
                    if (answer.StartsWith('\u0001'))
                    {
                        var parts = answer[1..].Split(' ', 2);
                        response = $"HTTP/1.1 {parts[0]} Redirect\r\nLocation: {parts[1]}\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    }
                    else
                    {
                        var body = Encoding.UTF8.GetBytes(answer);
                        response = $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{answer}";
                    }

                    var bytes = Encoding.UTF8.GetBytes(response);
                    await stream.WriteAsync(bytes, _cts.Token);
                }
                catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException)
                {
                    // Client went away.
                }
            }
        }

        private static int IndexOfHeaderEnd(MemoryStream buffer)
        {
            var data = buffer.GetBuffer();
            for (var i = 0; i + 3 < buffer.Length; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                {
                    return i;
                }
            }

            return -1;
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
            _cts.Dispose();
        }
    }
}
