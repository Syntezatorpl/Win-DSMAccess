using System.Globalization;

namespace DsmAccess.Core.Networking;

public enum DsmErrorKind
{
    InvalidEndpoint,
    Network,
    UntrustedCertificate,
    Decoding,
    InvalidResponse,
    Cancelled,
    UnsupportedApi,
    UnsupportedApiVersion,
    SessionExpired,
    InvalidCredentials,
    AccountDisabled,
    PermissionDenied,
    NeedsOtp,
    BadOtp,
    OtpEnforced,
    PasswordMustChange,
    ApiError,
    ItemOperationFailed,
    SecureSignInExpired,
    SecureSignInDenied,
    SecureSignInRevoked,

    /// <summary>Plain HTTP without the user's explicit consent (or for a target where HTTP is never allowed).</summary>
    InsecureTransportRefused,

    /// <summary>The NAS answered with an HTTP redirect; redirects are never followed by credential-bearing requests.</summary>
    RedirectRefused,

    /// <summary>The answer exceeded the size limit of its endpoint; reading stopped at the limit.</summary>
    ResponseTooLarge,

    /// <summary>
    /// A name, path or identifier received from the NAS cannot be sent back unchanged (it held malformed UTF-8 that was replaced for
    /// display, or is not an exact value); the request was refused before anything was sent.
    /// </summary>
    UnusableIdentifier,

    /// <summary>
    /// A download request was answered with something that is not the file: <see cref="DsmException.Detail"/> is "page" for a
    /// web page such as a sign-in or gateway page, "empty" for an empty answer where the endpoint always sends content. Nothing was written.
    /// </summary>
    UnexpectedDownload,

    /// <summary>
    /// A read-modify-write was refused before anything was sent because the NAS no longer holds what the edit was based on (another
    /// administrator or client changed it since it was read). <see cref="DsmException.Detail"/> names the changed fields or objects.
    /// </summary>
    ConcurrentChange,
}

/// <summary>
/// Error raised by the DSM networking core. The UI maps <see cref="Kind"/> to a localized message;
/// <see cref="Exception.Message"/> is an English diagnostic text only.
/// </summary>
public sealed class DsmException : Exception
{
    public DsmException(DsmErrorKind kind, string? message = null, Exception? inner = null)
        : base(message ?? kind.ToString(), inner)
    {
        Kind = kind;
    }

    public DsmErrorKind Kind { get; }

    /// <summary>
    /// The DSM error code of the answer: DSM read the request and refused it. Never an HTTP status: that is
    /// <see cref="HttpStatus"/>, and a code here is what <see cref="ProvesNotApplied"/> treats as proof.
    /// </summary>
    public int? Code { get; init; }

    /// <summary>
    /// The HTTP status of an answer that is not a DSM answer, e.g. the 3xx of a refused redirect (<see cref="DsmErrorKind.RedirectRefused"/>).
    /// A server or proxy may have acted on the request before answering it, so this status is never proof that nothing was applied.
    /// </summary>
    public int? HttpStatus { get; init; }

    /// <summary>Code of the first failed item (same item as <see cref="Item"/>).</summary>
    public int? ItemCode { get; init; }

    /// <summary>Path, name or id of the first failed item; every failed item is in <see cref="ItemErrors"/>.</summary>
    public string? Item { get; init; }

    /// <summary>
    /// Every per-item entry of the DSM error body, in the order the NAS sent them; empty when there were none. Kept even when a global
    /// error (session expiry) takes precedence, so no item failure is silently dropped.
    /// </summary>
    public IReadOnlyList<DsmErrorDetail> ItemErrors { get; init; } = [];
    public string? ApiName { get; init; }
    public string? Detail { get; init; }

    /// <summary>True for a network failure caused by the request timeout (eligible for one idempotent retry).</summary>
    public bool IsTimeout { get; init; }

    /// <summary>
    /// True when a single-attempt state-changing request (login, password change, upload) failed after it may already have reached the NAS:
    /// whether it took effect is unknown, and it was deliberately not repeated.
    /// </summary>
    public bool OutcomeUnknown { get; init; }

    /// <summary>SHA-256 fingerprint of the untrusted certificate (only for <see cref="DsmErrorKind.UntrustedCertificate"/>).</summary>
    public string? Fingerprint { get; init; }

    /// <summary>The refused handshake of this very request (peer, reasons, certificate); only for <see cref="DsmErrorKind.UntrustedCertificate"/>.</summary>
    public Security.CertificateRejection? Certificate { get; init; }

    public bool IsCredentialFailure => Kind is DsmErrorKind.InvalidCredentials or DsmErrorKind.AccountDisabled
        or DsmErrorKind.PermissionDenied or DsmErrorKind.OtpEnforced;

    /// <summary>
    /// True only for DSM's common code 105 ("the logged in session does not have permission"): the NAS recognised the session before
    /// refusing. A generic API error, an item failure or an unsupported API/version is not proof: those can be raised locally from the
    /// capability table or by a NAS that never looked at the session.
    /// </summary>
    public bool ProvesSessionIsAlive => Kind == DsmErrorKind.PermissionDenied && Code == 105;

    /// <summary>
    /// Messages of an exception and its inner exceptions, e.g. "SSL connection could not be established > The remote certificate is invalid".
    /// Sensitive query/JSON values (<c>_sid</c>, <c>SynoToken</c>, passwords...) are masked because this text is shown to the user.
    /// </summary>
    public static string Chain(Exception ex)
    {
        var parts = new List<string>();
        for (var current = ex; current is not null; current = current.InnerException)
        {
            var text = SecretRedaction.Redact(current.Message).Trim();
            if (text.Length > 0 && !parts.Contains(text))
            {
                parts.Add(text);
            }
        }

        return string.Join(" > ", parts);
    }
    public static string CodeText(int code) => code.ToString(CultureInfo.InvariantCulture);

    public static bool IsCancellation(Exception ex) =>
        ex is OperationCanceledException || ex is DsmException { Kind: DsmErrorKind.Cancelled };

    /// <summary>
    /// True when the exception proves that the request it ended did not take effect on the NAS: the NAS answered with a DSM error code,
    /// or the request was refused here before anything was sent (no session, unusable identifier, unsupported API, refused transport or
    /// certificate). Timeouts, cancellations and broken connections prove nothing, and neither does a refused redirect: the 3xx came
    /// after the request was sent, and the server or a proxy in front of it may have applied it first (post/redirect/get).
    /// </summary>
    public static bool ProvesNotApplied(Exception ex) => ex is DsmException { OutcomeUnknown: false } dsm
        && dsm.Kind != DsmErrorKind.RedirectRefused
        && (dsm.Code is not null || dsm.Kind is DsmErrorKind.SessionExpired or DsmErrorKind.UnusableIdentifier or DsmErrorKind.UnsupportedApi
            or DsmErrorKind.UnsupportedApiVersion or DsmErrorKind.InsecureTransportRefused or DsmErrorKind.UntrustedCertificate
            or DsmErrorKind.InvalidEndpoint or DsmErrorKind.ConcurrentChange);

    /// <summary>The same error, marked as a failure after which the outcome of the request is unknown.</summary>
    public DsmException WithOutcomeUnknown() => new(Kind, Message, this)
    {
        Code = Code,
        HttpStatus = HttpStatus,
        ItemCode = ItemCode,
        Item = Item,
        ItemErrors = ItemErrors,
        ApiName = ApiName,
        Detail = Detail,
        IsTimeout = IsTimeout,
        OutcomeUnknown = true,
    };
}
