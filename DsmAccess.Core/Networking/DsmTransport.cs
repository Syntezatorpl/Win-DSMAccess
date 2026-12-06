using System.Text;
using DsmAccess.Core.Security;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.Networking;

public enum DsmHttpMethod
{
    Get,
    Post,
}

public enum DsmRequestPolicy
{
    /// <summary>Never retried. All mutations must use this.</summary>
    SingleAttempt,

    /// <summary>Exactly one retry after a timeout.</summary>
    Idempotent,
}

/// <summary>
/// How many bytes of an answer may be held in memory, per kind of endpoint. The limit is enforced while the body streams in: a
/// larger declared Content-Length is refused before reading, and an unannounced (chunked) body is cut off as soon as it crosses the limit.
/// File downloads stream to disk and are not limited here.
/// </summary>
public sealed record DsmResponseLimits
{
    public static readonly DsmResponseLimits Default = new();

    /// <summary>DSM JSON envelopes (listings, settings, upload answers).</summary>
    public long MaxJsonBytes { get; init; } = 64L * 1024 * 1024;

    /// <summary>Plain-text answers (Container Manager project streams).</summary>
    public long MaxTextBytes { get; init; } = 16L * 1024 * 1024;

    /// <summary>Binary answers held in memory (camera snapshots).</summary>
    public long MaxBinaryBytes { get; init; } = 16L * 1024 * 1024;

    /// <summary>Small status pages outside /webapi (pingpong).</summary>
    public long MaxPlainBytes { get; init; } = 64L * 1024;

    /// <summary>
    /// The window in which a download answer can still be a DSM error envelope instead of the file (it also caps a
    /// JSON-labelled download). An answer larger than this is the file. Only that much of a download is ever held in memory for the
    /// decision; the rest streams to disk.
    /// </summary>
    public long MaxErrorBodyBytes { get; init; } = 1024L * 1024;
}

/// <summary>
/// One transport per connection: owns the HttpClient, the session id, the SynoToken and the negotiated capabilities.
/// Session credentials travel as _sid / SynoToken parameters, never as headers.
/// <para>
/// Secret handling: DSM needs <c>_sid</c>/<c>SynoToken</c> in the query of authenticated requests (a form body carrying
/// <c>_sid</c> is answered with 119 by DSM 7.4-90075), so those stay in the URL; caller parameters of an authenticated POST travel in
/// the form body. Error texts are redacted, and plain HTTP needs an <see cref="InsecureHttpConsent"/>.
/// </para>
/// <para>
/// Redirects and trust: every handler, injected or default, sits below a <see cref="SafeRedirectHandler"/>: only GET/HEAD hops to
/// the endpoint's own origin are followed (bounded, no loops, no downgrade); anything else is refused before it is sent and surfaces as
/// <see cref="DsmErrorKind.RedirectRefused"/>. The answer must come from the endpoint's origin. A refused certificate is reported from the
/// exception of the failed attempt itself (<see cref="CertificateRejectedException"/>), never from state shared with other requests.
/// </para>
/// </summary>
public sealed class DsmTransport : IDisposable
{
    public const string DiscoveryPath = "query.cgi";
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(20);

    /// <summary>Routing and session parameters that stay in the query of an authenticated POST (the measured upload shape).</summary>
    private static readonly HashSet<string> QueryOnlyParameters = new(StringComparer.Ordinal) { "api", "version", "method", "_sid", "SynoToken" };

    private readonly HttpClient _http;
    private readonly object _sessionLock = new();
    private readonly System.Net.CookieContainer? _cookies;
    private string? _sessionId;
    private string? _synoToken;

    /// <param name="endpoint">NAS endpoint.</param>
    /// <param name="handler">Message handler; defaults to a pinning handler (HTTPS) or a plain one (HTTP). Neither follows redirects; it is
    /// always wrapped in a <see cref="SafeRedirectHandler"/>.</param>
    /// <param name="trustPolicy">Certificate policy, only used for HTTPS endpoints when no handler is injected.</param>
    /// <param name="insecureHttpConsent">Required for an http:// endpoint; obtained from <see cref="TransportSecurity.AuthorizeAsync"/>.</param>
    /// <exception cref="DsmException"><see cref="DsmErrorKind.InsecureTransportRefused"/> for HTTP without a matching consent.</exception>
    public DsmTransport(
        DsmEndpoint endpoint,
        HttpMessageHandler? handler = null,
        ServerTrustPolicy? trustPolicy = null,
        InsecureHttpConsent? insecureHttpConsent = null)
    {
        Endpoint = endpoint ?? throw new ArgumentNullException(nameof(endpoint));
        TransportSecurity.RequireAllowed(endpoint, insecureHttpConsent);
        InsecureHttpConsent = endpoint.UseHttps ? null : insecureHttpConsent;
        TrustPolicy = endpoint.UseHttps ? trustPolicy : null;
        if (handler is null)
        {
            // HTTPS: system TLS with a managed TLS 1.3 fallback (sharing the primary handler's cookies); HTTP: the plain handler.
            var primary = new PinningHttpClientHandler(TrustPolicy);
            _cookies = primary.CookieContainer;
            handler = endpoint.UseHttps ? new AdaptiveTlsHandler(primary, TrustPolicy) : primary;
        }

        _http = new HttpClient(new SafeRedirectHandler(handler), disposeHandler: true)
        {
            Timeout = Timeout.InfiniteTimeSpan,
        };
    }

    public DsmEndpoint Endpoint { get; }
    public ServerTrustPolicy? TrustPolicy { get; }

    /// <summary>The user's consent to plain HTTP; null for HTTPS endpoints.</summary>
    public InsecureHttpConsent? InsecureHttpConsent { get; }
    public DsmCapabilities Capabilities { get; } = new();
    public string? SessionId
    {
        get
        {
            lock (_sessionLock)
            {
                return _sessionId;
            }
        }
    }

    public string? SynoToken
    {
        get
        {
            lock (_sessionLock)
            {
                return _synoToken;
            }
        }
    }

    public bool HasSession => !string.IsNullOrEmpty(SessionId);

    /// <summary>
    /// Raised once per session when the NAS answers a request sent with the current session id with a session-ending code (106, 107,
    /// 119). The session is cleared before the event is raised, so later requests fail locally and send nothing. Raised on the
    /// thread that read the answer; a request sent with an older session id never raises it.
    /// </summary>
    public event EventHandler<DsmSessionEndedEventArgs>? SessionEnded;

    /// <summary>Delay before the single idempotent retry (500 ms in production).</summary>
    public TimeSpan RetryDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Response size limits enforced while reading.</summary>
    public DsmResponseLimits Limits { get; set; } = DsmResponseLimits.Default;

