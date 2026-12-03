using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Tests.TestSupport;
using Xunit.Abstractions;

namespace DsmAccess.Tests;

/// <summary>
/// Lifetime, cancellation, resource ownership and certificate parity of the managed TLS path,
/// measured against loopback servers only. No certificate is installed anywhere; every chain ends at an untrusted root.
/// </summary>
[Collection(ManagedTlsCollection.Name)]
public class ManagedTlsTransportTests(ITestOutputHelper output)
{
    private static readonly TimeSpan ShortHandshake = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan Prompt = TimeSpan.FromSeconds(5);

    private static ManagedTlsHandler Managed(ServerTrustPolicy? policy = null, TimeSpan? handshake = null, IWebProxy? proxy = null) =>
        new(policy, null, proxy, handshake ?? ShortHandshake);

    private static async Task AssertReleasedAsync(ManagedTlsConnectionSet connections, string phase)
    {
        Assert.True(
            await Eventually.TrueAsync(() => connections.OpenConnections == 0 && connections.PendingTransportOperations == 0, Prompt),
            $"{phase}: {connections.OpenConnections} connection(s), {connections.PendingTransportOperations} transport operation(s) still pending");
        Assert.Equal(0, connections.LiveCertificates);
    }

    // ------------------------------------------------------------ cancellation in every phase

