using System.Text.RegularExpressions;

namespace DsmAccess.Core.Networking;

/// <summary>What the user decided when asked about an unencrypted (http://) connection.</summary>
public enum InsecureHttpDecision
{
    /// <summary>Do not connect. Also the safe default of the dialog (Enter and Esc).</summary>
    Refuse,

    /// <summary>Connect for this sign-in only; no password, session or device token is stored.</summary>
    ConnectWithoutRemembering,

    /// <summary>Connect and, because "remember" was requested, also store the password, session and device token.</summary>
    ConnectAndRemember,
}

/// <summary>Asks the user (accessible modal dialog) whether credentials may travel unencrypted to <paramref name="endpoint"/>.</summary>
public delegate Task<InsecureHttpDecision> InsecureHttpPrompt(DsmEndpoint endpoint, bool rememberRequested, CancellationToken cancellationToken);

/// <summary>
/// Proof that the user explicitly accepted unencrypted HTTP for exactly one endpoint during this sign-in. It is never persisted:
/// a saved http:// profile asks again on every sign-in. Only <see cref="TransportSecurity.AuthorizeAsync"/> creates it.
/// </summary>
public sealed class InsecureHttpConsent
{
    internal InsecureHttpConsent(DsmEndpoint endpoint, bool allowsSecretPersistence)
    {
        Endpoint = endpoint;
        AllowsSecretPersistence = allowsSecretPersistence;
    }

    public DsmEndpoint Endpoint { get; }

    /// <summary>True only when the user separately agreed to store password, session and device token for this HTTP endpoint.</summary>
    public bool AllowsSecretPersistence { get; }

    /// <summary>Same scheme, host (case-insensitive) and port. A consent never covers another port or an HTTPS endpoint.</summary>
    public bool Covers(DsmEndpoint endpoint) =>
        !endpoint.UseHttps
        && !Endpoint.UseHttps
        && endpoint.Port == Endpoint.Port
        && string.Equals(endpoint.Host, Endpoint.Host, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Transport policy for secrets: HTTPS is required; plain HTTP needs a separate, explicit consent for an address the user typed
/// (or saved) as http://. QuickConnect routes are HTTPS only. The transport and the terminal refuse HTTP without that consent.
/// </summary>
public static class TransportSecurity
{
    /// <summary>
    /// Returns null for HTTPS. For HTTP, asks <paramref name="prompt"/> and returns the consent, or throws:
    /// <see cref="DsmErrorKind.Cancelled"/> when the user refuses, <see cref="DsmErrorKind.InsecureTransportRefused"/> when HTTP is not
    /// allowed for this target at all (QuickConnect, an endpoint that is not the typed one, or nobody to ask).
    /// </summary>
    public static async Task<InsecureHttpConsent?> AuthorizeAsync(
        NasConnectionTarget target,
        DsmEndpoint endpoint,
        bool rememberRequested,
        InsecureHttpPrompt? prompt,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(endpoint);
        if (endpoint.UseHttps)
        {
            return null;
        }

        if (target.Kind != NasConnectionKind.Direct || target.Endpoint != endpoint)
        {
            throw new DsmException(DsmErrorKind.InsecureTransportRefused, "Unencrypted HTTP is only possible for an explicitly entered http:// address.");
        }

        if (prompt is null)
        {
            throw new DsmException(DsmErrorKind.InsecureTransportRefused, "Unencrypted HTTP needs the user's explicit consent.");
        }

        var decision = await prompt(endpoint, rememberRequested, cancellationToken).ConfigureAwait(false);
        return decision switch
        {
            InsecureHttpDecision.ConnectWithoutRemembering => new InsecureHttpConsent(endpoint, allowsSecretPersistence: false),
            InsecureHttpDecision.ConnectAndRemember => new InsecureHttpConsent(endpoint, allowsSecretPersistence: rememberRequested),
            _ => throw new DsmException(DsmErrorKind.Cancelled, "Unencrypted connection declined."),
        };
    }

    /// <summary>Whether password, session and device token may be written to the secret store for this endpoint.</summary>
    public static bool MayPersistSecrets(DsmEndpoint endpoint, InsecureHttpConsent? consent) =>
        endpoint.UseHttps || (consent is { AllowsSecretPersistence: true } && consent.Covers(endpoint));

    /// <summary>Throws unless the endpoint is HTTPS or covered by the consent. Used by every component that sends session data.</summary>
    public static void RequireAllowed(DsmEndpoint endpoint, InsecureHttpConsent? consent)
    {
        if (!endpoint.UseHttps && consent?.Covers(endpoint) != true)
        {
            throw new DsmException(DsmErrorKind.InsecureTransportRefused, "Unencrypted HTTP was not accepted for this address.");
        }
    }
}

/// <summary>
/// Removes secrets from diagnostic text (exception messages, technical details shown to the user). DSM needs <c>_sid</c> and
/// <c>SynoToken</c> in the query of authenticated requests, so any text that might echo a URL is scrubbed before it is displayed.
/// </summary>
public static partial class SecretRedaction
{
    public const string Mask = "***";

    [GeneratedRegex(
        @"(?<prefix>(?:^|[?&;\s""',])(?:_sid|sid|synotoken|passwd|password|new_passwd|otp_code|device_id|did|authenticator_token|enc_passwd|token|id)=)[^&\s#""',;]*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex QueryValue();

    [GeneratedRegex(
        @"(?<prefix>""(?:_sid|sid|synotoken|passwd|password|new_passwd|otp_code|device_id|did|authenticator_token|enc_passwd|token)""\s*:\s*"")(?:[^""\\]|\\.)*",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex JsonValue();

    /// <summary>Masks sensitive query/form values and JSON string values, plus every literal secret given.</summary>
    public static string Redact(string? text, params string?[] literalSecrets)
    {
        if (string.IsNullOrEmpty(text))
        {
            return text ?? string.Empty;
        }

        var result = QueryValue().Replace(text, m => m.Groups["prefix"].Value + Mask);
        result = JsonValue().Replace(result, m => m.Groups["prefix"].Value + Mask);
        foreach (var secret in literalSecrets)
        {
            if (!string.IsNullOrEmpty(secret) && secret.Length >= 4)
            {
                result = result.Replace(secret, Mask, StringComparison.Ordinal);
                var escaped = Uri.EscapeDataString(secret);
                if (escaped != secret)
                {
                    result = result.Replace(escaped, Mask, StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        return result;
    }

    /// <summary>scheme://host:port of a URI (port always explicit), without path, query or user info (safe to show).</summary>
    public static string Origin(Uri uri) =>
        uri.IsAbsoluteUri ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{uri.Scheme}://{uri.Host}:{uri.Port}") : "(relative)";
}
