using System.Net;
using System.Reflection;
using System.Text.Json;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// A scripted NAS for the DSM update: a fake NAS, a manual clock that every scripted answer moves forward (so the deadlines of the
/// tracker are reached without waiting) and a session-owned tracking with zero poll intervals. Mocks only: nothing reaches a real NAS.
/// </summary>
internal sealed class UpgradeRig : IDisposable
{
    public const string DsmInfo = "SYNO.DSM.Info";
    public const string Upgrade = "SYNO.Core.Upgrade";
    public const string PreCheck = "SYNO.Core.Upgrade.PreCheck";
    public const string Patch = "SYNO.Core.Upgrade.Patch";
    public const string Download = "SYNO.Core.Upgrade.Server.Download";
    public const string Model = "DS920+";
    public const string Serial = "2050PDN123456";
    public const string Before = "DSM 7.2.1-69057 Update 5";
    public const string Expected = "DSM 7.2.2-72806";
    public const string PreCheckClean = """{"success":true,"data":{"unsupported_packages":[]}}""";

    public static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    public static readonly DsmUpgradeTrackingPolicy Fast = new()
    {
        ProgressInterval = TimeSpan.Zero,
        ProbeInterval = TimeSpan.Zero,
        MaxProbeInterval = TimeSpan.Zero,
        VerifyInterval = TimeSpan.Zero,
    };

    public UpgradeRig(DsmUpgradeFollowUps? followUps = null, ManualTimeProvider? clock = null, string sid = "sid", DsmEndpoint? endpoint = null)
    {
        Nas = new FakeNas();
        foreach (var api in new[] { DsmInfo, Upgrade, PreCheck, Patch, Download, "SYNO.Core.Upgrade.Server" })
        {
            Nas.Apis[api] = new FakeApi("entry.cgi", 1, 3, "JSON");
        }

        Transport = new DsmTransport(endpoint ?? Endpoint, Nas) { RetryDelay = TimeSpan.Zero };
        Transport.AdoptSession(sid, null);
        Transport.SessionEnded += (_, _) => Interlocked.Increment(ref _sessionEnds);
        Clock = clock ?? new ManualTimeProvider();
        FollowUps = followUps ?? new DsmUpgradeFollowUps();
        Tracking = new DsmUpgradeTracking(Transport, NasConnectionTarget.Direct(endpoint ?? Endpoint), FollowUps, Fast, Clock);
    }

    private int _sessionEnds;

    public FakeNas Nas { get; }
    public DsmTransport Transport { get; }
    public ManualTimeProvider Clock { get; }
    public DsmUpgradeFollowUps FollowUps { get; }
    public DsmUpgradeTracking Tracking { get; }
    public AdministrationService Service => Tracking.Service;
    public int SessionEnds => Volatile.Read(ref _sessionEnds);

    /// <summary>Simulated time per scripted answer.</summary>
    public TimeSpan Step { get; set; } = TimeSpan.FromSeconds(15);

    public static string Info(string version, string serial = Serial, string model = Model, long uptime = 864000) =>
        JsonSerializer.Serialize(new { success = true, data = new { model, serial, version_string = version, uptime } });

    public static string Error(int code) => "{\"success\":false,\"error\":{\"code\":" + code + "}}";

    public static string Progress(int percent, bool finished = false) =>
        "{\"success\":true,\"data\":{\"progress\":" + percent + ",\"finished\":" + (finished ? "true" : "false") + "}}";

    public static HttpResponseMessage Booted(bool done) => FakeNas.Json("{\"boot_done\":" + (done ? "true" : "false") + ",\"success\":true}");

    public static Task<HttpResponseMessage> Down() => Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused"));

    /// <summary>A repeating answer that moves the clock by <see cref="Step"/> first.</summary>
    public void Every(string api, string method, Func<RecordedRequest, Task<HttpResponseMessage>> answer) =>
        Nas.OnAsync(api, method, (request, _) =>
        {
            Clock.Advance(Step);
            return answer(request);
        });

    public void Every(string api, string method, Func<RecordedRequest, HttpResponseMessage> answer) => Every(api, method, r => Task.FromResult(answer(r)));

    /// <summary>The unauthenticated /webman/pingpong.cgi probe has no api parameter.</summary>
    public void Ping(Func<Task<HttpResponseMessage>> answer) => Every(string.Empty, string.Empty, _ => answer());

    public int Count(string api, string method) => Nas.For(api, method).Count();

    public int Pings => Nas.Requests.Count(r => r.Uri.AbsolutePath == "/webman/pingpong.cgi");

    /// <summary>A plan of an online update (expected version known) with a clean pre-check.</summary>
    public async Task<DsmUpgradePlan> OnlinePlanAsync(string? offered = Expected)
    {
        Nas.On(Download, "start", """{"success":true}""");
        Nas.On(Download, "status", """{"success":true,"data":{"progress":100,"status":"downloaded"}}""");
        return await Service.DownloadOnlineAndPrepareAsync(new OnlineUpdate(true, offered, null), null, DsmUpgradeDownloadPolicy.Default with { PollInterval = TimeSpan.Zero });
    }

    /// <summary>A plan of an uploaded .pat (no expected version) with a clean pre-check.</summary>
    public async Task<DsmUpgradePlan> FilePlanAsync()
    {
        Nas.On(Patch, "upload", """{"success":true}""");
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "DSM_DS920+_72806.pat");
            await File.WriteAllTextAsync(path, "payload");
            return await Service.UploadAndPrepareAsync(path);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    /// <summary>
    /// The usual NAS before the start: identity, a pre-check (clean unless given; null registers none) and an accepted start (unless
    /// <paramref name="acceptStart"/> is false). A test that needs another answer registers it instead, never after (answers queue).
    /// </summary>
    public void Standard(Func<string>? info = null, string? preCheck = PreCheckClean, bool acceptStart = true)
    {
        Every(DsmInfo, "getinfo", _ => FakeNas.Json(info?.Invoke() ?? Info(Before)));
        if (preCheck is not null)
        {
            Nas.On(PreCheck, "get", preCheck);
        }

        if (acceptStart)
        {
            Nas.On(Upgrade, "start", """{"success":true}""");
        }
    }

    /// <summary>The state of the update at this moment (read inside scripted answers: no event subscription can race the run).</summary>
    public DsmUpgradeState? StateNow => Tracking.Current?.Snapshot.State;

    public async Task<DsmUpgradeSnapshot> StartAndSettleAsync(DsmUpgradePlan plan, bool allowOverUncertain = false)
    {
        var started = Tracking.Start(plan.Approve(), allowOverUncertain);
        Assert.Equal(DsmUpgradeStartRefusal.None, started.Refusal);
        await started.Tracker!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));
        return started.Tracker.Snapshot;
    }

    public void Dispose()
    {
        Tracking.Dispose();
        Transport.Dispose();
    }
}

/// <summary>The strict reading of DSM's pre-check (the macOS schema, unmeasured on a NAS: anything outside it blocks the start).</summary>
public sealed class UpgradePreCheckTests
{
    private static UpgradePreCheck Parse(string json)
    {
        using var document = JsonDocument.Parse(json);
        return UpgradePreCheck.Parse(document.RootElement);
    }

    [Theory]
    [InlineData("""{"unsupported_packages":["PHP 7.4","Node.js v18"]}""", "Node.js v18|PHP 7.4")]
    [InlineData("""{"break_pkgs":[{"display_name":"PHP 7.4"},{"name":"MariaDB"}]}""", "MariaDB|PHP 7.4")]
    [InlineData("""{"remove_packages":[{"package":"Plex"}],"packages":["plex"," Plex "]}""", "Plex")]
    [InlineData("""{"packages":["A",{"name":"B"}]}""", "A|B")]
    [InlineData("""{"break_pkgs":[{"display_name":"  ","name":"Shown"}]}""", "Shown")]
    [InlineData("""{"unsupported_packages":[],"remove_packages":[],"break_pkgs":[],"packages":[]}""", "")]
    public void The_known_schema_is_understood_and_names_every_package(string json, string expected)
    {
        var result = Parse(json);

        Assert.True(result.IsUnderstood);
        Assert.Equal(PreCheckProblem.None, result.Problem);
        Assert.Equal(expected.Length == 0 ? [] : expected.Split('|'), result.AffectedPackages);
    }

