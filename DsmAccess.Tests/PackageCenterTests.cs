using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Contracts of Package Center.</summary>
public class PackageCenterTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string Md5 = "0123456789abcdef0123456789abcdef";

    private static readonly string[] AllApis =
    [
        "SYNO.Core.Package", "SYNO.Core.Package.Server", "SYNO.Core.Package.Control", "SYNO.Core.Package.Uninstallation", "SYNO.Core.Package.Setting",
        "SYNO.Core.Package.Feed", "SYNO.Core.Package.Installation", "SYNO.Core.Package.Installation.Download", "SYNO.Entry.Request",
    ];

    private static (FakeNas Nas, PackageService Service, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, api == "SYNO.Core.Package.Server" || api == "SYNO.Core.Package.Installation" ? 2 : 1, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, new PackageService(transport) { PollInterval = TimeSpan.Zero, PollLimit = 5 }, transport);
    }

    private static string Pkg(string id, string version = "1.0", string source = "syno", string link = "https://example.com/p.spk", string md5 = Md5, long size = 2048, string extra = "") =>
        $$"""{"id":"{{id}}","dname":"{{id}} name","version":"{{version}}","link":"{{link}}","md5":"{{md5}}","size":"{{size}}","source":"{{source}}","type":"0"{{extra}}}""";

    // ------------------------------------------------------------ version comparison

    [Theory]
    [InlineData("1.4.5-1", "1.4.4-2221", true)]
    [InlineData("1.4.4-1", "1.4.4-1", false)]
    [InlineData("1.4.4-1", "1.4.3-9999", true)]
    [InlineData("1.0.0", "1.0.0-rc2", true)]
    [InlineData("1.0.0-rc10", "1.0.0-rc2", true)]
    [InlineData("1.0.0-beta2", "1.0.0", false)]
    [InlineData("7.2.2-72806 Update 3", "7.2.2-72806 Update 2", true)]
    [InlineData("100000000000000000001", "10000000000000000001", true)]
    public void Version_comparison_follows_the_documented_vectors(string candidate, string installed, bool newer) =>
        Assert.Equal(newer, PackageVersion.IsNewer(candidate, installed));

    // ------------------------------------------------------------ capabilities and status

    [Fact]
    public void Capabilities_never_infer_missing_mutations()
    {
        var (_, service, transport) = Setup("SYNO.Core.Package", "SYNO.Core.Package.Server");
        using var _ = transport;
        transport.Capabilities.Merge(new Dictionary<string, ApiInfoEntry>
        {
            ["SYNO.Core.Package"] = new("entry.cgi", 1, 1, "JSON"),
            ["SYNO.Core.Package.Server"] = new("entry.cgi", 1, 2, "JSON"),
        });
        var caps = service.GetCapabilities();
        Assert.True(caps.CanListInstalled);
        Assert.True(caps.CanBrowseCatalog);
        Assert.False(caps.CanInstallFromCatalog);
        Assert.False(caps.CanInstallManual);
        Assert.False(caps.CanControl);
        Assert.False(caps.CanUninstall);
        Assert.False(caps.CanManageSources);
    }

    [Fact]
    public async Task Installed_list_parses_status_volume_and_flexible_values()
    {
        var (nas, service, transport) = Setup("SYNO.Core.Package");
        using var _ = transport;
        nas.On("SYNO.Core.Package", "list", """
            {"success":true,"data":{"packages":[
             {"id":"Plex","name":"Plex","version":"1.0","additional":{"status":"running","startable":"true","ctl_uninstall":1,"is_uninstall_pages":true,"dsm_apps":"A B",
              "installed_info":{"path":"/volume1/@appstore/Plex"},"url":["http://x",""],"maintainer":"Me"}},
             {"id":"Old","additional":{"status":"version_limit","installed_info":{"path":"/usr/local/packages/@appstore/Old"}}},
             {"id":"Broken","additional":{"status":"repair_needed"}}]}}
            """);
        var packages = await service.ListInstalledAsync();

        Assert.Equal(3, packages.Count);
        var plex = packages.Single(p => p.Id == "Plex");
        Assert.True(plex.IsRunning);
        Assert.True(plex.Startable);
        Assert.True(plex.CtlUninstall);
        Assert.True(plex.HasUninstallPages);
        Assert.Equal("Volume 1", plex.InstalledVolume);
        Assert.Equal("A B", plex.DsmApps);
        Assert.Equal(["http://x"], plex.WebInterfaces.ToArray());
        Assert.Equal(PackageState.Unsupported, packages.Single(p => p.Id == "Old").State);
        Assert.Equal("System", packages.Single(p => p.Id == "Old").InstalledVolume);
        Assert.True(packages.Single(p => p.Id == "Broken").RequiresAttention);
        var request = nas.For("SYNO.Core.Package", "list").Single();
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Contains("\"status\"", request.Params["additional"]);
    }

    // ------------------------------------------------------------ catalog

    [Fact]
    public async Task Catalog_keeps_only_complete_verified_entries_and_merges_both_listings()
    {
        var (nas, service, transport) = Setup("SYNO.Core.Package.Server");
        using var _ = transport;
        var syno = string.Join(',', Pkg("ffmpeg", md5: Md5.ToUpperInvariant()), Pkg("ffmpeg", md5: Md5.ToUpperInvariant()), Pkg("a", source: "other"),
            Pkg("b", link: "http://example.com/b.spk"), Pkg("c", md5: "xyz"), Pkg("d", size: 0));
        nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? Envelope("{\"packages\":[" + syno + "],\"categories\":[{\"id\":\" 1 \",\"dname\":\"Video\"},{\"id\":\"\",\"dname\":\"x\"}]}")
            : Envelope("{\"packages\":[" + Pkg("community", source: "others") + "]}")));

        var catalog = await service.GetCatalogAsync(forceRefresh: true);

        Assert.Equal(2, catalog.Entries.Count);
        Assert.Equal(Md5, catalog.Entries.Single(e => e.PackageId == "ffmpeg").Checksum);
        Assert.Equal(PackageOrigin.Community, catalog.Entries.Single(e => e.PackageId == "community").Origin);
        Assert.Equal("Video", Assert.Single(catalog.Categories).Name);
        Assert.Null(catalog.CommunityFailure);
        var calls = nas.For("SYNO.Core.Package.Server", "list").ToList();
        Assert.Equal(["false", "true"], calls.Select(c => c.Params["blloadothers"]).ToArray());
        Assert.All(calls, c => Assert.Equal("true", c.Params["blforcerefresh"]));
    }

    [Fact]
    public async Task A_failing_package_source_keeps_the_synology_catalog()
    {
        var (nas, service, transport) = Setup("SYNO.Core.Package.Server");
        using var _ = transport;
        nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? Envelope("{\"packages\":[" + Pkg("one") + "," + Pkg("two") + "]}")
            : """{"success":false,"error":{"code":407}}"""));

        var catalog = await service.GetCatalogAsync(forceRefresh: false);

        Assert.Equal(2, catalog.Entries.Count);
        Assert.NotNull(catalog.CommunityFailure);
    }

    // ------------------------------------------------------------ installation

    private static string Envelope(string data = "{}") => $$"""{"success":true,"data":{{data}}}""";

    private static void QueueInstallRoutes(FakeNas nas, string id, string queue)
    {
        nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        nas.On("SYNO.Core.Package.Installation", "get_queue", Envelope($$"""{"queue":{{queue}}}"""));
        // The plan reads the installed state of this moment (nothing of this id is installed here).
        nas.On("SYNO.Core.Package", "list", Envelope("""{"packages":[]}"""));
        nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        nas.On("SYNO.Core.Package.Installation", "install", Envelope("""{"taskid":"task1"}"""));
        nas.On("SYNO.Core.Package.Installation", "status", Envelope("""{"finished":"false"}"""), Envelope("""{"finished":"true","success":true}"""));
        nas.On("SYNO.Core.Package.Installation.Download", "check", Envelope($$"""{"task_id":"t","filename":"/tmp/{{id}}.spk","id":"{{id}}","name":"{{id}}","version":"1.0"}"""));
        nas.On("SYNO.Entry.Request", "request", Envelope("""{"has_fail":false,"result":[{"success":true},{"success":true},{"success":true}]}"""));
        nas.On("SYNO.Core.Package.Installation", "delete", """{"success":true}""");
    }

    private static PackageUpdate Entry(string id, PackageOrigin origin = PackageOrigin.Synology, string extra = "")
    {
        var source = origin == PackageOrigin.Synology ? "syno" : "others";
        using var doc = JsonDocument.Parse(Pkg(id, source: source, extra: extra));
        return PackageUpdate.Parse(doc.RootElement)!;
    }

    [Fact]
    public async Task Catalog_installation_runs_the_documented_pipeline_plus_one_read_of_the_installed_state()
    {
        // The nine documented requests in their order, plus one read of the installed state (SYNO.Core.Package list) after get_queue.
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        QueueInstallRoutes(nas, "ffmpeg", """[{"pkg":"ffmpeg","beta":false}]""");
        var progress = new List<PackageOperationProgress>();

        await service.InstallFromCatalogAsync(Entry("ffmpeg"), CatalogOperation.Install, runsAfterInstall: true, new Progress0<PackageOperationProgress>(progress.Add));

        Assert.Equal(
            [
                "SYNO.Core.Package/feasibility_check", "SYNO.Core.Package.Installation/get_queue", "SYNO.Core.Package/list",
                "SYNO.Core.Package.Installation/check", "SYNO.Core.Package.Installation/install",
                "SYNO.Core.Package.Installation/status", "SYNO.Core.Package.Installation/status", "SYNO.Core.Package.Installation.Download/check", "SYNO.Entry.Request/request",
                "SYNO.Core.Package.Installation/delete",
            ],
            nas.Requests.Where(r => r.Api != "SYNO.API.Info").Select(r => r.Api + "/" + r.ApiMethod).ToArray());
        Assert.All(nas.Requests.Where(r => r.Api != "SYNO.API.Info"), r => Assert.Equal(HttpMethod.Get, r.Method));
        var install = nas.For("SYNO.Core.Package.Installation", "install").Single();
        Assert.Equal("true", install.Params["is_syno"]);
        Assert.Equal("\"ffmpeg\"", install.Params["name"]);
        Assert.Equal("\"install\"", install.Params["operation"]);
        Assert.Equal("\"@SYNOPKG_DOWNLOAD_ffmpeg\"", nas.For("SYNO.Core.Package.Installation.Download", "check").Single().Params["taskid"]);
        Assert.Equal(2, progress.Count);
        Assert.True(progress[^1].IsFinished);

        using var compound = JsonDocument.Parse(nas.For("SYNO.Entry.Request", "request").Single().Params["compound"]);
        var steps = compound.RootElement.EnumerateArray().ToList();
        Assert.Equal(3, steps.Count);
        Assert.Equal("{}", steps[1].GetProperty("extra_values").GetString());
        Assert.True(steps[1].GetProperty("check_codesign").GetBoolean());
        Assert.True(steps[1].GetProperty("force").GetBoolean());
        Assert.Equal("/tmp/ffmpeg.spk", steps[1].GetProperty("path").GetString());
    }

    [Fact]
    public async Task Community_packages_are_signature_checked_by_default_and_is_syno_is_false()
    {
        // This test asserted check_codesign=false, the implicit bypass the task removes. Without a separate consent the check is
        // requested for a community package too; is_syno, force and installrunpackage are asserted as before.
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        QueueInstallRoutes(nas, "ffmpeg", """[{"pkg":"ffmpeg"}]""");

        await service.InstallFromCatalogAsync(Entry("ffmpeg", PackageOrigin.Community), CatalogOperation.Install, runsAfterInstall: false);

        Assert.Equal("false", nas.For("SYNO.Core.Package.Installation", "install").Single().Params["is_syno"]);
        using var compound = JsonDocument.Parse(nas.For("SYNO.Entry.Request", "request").Single().Params["compound"]);
        var install = compound.RootElement[1];
        Assert.True(install.GetProperty("check_codesign").GetBoolean());
        Assert.True(install.GetProperty("force").GetBoolean());
        Assert.False(install.GetProperty("installrunpackage").GetBoolean());
    }

    [Fact]
    public async Task Planning_resolves_dependencies_in_front_of_the_target_without_installing()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        nas.On("SYNO.Core.Package.Installation", "get_queue", Envelope("""{"queue":[{"pkg":"SynoCli"},{"pkg":"ffmpeg8"}]}"""));
        nas.On("SYNO.Core.Package", "list", Envelope("""{"packages":[]}"""));
        nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? """{"success":true,"data":{"packages":[]}}"""
            : Envelope("{\"packages\":[" + Pkg("SynoCli", source: "others") + "," + Pkg("ffmpeg8", source: "others") + "]}")));

        var plan = await service.PlanInstallationAsync(Entry("ffmpeg8", PackageOrigin.Community));

        Assert.Equal(["SynoCli", "ffmpeg8"], plan.Steps.Select(s => s.PackageId).ToArray());
        Assert.Equal("SynoCli", Assert.Single(plan.Dependencies).PackageId);
        Assert.Empty(nas.Requests.Where(r => r.ApiMethod is "install" or "upgrade"));
    }

    [Fact]
    public async Task A_queue_with_problems_or_a_missing_dependency_is_refused()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        nas.On("SYNO.Core.Package.Installation", "get_queue", Envelope("""{"conflicted_pkgs":["x"],"queue":[{"pkg":"ffmpeg"}]}"""));

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => service.PlanInstallationAsync(Entry("ffmpeg")));
        Assert.Equal(PackageIssue.ExtraOperationsRequired, ex.Issue);
    }

    [Fact]
    public async Task Packages_with_a_licence_are_refused_before_any_request()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<PackageCenterException>(
            () => service.InstallFromCatalogAsync(Entry("wizard", extra: ",\"licence\":{\"title\":\"Terms\"}"), CatalogOperation.Install, true));

        Assert.Equal(PackageIssue.RequiresDsmWizard, ex.Issue);
        Assert.Empty(nas.Requests);
    }

    [Fact]
    public async Task Unsafe_metadata_is_rejected_without_a_request()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        var entry = Entry("ffmpeg") with { DownloadUrl = new Uri("http://example.com/p.spk") };

        await Assert.ThrowsAsync<DsmException>(() => service.InstallFromCatalogAsync(entry, CatalogOperation.Install, true));

        Assert.Empty(nas.Requests);
    }

    // ------------------------------------------------------------ manual SPK

    private static string TempSpk(string name = "app.spk")
    {
        var path = Path.Combine(TestPaths.NewTempDirectory(), name);
        File.WriteAllText(path, "spk-bytes");
        return path;
    }

    [Fact]
    public async Task Manual_spk_is_uploaded_installed_and_cleaned()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package.Installation", "upload", Envelope("""{"task_id":"up1","id":"Manual","name":"Manual App","status":"non_installed"}"""));
        nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        nas.On("SYNO.Entry.Request", "request", Envelope("""{"has_fail":false,"result":[{"success":true},{"success":true},{"success":true}]}"""));
        nas.On("SYNO.Core.Package.Installation", "clean", """{"success":true}""");

        var name = await service.InstallManualAsync(TempSpk());

        Assert.Equal("Manual App", name);
        var upload = nas.For("SYNO.Core.Package.Installation", "upload").Single();
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.DoesNotContain("name=\"api\"", upload.Body);
        Assert.Contains("name=\"additional\"", upload.Body);
        Assert.Contains("name=\"file\"; filename=\"app.spk\"", upload.Body.Replace("filename*", "filename"));
        Assert.Equal("sid", upload.Params["_sid"]);
        using var compound = JsonDocument.Parse(nas.For("SYNO.Entry.Request", "request").Single().Params["compound"]);
        var install = compound.RootElement[1];
        Assert.Equal("up1", install.GetProperty("task_id").GetString());
        Assert.Equal("install", install.GetProperty("method").GetString());
        Assert.False(install.GetProperty("force").GetBoolean());
        Assert.True(compound.RootElement[0].GetProperty("blCheckDep").GetBoolean());
        Assert.Equal("up1", nas.For("SYNO.Core.Package.Installation", "clean").Single().Params["task_id"].Trim('"'));
    }

    [Fact]
    public async Task Manual_spk_with_a_wizard_is_cleaned_and_refused()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package.Installation", "upload", Envelope("""{"task_id":"up1","id":"W","name":"Wizard Package","licence":{"title":"Terms"},"install_pages":[{"a":1}]}"""));
        nas.On("SYNO.Core.Package.Installation", "clean", """{"success":true}""");

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => service.InstallManualAsync(TempSpk()));

        Assert.Equal(PackageIssue.RequiresDsmWizard, ex.Issue);
        Assert.Equal("Wizard Package", ex.Subject);
        Assert.Equal(["upload", "clean"], nas.Requests.Where(r => r.Api != "SYNO.API.Info").Select(r => r.ApiMethod).ToArray());
    }

    [Fact]
    public async Task A_file_without_the_spk_extension_is_refused_locally()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => service.InstallManualAsync(TempSpk("app.zip")));

        Assert.Equal(PackageIssue.InvalidSpk, ex.Issue);
        Assert.Empty(nas.Requests);
    }

    // ------------------------------------------------------------ control, uninstall, sources

    [Fact]
    public async Task Start_stop_and_uninstall_are_single_get_requests_with_extra_values_as_a_string()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package.Control", "start", """{"success":true}""");
        nas.On("SYNO.Core.Package.Uninstallation", "uninstall", """{"success":true}""");

        await service.SetRunningAsync("Plex", true);
        await service.UninstallAsync("Plex", "A B", new Dictionary<string, bool> { ["wizard_keep_data"] = true, ["wizard_delete_data"] = false });
        await service.UninstallAsync("Plex", string.Empty, null);

        Assert.Equal("\"Plex\"", nas.For("SYNO.Core.Package.Control", "start").Single().Params["id"]);
        var uninstall = nas.For("SYNO.Core.Package.Uninstallation", "uninstall").ToList();
        Assert.Equal("\"A B\"", uninstall[0].Params["dsm_apps"]);
        // The value is a JSON string that itself contains JSON (requestFormat JSON quotes strings).
        var inner = JsonSerializer.Deserialize<string>(uninstall[0].Params["extra_values"])!;
        using var answers = JsonDocument.Parse(inner);
        Assert.True(answers.RootElement.GetProperty("wizard_keep_data").GetBoolean());
        Assert.False(answers.RootElement.GetProperty("wizard_delete_data").GetBoolean());
        Assert.False(uninstall[1].Params.ContainsKey("extra_values"));
        Assert.All(uninstall, r => Assert.Equal(HttpMethod.Get, r.Method));
    }

    [Fact]
    public async Task Uninstall_wizard_is_picked_out_of_the_listing_and_decoded()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        var pages = Uri.EscapeDataString("""[{"step_title":"Uninstall","items":[{"desc":"Keep?","type":"singleselect","subitems":[{"defaultValue":true,"desc":"<b>Keep</b> files","key":"keep"},{"defaultValue":false,"desc":"Erase","key":"erase"}]}]}]""");
        nas.On("SYNO.Core.Package", "list", Envelope("{\"packages\":[{\"id\":\"Other\"},{\"id\":\"ffmpeg\",\"additional\":{\"uninstall_pages\":\"" + pages + "\"}}]}"));

        var wizard = await service.GetUninstallWizardAsync("FFMPEG");

        Assert.NotNull(wizard);
        Assert.Equal("""["uninstall_pages"]""", nas.For("SYNO.Core.Package", "list").Single().Params["additional"]);
        Assert.Equal(new Dictionary<string, bool> { ["keep"] = true, ["erase"] = false }, wizard!.DefaultAnswers());
    }

    [Fact]
    public async Task Sources_use_the_verified_feed_contract()
    {
        var (nas, service, transport) = Setup(AllApis);
        using var _ = transport;
        nas.On("SYNO.Core.Package.Feed", "list", Envelope("""{"items":[{"name":"B","feed":"https://b.example/feed"},{"name":"A","feed":"https://a.example/feed"}]}"""));
        nas.On("SYNO.Core.Package.Feed", "add", """{"success":true}""");
        nas.On("SYNO.Core.Package.Feed", "set", """{"success":true}""");
        nas.On("SYNO.Core.Package.Feed", "delete", """{"success":true}""");

        var sources = await service.ListSourcesAsync();
        await service.AddSourceAsync("  New ", " https://c.example/feed ");
        await service.EditSourceAsync("Renamed", "https://d.example/feed", "https://c.example/feed");
        await service.DeleteSourcesAsync(["https://d.example/feed"]);

        Assert.Equal(["A", "B"], sources.Select(s => s.Name).ToArray());
        Assert.Equal("""{"name":"New","feed":"https://c.example/feed"}""", nas.For("SYNO.Core.Package.Feed", "add").Single().Params["list"]);
        Assert.Equal("""{"name":"Renamed","feed":"https://d.example/feed","orifeed":"https://c.example/feed"}""", nas.For("SYNO.Core.Package.Feed", "set").Single().Params["list"]);
        Assert.Equal("""["https:\/\/d.example\/feed"]""".Replace("\\/", "/"), nas.For("SYNO.Core.Package.Feed", "delete").Single().Params["list"]);
    }

    [Theory]
    [InlineData("Name", "https://example.com/feed", true)]
    [InlineData("  ", "https://example.com/feed", false)]
    [InlineData("Name", "http://example.com/feed", false)]
    [InlineData("Name", "not a url", false)]
    public void Source_validation_requires_a_name_and_an_https_address(string name, string feed, bool valid) =>
        Assert.Equal(valid, PackageService.IsValidSource(name, feed));

    // ------------------------------------------------------------ uninstall wizard decoding

    private static string Encode(string json) => Uri.EscapeDataString(json);

    [Fact]
    public void Wizard_single_choice_strips_html_and_reports_defaults()
    {
        var wizard = PackageUninstallWizard.Decode(Encode("""
            [{"step_title":"Uninstall package","items":[
              {"desc":"Keep or delete package settings.","type":"singleselect","subitems":[
                {"defaultValue":true,"desc":"<b>Uninstall only.</b> Keep existing files.","key":"wizard_keep_data"},
                {"defaultValue":false,"desc":"Erase all of the package data files.","key":"wizard_delete_data"}]}]}]
            """))!;

        var field = Assert.Single(Assert.Single(wizard.Steps).Fields);
        Assert.Equal(WizardFieldKind.SingleChoice, field.Kind);
        Assert.Equal("Uninstall only. Keep existing files.", field.Options[0].Label);
        Assert.Equal(new Dictionary<string, bool> { ["wizard_keep_data"] = true, ["wizard_delete_data"] = false }, wizard.DefaultAnswers());
    }

    [Fact]
    public void Wizard_drops_translation_keys_keeps_paragraphs_and_reads_multiselect()
    {
        var wizard = PackageUninstallWizard.Decode(Encode("""
            [{"step_title":"Uninstall","items":[
              {"desc":"pkgmgr:uninstall_wizard_page_description"},
              {"desc":"All Hyper Backup task settings will be removed."},
              {"type":"multiselect","subitems":[{"defaultValue":false,"desc":"Remove settings","key":"pkgwizard_remove_config"}]}]}]
            """))!;

        var step = Assert.Single(wizard.Steps);
        Assert.Equal(["All Hyper Backup task settings will be removed."], step.Explanations.ToArray());
        Assert.Equal(WizardFieldKind.MultipleChoice, Assert.Single(step.Fields).Kind);
        Assert.Equal(new Dictionary<string, bool> { ["pkgwizard_remove_config"] = false }, wizard.DefaultAnswers());
    }

    [Fact]
    public void Wizard_with_custom_rendering_or_an_unknown_shape_is_refused()
    {
        var custom = Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(Encode("""[{"custom_render_name":"x","custom_render_fn":"function(){}"}]""")));
        Assert.Equal(PackageIssue.WizardCustomRender, custom.Issue);
        var unknown = Assert.Throws<PackageCenterException>(() => PackageUninstallWizard.Decode(Encode("""{"not":"an array"}""")));
        Assert.Equal(PackageIssue.WizardUnreadable, unknown.Issue);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    public void Wizard_without_questions_is_null(string? raw) => Assert.Null(PackageUninstallWizard.Decode(raw is null ? null : Encode(raw)));

    [Fact]
    public void Only_a_real_json_boolean_counts_as_a_default()
    {
        // An option whose key is blank is no longer skipped silently (it makes the wizard unreadable, UninstallSafetyTests);
        // a default that is a string instead of a JSON boolean still does not count as true.
        var wizard = PackageUninstallWizard.Decode(Encode("""[{"items":[{"type":"multiselect","subitems":[{"defaultValue":"true","desc":"A","key":"a"},{"desc":"B","key":"b","defaultValue":true}]}]}]"""))!;
        Assert.Equal(new Dictionary<string, bool> { ["a"] = false, ["b"] = true }, wizard.DefaultAnswers());
        Assert.True(wizard.Fields.Single().Options[0].DefaultUnreadable);
    }

    private sealed class Progress0<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
