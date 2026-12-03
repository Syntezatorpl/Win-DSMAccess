using System.Net.Security;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Security;

/// <summary>SHA-256 fingerprint helpers: uppercase hex pairs joined by ':'.</summary>
public static class CertificateFingerprint
{
    public static string FromDer(byte[] der) => Format(SHA256.HashData(der));

    public static string Compute(X509Certificate2 certificate) => FromDer(certificate.RawData);

    public static string Format(byte[] hash) => string.Join(':', hash.Select(b => b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

    /// <summary>Removes separators and upper-cases, so "aa:bb" and "AABB" compare equal.</summary>
    public static string Normalize(string fingerprint) =>
        new(fingerprint.Where(Uri.IsHexDigit).Select(char.ToUpperInvariant).ToArray());

    public static bool AreEqual(string? a, string? b) =>
        a is not null && b is not null && Normalize(a).Length > 0 && Normalize(a) == Normalize(b);
}

/// <summary>Why a server certificate failed validation. Several flags can be set at once.</summary>
[Flags]
public enum CertificateProblems
{
    None = 0,

    /// <summary>The chain does not end at a root Windows trusts (self-signed, private CA, incomplete chain, unknown revocation state).</summary>
    UntrustedIssuer = 1,

    /// <summary>The certificate does not name the host that was contacted.</summary>
    NameMismatch = 2,

    /// <summary>The certificate (or an issuer) has expired or is not valid yet.</summary>
    OutsideValidityPeriod = 4,

    /// <summary>The server presented no certificate.</summary>
    Missing = 8,

    /// <summary>A certificate of the chain is revoked or explicitly distrusted.</summary>
    Revoked = 16,

    /// <summary>Any other chain defect: invalid signature, wrong key usage, invalid constraints or extensions.</summary>
    InvalidChain = 32,
}

/// <summary>Non-secret facts about the presented leaf certificate, shown in the trust dialog.</summary>
public sealed record CertificateDetails(string Fingerprint, string Subject, string Issuer, DateTimeOffset NotBefore, DateTimeOffset NotAfter)
{
    public static CertificateDetails From(X509Certificate2 certificate) => new(
        CertificateFingerprint.Compute(certificate),
        certificate.Subject,
        certificate.Issuer,
        new DateTimeOffset(certificate.NotBefore.ToUniversalTime(), TimeSpan.Zero),
        new DateTimeOffset(certificate.NotAfter.ToUniversalTime(), TimeSpan.Zero));
}

/// <summary>
/// The verdict of one TLS handshake that was refused: the real peer (host and port actually contacted), the reasons and the
/// presented certificate. It travels inside the exception of that very attempt (<see cref="CertificateRejectedException"/>),
/// never through shared state, so concurrent requests cannot see each other's result.
/// </summary>
/// <param name="CanBeApproved">True only when the user may add an exception for this certificate (see <see cref="ServerTrustPolicy"/>).</param>
public sealed record CertificateRejection(string Host, int Port, CertificateProblems Problems, CertificateDetails? Certificate, bool CanBeApproved)
{
    public string? Fingerprint => Certificate?.Fingerprint;
}

/// <summary>Thrown by the certificate check of a handshake; the TLS stack surfaces it as the inner exception of the failure.</summary>
public sealed class CertificateRejectedException : AuthenticationException
{
    public CertificateRejectedException(CertificateRejection rejection, Exception? inner = null)
        : base($"The certificate of {rejection.Host}:{rejection.Port} was rejected ({rejection.Problems}).", inner)
    {
        Rejection = rejection;
    }

    public CertificateRejection Rejection { get; }

    /// <summary>The rejection carried by <paramref name="error"/> or one of its inner exceptions, or null for any other failure.</summary>
    public static CertificateRejection? Find(Exception? error)
    {
        for (var current = error; current is not null; current = current.InnerException)
        {
            if (current is CertificateRejectedException rejected)
            {
                return rejected.Rejection;
            }
        }

        return null;
    }
}

/// <summary>Maps the TLS stack's verdict (policy errors plus chain status) to <see cref="CertificateProblems"/>.</summary>
public static class CertificateProblemClassifier
{
    private const X509ChainStatusFlags IssuerFlags =
        X509ChainStatusFlags.UntrustedRoot | X509ChainStatusFlags.PartialChain
        | X509ChainStatusFlags.RevocationStatusUnknown | X509ChainStatusFlags.OfflineRevocation;

    private const X509ChainStatusFlags TimeFlags = X509ChainStatusFlags.NotTimeValid | X509ChainStatusFlags.NotTimeNested;

    private const X509ChainStatusFlags RevokedFlags = X509ChainStatusFlags.Revoked | X509ChainStatusFlags.ExplicitDistrust;

    public static CertificateProblems Classify(SslPolicyErrors errors, X509Chain? chain) =>
        Classify(errors, chain?.ChainStatus.Aggregate(X509ChainStatusFlags.NoError, (all, s) => all | s.Status));

    /// <param name="chainStatus">Combined chain status; null when unknown (then chain errors count as an untrusted issuer).</param>
    public static CertificateProblems Classify(SslPolicyErrors errors, X509ChainStatusFlags? chainStatus)
    {
        var problems = CertificateProblems.None;
        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNotAvailable))
        {
            problems |= CertificateProblems.Missing;
        }

        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateNameMismatch))
        {
            problems |= CertificateProblems.NameMismatch;
        }

        if (errors.HasFlag(SslPolicyErrors.RemoteCertificateChainErrors))
        {
            var status = chainStatus ?? X509ChainStatusFlags.NoError;
            if ((status & IssuerFlags) != 0)
            {
                problems |= CertificateProblems.UntrustedIssuer;
            }

            if ((status & TimeFlags) != 0)
            {
                problems |= CertificateProblems.OutsideValidityPeriod;
            }

            if ((status & RevokedFlags) != 0)
            {
                problems |= CertificateProblems.Revoked;
            }

            if ((status & ~(IssuerFlags | TimeFlags | RevokedFlags)) != 0)
            {
                problems |= CertificateProblems.InvalidChain;
            }

            if (status == X509ChainStatusFlags.NoError)
            {
                problems |= CertificateProblems.UntrustedIssuer; // a chain error without detail: treated as not trusted, never as valid
            }
        }

        return problems;
    }
}