    [Fact]
    public async Task Cancelling_during_the_tcp_connect_ends_the_attempt()
    {
        var connections = new ManagedTlsConnectionSet();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancel = new CancellationTokenSource();

        var connect = ManagedTlsConnector.ConnectAsync("nas.example", 5001, null, connections, async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token); // a TCP connect that never completes
            throw new UnreachableException();
        }, TimeSpan.FromMinutes(5), cancel.Token).AsTask();
        await started.Task;
        cancel.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect.WaitAsync(Prompt));
        await AssertReleasedAsync(connections, "connect");
    }

    [Fact]
    public async Task Cancelling_during_a_handshake_without_server_hello_returns_at_once_and_the_deadline_closes_the_socket()
    {
        using var server = new TlsTestServer(null, TlsTestServer.Behavior.NoServerHello);
        using var handler = Managed();
        using var client = new HttpClient(handler, disposeHandler: false);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/", cancel.Token));
        var returned = watch.Elapsed;

        Assert.True(await Eventually.TrueAsync(() => server.ClosedByClient == 1, Prompt), "socket of the abandoned handshake still open");
        output.WriteLine($"request returned after {returned.TotalMilliseconds:0} ms; server saw the close after {watch.Elapsed.TotalMilliseconds:0} ms (handshake deadline {ShortHandshake.TotalMilliseconds:0} ms)");
        Assert.True(returned < Prompt);
        await AssertReleasedAsync(handler.Connections, "handshake");
    }

    [Fact]
    public async Task A_handshake_that_never_completes_fails_at_the_deadline_even_without_a_caller_token()
    {
        using var server = new TlsTestServer(null, TlsTestServer.Behavior.NoServerHello);
        using var handler = Managed();
        using var client = new HttpClient(handler, disposeHandler: false);

        var watch = Stopwatch.StartNew();
        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/"));

        output.WriteLine($"failed after {watch.Elapsed.TotalMilliseconds:0} ms: {DsmException.Chain(ex)}");
        Assert.True(watch.Elapsed < Prompt);
        Assert.Contains(Chain(ex), e => e is TimeoutException);
        Assert.False(TlsFallbackClassifier.IsTlsProtocolFailure(ex));
        await AssertReleasedAsync(handler.Connections, "deadline");
    }

    [Fact]
    public async Task Cancelling_a_stalled_response_read_aborts_the_connection()
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate, TlsTestServer.Behavior.NeverRespond);
        using var handler = Managed(Pinned(certificate, server.Port));
        using var client = new HttpClient(handler, disposeHandler: false);
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/", cancel.Token));

        Assert.True(watch.Elapsed < Prompt);
        Assert.Single(server.Requests);
        Assert.True(await Eventually.TrueAsync(() => server.ClosedByClient == 1, Prompt));
        await AssertReleasedAsync(handler.Connections, "read");
    }

    [Fact]
    public async Task Cancelling_a_stalled_upload_write_aborts_the_connection()
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate, TlsTestServer.Behavior.NeverReadAfterHandshake);
        using var handler = Managed(Pinned(certificate, server.Port));
        using var client = new HttpClient(handler, disposeHandler: false);
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1.5));
        using var body = new StreamContent(new ZeroStream(1L << 30));
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");

        var watch = Stopwatch.StartNew();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PostAsync($"https://127.0.0.1:{server.Port}/upload", body, cancel.Token));

        output.WriteLine($"stalled write cancelled after {watch.Elapsed.TotalMilliseconds:0} ms");
        Assert.True(watch.Elapsed < Prompt);
        Assert.Equal(1, server.Handshakes);
        await AssertReleasedAsync(handler.Connections, "write");
    }

    [Fact]
    public async Task Disposing_the_handler_aborts_a_pending_read_at_once()
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate, TlsTestServer.Behavior.NeverRespond);
        var handler = Managed(Pinned(certificate, server.Port));
        using var client = new HttpClient(handler, disposeHandler: false);

        var request = client.GetAsync($"https://127.0.0.1:{server.Port}/");
        Assert.True(await Eventually.TrueAsync(() => server.Requests.Count == 1, Prompt));
        Assert.Equal(1, handler.Connections.OpenConnections);
        handler.Dispose();

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => request.WaitAsync(Prompt));
        Assert.IsNotType<TimeoutException>(ex);
        await AssertReleasedAsync(handler.Connections, "dispose");
    }

    [Fact]
    public async Task Repeated_open_and_cancel_does_not_accumulate_connections_operations_or_handles()
    {
        const int Iterations = 60;
        using var server = new TlsTestServer(null, TlsTestServer.Behavior.NoServerHello);
        using var handler = Managed(handshake: TimeSpan.FromMilliseconds(500));
        using var client = new HttpClient(handler, disposeHandler: false);
        var url = $"https://127.0.0.1:{server.Port}/";

        await OpenAndCancelAsync(); // warm-up: JIT, pools
        await AssertReleasedAsync(handler.Connections, "warm-up");
        var handlesBefore = HandleCount();
        var threadsBefore = ThreadPool.ThreadCount;

        for (var i = 0; i < Iterations; i++)
        {
            await OpenAndCancelAsync();
        }

        await AssertReleasedAsync(handler.Connections, "repeated");
        Assert.True(await Eventually.TrueAsync(() => server.ClosedByClient == server.Connections, Prompt), $"{server.ClosedByClient} of {server.Connections} closed");
        var handlesAfter = HandleCount();
        output.WriteLine($"{Iterations} open/cancel cycles: handles {handlesBefore} -> {handlesAfter}, thread pool threads {threadsBefore} -> {ThreadPool.ThreadCount}, server connections {server.Connections}");
        Assert.True(handlesAfter - handlesBefore < Iterations / 2, $"handles grew from {handlesBefore} to {handlesAfter}");

        async Task OpenAndCancelAsync()
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(50));
            await Assert.ThrowsAnyAsync<Exception>(() => client.GetAsync(url, cancel.Token));
        }
    }

    private static int HandleCount()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    // ------------------------------------------------------------ certificate objects and policy

    [Fact]
    public async Task Every_certificate_object_of_the_managed_check_is_disposed_on_accept_reject_and_cancel()
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate);
        using var handler = Managed(new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", server.Port)));
        using var client = new HttpClient(handler, disposeHandler: false);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/")); // rejected
        Assert.Equal(0, handler.Connections.LiveCertificates);

        using var pinnedHandler = Managed(Pinned(certificate, server.Port));
        using var pinnedClient = new HttpClient(pinnedHandler, disposeHandler: false);
        using (var response = await pinnedClient.GetAsync($"https://127.0.0.1:{server.Port}/"))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode); // accepted
        }

        Assert.Equal(0, pinnedHandler.Connections.LiveCertificates);
    }

    [Fact]
    public void The_managed_chain_is_built_for_server_authentication_without_revocation_lookups()
    {
        using var chain = new X509Chain();

        ManagedTlsCertificateValidator.ConfigureServerAuthentication(chain.ChainPolicy, []);

        Assert.Equal(TestCertificates.ServerAuth, Assert.Single(chain.ChainPolicy.ApplicationPolicy.Cast<System.Security.Cryptography.Oid>()).Value);
        Assert.Equal(X509RevocationMode.NoCheck, chain.ChainPolicy.RevocationMode);
        Assert.Equal(X509ChainTrustMode.System, chain.ChainPolicy.TrustMode);
        Assert.Equal(X509VerificationFlags.NoFlag, chain.ChainPolicy.VerificationFlags);
        Assert.Empty(chain.ChainPolicy.CustomTrustStore);
    }

    [Fact]
    public void Validator_verdicts_for_usage_missing_and_undecodable_certificates()
    {
        using var serverAuth = TestCertificates.Create(usages: [TestCertificates.ServerAuth]);
        using var clientAuth = TestCertificates.Create(usages: [TestCertificates.ClientAuth]);
        var connections = new ManagedTlsConnectionSet();
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", 5001));

        var forServer = ManagedTlsCertificateValidator.Validate(policy, "127.0.0.1", 5001, [serverAuth.RawData], connections);
        var forClient = ManagedTlsCertificateValidator.Validate(policy, "127.0.0.1", 5001, [clientAuth.RawData], connections);
        var missing = ManagedTlsCertificateValidator.Validate(policy, "127.0.0.1", 5001, [], connections);
        var garbage = ManagedTlsCertificateValidator.Validate(policy, "127.0.0.1", 5001, [[0x30, 0x03, 0x01, 0x02, 0x03]], connections);

        Assert.Equal(CertificateProblems.UntrustedIssuer, forServer!.Problems);
        Assert.True(forServer.CanBeApproved);
        Assert.Equal(CertificateProblems.UntrustedIssuer | CertificateProblems.InvalidChain, forClient!.Problems);
        Assert.False(forClient.CanBeApproved);
        Assert.Equal(CertificateProblems.Missing, missing!.Problems);
        Assert.False(missing.CanBeApproved);
        Assert.Equal(CertificateProblems.InvalidChain, garbage!.Problems);
        Assert.False(garbage.CanBeApproved);
        Assert.Equal(0, connections.LiveCertificates);
    }

    [Fact]
    public void The_shared_validator_never_disposes_a_certificate_owned_by_the_tls_stack()
    {
        using var certificate = TestCertificates.Create();
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", 5001), CertificateFingerprint.Compute(certificate));

        Assert.Throws<CertificateRejectedException>(() => TlsPeerValidator.Validate(null, "127.0.0.1", 5001, certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));
        TlsPeerValidator.Validate(policy, "127.0.0.1", 5001, certificate, null, SslPolicyErrors.RemoteCertificateChainErrors);

        Assert.NotEmpty(certificate.RawData); // throws on a disposed certificate
        Assert.NotNull(certificate.Thumbprint);
    }

    [Fact]
    public void A_policy_covers_the_u_label_and_a_label_spellings_of_its_host_only()
    {
        var aLabel = new IdnMapping().GetAscii("nås.example");
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "nås.example", 5001));

        Assert.True(policy.Covers(aLabel, 5001));
        Assert.True(policy.Covers("NÅS.example", 5001));
        Assert.False(policy.Covers("nas.example", 5001));
        Assert.False(policy.Covers(aLabel + ".", 5001));
        Assert.True(new ServerTrustPolicy(new DsmEndpoint(true, "::1", 5001)).Covers("[::1]", 5001));
    }

    // ------------------------------------------------------------ primary / fallback parity on real handshakes

    private sealed record Outcome(bool Accepted, CertificateProblems Problems, bool CanBeApproved, string? Host, int Port, string? Fingerprint, string? Other)
    {
        public static Outcome Ok { get; } = new(true, CertificateProblems.None, false, null, 0, null, null);

        public static Outcome From(Exception ex) => CertificateRejectedException.Find(ex) is { } r
            ? new(false, r.Problems, r.CanBeApproved, r.Host, r.Port, r.Fingerprint, null)
            : new(false, CertificateProblems.None, false, null, 0, null, ex.GetType().Name);
    }

    private static async Task<Outcome> SendAsync(HttpMessageHandler handler, string url)
    {
        using var client = new HttpClient(handler);
        try
        {
            using var response = await client.GetAsync(url).WaitAsync(TimeSpan.FromSeconds(20));
            return Outcome.Ok;
        }
        catch (HttpRequestException ex)
        {
            return Outcome.From(ex);
        }
    }

    public enum ParityCase { SelfSignedIpv4, NameMismatch, ClientAuthOnly, NonCaIntermediate, SelfSignedIpv6, Ipv4CertificateOnIpv6 }

    [Theory]
    [InlineData(ParityCase.SelfSignedIpv4, false)]
    [InlineData(ParityCase.SelfSignedIpv4, true)]
    [InlineData(ParityCase.NameMismatch, false)]
    [InlineData(ParityCase.NameMismatch, true)]
    [InlineData(ParityCase.ClientAuthOnly, false)]
    [InlineData(ParityCase.ClientAuthOnly, true)]
    [InlineData(ParityCase.NonCaIntermediate, false)]
    [InlineData(ParityCase.NonCaIntermediate, true)]
    [InlineData(ParityCase.SelfSignedIpv6, false)]
    [InlineData(ParityCase.SelfSignedIpv6, true)]
    [InlineData(ParityCase.Ipv4CertificateOnIpv6, true)]
    public async Task System_and_managed_tls_reach_the_same_verdict(ParityCase kind, bool pinned)
    {
        var ipv6 = kind is ParityCase.SelfSignedIpv6 or ParityCase.Ipv4CertificateOnIpv6;
        if (ipv6 && !Socket.OSSupportsIPv6)
        {
            output.WriteLine("IPv6 not available: skipped");
            return;
        }

        var disposables = new List<X509Certificate2>();
        try
        {
            X509Certificate2 Track(X509Certificate2 c)
            {
                disposables.Add(c);
                return c;
            }

            var intermediates = new List<X509Certificate2>();
            var leaf = kind switch
            {
                ParityCase.NameMismatch => Track(TestCertificates.Create(subject: "CN=other.example", dnsNames: ["other.example"])),
                ParityCase.ClientAuthOnly => Track(TestCertificates.Create(usages: [TestCertificates.ClientAuth])),
                ParityCase.SelfSignedIpv6 => Track(TestCertificates.Create(subject: "CN=::1", ips: [IPAddress.IPv6Loopback])),
                ParityCase.NonCaIntermediate => NonCaChain(),
                _ => Track(TestCertificates.Create()),
            };

            X509Certificate2 NonCaChain()
            {
                var root = Track(TestCertificates.Create(subject: "CN=Test root", certificateAuthority: true));
                var notCa = Track(TestCertificates.Create(subject: "CN=Test intermediate that is not a CA", certificateAuthority: false, issuer: root));
                intermediates.Add(notCa);
                intermediates.Add(root);
                return Track(TestCertificates.Create(issuer: notCa));
            }

            // A chain is served from memory by the BouncyCastle server (TLS 1.2 for SChannel, 1.3 for the managed client): an SChannel
            // server could only send intermediates after .NET wrote them into CurrentUser\CA (see TlsTestServer).
            using IDisposable server = intermediates.Count > 0
                ? new BcTlsTestServer(leaf, chain: intermediates, allowTls12: true)
                : new TlsTestServer(leaf, address: ipv6 ? IPAddress.IPv6Loopback : IPAddress.Loopback);
            var port = server is BcTlsTestServer bc ? bc.Port : ((TlsTestServer)server).Port;
            var host = ipv6 ? "::1" : "127.0.0.1";
            var url = ipv6 ? $"https://[::1]:{port}/" : $"https://127.0.0.1:{port}/";
            var endpoint = new DsmEndpoint(true, host, port);
            ServerTrustPolicy Policy() => new(endpoint, pinned ? CertificateFingerprint.Compute(leaf) : null);

            var system = await SendAsync(new PinningHttpClientHandler(Policy()), url);
            var managed = await SendAsync(Managed(Policy(), TimeSpan.FromSeconds(10)), url);

            output.WriteLine($"{kind} pinned={pinned}: system {system}; managed {managed}");
            Assert.Equal(system, managed);
            if (kind != ParityCase.NonCaIntermediate) // that verdict is whatever Windows reports; only parity is asserted
            {
                var excusable = kind is ParityCase.SelfSignedIpv4 or ParityCase.NameMismatch or ParityCase.SelfSignedIpv6 or ParityCase.Ipv4CertificateOnIpv6;
                Assert.Equal(pinned && excusable, managed.Accepted);
            }
            if (kind == ParityCase.ClientAuthOnly)
            {
                Assert.True(managed.Problems.HasFlag(CertificateProblems.InvalidChain));
                Assert.False(managed.CanBeApproved);
            }
        }
        finally
        {
            foreach (var certificate in disposables)
            {
                certificate.Dispose();
            }
        }
    }

    /// <summary>
    /// Regression (store pollution): the parity case with an intermediate used to make .NET add the test intermediates and root to
    /// CurrentUser\CA on every run; from about 34 same-named intermediates there, Windows chain building failed with "An unknown chain
    /// building error occurred". Serving the same chain must not leave any of its certificates in a user or machine store.
    /// </summary>
    [Fact]
    public async Task Serving_a_chain_with_an_intermediate_writes_nothing_to_any_certificate_store()
    {
        using var root = TestCertificates.Create(subject: "CN=Test root", certificateAuthority: true);
        using var notCa = TestCertificates.Create(subject: "CN=Test intermediate that is not a CA", certificateAuthority: false, issuer: root);
        using var leaf = TestCertificates.Create(issuer: notCa);
        using (var server = new BcTlsTestServer(leaf, chain: [notCa, root], allowTls12: true))
        {
            var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
            var system = await SendAsync(new PinningHttpClientHandler(new ServerTrustPolicy(endpoint)), $"https://127.0.0.1:{server.Port}/");
            var managed = await SendAsync(Managed(new ServerTrustPolicy(endpoint), TimeSpan.FromSeconds(10)), $"https://127.0.0.1:{server.Port}/");
            Assert.Equal(system, managed);
            Assert.False(system.Accepted);
        }

        var ours = new[] { root.Thumbprint, notCa.Thumbprint, leaf.Thumbprint };
        foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
        {
            foreach (var name in new[] { StoreName.CertificateAuthority, StoreName.Root, StoreName.My, StoreName.TrustedPeople })
            {
                using var store = new X509Store(name, location);
                try
                {
                    store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
                }
                catch (CryptographicException)
                {
                    continue; // the store does not exist on this machine: nothing can be in it
                }

                Assert.DoesNotContain(store.Certificates.Cast<X509Certificate2>(), c => ours.Contains(c.Thumbprint));
            }
        }
    }

    // ------------------------------------------------------------ TLS 1.3 only server: real fallback, proxy, cookies

    private static bool SystemTlsHasTls13Client() => Environment.OSVersion.Version.Build >= 22000; // Windows 11 / Server 2022

    [Fact]
    public async Task Measured_system_tls_against_a_tls_1_3_only_server()
    {
        using var certificate = TestCertificates.Create();
        using var server = new Tls13OnlyServer(certificate);
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, server.Port);
        await using var ssl = new SslStream(tcp.GetStream(), false, (_, _, _, _) => true); // measurement only: nothing is sent

        Exception? failure = null;
        try
        {
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "127.0.0.1" }).WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (Exception ex) when (ex is AuthenticationException or IOException)
        {
            failure = ex;
        }

        output.WriteLine($"Windows {Environment.OSVersion.Version}: system TLS 1.3 client {(failure is null ? "available, negotiated " + ssl.SslProtocol : "unavailable: " + DsmException.Chain(failure))}");
        if (!SystemTlsHasTls13Client())
        {
            Assert.IsAssignableFrom<AuthenticationException>(failure);
        }
    }

    [Fact]
    public async Task A_tls_1_3_only_nas_is_reached_through_the_adaptive_handler_with_the_same_certificate_rules()
    {
        using var certificate = TestCertificates.Create();
        using var server = new Tls13OnlyServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);

        // Without an exception: refused with the certificate verdict, on whichever path did the handshake.
        using (var unpinned = new DsmTransport(endpoint, trustPolicy: new ServerTrustPolicy(endpoint)))
        {
            var ex = await Assert.ThrowsAsync<DsmException>(() => unpinned.DiscoverAllAsync());
            Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
            Assert.Equal(CertificateFingerprint.Compute(certificate), ex.Fingerprint);
            Assert.True(ex.Certificate!.CanBeApproved);
            Assert.Empty(server.Requests);
        }

        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate));
        var adaptive = new AdaptiveTlsHandler(new PinningHttpClientHandler(policy), policy);
        using var transport = new DsmTransport(endpoint, adaptive, policy);

        await transport.DiscoverAllAsync();

        output.WriteLine($"Windows {Environment.OSVersion.Version}: managed TLS used = {adaptive.UsesManagedTls}");
        Assert.True(transport.Capabilities.Supports("SYNO.API.Auth"));
        if (!SystemTlsHasTls13Client())
        {
            Assert.True(adaptive.UsesManagedTls);
        }
    }

    [Fact]
    public async Task Cookies_set_on_either_path_are_sent_on_the_other()
    {
        using var certificate = TestCertificates.Create();
        using var server = new Tls13OnlyServer(certificate, _ =>
            "HTTP/1.1 200 OK\r\nSet-Cookie: from_nas=2; Path=/; Secure\r\nContent-Length: 2\r\nConnection: close\r\n\r\n{}");
        var origin = new Uri($"https://127.0.0.1:{server.Port}/");
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", server.Port), CertificateFingerprint.Compute(certificate));
        var primary = new PinningHttpClientHandler(policy);
        primary.CookieContainer.SetCookies(origin, "id=session-1; Path=/");
        using var adaptive = new AdaptiveTlsHandler(primary, policy);
        using var client = new HttpClient(adaptive, disposeHandler: false);

        using (await client.GetAsync(new Uri(origin, "/first")))
        {
        }

        using (await client.GetAsync(new Uri(origin, "/second")))
        {
        }

        output.WriteLine($"managed TLS used = {adaptive.UsesManagedTls}");
        Assert.Contains("id=session-1", server.Requests[0], StringComparison.Ordinal);
        Assert.Contains("from_nas=2", server.Requests[1], StringComparison.Ordinal);
        Assert.Contains("from_nas=2", primary.CookieContainer.GetCookieHeader(origin), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_managed_path_refuses_a_target_the_system_path_reaches_through_a_proxy()
    {
        using var certificate = TestCertificates.Create();
        using var server = new TlsTestServer(certificate);
        var proxy = new WebProxy("http://proxy.invalid:3128") { BypassProxyOnLocal = false };
        var primary = new ThrowingTlsFailure();
        using var adaptive = AdaptiveTlsHandler.WithFallback(primary, Managed(Pinned(certificate, server.Port), proxy: proxy));
        using var client = new HttpClient(adaptive, disposeHandler: false);

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/"));

        Assert.Equal(ManagedTlsUnavailableReason.ProxyNotSupported, ManagedTlsUnavailableException.Find(ex)?.Reason);
        Assert.Equal(0, server.Connections); // no TLS with anybody
        Assert.False(adaptive.UsesManagedTls);
    }

    [Fact]
    public void The_fallback_inherits_proxy_and_cookies_of_the_system_path()
    {
        var proxy = new WebProxy("http://proxy.invalid:3128");
        using var proxied = new HttpClientHandler { Proxy = proxy, UseProxy = true };
        using var direct = new HttpClientHandler { UseProxy = false };
        using var pinning = new PinningHttpClientHandler(null);

        Assert.Same(proxy, AdaptiveTlsHandler.ProxyOf(proxied));
        Assert.Null(AdaptiveTlsHandler.ProxyOf(direct));
        Assert.Same(HttpClient.DefaultProxy, AdaptiveTlsHandler.ProxyOf(pinning));
        Assert.Same(pinning.CookieContainer, AdaptiveTlsHandler.CookiesOf(pinning));
        Assert.True(ProxyRouting.Applies(proxy, new Uri("https://nas.example:5001/")));
        Assert.False(ProxyRouting.Applies(new WebProxy("http://proxy.invalid:3128", BypassOnLocal: true), new Uri("https://127.0.0.1:5001/")));
        Assert.False(ProxyRouting.Applies(null, new Uri("https://nas.example:5001/")));
    }

    [Fact]
    public async Task Plain_http_requests_never_use_the_managed_path()
    {
        using var handler = Managed();
        using var client = new HttpClient(handler, disposeHandler: false);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetAsync("http://127.0.0.1:9/"));
        Assert.Equal(0, handler.Connections.OpenConnections);
    }

    [Theory]
    [InlineData(HttpRequestError.SecureConnectionError, true, false, true)]
    [InlineData(HttpRequestError.SecureConnectionError, false, false, false)] // end of stream during the handshake: transport, not TLS
    [InlineData(HttpRequestError.SecureConnectionError, true, true, false)] // certificate verdict
    [InlineData(HttpRequestError.ConnectionError, true, false, false)]
    [InlineData(HttpRequestError.NameResolutionError, true, false, false)]
    [InlineData(HttpRequestError.ProxyTunnelError, true, false, false)]
    public void The_fallback_classification_uses_stage_and_type_only(HttpRequestError stage, bool authentication, bool certificate, bool expected)
    {
        Exception inner = certificate
            ? new CertificateRejectedException(new CertificateRejection("nas", 5001, CertificateProblems.UntrustedIssuer, null, true))
            : authentication ? new AuthenticationException("x") : new IOException("x");
        var http = new HttpRequestException(stage, "x", inner);

        Assert.Equal(expected, TlsFallbackClassifier.IsTlsProtocolFailure(http));
        Assert.Equal(expected, TlsFallbackClassifier.IsTlsProtocolFailure(new WebSocketException("Unable to connect to the remote server", http)));
    }

    // ------------------------------------------------------------ terminal WebSocket

    [Fact]
    public async Task The_terminal_reaches_a_tls_1_3_only_nas_and_sends_its_cookie_only_after_the_certificate_check()
    {
        using var certificate = TestCertificates.Create();
        using var server = new Tls13OnlyServer(certificate, _ => "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
        var endpoint = new DsmEndpoint(true, "127.0.0.1", 5001);
        using var transport = new DsmTransport(endpoint, new FakeNas(), new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate)));
        transport.AdoptSession("sid-terminal", null);
        var first = new TaskCompletionSource<TerminalEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        var socket = new ContainerTerminalSocket(transport, "web", TerminalRole.Monitor, null, e => first.TrySetResult(e))
        {
            ConnectOverride = async (_, token) =>
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, server.Port, token);
                return tcp.GetStream();
            },
        };

        await socket.StartAsync();
        var e = await first.Task.WaitAsync(TimeSpan.FromSeconds(20));

        output.WriteLine($"Windows {Environment.OSVersion.Version}: terminal used managed TLS = {socket.UsesManagedTls}; event {e}");
        Assert.IsType<TerminalAddressRefused>(e); // the fixture's 403 after a successful TLS 1.3 handshake
        var upgrade = Assert.Single(server.Requests);
        Assert.StartsWith("GET /docker/ws ", upgrade, StringComparison.Ordinal);
        Assert.Contains("Cookie: id=sid-terminal", upgrade, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Origin: https://127.0.0.1:5001", upgrade, StringComparison.OrdinalIgnoreCase);
        if (!SystemTlsHasTls13Client())
        {
            Assert.True(socket.UsesManagedTls);
        }

        await socket.CloseAsync();
        Assert.True(socket.StopComplete);
        await AssertReleasedAsync(socket.ManagedConnections, "terminal close");
    }

    [Fact]
    public async Task The_terminal_retry_refuses_an_untrusted_certificate_without_sending_the_cookie()
    {
        using var certificate = TestCertificates.Create();
        using var server = new Tls13OnlyServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", 5001);
        using var transport = new DsmTransport(endpoint, new FakeNas(), new ServerTrustPolicy(endpoint));
        transport.AdoptSession("sid-terminal", null);
        var first = new TaskCompletionSource<TerminalEvent>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var socket = new ContainerTerminalSocket(transport, "web", TerminalRole.Monitor, null, e => first.TrySetResult(e))
        {
            ConnectOverride = async (_, token) =>
            {
                var tcp = new TcpClient();
                await tcp.ConnectAsync(IPAddress.Loopback, server.Port, token);
                return tcp.GetStream();
            },
        };

        await socket.StartAsync();
        var e = await first.Task.WaitAsync(TimeSpan.FromSeconds(20));

        var rejected = Assert.IsType<TerminalCertificateRejected>(e);
        Assert.Equal(("127.0.0.1", 5001), (rejected.Rejection.Host, rejected.Rejection.Port));
        Assert.Empty(server.Requests);
    }

    // ------------------------------------------------------------ helpers

    private static ServerTrustPolicy Pinned(X509Certificate2 certificate, int port) =>
        new(new DsmEndpoint(true, "127.0.0.1", port), CertificateFingerprint.Compute(certificate));

    private static IEnumerable<Exception> Chain(Exception ex)
    {
        for (var current = ex; current is not null; current = current.InnerException)
        {
            yield return current;
        }
    }

    private sealed class ThrowingTlsFailure : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new HttpRequestException(HttpRequestError.SecureConnectionError, "handshake failed", new AuthenticationException("protocol_version"));
    }

    /// <summary>A long body produced on demand (no large allocation).</summary>
    private sealed class ZeroStream(long length) : Stream
    {
        private long _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _position; set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - _position);
            Array.Clear(buffer, offset, n);
            _position += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