    [Theory]
    [InlineData("""[]""", PreCheckProblem.NotAnObject, null)]
    [InlineData("""{}""", PreCheckProblem.NoKnownList, null)]
    [InlineData("""{"unsupported_packages":[],"blockers":["The volume is degraded"]}""", PreCheckProblem.UnknownField, "blockers")]
    [InlineData("""{"packages":[],"need_reboot":true}""", PreCheckProblem.UnknownField, "need_reboot")]
    [InlineData("""{"packages":[],"error":null}""", PreCheckProblem.UnknownField, "error")]
    [InlineData("""{"version":"7.2.2","model":"DS920+"}""", PreCheckProblem.UnknownField, "version")]
    [InlineData("""{"packages":null}""", PreCheckProblem.ListNotArray, "packages")]
    [InlineData("""{"break_pkgs":{"name":"A"}}""", PreCheckProblem.ListNotArray, "break_pkgs")]
    [InlineData("""{"packages":"PHP"}""", PreCheckProblem.ListNotArray, "packages")]
    [InlineData("""{"unsupported_packages":[""]}""", PreCheckProblem.EntryUnreadable, "unsupported_packages")]
    [InlineData("""{"unsupported_packages":["B",""]}""", PreCheckProblem.EntryUnreadable, "unsupported_packages")]
    [InlineData("""{"packages":[42]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[null]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[["A"]]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[{}]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[{"name":7}]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[{"name":" "}]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":["Line\nbreak"]}""", PreCheckProblem.EntryUnreadable, "packages")]
    [InlineData("""{"packages":[{"id":"MariaDB10"}]}""", PreCheckProblem.EntryUnknownField, "packages")]
    [InlineData("""{"packages":[{"name":"A","blocking":true}]}""", PreCheckProblem.EntryUnknownField, "packages")]
    [InlineData("""{"packages":[],"packages":["A"]}""", PreCheckProblem.DuplicateField, "packages")]
    [InlineData("""{"packages":[{"name":"A","name":"B"}]}""", PreCheckProblem.DuplicateField, "packages")]
    public void Anything_outside_the_schema_is_not_understood(string json, PreCheckProblem problem, string? field)
    {
        var result = Parse(json);

        Assert.False(result.IsUnderstood);
        Assert.Equal(problem, result.Problem);
        Assert.Equal(field, result.ProblemField);
        Assert.Empty(result.AffectedPackages); // an unreadable answer never reads as "no consequence" or as a partial list
    }

    [Fact]
    public void The_problem_field_shown_to_the_user_is_bounded_and_without_control_characters()
    {
        var result = Parse("{\"" + new string('x', 100) + "\\u0007\":1}");

        Assert.Equal(PreCheckProblem.UnknownField, result.Problem);
        Assert.Equal(64, result.ProblemField!.Length);
        Assert.DoesNotContain('\u0007', result.ProblemField);
    }
}

/// <summary>The plan is the only way to the start; the start re-validates and is sent once (SingleAttempt also after a timeout).</summary>
public sealed class UpgradePreflightTests
{
    [Fact]
    public async Task An_unreadable_pre_check_gives_no_plan_and_the_start_cannot_be_sent()
    {
        using var rig = new UpgradeRig();
        rig.Standard(preCheck: """{"success":true,"data":{"unsupported_packages":[],"blockers":["degraded"]}}""");

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.FilePlanAsync());

        Assert.Equal(DsmUpgradeIssue.PreCheckNotUnderstood, ex.Issue);
        Assert.Equal(PreCheckProblem.UnknownField, ex.PreCheck!.Problem);
        Assert.Equal(UpgradeSourceKind.File, ex.Staged!.Kind);
        Assert.Equal(0, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task A_malformed_pre_check_after_an_online_download_gives_no_plan()
    {
        using var rig = new UpgradeRig();
        rig.Standard(preCheck: """{"success":true,"data":{"packages":[{"id":"x"}]}}""");

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.OnlinePlanAsync());

        Assert.Equal(DsmUpgradeIssue.PreCheckNotUnderstood, ex.Issue);
        Assert.Equal(UpgradeSourceKind.Online, ex.Staged!.Kind);
        Assert.Equal(0, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task Valid_blockers_are_named_in_the_plan_and_bound_to_the_nas()
    {
        using var rig = new UpgradeRig();
        rig.Standard(preCheck: """{"success":true,"data":{"unsupported_packages":["PHP 7.4"],"break_pkgs":[{"display_name":"MariaDB 10"}]}}""");

        var plan = await rig.OnlinePlanAsync();

        Assert.Equal(["MariaDB 10", "PHP 7.4"], plan.PreCheck.AffectedPackages);
        Assert.Equal(new NasUpgradeIdentity(UpgradeRig.Model, UpgradeRig.Serial, UpgradeRig.Before, 864000), plan.Before);
        Assert.Equal(UpgradeRig.Expected, plan.ExpectedVersion);
        Assert.Equal(UpgradeRig.Endpoint, plan.Endpoint);
        Assert.False(plan.StartAttempted);
    }

    [Fact]
    public async Task A_file_plan_records_the_file_and_has_no_expected_version()
    {
        using var rig = new UpgradeRig();
        rig.Standard();

        var plan = await rig.FilePlanAsync();

        Assert.Equal("DSM_DS920+_72806.pat", plan.Source.FileName);
        Assert.Equal(7, plan.Source.FileSize);
        Assert.Null(plan.ExpectedVersion); // no measured DSM answer says which version a .pat contains
    }

    [Theory]
    [InlineData("""{"success":true,"data":{"model":"DS920+","serial":"","version_string":"DSM 7.2"}}""")]
    [InlineData("""{"success":true,"data":{"model":" ","serial":"S","version_string":"DSM 7.2"}}""")]
    [InlineData("""{"success":true,"data":{"model":"DS920+","serial":"S"}}""")]
    public async Task A_nas_that_does_not_report_its_identity_gives_no_plan(string info)
    {
        using var rig = new UpgradeRig();
        rig.Nas.On(UpgradeRig.DsmInfo, "getinfo", info);
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean);

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.OnlinePlanAsync());

        Assert.Equal(DsmUpgradeIssue.IdentityUnreadable, ex.Issue);
        Assert.NotNull(ex.Staged);
    }

    [Fact]
    public async Task An_online_offer_of_the_installed_version_is_refused()
    {
        using var rig = new UpgradeRig();
        rig.Standard();

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.OnlinePlanAsync(UpgradeRig.Before));

