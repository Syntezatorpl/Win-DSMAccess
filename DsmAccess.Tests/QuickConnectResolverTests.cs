using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public class QuickConnectResolverTests
{
    private const string ServerId = "077000111";

    private static string Md5Hex(string text) => Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private static string Info(string smartDnsHost = "syn4-my-nas.direct.quickconnect.to", string? lan = null, string? serverId = ServerId, string? pingPath = null)
    {
        var server = new Dictionary<string, object?>
        {
            ["serverID"] = serverId,
            ["interface"] = new[] { new { ip = "192.0.2.10", ipv6 = Array.Empty<string>() } },
            ["external"] = new { ip = "198.51.100.20" },
        };
        if (pingPath is not null)
        {
            server["pingpong_path"] = pingPath;
        }

        var smartDns = new Dictionary<string, object?> { ["host"] = smartDnsHost };
        if (lan is not null)
        {
            smartDns["lan"] = new[] { lan };
        }

        return JsonSerializer.Serialize(new object[]
        {
            new Dictionary<string, object?>
            {
                ["command"] = "get_server_info",
                ["errno"] = 0,
                ["server"] = server,
                ["service"] = new { port = 5001, ext_port = 0, pingpong = "CONNECTED" },
                ["env"] = new { control_host = "global.quickconnect.to", relay_region = "eu1" },
                ["smartdns"] = smartDns,
                ["version"] = 1,
            },
        });
    }

    private const string Tunnel = """
        [{"command":"request_tunnel","errno":0,
          "server":{"serverID":"077000111","interface":[],"external":{"ip":"198.51.100.20"}},
          "service":{"port":5001,"ext_port":0,"pingpong":"CONNECTED","relay_ip":"203.0.113.8","relay_port":32047,
                     "relay_dn":"synr-eu1.MY-NAS.direct.quickconnect.to"},
          "env":{"control_host":"global.quickconnect.to","relay_region":"eu1"},"version":1}]
        """;

    private const string TunnelWithoutRelayName = """
        [{"command":"request_tunnel","errno":0,
          "server":{"serverID":"077000111","interface":[]},
          "service":{"port":5001,"ext_port":0,"relay_ip":"203.0.113.8","relay_port":32047},
          "env":{"control_host":"global.quickconnect.to","relay_region":"eu1"},"version":1}]
        """;

    private sealed class Net : HttpMessageHandler
    {
        public List<(HttpRequestMessage Request, string Body)> Requests { get; } = [];

        public Func<HttpRequestMessage, string, HttpResponseMessage> Responder { get; set; } = (_, _) => throw new InvalidOperationException();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request, body));
            return Responder(request, body);
        }

        public IEnumerable<string> ControlCommands => Requests
            .Where(r => r.Request.Method == HttpMethod.Post)
            .Select(r => JsonDocument.Parse(r.Body).RootElement[0].GetProperty("command").GetString()!);
    }

    private static HttpResponseMessage Ping(string serverId, string? ezidOverride = null) =>
        FakeNas.Json($$"""{"ezid":"{{ezidOverride ?? Md5Hex(serverId)}}"}""");

    [Theory]
    [InlineData("My-NAS-42", true)]
    [InlineData("", false)]
    [InlineData("42-NAS", false)]
    [InlineData("my-nas-", false)]
    [InlineData("my.nas", false)]
    [InlineData("ménas", false)]
    public void Validates_ids(string id, bool valid) => Assert.Equal(valid, QuickConnectResolver.IsValid(id));

    [Theory]
    [InlineData("a.quickconnect.to", true)]
    [InlineData("A.QuickConnect.CN", true)]
    [InlineData("quickconnect.to", false)]
    [InlineData("evil.example.com", false)]
    [InlineData("a.quickconnect.to.evil.com", false)]
    [InlineData(null, false)]
    public void Recognises_quickconnect_hosts(string? host, bool expected) =>
        Assert.Equal(expected, QuickConnectIdentifier.IsQuickConnectHost(host));

    [Fact]
    public async Task An_invalid_id_fails_without_any_network_traffic()
    {
        var net = new Net();
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my.nas"));

        Assert.Equal(QuickConnectErrorKind.InvalidId, ex.Kind);
        Assert.Empty(net.Requests);
    }

    [Fact]
    public async Task A_verified_smartdns_route_is_returned_after_two_requests()
    {
        var net = new Net
        {
            Responder = (request, _) => request.Method == HttpMethod.Post ? FakeNas.Json(Info()) : Ping(ServerId),
        };
        using var resolver = new QuickConnectResolver(net);

        var route = await resolver.ResolveAsync("  my-nas ");

        Assert.Equal(new QuickConnectRoute(new DsmEndpoint(true, "syn4-my-nas.direct.quickconnect.to", 5001), QuickConnectRouteKind.SmartDns), route);
        Assert.Equal(2, net.Requests.Count);

        var control = net.Requests[0];
        Assert.Equal("https://global.quickconnect.to/Serv.php", control.Request.RequestUri!.ToString());
        Assert.Equal("application/json", control.Request.Headers.Accept.ToString());
        using var body = JsonDocument.Parse(control.Body);
        var command = body.RootElement[0];
        Assert.Equal("get_server_info", command.GetProperty("command").GetString());
        Assert.Equal("mainapp_https", command.GetProperty("id").GetString());
        Assert.Equal("my-nas", command.GetProperty("serverID").GetString());
        Assert.False(command.GetProperty("stop_when_success").GetBoolean());
        Assert.False(control.Body.Contains("passwd", StringComparison.OrdinalIgnoreCase));
        Assert.False(control.Body.Contains("account", StringComparison.OrdinalIgnoreCase));

        var ping = net.Requests[1].Request.RequestUri!;
        Assert.Equal("syn4-my-nas.direct.quickconnect.to", ping.Host);
        Assert.Equal(5001, ping.Port);
        Assert.Equal("/webman/pingpong.cgi", ping.AbsolutePath);
        Assert.Equal("?action=cors&quickconnect=true", ping.Query);
    }

    [Fact]
    public async Task A_numeric_internal_server_id_is_accepted_for_verification()
    {
        var net = new Net { Responder = (request, _) => request.Method == HttpMethod.Post ? FakeNas.Json(Info(serverId: "077000111")) : Ping("077000111") };
        using var resolver = new QuickConnectResolver(net);

        var route = await resolver.ResolveAsync("MY-NAS");

        Assert.Equal(QuickConnectRouteKind.SmartDns, route.Kind);
    }

    [Fact]
    public async Task Lan_names_are_tried_first_and_non_quickconnect_hosts_are_never_contacted()
    {
        var info = Info(lan: "evil.example.com");
        var net = new Net { Responder = (request, _) => request.Method == HttpMethod.Post ? FakeNas.Json(info) : Ping(ServerId) };
        using var resolver = new QuickConnectResolver(net);

        await resolver.ResolveAsync("my-nas");

        Assert.DoesNotContain(net.Requests, r => r.Request.RequestUri!.Host == "evil.example.com");
    }

    [Fact]
    public async Task Failing_smartdns_probes_fall_back_to_the_relay()
    {
        var net = new Net
        {
            Responder = (request, body) => request.Method == HttpMethod.Post
                ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? Tunnel : Info())
                : request.RequestUri!.Host.StartsWith("syn4", StringComparison.Ordinal)
                    ? throw new HttpRequestException("unreachable")
                    : Ping(ServerId),
        };
        using var resolver = new QuickConnectResolver(net);

        var route = await resolver.ResolveAsync("my-nas");

        Assert.Equal(new QuickConnectRoute(new DsmEndpoint(true, "synr-eu1.MY-NAS.direct.quickconnect.to", 443), QuickConnectRouteKind.Relay), route);
        Assert.Equal(["get_server_info", "request_tunnel"], net.ControlCommands);
        var tunnelRequest = net.Requests.Single(r => r.Body.Contains("request_tunnel", StringComparison.Ordinal));
        Assert.Equal("https://global.quickconnect.to/Serv.php", tunnelRequest.Request.RequestUri!.ToString());
        Assert.True(JsonDocument.Parse(tunnelRequest.Body).RootElement[0].GetProperty("stop_when_success").GetBoolean());
    }

    [Fact]
    public async Task Without_a_relay_name_the_host_is_synthesised_from_alias_and_region()
    {
        var net = new Net
        {
            Responder = (request, body) => request.Method == HttpMethod.Post
                ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? TunnelWithoutRelayName : Info(smartDnsHost: "x.example.com"))
                : Ping(ServerId),
        };
        using var resolver = new QuickConnectResolver(net);

        var route = await resolver.ResolveAsync("my-nas");

        Assert.Equal(new QuickConnectRoute(new DsmEndpoint(true, "my-nas.eu1.quickconnect.to", 443), QuickConnectRouteKind.Relay), route);
    }

    [Fact]
    public async Task A_route_that_proves_to_be_another_nas_is_refused_so_credentials_are_never_sent_there()
    {
        var net = new Net
        {
            Responder = (request, body) => request.Method == HttpMethod.Post
                ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? Tunnel : Info())
                : Ping(ServerId, ezidOverride: Md5Hex("another-server")),
        };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.SecureRouteUnavailable, ex.Kind);
    }

    [Fact]
    public async Task A_ping_redirected_to_another_origin_is_rejected()
    {
        var net = new Net
        {
            Responder = (request, body) =>
            {
                if (request.Method == HttpMethod.Post)
                {
                    return FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? Tunnel : Info());
                }

                var reply = Ping(ServerId);
                reply.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.com/ping");
                return reply;
            },
        };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.SecureRouteUnavailable, ex.Kind);
    }

    [Fact]
    public async Task A_ping_that_is_not_successful_or_not_json_is_rejected()
    {
        foreach (var reply in new Func<HttpResponseMessage>[]
                 {
                     () => new HttpResponseMessage(System.Net.HttpStatusCode.NotFound),
                     () => FakeNas.Json("not json"),
                     () => FakeNas.Json("""{"other":1}"""),
                     () => FakeNas.Json("""{"ezid":5}"""),
                 })
        {
            var net = new Net
            {
                Responder = (request, body) => request.Method == HttpMethod.Post
                    ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? Tunnel : Info())
                    : reply(),
            };
            using var resolver = new QuickConnectResolver(net);

            var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));
            Assert.Equal(QuickConnectErrorKind.SecureRouteUnavailable, ex.Kind);
        }
    }

    [Fact]
    public async Task A_ping_path_pointing_elsewhere_aborts_the_resolution()
    {
        var net = new Net { Responder = (_, _) => FakeNas.Json(Info(pingPath: "https://evil.example.com/ping")) };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.InvalidResponse, ex.Kind);
        Assert.Single(net.Requests);
    }

    [Theory]
    [InlineData("""[{"errno":4,"suberrno":1,"version":1}]""", QuickConnectErrorKind.UnknownId)]
    [InlineData("""[{"errno":4,"suberrno":0,"version":1}]""", QuickConnectErrorKind.NasUnavailable)]
    [InlineData("""[{"errno":4,"suberrno":3,"version":1}]""", QuickConnectErrorKind.ServiceUnavailable)]
    [InlineData("""[{"errno":19}]""", QuickConnectErrorKind.RelayDisabled)]
    [InlineData("""[{"errno":7}]""", QuickConnectErrorKind.Server)]
    [InlineData("""[{"errno":0}]""", QuickConnectErrorKind.InvalidResponse)]
    [InlineData("[]", QuickConnectErrorKind.InvalidResponse)]
    [InlineData("""[{"errno":0,"server":{"serverID":"1"},"service":{"port":5001},"env":{"control_host":"a","relay_region":"b"}}]""", QuickConnectErrorKind.InvalidResponse)]
    [InlineData("""{"errno":0}""", QuickConnectErrorKind.InvalidResponse)]
    [InlineData("nonsense", QuickConnectErrorKind.InvalidResponse)]
    public async Task Control_answers_are_mapped_after_exactly_one_request(string answer, QuickConnectErrorKind expected)
    {
        var net = new Net { Responder = (_, _) => FakeNas.Json(answer) };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(expected, ex.Kind);
        Assert.Single(net.Requests);
    }

    [Fact]
    public async Task The_server_error_code_is_exposed()
    {
        var net = new Net { Responder = (_, _) => FakeNas.Json("""[{"errno":7}]""") };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(7, ex.Code);
    }

    [Fact]
    public async Task Relay_disabled_is_reported_after_the_tunnel_request()
    {
        var net = new Net
        {
            Responder = (request, body) => request.Method == HttpMethod.Post
                ? FakeNas.Json(body.Contains("request_tunnel", StringComparison.Ordinal) ? """[{"errno":19}]""" : Info(smartDnsHost: "x.example.com"))
                : Ping(ServerId),
        };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.RelayDisabled, ex.Kind);
        Assert.Equal(2, net.Requests.Count);
    }

    [Fact]
    public async Task Network_errors_on_the_control_channel_are_wrapped()
    {
        var net = new Net { Responder = (_, _) => throw new HttpRequestException("offline") };
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("my-nas"));

        Assert.Equal(QuickConnectErrorKind.Network, ex.Kind);
    }

    [Fact]
    public async Task Cancellation_is_not_wrapped()
    {
        var net = new Net { Responder = (_, _) => FakeNas.Json(Info()) };
        using var resolver = new QuickConnectResolver(net);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => resolver.ResolveAsync("my-nas", cts.Token));
    }
}