    public void AdoptSession(string sid, string? synoToken)
    {
        lock (_sessionLock)
        {
            _sessionId = sid;
            _synoToken = synoToken;
        }
    }

    /// <summary>Forgets the session id, the SynoToken and every cookie the NAS set on this transport.</summary>
    public void ClearSession()
    {
        lock (_sessionLock)
        {
            _sessionId = null;
            _synoToken = null;
        }

        ExpireCookies();
    }

    private void ExpireCookies()
    {
        if (_cookies is { } cookies)
        {
            foreach (System.Net.Cookie cookie in cookies.GetAllCookies())
            {
                cookie.Expired = true;
            }
        }
    }

    /// <summary>Ends the session if <paramref name="envelope"/> reports a session end for the session id the request carried.</summary>
    private void ObserveSessionEnd(DsmEnvelope envelope, string? sidUsed)
    {
        if (!envelope.Success && envelope.Error is { } error)
        {
            EndSessionIfCurrent(error.Code, sidUsed);
        }
    }

    /// <summary>
    /// A successful answer whose data reports a sub-request failure (the sequential compound of SYNO.Entry.Request) with a session-ending
    /// code: the session ends exactly as for a top-level code (global expiry wins over item details). Not measured on a NAS whether
    /// DSM ever nests 106/107/119 there; if it does, every later request would fail anyway, so ending now is the safe reading.
    /// </summary>
    internal void ObserveNestedSessionEnd(DsmEnvelope answer, int code) => EndSessionIfCurrent(code, answer.SessionIdUsed);

    private void EndSessionIfCurrent(int code, string? sidUsed)
    {
        if (!DsmEnvelope.IsSessionEndCode(code) || string.IsNullOrEmpty(sidUsed))
        {
            return;
        }

        // Compare and clear under one lock: of several answers arriving together, exactly one ends the session.
        lock (_sessionLock)
        {
            if (!string.Equals(_sessionId, sidUsed, StringComparison.Ordinal))
            {
                return; // already ended, or an answer for an older session
            }

            _sessionId = null;
            _synoToken = null;
        }

        // Only the cookies here: ClearSession() would also wipe a session adopted by another thread after the lock was released.
        ExpireCookies();
        SessionEnded?.Invoke(this, new DsmSessionEndedEventArgs(code));
    }

    public void Dispose() => _http.Dispose();

    // ---------------------------------------------------------------- negotiation

    public Task DiscoverAsync(IEnumerable<string> names, CancellationToken cancellationToken = default)
    {
        var list = names.ToList();
        return QueryInfoAsync(list.Count == 0 ? DsmApi.Info.Name : string.Join(',', list), cancellationToken);
    }

    public Task DiscoverAllAsync(CancellationToken cancellationToken = default) => QueryInfoAsync("all", cancellationToken);

    private async Task QueryInfoAsync(string query, CancellationToken cancellationToken)
    {
        var parameters = new Dictionary<string, string>
        {
            ["api"] = DsmApi.Info.Name,
            ["version"] = "1",
            ["method"] = "query",
            ["query"] = query,
        };

        using var envelope = await SendRawAsync(DiscoveryPath, parameters, DsmHttpMethod.Get, DsmRequestPolicy.Idempotent, null, cancellationToken)
            .ConfigureAwait(false);
        Capabilities.Merge(DsmCapabilities.ParseInfo(envelope.RequireData()));
    }

    /// <summary>Resolves an API, running a single-API discovery first when it is unknown (not when its entry was refused).</summary>
    public async Task<ResolvedDsmApi> ResolveAsync(DsmApi api, CancellationToken cancellationToken = default)
    {
        if (!Capabilities.Supports(api.Name) && !Capabilities.IsRejected(api.Name))
        {
            await DiscoverAsync([api.Name], cancellationToken).ConfigureAwait(false);
        }

        return Capabilities.Resolve(api);
    }

    // ---------------------------------------------------------------- requests

    /// <summary>Builds the full query parameters (later writes win: caller, api, version, method, session).</summary>
    public Dictionary<string, string> BuildParameters(
        ResolvedDsmApi resolved,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        bool authenticated)
    {
        var result = new Dictionary<string, string>();
        if (parameters is not null)
        {
            foreach (var (name, value) in parameters)
            {
                result[name] = RequireExactText(name, value.Encoded(resolved.RequestFormat));
            }
        }

        result["api"] = resolved.Name;
        result["version"] = resolved.Version.ToString(System.Globalization.CultureInfo.InvariantCulture);
        result["method"] = method;

        if (authenticated)
        {
            if (!HasSession)
            {
                throw new DsmException(DsmErrorKind.SessionExpired, "No session.");
            }

            result["_sid"] = SessionId!;
            if (!string.IsNullOrEmpty(SynoToken))
            {
                result["SynoToken"] = SynoToken;
            }
        }

        return result;
    }

    /// <summary>
    /// Refuses to send a value that carries U+FFFD (raw or JSON-escaped). That character is what the tolerant display decoding puts in
    /// place of malformed UTF-8 (<see cref="DsmEnvelope.RepairedInvalidUtf8"/>); echoing it back would name a different path, share or
    /// object than the one the NAS listed, so the request is stopped before anything is sent.
    /// </summary>
    public static string RequireExactText(string name, string value)
    {
        if (value.Contains('�') || value.Contains("\\ufffd", StringComparison.OrdinalIgnoreCase))
        {
            throw new DsmException(DsmErrorKind.UnusableIdentifier,
                $"The value of \"{name}\" contains text the NAS sent as malformed UTF-8; it cannot be sent back as an identifier.")
            {
                Detail = name,
            };
        }

        return value;
    }

    /// <summary>
    /// Builds <c>/webapi/&lt;path&gt;[/&lt;fileName&gt;]?query</c> on the endpoint's own origin. <paramref name="path"/> must be a safe
    /// relative API path (<see cref="DsmCapabilities.IsSafeApiPath"/>); <paramref name="fileName"/> is percent-encoded as exactly one
    /// segment, so it cannot add a query, a fragment or a traversal.
    /// </summary>
    public Uri BuildUrl(string path, IReadOnlyDictionary<string, string>? query, string? fileName = null)
    {
        if (!DsmCapabilities.IsSafeApiPath(path))
        {
            throw new DsmException(DsmErrorKind.Decoding, "The NAS described an unsafe API path.") { Detail = "unsafe API path" };
        }

        var builder = new StringBuilder()
            .Append(Endpoint.Scheme).Append("://").Append(Endpoint.UriHost).Append(':').Append(Endpoint.Port)
            .Append("/webapi/").Append(path);
        if (fileName is not null)
        {
            if (fileName.Length == 0 || fileName is "." or "..")
            {
                throw new ArgumentException("The file name must be a single, non-empty path segment.", nameof(fileName));
            }

            builder.Append('/').Append(Uri.EscapeDataString(RequireExactText("file name", fileName)));
        }

        if (query is { Count: > 0 })
        {
            builder.Append('?').Append(EncodeForm(query, sorted: false));
        }

        return new Uri(builder.ToString());
    }

