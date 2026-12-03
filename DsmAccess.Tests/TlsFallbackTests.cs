using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public class TlsFallbackTests
{
    private const string ServerId = "077000111";

    private const string Info = """
        [{"command":"get_server_info","errno":0,
          "server":{"serverID":"077000111","interface":[],"external":{"ip":"198.51.100.20"}},
          "service":{"port":5001,"ext_port":0},
          "env":{"control_host":"dec.quickconnect.to","relay_region":"fr1"},
          "smartdns":{"host":"x.example.com"},"version":1}]
        """;

    private const string Tunnel = """
        [{"command":"request_tunnel","errno":0,
          "server":{"serverID":"077000111","interface":[]},
          "service":{"port":5001,"ext_port":0,"relay_ip":"203.0.113.8","relay_port":32047,
                     "relay_dn":"synr-fr1.MYNAS.direct.quickconnect.to"},
          "env":{"control_host":"dec.quickconnect.to","relay_region":"fr1"},"version":1}]
        """;

    private static string Md5Hex(string text) => Convert.ToHexString(MD5.HashData(System.Text.Encoding.UTF8.GetBytes(text))).ToLowerInvariant();

    private sealed class Net(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<Uri> Pings { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Method == HttpMethod.Get)
            {
                Pings.Add(request.RequestUri!);
            }

            return Task.FromResult(responder(request));
        }
    }

    private static HttpResponseMessage ControlAnswer(HttpRequestMessage request) =>
        FakeNas.Json(request.Content!.ReadAsStringAsync().Result.Contains("request_tunnel", StringComparison.Ordinal) ? Tunnel : Info);

    [Fact]
    public async Task A_relay_name_whose_certificate_does_not_match_falls_back_to_the_alias_host()
    {
        // synr-fr1.<id>.direct.quickconnect.to presents a "*.re.cs.quickconnect.to" certificate: the TLS handshake is refused.
        var net = new Net(request =>
        {
            if (request.Method == HttpMethod.Post)
            {
                return ControlAnswer(request);
            }

            return request.RequestUri!.Host.StartsWith("synr-", StringComparison.OrdinalIgnoreCase)
                ? throw new HttpRequestException("The remote certificate is invalid according to the validation procedure: RemoteCertificateNameMismatch")
                : FakeNas.Json($$"""{"success":true,"ezid":"{{Md5Hex(ServerId)}}"}""");
        });
        using var resolver = new QuickConnectResolver(net);

        var route = await resolver.ResolveAsync("MYNAS");

        Assert.Equal(new QuickConnectRoute(new DsmEndpoint(true, "MYNAS.fr1.quickconnect.to", 443), QuickConnectRouteKind.Relay), route);
        Assert.Equal(["synr-fr1.mynas.direct.quickconnect.to", "mynas.fr1.quickconnect.to"], net.Pings.Select(p => p.Host)); // Uri lower-cases hosts
    }

    [Fact]
    public async Task The_alias_fallback_must_still_prove_it_is_the_requested_nas()
    {
        var net = new Net(request => request.Method == HttpMethod.Post
            ? ControlAnswer(request)
            : FakeNas.Json("""{"success":true,"ezid":"00000000000000000000000000000000"}"""));
        using var resolver = new QuickConnectResolver(net);

        var ex = await Assert.ThrowsAsync<QuickConnectException>(() => resolver.ResolveAsync("MYNAS"));

        Assert.Equal(QuickConnectErrorKind.SecureRouteUnavailable, ex.Kind);
        Assert.Contains("synr-fr1.mynas.direct.quickconnect.to:443 ezid does not match", ex.Details); // endpoints are canonical
        Assert.Contains("mynas.fr1.quickconnect.to:443 ezid does not match", ex.Details);
    }

    [Theory]
    [InlineData("*.fr1.quickconnect.to", "mynas.fr1.quickconnect.to", true)]
    [InlineData("*.fr1.quickconnect.to", "synr-fr1.mynas.direct.quickconnect.to", false)]
    [InlineData("*.re.cs.quickconnect.to", "synr-fr1.mynas.direct.quickconnect.to", false)]
    [InlineData("nas.example.com", "NAS.example.com", true)]
    [InlineData("nas.example.com", "other.example.com", false)]
    [InlineData("*.example.com", "a.b.example.com", false)]
    public void Host_names_are_matched_against_the_certificate_san(string san, string host, bool expected)
    {
        using var certificate = SelfSigned(b => b.AddDnsName(san));

        Assert.Equal(expected, CertificateHostName.Matches(certificate, host));
    }

    [Fact]
    public void An_ip_address_must_be_listed_as_an_ip_san()
    {
        using var withIp = SelfSigned(b => b.AddIpAddress(IPAddress.Parse("192.168.1.10")));
        using var withName = SelfSigned(b => b.AddDnsName("192.168.1.10"));

        Assert.True(CertificateHostName.Matches(withIp, "192.168.1.10"));
        Assert.False(CertificateHostName.Matches(withIp, "192.168.1.11"));
        Assert.False(CertificateHostName.Matches(withName, "192.168.1.10"));
    }

    private static X509Certificate2 SelfSigned(Action<SubjectAlternativeNameBuilder> san)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var builder = new SubjectAlternativeNameBuilder();
        san(builder);
        request.CertificateExtensions.Add(builder.Build());
        return request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));
    }
}