        Assert.Equal(DsmUpgradeIssue.AlreadyInstalled, ex.Issue);
    }

    [Fact]
    public async Task The_start_reads_the_nas_and_the_pre_check_again_and_is_sent_once()
    {
        using var rig = new UpgradeRig();
        rig.Standard();
        var plan = await rig.OnlinePlanAsync();
        rig.Nas.Requests.Clear();

        await rig.Service.StartUpgradeAsync(plan.Approve());

        var calls = rig.Nas.Requests.Where(r => r.Api.Length > 0 && r.Api != "SYNO.API.Info").Select(r => r.Api + "/" + r.ApiMethod).ToList();
        Assert.Equal([UpgradeRig.DsmInfo + "/getinfo", UpgradeRig.PreCheck + "/get", UpgradeRig.Upgrade + "/start"], calls);
        Assert.True(plan.StartAttempted);
    }

    [Theory]
    [InlineData("packages", DsmUpgradeIssue.PreCheckChanged)]
    [InlineData("unreadable", DsmUpgradeIssue.PreCheckNotUnderstood)]
    [InlineData("serial", DsmUpgradeIssue.NasChanged)]
    [InlineData("version", DsmUpgradeIssue.NasChanged)]
    [InlineData("network", DsmUpgradeIssue.PreflightUnreadable)]
    public async Task A_change_found_right_before_the_start_sends_nothing(string change, DsmUpgradeIssue issue)
    {
        using var rig = new UpgradeRig();
        var info = UpgradeRig.Info(UpgradeRig.Before);
        var preCheck = UpgradeRig.PreCheckClean;
        var down = false;
        rig.Nas.OnAsync(UpgradeRig.DsmInfo, "getinfo", (_, _) => down ? UpgradeRig.Down() : Task.FromResult(FakeNas.Json(info)));
        rig.Nas.OnFunc(UpgradeRig.PreCheck, "get", _ => FakeNas.Json(preCheck));
        rig.Nas.On(UpgradeRig.Upgrade, "start", """{"success":true}""");
        var plan = await rig.OnlinePlanAsync();
        switch (change)
        {
            case "packages": preCheck = """{"success":true,"data":{"unsupported_packages":["PHP 7.4"]}}"""; break;
            case "unreadable": preCheck = """{"success":true,"data":{"unsupported_packages":[],"x":1}}"""; break;
            case "serial": info = UpgradeRig.Info(UpgradeRig.Before, serial: "OTHER"); break;
            case "version": info = UpgradeRig.Info("DSM 7.2.1-69057 Update 6"); break;
            default: down = true; break;
        }

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.Service.StartUpgradeAsync(plan.Approve()));

        Assert.Equal(issue, ex.Issue);
        Assert.Equal(0, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task A_plan_is_started_at_most_once_also_after_a_timeout()
    {
        using var rig = new UpgradeRig();
        rig.Standard(acceptStart: false);
        rig.Nas.OnAsync(UpgradeRig.Upgrade, "start", (_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException("timeout")));
        var plan = await rig.OnlinePlanAsync();

        var timeout = await Assert.ThrowsAsync<DsmException>(() => rig.Service.StartUpgradeAsync(plan.Approve()));
        var again = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.Service.StartUpgradeAsync(plan.Approve()));

        Assert.True(timeout.IsTimeout);
        Assert.False(DsmException.ProvesNotApplied(timeout));
        Assert.Equal(DsmUpgradeIssue.StartAlreadyAttempted, again.Issue);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start")); // SingleAttempt: the transport did not retry, the plan refused a second attempt
    }

    [Fact]
    public void The_installation_request_has_no_public_entry_without_an_approval()
    {
        var entries = typeof(AdministrationService).GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.Name.Contains("Upgrade", StringComparison.Ordinal) && m.Name.StartsWith("Start", StringComparison.Ordinal))
            .ToList();

        var only = Assert.Single(entries);
        Assert.Equal(typeof(DsmUpgradeApproval), only.GetParameters()[0].ParameterType);
        Assert.Empty(typeof(DsmUpgradePlan).GetConstructors()); // plans come only from the service, after staging
        Assert.Empty(typeof(DsmUpgradeApproval).GetConstructors());
    }

    [Fact]
    public async Task A_plan_of_another_connection_is_refused_without_a_request()
    {
        using var rig = new UpgradeRig();
        rig.Standard();
        var plan = await rig.OnlinePlanAsync();
        using var other = new UpgradeRig(endpoint: new DsmEndpoint(true, "other.local", 5001));
        other.Standard();

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => other.Service.StartUpgradeAsync(plan.Approve()));
        var tracked = other.Tracking.Start(plan.Approve());

        Assert.Equal(DsmUpgradeIssue.WrongNas, ex.Issue);
        Assert.Equal(DsmUpgradeStartRefusal.WrongNas, tracked.Refusal);
        Assert.Empty(other.Nas.Requests);
        Assert.False(plan.StartAttempted);
    }

    [Fact]
    public async Task A_refused_check_can_be_read_again_without_sending_the_file_again()
    {
        using var rig = new UpgradeRig();
        rig.Standard(preCheck: null);
        rig.Nas.On(UpgradeRig.PreCheck, "get", """{"success":true,"data":{"packages":[7]}}""", UpgradeRig.PreCheckClean);
        var refused = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.FilePlanAsync());

        var plan = await rig.Service.RecheckAsync(refused.Staged!);

        Assert.True(plan.PreCheck.IsUnderstood);
        Assert.Equal(refused.Staged, plan.Source);
        Assert.Equal(1, rig.Count(UpgradeRig.Patch, "upload"));
    }
}

/// <summary>
/// The tracking state machine. A reachable NAS is never success; the version counts only from an authenticated read after an observed
/// restart; session end, permission denial, network loss, the expected restart and real failures are told apart; the start is never resent.
/// </summary>
public sealed class UpgradeTrackingTests
{
    [Fact]
    public async Task Reboot_then_the_expected_version_is_verified_after_the_next_sign_in()
    {
        var followUps = new DsmUpgradeFollowUps();
        var clock = new ManualTimeProvider();
        using var first = new UpgradeRig(followUps, clock);
        var phase = 0; // 0 before the start, 1 installing, 2 restarting, 3 booted
        var progress = 0;
        var states = new List<DsmUpgradeState?>();
        first.Standard(() =>
        {
            if (phase == 3)
            {
                states.Add(first.StateNow);
            }

            return phase < 3 ? UpgradeRig.Info(UpgradeRig.Before) : UpgradeRig.Error(119);
        });
        first.Every(UpgradeRig.Upgrade, "progress", _ =>
        {
            phase = Math.Max(phase, 1);
            progress += 40;
            return progress <= 80 ? FakeNas.Json(UpgradeRig.Progress(progress)) : FakeNas.Json(UpgradeRig.Progress(100, finished: true));
        });
        var pings = 0;
        first.Ping(() =>
        {
            states.Add(first.StateNow);
            pings++;
            phase = pings <= 4 ? 2 : 3;
            return pings <= 2 ? UpgradeRig.Down() : Task.FromResult(UpgradeRig.Booted(pings > 4));
        });
        var plan = await first.OnlinePlanAsync();

        var started = first.Tracking.Start(plan.Approve());
        await started.Tracker!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var ended = started.Tracker.Snapshot;

        Assert.Equal(DsmUpgradeState.VerificationRequired, ended.State);
        Assert.Equal(DsmUpgradeReason.SessionEnded, ended.Reason);
        Assert.True(ended.RestartObserved);
        Assert.True(ended.InstallReportedFinished);
        Assert.Equal(1, first.SessionEnds);
        Assert.False(first.Transport.HasSession);
        Assert.True(followUps.AwaitsCheckAfterSignIn(started.Tracker.Target));
        Assert.Equal(DsmUpgradeState.Installing, states[0]); // the first probe follows the end of the installation
        Assert.Contains(DsmUpgradeState.Disconnected, states);
        Assert.Equal(DsmUpgradeState.Reachable, states[^1]); // the version read after boot_done: reachable, not verified
        Assert.DoesNotContain(DsmUpgradeState.Verified, states);

        // A new session to the same NAS (the restart ended the old one) a few minutes later: the expectation was kept; only reads are sent.
        clock.Advance(TimeSpan.FromMinutes(5));
        using var second = new UpgradeRig(followUps, clock, sid: "sid2");
        second.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(UpgradeRig.Info(UpgradeRig.Expected, uptime: 240)));

        Assert.True(second.Tracking.CheckAfterSignIn());
        await second.Tracking.Current!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var verified = second.Tracking.Current.Snapshot;