    /// <summary>Form encoding with Uri.EscapeDataString so '+' becomes %2B and space %20.</summary>
    public static string EncodeForm(IReadOnlyDictionary<string, string> values, bool sorted)
    {
        IEnumerable<KeyValuePair<string, string>> items = sorted ? values.OrderBy(p => p.Key, StringComparer.Ordinal) : values;
        return string.Join('&', items.Select(p => Uri.EscapeDataString(p.Key) + "=" + Uri.EscapeDataString(p.Value)));
    }

    /// <summary>
    /// Sends a DSM API call and returns the parsed envelope (caller inspects Success and disposes).
    /// GET: everything in the query. Unauthenticated POST: everything in the form body (login). Authenticated POST: <c>api</c>,
    /// <c>version</c>, <c>method</c>, <c>_sid</c> and <c>SynoToken</c> in the query, every caller parameter (passwords included) in the
    /// form body, with the same per-API value encoding as GET.
    /// </summary>
    public async Task<DsmEnvelope> SendAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters = null,
        bool authenticated = true,
        DsmHttpMethod httpMethod = DsmHttpMethod.Get,
        DsmRequestPolicy policy = DsmRequestPolicy.SingleAttempt,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var all = BuildParameters(resolved, method, parameters, authenticated);
        if (httpMethod == DsmHttpMethod.Post && authenticated)
        {
            var query = all.Where(p => QueryOnlyParameters.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            var body = all.Where(p => !QueryOnlyParameters.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            return await SendCoreAsync(resolved.Path, query, body, policy, timeout, cancellationToken).ConfigureAwait(false);
        }

        return await SendRawAsync(resolved.Path, all, httpMethod, policy, timeout, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Sends a call and returns its "data", throwing the mapped error on failure.</summary>
    public async Task<DsmEnvelope> ReadAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters = null,
        bool authenticated = true,
        CancellationToken cancellationToken = default)
    {
        var envelope = await SendAsync(api, method, parameters, authenticated, DsmHttpMethod.Get, DsmRequestPolicy.Idempotent, null, cancellationToken)
            .ConfigureAwait(false);
        if (!envelope.Success || envelope.Data is null)
        {
            var error = DsmEnvelope.MapError(envelope.Error);
            envelope.Dispose();
            throw error;
        }

        return envelope;
    }

    /// <summary>Sends a mutation and requires success.</summary>
    public async Task PerformAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters = null,
        bool authenticated = true,
        DsmHttpMethod httpMethod = DsmHttpMethod.Get,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        using var envelope = await SendAsync(api, method, parameters, authenticated, httpMethod, DsmRequestPolicy.SingleAttempt, timeout, cancellationToken)
            .ConfigureAwait(false);
        envelope.RequireSuccess();
    }

    /// <summary>GET with every parameter in the query, or POST with every parameter in the form body and no query.</summary>
    public Task<DsmEnvelope> SendRawAsync(
        string path,
        IReadOnlyDictionary<string, string> query,
        DsmHttpMethod httpMethod,
        DsmRequestPolicy policy,
        TimeSpan? timeout,
        CancellationToken cancellationToken) =>
        httpMethod == DsmHttpMethod.Get
            ? SendCoreAsync(path, query, null, policy, timeout, cancellationToken)
            : SendCoreAsync(path, null, query, policy, timeout, cancellationToken);

    /// <summary>A null <paramref name="body"/> sends a GET; otherwise a POST with a sorted form body (a fresh message per attempt).</summary>
    private async Task<DsmEnvelope> SendCoreAsync(
        string path,
        IReadOnlyDictionary<string, string>? query,
        IReadOnlyDictionary<string, string>? body,
        DsmRequestPolicy policy,
        TimeSpan? timeout,
        CancellationToken cancellationToken)
    {
        HttpRequestMessage CreateRequest() => body is null
            ? new HttpRequestMessage(HttpMethod.Get, BuildUrl(path, query))
            : new HttpRequestMessage(HttpMethod.Post, BuildUrl(path, query))
            {
                Content = new StringContent(EncodeForm(body, sorted: true), Encoding.UTF8, "application/x-www-form-urlencoded"),
            };

        // The session id this request carries (query of GET and authenticated POST; never in a login body), for ObserveSessionEnd.
        var sid = query?.GetValueOrDefault("_sid") ?? body?.GetValueOrDefault("_sid");
        var effectiveTimeout = timeout ?? DefaultTimeout;
        try
        {
            return await ExecuteJsonAsync(CreateRequest, effectiveTimeout, sid, cancellationToken).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.IsTimeout && policy == DsmRequestPolicy.Idempotent)
        {
            await Task.Delay(RetryDelay, cancellationToken).ConfigureAwait(false);
            return await ExecuteJsonAsync(CreateRequest, effectiveTimeout, sid, cancellationToken).ConfigureAwait(false);
        }
    }

    private Task<DsmEnvelope> ExecuteJsonAsync(Func<HttpRequestMessage> factory, TimeSpan timeout, string? sid, CancellationToken cancellationToken) =>
        ExecuteAsync(factory, HttpCompletionOption.ResponseHeadersRead, timeout, ReadEnvelopeFor(sid), cancellationToken);

    /// <summary>Envelope reader for a request sent with session id <paramref name="sid"/> (null for unauthenticated requests).</summary>
    private Func<HttpResponseMessage, CancellationToken, Task<DsmEnvelope>> ReadEnvelopeFor(string? sid) =>
        (response, token) => ReadEnvelopeAsync(response, sid, token);

    /// <summary>Reads a 2xx JSON answer within <see cref="DsmResponseLimits.MaxJsonBytes"/> and parses the envelope.</summary>
    private async Task<DsmEnvelope> ReadEnvelopeAsync(HttpResponseMessage response, string? sid, CancellationToken token)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, $"HTTP {(int)response.StatusCode}.");
        }

        var body = await ReadBoundedAsync(response.Content, Limits.MaxJsonBytes, token).ConfigureAwait(false);
        var envelope = DsmEnvelope.Parse(body);
        envelope.SessionIdUsed = sid;
        ObserveSessionEnd(envelope, sid);
        return envelope;
    }

    /// <summary>
    /// Reads a body into memory, refusing it as soon as it is known to exceed <paramref name="limit"/>: a larger Content-Length is
    /// refused before reading, and a chunked or mislabelled body stops at the first chunk that crosses the limit.
    /// </summary>
    public static async Task<byte[]> ReadBoundedAsync(HttpContent content, long limit, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(limit);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, Array.MaxLength);
        if (content.Headers.ContentLength is { } declared && declared > limit)
        {
            throw TooLarge(limit);
        }

        await using var stream = await content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        var initial = (int)Math.Min(content.Headers.ContentLength ?? 16 * 1024, Math.Min(limit, 1024 * 1024));
        using var buffer = new MemoryStream(Math.Max(initial, 0));
        var chunk = new byte[81920];
        long total = 0;
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            total += read;
            if (total > limit)
            {
                throw TooLarge(limit);
            }

            buffer.Write(chunk, 0, read);
        }

        return buffer.ToArray();
    }

    private static DsmException TooLarge(long limit) =>
        new(DsmErrorKind.ResponseTooLarge, $"The NAS answer is larger than the {limit.ToString(System.Globalization.CultureInfo.InvariantCulture)}-byte limit for this request.")
        {
            Detail = limit.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

    // ---------------------------------------------------------------- downloads

    /// <summary>
    /// Downloads an API result (e.g. SYNO.FileStation.Download) atomically to <paramref name="destinationPath"/>. The answer is judged
    /// before anything is written (<see cref="DownloadClassifier"/>): a DSM error envelope, a sign-in or proxy page and, for generated
    /// exports, an empty or wrongly typed answer never touch the destination, whatever the declared type; a user's JSON or HTML file
    /// is saved. The destination is validated as typed (<see cref="DestinationPath"/>) and reserved against a second transfer
    /// (<see cref="DestinationRegistry"/>) before any request is sent.
    /// </summary>
    /// <param name="timeouts">
    /// Response and idle limits: a slow transfer that keeps receiving bytes never times out, a stalled one does. Null keeps the
    /// request unbounded (only the caller's token ends it).
    /// </param>
    /// <param name="expectation">What the endpoint promises to send; null means a user's file (<see cref="DownloadExpectation.UserFile"/>).</param>
    public Task<long> DownloadToFileAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        string destinationPath,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        TransferTimeouts? timeouts = null,
        DownloadExpectation? expectation = null) =>
        DownloadCoreAsync(api, method, parameters, destinationPath, progress, null, timeouts, expectation, cancellationToken);

    /// <summary>
    /// Like <see cref="DownloadToFileAsync"/> for APIs that take the file name as a path suffix (<c>entry.cgi/notes.txt?...</c>, Hyper Backup)
    /// and that may need a long time before the first byte: <paramref name="idleTimeout"/> bounds the wait for the answer and restarts
    /// with every received chunk.
    /// </summary>
    public Task<long> DownloadNamedFileAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        string pathSuffix,
        string destinationPath,
        TimeSpan idleTimeout,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        DownloadExpectation? expectation = null) =>
        DownloadCoreAsync(
            api, method, parameters, destinationPath, progress, pathSuffix, new TransferTimeouts { Response = idleTimeout, Idle = idleTimeout },
            expectation, cancellationToken);

    /// <summary>
    /// Streams one downloaded file into <paramref name="sink"/> instead of a local file (File Explorer reads it while it arrives). The
    /// answer is judged like every download (a DSM error or a sign-in page is never passed on as content), and when the NAS announced a
    /// length, every byte of it must arrive and no more: a cut or longer answer ends with <see cref="TransferIntegrityException"/>.
    /// Returns the number of bytes written; <paramref name="sink"/> is neither completed nor disposed here.
    /// </summary>
    public async Task<long> DownloadToStreamAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        Stream sink,
        TransferTimeouts? timeouts = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(sink);
        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var query = BuildParameters(resolved, method, parameters, authenticated: true);
        var url = BuildUrl(resolved.Path, query);
        using var watchdog = new TransferWatchdog(timeouts, TransferStall.Response, cancellationToken);
        try
        {
            return await ExecuteAsync(
                () => new HttpRequestMessage(HttpMethod.Get, url),
                HttpCompletionOption.ResponseHeadersRead,
                Timeout.InfiniteTimeSpan,
                async (response, token) =>
                {
                    watchdog.Enter(TransferStall.Idle);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new DsmException(DsmErrorKind.InvalidResponse, $"HTTP {(int)response.StatusCode}.");
                    }

                    await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    Stream source = timeouts is null ? stream : new IdleResetStream(stream, watchdog);
                    var classified = await DownloadClassifier.ClassifyAsync(
                        source, DownloadResponseFacts.From(response), DownloadExpectation.UserFile, Limits.MaxErrorBodyBytes, token).ConfigureAwait(false);
                    if (classified.Envelope is { } envelope)
                    {
                        using (envelope)
                        {
                            ObserveSessionEnd(envelope, query.GetValueOrDefault("_sid"));
                            throw DsmEnvelope.MapError(envelope.Error);
                        }
                    }

                    if (classified.Rejection is { } rejection)
                    {
                        throw rejection;
                    }

                    var expected = response.Content.Headers.ContentLength;
                    var content = classified.Content!;
                    var buffer = new byte[81920];
                    long written = 0;
                    int read;
                    while ((read = await content.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                    {
                        written += read;
                        if (expected is { } limit && written > limit)
                        {
                            throw new TransferIntegrityException($"Too long transfer: expected {limit} bytes, received more.", limit, written);
                        }

                        await sink.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    }

                    if (expected is { } length && written != length)
                    {
                        throw new TransferIntegrityException($"Incomplete transfer: expected {length} bytes, received {written}.", length, written);
                    }

                    return written;
                },
                watchdog.Token,
                pauseWhileAsking: watchdog).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.Cancelled && !cancellationToken.IsCancellationRequested && watchdog.Expired is { } stall)
        {
            throw watchdog.StallError(stall, ex, "download");
        }
    }

    private async Task<long> DownloadCoreAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        string destinationPath,
        IProgress<TransferProgress>? progress,
        string? pathSuffix,
        TransferTimeouts? timeouts,
        DownloadExpectation? expectation,
        CancellationToken cancellationToken)
    {
        expectation ??= DownloadExpectation.UserFile;

        // The user's destination is taken exactly as typed or refused, and one transfer at a time writes it: both before any request.
        var fullDestination = DestinationPath.Require(destinationPath);
        using var reservation = DestinationRegistry.Reserve(fullDestination);

        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var query = BuildParameters(resolved, method, parameters, authenticated: true);
        var url = BuildUrl(resolved.Path, query, pathSuffix);

        // Until the headers arrive the response limit applies; afterwards only a stall (no byte for Idle) ends the download.
        using var watchdog = new TransferWatchdog(timeouts, TransferStall.Response, cancellationToken);
        try
        {
            return await ExecuteAsync(
                () => new HttpRequestMessage(HttpMethod.Get, url),
                HttpCompletionOption.ResponseHeadersRead,
                Timeout.InfiniteTimeSpan,
                async (response, token) =>
                {
                    watchdog.Enter(TransferStall.Idle);
                    if (!response.IsSuccessStatusCode)
                    {
                        throw new DsmException(DsmErrorKind.InvalidResponse, $"HTTP {(int)response.StatusCode}.");
                    }

                    await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                    Stream source = timeouts is null ? stream : new IdleResetStream(stream, watchdog);

                    // A DSM error is a normal HTTP 200 answer and its declared type cannot be trusted: look at the start of the body
                    // (bounded; every byte that was looked at is replayed below) before anything is written.
                    var classified = await DownloadClassifier.ClassifyAsync(
                        source, DownloadResponseFacts.From(response), expectation, Limits.MaxErrorBodyBytes, token).ConfigureAwait(false);
                    if (classified.Envelope is { } envelope)
                    {
                        using (envelope)
                        {
                            ObserveSessionEnd(envelope, query.GetValueOrDefault("_sid"));
                            throw DsmEnvelope.MapError(envelope.Error);
                        }
                    }

                    if (classified.Rejection is { } rejection)
                    {
                        throw rejection;
                    }

                    // Content-Length is the only integrity evidence there is; without it the end of the stream is just the end.
                    return await AtomicFileDownloader.DownloadAsync(
                        classified.Content!, fullDestination, response.Content.Headers.ContentLength, progress, null, token, reservation).ConfigureAwait(false);
                },
                watchdog.Token,
                pauseWhileAsking: watchdog).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.Cancelled && !cancellationToken.IsCancellationRequested && watchdog.Expired is { } stall)
        {
            throw watchdog.StallError(stall, ex, "download");
        }
    }

    /// <summary>Restarts the idle timer whenever data arrives, so only a stalled connection times out.</summary>
    private sealed class IdleResetStream(Stream inner, TransferWatchdog watchdog) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read > 0)
            {
                watchdog.Progressed();
            }

            return read;
        }

        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>
    /// Single-attempt GET returning the raw body of a 2xx answer (e.g. a camera snapshot), at most <paramref name="maxBytes"/> (default
    /// <see cref="DsmResponseLimits.MaxBinaryBytes"/>). Validation is the caller's job.
    /// </summary>
    public async Task<byte[]> GetBytesAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken = default,
        long? maxBytes = null)
    {
        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var query = BuildParameters(resolved, method, parameters, authenticated: true);
        var url = BuildUrl(resolved.Path, query);
        var limit = maxBytes ?? Limits.MaxBinaryBytes;
        return await ExecuteAsync(
            () => new HttpRequestMessage(HttpMethod.Get, url),
            HttpCompletionOption.ResponseHeadersRead,
            timeout,
            async (response, token) =>
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new DsmException(DsmErrorKind.InvalidResponse, $"HTTP {(int)response.StatusCode}.");
                }

                var body = await ReadBoundedAsync(response.Content, limit, token).ConfigureAwait(false);
                ThrowIfErrorEnvelope(body, query.GetValueOrDefault("_sid"));
                return body;
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A binary call (camera snapshot) answered with a DSM error envelope instead of data: the error is raised as such, and a session
    /// end is observed like for any other authenticated call, instead of surfacing as "not an image".
    /// </summary>
    private void ThrowIfErrorEnvelope(byte[] body, string? sid)
    {
        var start = 0;
        while (start < body.Length && body[start] is (byte)' ' or (byte)'\t' or (byte)'\r' or (byte)'\n')
        {
            start++;
        }

        if (start >= body.Length || body[start] != (byte)'{')
        {
            return;
        }

        DsmEnvelope envelope;
        try
        {
            envelope = DsmEnvelope.Parse(body);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.Decoding)
        {
            return; // not an envelope; the caller validates the bytes
        }

        using (envelope)
        {
            if (!envelope.Success)
            {
                ObserveSessionEnd(envelope, sid);
                throw DsmEnvelope.MapError(envelope.Error);
            }
        }
    }

    // ---------------------------------------------------------------- uploads

    /// <summary>
    /// Uploads one file as multipart/form-data (SYNO.FileStation.Upload). API identity and session travel in the query,
    /// text fields are raw and sorted alphabetically, the file part comes last.
    /// </summary>
    /// <param name="transferTimeouts">
    /// Idle limit while the body is sent and response limit afterwards; null keeps the request bounded only by
    /// <paramref name="timeout"/> (infinite by default) and the caller's token.
    /// </param>
    /// <exception cref="DsmException">
    /// A transport failure (timeout, cancellation, broken connection) after the whole body was sent, and any refused redirect, carries
    /// <see cref="DsmException.OutcomeUnknown"/>: the NAS may have stored the file. The request is never repeated.
    /// </exception>
    public async Task UploadFileAsync(
        DsmApi api,
        IReadOnlyDictionary<string, string> fields,
        string localPath,
        string remoteFileName,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string fileFieldName = "file",
        TimeSpan? timeout = null,
        string method = "upload",
        TransferTimeouts? transferTimeouts = null)
    {
        RequireExactUploadFields(fields, remoteFileName);
        using var handle = OpenConsistent(localPath);
        await UploadFileAsync(api, fields, new UploadContentSource(handle, RandomAccess.GetLength(handle)), remoteFileName, progress, cancellationToken,
            fileFieldName, timeout, method, transferTimeouts).ConfigureAwait(false);
    }

    /// <summary>
    /// Opens a file to upload so that one consistent version of it is sent: other programs may read it but not
    /// write or delete it while the request holds the handle, and the Content-Length comes from this same handle. A file another program
    /// has open for writing cannot be opened (an <see cref="IOException"/>) instead of being read while it changes.
    /// </summary>
    public static Microsoft.Win32.SafeHandles.SafeFileHandle OpenConsistent(string localPath) =>
        File.OpenHandle(localPath, FileMode.Open, FileAccess.Read, FileShare.Read, FileOptions.SequentialScan);

    /// <summary>
    /// Uploads the content of an open handle (see <see cref="OpenConsistent"/> or <c>LockedUploadSource</c>); the caller keeps the
    /// handle open until this returns. Same wire format and failure semantics as the path overload.
    /// </summary>
    public async Task UploadFileAsync(
        DsmApi api,
        IReadOnlyDictionary<string, string> fields,
        UploadContentSource source,
        string remoteFileName,
        IProgress<TransferProgress>? progress = null,
        CancellationToken cancellationToken = default,
        string fileFieldName = "file",
        TimeSpan? timeout = null,
        string method = "upload",
        TransferTimeouts? transferTimeouts = null)
    {
        ArgumentNullException.ThrowIfNull(source);
        using var envelope = await UploadCoreAsync(
            api, fields, source, remoteFileName, progress, fileFieldName, method, timeout ?? Timeout.InfiniteTimeSpan, transferTimeouts, cancellationToken)
            .ConfigureAwait(false);
        envelope.RequireSuccess();
    }

    /// <summary>
    /// The one upload path: every upload, with or without data in its answer, has the same wire format (API identity and
    /// session in the query, raw text fields sorted alphabetically, the file part last, the measured multipart layout of
    /// <see cref="NewUploadForm"/> and <see cref="AddPart"/>) and the same failure semantics. Returns the envelope of a 2xx answer unread.
    /// </summary>
    /// <param name="timeout">Limit of the whole request (infinite: none).</param>
    /// <param name="transferTimeouts">Idle limit while the body is sent and response limit afterwards; null arms no timer.</param>
    /// <exception cref="DsmException">
    /// A failure after the whole body was sent (timeout, cancellation, broken connection, unreadable answer) carries
    /// <see cref="DsmException.OutcomeUnknown"/>: the NAS may have stored the file. A refused redirect always does, whenever it came: the
    /// client cannot tell what the server or a proxy did with the part of the body it received. The request is never repeated.
    /// </exception>
    private async Task<DsmEnvelope> UploadCoreAsync(
        DsmApi api,
        IReadOnlyDictionary<string, string> fields,
        UploadContentSource source,
        string remoteFileName,
        IProgress<TransferProgress>? progress,
        string fileFieldName,
        string method,
        TimeSpan timeout,
        TransferTimeouts? transferTimeouts,
        CancellationToken cancellationToken)
    {
        RequireExactUploadFields(fields, remoteFileName);
        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var query = BuildParameters(resolved, method, null, authenticated: true);
        var url = BuildUrl(resolved.Path, query);

        // Sending the body is the idle phase; once its last byte is out, the response limit applies.
        using var watchdog = new TransferWatchdog(transferTimeouts, TransferStall.Idle, cancellationToken);

        HttpRequestMessage CreateRequest()
        {
            var form = NewUploadForm();
            foreach (var (name, value) in fields.OrderBy(p => p.Key, StringComparer.Ordinal))
            {
                var text = new StringContent(value, Encoding.UTF8);
                text.Headers.ContentType = null;
                AddPart(form, text, name);
            }

            AddPart(form, new ProgressFileContent(source, progress, watchdog), fileFieldName, remoteFileName);
            return new HttpRequestMessage(HttpMethod.Post, url) { Content = form };
        }

        try
        {
            return await ExecuteAsync(
                CreateRequest,
                HttpCompletionOption.ResponseHeadersRead,
                timeout,
                ReadEnvelopeFor(query.GetValueOrDefault("_sid")),
                watchdog.Token,
                pauseWhileAsking: watchdog).ConfigureAwait(false);
        }
        catch (DsmException ex) when (ex.Code is null)
        {
            if (ex.Kind == DsmErrorKind.Cancelled && !cancellationToken.IsCancellationRequested && watchdog.Expired is { } stall)
            {
                throw watchdog.StallError(stall, ex, "upload");
            }

            if ((watchdog.BodySent || ex.Kind == DsmErrorKind.RedirectRefused) && !ex.OutcomeUnknown && ex.Kind != DsmErrorKind.UntrustedCertificate)
            {
                throw ex.WithOutcomeUnknown();
            }

            throw;
        }
    }

    /// <summary>Multipart text fields (destination path...) and the remote file name obey the same rule as query parameters.</summary>
    private static void RequireExactUploadFields(IReadOnlyDictionary<string, string> fields, string remoteFileName)
    {
        foreach (var (name, value) in fields)
        {
            RequireExactText(name, value);
        }

        RequireExactText("file name", remoteFileName);
    }

    /// <summary>
    /// Uploads one file and returns the whole JSON envelope (the caller reads "data" and disposes it); used when the answer carries data
    /// (Package Center SPK upload). Same wire format and failure semantics as <see cref="UploadFileAsync"/>, through the same upload core:
    /// a failure after the whole body was sent, and any refused redirect, carries <see cref="DsmException.OutcomeUnknown"/>.
    /// </summary>
    /// <param name="timeout">
    /// Longest time without a byte accepted while the file is sent, and longest wait for the answer once it was sent. A large file
    /// that keeps moving is never ended by it, however long the whole upload takes.
    /// </param>
    public async Task<DsmEnvelope> UploadFileForDataAsync(
        DsmApi api,
        IReadOnlyDictionary<string, string> fields,
        string localPath,
        string remoteFileName,
        IProgress<TransferProgress>? progress,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        RequireExactUploadFields(fields, remoteFileName);
        using var handle = OpenConsistent(localPath);
        return await UploadCoreAsync(
            api, fields, new UploadContentSource(handle, RandomAccess.GetLength(handle)), remoteFileName, progress, "file", "upload",
            Timeout.InfiniteTimeSpan, new TransferTimeouts { Response = timeout, Idle = timeout }, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Single-attempt GET whose answer is plain text rather than the JSON envelope (Container Manager project streams).
    /// A body that is a failed JSON envelope is raised as the mapped DSM error.
    /// </summary>
    public async Task<string> GetTextAsync(
        DsmApi api,
        string method,
        IReadOnlyDictionary<string, DsmParameter>? parameters,
        TimeSpan timeout,
        CancellationToken cancellationToken = default)
    {
        var resolved = await ResolveAsync(api, cancellationToken).ConfigureAwait(false);
        var query = BuildParameters(resolved, method, parameters, authenticated: true);
        var url = BuildUrl(resolved.Path, query);
        var text = await ExecuteAsync(
            () => new HttpRequestMessage(HttpMethod.Get, url),
            HttpCompletionOption.ResponseHeadersRead,
            timeout,
            async (response, token) =>
            {
                if (!response.IsSuccessStatusCode)
                {
                    throw new DsmException(DsmErrorKind.InvalidResponse, $"HTTP {(int)response.StatusCode}.");
                }

                var body = await ReadBoundedAsync(response.Content, Limits.MaxTextBytes, token).ConfigureAwait(false);
                try
                {
                    return new UTF8Encoding(false, true).GetString(body);
                }
                catch (DecoderFallbackException ex)
                {
                    throw new DsmException(DsmErrorKind.InvalidResponse, "The NAS answer is not valid UTF-8 text.", ex);
                }
            },
            cancellationToken).ConfigureAwait(false);

        if (text.TrimStart().StartsWith('{'))
        {
            DsmEnvelope? envelope = null;
            try
            {
                envelope = DsmEnvelope.Parse(text);
            }
            catch (DsmException ex) when (ex.Kind == DsmErrorKind.Decoding)
            {
                // Not an envelope: plain command output that starts with a brace.
            }

            using (envelope)
            {
                if (envelope is { Success: false })
                {
                    ObserveSessionEnd(envelope, query.GetValueOrDefault("_sid"));
                    throw DsmEnvelope.MapError(envelope.Error);
                }
            }
        }

        return text;
    }

    /// <summary>
    /// The multipart body of an upload with its boundary written without quotes in the Content-Type header, as the macOS client writes it.
    /// System.Net.Http quotes the boundary; DSM 7.4.1-90080 Update 1 then answered SYNO.FileStation.Upload v3 with error 401, and it also did
    /// so when only the part headers were reordered (see <see cref="AddPart"/>). Both together were accepted (measured on the same DSM version).
    /// </summary>
    private static MultipartFormDataContent NewUploadForm()
    {
        var boundary = "Boundary-" + Guid.NewGuid().ToString("D");
        var form = new MultipartFormDataContent(boundary);
        var type = new System.Net.Http.Headers.MediaTypeHeaderValue("multipart/form-data");
        type.Parameters.Add(new System.Net.Http.Headers.NameValueHeaderValue("boundary", boundary));
        form.Headers.ContentType = type;
        return form;
    }

    /// <summary>
    /// Adds a form part with a quoted <c>name="…"</c> (and <c>filename="…"</c>) exactly like the macOS client; System.Net.Http would
    /// emit bare tokens. Non-ASCII file names keep the framework's own encoding. The part's Content-Disposition is written before its
    /// Content-Type (the file part's type is set again after the disposition): DSM 7.4.1 refused the file part the other way round
    /// (error 401, see <see cref="NewUploadForm"/>).
    /// </summary>
    private static void AddPart(MultipartFormDataContent form, HttpContent content, string name, string? fileName = null)
    {
        var type = content.Headers.ContentType;
        content.Headers.ContentType = null;
        if (fileName is null || fileName.All(c => c is >= ' ' and < '\u007f' && c != '"'))
        {
            content.Headers.ContentDisposition = new System.Net.Http.Headers.ContentDispositionHeaderValue("form-data")
            {
                Name = "\"" + name + "\"",
                FileName = fileName is null ? null : "\"" + fileName + "\"",
            };
            form.Add(content);
        }
        else
        {
            form.Add(content, name, fileName);
        }

        content.Headers.ContentType = type;
    }

    /// <summary>
    /// The file part of an upload, read from a held handle by offset (no shared position), so a request that is created again (after a
    /// certificate prompt) sends the same bytes from the start. Exactly <see cref="UploadContentSource.Length"/> bytes are sent; a file
    /// that ends earlier fails the request instead of sending fewer bytes than announced.
    /// </summary>
    private sealed class ProgressFileContent : HttpContent
    {
        private readonly UploadContentSource _source;
        private readonly long _length;
        private readonly IProgress<TransferProgress>? _progress;
        private readonly TransferWatchdog? _watchdog;

        public ProgressFileContent(UploadContentSource source, IProgress<TransferProgress>? progress, TransferWatchdog? watchdog)
        {
            _source = source;
            _length = source.Length;
            _progress = progress;
            _watchdog = watchdog;
            Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        }

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            CopyAsync(stream, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context, CancellationToken cancellationToken) =>
            CopyAsync(stream, cancellationToken);

        private async Task CopyAsync(Stream target, CancellationToken cancellationToken)
        {
            var buffer = new byte[81920];
            long done = 0;
            _progress?.Report(new TransferProgress(0, _length));
            while (done < _length)
            {
                var wanted = (int)Math.Min(buffer.Length, _length - done);
                var read = await RandomAccess.ReadAsync(_source.Handle, buffer.AsMemory(0, wanted), done, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    throw new IOException("The file ended before its announced length; nothing more is sent.");
                }

                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                done += read;
                _watchdog?.Progressed();
                _progress?.Report(new TransferProgress(done, _length));
            }

            _watchdog?.MarkBodySent();
        }
        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }

    /// <summary>
    /// Plain GET of a path outside /webapi (e.g. /webman/pingpong.cgi) without session parameters. Returns the body of a 2xx answer, no
    /// answer for any other failure (during a DSM restart the host is simply not answering), and, apart from these,
    /// a certificate that was not accepted: the host answers, but nothing can be read from it until the certificate is verified. A
    /// certificate the user may approve is asked about first (the session's prompt), as for every request. Throws only when
    /// <paramref name="cancellationToken"/> is cancelled.
    /// </summary>
    public async Task<PlainAnswer> TryGetPlainAsync(string absolutePath, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        var url = new Uri($"{Endpoint.Scheme}://{Endpoint.UriHost}:{Endpoint.Port}{absolutePath}");
        try
        {
            var body = await ExecuteAsync(
                () =>
                {
                    var request = new HttpRequestMessage(HttpMethod.Get, url);
                    request.Headers.CacheControl = new System.Net.Http.Headers.CacheControlHeaderValue { NoCache = true };
                    return request;
                },
                HttpCompletionOption.ResponseHeadersRead,
                timeout,
                async (response, token) => response.IsSuccessStatusCode
                    ? Encoding.UTF8.GetString(await ReadBoundedAsync(response.Content, Limits.MaxPlainBytes, token).ConfigureAwait(false))
                    : null,
                cancellationToken).ConfigureAwait(false);
            return body is null ? PlainAnswer.NoAnswer : PlainAnswer.Answered(body);
        }
        catch (DsmException ex) when (ex.Kind == DsmErrorKind.UntrustedCertificate && !cancellationToken.IsCancellationRequested)
        {
            return PlainAnswer.CertificateRejected(ex);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested && ex is not OutOfMemoryException)
        {
            return PlainAnswer.NoAnswer;
        }
    }

    // ---------------------------------------------------------------- core

    /// <param name="pauseWhileAsking">
    /// The transfer watchdog whose limits stop while the user is asked about a certificate: the time spent reading the
    /// dialog is not transfer time. Null for requests without one (their per-attempt <paramref name="timeout"/> never covers the dialog).
    /// </param>
    private async Task<T> ExecuteAsync<T>(
        Func<HttpRequestMessage> factory,
        HttpCompletionOption completion,
        TimeSpan timeout,
        Func<HttpResponseMessage, CancellationToken, Task<T>> consume,
        CancellationToken cancellationToken,
        TransferWatchdog? pauseWhileAsking = null)
    {
        var promptedAlready = false;
        while (true)
        {
            try
            {
                return await ExecuteOnceAsync(factory, completion, timeout, consume, cancellationToken).ConfigureAwait(false);
            }
            catch (DsmException ex) when (ex.Kind == DsmErrorKind.UntrustedCertificate && !promptedAlready
                && TrustPolicy?.Prompt is not null && ex.Certificate is { CanBeApproved: true })
            {
                // The handshake failed before any request data was sent, so asking and retrying is safe. The prompt shows the
                // certificate and reasons of this request's own failed handshake.
                promptedAlready = true;
                bool approved;
                using (pauseWhileAsking?.Pause())
                {
                    approved = await TrustPolicy.PromptAndApproveAsync(ex.Certificate, cancellationToken).ConfigureAwait(false);
                }

                if (!approved)
                {
                    // A request cancelled while it waited for the user's decision (its window closed, the session ended) was cancelled,
                    // not refused by the user.
                    if (cancellationToken.IsCancellationRequested)
                    {
                        throw new DsmException(DsmErrorKind.Cancelled, "Request cancelled.", ex);
                    }

                    throw;
                }
            }
        }
    }

    private async Task<T> ExecuteOnceAsync<T>(
        Func<HttpRequestMessage> factory,
        HttpCompletionOption completion,
        TimeSpan timeout,
        Func<HttpResponseMessage, CancellationToken, Task<T>> consume,
        CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (timeout != Timeout.InfiniteTimeSpan)
        {
            linked.CancelAfter(timeout);
        }

        try
        {
            using var request = factory();
            var requested = request.RequestUri!;
            using var response = await _http.SendAsync(request, completion, linked.Token).ConfigureAwait(false);
            RequireNoRedirect(response, requested);
            return await consume(response, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException ex) when (cancellationToken.IsCancellationRequested)
        {
            throw new DsmException(DsmErrorKind.Cancelled, "Request cancelled.", ex);
        }
        catch (OperationCanceledException ex)
        {
            throw new DsmException(DsmErrorKind.Network, "The request timed out.", ex) { IsTimeout = true };
        }
        catch (HttpRequestException ex)
        {
            // A rejected certificate surfaces as a failed handshake whose exception chain carries that handshake's own verdict.
            if (CertificateRejectedException.Find(ex) is { } rejection)
            {
                throw new DsmException(DsmErrorKind.UntrustedCertificate, $"The certificate of {rejection.Host}:{rejection.Port} is not trusted ({rejection.Problems}).", ex)
                {
                    Fingerprint = rejection.Fingerprint,
                    Certificate = rejection,
                };
            }

            throw new DsmException(DsmErrorKind.Network, SecretRedaction.Redact(ex.Message, SessionId, SynoToken), ex);
        }
    }

    /// <summary>
    /// What reaches the caller after the <see cref="SafeRedirectHandler"/>: a 3xx answer is a redirect it refused (only the target origin is
    /// reported, never its path or query), and an answer whose final URI left the requested origin (an injected handler that follows
    /// redirects on its own) is refused as well.
    /// <para>
    /// The 3xx status goes to <see cref="DsmException.HttpStatus"/>, never to <see cref="DsmException.Code"/>: it is not a
    /// DSM answer, and the server or a proxy may have applied the request before redirecting, so the refusal proves nothing about its outcome.
    /// </para>
    /// </summary>
    private static void RequireNoRedirect(HttpResponseMessage response, Uri requested)
    {
        var status = (int)response.StatusCode;
        if (status is >= 300 and <= 399)
        {
            var refusal = SafeRedirectHandler.GetRefusal(response);
            var location = response.Headers.Location;
            var target = refusal?.TargetOrigin
                ?? (location is not null && Uri.TryCreate(requested, location, out var absolute) ? SecretRedaction.Origin(absolute) : null);
            var reason = refusal is null ? string.Empty : $" ({refusal.Reason})";
            throw new DsmException(DsmErrorKind.RedirectRefused, $"HTTP {status} redirect refused{reason}.") { HttpStatus = status, Detail = target };
        }

        if (response.RequestMessage?.RequestUri is { } final && !SafeRedirectHandler.SameOrigin(final, requested))
        {
            throw new DsmException(DsmErrorKind.RedirectRefused, "The answer came from another origin.") { Detail = SecretRedaction.Origin(final) };
        }
    }
}

/// <summary>What <see cref="DsmTransport.TryGetPlainAsync"/> learned.</summary>
public enum PlainAnswerKind
{
    /// <summary>The host answered 2xx; <see cref="PlainAnswer.Body"/> holds the text.</summary>
    Answered,

    /// <summary>No usable answer: unreachable, refused, timed out, not 2xx, a refused redirect, too large.</summary>
    NoAnswer,

    /// <summary>
    /// The host presented a certificate that was not accepted (the user rejected it, or no exception can cover it): it is there, but nothing
    /// can be read from it. <see cref="PlainAnswer.Error"/> carries the verdict of that handshake.
    /// </summary>
    CertificateRejected,
}

/// <summary>The typed result of <see cref="DsmTransport.TryGetPlainAsync"/>: a refused certificate is never "no answer".</summary>
public sealed record PlainAnswer
{
    private PlainAnswer(PlainAnswerKind kind, string? body, DsmException? error)
    {
        Kind = kind;
        Body = body;
        Error = error;
    }

    public static PlainAnswer NoAnswer { get; } = new(PlainAnswerKind.NoAnswer, null, null);

    public PlainAnswerKind Kind { get; }

    /// <summary>The text of a 2xx answer; null otherwise.</summary>
    public string? Body { get; }

    /// <summary>The <see cref="DsmErrorKind.UntrustedCertificate"/> error of a refused certificate; null otherwise.</summary>
    public DsmException? Error { get; }

    /// <summary>The verdict of the refused handshake (host, port, reasons, certificate); null otherwise.</summary>
    public CertificateRejection? Certificate => Error?.Certificate;

    public static PlainAnswer Answered(string body) => new(PlainAnswerKind.Answered, body ?? throw new ArgumentNullException(nameof(body)), null);

    public static PlainAnswer CertificateRejected(DsmException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        if (error.Kind != DsmErrorKind.UntrustedCertificate)
        {
            throw new ArgumentException("Not a certificate refusal.", nameof(error));
        }

        return new(PlainAnswerKind.CertificateRejected, null, error);
    }
}

/// <summary>Arguments of <see cref="DsmTransport.SessionEnded"/>: the DSM code that ended the session (106, 107 or 119).</summary>
public sealed class DsmSessionEndedEventArgs(int code) : EventArgs
{
    public int Code { get; } = code;
}
