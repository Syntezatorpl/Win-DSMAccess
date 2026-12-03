using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public class CertificatePinningTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string FingerprintA = "AA:BB:CC:DD";
    private const string FingerprintB = "11:22:33:44";

    internal static X509Certificate2 CreateSelfSigned(
        string name = "127.0.0.1", DateTimeOffset? notBefore = null, DateTimeOffset? notAfter = null, string? dnsName = null)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=" + name, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var san = new SubjectAlternativeNameBuilder();
        if (dnsName is null)
        {
            san.AddIpAddress(IPAddress.Loopback);
        }
        else
        {
            san.AddDnsName(dnsName);
        }

        request.CertificateExtensions.Add(san.Build());
        using var certificate = request.CreateSelfSigned(notBefore ?? DateTimeOffset.UtcNow.AddDays(-1), notAfter ?? DateTimeOffset.UtcNow.AddDays(30));
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }

    private static CertificateDetails Details(string fingerprint) =>
        new(fingerprint, "CN=nas", "CN=nas", DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));

    // ------------------------------------------------------------ fingerprint

    [Fact]
    public void Fingerprint_is_uppercase_colon_separated_sha256_of_the_der_bytes()
    {
        using var certificate = CreateSelfSigned();

        var fingerprint = CertificateFingerprint.Compute(certificate);

        Assert.Equal(95, fingerprint.Length);
        Assert.Matches("^([0-9A-F]{2}:){31}[0-9A-F]{2}$", fingerprint);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(certificate.RawData)), fingerprint.Replace(":", string.Empty));
        Assert.Equal(certificate.GetCertHashString(HashAlgorithmName.SHA256), fingerprint.Replace(":", string.Empty));
    }

    [Fact]
    public void Fingerprint_formatting_of_known_bytes()
    {
        Assert.Equal("00:0F:AB", CertificateFingerprint.Format([0x00, 0x0F, 0xAB]));
    }

    [Theory]
    [InlineData("aa:bb:cc", "AA:BB:CC", true)]
    [InlineData("AABBCC", "aa:bb:cc", true)]
    [InlineData("AA:BB:CC", "AA:BB:CD", false)]
    [InlineData("", "", false)]
    [InlineData(null, "AA", false)]
    public void Fingerprint_comparison_ignores_case_and_separators(string? a, string? b, bool equal)
    {
        Assert.Equal(equal, CertificateFingerprint.AreEqual(a, b));
    }

    // ------------------------------------------------------------ classification of the TLS verdict

    [Theory]
    [InlineData(SslPolicyErrors.None, X509ChainStatusFlags.NoError, CertificateProblems.None)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.UntrustedRoot, CertificateProblems.UntrustedIssuer)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.PartialChain, CertificateProblems.UntrustedIssuer)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.NotTimeValid,
        CertificateProblems.UntrustedIssuer | CertificateProblems.OutsideValidityPeriod)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.Revoked, CertificateProblems.Revoked)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.NotSignatureValid, CertificateProblems.InvalidChain)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.NotValidForUsage, CertificateProblems.InvalidChain)]
    [InlineData(SslPolicyErrors.RemoteCertificateChainErrors, X509ChainStatusFlags.NoError, CertificateProblems.UntrustedIssuer)]
    [InlineData(SslPolicyErrors.RemoteCertificateNameMismatch, X509ChainStatusFlags.NoError, CertificateProblems.NameMismatch)]
    [InlineData(SslPolicyErrors.RemoteCertificateNotAvailable, X509ChainStatusFlags.NoError, CertificateProblems.Missing)]
    public void The_tls_verdict_is_classified_into_reasons(SslPolicyErrors errors, X509ChainStatusFlags chain, CertificateProblems expected)
    {
        Assert.Equal(expected, CertificateProblemClassifier.Classify(errors, chain));
    }

    // ------------------------------------------------------------ policy decisions (limited certificate exception)

    [Fact]
    public void A_system_valid_certificate_is_accepted_even_with_a_different_pin_and_does_not_touch_the_pin()
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA);

        Assert.Null(policy.Evaluate("nas.local", 5001, CertificateProblems.None, Details(FingerprintB)));
        Assert.Equal(FingerprintA, policy.ApprovedFingerprint);
    }

    [Fact]
    public void An_untrusted_certificate_without_a_pin_is_rejected_with_its_own_reasons_and_nothing_is_stored()
    {
        var policy = new ServerTrustPolicy(Endpoint);

        var rejection = policy.Evaluate("nas.local", 5001, CertificateProblems.UntrustedIssuer, Details(FingerprintA));

        Assert.NotNull(rejection);
        Assert.Equal(FingerprintA, rejection.Fingerprint);
        Assert.Equal(CertificateProblems.UntrustedIssuer, rejection.Problems);
        Assert.Equal(("nas.local", 5001), (rejection.Host, rejection.Port));
        Assert.True(rejection.CanBeApproved);
        Assert.Null(policy.ApprovedFingerprint);
    }

    [Theory]
    [InlineData(CertificateProblems.UntrustedIssuer)]
    [InlineData(CertificateProblems.NameMismatch)]
    [InlineData(CertificateProblems.OutsideValidityPeriod)]
    [InlineData(CertificateProblems.UntrustedIssuer | CertificateProblems.NameMismatch | CertificateProblems.OutsideValidityPeriod)]
    public void A_pinned_certificate_is_accepted_for_the_excusable_problems_only(CertificateProblems problems)
    {
        var policy = new ServerTrustPolicy(Endpoint, "aa:bb:cc:dd");

        Assert.Null(policy.Evaluate("NAS.LOCAL", 5001, problems, Details(FingerprintA)));
    }

    [Theory]
    [InlineData(CertificateProblems.Revoked)]
    [InlineData(CertificateProblems.InvalidChain)]
    [InlineData(CertificateProblems.UntrustedIssuer | CertificateProblems.Revoked)]
    [InlineData(CertificateProblems.UntrustedIssuer | CertificateProblems.InvalidChain)]
    public void A_pin_never_excuses_revoked_or_defective_certificates_and_they_are_not_offered_to_the_user(CertificateProblems problems)
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA);

        var rejection = policy.Evaluate("nas.local", 5001, problems, Details(FingerprintA));

        Assert.NotNull(rejection);
        Assert.False(rejection.CanBeApproved);
    }

    [Fact]
    public void A_changed_certificate_is_rejected_with_its_new_fingerprint()
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA);

        var rejection = policy.Evaluate("nas.local", 5001, CertificateProblems.UntrustedIssuer, Details(FingerprintB));

        Assert.Equal(FingerprintB, rejection?.Fingerprint);
        Assert.True(rejection?.CanBeApproved);
        Assert.True(policy.IsApproved(FingerprintA));
    }

    [Theory]
    [InlineData("other.local", 5001)]
    [InlineData("nas.local", 5002)]
    [InlineData("nas.local.", 5001)]
    public void The_exception_is_bound_to_host_and_port_and_other_peers_get_the_system_verdict_only(string host, int port)
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA);

        var rejection = policy.Evaluate(host, port, CertificateProblems.UntrustedIssuer | CertificateProblems.NameMismatch, Details(FingerprintA));

        Assert.NotNull(rejection);
        Assert.False(rejection.CanBeApproved);
        Assert.Equal(host, rejection.Host);
        Assert.Null(policy.Evaluate(host, port, CertificateProblems.None, Details(FingerprintA)));
    }

    [Fact]
    public void A_missing_certificate_is_rejected_without_a_fingerprint_and_cannot_be_approved()
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA);

        var rejection = policy.Evaluate("nas.local", 5001, CertificateProblems.Missing, null);

        Assert.NotNull(rejection);
        Assert.Null(rejection.Fingerprint);
        Assert.False(rejection.CanBeApproved);
    }

    [Fact]
    public void Approving_a_new_fingerprint_replaces_the_old_one()
    {
        var policy = new ServerTrustPolicy(Endpoint, FingerprintA, _ => true);

        Assert.True(policy.Approve(FingerprintB));

        Assert.True(policy.IsApproved(FingerprintB));
        Assert.False(policy.IsApproved(FingerprintA));
        Assert.Null(policy.Evaluate("nas.local", 5001, CertificateProblems.UntrustedIssuer, Details(FingerprintB)));
    }

    [Fact]
    public void A_failed_persist_does_not_approve_the_certificate()
    {
        var policy = new ServerTrustPolicy(Endpoint, null, _ => false);

        Assert.False(policy.Approve(FingerprintA));

        Assert.False(policy.IsApproved(FingerprintA));
        Assert.NotNull(policy.Evaluate("nas.local", 5001, CertificateProblems.UntrustedIssuer, Details(FingerprintA)));
    }

    [Fact]
    public async Task A_rejection_that_cannot_be_approved_is_never_shown_to_the_user()
    {
        var prompts = 0;
        var policy = new ServerTrustPolicy(Endpoint, null, _ => true, (_, _) =>
        {
            prompts++;
            return Task.FromResult(true);
        });

        var otherHost = new CertificateRejection("other.local", 5001, CertificateProblems.UntrustedIssuer, Details(FingerprintA), CanBeApproved: true);
        var revoked = new CertificateRejection("nas.local", 5001, CertificateProblems.Revoked, Details(FingerprintA), CanBeApproved: false);

        Assert.False(await policy.PromptAndApproveAsync(otherHost, CancellationToken.None));
        Assert.False(await policy.PromptAndApproveAsync(revoked, CancellationToken.None));
        Assert.Equal(0, prompts);
        Assert.Null(policy.ApprovedFingerprint);
    }

    [Fact]
    public void Approvals_are_persisted_per_host_and_port_and_survive_a_new_policy()
    {
        var store = new CredentialStore(new InMemorySecretStore());
        Assert.True(store.CreateTrustPolicy(Endpoint).Approve(FingerprintA));

        Assert.Equal(FingerprintA, store.ReadPinnedFingerprint(Endpoint).Value);
        Assert.Equal(FingerprintA, store.ReadPinnedFingerprint(new DsmEndpoint(true, "NAS.local", 5001)).Value);
        Assert.True(store.ReadPinnedFingerprint(new DsmEndpoint(true, "nas.local", 5002)).IsMissing);
        Assert.True(store.CreateTrustPolicy(Endpoint).IsApproved(FingerprintA));
        Assert.False(store.CreateTrustPolicy(new DsmEndpoint(true, "nas.local", 443)).IsApproved(FingerprintA));
    }

    [Fact]
    public void Handler_computes_the_fingerprint_of_the_presented_certificate_and_carries_it_in_the_exception()
    {
        using var certificate = CreateSelfSigned();
        var policy = new ServerTrustPolicy(new DsmEndpoint(true, "127.0.0.1", 5001));
        using var handler = new PinningHttpClientHandler(policy);

        var ex = Assert.Throws<CertificateRejectedException>(() =>
            handler.ValidateCertificate(new Uri("https://127.0.0.1:5001/"), certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));

        Assert.Equal(CertificateFingerprint.Compute(certificate), ex.Rejection.Fingerprint);
        Assert.Equal(certificate.Subject, ex.Rejection.Certificate!.Subject);

        Assert.True(policy.Approve(CertificateFingerprint.Compute(certificate)));
        Assert.True(handler.ValidateCertificate(new Uri("https://127.0.0.1:5001/"), certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));
    }

    [Fact]
    public void Handler_without_a_policy_only_accepts_system_valid_certificates()
    {
        using var certificate = CreateSelfSigned();
        using var handler = new PinningHttpClientHandler(null);

        Assert.True(handler.ValidateCertificate(new Uri("https://x/"), certificate, null, SslPolicyErrors.None));
        var ex = Assert.Throws<CertificateRejectedException>(() =>
            handler.ValidateCertificate(new Uri("https://x/"), certificate, null, SslPolicyErrors.RemoteCertificateChainErrors));
        Assert.False(ex.Rejection.CanBeApproved);
    }

    [Fact]
    public void Plain_http_transports_have_no_trust_policy()
    {
        var http = new DsmEndpoint(false, "nas.local", 5000);
        using var transport = new DsmTransport(http, new FakeNas(), new ServerTrustPolicy(Endpoint), TestConsent.For(http));
        Assert.Null(transport.TrustPolicy);
    }

    // ------------------------------------------------------------ prompt flow in the transport (simulated TLS)

    /// <summary>
    /// Behaves like the TLS layer: runs the shared policy for the real peer and fails the handshake the way SocketsHttpHandler does,
    /// with the rejection as inner exception of the HttpRequestException.
    /// </summary>
    private static Exception Handshake(ServerTrustPolicy policy, string fingerprint) =>
        policy.Evaluate("nas.local", 5001, CertificateProblems.UntrustedIssuer, Details(fingerprint)) is { } rejection
            ? new HttpRequestException("The SSL connection could not be established, see inner exception.", new CertificateRejectedException(rejection))
            : null!;

    private static DelegateHandler HandshakeHandler(ServerTrustPolicy policy, string fingerprint) => new((_, _) =>
    {
        if (Handshake(policy, fingerprint) is { } failure)
        {
            throw failure;
        }

        return Task.FromResult(FakeNas.Json("""{"success":true,"data":{}}"""));
    });

    [Fact]
    public async Task Untrusted_certificate_is_reported_with_its_fingerprint_when_nobody_can_be_asked()
    {
        var policy = new ServerTrustPolicy(Endpoint);
        var handler = HandshakeHandler(policy, FingerprintA);
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(FingerprintA, ex.Fingerprint);
        Assert.Equal(CertificateProblems.UntrustedIssuer, ex.Certificate?.Problems);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task The_async_prompt_is_invoked_and_the_request_is_retried_after_the_user_trusts_the_certificate()
    {
        var persisted = new List<string>();
        var requests = new List<CertificateTrustRequest>();
        var policy = new ServerTrustPolicy(Endpoint, null, f =>
        {
            persisted.Add(f);
            return true;
        }, async (request, _) =>
        {
            await Task.Yield();
            requests.Add(request);
            return true;
        });
        var handler = HandshakeHandler(policy, FingerprintA);
        using var transport = new DsmTransport(Endpoint, handler, policy);

        await transport.DiscoverAllAsync();

        Assert.Equal(2, handler.CallCount);
        var asked = Assert.Single(requests);
        Assert.Equal(Endpoint, asked.Endpoint);
        Assert.Equal(FingerprintA, asked.Fingerprint);
        Assert.Equal(CertificateProblems.UntrustedIssuer, asked.Certificate.Problems);
        Assert.Equal([FingerprintA], persisted);
    }

    [Fact]
    public async Task Declining_the_prompt_surfaces_the_untrusted_certificate_and_does_not_retry()
    {
        var persisted = 0;
        var policy = new ServerTrustPolicy(Endpoint, null, _ =>
        {
            persisted++;
            return true;
        }, (_, _) => Task.FromResult(false));
        var handler = HandshakeHandler(policy, FingerprintA);
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(FingerprintA, ex.Fingerprint);
        Assert.Equal(1, handler.CallCount);
        Assert.Equal(0, persisted);
        Assert.False(policy.IsApproved(FingerprintA));
    }

    [Fact]
    public async Task Trusting_without_being_able_to_persist_fails_instead_of_connecting()
    {
        var policy = new ServerTrustPolicy(Endpoint, null, _ => false, (_, _) => Task.FromResult(true));
        var handler = HandshakeHandler(policy, FingerprintA);
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task The_prompt_is_asked_only_once_per_call()
    {
        var prompts = 0;
        var policy = new ServerTrustPolicy(Endpoint, null, _ => true, (_, _) =>
        {
            prompts++;
            return Task.FromResult(true);
        });
        // The certificate changes on every handshake: the retry is rejected as well.
        var counter = 0;
        var handler = new DelegateHandler((_, _) => throw Handshake(policy, "FF:" + (counter++).ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal("FF:01", ex.Fingerprint);
        Assert.Equal(1, prompts);
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public async Task A_certificate_approved_after_this_handshake_failed_is_retried_without_asking_or_saving_again()
    {
        // Another request's dialog approved the certificate while this request's handshake was already refused.
        var prompts = 0;
        var persisted = 0;
        var policy = new ServerTrustPolicy(Endpoint, null, _ =>
        {
            persisted++;
            return true;
        }, (_, _) =>
        {
            prompts++;
            return Task.FromResult(true);
        });
        var refused = Handshake(policy, FingerprintA);
        Assert.True(policy.Approve(FingerprintA));
        var calls = 0;
        var handler = new DelegateHandler((_, _) => calls++ == 0 ? throw refused : Task.FromResult(FakeNas.Json("""{"success":true,"data":{}}""")));
        using var transport = new DsmTransport(Endpoint, handler, policy);

        await transport.DiscoverAllAsync();

        Assert.Equal(0, prompts);
        Assert.Equal(1, persisted); // only the approval itself
        Assert.Equal(2, handler.CallCount);
    }

    [Fact]
    public void Releasing_the_prompt_removes_only_a_method_of_the_closing_owner()
    {
        var closing = new PromptOwner();
        var session = new PromptOwner();
        var policy = new ServerTrustPolicy(Endpoint, prompt: closing.AskAsync);

        policy.ReleasePrompt(session);
        Assert.NotNull(policy.Prompt);

        policy.ReleasePrompt(closing);
        Assert.Null(policy.Prompt);

        // The session's prompt set before the sign-in window releases its own is kept.
        policy.Prompt = session.AskAsync;
        policy.ReleasePrompt(closing);
        Assert.Same(session, policy.Prompt!.Target);
    }

    [Fact]
    public async Task A_prompt_released_while_a_request_is_refused_is_not_called_and_the_request_fails_closed()
    {
        var owner = new PromptOwner();
        var policy = new ServerTrustPolicy(Endpoint, null, _ => true, owner.AskAsync);
        var handler = new DelegateHandler((_, _) =>
        {
            var failure = Handshake(policy, FingerprintA);
            policy.ReleasePrompt(owner); // the sign-in window closes at this moment
            throw failure;
        });
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(0, owner.Asked);
    }

    private sealed class PromptOwner
    {
        public int Asked { get; private set; }

        public Task<bool> AskAsync(CertificateTrustRequest request, CancellationToken cancellationToken)
        {
            Asked++;
            return Task.FromResult(true);
        }
    }

    [Fact]
    public async Task A_rejection_that_cannot_be_approved_is_reported_without_a_prompt()
    {
        var prompts = 0;
        var policy = new ServerTrustPolicy(Endpoint, null, _ => true, (_, _) =>
        {
            prompts++;
            return Task.FromResult(true);
        });
        var handler = new DelegateHandler((_, _) => throw new HttpRequestException("handshake failed", new CertificateRejectedException(
            policy.Evaluate("nas.local", 5001, CertificateProblems.Revoked, Details(FingerprintA))!)));
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.False(ex.Certificate!.CanBeApproved);
        Assert.Equal(0, prompts);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task Plain_network_errors_are_not_mistaken_for_certificate_errors()
    {
        var policy = new ServerTrustPolicy(Endpoint);
        var handler = new DelegateHandler((_, _) => throw new HttpRequestException("connection refused"));
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.Null(ex.Fingerprint);
    }

    /// <summary>
    /// Regression: with the former single "rejected fingerprint" slot of the policy, handshake A recorded FP-A, handshake B
    /// overwrote it with FP-B, and the first failure to be mapped took FP-B while the others became network errors (or an unrelated network
    /// error was reported as a certificate problem). Each failure must carry the verdict of its own attempt.
    /// </summary>
    [Fact]
    public async Task Concurrent_failures_keep_their_own_fingerprints_and_an_unrelated_network_error_stays_a_network_error()
    {
        var policy = new ServerTrustPolicy(Endpoint);
        var calls = 0;
        var allValidated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var validated = 0;
        var handler = new DelegateHandler(async (_, _) =>
        {
            var call = Interlocked.Increment(ref calls);
            Exception failure = call switch
            {
                1 => Handshake(policy, FingerprintA),
                2 => Handshake(policy, FingerprintB),
                _ => new HttpRequestException("No connection could be made because the target machine actively refused it."),
            };

            // Every handshake is validated before any failure is reported.
            if (Interlocked.Increment(ref validated) == 3)
            {
                allValidated.SetResult();
            }

            await allValidated.Task.WaitAsync(TimeSpan.FromSeconds(10));
            throw failure;
        });
        using var transport = new DsmTransport(Endpoint, handler, policy);

        var outcomes = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => Task.Run(async () =>
        {
            var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
            return (ex.Kind, ex.Fingerprint);
        })));

        Assert.Equal(
            new[] { (DsmErrorKind.Network, (string?)null), (DsmErrorKind.UntrustedCertificate, FingerprintB), (DsmErrorKind.UntrustedCertificate, FingerprintA) }
                .OrderBy(o => o.Item1).ThenBy(o => o.Item2, StringComparer.Ordinal),
            outcomes.OrderBy(o => o.Kind).ThenBy(o => o.Fingerprint, StringComparer.Ordinal));
    }

    // ------------------------------------------------------------ real TLS handshake against a loopback server

    /// <summary>TLS server on 127.0.0.1; the certificate may differ per accepted connection. Counts HTTP requests that got past TLS.</summary>
    internal sealed class LoopbackTlsServer : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        private readonly Func<int, X509Certificate2> _certificateFor;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<string> _requests = [];
        private int _connections;

        public LoopbackTlsServer(X509Certificate2 certificate)
            : this(_ => certificate)
        {
        }

        public LoopbackTlsServer(Func<int, X509Certificate2> certificateFor, Func<string, string>? respond = null)
        {
            _certificateFor = certificateFor;
            Respond = respond ?? (_ =>
            {
                const string Body = """{"success":true,"data":{"SYNO.API.Auth":{"path":"entry.cgi","minVersion":1,"maxVersion":7}}}""";
                return $"HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: {Body.Length}\r\nConnection: close\r\n\r\n{Body}";
            });
            _listener.Start();
            _ = Task.Run(AcceptLoopAsync);
        }

        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;

        private Func<string, string> Respond { get; }

        public int Connections => Volatile.Read(ref _connections);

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

        private async Task AcceptLoopAsync()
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

                var index = Interlocked.Increment(ref _connections) - 1;
                _ = Task.Run(() => ServeAsync(client, _certificateFor(index)));
            }
        }

        private async Task ServeAsync(TcpClient client, X509Certificate2 certificate)
        {
            using (client)
            {
                try
                {
                    await using var ssl = new SslStream(client.GetStream(), false);
                    await ssl.AuthenticateAsServerAsync(certificate, false, System.Security.Authentication.SslProtocols.None, false);

                    var buffer = new byte[4096];
                    var text = new StringBuilder();
                    while (!text.ToString().Contains("\r\n\r\n", StringComparison.Ordinal))
                    {
                        var read = await ssl.ReadAsync(buffer);
                        if (read == 0)
                        {
                            return;
                        }

                        text.Append(Encoding.ASCII.GetString(buffer, 0, read));
                    }

                    lock (_requests)
                    {
                        _requests.Add(text.ToString());
                    }

                    await ssl.WriteAsync(Encoding.ASCII.GetBytes(Respond(text.ToString())));
                    await ssl.FlushAsync();
                }
                catch (Exception)
                {
                    // The client aborts the handshake when it does not trust the certificate.
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            _listener.Stop();
        }
    }

    [Fact]
    public async Task Real_handshake_with_a_self_signed_certificate_is_rejected_then_accepted_after_approval()
    {
        using var certificate = CreateSelfSigned();
        var expected = CertificateFingerprint.Compute(certificate);
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint);
        using var transport = new DsmTransport(endpoint, trustPolicy: policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(expected, ex.Fingerprint);
        Assert.True(ex.Certificate!.Problems.HasFlag(CertificateProblems.UntrustedIssuer));
        Assert.False(ex.Certificate.Problems.HasFlag(CertificateProblems.NameMismatch));
        Assert.Equal(certificate.Subject, ex.Certificate.Certificate!.Subject);
        Assert.True(ex.Certificate.CanBeApproved);
        Assert.Empty(server.Requests);

        Assert.True(policy.Approve(ex.Fingerprint!));
        await transport.DiscoverAllAsync();
        Assert.True(transport.Capabilities.Supports("SYNO.API.Auth"));
    }

    [Fact]
    public async Task Real_handshake_prompts_through_the_async_callback_and_connects()
    {
        using var certificate = CreateSelfSigned();
        var expected = CertificateFingerprint.Compute(certificate);
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        string? asked = null;
        var store = new CredentialStore(new InMemorySecretStore());
        var policy = store.CreateTrustPolicy(endpoint, (request, _) =>
        {
            asked = request.Fingerprint;
            return Task.FromResult(true);
        });
        using var transport = new DsmTransport(endpoint, trustPolicy: policy);

        await transport.DiscoverAllAsync();

        Assert.Equal(expected, asked);
        Assert.Equal(expected, store.ReadPinnedFingerprint(endpoint).ValueOrDefault);
    }

    [Fact]
    public async Task Real_handshake_reports_an_expired_certificate_and_the_chosen_policy_lets_its_exact_pin_cover_the_expiry()
    {
        using var certificate = CreateSelfSigned(notBefore: DateTimeOffset.UtcNow.AddDays(-30), notAfter: DateTimeOffset.UtcNow.AddDays(-2));
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint);
        using var transport = new DsmTransport(endpoint, trustPolicy: policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.True(ex.Certificate!.Problems.HasFlag(CertificateProblems.OutsideValidityPeriod));
        Assert.True(ex.Certificate.CanBeApproved);
        Assert.True(ex.Certificate.Certificate!.NotAfter < DateTimeOffset.UtcNow);

        Assert.True(policy.Approve(ex.Fingerprint!));
        await transport.DiscoverAllAsync();
    }

    [Fact]
    public async Task Real_handshake_reports_a_name_mismatch_for_a_certificate_issued_to_another_host()
    {
        using var certificate = CreateSelfSigned(name: "other.example", dnsName: "other.example");
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        using var transport = new DsmTransport(endpoint, trustPolicy: new ServerTrustPolicy(endpoint));

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.True(ex.Certificate!.Problems.HasFlag(CertificateProblems.NameMismatch));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Real_concurrent_handshakes_with_different_certificates_report_only_fingerprints_that_were_presented()
    {
        using var first = CreateSelfSigned();
        using var second = CreateSelfSigned();
        var presented = new[] { CertificateFingerprint.Compute(first), CertificateFingerprint.Compute(second) };
        using var server = new LoopbackTlsServer(index => index % 2 == 0 ? first : second);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        using var transport = new DsmTransport(endpoint, trustPolicy: new ServerTrustPolicy(endpoint));

        var failures = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() => Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync()))));

        Assert.All(failures, f =>
        {
            Assert.Equal(DsmErrorKind.UntrustedCertificate, f.Kind);
            Assert.Contains(f.Fingerprint, presented);
            Assert.Equal(f.Fingerprint, f.Certificate!.Certificate!.Fingerprint);
        });
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task System_tls_path_carries_the_rejection_of_its_own_handshake_in_the_request_exception()
    {
        using var certificate = CreateSelfSigned();
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        using var client = new HttpClient(new PinningHttpClientHandler(new ServerTrustPolicy(endpoint)));

        var ex = await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync($"https://127.0.0.1:{server.Port}/webapi/query.cgi"));

        var rejection = CertificateRejectedException.Find(ex);
        Assert.NotNull(rejection);
        Assert.Equal(CertificateFingerprint.Compute(certificate), rejection.Fingerprint);
        Assert.Equal(("127.0.0.1", server.Port), (rejection.Host, rejection.Port));
        Assert.True(rejection.Problems.HasFlag(CertificateProblems.UntrustedIssuer));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Managed_tls_path_keeps_the_https_origin_so_the_same_origin_check_accepts_its_answers()
    {
        // ManagedTlsHandler rewrites the request to http:// internally and restores the https URI afterwards; the transport's
        // redirect/origin check compares that final URI with the requested one.
        using var certificate = CreateSelfSigned();
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(certificate));
        using var transport = new DsmTransport(endpoint, new ManagedTlsHandler(policy), policy);

        await transport.DiscoverAllAsync();

        Assert.True(transport.Capabilities.Supports("SYNO.API.Auth"));
    }

    [Fact]
    public async Task Managed_tls_path_reports_the_rejection_of_its_own_handshake()
    {
        using var certificate = CreateSelfSigned();
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint);
        using var transport = new DsmTransport(endpoint, new ManagedTlsHandler(policy), policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(CertificateFingerprint.Compute(certificate), ex.Fingerprint);
        Assert.True(ex.Certificate!.Problems.HasFlag(CertificateProblems.UntrustedIssuer));
        Assert.Equal(("127.0.0.1", server.Port), (ex.Certificate.Host, ex.Certificate.Port));
        Assert.Empty(server.Requests);
    }

    [Fact]
    public async Task Real_handshake_with_a_renewed_certificate_is_rejected_again_with_the_new_fingerprint()
    {
        using var oldCertificate = CreateSelfSigned();
        using var newCertificate = CreateSelfSigned();
        using var server = new LoopbackTlsServer(newCertificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var policy = new ServerTrustPolicy(endpoint, CertificateFingerprint.Compute(oldCertificate));
        using var transport = new DsmTransport(endpoint, trustPolicy: policy);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        Assert.Equal(CertificateFingerprint.Compute(newCertificate), ex.Fingerprint);
    }

    [Fact]
    public async Task Deleting_a_profile_clears_the_pin_so_the_certificate_is_verified_again()
    {
        using var certificate = CreateSelfSigned();
        using var server = new LoopbackTlsServer(certificate);
        var endpoint = new DsmEndpoint(true, "127.0.0.1", server.Port);
        var store = new CredentialStore(new InMemorySecretStore());
        var target = NasConnectionTarget.Direct(endpoint);
        var profile = new NasProfile(Guid.NewGuid(), "NAS", target, "alex", false);
        Assert.True(store.SaveProfile(profile).Succeeded);
        Assert.True(store.SavePinnedFingerprint(endpoint, CertificateFingerprint.Compute(certificate)).Succeeded);

        using (var pinned = new DsmTransport(endpoint, trustPolicy: store.CreateTrustPolicy(endpoint)))
        {
            await pinned.DiscoverAllAsync();
        }

        Assert.Equal(PinRemoval.Removed, store.RemoveProfile(profile).Pin);

        using var afterDelete = new DsmTransport(endpoint, trustPolicy: store.CreateTrustPolicy(endpoint));
        var ex = await Assert.ThrowsAsync<DsmException>(() => afterDelete.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
    }
}
