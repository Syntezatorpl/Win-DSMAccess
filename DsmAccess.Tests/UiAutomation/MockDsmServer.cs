using System.Net;
using System.Text;
using System.Text.Json;
using System.Web;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// One request received by <see cref="MockDsmServer"/>. The parameters can hold a test password, a one-time code or a token: <c>ToString()</c> names the
/// parameters and prints no value, so a call in a failing assertion cannot leak one.
/// </summary>
public sealed record MockCall(string Api, string Method, IReadOnlyDictionary<string, string> Params)
{
    private bool PrintMembers(System.Text.StringBuilder builder)
    {
        builder.Append("Api = ").Append(Api).Append(", Method = ").Append(Method).Append(", Params = [").Append(string.Join(", ", Params.Keys.Order(StringComparer.Ordinal))).Append(']');
        return true;
    }
}

/// <summary>How the mock answers SYNO.API.Auth login.</summary>
public enum MockLoginScenario
{
    /// <summary>Challenge-triggered 2FA (the default walkthrough).</summary>
    TwoFactor,

    /// <summary>The old password answers 410; <c>reset</c> refuses <see cref="MockDsmServer.RejectedPassword"/> and accepts any other.</summary>
    PasswordChange,

    /// <summary>Secure SignIn offered; the request carries verify_number 42 and stays "waiting" until revoked.</summary>
    SecureSignIn,
}

/// <summary>
/// In-process HTTP server on 127.0.0.1 that imitates the DSM web API subset needed by the UI walkthrough:
/// SYNO.API.Info, SYNO.API.Auth (login with a challenge-triggered 2FA, logout),
/// SYNO.FileStation.List (list_share, list) and SYNO.FileStation.CreateFolder.
/// </summary>
public sealed class MockDsmServer : IDisposable
{
    public const string ValidOtp = "123456";
    public const string ShareName = "docs";

    // Disposable test-only passwords of the PasswordChange scenario (never real credentials).
    public const string OldPassword = "Stare!Haslo1";
    public const string NewPassword = "Nowe Haslo!2";
    public const string RejectedPassword = "Odrzucone!3";
    public const int VerifyNumber = 42;

    private readonly MockLoginScenario _scenario;
    private string? _changedPassword;

    private readonly HttpListener _listener = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _loop;
    private readonly object _gate = new();
    private readonly List<MockCall> _calls = [];
    private readonly List<string> _folders = ["Archiwum"];

    private readonly bool _allModules;
    private readonly PopulatedMockData? _populated;

    /// <summary>Every API the module hub needs to list all 15 modules; unknown methods are answered with an empty success.</summary>
    private static readonly string[] ModuleApis =
    [
        "SYNO.DSM.Info", "SYNO.Core.System.Utilization", "SYNO.Storage.CGI.Storage", "SYNO.Core.SyslogClient.Log",
        "SYNO.Core.Share", "SYNO.DownloadStation.Task", "SYNO.Core.User", "SYNO.Core.Group", "SYNO.Core.FileServ.SMB",
        "SYNO.Core.Package", "SYNO.Core.Network", "SYNO.USBCopy", "SYNO.Backup.Task", "SYNO.Docker.Container",
        "SYNO.Virtualization.API.Guest", "SYNO.Virtualization.API.Guest.Action", "SYNO.SurveillanceStation.Camera",
    ];

    /// <param name="populated">When set (with <paramref name="allModules"/>), the screens of the populated fixture answer with rows.</param>
    public MockDsmServer(bool allModules = false, MockLoginScenario scenario = MockLoginScenario.TwoFactor, PopulatedMockData? populated = null)
    {
        _allModules = allModules;
        _scenario = scenario;
        _populated = populated;
        // HttpListener cannot bind port 0: probe a free port and retry on a collision.
        for (var attempt = 0; ; attempt++)
        {
            var probe = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            try
            {
                _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
                _listener.Start();
                Port = port;
                break;
            }
            catch (HttpListenerException) when (attempt < 5)
            {
                _listener.Prefixes.Clear();
            }
        }

        _loop = Task.Run(RunAsync);
    }

    public int Port { get; }
    public string Address => $"http://127.0.0.1:{Port}";

    public IReadOnlyList<MockCall> Calls
    {
        get
        {
            lock (_gate)
            {
                return [.. _calls];
            }
        }
    }

    public IReadOnlyList<MockCall> For(string api, string method) => [.. Calls.Where(c => c.Api == api && c.Method == method)];