public sealed record CertificateTrustRequest(DsmEndpoint Endpoint, CertificateRejection Certificate)
{
    public string Fingerprint => Certificate.Fingerprint ?? string.Empty;
}

/// <summary>Asks the user whether an untrusted certificate may be trusted. Must show an accessible modal dialog.</summary>
public delegate Task<bool> TrustPromptCallback(CertificateTrustRequest request, CancellationToken cancellationToken);

/// <summary>
/// Certificate policy of one connection: a <b>limited certificate exception</b>, not strict pinning.
/// <list type="number">
/// <item>A certificate Windows validates for the contacted host is accepted; a saved exception is not consulted (CA-signed renewals keep working).</item>
/// <item>Otherwise one saved SHA-256 fingerprint excuses exactly that leaf certificate, only on the endpoint's own host and port, and only
/// for <see cref="ExcusableProblems"/> (untrusted issuer, name mismatch, validity period).</item>
/// <item>Revoked or distrusted certificates, other chain defects and a missing certificate are never excused and never offered to the user.</item>
/// <item>Any other host or port (redirect target, terminal fallback route) gets the plain system verdict: no exception, no prompt.</item>
/// </list>
/// The policy is stateless per handshake: a rejection is returned to the caller of <see cref="Evaluate"/>, not stored.
/// </summary>
public sealed class ServerTrustPolicy
{
    /// <summary>The problems a user-approved exception may cover.</summary>
    public const CertificateProblems ExcusableProblems =
        CertificateProblems.UntrustedIssuer | CertificateProblems.NameMismatch | CertificateProblems.OutsideValidityPeriod;

