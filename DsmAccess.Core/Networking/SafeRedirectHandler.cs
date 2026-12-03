
namespace DsmAccess.Core.Networking;

/// <summary>Why a redirect was not followed.</summary>
public enum RedirectRefusalReason
{
    /// <summary>No usable Location (missing, not http/https, or carrying user information).</summary>
    InvalidLocation,

    /// <summary>The target is on another scheme, host or port than the request's origin.</summary>
    CrossOrigin,

    /// <summary>The target would leave HTTPS for plain HTTP.</summary>
    Downgrade,

    /// <summary>Only GET and HEAD are followed: a request body (password, form data, upload) is never sent again.</summary>
    MethodNotRedirectable,

    /// <summary>More hops than allowed.</summary>
    TooManyHops,

    /// <summary>The target was already visited by this request.</summary>
    Loop,
}

/// <summary>A refused redirect: the reason, the status code and the target origin only (never its path or query).</summary>
public sealed record RedirectRefusal(RedirectRefusalReason Reason, int StatusCode, string? TargetOrigin);

/// <summary>
/// The redirect gate shared by the DSM transport and the QuickConnect resolver. The handlers below it
/// never follow redirects themselves; every hop is decided here <b>before</b> it is sent:
/// <list type="bullet">
/// <item>only GET and HEAD are followed (a POST body is never re-sent, whatever the status, 307/308 included);</item>
/// <item>only to the origin (scheme, host, port) of the original request: no other host, no other port, no HTTPS to HTTP downgrade;</item>
/// <item>at most <see cref="MaxHops"/> hops and never to a URI already visited;</item>
/// <item>a hop is a new request without body; Cookie and Authorization headers are not copied (the cookie container of the origin applies).</item>
/// </list>
/// A refused redirect is returned to the caller as the 3xx answer itself, with the reason readable through <see cref="GetRefusal"/>.
/// </summary>
public sealed class SafeRedirectHandler : DelegatingHandler
{
    public const int DefaultMaxHops = 3;

    private static readonly HttpRequestOptionsKey<RedirectRefusal> RefusalKey = new("DsmAccess.RedirectRefusal");

    private static readonly HashSet<string> HeadersNotCopied = new(StringComparer.OrdinalIgnoreCase)
    {
        "Cookie", "Authorization", "Proxy-Authorization", "Host",
    };

    public SafeRedirectHandler(HttpMessageHandler inner, int maxHops = DefaultMaxHops)
        : base(inner)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxHops);
        MaxHops = maxHops;
    }

    public int MaxHops { get; }

    /// <summary>The refusal recorded on a 3xx answer this handler did not follow, or null.</summary>
    public static RedirectRefusal? GetRefusal(HttpResponseMessage response) =>
        response.RequestMessage is { } request && request.Options.TryGetValue(RefusalKey, out var refusal) ? refusal : null;

    public static bool IsRedirectStatus(int status) => status is 301 or 302 or 303 or 307 or 308;

    /// <summary>
    /// Pure decision for one hop. Returns null and the absolute target when the hop may be sent, otherwise the refusal.
    /// </summary>
    public static RedirectRefusal? Decide(
        Uri origin, Uri current, HttpMethod method, int status, Uri? location, int hopsTaken, int maxHops, IReadOnlySet<string> visited, out Uri? target)
    {
        target = null;
        if (location is null || !Uri.TryCreate(current, location, out var resolved)
            || (resolved.Scheme != Uri.UriSchemeHttps && resolved.Scheme != Uri.UriSchemeHttp)
            || resolved.UserInfo.Length > 0)
        {
            return new RedirectRefusal(RedirectRefusalReason.InvalidLocation, status, null);
        }

        var targetOrigin = OriginOf(resolved);
        if (origin.Scheme == Uri.UriSchemeHttps && resolved.Scheme == Uri.UriSchemeHttp)
        {
            return new RedirectRefusal(RedirectRefusalReason.Downgrade, status, targetOrigin);
        }

        if (!SameOrigin(origin, resolved))
        {
            return new RedirectRefusal(RedirectRefusalReason.CrossOrigin, status, targetOrigin);
        }

        if (method != HttpMethod.Get && method != HttpMethod.Head)
        {
            return new RedirectRefusal(RedirectRefusalReason.MethodNotRedirectable, status, targetOrigin);
        }

        if (hopsTaken >= maxHops)
        {
            return new RedirectRefusal(RedirectRefusalReason.TooManyHops, status, targetOrigin);
        }

        if (visited.Contains(VisitKey(resolved)))
        {
            return new RedirectRefusal(RedirectRefusalReason.Loop, status, targetOrigin);
        }

        target = resolved;
        return null;
    }

    public static bool SameOrigin(Uri a, Uri b) =>
        string.Equals(a.Scheme, b.Scheme, StringComparison.OrdinalIgnoreCase)
        && string.Equals(a.IdnHost, b.IdnHost, StringComparison.OrdinalIgnoreCase)
        && a.Port == b.Port;

    /// <summary>scheme://host:port with an explicit port (safe to show; mirrors <see cref="SecretRedaction.Origin"/>).</summary>
    private static string OriginOf(Uri uri) => SecretRedaction.Origin(uri);

    private static string VisitKey(Uri uri) => uri.GetComponents(UriComponents.HttpRequestUrl, UriFormat.UriEscaped);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var origin = request.RequestUri ?? throw new InvalidOperationException("The request has no URI.");
        var visited = new HashSet<string>(StringComparer.Ordinal) { VisitKey(origin) };
        var current = request;
        var hops = 0;

        var response = await base.SendAsync(current, cancellationToken).ConfigureAwait(false);
        while (true)
        {
            response.RequestMessage ??= current;
            var status = (int)response.StatusCode;
            if (!IsRedirectStatus(status))
            {
                return response;
            }

            var refusal = Decide(origin, current.RequestUri!, current.Method, status, response.Headers.Location, hops, MaxHops, visited, out var target);
            if (refusal is not null)
            {
                response.RequestMessage.Options.Set(RefusalKey, refusal);
                return response;
            }

            var next = new HttpRequestMessage(current.Method, target)
            {
                Version = current.Version,
                VersionPolicy = current.VersionPolicy,
            };
            foreach (var header in current.Headers)
            {
                if (!HeadersNotCopied.Contains(header.Key))
                {
                    next.Headers.TryAddWithoutValidation(header.Key, header.Value);
                }
            }

            response.Dispose();
            if (!ReferenceEquals(current, request))
            {
                current.Dispose();
            }

            visited.Add(VisitKey(target!));
            hops++;
            current = next;
            response = await base.SendAsync(current, cancellationToken).ConfigureAwait(false);
        }
    }
}