    private async Task RunAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception) when (_stop.IsCancellationRequested || !_listener.IsListening)
            {
                return;
            }

            try
            {
                await HandleAsync(context).ConfigureAwait(false);
            }
            catch (Exception)
            {
                context.Response.Abort();
            }
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        string body;
        using (var reader = new StreamReader(context.Request.InputStream, Encoding.UTF8))
        {
            body = await reader.ReadToEndAsync().ConfigureAwait(false);
        }

        var parameters = new Dictionary<string, string>();
        foreach (var source in new[] { context.Request.Url?.Query ?? string.Empty, body })
        {
            var collection = HttpUtility.ParseQueryString(source.TrimStart('?'));
            foreach (var name in collection.AllKeys.OfType<string>())
            {
                parameters[name] = collection[name]!;
            }
        }

        var api = parameters.GetValueOrDefault("api", string.Empty);
        var method = parameters.GetValueOrDefault("method", string.Empty);
        lock (_gate)
        {
            _calls.Add(new MockCall(api, method, parameters));
        }

        var bytes = Encoding.UTF8.GetBytes(Answer(api, method, parameters));
        context.Response.ContentType = "application/json";
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        context.Response.Close();
    }

    private string Answer(string api, string method, Dictionary<string, string> parameters)
    {
        switch (api, method)
        {
            case ("SYNO.API.Info", _):
                var apis = new Dictionary<string, object>
                {
                    ["SYNO.API.Auth"] = new { path = "entry.cgi", minVersion = 1, maxVersion = 7 },
                    ["SYNO.FileStation.List"] = new { path = "entry.cgi", minVersion = 1, maxVersion = 2 },
                    ["SYNO.FileStation.CreateFolder"] = new { path = "entry.cgi", minVersion = 1, maxVersion = 2 },
                };
                if (_allModules)
                {
                    foreach (var name in ModuleApis)
                    {
                        apis[name] = new { path = "entry.cgi", minVersion = 1, maxVersion = 3 };
                    }
                }

                if (_populated is not null)
                {
                    foreach (var name in PopulatedMockData.ExtraApis)
                    {
                        apis[name] = new { path = "entry.cgi", minVersion = 1, maxVersion = 3 };
                    }
                }

                if (_scenario == MockLoginScenario.SecureSignIn)
                {
                    apis["SYNO.SecureSignIn.Authenticator.Request"] = new { path = "entry.cgi", minVersion = 1, maxVersion = 1 };
                }

                return Serialize(new { success = true, data = apis });

            case ("SYNO.API.Auth", "login") when _scenario == MockLoginScenario.PasswordChange:
                lock (_gate)
                {
                    var passwd = parameters.GetValueOrDefault("passwd");
                    if (_changedPassword is null && passwd == OldPassword)
                    {
                        return Error(410);
                    }

                    return _changedPassword is not null && passwd == _changedPassword
                        ? Serialize(new { success = true, data = new { sid = "MOCK-SID", synotoken = "MOCK-TOKEN" } })
                        : Error(400);
                }

            case ("SYNO.API.Auth", "reset") when _scenario == MockLoginScenario.PasswordChange:
                lock (_gate)
                {
                    if (_changedPassword is not null || parameters.GetValueOrDefault("passwd") != OldPassword)
                    {
                        return Error(400);
                    }

                    var proposed = parameters.GetValueOrDefault("new_passwd", string.Empty);
                    if (proposed == RejectedPassword)
                    {
                        return Error(1234);
                    }

                    _changedPassword = proposed;
                    return Serialize(new { success = true, data = new { } });
                }

            case ("SYNO.API.Auth", "login") when _scenario == MockLoginScenario.SecureSignIn:
                return parameters.GetValueOrDefault("type") == "authenticator" && parameters.GetValueOrDefault("action") == "get_status"
                    ? Serialize(new { success = true, data = new { request_id = "REQ-UI", request_status = "waiting", verify_number = VerifyNumber } })
                    : Error(400);

            case ("SYNO.SecureSignIn.Authenticator.Request", "status"):
                return Serialize(new { success = true, data = new { status = "waiting", verify_number = VerifyNumber } });

            case ("SYNO.SecureSignIn.Authenticator.Request", "revoke"):
                return Serialize(new { success = true });

            case ("SYNO.API.Auth", "login"):
                if (!parameters.TryGetValue("otp_code", out var otp))
                {
                    return Error(403); // 2FA challenge: the app must prompt for a code and retry.
                }

                return otp == ValidOtp
                    ? Serialize(new { success = true, data = new { sid = "MOCK-SID", did = "MOCK-DID", synotoken = "MOCK-TOKEN" } })
                    : Error(404);

            case ("SYNO.API.Auth", "logout"):
                return Serialize(new { success = true });

            case ("SYNO.FileStation.List", "list_share"):
                return Serialize(new
                {
                    success = true,
                    data = new { total = 1, offset = 0, shares = new[] { Item("/" + ShareName, ShareName, true) } },
                });

            case ("SYNO.FileStation.List", "list"):
                lock (_gate)
                {
                    var files = _folders.Select(f => Item($"/{ShareName}/{f}", f, true))
                        .Append(Item($"/{ShareName}/notatki.txt", "notatki.txt", false))
                        .ToArray();
                    return Serialize(new { success = true, data = new { total = files.Length, offset = 0, files } });
                }

            case ("SYNO.FileStation.CreateFolder", "create"):
                var names = JsonSerializer.Deserialize<string[]>(parameters.GetValueOrDefault("name", "[]")) ?? [];
                lock (_gate)
                {
                    _folders.AddRange(names);
                }

                return Serialize(new
                {
                    success = true,
                    data = new { folders = names.Select(n => new { isdir = true, name = n, path = $"/{ShareName}/{n}" }).ToArray() },
                });

            default:
                // All-modules mode: any other call succeeds with empty data so that every module screen can open; with the populated fixture the
                // screens it covers get rows first.
                if (_populated?.TryAnswer(api, method) is { } populated)
                {
                    return populated;
                }

                return _allModules ? Serialize(new { success = true, data = new { } }) : Error(103);
        }
    }

    private static object Item(string path, string name, bool isDir) => new
    {
        isdir = isDir,
        name,
        path,
        additional = new { size = isDir ? 0 : 42, time = new { mtime = 1_700_000_000 }, real_path = "/volume1" + path },
    };

    private static string Error(int code) => Serialize(new { success = false, error = new { code } });

    private static string Serialize(object value) => JsonSerializer.Serialize(value);

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Close();
        try
        {
            _loop.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // The accept loop ends together with the closed listener.
        }

        _stop.Dispose();
    }
}