        Assert.Same(started.Tracker, second.Tracking.Current);
        Assert.Equal(DsmUpgradeState.Verified, verified.State);
        Assert.Equal(UpgradeRig.Expected, verified.Found!.Version);
        Assert.Equal(1, first.Count(UpgradeRig.Upgrade, "start"));
        Assert.Equal(0, second.Count(UpgradeRig.Upgrade, "start"));
        Assert.All(second.Nas.Requests, r => Assert.True(r.Api is "SYNO.API.Info" or UpgradeRig.DsmInfo, r.Api + "/" + r.ApiMethod));
        Assert.False(second.Tracking.CheckAfterSignIn()); // nothing waits any more
    }

    [Fact]
    public async Task Reboot_then_the_previous_version_is_a_failure()
    {
        using var rig = new UpgradeRig();
        var pings = 0;
        rig.Standard(() => UpgradeRig.Info(UpgradeRig.Before, uptime: pings > 3 ? 1 : 864000)); // booted again, still the old version
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        rig.Ping(() => ++pings <= 3 ? UpgradeRig.Down() : Task.FromResult(UpgradeRig.Booted(true)));
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.Failed, final.State);
        Assert.Equal(DsmUpgradeReason.VersionUnchanged, final.Reason);
        Assert.Equal(UpgradeRig.Before, final.Found!.Version);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task A_network_break_during_the_installation_is_not_taken_for_the_restart()
    {
        using var rig = new UpgradeRig();
        var rebooted = false;
        var verdicts = new List<DsmUpgradeState?>();
        rig.Standard(() =>
        {
            verdicts.Add(rig.StateNow);
            return rebooted ? UpgradeRig.Info(UpgradeRig.Expected, uptime: 1) : UpgradeRig.Info(UpgradeRig.Before); // uptime 10 days: no boot
        });
        var polls = 0;
        rig.Every(UpgradeRig.Upgrade, "progress", _ => ++polls switch
        {
            1 => FakeNas.Json(UpgradeRig.Progress(40)),
            2 => throw new HttpRequestException("The client lost its network"),
            3 => FakeNas.Json(UpgradeRig.Progress(60)),
            _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)),
        });
        var pings = 0;
        rig.Ping(() => ++pings switch
        {
            1 or 2 => UpgradeRig.Down(),          // two failed probes during the break (counts as "restart seen" without uptime)
            3 => Task.FromResult(UpgradeRig.Booted(true)),
            4 or 5 => UpgradeRig.Down(),          // the real restart after the installation ended
            _ => Task.FromResult(Rebooted()),
        });
        HttpResponseMessage Rebooted()
        {
            rebooted = true;
            return UpgradeRig.Booted(true);
        }

        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        // The version read after the break showed the old version with a 10-day uptime: no failure, the installation was followed again.
        Assert.Equal(4, polls);
        Assert.Equal(DsmUpgradeState.Verified, final.State);
        Assert.True(final.BootedAfterStart);
        Assert.DoesNotContain(DsmUpgradeState.Failed, verdicts);
    }

    [Theory]
    [InlineData(true, DsmUpgradeReason.VersionNotConfirmed)]
    [InlineData(false, DsmUpgradeReason.ExpectedVersionUnknown)]
    public async Task Reboot_then_another_version_is_reported_but_not_verified(bool online, DsmUpgradeReason reason)
    {
        using var rig = new UpgradeRig();
        var restarted = false;
        rig.Standard(() => restarted ? UpgradeRig.Info("DSM 7.3-80000", uptime: 1) : UpgradeRig.Info(UpgradeRig.Before));
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        var pings = 0;
        rig.Ping(() =>
        {
            if (++pings <= 2)
            {
                return UpgradeRig.Down();
            }

            restarted = true;
            return Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = online ? await rig.OnlinePlanAsync() : await rig.FilePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.VerificationRequired, final.State);
        Assert.Equal(reason, final.Reason);
        Assert.Equal("DSM 7.3-80000", final.Found!.Version);
    }

    [Fact]
    public async Task A_nas_that_answers_at_once_without_upgrading_is_never_reported_as_back_or_done()
    {
        using var rig = new UpgradeRig { Step = TimeSpan.FromSeconds(30) };
        var states = new List<DsmUpgradeState?>();
        rig.Standard(() =>
        {
            states.Add(rig.StateNow);
            return UpgradeRig.Info(UpgradeRig.Before);
        });
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        rig.Ping(() =>
        {
            states.Add(rig.StateNow);
            return Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.OutcomeUnknown, final.State);
        Assert.Equal(DsmUpgradeReason.NoRestartObserved, final.Reason);
        Assert.False(final.RestartObserved);
        Assert.Equal(UpgradeRig.Before, final.Found!.Version);
        Assert.True(states.Count > 20);
        Assert.DoesNotContain(DsmUpgradeState.Reachable, states);
        Assert.DoesNotContain(DsmUpgradeState.Disconnected, states);
        Assert.DoesNotContain(DsmUpgradeState.Verified, states);

        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
        Assert.True(final.EndedAt - final.StartedAt >= DsmUpgradeTrackingPolicy.Default.RestartWait);
    }

    /// <summary>A handshake refused with a certificate the policy may excuse (nobody is asked in the rig: the transport has no policy).</summary>
    private static Task<HttpResponseMessage> RefusedCertificate() => Task.FromException<HttpResponseMessage>(
        new HttpRequestException("The SSL connection could not be established, see inner exception.",
            new DsmAccess.Core.Security.CertificateRejectedException(new DsmAccess.Core.Security.CertificateRejection(
                "nas.local", 5001, DsmAccess.Core.Security.CertificateProblems.UntrustedIssuer,
                new DsmAccess.Core.Security.CertificateDetails("12:34:56:78", "CN=nas", "CN=Synology", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1)),
                CanBeApproved: true))));

    [Fact]
    public async Task A_refused_certificate_after_the_restart_ends_the_following_with_its_own_reason_not_as_unreachable()
    {
        // DSM came back with a new self-signed certificate that was not accepted.
        var followUps = new DsmUpgradeFollowUps();
        using var rig = new UpgradeRig(followUps);
        rig.Standard();
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        var pings = 0;
        rig.Ping(() => ++pings <= 2 ? UpgradeRig.Down() : RefusedCertificate());
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.VerificationRequired, final.State);
        Assert.Equal(DsmUpgradeReason.CertificateChanged, final.Reason);
        var error = Assert.IsType<DsmException>(final.Error);
        Assert.Equal(DsmErrorKind.UntrustedCertificate, error.Kind);
        Assert.Equal("12:34:56:78", error.Certificate?.Fingerprint);
        Assert.Equal(3, rig.Pings); // no hour of "not answering" probes
        Assert.True(followUps.AwaitsCheckAfterSignIn(NasConnectionTarget.Direct(UpgradeRig.Endpoint)));
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task A_refused_certificate_on_the_version_read_ends_with_the_same_reason()
    {
        using var rig = new UpgradeRig();
        var restarted = false;
        rig.Every(UpgradeRig.DsmInfo, "getinfo", _ => restarted ? RefusedCertificate() : Task.FromResult(FakeNas.Json(UpgradeRig.Info(UpgradeRig.Before))));
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean);
        rig.Nas.On(UpgradeRig.Upgrade, "start", """{"success":true}""");
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        var pings = 0;
        rig.Ping(() =>
        {
            if (++pings <= 2)
            {
                return UpgradeRig.Down();
            }

            restarted = true;
            return Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal((DsmUpgradeState.VerificationRequired, DsmUpgradeReason.CertificateChanged), (final.State, final.Reason));
        Assert.Equal(DsmErrorKind.UntrustedCertificate, Assert.IsType<DsmException>(final.Error).Kind);
    }

    [Fact]
    public async Task After_a_refused_certificate_the_next_sign_in_checks_the_version_with_only_reads()
    {
        var clock = new ManualTimeProvider();
        var followUps = new DsmUpgradeFollowUps();
        using var first = new UpgradeRig(followUps, clock);
        first.Standard();
        first.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        var pings = 0;
        first.Ping(() => ++pings <= 3 ? UpgradeRig.Down() : RefusedCertificate());
        var plan = await first.OnlinePlanAsync();
        var ended = await first.StartAndSettleAsync(plan);
        Assert.Equal(DsmUpgradeReason.CertificateChanged, ended.Reason);
        Assert.True(UpgradeTrackingUi.ShowsMessage(ended)); // told at once, not only at the next sign-in

        // The user verified the new certificate while signing in again (the sign-in asks about it).
        clock.Advance(TimeSpan.FromMinutes(5));
        using var second = new UpgradeRig(followUps, clock, sid: "sid2");
        second.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(UpgradeRig.Info(UpgradeRig.Expected, uptime: 240)));

        Assert.True(second.Tracking.CheckAfterSignIn());
        await second.Tracking.Current!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(DsmUpgradeState.Verified, second.Tracking.Current.Snapshot.State);
        Assert.Equal(0, second.Count(UpgradeRig.Upgrade, "start"));
        Assert.All(second.Nas.Requests, r => Assert.True(r.Api is "SYNO.API.Info" or UpgradeRig.DsmInfo, r.Api + "/" + r.ApiMethod));
    }

    [Fact]
    public async Task An_unreachable_nas_ends_as_unknown_at_the_deadline()
    {
        using var rig = new UpgradeRig();
        rig.Standard();
        rig.Every(UpgradeRig.Upgrade, "progress", _ => UpgradeRig.Down());
        rig.Ping(UpgradeRig.Down);
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.OutcomeUnknown, final.State);
        Assert.Equal(DsmUpgradeReason.Unreachable, final.Reason);
        Assert.True(final.RestartObserved);
        Assert.Null(final.Found);
        Assert.InRange(rig.Pings, 200, 250); // 60 min of 15 s steps: bounded, no busy loop
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public void The_reachability_probe_backs_off_and_is_bounded()
    {
        var policy = DsmUpgradeTrackingPolicy.Default;

        Assert.Equal(TimeSpan.FromSeconds(15), policy.ProbeDelay(1));
        Assert.Equal(TimeSpan.FromSeconds(15), policy.ProbeDelay(7));
        Assert.Equal(TimeSpan.FromSeconds(30), policy.ProbeDelay(8));
        Assert.Equal(TimeSpan.FromSeconds(60), policy.ProbeDelay(16));
        Assert.Equal(TimeSpan.FromSeconds(60), policy.ProbeDelay(10_000));
        Assert.Equal(TimeSpan.FromMinutes(60), policy.Deadline);
        Assert.Equal(TimeSpan.FromSeconds(5), policy.ProgressInterval);
    }

    [Theory]
    [InlineData(119)]
    [InlineData(106)]
    public async Task A_progress_read_answered_with_session_end_needs_a_new_sign_in_and_is_not_a_restart(int code)
    {
        using var rig = new UpgradeRig();
        rig.Standard();
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Error(code)));
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.VerificationRequired, final.State);
        Assert.Equal(DsmUpgradeReason.SessionEnded, final.Reason);
        Assert.False(final.RestartObserved);
        Assert.Equal(0, rig.Pings); // not treated as "rebooting"
        Assert.Equal(1, rig.SessionEnds);
        Assert.True(rig.FollowUps.AwaitsCheckAfterSignIn(NasConnectionTarget.Direct(UpgradeRig.Endpoint)));
    }

    [Fact]
    public async Task A_permission_denial_is_told_apart_from_a_restart_and_from_a_failure()
    {
        using var rig = new UpgradeRig();
        var phase = 0;
        rig.Standard(() => phase == 0 ? UpgradeRig.Info(UpgradeRig.Before) : UpgradeRig.Error(105));
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Error(105)));
        var pings = 0;
        rig.Ping(() =>
        {
            phase = 1;
            return ++pings <= 2 ? UpgradeRig.Down() : Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.True(final.ProgressUnavailable);
        Assert.Equal(DsmUpgradeState.VerificationRequired, final.State);
        Assert.Equal(DsmUpgradeReason.PermissionDenied, final.Reason);
        Assert.Equal(0, rig.SessionEnds);
    }

    [Fact]
    public async Task A_lost_start_answer_is_never_resent_and_the_installation_is_still_followed()
    {
        using var rig = new UpgradeRig();
        var restarted = false;
        rig.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(restarted ? UpgradeRig.Info(UpgradeRig.Expected, uptime: 1) : UpgradeRig.Info(UpgradeRig.Before)));
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean);
        rig.Nas.OnAsync(UpgradeRig.Upgrade, "start", (_, _) => Task.FromException<HttpResponseMessage>(new TaskCanceledException("timeout")));
        var progress = 0;
        DsmUpgradeSnapshot? atFirstProgress = null;
        rig.Every(UpgradeRig.Upgrade, "progress", _ =>
        {
            atFirstProgress ??= rig.Tracking.Current!.Snapshot;
            return (progress += 50) <= 100 ? FakeNas.Json(UpgradeRig.Progress(progress)) : throw new HttpRequestException("reset");
        });
        var pings = 0;
        rig.Ping(() =>
        {
            if (++pings <= 2)
            {
                return UpgradeRig.Down();
            }

            restarted = true;
            return Task.FromResult(UpgradeRig.Booted(true));
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
        Assert.Equal(DsmUpgradeState.Installing, atFirstProgress!.State);
        Assert.Equal(DsmUpgradeReason.StartUnconfirmed, atFirstProgress.Reason);
        Assert.False(final.StartConfirmed);
        Assert.True(final.StartAnswerLost);
        Assert.Equal(DsmUpgradeState.Verified, final.State); // the version after the restart proves what the lost answer could not
    }

    [Fact]
    public async Task A_start_refused_with_an_error_code_is_a_failure_without_following()
    {
        using var rig = new UpgradeRig();
        rig.Standard(acceptStart: false);
        var plan = await rig.OnlinePlanAsync();
        rig.Nas.OnFunc(UpgradeRig.Upgrade, "start", _ => FakeNas.Json(UpgradeRig.Error(4302)));

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.Failed, final.State);
        Assert.Equal(DsmUpgradeReason.NotStarted, final.Reason);
        Assert.Equal(4302, Assert.IsType<DsmException>(final.Error).Code);
        Assert.Equal(0, rig.Count(UpgradeRig.Upgrade, "progress"));
        Assert.Equal(0, rig.Pings);
    }

    [Fact]
    public async Task A_change_found_by_the_checks_before_the_start_is_a_failure_without_any_start()
    {
        using var rig = new UpgradeRig();
        rig.Standard(preCheck: null);
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean, """{"success":true,"data":{"unsupported_packages":["PHP 7.4"]}}""");
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.Failed, final.State);
        Assert.Equal(DsmUpgradeReason.NotStarted, final.Reason);
        Assert.Equal(DsmUpgradeIssue.PreCheckChanged, final.StartRefusal);
        Assert.Equal(0, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task Stopping_the_following_leaves_the_installation_alone_and_a_check_reads_the_result()
    {
        using var rig = new UpgradeRig();
        var installed = false;
        rig.Standard(() => installed ? UpgradeRig.Info(UpgradeRig.Expected, uptime: 120) : UpgradeRig.Info(UpgradeRig.Before));
        var polls = 0;
        rig.Every(UpgradeRig.Upgrade, "progress", _ =>
        {
            if (++polls == 3)
            {
                Assert.True(rig.Tracking.StopTracking());
            }

            return FakeNas.Json(UpgradeRig.Progress(polls * 10));
        });
        var plan = await rig.OnlinePlanAsync();
        var tracker = rig.Tracking.Start(plan.Approve()).Tracker!;

        await tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var stopped = tracker.Snapshot;

        Assert.Equal(DsmUpgradeState.OutcomeUnknown, stopped.State);
        Assert.Equal(DsmUpgradeReason.TrackingStopped, stopped.Reason);
        Assert.True(stopped.CanCheckAgain);
        Assert.InRange(polls, 3, 4);

        // Much later the NAS restarted with the new version (uptime 2 min, 20 min after the start): a check reads it.
        rig.Clock.Advance(TimeSpan.FromMinutes(20));
        installed = true;
        Assert.True(rig.Tracking.CheckAgain());
        await tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(DsmUpgradeState.Verified, tracker.Snapshot.State);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
        Assert.All(rig.Nas.Requests, r => Assert.True(
            r.Api is "SYNO.API.Info" or UpgradeRig.DsmInfo or UpgradeRig.PreCheck or UpgradeRig.Download or UpgradeRig.Upgrade,
            r.Api + "/" + r.ApiMethod)); // no stop or cancel of the installation exists
    }

    [Fact]
    public async Task Stopping_the_following_during_the_start_does_not_abort_the_start_request()
    {
        using var rig = new UpgradeRig();
        rig.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(UpgradeRig.Info(UpgradeRig.Before)));
        rig.Nas.On(UpgradeRig.PreCheck, "get", UpgradeRig.PreCheckClean);
        var startAnswer = new TaskCompletionSource<HttpResponseMessage>();
        var startToken = CancellationToken.None;
        rig.Nas.OnAsync(UpgradeRig.Upgrade, "start", (_, token) =>
        {
            startToken = token;
            return startAnswer.Task;
        });
        var plan = await rig.OnlinePlanAsync();
        var started = rig.Tracking.Start(plan.Approve());
        await WaitUntilAsync(() => rig.Count(UpgradeRig.Upgrade, "start") == 1);

        Assert.True(started.Tracker!.StopTracking());
        Assert.False(startToken.IsCancellationRequested);
        startAnswer.SetResult(FakeNas.Json("""{"success":true}"""));
        await started.Tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.True(started.Tracker.Snapshot.StartConfirmed);
        Assert.Equal(DsmUpgradeReason.TrackingStopped, started.Tracker.Snapshot.Reason);
    }

    [Fact]
    public async Task The_end_of_the_session_stops_following_and_the_next_session_checks_the_version()
    {
        var followUps = new DsmUpgradeFollowUps();
        var clock = new ManualTimeProvider();
        using var first = new UpgradeRig(followUps, clock);
        first.Standard();
        var installing = new TaskCompletionSource();
        first.Nas.OnAsync(UpgradeRig.Upgrade, "progress", async (_, token) =>
        {
            installing.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("not reached");
        });
        var plan = await first.OnlinePlanAsync();
        var started = first.Tracking.Start(plan.Approve());
        await installing.Task.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.True(first.Tracking.IsActive);
        await first.Tracking.EndAsync(TimeSpan.FromSeconds(5)).WaitAsync(TimeSpan.FromSeconds(30));

        var ended = started.Tracker!.Snapshot;
        Assert.False(ended.Running);
        Assert.Equal(DsmUpgradeState.VerificationRequired, ended.State);
        Assert.Equal(DsmUpgradeReason.SessionEnded, ended.Reason);
        Assert.False(first.Tracking.CheckAgain()); // a session that ended starts nothing

        clock.Advance(TimeSpan.FromMinutes(30));
        using var second = new UpgradeRig(followUps, clock, sid: "sid2");
        second.Every(UpgradeRig.DsmInfo, "getinfo", _ => FakeNas.Json(UpgradeRig.Info(UpgradeRig.Expected, uptime: 600)));
        Assert.True(second.Tracking.CheckAfterSignIn());
        await started.Tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));

        Assert.Equal(DsmUpgradeState.Verified, started.Tracker.Snapshot.State); // the uptime shows the restart that happened while signed out
        Assert.Equal(0, second.Count(UpgradeRig.Upgrade, "start"));
    }

    [Fact]
    public async Task One_update_per_nas_is_followed_at_a_time_and_an_uncertain_one_asks_first()
    {
        using var rig = new UpgradeRig();
        rig.Standard();
        var hold = true;
        var installing = new TaskCompletionSource();
        rig.Nas.OnAsync(UpgradeRig.Upgrade, "progress", async (_, token) =>
        {
            installing.TrySetResult();
            if (hold)
            {
                await Task.Delay(Timeout.Infinite, token);
            }

            return FakeNas.Json(UpgradeRig.Error(119));
        });
        var first = await rig.OnlinePlanAsync();
        var second = await rig.OnlinePlanAsync();
        var running = rig.Tracking.Start(first.Approve());
        await installing.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var busy = rig.Tracking.Start(second.Approve());

        Assert.Equal(DsmUpgradeStartRefusal.Busy, busy.Refusal);
        Assert.Null(busy.Tracker);
        Assert.False(second.StartAttempted);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));

        hold = false;
        Assert.True(running.Tracker!.StopTracking());
        await running.Tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(60));
        var uncertain = rig.Tracking.Start(second.Approve());

        Assert.Equal(DsmUpgradeStartRefusal.PreviousUncertain, uncertain.Refusal);
        Assert.Same(running.Tracker, uncertain.Previous);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));

        var final = await rig.StartAndSettleAsync(second, allowOverUncertain: true);
        Assert.Equal(DsmUpgradeReason.SessionEnded, final.Reason);
        Assert.Equal(2, rig.Count(UpgradeRig.Upgrade, "start")); // each confirmed plan once
        Assert.Equal(DsmUpgradeStartRefusal.AlreadyAttempted, rig.Tracking.Start(second.Approve()).Refusal);
    }

    [Fact]
    public async Task Another_nas_answering_after_the_restart_is_not_verified()
    {
        using var rig = new UpgradeRig();
        var restarted = false;
        rig.Standard(() => restarted ? UpgradeRig.Info(UpgradeRig.Expected, serial: "OTHER") : UpgradeRig.Info(UpgradeRig.Before));
        rig.Every(UpgradeRig.Upgrade, "progress", _ => FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        rig.Ping(() =>
        {
            var wasRestarted = restarted;
            restarted = true;
            return wasRestarted ? Task.FromResult(UpgradeRig.Booted(true)) : UpgradeRig.Down();
        });
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.OutcomeUnknown, final.State);
        Assert.Equal(DsmUpgradeReason.OtherNas, final.Reason);
    }

    [Fact]
    public async Task A_changed_version_without_an_observed_restart_is_not_verified()
    {
        using var rig = new UpgradeRig { Step = TimeSpan.FromSeconds(30) };
        var changed = false;
        rig.Standard(() => UpgradeRig.Info(changed ? UpgradeRig.Expected : UpgradeRig.Before, uptime: 10_000_000));
        rig.Every(UpgradeRig.Upgrade, "progress", _ =>
        {
            changed = true;
            return FakeNas.Json(UpgradeRig.Progress(100, finished: true));
        });
        rig.Ping(() => Task.FromResult(UpgradeRig.Booted(true)));
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.Equal(DsmUpgradeState.VerificationRequired, final.State);
        Assert.Equal(DsmUpgradeReason.RestartNotObserved, final.Reason);
    }

    [Fact]
    public async Task An_uptime_shorter_than_the_time_since_the_start_counts_as_the_restart()
    {
        using var rig = new UpgradeRig { Step = TimeSpan.FromMinutes(1) };
        var polls = 0;
        rig.Standard(() => polls < 10 ? UpgradeRig.Info(UpgradeRig.Before) : UpgradeRig.Info(UpgradeRig.Expected, uptime: 120));
        rig.Every(UpgradeRig.Upgrade, "progress", _ => ++polls < 10 ? FakeNas.Json(UpgradeRig.Progress(polls * 10)) : FakeNas.Json(UpgradeRig.Progress(100, finished: true)));
        rig.Ping(() => Task.FromResult(UpgradeRig.Booted(true)));
        var plan = await rig.OnlinePlanAsync();

        var final = await rig.StartAndSettleAsync(plan);

        Assert.False(final.RestartObserved); // the probe never failed
        Assert.True(final.BootedAfterStart);
        Assert.True(final.RestartEvidence);
        Assert.Equal(DsmUpgradeState.Verified, final.State);
    }

    [Fact]
    public async Task A_check_after_sign_in_runs_only_for_an_update_whose_session_ended()
    {
        using var rig = new UpgradeRig();
        rig.Standard(acceptStart: false);
        rig.Nas.OnFunc(UpgradeRig.Upgrade, "start", _ => FakeNas.Json(UpgradeRig.Error(400)));
        var plan = await rig.OnlinePlanAsync();
        await rig.StartAndSettleAsync(plan);

        Assert.False(rig.Tracking.CheckAfterSignIn()); // a refused start is final: nothing to check
        Assert.False(rig.Tracking.CheckAgain());
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 1000; i++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        throw new TimeoutException("Condition not reached.");
    }
}