    private readonly object _lock = new();
    private readonly Func<string, bool>? _persist;
    private string? _approved;
    private TrustPromptCallback? _prompt;

    public ServerTrustPolicy(
        DsmEndpoint endpoint,
        string? approvedFingerprint = null,
        Func<string, bool>? persistApprovedFingerprint = null,
        TrustPromptCallback? prompt = null)
    {
        Endpoint = endpoint;
        _approved = approvedFingerprint;
        _persist = persistApprovedFingerprint;
        Prompt = prompt;
    }

    public DsmEndpoint Endpoint { get; }

    /// <summary>
    /// Async callback used by the transport to ask the user; null means "never trust automatically". The sign-in window asks while it signs
    /// in; after the sign-in the session's own prompt replaces it. Read once per question, so a replacement made by
    /// another thread is never half seen.
    /// </summary>
    public TrustPromptCallback? Prompt
    {
        get => Volatile.Read(ref _prompt);
        set => Volatile.Write(ref _prompt, value);
    }

    /// <summary>
    /// Removes the prompt if it is a method of <paramref name="owner"/> (a window that closes), so the policy neither asks through the closed
    /// window nor keeps it reachable for the rest of the session. A prompt of anybody else, set meanwhile, is kept.
    /// </summary>
    public void ReleasePrompt(object owner)
    {
        ArgumentNullException.ThrowIfNull(owner);
        var current = Prompt;
        if (current is not null && ReferenceEquals(current.Target, owner))
        {
            Interlocked.CompareExchange(ref _prompt, null, current);
        }
    }

    public string? ApprovedFingerprint
    {
        get
        {
            lock (_lock)
            {
                return _approved;
            }
        }
    }

    public bool IsApproved(string fingerprint)
    {
        lock (_lock)
        {
            return CertificateFingerprint.AreEqual(_approved, fingerprint);
        }
    }

    /// <summary>Persists first; the in-memory approval is set only when persisting succeeded.</summary>
    public bool Approve(string fingerprint)
    {
        lock (_lock)
        {
            if (_persist is not null && !_persist(fingerprint))
            {
                return false;
            }

            _approved = fingerprint;
            return true;
        }
    }

