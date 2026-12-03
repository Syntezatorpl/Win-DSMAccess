using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Authentication;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Regression tests for the managed TLS path. They use only API that already existed before the fix, so each of them was run
/// against the old ManagedTlsHandler as well and failed there.
/// </summary>
[Collection(ManagedTlsCollection.Name)]
public class ManagedTlsRegressionTests
{
    /// <summary>
    /// Old behaviour: the handshake ran synchronously inside Task.Run; cancelling or disposing could not interrupt the blocked read, so
    /// the thread and the socket stayed with a server that never sends its ServerHello.
    /// </summary>
    [Fact]
    public async Task Disposing_the_managed_handler_closes_a_socket_whose_server_never_sends_a_server_hello()
    {
        using var server = new TlsTestServer(null, TlsTestServer.Behavior.NoServerHello);
        var client = new HttpClient(new ManagedTlsHandler(null));
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/", cancel.Token));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"the cancelled request returned after {watch.Elapsed}");
        Assert.True(await Eventually.TrueAsync(() => server.Connections == 1, TimeSpan.FromSeconds(5)));

        client.Dispose();

        Assert.True(await Eventually.TrueAsync(() => server.ClosedByClient == 1, TimeSpan.FromSeconds(5)), "the abandoned handshake kept its socket open");
    }

    /// <summary>
    /// Old behaviour: the chain was built without an application policy, so a leaf valid only for client authentication was not flagged;
    /// with a saved exception it was accepted as a server certificate. SChannel (the primary path) refuses it.
    /// </summary>
    [Fact]
    public async Task Managed_path_refuses_a_pinned_certificate_that_is_only_valid_for_client_authentication()
    {
        using var certificate = TestCertificates.Create(usages: [TestCertificates.ClientAuth]);
        using var server = new TlsTestServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate));
        using var client = new HttpClient(new ManagedTlsHandler(policy));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/webapi/query.cgi"));

        var rejection = CertificateRejectedException.Find(ex);
        Assert.NotNull(rejection);
        Assert.True(rejection.Problems.HasFlag(CertificateProblems.InvalidChain), rejection.Problems.ToString());
        Assert.False(rejection.CanBeApproved);
        Assert.Empty(server.Requests);
    }

    private sealed class ThrowingHandler(Func<Exception> error) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            throw error();
        }
    }

    /// <summary>
    /// Old behaviour: the fallback was refused whenever the exception text contained the English word "certificate", so the same handshake
    /// failure fell back on a Polish Windows and did not on an English one.
    /// </summary>
    [Theory]
    [InlineData("Authentication failed because the platform does not support the certificate key algorithm.")]
    [InlineData("Uwierzytelnianie nie powiodło się, ponieważ zdalna strona wysłała alert TLS: 'ProtocolVersion'.")]
    [InlineData("Authentication failed because the remote party sent a TLS alert: 'ProtocolVersion'.")]
    public async Task A_tls_handshake_failure_falls_back_to_managed_tls_whatever_the_language_of_its_message(string message)
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate);
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", server.Port), CertificateFingerprint.Compute(certificate));
        var primary = new ThrowingHandler(() => new HttpRequestException(
            HttpRequestError.SecureConnectionError, "The SSL connection could not be established, see inner exception.", new AuthenticationException(message)));
        using var adaptive = new AdaptiveTlsHandler(primary, policy);
        using var client = new HttpClient(adaptive, disposeHandler: false);

        using var response = await client.GetAsync($"https://127.0.0.1:{server.Port}/webapi/query.cgi");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(adaptive.UsesManagedTls);
        Assert.Single(server.Requests);
    }

    /// <summary>Old behaviour: any AuthenticationException in the chain counted, whatever stage of the request failed.</summary>
    [Fact]
    public async Task A_failure_outside_the_tls_handshake_stage_is_not_retried_over_managed_tls()
    {
        var thrown = new HttpRequestException(HttpRequestError.ConnectionError, "Proxy authentication failed.", new AuthenticationException("NTLM"));
        var primary = new ThrowingHandler(() => thrown);
        using var adaptive = new AdaptiveTlsHandler(primary, null);
        using var client = new HttpClient(adaptive, disposeHandler: false);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("https://127.0.0.1:9/"));

        Assert.Same(thrown, ex);
        Assert.False(adaptive.UsesManagedTls);
    }

    // ------------------------------------------------------------ host names (old: no IDN, no trailing dot, "*.com" accepted)

    [Theory]
    [InlineData("*.com", "example.com", false)] // a wildcard needs at least two labels after it
    [InlineData("*.example.com", "nas.example.com.", true)] // absolute (trailing dot) form of the same name
    [InlineData("nas.example.com", "NAS.EXAMPLE.COM.", true)]
    [InlineData("n*.example.com", "nas.example.com", false)] // partial-label wildcards are not honoured
    public void Wildcards_and_trailing_dots_follow_rfc_6125(string san, string host, bool expected)
    {
        using var certificate = TestCertificates.Create(dnsNames: [san]);

        Assert.Equal(expected, CertificateHostName.Matches(certificate, host));
    }

    [Fact]
    public void An_internationalized_host_matches_the_a_label_in_the_certificate()
    {
        var aLabel = new IdnMapping().GetAscii("nås.example");
        using var certificate = TestCertificates.Create(dnsNames: [aLabel]);

        Assert.True(CertificateHostName.Matches(certificate, "nås.example"));
        Assert.True(CertificateHostName.Matches(certificate, "NÅS.example"));
        Assert.True(CertificateHostName.Matches(certificate, aLabel));
        Assert.False(CertificateHostName.Matches(certificate, "nas.example"));
    }

    [Fact]
    public void An_ipv6_host_matches_with_or_without_brackets_and_never_a_dns_san()
    {
        using var withIp = TestCertificates.Create(ips: [IPAddress.IPv6Loopback]);
        using var withName = TestCertificates.Create(dnsNames: ["::1"]);

        Assert.True(CertificateHostName.Matches(withIp, "::1"));
        Assert.True(CertificateHostName.Matches(withIp, "[::1]"));
        Assert.True(CertificateHostName.Matches(withIp, "0:0:0:0:0:0:0:1"));
        Assert.False(CertificateHostName.Matches(withIp, "127.0.0.1"));
        Assert.False(CertificateHostName.Matches(withName, "[::1]"));
    }

    [Fact]
    public void The_common_name_counts_only_without_a_san_extension()
    {
        using var noSan = TestCertificates.Create(subject: "CN=nas.example.com", noSan: true);
        using var otherSan = TestCertificates.Create(subject: "CN=nas.example.com", dnsNames: ["other.example.com"]);

        Assert.True(CertificateHostName.Matches(noSan, "nas.example.com"));
        Assert.False(CertificateHostName.Matches(otherSan, "nas.example.com"));
    }
}

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class ManagedTlsCollection
{
    /// <summary>Socket and handle measurements need the process to themselves.</summary>
    public const string Name = "Managed TLS resources";
}