/// <summary>Following the NAS's online download is bounded; the start of the download is sent once.</summary>
public sealed class OnlineUpgradeDownloadTests
{
    private static (UpgradeRig Rig, DsmUpgradeDownloadPolicy Policy) Setup()
    {
        var rig = new UpgradeRig();
        rig.Service.Time = rig.Clock;
        rig.Nas.On(UpgradeRig.Download, "start", """{"success":true}""");
        return (rig, DsmUpgradeDownloadPolicy.Default with { PollInterval = TimeSpan.Zero });
    }

    [Fact]
    public async Task Following_stops_when_the_percentage_does_not_change()
    {
        var (rig, policy) = Setup();
        using var _ = rig;
        rig.Step = TimeSpan.FromMinutes(1);
        rig.Every(UpgradeRig.Download, "status", _ => FakeNas.Json("""{"success":true,"data":{"progress":10}}"""));

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.Service.DownloadOnlineUpdateAsync(null, policy));

        Assert.Equal(DsmUpgradeIssue.DownloadStalled, ex.Issue);
        Assert.InRange(rig.Count(UpgradeRig.Download, "status"), 15, 17);
        Assert.Equal(1, rig.Count(UpgradeRig.Download, "start"));
    }

    [Fact]
    public async Task Following_stops_at_its_deadline_even_while_the_percentage_moves()
    {
        var (rig, policy) = Setup();
        using var _ = rig;
        rig.Step = TimeSpan.FromMinutes(5);
        var percent = 0;
        rig.Every(UpgradeRig.Download, "status", _ => FakeNas.Json("{\"success\":true,\"data\":{\"progress\":" + (++percent) + "}}"));

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.Service.DownloadOnlineUpdateAsync(null, policy));

        Assert.Equal(DsmUpgradeIssue.DownloadDeadline, ex.Issue);
        Assert.InRange(percent, 36, 37);
    }

    [Fact]
    public async Task A_failed_status_ends_the_following()
    {
        var (rig, policy) = Setup();
        using var _ = rig;
        rig.Every(UpgradeRig.Download, "status", _ => FakeNas.Json("""{"success":true,"data":{"progress":20,"status":"failed"}}"""));

        var ex = await Assert.ThrowsAsync<DsmUpgradeException>(() => rig.Service.DownloadOnlineUpdateAsync(null, policy));

        Assert.Equal(DsmUpgradeIssue.DownloadFailed, ex.Issue);
    }

    [Fact]
    public async Task Short_network_failures_are_tolerated_and_repeated_ones_end_the_following()
    {
        var (rig, policy) = Setup();
        using var _ = rig;
        var reads = 0;
        rig.Every(UpgradeRig.Download, "status", _ => ++reads switch
        {
            1 or 2 => throw new HttpRequestException("reset"),
            3 => FakeNas.Json("""{"success":true,"data":{"progress":50}}"""),
            _ => throw new HttpRequestException("reset"),
        });

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.DownloadOnlineUpdateAsync(null, policy));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.Equal(3 + policy.TolerableStatusFailures + 1, reads);
    }
}

