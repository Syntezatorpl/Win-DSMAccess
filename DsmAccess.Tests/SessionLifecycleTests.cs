using System.Collections.Concurrent;
using System.Text;
using System.Web;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Ending a session, expiry coordination, resume with the measured probe, and the settings file.</summary>
public class SessionLifecycleTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private static readonly NasConnectionTarget Target = NasConnectionTarget.Direct(Endpoint);

    private const string Expired106 = """{"success":false,"error":{"code":106}}""";
    private const string Expired119 = """{"success":false,"error":{"code":119}}""";
    private const string Ok = """{"success":true,"data":{}}""";

    // ------------------------------------------------------------ end policy

    [Theory]
    [InlineData(SessionEndReason.Exit, false, true, false)]
    [InlineData(SessionEndReason.Exit, true, false, false)]
    [InlineData(SessionEndReason.ChangeProfile, false, true, false)]
    [InlineData(SessionEndReason.ChangeProfile, true, false, false)]
    [InlineData(SessionEndReason.SignOut, false, true, true)]
    [InlineData(SessionEndReason.SignOut, true, true, true)]
    [InlineData(SessionEndReason.Expired, false, false, false)]
    [InlineData(SessionEndReason.Expired, true, false, true)]
    public void End_policy_covers_exit_change_sign_out_and_expiry(SessionEndReason reason, bool stored, bool logout, bool forget)
    {
        Assert.Equal(new SessionEndPlan(logout, forget), SessionEndPolicy.Decide(reason, stored));
    }

    [Theory]
    [InlineData(SessionEndReason.Exit, true, 0, true)]
    [InlineData(SessionEndReason.Exit, false, 1, true)]
    [InlineData(SessionEndReason.SignOut, true, 1, false)]
    [InlineData(SessionEndReason.Expired, true, 0, false)]
    public async Task Ending_a_session_logs_out_and_forgets_only_as_decided(SessionEndReason reason, bool stored, int logouts, bool sessionKept)
    {
        var raw = new InMemorySecretStore();
        var store = new CredentialStore(raw);
        store.RememberPassword("alex", Target, "pw");
        store.RememberDeviceToken("alex", Target, "DID");
        if (stored)
        {
            store.RememberSession("alex", Target, new StoredDsmSession("S", "T"));
        }

        var nas = new FakeNas().On("SYNO.API.Auth", "logout", Ok);
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", "T");
        var auth = new DsmAuthenticationService(transport);

        var forgotten = await SessionEndPolicy.EndAsync(reason, stored, store, auth, "alex", Target);

        Assert.True(forgotten.Succeeded);
        Assert.Equal(logouts, nas.For("SYNO.API.Auth", "logout").Count());
        Assert.Equal(stored && sessionKept, store.ReadSession("alex", Target).Found);
        // Neither exit nor sign-out nor expiry touches the remembered password or the trusted device (that is "Zapomnij dane").
        Assert.Equal("pw", store.ReadPassword("alex", Target).Value);
        Assert.Equal("DID", store.ReadDeviceToken("alex", Target).Value);
    }

    [Fact]
    public async Task A_failed_deletion_of_the_stored_session_is_reported_and_the_logout_still_happens()
    {
        var raw = new InMemorySecretStore();
        var store = new CredentialStore(raw);
        store.RememberSession("alex", Target, new StoredDsmSession("S", "T"));
        raw.Fault = (op, _, _) => op == SecretStoreOperation.Delete ? SecretStoreFailure.AccessDenied : null;
        var nas = new FakeNas().On("SYNO.API.Auth", "logout", Ok);
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", "T");

        var forgotten = await SessionEndPolicy.EndAsync(SessionEndReason.SignOut, true, store, new DsmAuthenticationService(transport), "alex", Target);

        Assert.False(forgotten.Succeeded);
        Assert.Equal(SecretStoreFailure.AccessDenied, forgotten.Failure);
        Assert.Single(nas.For("SYNO.API.Auth", "logout"));
    }

    // ------------------------------------------------------------ expiry coordination

    [Theory]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(119)]
    public async Task A_session_end_code_clears_the_session_once_and_later_calls_send_nothing(int code)
    {
        var nas = new FakeNas().On("SYNO.Example", "get", """{"success":false,"error":{"code":""" + code + "}}");
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", "T");
        using var coordinator = new SessionExpiryCoordinator(transport);
        var raised = 0;
        coordinator.Expired += (_, _) => raised++;

        var first = await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get"));
        var sent = nas.Requests.Count;
        var second = await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get"));

        Assert.Equal(DsmErrorKind.SessionExpired, first.Kind);
        Assert.Equal(DsmErrorKind.SessionExpired, second.Kind);
        Assert.Equal(sent, nas.Requests.Count); // nothing was sent with a dead session
        Assert.False(transport.HasSession);
        Assert.Equal(1, raised);
        Assert.True(coordinator.IsExpired);
        Assert.True(coordinator.Token.IsCancellationRequested);
        Assert.Equal(code, coordinator.Code);
    }

    [Fact]
    public async Task Simultaneous_expiry_answers_raise_the_coordinator_once()
    {
        var handler = new ScriptedNas(_ => Expired106, delay: TimeSpan.FromMilliseconds(20));
        using var transport = new DsmTransport(Endpoint, handler) { RetryDelay = TimeSpan.Zero };
        await transport.DiscoverAllAsync();
        transport.AdoptSession("S", "T");
        using var coordinator = new SessionExpiryCoordinator(transport);
        var raised = 0;
        coordinator.Expired += (_, _) => Interlocked.Increment(ref raised);

        var calls = Enumerable.Range(0, 16).Select(_ => Task.Run(async () =>
        {
            try
            {
                await transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get");
                return (DsmErrorKind?)null;
            }
            catch (DsmException ex)
            {
                return ex.Kind;
            }
        })).ToList();
        var kinds = await Task.WhenAll(calls);

        Assert.All(kinds, kind => Assert.Equal(DsmErrorKind.SessionExpired, kind));
        Assert.Equal(1, raised);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task An_expiry_answer_for_an_older_session_does_not_end_the_current_one()
    {
        var release = new TaskCompletionSource();
        var handler = new ScriptedNas(_ => Expired119, gate: release.Task);
        using var transport = new DsmTransport(Endpoint, handler);
        await transport.DiscoverAllAsync();
        transport.AdoptSession("OLD", null);
        var raised = 0;
        transport.SessionEnded += (_, _) => raised++;

        var pending = transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get");
        await handler.WaitForRequestsAsync(1);
        transport.AdoptSession("NEW", "T"); // e.g. a new sign-in on the same transport
        release.SetResult();
        await Assert.ThrowsAsync<DsmException>(() => pending);

        Assert.Equal(0, raised);
        Assert.Equal("NEW", transport.SessionId);
    }

    [Fact]
    public async Task An_unauthenticated_request_never_ends_a_session()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", Expired106);
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", null);
        var raised = 0;
        transport.SessionEnded += (_, _) => raised++;

        await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get", authenticated: false));

        Assert.Equal(0, raised);
        Assert.True(transport.HasSession);
    }

    [Fact]
    public async Task An_expiry_answer_to_a_binary_call_ends_the_session_like_any_other_call()
    {
        var nas = new FakeNas().On("SYNO.Example", "snapshot", Expired119);
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", null);
        using var coordinator = new SessionExpiryCoordinator(transport);

        var ex = await Assert.ThrowsAsync<DsmException>(() =>
            transport.GetBytesAsync(new DsmApi("SYNO.Example", 3), "snapshot", null, TimeSpan.FromSeconds(5)));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.True(coordinator.IsExpired);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task A_logout_after_expiry_sends_nothing()
    {
        var nas = new FakeNas().On("SYNO.Example", "get", Expired106).On("SYNO.API.Auth", "logout", Ok);
        using var transport = new DsmTransport(Endpoint, nas);
        transport.AdoptSession("S", null);
        await Assert.ThrowsAsync<DsmException>(() => transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get"));

        await new DsmAuthenticationService(transport).LogoutAsync();

        Assert.Empty(nas.For("SYNO.API.Auth", "logout"));
    }

    // ------------------------------------------------------------ resume with the measured probe

    private static (FakeNas Nas, DsmTransport Transport, DsmAuthenticationService Auth) CreateResume(params string[] probeAnswers)
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.DSM.Info"] = new FakeApi("entry.cgi", 1, 2);
        if (probeAnswers.Length > 0)
        {
            nas.On("SYNO.DSM.Info", "getinfo", probeAnswers);
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        return (nas, transport, new DsmAuthenticationService(transport));
    }

    [Fact]
    public async Task Resume_probes_dsm_info_with_the_stored_session()
    {
        var (nas, transport, auth) = CreateResume("""{"success":true,"data":{"model":"DS920+"}}""");
        using (transport)
        {
            var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"));

            Assert.Equal(SessionResumeOutcome.Resumed, outcome);
            var probe = Assert.Single(nas.For("SYNO.DSM.Info", "getinfo"));
            Assert.Equal("S", probe.Params["_sid"]);
            Assert.Equal("T", probe.Params["SynoToken"]);
            Assert.Equal("2", probe.Params["version"]);
            Assert.True(transport.HasSession);
        }
    }

    [Theory]
    [InlineData(Expired106, SessionResumeOutcome.Expired)]
    [InlineData(Expired119, SessionResumeOutcome.Expired)]
    [InlineData("""{"success":false,"error":{"code":105}}""", SessionResumeOutcome.Resumed)]
    [InlineData("""{"success":false,"error":{"code":103}}""", SessionResumeOutcome.Unverified)]
    [InlineData("""{"success":false,"error":{"code":100}}""", SessionResumeOutcome.Unverified)]
    public async Task Resume_outcome_follows_the_probe_answer(string answer, SessionResumeOutcome expected)
    {
        var (_, transport, auth) = CreateResume(answer);
        using (transport)
        {
            var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"));

            Assert.Equal(expected, outcome);
            Assert.Equal(expected == SessionResumeOutcome.Resumed, transport.HasSession);
            Assert.Equal(expected == SessionResumeOutcome.Unverified, auth.LastResumeFailure is not null);
        }
    }

    [Fact]
    public async Task Resume_without_the_probe_api_is_unverified_not_resumed()
    {
        var (nas, transport, auth) = CreateResume();
        nas.Apis.Remove("SYNO.DSM.Info");
        using (transport)
        {
            var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"));

            Assert.Equal(SessionResumeOutcome.Unverified, outcome);
            Assert.Equal(DsmErrorKind.UnsupportedApi, auth.LastResumeFailure!.Kind);
            Assert.False(transport.HasSession);
        }
    }

    // ------------------------------------------------------------ settings file

    [Fact]
    public void Settings_are_created_updated_atomically_and_keep_other_keys()
    {
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var file = new JsonSettingsFile(Path.Combine(directory, "sub", "settings.json"));
            Assert.Equal(SettingsLoadStatus.Missing, file.Load().Status);

            Assert.True(file.Update(root => root["uiLanguage"] = "pl").Succeeded);
            Assert.True(file.Update(root => root["lastProfileId"] = "X").Succeeded);

            var load = file.Load();
            Assert.Equal(SettingsLoadStatus.Loaded, load.Status);
            Assert.Equal("pl", load.Root!["uiLanguage"]!.GetValue<string>());
            Assert.Equal("X", load.Root["lastProfileId"]!.GetValue<string>());
            Assert.Equal(JsonSettingsFile.SchemaVersion, load.Root[JsonSettingsFile.SchemaVersionKey]!.GetValue<int>());
            Assert.Equal(["settings.json"], Directory.GetFiles(Path.Combine(directory, "sub")).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1,2]")]
    [InlineData("""{"schemaVersion":99,"uiLanguage":"en"}""")]
    [InlineData("""{"schemaVersion":"one"}""")]
    [InlineData("""{"schemaVersion":{"major":1}}""")]
    [InlineData("""{"schemaVersion":1.5}""")]
    public void An_unreadable_or_newer_settings_file_is_never_overwritten(string content)
    {
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, content);
            var file = new JsonSettingsFile(path);

            var result = file.Update(root => root["uiLanguage"] = "pl");

            Assert.Equal(SettingsSaveStatus.RefusedUnreadable, result.Status);
            Assert.Equal(content, File.ReadAllText(path));
            Assert.Equal(SettingsLoadStatus.Unreadable, file.Load().Status);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void A_locked_settings_file_reports_failure_and_keeps_the_old_content()
    {
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "settings.json");
            File.WriteAllText(path, """{"uiLanguage":"en"}""");
            var file = new JsonSettingsFile(path);
            SettingsSaveResult result;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                result = file.Update(root => root["uiLanguage"] = "pl");
            }

            Assert.Equal(SettingsSaveStatus.Failed, result.Status);
            Assert.Equal("""{"uiLanguage":"en"}""", File.ReadAllText(path));
            Assert.Equal(["settings.json"], Directory.GetFiles(directory).Select(Path.GetFileName));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    /// <summary>Thread-safe fake NAS: answers SYNO.API.Info itself and every other call with a scripted body.</summary>
    private sealed class ScriptedNas(Func<string, string> answer, TimeSpan? delay = null, Task? gate = null) : HttpMessageHandler
    {
        private readonly ConcurrentQueue<string> _apis = new();

        public async Task WaitForRequestsAsync(int count)
        {
            for (var i = 0; i < 500 && _apis.Count(a => a != "SYNO.API.Info") < count; i++)
            {
                await Task.Delay(10);
            }
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var parameters = HttpUtility.ParseQueryString(request.RequestUri!.Query);
            var api = parameters["api"] ?? string.Empty;
            _apis.Enqueue(api);
            if (api == "SYNO.API.Info")
            {
                return FakeNas.Json("""{"success":true,"data":{"SYNO.Example":{"path":"entry.cgi","minVersion":1,"maxVersion":3}}}""");
            }

            if (gate is not null)
            {
                await gate.WaitAsync(cancellationToken);
            }

            if (delay is { } wait)
            {
                await Task.Delay(wait, cancellationToken);
            }

            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new StringContent(answer(api), Encoding.UTF8, "application/json"),
            };
        }
    }
}
