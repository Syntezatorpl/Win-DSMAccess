using System.Text;
using System.Text.Json;
using System.Web;

namespace DsmAccess.Tests.TestSupport;

public sealed record RecordedRequest(HttpMethod Method, Uri Uri, string Body, IReadOnlyList<string> HeaderNames, Dictionary<string, string> Params)
{
    public string Api => Params.GetValueOrDefault("api", string.Empty);
    public string ApiMethod => Params.GetValueOrDefault("method", string.Empty);
}

public sealed record FakeApi(string Path, int Min, int Max, string? Format = null);

/// <summary>
/// In-memory fake of a DSM web API: answers SYNO.API.Info from a catalog and everything else from
/// per-"api/method" response queues (the last queued response repeats).
/// </summary>
public sealed class FakeNas : HttpMessageHandler
{
    private readonly Dictionary<string, Queue<Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>>>> _routes = new();
    private readonly object _requestsLock = new();

    public Dictionary<string, FakeApi> Apis { get; } = new()
    {
        ["SYNO.API.Auth"] = new FakeApi("entry.cgi", 1, 7),
        ["SYNO.SecureSignIn.Authenticator.Request"] = new FakeApi("entry.cgi", 1, 1),
        ["SYNO.Example"] = new FakeApi("entry.cgi", 1, 3),
    };

    public List<RecordedRequest> Requests { get; } = [];

    /// <summary>Optional hook to answer SYNO.API.Info differently (return null for the default answer).</summary>
    public Func<RecordedRequest, HttpResponseMessage?>? InfoOverride { get; set; }

    /// <summary>
    /// Optional hook that sees a request before its body is read (an upload that the test reads slowly, or not at all); a non-null
    /// answer is returned as is and the request is recorded with its query parameters only.
    /// </summary>
    public Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage?>>? Intercept { get; set; }

    public static HttpResponseMessage Json(string body, System.Net.HttpStatusCode status = System.Net.HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    public FakeNas On(string api, string method, params string[] bodies)
    {
        foreach (var body in bodies)
        {
            OnFunc(api, method, _ => Json(body));
        }

        return this;
    }

    public FakeNas OnFunc(string api, string method, Func<RecordedRequest, HttpResponseMessage> responder) =>
        OnAsync(api, method, (request, _) => Task.FromResult(responder(request)));

    /// <summary>An answer the test can hold back (a TaskCompletionSource) or that honours the request's cancellation.</summary>
    public FakeNas OnAsync(string api, string method, Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var key = api + "/" + method;
        lock (_routes)
        {
            if (!_routes.TryGetValue(key, out var queue))
            {
                _routes[key] = queue = new Queue<Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>>>();
            }

            queue.Enqueue(responder);
        }

        return this;
    }

    public IEnumerable<RecordedRequest> For(string api, string method)
    {
        lock (_requestsLock)
        {
            return Requests.Where(r => r.Api == api && r.ApiMethod == method).ToList();
        }
    }

    private RecordedRequest Record(HttpRequestMessage request, string body)
    {
        var parameters = new Dictionary<string, string>();
        foreach (var source in new[] { request.RequestUri!.Query, body })
        {
            var collection = HttpUtility.ParseQueryString(source.TrimStart('?'));
            foreach (var name in collection.AllKeys.OfType<string>())
            {
                parameters[name] = collection[name]!;
            }
        }

        var recorded = new RecordedRequest(request.Method, request.RequestUri, body, request.Headers.Select(h => h.Key).ToList(), parameters);
        lock (_requestsLock)
        {
            Requests.Add(recorded);
        }

        return recorded;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (Intercept is { } intercept && await intercept(request, cancellationToken) is { } early)
        {
            Record(request, string.Empty);
            return early;
        }

        var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
        var recorded = Record(request, body);

        cancellationToken.ThrowIfCancellationRequested();

        if (recorded.Api == "SYNO.API.Info")
        {
            return InfoOverride?.Invoke(recorded) ?? Json(BuildInfo(recorded.Params.GetValueOrDefault("query", "SYNO.API.Info")));
        }

        var key = recorded.Api + "/" + recorded.ApiMethod;
        Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder;
        lock (_routes)
        {
            if (!_routes.TryGetValue(key, out var queue))
            {
                throw new InvalidOperationException("No fake route for " + key);
            }

            responder = queue.Count > 1 ? queue.Dequeue() : queue.Peek();
        }

        return await responder(recorded, cancellationToken);
    }

    private string BuildInfo(string query)
    {
        var names = query == "all" ? Apis.Keys.ToList() : query.Split(',').Where(Apis.ContainsKey).ToList();
        var data = new Dictionary<string, object>();
        foreach (var name in names)
        {
            var api = Apis[name];
            var entry = new Dictionary<string, object> { ["path"] = api.Path, ["minVersion"] = api.Min, ["maxVersion"] = api.Max };
            if (api.Format is not null)
            {
                entry["requestFormat"] = api.Format;
            }

            data[name] = entry;
        }

        return JsonSerializer.Serialize(new { success = true, data });
    }
}

/// <summary>Handler driven by a delegate, for tests that need full control.</summary>
public sealed class DelegateHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
{
    public int CallCount { get; private set; }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        CallCount++;
        return handler(request, cancellationToken);
    }
}

/// <summary>Obtains an HTTP consent the only supported way: through the consent gate with a prompt that accepts.</summary>
public static class TestConsent
{
    public static DsmAccess.Core.Networking.InsecureHttpConsent For(DsmAccess.Core.Networking.DsmEndpoint endpoint, bool remember = false) =>
        DsmAccess.Core.Networking.TransportSecurity.AuthorizeAsync(
                DsmAccess.Core.Networking.NasConnectionTarget.Direct(endpoint),
                endpoint,
                remember,
                (_, _, _) => Task.FromResult(remember
                    ? DsmAccess.Core.Networking.InsecureHttpDecision.ConnectAndRemember
                    : DsmAccess.Core.Networking.InsecureHttpDecision.ConnectWithoutRemembering))
            .GetAwaiter().GetResult()!;
}
