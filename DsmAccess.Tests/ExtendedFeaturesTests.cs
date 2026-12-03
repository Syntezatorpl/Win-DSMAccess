using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Package Center settings and the second round of Container Manager features.</summary>
public class ExtendedFeaturesTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 1, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, transport);
    }

    // ------------------------------------------------------------ package settings

    [Fact]
    public async Task Settings_are_read_with_a_boolean_or_string_channel_and_written_with_six_fields()
    {
        var (nas, transport) = Setup("SYNO.Core.Package.Setting");
        using var _ = transport;
        var service = new PackageService(transport);
        nas.On("SYNO.Core.Package.Setting", "get",
            """{"success":true,"data":{"enable_autoupdate":true,"autoupdateall":"false","autoupdateimportant":false,"enable_dsm":true,"enable_email":false,"update_channel":"beta","trust_level":2}}""");
        nas.On("SYNO.Core.Package.Setting", "set", """{"success":true}""");

        var settings = await service.GetSettingsAsync();
        Assert.Equal(AutoUpdateMode.Custom, settings.Mode);
        Assert.True(settings.BetaChannel);

        await service.SetSettingsAsync(settings.WithMode(AutoUpdateMode.Latest) with { BetaChannel = false }, new PackageAutoUpdateSelection(["a"], ["b"]));
        await service.SetSettingsAsync(settings.WithMode(AutoUpdateMode.Custom), new PackageAutoUpdateSelection(["a"], ["b"]));

        var calls = nas.For("SYNO.Core.Package.Setting", "set").ToList();
        Assert.Equal("true", calls[0].Params["autoupdateall"]);
        Assert.Equal("true", calls[0].Params["autoupdateimportant"]);
        Assert.Equal("\"stable\"", calls[0].Params["update_channel"]);
        Assert.DoesNotContain("packages", calls[0].Params.Keys);
        Assert.DoesNotContain("trust_level", calls[0].Params.Keys);
        Assert.DoesNotContain("default_vol", calls[0].Params.Keys);
        Assert.Equal("""["a"]""", calls[1].Params["packages"]);
        Assert.Equal("""["b"]""", calls[1].Params["packages_important"]);
        Assert.Equal("\"beta\"", calls[1].Params["update_channel"]);
    }

    [Fact]
    public async Task Settings_with_a_missing_required_field_fail_to_decode()
    {
        var (nas, transport) = Setup("SYNO.Core.Package.Setting");
        using var _ = transport;
        nas.On("SYNO.Core.Package.Setting", "get", """{"success":true,"data":{"enable_autoupdate":true,"update_channel":false}}""");

        var ex = await Assert.ThrowsAsync<DsmException>(() => new PackageService(transport).GetSettingsAsync());
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    [Theory]
    [InlineData(AutoUpdateMode.Off, false, false, false)]
    [InlineData(AutoUpdateMode.Important, true, false, true)]
    [InlineData(AutoUpdateMode.Latest, true, true, true)]
    [InlineData(AutoUpdateMode.Custom, true, false, false)]
    public void Mode_mapping_matches_the_documented_table(AutoUpdateMode mode, bool enable, bool all, bool important)
    {
        var settings = new PackageSettings(true, true, true, false, false, false).WithMode(mode);
        Assert.Equal(enable, settings.EnableAutoUpdate && mode != AutoUpdateMode.Off);
        if (mode != AutoUpdateMode.Off)
        {
            Assert.Equal((all, important), (settings.AutoUpdateAll, settings.AutoUpdateImportant));
        }

        Assert.Equal(mode, settings.Mode);
    }

    [Fact]
    public void Per_package_selection_is_rebuilt_from_every_package_with_one_changed()
    {
        PackageInfo Pkg(string id, bool latest, bool important) =>
            new(id, null, "1", "running", true, true, false, string.Empty, null, null, null, false, null, [], null, null, latest, important);
        var packages = new[] { Pkg("a", true, false), Pkg("b", false, true), Pkg("c", false, false) };

        var unchanged = PackageService.BuildSelection(packages);
        var changed = PackageService.BuildSelection(packages, "C", AutoUpdateChoice.Important);

        Assert.Equal(["a"], unchanged.Latest.ToArray());
        Assert.Equal(["b"], unchanged.Important.ToArray());
        Assert.Equal(["a"], changed.Latest.ToArray());
        Assert.Equal(["b", "c"], changed.Important.ToArray());
    }

    [Fact]
    public async Task Changing_one_package_switches_to_custom_mode_and_sends_the_full_lists()
    {
        var (nas, transport) = Setup("SYNO.Core.Package.Setting", "SYNO.Core.Package");
        using var _ = transport;
        nas.On("SYNO.Core.Package.Setting", "get",
            """{"success":true,"data":{"enable_autoupdate":false,"autoupdateall":false,"autoupdateimportant":false,"enable_dsm":false,"enable_email":false,"update_channel":false}}""");
        nas.On("SYNO.Core.Package.Setting", "set", """{"success":true}""");
        // The lists are rebuilt from a fresh read of the installed packages; the NAS reports the same two packages.
        nas.On("SYNO.Core.Package", "list", """{"success":true,"data":{"packages":[{"id":"a","additional":{"autoupdate":true}},{"id":"b","additional":{"autoupdate":false}}]}}""");
        PackageInfo Pkg(string id, bool latest) =>
            new(id, null, "1", "running", true, true, false, string.Empty, null, null, null, false, null, [], null, null, latest);

        await new PackageService(transport).SetPackageAutoUpdateAsync([Pkg("a", true), Pkg("b", false)], "b", AutoUpdateChoice.Latest);

        var set = nas.For("SYNO.Core.Package.Setting", "set").Single();
        Assert.Equal("true", set.Params["enable_autoupdate"]);
        Assert.Equal("false", set.Params["autoupdateall"]);
        Assert.Equal("""["a","b"]""", set.Params["packages"]);
        Assert.Equal("[]", set.Params["packages_important"]);
    }

    // ------------------------------------------------------------ container creation and settings

    [Fact]
    public void Draft_profile_has_every_key_and_keeps_host_port_zero()
    {
        var draft = new ContainerDraft(
            " web ", " nginx:latest ", " ", true, true, 256,
            [new PortBinding(8080, 0, false), new PortBinding(53, 5353, true)],
            [new VolumeBinding("/docker/x", "/mnt", true)],
            [new EnvironmentVariable("TZ", "Europe/Warsaw"), new EnvironmentVariable("  ", "ignored")]);

        var profile = draft.ToProfile();

        Assert.True(draft.IsComplete);
        Assert.Equal("web", (string?)profile["name"]);
        Assert.Equal("nginx:latest", (string?)profile["image"]);
        Assert.Equal(256L * 1024 * 1024, (long)profile["memory_limit"]!);
        Assert.Null(profile["cmd"]);
        Assert.Equal(0, (int)profile["port_bindings"]![0]!["host_port"]!);
        Assert.Equal("udp", (string?)profile["port_bindings"]![1]!["type"]);
        Assert.Equal("ro", (string?)profile["volume_bindings"]![0]!["type"]);
        Assert.True((bool)profile["volume_bindings"]![0]!["is_directory"]!);
        Assert.Single(profile["env_variables"]!.AsArray());
        Assert.Equal("bridge", (string?)profile["network_mode"]);
        Assert.False(new ContainerDraft("", "x", "", false, false, 1, [], [], []).IsComplete);
        Assert.Equal("ls", (string?)(draft with { Command = " ls " }).ToProfile()["cmd"]);
    }

    [Fact]
    public async Task Create_sends_is_run_instantly_and_the_profile_in_a_get_request()
    {
        var (nas, transport) = Setup("SYNO.Docker.Container");
        using var _ = transport;
        nas.On("SYNO.Docker.Container", "create", """{"success":true}""");

        await new ContainerService(transport).CreateContainerAsync(new ContainerDraft("web", "nginx:latest", "", false, false, 512, [], [], []), runInstantly: true);

        var request = nas.For("SYNO.Docker.Container", "create").Single();
        Assert.Equal(HttpMethod.Get, request.Method);
        Assert.Equal("true", request.Params["is_run_instantly"]);
        using var profile = JsonDocument.Parse(request.Params["profile"]);
        Assert.Equal("web", profile.RootElement.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Settings_save_round_trips_unknown_profile_keys_and_renames()
    {
        var (nas, transport) = Setup("SYNO.Docker.Container");
        using var _ = transport;
        nas.On("SYNO.Docker.Container", "get", """{"success":true,"data":{"profile":{"name":"web","memory_limit":134217728.0,"enable_restart_policy":false,"some_future_field":{"a":1},"port_bindings":[{"container_port":80,"host_port":8080}]},"other":1}}""");
        nas.On("SYNO.Docker.Container", "set", """{"success":true}""");
        var service = new ContainerService(transport);

        var profile = await service.GetProfileAsync("web");
        Assert.Equal(134217728, ContainerProfile.MemoryLimitBytes(profile));
        ContainerProfile.SetMemoryLimitBytes(profile, 0);
        ContainerProfile.SetRestartPolicy(profile, true);
        await service.SaveProfileAsync("web", "web2", profile);

        var request = nas.For("SYNO.Docker.Container", "set").Single();
        Assert.Equal("\"web\"", request.Params["name"]);
        Assert.Equal("\"web2\"", request.Params["edit_name"]);
        using var sent = JsonDocument.Parse(request.Params["profile"]);
        Assert.Equal(0, sent.RootElement.GetProperty("memory_limit").GetInt64());
        Assert.True(sent.RootElement.GetProperty("enable_restart_policy").GetBoolean());
        Assert.Equal(1, sent.RootElement.GetProperty("some_future_field").GetProperty("a").GetInt32());
        Assert.Equal(8080, sent.RootElement.GetProperty("port_bindings")[0].GetProperty("host_port").GetInt32());
    }

    [Fact]
    public async Task Duplicate_reads_the_profile_resets_host_ports_and_creates_the_copy_stopped()
    {
        var (nas, transport) = Setup("SYNO.Docker.Container");
        using var _ = transport;
        nas.On("SYNO.Docker.Container", "get", """{"success":true,"data":{"profile":{"name":"web","id":"abc","port_bindings":[{"container_port":80,"host_port":8080}]}}}""");
        nas.On("SYNO.Docker.Container", "create", """{"success":true}""");

        await new ContainerService(transport).DuplicateContainerAsync("web", " web-copy ");

        var create = nas.For("SYNO.Docker.Container", "create").Single();
        Assert.Equal("false", create.Params["is_run_instantly"]);
        using var profile = JsonDocument.Parse(create.Params["profile"]);
        Assert.Equal("web-copy", profile.RootElement.GetProperty("name").GetString());
        Assert.False(profile.RootElement.TryGetProperty("id", out var idValue) && idValue.ValueKind != JsonValueKind.Undefined);
        Assert.Equal(0, profile.RootElement.GetProperty("port_bindings")[0].GetProperty("host_port").GetInt32());
    }

    [Fact]
    public async Task Profile_export_names_the_container_and_a_folder()
    {
        var (nas, transport) = Setup("SYNO.Docker.Container", "SYNO.Docker.Container.Profile");
        using var _ = transport;
        nas.On("SYNO.Docker.Container.Profile", "export", """{"success":true}""");

        await new ContainerService(transport).ExportContainerProfileAsync("web", "/docker");

        var request = nas.For("SYNO.Docker.Container.Profile", "export").Single();
        Assert.Equal("\"web\"", request.Params["name"]);
        Assert.Equal("\"/docker\"", request.Params["path"]);
    }

    // ------------------------------------------------------------ projects

    [Fact]
    public async Task Project_creation_always_sends_the_four_portal_fields_and_update_sends_only_content()
    {
        var (nas, transport) = Setup("SYNO.Docker.Project");
        using var _ = transport;
        nas.On("SYNO.Docker.Project", "get_share_info", """{"success":true,"data":{"is_docker_compose_yml_exist":true,"content":"services: {}","compose_path":"/volume1/docker/web/compose.yaml"}}""");
        nas.On("SYNO.Docker.Project", "create", """{"success":true,"data":{"id":"p9","name":"web","services":[]}}""");
        nas.On("SYNO.Docker.Project", "update", """{"success":true}""");
        var service = new ContainerService(transport);

        var share = await service.GetProjectShareInfoAsync("/docker/web");
        var id = await service.CreateProjectAsync(" web ", "services: {}", " /docker/web ");
        await service.UpdateProjectAsync("p9", "services: {a: 1}");

        Assert.True(share.ComposeExists);
        Assert.Equal("p9", id);
        var create = nas.For("SYNO.Docker.Project", "create").Single();
        Assert.Equal("\"web\"", create.Params["name"]);
        Assert.Equal("\"/docker/web\"", create.Params["share_path"]);
        Assert.Equal("false", create.Params["enable_service_portal"]);
        Assert.Equal("\"\"", create.Params["service_portal_name"]);
        Assert.Equal("0", create.Params["service_portal_port"]);
        Assert.Equal("\"\"", create.Params["service_portal_protocol"]);
        var update = nas.For("SYNO.Docker.Project", "update").Single();
        Assert.Equal(["api", "content", "id", "method", "version"], update.Params.Keys.Where(k => k is not ("_sid" or "SynoToken")).OrderBy(k => k).ToArray());
    }

    // ------------------------------------------------------------ images

    [Fact]
    public void Archive_name_replaces_slashes_and_includes_the_tag()
    {
        Assert.Equal("containrrr-watchtower(latest).syno.tar", ContainerService.ImageArchiveName("containrrr/watchtower", "latest"));
        Assert.Equal("abc123def456", DockerImageDetail.Shorten("sha256:abc123def456789"));
    }

    [Fact]
    public async Task Image_details_use_the_identity_and_ports_are_strings()
    {
        var (nas, transport) = Setup("SYNO.Docker.Image");
        using var _ = transport;
        nas.On("SYNO.Docker.Image", "get", """{"success":true,"data":{"id":"sha256:abc","author":"me","digest":"","cmd":["nginx","-g"],"entrypoint":[],"env":[{"key":"A","value":"1"}],"ports":[{"port":"8080","protocol":"tcp"}],"volumes":["/data"],"size":10}}""");

        var detail = await new ContainerService(transport).GetImageDetailAsync("sha256:abc");

        Assert.Equal("\"sha256:abc\"", nas.For("SYNO.Docker.Image", "get").Single().Params["identity"]);
        Assert.Equal("me", detail.Author);
        Assert.Null(detail.Digest);
        Assert.Equal(["8080/tcp"], detail.Ports.ToArray());
        Assert.Equal(("A", "1"), (detail.Environment[0].Key, detail.Environment[0].Value));
        Assert.Equal(["nginx", "-g"], detail.Command.ToArray());
    }

    [Fact]
    public async Task Image_export_and_import_use_the_documented_keys()
    {
        var (nas, transport) = Setup("SYNO.Docker.Image");
        using var _ = transport;
        nas.On("SYNO.Docker.Image", "export", """{"success":true}""");
        nas.On("SYNO.Docker.Image", "import", """{"success":true}""");
        var service = new ContainerService(transport);

        await service.ExportImageAsync("nginx", string.Empty, "/docker");
        await service.ImportImageFromNasAsync("/docker/nginx(latest).syno.tar");

        var export = nas.For("SYNO.Docker.Image", "export").Single();
        Assert.Equal("\"nginx\"", export.Params["repo"]);
        Assert.Equal("\"latest\"", export.Params["tag"]);
        Assert.Equal("\"/docker\"", export.Params["path"]);
        Assert.Equal("\"/docker/nginx(latest).syno.tar\"", nas.For("SYNO.Docker.Image", "import").Single().Params["path"]);
    }

    [Fact]
    public async Task Image_upload_sends_one_file_part_named_filename_and_no_form_fields()
    {
        var (nas, transport) = Setup("SYNO.Docker.Image");
        using var _ = transport;
        nas.On("SYNO.Docker.Image", "upload", """{"success":true}""");
        var path = Path.Combine(TestPaths.NewTempDirectory(), "img.syno.tar");
        await File.WriteAllTextAsync(path, "tar-bytes");

        await new ContainerService(transport).ImportImageUploadAsync(path);

        var upload = nas.For("SYNO.Docker.Image", "upload").Single();
        Assert.Equal(HttpMethod.Post, upload.Method);
        Assert.Contains("name=\"filename\"; filename=\"img.syno.tar\"", upload.Body);
        Assert.DoesNotContain("name=\"file\"", upload.Body);
        Assert.DoesNotContain("name=\"api\"", upload.Body);
        Assert.Equal("sid", upload.Params["_sid"]);
    }

    // ------------------------------------------------------------ registry search and networks

    [Fact]
    public async Task Registry_search_reads_the_nested_data_key_and_tags_a_bare_array()
    {
        var (nas, transport) = Setup("SYNO.Docker.Registry");
        using var _ = transport;
        nas.On("SYNO.Docker.Registry", "search", """{"success":true,"data":{"data":[{"name":"nginx","description":"web","downloads":"1000000","star_count":2500,"is_official":true},{"name":"user/x"}],"total":103773}}""");
        nas.On("SYNO.Docker.Registry", "tags", """{"success":true,"data":[{"tag":"latest"},{"tag":"3.19"}]}""");
        var service = new ContainerService(transport);

        var page = await service.SearchRegistryAsync("  nginx ");
        var tags = await service.GetTagsAsync("nginx");

        Assert.Equal(103773, page.Total);
        Assert.Equal(("nginx", true, 1000000L), (page.Results[0].Name, page.Results[0].IsOfficial, page.Results[0].Downloads));
        Assert.Null(page.Results[1].Description);
        Assert.Equal(["latest", "3.19"], tags.ToArray());
        var search = nas.For("SYNO.Docker.Registry", "search").Single();
        Assert.Equal("\"nginx\"", search.Params["q"]);
        Assert.Equal("50", search.Params["limit"]);
        Assert.Equal("\"nginx\"", nas.For("SYNO.Docker.Registry", "tags").Single().Params["repo"]);
    }

    [Fact]
    public async Task Registries_without_search_support_surface_code_1052_for_the_ui()
    {
        var (nas, transport) = Setup("SYNO.Docker.Registry");
        using var _ = transport;
        nas.On("SYNO.Docker.Registry", "search", """{"success":false,"error":{"code":1052}}""");

        var ex = await Assert.ThrowsAsync<DsmException>(() => new ContainerService(transport).SearchRegistryAsync("x"));

        Assert.Equal(ContainerService.RegistrySearchUnsupportedCode1, ex.Code);
    }

    [Fact]
    public async Task Network_membership_sends_the_sorted_final_set_with_a_camel_case_key()
    {
        var (nas, transport) = Setup("SYNO.Docker.Network");
        using var _ = transport;
        nas.On("SYNO.Docker.Network", "list_container", """{"success":true,"data":{"containers":[{"name":"web"},{"name":"db"}]}}""");
        nas.On("SYNO.Docker.Network", "set", """{"success":true}""");
        var service = new ContainerService(transport);

        var candidates = await service.ListAttachableContainersAsync();
        await service.SetNetworkContainersAsync("app-net", ["web", "db"]);

        Assert.Equal(["web", "db"], candidates.ToArray());
        var set = nas.For("SYNO.Docker.Network", "set").Single();
        Assert.Equal("\"app-net\"", set.Params["networkName"]);
        Assert.Equal("""["db","web"]""", set.Params["containers"]);
        Assert.Equal("-1", nas.For("SYNO.Docker.Network", "list_container").Single().Params["limit"]);
    }

    // ------------------------------------------------------------ profile helpers

    [Fact]
    public void Duplication_does_not_modify_the_source_profile()
    {
        var source = JsonNode.Parse("""{"name":"a","id":"1","port_bindings":[{"host_port":80}]}""")!.AsObject();

        var copy = ContainerProfile.PrepareForDuplication(source, "b");

        Assert.Equal("a", (string?)source["name"]);
        Assert.Equal(80, (int)source["port_bindings"]![0]!["host_port"]!);
        Assert.Equal(0, (int)copy["port_bindings"]![0]!["host_port"]!);
    }
}
