using System.Text;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Contracts of Container Manager and its terminal.</summary>
public class ContainerManagerTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, ContainerService Service, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 1, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, new ContainerService(transport) { PollInterval = TimeSpan.Zero }, transport);
    }

    private static HttpResponseMessage Text(string body) => new(System.Net.HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "text/plain") };

    // ------------------------------------------------------------ containers

    [Fact]
    public async Task Containers_are_listed_with_resource_figures_and_sorted_naturally()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Container", "SYNO.Docker.Container.Resource");
        using var _ = transport;
        nas.On("SYNO.Docker.Container", "list", """
            {"success":true,"data":{"containers":[
              {"name":"web10","image":"nginx","status":"running","cpu":"1.5 %","memory":"100"},
              {"name":"web2","id":"abc","status":"exited","State":{"StartedAt":"2025-01-01T00:00:00Z"},"enable_auto_restart":"true"}]}}
            """);
        nas.On("SYNO.Docker.Container.Resource", "get", """{"success":true,"data":{"resources":[{"name":"web10","cpu":2.5,"memory":67108864}]}}""");

        await transport.DiscoverAllAsync();
        var containers = await service.ListContainersAsync();

        Assert.Equal(["web2", "web10"], containers.Select(c => c.Name).ToArray());
        var web10 = containers[1];
        Assert.True(web10.IsRunning);
        Assert.Equal(2.5, web10.CpuPercent);
        Assert.Equal(67108864, web10.MemoryBytes);
        Assert.Equal("web10", web10.Id);
        Assert.Equal("abc", containers[0].Id);
        Assert.True(containers[0].AutoRestart);
        Assert.False(containers[0].IsRunning);
        var request = nas.For("SYNO.Docker.Container", "list").Single();
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("\"all\"", request.Params["type"]);
        Assert.Equal("-1", request.Params["limit"]);
    }

    [Fact]
    public async Task Lifecycle_force_stop_and_delete_send_the_documented_parameters()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Container");
        using var _ = transport;
        foreach (var method in new[] { "start", "signal", "delete" })
        {
            nas.On("SYNO.Docker.Container", method, """{"success":true}""");
        }

        await service.ControlAsync("web", ContainerAction.Start);
        await service.ForceStopAsync("web");
        await service.DeleteAsync("web", preserveProfile: false);
        await service.DeleteAsync("web", preserveProfile: true);

        Assert.Equal("\"web\"", nas.For("SYNO.Docker.Container", "start").Single().Params["name"]);
        Assert.Equal("9", nas.For("SYNO.Docker.Container", "signal").Single().Params["signal"]);
        var deletes = nas.For("SYNO.Docker.Container", "delete").ToList();
        Assert.Equal("false", deletes[0].Params["preserve_profile"]);
        Assert.Equal("true", deletes[1].Params["preserve_profile"]);
        Assert.All(deletes, d => Assert.Equal("false", d.Params["force"]));
    }

    [Fact]
    public async Task Statistics_compute_cpu_from_two_samples_and_are_null_without_a_previous_one()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Container");
        using var _ = transport;
        nas.On("SYNO.Docker.Container", "stats", """
            {"success":true,"data":{
              "abc":{"cpu_stats":{"cpu_usage":{"total_usage":2000},"system_cpu_usage":20000,"online_cpus":2},"precpu_stats":{"cpu_usage":{"total_usage":1000},"system_cpu_usage":10000},
                     "memory_stats":{"usage":50,"limit":200},"networks":{"eth0":{"rx_bytes":5,"tx_bytes":7},"eth1":{"rx_bytes":1,"tx_bytes":2}}},
              "fresh":{"cpu_stats":{"cpu_usage":{"total_usage":2000},"system_cpu_usage":20000}}}}
            """);

        var stats = await service.GetStatsAsync("abc");
        var fresh = await service.GetStatsAsync("fresh");
        var missing = await service.GetStatsAsync("nope");

        Assert.Equal(20, stats!.CpuPercent!.Value, 6);
        Assert.Equal(25, stats.MemoryPercent!.Value, 6);
        Assert.Equal(6, stats.ReceivedBytes);
        Assert.Equal(9, stats.SentBytes);
        Assert.Null(fresh!.CpuPercent);
        Assert.Null(missing);
    }

    [Fact]
    public async Task Container_log_accepts_bare_strings_and_objects_and_is_skipped_without_the_api()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Container.Log");
        using var _ = transport;
        nas.On("SYNO.Docker.Container.Log", "get", """
            {"success":true,"data":{"logs":["plain line",{"docid":"d1","created":"2025-06-15T10:38:55Z","stream":"stderr","text":"boom"}]}}
            """);

        await transport.DiscoverAllAsync();
        var log = await service.GetContainerLogAsync("web");

        Assert.Equal("plain line", log[0].Message);
        Assert.Null(log[0].Stream);
        Assert.Equal(("d1", "stderr", "boom"), (log[1].Id, log[1].Stream, log[1].Message));
        var request = nas.For("SYNO.Docker.Container.Log", "get").Single();
        Assert.Equal("300", request.Params["limit"]);
        Assert.Equal("\"DESC\"", request.Params["sort_dir"]);

        var (emptyNas, emptyService, emptyTransport) = Setup("SYNO.Docker.Container");
        using var __ = emptyTransport;
        emptyNas.On("SYNO.Docker.Container", "list", """{"success":true,"data":{}}""");
        await emptyService.ListContainersAsync();
        Assert.Empty(await emptyService.GetContainerLogAsync("web"));
        Assert.Empty(emptyNas.For("SYNO.Docker.Container.Log", "get"));
    }

    // ------------------------------------------------------------ projects

    [Fact]
    public async Task Projects_are_an_object_keyed_by_id_and_actions_return_plain_text_with_an_exit_code()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Project");
        using var _ = transport;
        nas.On("SYNO.Docker.Project", "list", """
            {"success":true,"data":{"p1":{"id":"p1","name":"radio","path":"/volume1/docker/radio","status":"RUNNING","containerIds":["a","b"],"updated_at":"2025-04-08T20:41:48.391487Z"},
                                   "p2":{"id":"p2","name":"alpha","status":"weird"}}}
            """);
        nas.OnFunc("SYNO.Docker.Project", "build_stream", _ => Text("Pulling db\r\n\r\n  Creating radio_1  \nExit Code: 0\n"));
        nas.OnFunc("SYNO.Docker.Project", "start_stream", _ => Text("Error: pull access denied\n"));
        nas.OnFunc("SYNO.Docker.Project", "stop_stream", _ => FakeNas.Json("""{"error":{"code":2104},"success":false}"""));

        var projects = await service.ListProjectsAsync();
        var ok = await service.RunProjectActionAsync("p1", ProjectAction.Build);
        var noExit = await service.RunProjectActionAsync("p1", ProjectAction.Start);
        var envelopeError = await Assert.ThrowsAsync<DsmException>(() => service.RunProjectActionAsync("p1", ProjectAction.Stop));

        Assert.Equal(["alpha", "radio"], projects.Select(p => p.Name).ToArray());
        var radio = projects.Single(p => p.Id == "p1");
        Assert.True(radio.IsRunning);
        Assert.Equal(2, radio.ContainerCount);
        Assert.NotNull(radio.UpdatedAtLocal);
        Assert.Equal(ProjectStatus.Unknown, projects.Single(p => p.Id == "p2").Status);
        Assert.True(ok.Succeeded);
        Assert.Equal(["Pulling db", "Creating radio_1"], ok.Lines.ToArray());
        Assert.False(noExit.Succeeded);
        Assert.Null(noExit.ExitCode);
        Assert.Equal(2104, envelopeError.Code);
        Assert.Equal("\"p1\"", nas.For("SYNO.Docker.Project", "build_stream").Single().Params["id"]);
    }

    [Theory]
    [InlineData("web", true)]
    [InlineData("dsmaccess-test", true)]
    [InlineData("app_2", true)]
    [InlineData("2048", true)]
    [InlineData("", false)]
    [InlineData("Web", false)]
    [InlineData("-web", false)]
    [InlineData("web.app", false)]
    [InlineData("projet-éclair", false)]
    public void Project_names_follow_the_compose_rule(string name, bool valid) => Assert.Equal(valid, DockerProject.IsValidName(name));

    // ------------------------------------------------------------ images and registries

    [Fact]
    public async Task Image_pull_starts_a_task_polls_until_finished_and_reports_bytes()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Image");
        using var _ = transport;
        nas.On("SYNO.Docker.Image", "pull_start", """{"success":true,"data":{"task_id":"@t/1"}}""");
        nas.On("SYNO.Docker.Image", "pull_status", """{"success":true,"data":{"finished":false,"downloaded":2048}}""", """{"success":true,"data":{"finished":true}}""");
        var bytes = new List<long>();

        await service.PullImageAsync("nginx", string.Empty, new Progress0<long>(bytes.Add));

        Assert.Equal("\"latest\"", nas.For("SYNO.Docker.Image", "pull_start").Single().Params["tag"]);
        Assert.Equal("\"@t/1\"", nas.For("SYNO.Docker.Image", "pull_status").First().Params["task_id"]);
        Assert.Equal(2, nas.For("SYNO.Docker.Image", "pull_status").Count());
        Assert.Equal([2048L], bytes.ToArray());
    }

    [Fact]
    public async Task Image_list_sends_the_mandatory_paging_and_delete_sends_every_tag()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Image");
        using var _ = transport;
        nas.On("SYNO.Docker.Image", "list", """{"success":true,"data":{"images":[{"repository":"nginx","tags":["latest","1.25"],"size":100,"upgradable":"true","created":1700000000}]}}""");
        nas.On("SYNO.Docker.Image", "delete", """{"success":true}""");

        var images = await service.ListImagesAsync();
        await service.DeleteImageAsync(images[0]);

        var list = nas.For("SYNO.Docker.Image", "list").Single();
        Assert.Equal("false", list.Params["show_dsm"]);
        Assert.Equal("-1", list.Params["limit"]);
        Assert.Equal("nginx:latest", images[0].DisplayName);
        Assert.True(images[0].IsUpgradable);
        Assert.Equal("""[{"repository":"nginx","tags":["latest","1.25"]}]""", nas.For("SYNO.Docker.Image", "delete").Single().Params["images"]);
    }

    [Fact]
    public async Task Registry_save_keeps_the_stored_password_when_empty_and_always_names_the_old_registry()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Registry");
        using var _ = transport;
        nas.On("SYNO.Docker.Registry", "create", """{"success":true}""");
        nas.On("SYNO.Docker.Registry", "set", """{"success":true}""");

        await service.CreateRegistryAsync("Mine", "https://r.example", true, string.Empty, string.Empty);
        await service.SaveRegistryAsync("Mine", "Renamed", "https://r.example", false, " bob ", "secret");

        var create = nas.For("SYNO.Docker.Registry", "create").Single();
        Assert.DoesNotContain("password", create.Params.Keys);
        Assert.DoesNotContain("username", create.Params.Keys);
        Assert.Equal("true", create.Params["enable_trust_SSC"]);
        var set = nas.For("SYNO.Docker.Registry", "set").Single();
        Assert.Equal("\"Mine\"", set.Params["oldname"]);
        Assert.Equal("\"bob\"", set.Params["username"]);
        Assert.Equal("\"secret\"", set.Params["password"]);
    }

    [Fact]
    public async Task Docker_hub_is_recognised_by_name()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Registry");
        using var _ = transport;
        nas.On("SYNO.Docker.Registry", "get", """{"success":true,"data":{"using":"Docker Hub","registries":[{"name":"docker hub","url":"https://x","syno":false},{"name":"Mine","url":"https://y","username":"u"}]}}""");

        var data = await service.GetRegistriesAsync();

        Assert.Equal("Docker Hub", data.Using);
        Assert.True(data.Registries.Single(r => r.Name == "docker hub").IsDockerHub);
        Assert.False(data.Registries.Single(r => r.Name == "Mine").IsDockerHub);
    }

    // ------------------------------------------------------------ networks and log

    [Fact]
    public async Task Network_removal_reports_a_refusal_hidden_inside_a_success_answer()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Network");
        using var _ = transport;
        nas.On("SYNO.Docker.Network", "remove", """{"success":true,"data":{"failed":[{"network":"app","statusCode":404,"errMsg":"{\"message\":\"network app not found\"}"}]}}""", """{"success":true,"data":{"failed":[]}}""");

        var failure = await service.RemoveNetworkAsync("app");
        var success = await service.RemoveNetworkAsync("app");

        Assert.Equal("network app not found", failure!.Message);
        Assert.Equal(404, failure.StatusCode);
        Assert.Null(success);
        Assert.Equal("""[{"name":"app"}]""", nas.For("SYNO.Docker.Network", "remove").First().Params["networks"]);
    }

    [Fact]
    public async Task Network_creation_omits_the_address_fields_in_automatic_mode()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Network");
        using var _ = transport;
        nas.On("SYNO.Docker.Network", "create", """{"success":true}""");

        await service.CreateNetworkAsync("auto", false, false, null, null, null);
        await service.CreateNetworkAsync("manual", true, true, "172.31.0.0/16", "172.31.0.0/17", "172.31.0.1");

        var calls = nas.For("SYNO.Docker.Network", "create").ToList();
        Assert.DoesNotContain("subnet", calls[0].Params.Keys);
        Assert.DoesNotContain("driver", calls[0].Params.Keys);
        Assert.Equal("\"172.31.0.1\"", calls[1].Params["gateway"]);
        Assert.Equal("true", calls[1].Params["enable_ipv6"]);
        Assert.Equal("true", calls[1].Params["disable_masquerade"]);
    }

    [Fact]
    public async Task Network_list_reads_the_singular_network_key_and_flags_built_in_networks()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Network");
        using var _ = transport;
        nas.On("SYNO.Docker.Network", "list", """{"success":true,"data":{"network":[{"name":"bridge","driver":"bridge","subnet":"172.17.0.0/16","containers":["web"]},{"name":"app","iprange":"","enable_ipv6":true}]}}""");

        var networks = await service.ListNetworksAsync();

        Assert.True(networks.Single(n => n.Name == "bridge").IsBuiltIn);
        Assert.False(networks.Single(n => n.Name == "app").IsBuiltIn);
        Assert.Null(networks.Single(n => n.Name == "app").IpRange);
        Assert.Equal(["web"], networks.Single(n => n.Name == "bridge").Containers.ToArray());
    }

    [Fact]
    public async Task Docker_log_uses_full_level_words_and_the_mandatory_load_action()
    {
        var (nas, service, transport) = Setup("SYNO.Docker.Log");
        using var _ = transport;
        nas.On("SYNO.Docker.Log", "list", """{"success":true,"data":{"logs":[{"event":"Container started","level":"info","time":"2026/07/31 20:13:45","user":""}],"total":5}}""");
        nas.On("SYNO.Docker.Log", "clear", """{"success":true}""");

        var page = await service.ListLogAsync(DockerLogLevel.Warning, "web");
        await service.ClearLogAsync();

        var request = nas.For("SYNO.Docker.Log", "list").Single();
        Assert.Equal("\"load\"", request.Params["action"]);
        Assert.Equal("\"warning\"", request.Params["loglevel"]);
        Assert.Equal("\"web\"", request.Params["filter_content"]);
        Assert.Equal("1000", request.Params["limit"]);
        Assert.Equal(5, page.Total);
        Assert.Null(page.Entries[0].User);
        Assert.Single(nas.For("SYNO.Docker.Log", "clear"));
    }

    // ------------------------------------------------------------ stream result

    [Fact]
    public void Stream_result_needs_an_exit_code_zero_to_succeed()
    {
        Assert.True(DockerStreamResult.Parse("a\nExit Code: 0").Succeeded);
        Assert.False(DockerStreamResult.Parse("a\nExit Code: 1").Succeeded);
        Assert.Equal(1, DockerStreamResult.Parse("a\r\nExit Code: 1").ExitCode);
        var none = DockerStreamResult.Parse("\n  \nonly output\n");
        Assert.False(none.Succeeded);
        Assert.Equal(["only output"], none.Lines.ToArray());
    }

    // ------------------------------------------------------------ terminal protocol

    [Fact]
    public void Terminal_frames_are_json_arrays_and_parse_back_to_events()
    {
        Assert.Equal("""["enter","web","monitor"]""", TerminalProtocol.Frame("enter", "web", "monitor"));
        Assert.Equal("""["attach","abc",false]""", TerminalProtocol.Frame("attach", "abc", false));
        Assert.Equal("""["resize",24,12]""", TerminalProtocol.Frame("resize", 24, 12));

        Assert.Equal(new TerminalEntered(true), TerminalProtocol.Parse("""["enter",true]"""));
        Assert.Equal(new TerminalAttached(1503), TerminalProtocol.Parse("""["attach",1503]"""));
        Assert.Equal(new TerminalAttached(TerminalCodes.Unknown), TerminalProtocol.Parse("""["attach"]"""));
        Assert.Equal(new TerminalOutput("bonjour\r\n"), TerminalProtocol.Parse("[\"data\",\"bonjour\\r\\n\"]"));
        Assert.Equal(new TerminalRenamed("abc", "sh"), TerminalProtocol.Parse("""["title","abc","sh"]"""));
        Assert.Equal(new TerminalClosed(1501), TerminalProtocol.Parse("""["close",1501]"""));
        var list = Assert.IsType<TerminalSessions>(TerminalProtocol.Parse("""["list",["web","web","abc123","sh"]]"""));
        Assert.Equal([new TerminalSessionInfo("web", "web"), new TerminalSessionInfo("abc123", "sh")], list.Sessions.ToArray());
        Assert.Null(TerminalProtocol.Parse("""["monitor"]"""));
        Assert.Null(TerminalProtocol.Parse("""{"not":"array"}"""));
        Assert.Null(TerminalProtocol.Parse("not json"));
        Assert.Null(TerminalProtocol.Parse("[1,2]"));
    }

    [Theory]
    [InlineData("192-0-2-10.MY-NAS.direct.quickconnect.to", "MY-NAS.direct.quickconnect.to")]
    [InlineData("MY-NAS.direct.quickconnect.to", null)]
    [InlineData("cloud.example.net", null)]
    [InlineData("192.0.2.10", null)]
    [InlineData("nas.local", null)]
    [InlineData("my-nas.quickconnect.to", null)]
    [InlineData("office.MY-NAS.direct.quickconnect.to", null)]
    public void QuickConnect_local_prefix_is_removed_only_from_direct_routes(string host, string? expected) =>
        Assert.Equal(expected, TerminalProtocol.QuickConnectHostWithoutLocalPrefix(host));

    // ------------------------------------------------------------ output buffer

    [Theory]
    [InlineData("\u001b[1;34mbin\u001b[m    \u001b[1;34metc\u001b[m\r\n/ # \u001b[6n", "bin    etc\n/ # ")]
    [InlineData("50 %\r100 %", "100 %")]
    [InlineData("lst\bs", "lss")]
    [InlineData("\u001b]0;root@host\aprompt", "prompt")]
    [InlineData("first\r\nsecond\r\n", "first\nsecond")]
    public void Output_buffer_strips_control_sequences(string input, string expected)
    {
        var buffer = new TerminalOutputBuffer();
        buffer.Append(input);
        Assert.Equal(expected, buffer.Text);
    }

    [Fact]
    public void Output_buffer_handles_split_sequences_line_limits_and_blocks()
    {
        var split = new TerminalOutputBuffer();
        split.Append("start\u001b[1");
        split.Append(";34mend");
        Assert.Equal("startend", split.Text);

        // The kept lines are the same as before; the history now also says that older lines were removed.
        var limited = new TerminalOutputBuffer(3) { TrimMarker = "[trimmed]" };
        limited.Append("a\nb\nc\nd\ne\n");
        Assert.Equal("[trimmed]\nc\nd\ne", limited.Text);
        Assert.Equal(["c", "d", "e"], limited.Lines.ToArray());

        var completed = new TerminalOutputBuffer();
        Assert.Equal(["done"], completed.Append("done\nin progress").ToArray());
        Assert.Equal("done\nin progress", completed.Text);

        var prompt = new TerminalOutputBuffer();
        prompt.Append("/ # ");
        prompt.AppendOwnLine("You: ls");
        Assert.Equal("/ # \nYou: ls", prompt.Text);

        var blocks = new TerminalOutputBuffer();
        blocks.StartNewBlock();
        Assert.Equal(string.Empty, blocks.Text);
        blocks.Append("done\n");
        blocks.StartNewBlock();
        blocks.StartNewBlock();
        Assert.Equal("done\n", blocks.Text);
    }

    // ------------------------------------------------------------ session

    // The session needs the create answer and an unambiguous new session before attaching; preparation ends on a marker unique
    // to the open; Close is the asynchronous, acknowledged cleanup. The lifecycle details are in TerminalLifecycleTests.
    private static ContainerTerminalSession NewSession(DsmTransport transport, List<ScriptedTerminalSocket> sockets, TerminalTexts texts) =>
        new(transport, "web", texts, new TerminalTimings { CorrelationSettle = TimeSpan.Zero, Opening = TimeSpan.FromMinutes(5), Preparation = TimeSpan.FromMinutes(5) },
            (role, _, emit) =>
            {
                var socket = new ScriptedTerminalSocket(role, emit);
                sockets.Add(socket);
                return socket;
            });

    [Fact]
    public async Task Session_creates_attaches_prepares_runs_commands_and_deletes_the_session_on_close()
    {
        var (_, _, transport) = Setup("SYNO.Docker.Container");
        using var __ = transport;
        var sockets = new List<ScriptedTerminalSocket>();
        await using var session = NewSession(transport, sockets, new TerminalTexts(line => "You: " + line, "Terminal:", "Control-C"));
        var snapshots = new List<TerminalSnapshot>();
        session.Changed += snapshots.Add;

        await session.OpenAsync();
        var monitor = sockets[0];
        Assert.Equal(TerminalRole.Monitor, monitor.Role);
        Assert.Equal(TerminalPhase.Opening, session.Snapshot.Phase);

        monitor.Emit(new TerminalSessions([new TerminalSessionInfo("web", "web")]));
        Assert.Contains("""["create","/bin/sh"]""", monitor.Sent);
        monitor.Emit(new TerminalCreated(true));
        monitor.Emit(new TerminalSessions([new TerminalSessionInfo("web", "web"), new TerminalSessionInfo("abc123", "sh")]));
        var terminal = Assert.Single(sockets, s => s.Role == TerminalRole.Terminal);

        terminal.Emit(new TerminalEntered(true));
        Assert.Contains("""["attach","abc123",false]""", terminal.Sent);
        terminal.Emit(new TerminalAttached(TerminalCodes.AttachSucceeded));
        Assert.Contains("""["resize",24,80]""", terminal.Sent);
        Assert.Contains(terminal.Sent, f => f.Contains("stty -echo") && f.Contains("dsmaccess"));
        Assert.Equal(TerminalPhase.Opening, session.Snapshot.Phase);

        terminal.Emit(new TerminalOutput("stty -echo; junk\r\n" + session.CurrentReadyMarker + "\r\n"));
        Assert.Equal(TerminalPhase.Running, session.Snapshot.Phase);
        Assert.True(session.Snapshot.CanSend);
        Assert.Equal(string.Empty, session.OutputText);
        Assert.Contains("""["resize",24,12]""", terminal.Sent);

        Assert.True(session.SendLine("ls"));
        Assert.Contains("[\"data\",\"ls\\r\"]", terminal.Sent);
        terminal.Emit(new TerminalOutput("\u001b[1mbin\u001b[m\r\n"));
        Assert.Equal("You: ls\nTerminal:\nbin", session.OutputText);

        session.ClearHistory();
        Assert.Equal(string.Empty, session.OutputText);

        var closing = session.CloseAsync();
        for (var i = 0; i < 500 && !monitor.Sent.Contains("""["delete","abc123"]"""); i++)
        {
            await Task.Delay(10);
        }

        Assert.Contains("""["delete","abc123"]""", monitor.Sent);
        monitor.Emit(new TerminalSessions([new TerminalSessionInfo("web", "web")])); // the NAS confirms by listing without it
        Assert.Equal(TerminalCleanupOutcome.Deleted, (await closing.WaitAsync(TimeSpan.FromSeconds(5))).Outcome);
        Assert.Equal(1, terminal.CloseCalls);
        Assert.Equal(1, monitor.CloseCalls);
        Assert.Equal(TerminalPhase.Ended, session.Snapshot.Phase);
        Assert.Equal(TerminalEnd.UserClosed, session.Snapshot.End);
        Assert.False(session.SendLine("ls"));
        Assert.NotEmpty(snapshots);
    }

    [Fact]
    public async Task Session_fails_when_the_terminal_service_refuses_or_another_client_holds_the_session()
    {
        var (_, _, transport) = Setup("SYNO.Docker.Container");
        using var __ = transport;
        var sockets = new List<ScriptedTerminalSocket>();
        await using var session = NewSession(transport, sockets, new TerminalTexts(l => l, "T", "C"));

        await session.OpenAsync();
        sockets[0].Emit(new TerminalEntered(false));
        Assert.Equal(TerminalPhase.Ended, session.Snapshot.Phase);
        Assert.Equal(TerminalError.EnterRefused, session.Snapshot.Error);
        await session.CloseAsync(); // the ended attempt cleans up before a reopen

        sockets.Clear();
        await session.OpenAsync();
        sockets[0].Emit(new TerminalSessions([new TerminalSessionInfo("web", "web")]));
        sockets[0].Emit(new TerminalCreated(true));
        sockets[0].Emit(new TerminalSessions([new TerminalSessionInfo("web", "web"), new TerminalSessionInfo("x1", "sh")]));
        sockets[1].Emit(new TerminalEntered(true));
        sockets[1].Emit(new TerminalAttached(TerminalCodes.AttachedElsewhere));
        Assert.Equal(TerminalError.AnotherClientHoldsSession, session.Snapshot.Error);
        Assert.False(session.Snapshot.CanSend);
        Assert.Equal(TerminalCleanupOutcome.HeldByAnotherClient, (await session.CloseAsync()).Outcome);
        Assert.DoesNotContain(sockets[0].Sent, f => f.Contains("\"delete\"", StringComparison.Ordinal)); // not ours to delete
    }

    private sealed class Progress0<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