/// <summary>
/// The Polish and English texts never equate "back online" with success, every state, issue and refusal has its own text, and the
/// panel offers the installation only for an understood pre-check and keeps following after it is closed and reopened. The panel is created
/// on an STA thread without being shown.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class UpgradeTextAndPanelTests
{
    private static readonly NasUpgradeIdentity Nas = new(UpgradeRig.Model, UpgradeRig.Serial, UpgradeRig.Before);

    private static (string Pl, string En) Both(Func<string> text)
    {
        try
        {
            Strings.SetLanguage("pl");
            var pl = text();
            Strings.SetLanguage("en");
            return (pl, text());
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    private static async Task<(UpgradeRig Rig, DsmUpgradePlan Plan)> PlanAsync()
    {
        var rig = new UpgradeRig();
        rig.Standard();
        return (rig, await rig.OnlinePlanAsync());
    }

    private static IEnumerable<DsmUpgradeSnapshot> EveryState(DsmUpgradePlan plan)
    {
        foreach (var state in Enum.GetValues<DsmUpgradeState>())
        {
            foreach (var reason in Enum.GetValues<DsmUpgradeReason>())
            {
                yield return new DsmUpgradeSnapshot
                {
                    State = state,
                    Reason = reason,
                    Before = plan.Before,
                    Source = plan.Source,
                    ExpectedVersion = plan.ExpectedVersion,
                    Found = Nas with { Version = UpgradeRig.Expected },
                    StartedAt = DateTimeOffset.UnixEpoch,
                    StartConfirmed = true,
                };
            }
        }
    }

    [Fact]
    public async Task Every_tracking_state_has_a_text_in_both_languages_and_only_verified_says_confirmed()
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;
        foreach (var snapshot in EveryState(plan))
        {
            var (pl, en) = Both(() => Strings.UpgState(snapshot));
            Assert.False(string.IsNullOrWhiteSpace(pl));
            Assert.NotEqual(pl, en);
            if (snapshot.State == DsmUpgradeState.Verified)
            {
                Assert.StartsWith("Aktualizacja potwierdzona", pl);
                Assert.StartsWith("Update confirmed", en);
                continue;
            }

            Assert.DoesNotContain("Aktualizacja potwierdzona", pl);
            Assert.DoesNotContain("Update confirmed", en);
            Assert.DoesNotContain("powiodła się", pl.Replace("nie powiodła się", string.Empty, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Back_online_and_unverified_texts_say_that_the_update_is_not_confirmed()
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;
        var states = EveryState(plan).ToList();
        var reachable = states.First(s => s.State == DsmUpgradeState.Reachable);
        var (pl, en) = Both(() => Strings.UpgState(reachable));

        Assert.Contains("To nie potwierdza, że aktualizacja się udała", pl);
        Assert.Contains("This does not confirm that the update succeeded", en);
        foreach (var reason in new[] { DsmUpgradeReason.SessionEnded, DsmUpgradeReason.ExpectedVersionUnknown, DsmUpgradeReason.VersionNotConfirmed, DsmUpgradeReason.RestartNotObserved, DsmUpgradeReason.PermissionDenied })
        {
            var (vpl, ven) = Both(() => Strings.UpgState(states.First(s => s.State == DsmUpgradeState.VerificationRequired && s.Reason == reason)));
            Assert.Matches("nie (jest )?potwierdz|nie da się potwierdzić", vpl);
            Assert.Matches("not confirm|cannot be confirmed", ven);
        }

        var disconnected = Both(() => Strings.UpgState(states.First(s => s.State == DsmUpgradeState.Disconnected && s.Reason == DsmUpgradeReason.RestartExpected)));
        Assert.Contains("nie odpowiada", disconnected.Pl);
        Assert.DoesNotContain("potwierdz", disconnected.Pl);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_certificate_has_its_own_text_with_its_reasons_and_fingerprint_in_both_languages(bool canBeApproved)
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;
        var rejection = new DsmAccess.Core.Security.CertificateRejection("nas.local", 5001, DsmAccess.Core.Security.CertificateProblems.UntrustedIssuer,
            new DsmAccess.Core.Security.CertificateDetails("12:34:56:78", "CN=nas", "CN=Synology", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1)),
            canBeApproved);
        var snapshot = EveryState(plan).First(s => s.State == DsmUpgradeState.VerificationRequired && s.Reason == DsmUpgradeReason.CertificateChanged) with
        {
            Error = new DsmException(DsmErrorKind.UntrustedCertificate, "refused") { Certificate = rejection, Fingerprint = rejection.Fingerprint },
        };

        var (pl, en) = Both(() => Strings.UpgState(snapshot));

        Assert.StartsWith("NAS przedstawił certyfikat, który nie został zaakceptowany", pl);
        Assert.StartsWith("The NAS presented a certificate that was not accepted", en);
        Assert.Contains("Nie oznacza to, że NAS nie odpowiada", pl);
        Assert.Contains("This does not mean that the NAS does not answer", en);
        Assert.Contains("Odcisk SHA-256 przedstawionego certyfikatu: 12:34:56:78.", pl);
        Assert.Contains("SHA-256 fingerprint of the presented certificate: 12:34:56:78.", en);
        Assert.Contains("Wystawca nie jest zaufany", pl); // the reasons of that handshake
        Assert.Contains("Aktualizacja nie jest potwierdzona", pl);
        Assert.Contains("The update is not confirmed", en);
        if (canBeApproved)
        {
            Assert.EndsWith("program wtedy sam sprawdzi wersję DSM i poda wynik.", pl);
            Assert.EndsWith("it then checks the DSM version itself and reports the result.", en);
        }
        else
        {
            Assert.Contains("nie można zaakceptować jako wyjątku", pl);
            Assert.Contains("cannot be accepted as an exception", en);
        }

        Assert.DoesNotContain("NAS nie odpowiedział", pl);
        Assert.NotEqual(Both(() => Strings.UpgState(snapshot with { Reason = DsmUpgradeReason.SessionEnded })).Pl, pl);
    }

    [Fact]
    public async Task A_lost_start_answer_is_named_in_later_states()
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;
        var lost = EveryState(plan).First(s => s.State == DsmUpgradeState.OutcomeUnknown && s.Reason == DsmUpgradeReason.NoRestartObserved) with
        {
            StartConfirmed = false,
            StartAnswerLost = true,
        };

        var (pl, en) = Both(() => Strings.UpgState(lost));

        Assert.EndsWith(Both(() => Strings.UpgStartAnswerLost).Pl, pl);
        Assert.Contains("was not sent again", en);
    }

    [Fact]
    public void Every_issue_problem_and_refusal_has_its_own_text_in_both_languages()
    {
        var issues = Enum.GetValues<DsmUpgradeIssue>().Select(i => Both(() => Strings.UpgIssue(new DsmUpgradeException(i, "x")))).ToList();
        Assert.Equal(issues.Count, issues.Select(t => t.Pl).Distinct().Count());
        Assert.All(issues, t => Assert.NotEqual(t.Pl, t.En));

        var problems = Enum.GetValues<PreCheckProblem>().Where(p => p != PreCheckProblem.None).Select(p => Both(() => Strings.UpgPreCheckProblem(p, "f"))).ToList();
        Assert.Equal(problems.Count, problems.Select(t => t.En).Distinct().Count());

        var refusals = Enum.GetValues<DsmUpgradeStartRefusal>().Where(r => r is not (DsmUpgradeStartRefusal.None or DsmUpgradeStartRefusal.PreviousUncertain))
            .Select(r => Both(() => Strings.UpgStartRefusal(r))).ToList();
        Assert.All(refusals, t => Assert.NotEqual(t.Pl, t.En));

        var refused = Both(() => FileStationForm.ErrorText(new DsmUpgradeException(DsmUpgradeIssue.PreCheckNotUnderstood, "x") { PreCheck = new UpgradePreCheck(false, []) { Problem = PreCheckProblem.UnknownField, ProblemField = "blockers" } }));
        Assert.Contains("„blockers”", refused.Pl);

        // Both texts that send the user to DSM name the same place in its Control Panel.
        var staged = Both(() => Strings.UpdOnlineStagedNote);
        foreach (var text in new[] { refused, staged })
        {
            Assert.Contains("Zainstaluj ją w Panelu sterowania DSM, w ustawieniach aktualizacji", text.Pl);
            Assert.Contains("Install it from the update settings in the DSM Control Panel", text.En);
        }
    }

    [Fact]
    public async Task The_confirmation_names_the_nas_the_source_the_packages_and_that_reachability_is_not_success()
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;

        var (pl, en) = Both(() => Strings.UpgConsequences(plan));

        Assert.Contains(UpgradeRig.Serial, pl);
        Assert.Contains(UpgradeRig.Before, pl);
        Assert.Contains(UpgradeRig.Expected, pl);
        Assert.Contains("jeden raz i nie powtórzy", pl);
        Assert.Contains("nie oznacza powodzenia", pl);
        Assert.Contains("does not mean success", en);
        Assert.Contains("cannot be cancelled from this program", en);
    }

    private static AppSession Session(UpgradeRig rig) => new(new CredentialStore(new InMemorySecretStore()), rig.Transport, new DsmAuthenticationService(rig.Transport),
        NasConnectionTarget.Direct(rig.Transport.Endpoint), "tester", false);

    [Fact]
    public async Task The_install_button_exists_only_for_an_understood_pre_check_and_once()
    {
        var (rig, plan) = await PlanAsync();
        using var _ = rig;
        var session = Session(rig);
        var refusal = new DsmUpgradeException(DsmUpgradeIssue.PreCheckNotUnderstood, "x") { PreCheck = new UpgradePreCheck(false, []) { Problem = PreCheckProblem.UnknownField } };

        var (refused, offered, used) = Sta.Run(() =>
        {
            using var panel = new UpdatePanel(session);
            panel.ApplyCheck(null, refusal);
            var a = panel.InstallEnabled;
            panel.ApplyCheck(plan, null);
            var b = panel.InstallEnabled;
            plan.TryBeginStart();
            panel.ApplyCheck(plan, null);
            return (a, b, panel.InstallEnabled);
        });

        Assert.False(refused);
        Assert.True(offered);
        Assert.False(used);
    }

    [Fact]
    public async Task Closing_and_reopening_the_panel_keeps_following_the_update()
    {
        // A unique NAS: the session's tracking uses the process-wide follow-ups.
        var endpoint = new DsmEndpoint(true, "nas-" + Guid.NewGuid().ToString("N") + ".invalid", 5001);
        using var rig = new UpgradeRig(endpoint: endpoint);
        rig.Standard();
        var installing = new TaskCompletionSource();
        rig.Nas.OnAsync(UpgradeRig.Upgrade, "progress", async (_, token) =>
        {
            installing.TrySetResult();
            await Task.Delay(Timeout.Infinite, token);
            throw new InvalidOperationException("not reached");
        });
        var session = Session(rig);
        rig.Nas.On(UpgradeRig.Download, "start", """{"success":true}""");
        rig.Nas.On(UpgradeRig.Download, "status", """{"success":true,"data":{"progress":100,"status":"downloaded"}}""");
        var plan = await session.UpgradeTracking.Service.DownloadOnlineAndPrepareAsync(new OnlineUpdate(true, UpgradeRig.Expected, null), null,
            DsmUpgradeDownloadPolicy.Default with { PollInterval = TimeSpan.Zero });
        var tracker = Sta.Run(() =>
        {
            using var panel = new UpdatePanel(session);
            Assert.Equal(DsmUpgradeStartRefusal.None, session.UpgradeTracking.Start(plan.Approve()).Refusal);
            return session.UpgradeTracking.Current!;
        }); // the panel is disposed here, as when the Administration window closes
        await installing.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await WaitForStateAsync(tracker, DsmUpgradeState.Installing);

        Assert.True(tracker.IsRunning);
        try
        {
            Strings.SetLanguage("pl");
            var (status, information, stop, install, upload) = Sta.Run(() =>
            {
                using var reopened = new UpdatePanel(session);
                return (reopened.ShownStatus, reopened.ShownInformation, reopened.StopEnabled, reopened.InstallEnabled, reopened.UploadEnabled);
            });

            Assert.Equal(Strings.UpgState(tracker.Snapshot), status);
            Assert.Contains(Strings.UpgState(tracker.Snapshot), information);
            Assert.True(stop);
            Assert.False(install);
            Assert.False(upload);
        }
        finally
        {
            Strings.SetLanguage(null);
            session.UpgradeTracking.Dispose();
            await tracker.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(30));
        }

        Assert.Equal(DsmUpgradeReason.SessionEnded, tracker.Snapshot.Reason);
        Assert.Equal(1, rig.Count(UpgradeRig.Upgrade, "start"));
    }

    private static async Task WaitForStateAsync(DsmUpgradeTracker tracker, DsmUpgradeState state)
    {
        for (var i = 0; i < 1000 && tracker.Snapshot.State != state; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(state, tracker.Snapshot.State);
    }
}

/// <summary>
/// The plain probe outside /webapi (/webman/pingpong.cgi) tells a refused certificate apart from "no answer". In-memory
/// handlers only: nothing is sent anywhere.
/// </summary>
public sealed class PlainAnswerTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static DsmAccess.Core.Security.CertificateRejection Rejection(bool canBeApproved = true) =>
        new("nas.local", 5001, DsmAccess.Core.Security.CertificateProblems.UntrustedIssuer,
            new DsmAccess.Core.Security.CertificateDetails("12:34:56:78", "CN=nas", "CN=Synology", DateTimeOffset.UtcNow, DateTimeOffset.UtcNow.AddYears(1)),
            canBeApproved);

    private static HttpRequestException Handshake(DsmAccess.Core.Security.CertificateRejection rejection) =>
        new("The SSL connection could not be established, see inner exception.", new DsmAccess.Core.Security.CertificateRejectedException(rejection));

    [Fact]
    public async Task A_2xx_answer_is_answered_with_its_body()
    {
        using var transport = new DsmTransport(Endpoint, new DelegateHandler((_, _) => Task.FromResult(FakeNas.Json("{\"boot_done\":true}"))));

        var answer = await transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromSeconds(5));

        Assert.Equal(PlainAnswerKind.Answered, answer.Kind);
        Assert.Equal("{\"boot_done\":true}", answer.Body);
        Assert.Null(answer.Error);
    }

    [Theory]
    [InlineData("refused")]
    [InlineData("503")]
    [InlineData("redirect")]
    [InlineData("timeout")]
    public async Task Any_other_failure_is_no_answer(string failure)
    {
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, token) =>
        {
            switch (failure)
            {
                case "refused":
                    throw new HttpRequestException("Connection refused");
                case "503":
                    return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                case "redirect":
                    var moved = new HttpResponseMessage(HttpStatusCode.Found);
                    moved.Headers.Location = new Uri("https://elsewhere.invalid/");
                    return moved;
                default:
                    await Task.Delay(Timeout.Infinite, token);
                    return new HttpResponseMessage(HttpStatusCode.OK);
            }
        }));

        var answer = await transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromMilliseconds(200));

        Assert.Same(PlainAnswer.NoAnswer, answer);
        Assert.Null(answer.Certificate);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_refused_certificate_is_its_own_result_with_the_verdict_of_that_handshake(bool canBeApproved)
    {
        var rejection = Rejection(canBeApproved);
        using var transport = new DsmTransport(Endpoint, new DelegateHandler((_, _) => throw Handshake(rejection)));

        var answer = await transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromSeconds(5));

        Assert.Equal(PlainAnswerKind.CertificateRejected, answer.Kind);
        Assert.Null(answer.Body);
        Assert.Equal(DsmErrorKind.UntrustedCertificate, answer.Error!.Kind);
        Assert.Same(rejection, answer.Certificate);
    }

    [Fact]
    public async Task A_certificate_the_user_trusts_when_asked_lets_the_probe_answer_and_a_rejected_one_does_not()
    {
        foreach (var trust in new[] { true, false })
        {
            var asked = 0;
            var policy = new DsmAccess.Core.Security.ServerTrustPolicy(Endpoint, null, _ => true, (_, _) =>
            {
                asked++;
                return Task.FromResult(trust);
            });
            var calls = 0;
            using var transport = new DsmTransport(Endpoint, new DelegateHandler((_, _) =>
                calls++ == 0 ? throw Handshake(Rejection()) : Task.FromResult(FakeNas.Json("{\"boot_done\":false}"))), policy);

            var answer = await transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromSeconds(5));

            Assert.Equal(1, asked);
            Assert.Equal(trust ? PlainAnswerKind.Answered : PlainAnswerKind.CertificateRejected, answer.Kind);
        }
    }

    [Fact]
    public async Task The_callers_cancellation_is_thrown_not_reported_as_no_answer()
    {
        using var cts = new CancellationTokenSource();
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, token) =>
        {
            await cts.CancelAsync();
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromSeconds(5), cts.Token));
        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
    }

    [Theory]
    [InlineData("{\"boot_done\":true}", BootProbeOutcome.Booted)]
    [InlineData("{\"boot_done\":false}", BootProbeOutcome.NotBooted)]
    [InlineData("not json", BootProbeOutcome.NotBooted)]
    [InlineData(null, BootProbeOutcome.CertificateRejected)]
    public async Task The_boot_probe_keeps_a_refused_certificate_apart(string? body, BootProbeOutcome expected)
    {
        using var transport = new DsmTransport(Endpoint, new DelegateHandler((_, _) =>
            body is null ? throw Handshake(Rejection()) : Task.FromResult(FakeNas.Json(body))));
        var service = new AdministrationService(transport);

        var probe = await service.ProbeBootAsync();

        Assert.Equal(expected, probe.Outcome);
        Assert.Equal(expected == BootProbeOutcome.CertificateRejected, probe.Error is { Kind: DsmErrorKind.UntrustedCertificate });
    }
}