    /// <summary>True when (<paramref name="host"/>, <paramref name="port"/>) is this policy's endpoint, the only place its exception applies.</summary>
    public bool Covers(string host, int port) =>
        port == Endpoint.Port && string.Equals(NormalizeHost(host), NormalizeHost(Endpoint.Host), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Pure decision for one handshake with the real peer. Returns null when the connection may proceed, otherwise the rejection
    /// (with <see cref="CertificateRejection.CanBeApproved"/> telling whether the user may be asked).
    /// </summary>
    public CertificateRejection? Evaluate(string peerHost, int peerPort, CertificateProblems problems, CertificateDetails? certificate)
    {
        if (problems == CertificateProblems.None)
        {
            return null;
        }

        var approvable = certificate is not null && Covers(peerHost, peerPort) && (problems & ~ExcusableProblems) == 0;
        if (approvable && IsApproved(certificate!.Fingerprint))
        {
            return null;
        }

        return new CertificateRejection(peerHost, peerPort, problems, certificate, approvable);
    }

    /// <summary>The verdict when no policy applies (QuickConnect, plain system trust): only a certificate without problems passes.</summary>
    public static CertificateRejection? EvaluateWithoutPolicy(string peerHost, int peerPort, CertificateProblems problems, CertificateDetails? certificate) =>
        problems == CertificateProblems.None ? null : new CertificateRejection(peerHost, peerPort, problems, certificate, CanBeApproved: false);

    /// <summary>
    /// Asks the user about <paramref name="rejection"/>. Returns true only when the rejection may be approved, the user trusted it AND
    /// the approval was persisted.
    /// <para>
    /// Concurrent requests: when this certificate was approved after this request's handshake failed (the dialog
    /// of another request that met the same certificate), the request is retried without asking again; an approval already in effect is
    /// not persisted a second time. The approval rules themselves are unchanged.
    /// </para>
    /// </summary>
    public async Task<bool> PromptAndApproveAsync(CertificateRejection rejection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        var prompt = Prompt;
        if (prompt is null || !rejection.CanBeApproved || rejection.Fingerprint is not { } fingerprint || !Covers(rejection.Host, rejection.Port))
        {
            return false;
        }

        if (IsApproved(fingerprint))
        {
            return true;
        }

        var trusted = await prompt(new CertificateTrustRequest(Endpoint, rejection), cancellationToken).ConfigureAwait(false);
        return trusted && (IsApproved(fingerprint) || Approve(fingerprint));
    }

    /// <summary>
    /// Folds only two spellings of one and the same peer: IPv6 literal brackets, and the IDN U-label / A-label forms of a DNS name (the
    /// system path reports the URI's host, the managed path the connect endpoint's A-label host). A trailing dot is not folded:
    /// "nas.local." stays another peer.
    /// </summary>
    private static string NormalizeHost(string host)
    {
        var bare = HostNames.WithoutBrackets(host);
        if (HostNames.AsAddress(bare) is not null || bare.EndsWith('.'))
        {
            return bare;
        }

        return HostNames.ToAscii(bare) ?? bare;
    }
}

/// <summary>
/// The one certificate check shared by every TLS path (system HTTP stack, managed TLS fallback, terminal WebSocket): it classifies the
/// verdict, applies the policy for the real peer and throws <see cref="CertificateRejectedException"/> on refusal.
/// </summary>
public static class TlsPeerValidator
{
    /// <exception cref="CertificateRejectedException">The certificate is not accepted for this peer.</exception>
    public static void Validate(ServerTrustPolicy? policy, string peerHost, int peerPort, X509Certificate? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        var problems = CertificateProblemClassifier.Classify(errors, chain);
        if (problems == CertificateProblems.None)
        {
            return;
        }

        CertificateDetails? details = null;
        if (certificate is X509Certificate2 typed)
        {
            details = CertificateDetails.From(typed);
        }
        else if (certificate is not null)
        {
            using var copy = X509CertificateLoader.LoadCertificate(certificate.GetRawCertData());
            details = CertificateDetails.From(copy);
        }

        var rejection = policy is null
            ? ServerTrustPolicy.EvaluateWithoutPolicy(peerHost, peerPort, problems, details)
            : policy.Evaluate(peerHost, peerPort, problems, details);
        if (rejection is not null)
        {
            throw new CertificateRejectedException(rejection);
        }
    }
}

/// <summary>
/// HttpClientHandler running <see cref="TlsPeerValidator"/> for the host and port of the request that opens the connection (with redirects
/// off, the only authority this handler connects to). Cookies are kept in a per-handler container (in-memory only).
/// Redirects are never followed here: the requests carry <c>_sid</c>/<c>SynoToken</c> (and POST bodies may carry passwords); the
/// <see cref="SafeRedirectHandler"/> above decides about every hop before it is sent.
/// </summary>
public sealed class PinningHttpClientHandler : HttpClientHandler
{
    public PinningHttpClientHandler(ServerTrustPolicy? policy)
    {
        Policy = policy;
        AllowAutoRedirect = false;
        CheckCertificateRevocationList = false; // revocation policy of every TLS path: no check
        UseCookies = true;
        CookieContainer = new System.Net.CookieContainer();
        ServerCertificateCustomValidationCallback = (message, certificate, chain, errors) =>
            ValidateCertificate(message.RequestUri, certificate, chain, errors);
    }

    public ServerTrustPolicy? Policy { get; }

    /// <summary>Returns true when accepted; throws <see cref="CertificateRejectedException"/> otherwise (carried by the failed request).</summary>
    public bool ValidateCertificate(Uri? requestUri, X509Certificate2? certificate, X509Chain? chain, SslPolicyErrors errors)
    {
        TlsPeerValidator.Validate(Policy, requestUri?.DnsSafeHost ?? string.Empty, requestUri?.Port ?? 0, certificate, chain, errors);
        return true;
    }
}
