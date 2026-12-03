using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Package plans bound to exact accepted identities. Every test drives the real <see cref="PackageService"/>
/// against a recording fake NAS; nothing reaches a real NAS. Each test uses its own NAS host and its own staging registry unless it tests
/// the sharing on purpose.
/// </summary>
internal sealed class PlanRig : IDisposable
{
    public const string Md5 = "0123456789abcdef0123456789abcdef";

    private static readonly string[] AllApis =
    [
        "SYNO.Core.Package", "SYNO.Core.Package.Server", "SYNO.Core.Package.Control", "SYNO.Core.Package.Uninstallation", "SYNO.Core.Package.Setting",
        "SYNO.Core.Package.Feed", "SYNO.Core.Package.Installation", "SYNO.Core.Package.Installation.Download", "SYNO.Entry.Request",
    ];

    public PlanRig(PackageStagingRegistry? staging = null, string? host = null)
    {
        foreach (var api in AllApis)
        {
            Nas.Apis[api] = new FakeApi("entry.cgi", 1, api is "SYNO.Core.Package.Server" or "SYNO.Core.Package.Installation" ? 2 : 1, "JSON");
        }

        Endpoint = new DsmEndpoint(true, host ?? "nas-" + Guid.NewGuid().ToString("N")[..12] + ".example", 5001);
        Transport = new DsmTransport(Endpoint, Nas) { RetryDelay = TimeSpan.Zero };
        Transport.AdoptSession("sid", "token");
        Staging = staging ?? new PackageStagingRegistry();
        Service = NewService();
    }

    public FakeNas Nas { get; } = new();

    public DsmEndpoint Endpoint { get; }

    public DsmTransport Transport { get; }

    public PackageStagingRegistry Staging { get; }

    public PackageService Service { get; }

    public PackageService NewService() => new(Transport) { PollInterval = TimeSpan.Zero, PollLimit = 5, Staging = Staging };

    public void Dispose() => Transport.Dispose();

    public static string Envelope(string data = "{}") => $$"""{"success":true,"data":{{data}}}""";

    public static string Link(string id, string version, string source) =>
        $"https://{(source == "syno" ? "global.download.synology.com" : "packages.example.org")}/{id}-{version}.spk";

    /// <summary>A catalog entry; by default every id/version has its own address, so an entry built with the same arguments is identical.</summary>
    public static string Pkg(string id, string version = "1.0", string source = "syno", string? link = null, string md5 = Md5, long size = 2048, bool beta = false, string extra = "") =>
        $$"""{"id":"{{id}}","dname":"{{id}} name","version":"{{version}}","link":"{{link ?? Link(id, version, source)}}","md5":"{{md5}}","size":{{size}},"source":"{{source}}","type":0,"beta":{{(beta ? "true" : "false")}}{{extra}}}""";

    public static PackageUpdate Entry(string id, string version = "1.0", string source = "syno", string? link = null, string md5 = Md5, bool beta = false, string extra = "")
    {
        using var doc = JsonDocument.Parse(Pkg(id, version, source, link, md5, beta: beta, extra: extra));
        return PackageUpdate.Parse(doc.RootElement)!;
    }

    public static string Installed(string id, string? version, bool beta = false, string status = "running") =>
        $$$"""{"id":"{{{id}}}","name":"{{{id}}} name",{{{(version is null ? string.Empty : $"\"version\":\"{version}\",")}}}"additional":{"status":"{{{status}}}","beta":{{{(beta ? "true" : "false")}}}}}""";

    public static string Meta(string id, string? version, string? status = null, string extra = "") =>
        $$"""{"filename":"/var/packages/@download/{{id}}.spk","id":"{{id}}","name":"{{id}} name"{{(version is null ? string.Empty : $",\"version\":\"{version}\"")}}{{(status is null ? string.Empty : $",\"status\":\"{status}\"")}},"install_type":"","install_on_cold_storage":false{{extra}}}""";

    public static string CompoundOk => Envelope("""{"has_fail":false,"result":[{"success":true},{"success":true},{"success":true}]}""");

    public PlanRig Queue(string data)
    {
        Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        Nas.On("SYNO.Core.Package.Installation", "get_queue", Envelope(data));
        return this;
    }

    public PlanRig InstalledPackages(params string[] packages)
    {
        Nas.On("SYNO.Core.Package", "list", Envelope("{\"packages\":[" + string.Join(',', packages) + "]}"));
        return this;
    }

    public PlanRig Catalog(string synology, string community = "", string synologyBeta = "")
    {
        Nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? Envelope("{\"packages\":[" + synology + "],\"beta_packages\":[" + synologyBeta + "]}")
            : Envelope("{\"packages\":[" + community + "]}")));
        return this;
    }

    /// <summary>Environment check, start (install and upgrade), one finished status, the given download answers, a successful compound, delete.</summary>
    public PlanRig Pipeline(params string[] metadata)
    {
        Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        Nas.On("SYNO.Core.Package.Installation", "install", Envelope("""{"taskid":"task1"}"""));
        Nas.On("SYNO.Core.Package.Installation", "upgrade", Envelope("""{"taskid":"task1"}"""));
        Nas.On("SYNO.Core.Package.Installation", "status", Envelope("""{"finished":"true","success":true}"""));
        Nas.On("SYNO.Core.Package.Installation.Download", "check", metadata.Select(m => Envelope(m)).ToArray());
        Nas.On("SYNO.Core.Package.Installation", "delete", """{"success":true}""");
        return this;
    }

    public PlanRig Compound(params string[] answers)
    {
        Nas.On("SYNO.Entry.Request", "request", answers);
        return this;
    }

    public List<RecordedRequest> Calls(string api, string method) => Nas.For(api, method).ToList();

    /// <summary>Every request that can change the NAS.</summary>
    public List<RecordedRequest> Mutations() =>
        Nas.Requests.Where(r => r.ApiMethod is "install" or "upgrade" or "delete" || r.Api == "SYNO.Entry.Request").ToList();

    /// <summary>Names (JSON-quoted in the query) of the packages whose download was started, in order.</summary>
    public List<string> Started() =>
        Nas.Requests.Where(r => r.Api == "SYNO.Core.Package.Installation" && r.ApiMethod is "install" or "upgrade")
            .Select(r => JsonSerializer.Deserialize<string>(r.Params["name"])!).ToList();

    public static async Task WaitUntil(Func<bool> condition)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > end)
            {
                throw new TimeoutException("Condition not reached.");
            }

            await Task.Delay(10);
        }
    }
}

public sealed class PackageQueueTests
{
    private static async Task<PackageCenterException> Refused(PlanRig rig, PackageUpdate? target = null, CatalogOperation operation = CatalogOperation.Install)
    {
        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => rig.Service.PlanInstallationAsync(target ?? PlanRig.Entry("app"), operation));
        Assert.Empty(rig.Mutations());
        return ex;
    }

    [Fact]
    public async Task The_measured_queue_shape_of_DSM_7_4_90075_is_accepted_without_reading_the_catalog()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app","beta":false,"volume":""}]}""").InstalledPackages();

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var step = Assert.Single(plan.Steps);
        Assert.True(step.IsTarget);
        Assert.Equal(CatalogOperation.Install, step.Action);
        Assert.Equal(PlanVersionSource.Selected, step.VersionSource);
        Assert.Empty(rig.Calls("SYNO.Core.Package.Server", "list"));
        Assert.Empty(rig.Mutations());
    }

    [Theory]
    [InlineData("""{"conflicted_pkgs":"other","queue":[{"pkg":"app"}]}""", PackageIssue.QueueUnreadable, "conflicted_pkgs")]
    [InlineData("""{"broken_pkgs":{"other":1},"queue":[{"pkg":"app"}]}""", PackageIssue.QueueUnreadable, "broken_pkgs")]
    [InlineData("""{"replaced_pkgs":7,"queue":[{"pkg":"app"}]}""", PackageIssue.QueueUnreadable, "replaced_pkgs")]
    [InlineData("""{"paused_pkgs":["other"],"queue":[{"pkg":"app"}]}""", PackageIssue.ExtraOperationsRequired, null)]
    [InlineData("""{"non_exist_pkgs":["x"],"queue":[{"pkg":"app"}]}""", PackageIssue.ExtraOperationsRequired, null)]
    public async Task Problem_lists_are_arrays_and_any_entry_refuses_before_the_state_is_read(string data, PackageIssue issue, string? subject)
    {
        using var rig = new PlanRig().Queue(data).InstalledPackages();

        var ex = await Refused(rig);

        Assert.Equal(issue, ex.Issue);
        Assert.Equal(subject, ex.Subject);
        Assert.Empty(rig.Calls("SYNO.Core.Package", "list"));
    }

    [Theory]
    [InlineData("""[{"pkg":"dep","operation":"uninstall"},{"pkg":"app","operation":"install"}]""", "dep", "uninstall")]
    [InlineData("""[{"pkg":"dep","operation":"upgrade"},{"pkg":"app"}]""", "dep", "upgrade")]
    [InlineData("""[{"pkg":"app","operation":"upgrade"}]""", "app", "upgrade")]
    [InlineData("""[{"pkg":"app","operation":"Install"}]""", "app", "Install")]
    [InlineData("""[{"pkg":"app","operation":""}]""", "app", "")]
    [InlineData("""[{"pkg":"app","operation":"remove"}]""", "app", "remove")]
    public async Task Unexpected_queue_operations_are_refused_and_named(string queue, string package, string operation)
    {
        using var rig = new PlanRig().Queue("{\"queue\":" + queue + "}").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.QueueUnsupportedOperation, ex.Issue);
        Assert.Equal(package, ex.Subject);
        Assert.Equal(operation, ex.Found);
        Assert.Empty(rig.Calls("SYNO.Core.Package.Server", "list"));
    }

    [Theory]
    [InlineData("""{"queue":{"pkg":"app"}}""", "queue")]
    [InlineData("""{"queue":["app"]}""", "queue")]
    [InlineData("""{"queue":[{"beta":false}]}""", "pkg")]
    [InlineData("""{"queue":[{"pkg":17}]}""", "pkg")]
    [InlineData("""{"queue":[{"pkg":" app"}]}""", "pkg")]
    [InlineData("""{"queue":[{"pkg":""}]}""", "pkg")]
    [InlineData("""{"queue":[{"pkg":"app","beta":"maybe"}]}""", "beta")]
    [InlineData("""{"queue":[{"pkg":"app","version":{"min":"1.0"}}]}""", "version")]
    [InlineData("""{"queue":[{"pkg":"app","operation":1}]}""", "operation")]
    [InlineData("""{"queue":[{"pkg":"app","volume":["/volume1"]}]}""", "volume")]
    [InlineData("""{"queue":[{"pkg":"app","deps":["other"]}]}""", "deps")]
    [InlineData("""{"queue":[{"pkg":"app","options":{"keep":true}}]}""", "options")]
    [InlineData("""{"queue":[{"pkg":"app"}],"upgrade_pkgs":["other"]}""", "upgrade_pkgs")]
    [InlineData("""{"queue":[{"pkg":"app","pkg":"other"}]}""", "pkg")]
    [InlineData("""{"queue":[{"pkg":"app"}],"queue":[]}""", "queue")]
    public async Task A_queue_that_cannot_be_read_completely_is_refused(string data, string field)
    {
        using var rig = new PlanRig().Queue(data).InstalledPackages();

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.QueueUnreadable, ex.Issue);
        Assert.Equal(field, ex.Subject);
    }

    [Fact]
    public async Task Unknown_scalars_and_empty_containers_carry_no_operation_and_are_ignored()
    {
        using var rig = new PlanRig()
            .Queue("""{"queue":[{"pkg":"app","beta":"false","volume":null,"dname":"App","extra":[],"rank":3}],"total":1,"other":{},"note":null}""")
            .InstalledPackages();

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        Assert.Equal("app", Assert.Single(plan.Steps).PackageId);
    }

    [Fact]
    public async Task The_selected_package_queued_with_another_version_is_refused()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app","version":"9.9","beta":false}]}""").InstalledPackages();

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.QueueMismatch, ex.Issue);
        Assert.Equal("1.0", ex.Planned);
        Assert.Equal("9.9", ex.Found);
    }

    [Fact]
    public async Task The_selected_package_queued_from_another_channel_is_refused()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app","version":"1.0","beta":true}]}""").InstalledPackages();

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.QueueMismatch, ex.Issue);
        Assert.False(ex.PlannedBeta);
        Assert.Null(ex.Found);
    }

    [Fact]
    public async Task The_same_version_queued_for_the_selected_package_is_accepted()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app","operation":"install","version":"1.0","beta":false}]}""").InstalledPackages();

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        Assert.Single(plan.Steps);
    }

    [Theory]
    [InlineData("""[{"pkg":"dep"},{"pkg":"app"},{"pkg":"dep"}]""", "dep")]
    [InlineData("""[{"pkg":"dep"},{"pkg":"DEP"},{"pkg":"app"}]""", "DEP")]
    [InlineData("""[{"pkg":"app"},{"pkg":"app"}]""", "app")]
    public async Task A_package_queued_more_than_once_is_a_cycle(string queue, string repeated)
    {
        using var rig = new PlanRig().Queue("{\"queue\":" + queue + "}").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.DependencyCycle, ex.Issue);
        Assert.Equal(repeated, ex.Subject);
    }

    [Theory]
    [InlineData("""[{"pkg":"app"},{"pkg":"other"}]""")]
    [InlineData("""[{"pkg":"other"}]""")]
    [InlineData("""[]""")]
    public async Task A_selected_package_that_is_missing_or_not_last_means_operations_this_program_does_not_show(string queue)
    {
        using var rig = new PlanRig().Queue("{\"queue\":" + queue + "}").InstalledPackages();

        var ex = await Refused(rig);

        Assert.Equal(PackageIssue.ExtraOperationsRequired, ex.Issue);
    }
}

public sealed class PackageDependencyResolutionTests
{
    private static PlanRig Rig(string queue, string synology, string community = "", string synologyBeta = "", params string[] installed) =>
        new PlanRig().Queue("{\"queue\":" + queue + "}").InstalledPackages(installed).Catalog(synology, community, synologyBeta);

    private static async Task<PackageCenterException> Refused(PlanRig rig, PackageUpdate target)
    {
        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => rig.Service.PlanInstallationAsync(target));
        Assert.Empty(rig.Mutations());
        return ex;
    }

    [Fact]
    public async Task The_version_DSM_names_selects_that_exact_entry_among_older_and_newer_ones()
    {
        // Required newer dependency: the old resolver took the first entry of the id (1.0).
        using var rig = Rig(
            """[{"pkg":"dep","version":"2.0","beta":false},{"pkg":"app","beta":false}]""",
            PlanRig.Pkg("dep", "1.0") + "," + PlanRig.Pkg("dep", "2.0") + "," + PlanRig.Pkg("dep", "3.0") + "," + PlanRig.Pkg("app"));

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var dependency = Assert.Single(plan.Dependencies);
        Assert.Equal("2.0", dependency.Version);
        Assert.Equal(PlanRig.Link("dep", "2.0", "syno"), dependency.DownloadUrl.AbsoluteUri);
        Assert.Equal(PlanVersionSource.NamedByDsm, dependency.VersionSource);
        Assert.Equal(CatalogOperation.Install, dependency.Action);
        Assert.False(dependency.IsTarget);
    }

    [Fact]
    public async Task A_required_version_the_catalog_does_not_offer_is_refused()
    {
        using var rig = Rig("""[{"pkg":"dep","version":"2.0","beta":false},{"pkg":"app"}]""", PlanRig.Pkg("dep", "1.0") + "," + PlanRig.Pkg("app"));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.DependencyVersionMissing, ex.Issue);
        Assert.Equal("dep", ex.Subject);
        Assert.Equal("2.0", ex.Planned);
        Assert.False(ex.PlannedBeta);
    }

    [Fact]
    public async Task The_channel_DSM_names_selects_the_beta_entry()
    {
        using var rig = Rig(
            """[{"pkg":"dep","beta":true},{"pkg":"app","beta":false}]""",
            PlanRig.Pkg("dep", "1.0") + "," + PlanRig.Pkg("app"), synologyBeta: PlanRig.Pkg("dep", "1.1", beta: true));

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var dependency = Assert.Single(plan.Dependencies);
        Assert.True(dependency.IsBeta);
        Assert.Equal("1.1", dependency.Version);
        Assert.Equal(PlanVersionSource.OnlyCatalogEntry, dependency.VersionSource);
    }

    [Fact]
    public async Task Without_a_channel_a_stable_and_a_beta_entry_are_ambiguous()
    {
        using var rig = Rig("""[{"pkg":"dep"},{"pkg":"app"}]""", PlanRig.Pkg("dep", "1.0") + "," + PlanRig.Pkg("app"), synologyBeta: PlanRig.Pkg("dep", "1.1", beta: true));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.DependencyAmbiguous, ex.Issue);
        Assert.Equal("dep", ex.Subject);
    }

    [Fact]
    public async Task Two_feeds_offering_the_same_dependency_are_ambiguous()
    {
        using var rig = Rig(
            """[{"pkg":"dep","beta":false},{"pkg":"app","beta":false}]""", string.Empty,
            PlanRig.Pkg("dep", source: "others", link: "https://feed-a.example/dep.spk") + "," + PlanRig.Pkg("dep", source: "others", link: "https://feed-b.example/dep.spk")
            + "," + PlanRig.Pkg("app", source: "others"));

        var ex = await Refused(rig, PlanRig.Entry("app", source: "others"));

        Assert.Equal(PackageIssue.DependencyAmbiguous, ex.Issue);
    }

    [Fact]
    public async Task Synology_and_a_feed_offering_one_dependency_are_ambiguous_even_when_one_matches_the_target_origin()
    {
        // The old resolver preferred the target's origin; an origin is not a constraint DSM gave.
        using var rig = Rig(
            """[{"pkg":"dep","beta":false},{"pkg":"app","beta":false}]""", PlanRig.Pkg("dep"),
            PlanRig.Pkg("dep", source: "others") + "," + PlanRig.Pkg("app", source: "others"));

        var ex = await Refused(rig, PlanRig.Entry("app", source: "others"));

        Assert.Equal(PackageIssue.DependencyAmbiguous, ex.Issue);
    }

    [Fact]
    public async Task One_address_with_two_checksums_is_two_candidates()
    {
        using var rig = Rig(
            """[{"pkg":"dep","beta":false},{"pkg":"app","beta":false}]""",
            PlanRig.Pkg("dep") + "," + PlanRig.Pkg("dep", md5: "ffffffffffffffffffffffffffffffff") + "," + PlanRig.Pkg("app"));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.DependencyAmbiguous, ex.Issue);
    }

    [Fact]
    public async Task An_identical_entry_listed_twice_is_one_candidate_and_the_only_entry_is_used_when_no_version_is_named()
    {
        using var rig = Rig(
            """[{"pkg":"dep","beta":false},{"pkg":"app","beta":false}]""",
            PlanRig.Pkg("dep", "4.2") + "," + PlanRig.Pkg("dep", "4.2") + "," + PlanRig.Pkg("app"));

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        Assert.Equal(["dep", "app"], plan.Steps.Select(s => s.PackageId).ToArray());
        Assert.Equal("4.2", plan.Steps[0].Version);
        Assert.Equal(PlanVersionSource.OnlyCatalogEntry, plan.Steps[0].VersionSource);
        Assert.Same(plan.Target, plan.Steps[^1]);
    }

    [Fact]
    public async Task A_dependency_that_is_already_installed_is_not_changed_and_the_versions_are_named()
    {
        using var rig = Rig(
            """[{"pkg":"dep","version":"2.0","beta":false},{"pkg":"app"}]""", PlanRig.Pkg("dep", "2.0") + "," + PlanRig.Pkg("app"),
            installed: PlanRig.Installed("dep", "1.0"));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.DependencyInstalled, ex.Issue);
        Assert.Equal("dep name", ex.Subject);
        Assert.Equal("2.0", ex.Planned);
        Assert.Equal("1.0", ex.Found);
    }

    [Fact]
    public async Task A_dependency_older_than_the_installed_one_is_a_downgrade()
    {
        using var rig = Rig(
            """[{"pkg":"dep","beta":false},{"pkg":"app"}]""", PlanRig.Pkg("dep", "2.0") + "," + PlanRig.Pkg("app"),
            installed: PlanRig.Installed("dep", "3.0"));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.Downgrade, ex.Issue);
        Assert.Equal("2.0", ex.Planned);
        Assert.Equal("3.0", ex.Found);
    }

    [Fact]
    public async Task A_missing_dependency_and_one_that_needs_a_wizard_are_refused_as_before()
    {
        using (var rig = Rig("""[{"pkg":"dep"},{"pkg":"app"}]""", PlanRig.Pkg("app")))
        {
            Assert.Equal(PackageIssue.DependencyMissing, (await Refused(rig, PlanRig.Entry("app"))).Issue);
        }

        using (var rig = Rig("""[{"pkg":"dep"},{"pkg":"app"}]""", PlanRig.Pkg("dep", extra: ",\"licence\":{\"title\":\"Terms\"}") + "," + PlanRig.Pkg("app")))
        {
            Assert.Equal(PackageIssue.DependencyRequiresDsm, (await Refused(rig, PlanRig.Entry("app"))).Issue);
        }
    }

    [Fact]
    public async Task A_package_source_that_cannot_be_read_leaves_the_candidates_unknown()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages();
        rig.Nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? PlanRig.Envelope("{\"packages\":[" + PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app") + "]}")
            : """{"success":false,"error":{"code":407}}"""));

        var ex = await Refused(rig, PlanRig.Entry("app"));

        Assert.Equal(PackageIssue.CatalogIncomplete, ex.Issue);
    }
}

public sealed class PackageTargetStateTests
{
    private static PlanRig Rig(string queue = """[{"pkg":"app"}]""", params string[] installed) =>
        new PlanRig().Queue("{\"queue\":" + queue + "}").InstalledPackages(installed);

    private static async Task<PackageCenterException> Refused(PlanRig rig, PackageUpdate target, CatalogOperation operation)
    {
        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => rig.Service.PlanInstallationAsync(target, operation));
        Assert.Empty(rig.Mutations());
        return ex;
    }

    [Fact]
    public async Task An_install_of_a_package_installed_meanwhile_is_refused()
    {
        using var rig = Rig(installed: PlanRig.Installed("app", "0.9"));

        var ex = await Refused(rig, PlanRig.Entry("app"), CatalogOperation.Install);

        Assert.Equal(PackageIssue.TargetStateChanged, ex.Issue);
        Assert.Equal("0.9", ex.Found);
    }

    [Theory]
    [InlineData("2.0", "1.0")]
    [InlineData("2.0", "2.0")]
    [InlineData("1.0.0", "1.0.0-rc2")]
    public async Task An_update_that_is_not_newer_than_the_installed_version_is_a_downgrade(string installed, string offered)
    {
        using var rig = Rig(installed: PlanRig.Installed("app", installed));

        var ex = await Refused(rig, PlanRig.Entry("app", offered), CatalogOperation.Upgrade);

        Assert.Equal(PackageIssue.Downgrade, ex.Issue);
        Assert.Equal(offered, ex.Planned);
        Assert.Equal(installed, ex.Found);
    }

    [Theory]
    [InlineData(CatalogOperation.Upgrade)]
    [InlineData(CatalogOperation.RepairWithNewerVersion)]
    [InlineData(CatalogOperation.RepairSameVersion)]
    public async Task An_update_or_repair_of_a_package_that_is_not_installed_or_has_no_version_is_refused(CatalogOperation operation)
    {
        using (var rig = Rig())
        {
            Assert.Equal(PackageIssue.TargetStateChanged, (await Refused(rig, PlanRig.Entry("app", "2.0"), operation)).Issue);
        }

        using (var rig = Rig(installed: PlanRig.Installed("app", null)))
        {
            Assert.Equal(PackageIssue.TargetStateChanged, (await Refused(rig, PlanRig.Entry("app", "2.0"), operation)).Issue);
        }
    }

    [Fact]
    public async Task A_same_version_repair_needs_exactly_the_installed_version()
    {
        using (var rig = Rig(installed: PlanRig.Installed("app", "1.2", status: "broken")))
        {
            Assert.Equal(PackageIssue.Downgrade, (await Refused(rig, PlanRig.Entry("app", "1.1"), CatalogOperation.RepairSameVersion)).Issue);
        }

        using (var rig = Rig(installed: PlanRig.Installed("app", "1.2", status: "broken")))
        {
            Assert.Equal(PackageIssue.TargetStateChanged, (await Refused(rig, PlanRig.Entry("app", "1.3"), CatalogOperation.RepairSameVersion)).Issue);
        }

        using (var rig = Rig(installed: PlanRig.Installed("app", "1.2", status: "broken")))
        {
            var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", "1.2"), CatalogOperation.RepairSameVersion);
            Assert.Equal(CatalogOperation.RepairSameVersion, plan.Target.Action);
            Assert.Equal("1.2", plan.Target.InstalledVersion);
        }
    }

    [Fact]
    public async Task An_update_records_the_installed_version_it_replaces()
    {
        using var rig = Rig(installed: PlanRig.Installed("app", "1.0"));

        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", "1.1"), CatalogOperation.Upgrade);

        Assert.Equal(CatalogOperation.Upgrade, plan.Target.Action);
        Assert.Equal("1.0", plan.Target.InstalledVersion);
    }

    [Theory]
    [InlineData("ffffffffffffffffffffffffffffffff", null, false)]
    [InlineData(PlanRig.Md5, "https://mirror.example.org/app-1.0.spk", false)]
    [InlineData(PlanRig.Md5, null, true)]
    public async Task A_catalog_that_changed_the_approved_target_refuses_the_plan(string md5, string? link, bool gone)
    {
        var target = gone ? PlanRig.Pkg("other") : PlanRig.Pkg("app", md5: md5, link: link);
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + target);

        var ex = await Refused(rig, PlanRig.Entry("app"), CatalogOperation.Install);

        Assert.Equal(PackageIssue.SourceChanged, ex.Issue);
        Assert.Equal("1.0", ex.Planned);
    }

    [Fact]
    public async Task A_catalog_target_that_now_asks_for_a_licence_needs_dsm()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages()
            .Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app", extra: ",\"licence\":{\"title\":\"Terms\"}"));

        var ex = await Refused(rig, PlanRig.Entry("app"), CatalogOperation.Install);

        Assert.Equal(PackageIssue.RequiresDsmWizard, ex.Issue);
    }
}

public sealed class PackagePlanExecutionTests
{
    private static async Task<PackagePlanException> Stopped(Func<Task> run) => await Assert.ThrowsAsync<PackagePlanException>(run);

    [Fact]
    public async Task A_catalog_change_after_approval_changes_nothing_that_is_sent()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep","beta":false},{"pkg":"app","beta":false}]}""").InstalledPackages();
        var depVersion = "1.0";
        rig.Nas.OnFunc("SYNO.Core.Package.Server", "list", r => FakeNas.Json(r.Params["blloadothers"] == "false"
            ? PlanRig.Envelope("{\"packages\":[" + PlanRig.Pkg("dep", depVersion) + "," + PlanRig.Pkg("app") + "]}")
            : PlanRig.Envelope("{\"packages\":[]}")));
        rig.Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));
        var catalogReads = rig.Calls("SYNO.Core.Package.Server", "list").Count;

        depVersion = "2.0"; // the catalog moves on while the user reads the confirmation
        await rig.Service.ExecutePlanAsync(plan.Approve(runsAfterInstall: true));

        Assert.Equal(catalogReads, rig.Calls("SYNO.Core.Package.Server", "list").Count);
        var dep = rig.Calls("SYNO.Core.Package.Installation", "install")[0];
        Assert.Equal("\"" + PlanRig.Link("dep", "1.0", "syno") + "\"", dep.Params["url"]);
    }

    [Theory]
    [InlineData("0.9", "0.9")]
    [InlineData(null, null)]
    [InlineData("1.0 ", null)] // trailing space only: the same version
    public async Task A_prepared_package_that_is_not_the_approved_version_is_neither_installed_nor_deleted(string? prepared, string? found)
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app","beta":false}]}""").InstalledPackages()
            .Pipeline(PlanRig.Meta("app", prepared)).Compound(PlanRig.CompoundOk);
        var run = rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, runsAfterInstall: true);

        if (prepared == "1.0 ")
        {
            await run;
            Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));
            return;
        }

        var ex = await Stopped(() => run);

        var cause = Assert.IsType<PackageCenterException>(ex.InnerException);
        Assert.Equal(PackageIssue.DownloadMismatch, cause.Issue);
        Assert.Equal("1.0", cause.Planned);
        Assert.Equal(found, cause.Found);
        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task A_prepared_package_of_another_id_is_neither_installed_nor_deleted()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("intruder", "1.0")).Compound(PlanRig.CompoundOk);

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        var cause = Assert.IsType<PackageCenterException>(ex.InnerException);
        Assert.Equal(PackageIssue.DownloadMismatch, cause.Issue);
        Assert.Equal("intruder 1.0", cause.Found);
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task A_prepared_package_that_now_asks_for_a_licence_or_wizard_is_not_installed()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages()
            .Pipeline(PlanRig.Meta("app", "1.0", extra: ",\"install_pages\":[{\"step\":1}]")).Compound(PlanRig.CompoundOk);

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageIssue.RequiresDsmWizard, Assert.IsType<PackageCenterException>(ex.InnerException).Issue);
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Theory]
    [InlineData(CatalogOperation.Install, "installed")]
    [InlineData(CatalogOperation.Upgrade, "non_installed")]
    public async Task A_prepared_package_whose_installed_state_does_not_fit_the_action_is_not_installed(CatalogOperation operation, string status)
    {
        var installed = operation == CatalogOperation.Install ? [] : new[] { PlanRig.Installed("app", "0.5") };
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(installed)
            .Pipeline(PlanRig.Meta("app", "1.0", status)).Compound(PlanRig.CompoundOk);

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), operation, true));

        Assert.Equal(PackageIssue.TargetStateChanged, Assert.IsType<PackageCenterException>(ex.InnerException).Issue);
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
    }

    [Theory]
    [InlineData(CatalogOperation.Install, "non_installed")]
    [InlineData(CatalogOperation.Upgrade, "installed")]
    [InlineData(CatalogOperation.Upgrade, "running")]
    public async Task The_measured_states_before_an_install_and_an_upgrade_are_accepted(CatalogOperation operation, string status)
    {
        var installed = operation == CatalogOperation.Install ? [] : new[] { PlanRig.Installed("app", "0.5") };
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(installed)
            .Pipeline(PlanRig.Meta("app", "1.0", status)).Compound(PlanRig.CompoundOk);

        await rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), operation, true);

        Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task An_installation_cancelled_after_it_was_sent_leaves_the_file_in_place()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0"));
        rig.Nas.OnAsync("SYNO.Entry.Request", "request", async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return FakeNas.Json("{}");
        });
        using var cts = new CancellationTokenSource();

        var run = rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true, null, cts.Token);
        await PlanRig.WaitUntil(() => rig.Calls("SYNO.Entry.Request", "request").Count == 1);
        cts.Cancel();
        var ex = await Assert.ThrowsAnyAsync<Exception>(() => run);

        Assert.True(DsmException.IsCancellation(ex));          // nothing of the plan finished: a plain cancellation
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Theory]
    [InlineData("""{"has_fail":false,"result":[{"success":true},{"success":true}]}""")]
    [InlineData("""{"has_fail":false,"result":[{"success":true},{"success":false},{"success":true}]}""")]
    [InlineData("""{"has_fail":true,"result":[{"success":true},{"success":true},{"success":true}]}""")]
    [InlineData("""{"result":[{"success":true},{"success":true},{"success":"maybe"}]}""")]
    public async Task An_installation_answer_that_does_not_prove_its_end_is_unknown_and_leaves_the_file(string answer)
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0")).Compound(PlanRig.Envelope(answer));

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.OutcomeUnknown, ex.InterruptedState);
        Assert.Equal(DsmErrorKind.InvalidResponse, Assert.IsType<DsmException>(ex.InnerException).Kind);
        Assert.Single(rig.Calls("SYNO.Entry.Request", "request"));     // single attempt
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task An_installation_refused_with_a_DSM_code_ended_and_its_own_file_is_cleaned()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "1.0"))
            .Compound(PlanRig.Envelope("""{"has_fail":true,"result":[{"success":true},{"success":false,"error":{"code":4501}}]}"""));

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Equal(4501, Assert.IsType<DsmException>(ex.InnerException).Code);
        Assert.Equal("\"/var/packages/@download/app.spk\"", Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "delete")).Params["path"]);
    }

    [Fact]
    public async Task A_refused_start_proves_nothing_was_applied()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        rig.Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        rig.Nas.On("SYNO.Core.Package.Installation", "install", """{"success":false,"error":{"code":4502}}""");

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "status"));
    }

    [Fact]
    public async Task A_lost_start_answer_is_never_repeated()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        rig.Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "install", _ => throw new HttpRequestException("connection reset"));

        var ex = await Stopped(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageStepState.OutcomeUnknown, ex.InterruptedState);
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "status"));
    }

    [Fact]
    public async Task A_failure_after_an_installed_dependency_reports_both_and_undoes_nothing()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"))
            .Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0"))
            .Compound(PlanRig.CompoundOk, PlanRig.Envelope("""{"has_fail":true,"result":[{"success":true},{"success":false,"error":{"code":4501}}]}"""));
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var ex = await Stopped(() => rig.Service.ExecutePlanAsync(plan.Approve(true)));

        Assert.Equal(["dep"], ex.Completed.Select(s => s.PackageId).ToArray());
        Assert.Same(plan.Target, ex.Interrupted);
        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Empty(ex.NotStarted);
        Assert.False(ex.WasCancelled);
        Assert.Equal(["dep", "app"], rig.Started().ToArray());
        Assert.Empty(rig.Calls("SYNO.Core.Package.Uninstallation", "uninstall"));
    }

    [Fact]
    public async Task A_failed_dependency_stops_the_plan_before_the_target_starts()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));
        rig.Nas.On("SYNO.Core.Package.Installation", "status", PlanRig.Envelope("""{"finished":true,"success":false}""")); // queued first: answers the first poll
        rig.Pipeline(PlanRig.Meta("dep", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var ex = await Stopped(() => rig.Service.ExecutePlanAsync(plan.Approve(true)));

        Assert.Empty(ex.Completed);
        Assert.Equal("dep", ex.Interrupted.PackageId);
        Assert.Equal(PackageStepState.NotInstalled, ex.InterruptedState);
        Assert.Equal(["app"], ex.NotStarted.Select(s => s.PackageId).ToArray());
        Assert.Equal(["dep"], rig.Started().ToArray());
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
    }

    [Fact]
    public async Task A_cancellation_between_steps_reports_the_installed_steps_and_sends_nothing_more()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));
        using var cts = new CancellationTokenSource();
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "delete", _ =>
        {
            cts.Cancel(); // the user presses "Anuluj" while the first step's file is being removed (queued first: the first delete)
            return FakeNas.Json("""{"success":true}""");
        });
        rig.Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var ex = await Stopped(() => rig.Service.ExecutePlanAsync(plan.Approve(true), null, cts.Token));

        Assert.True(ex.WasCancelled);
        Assert.Equal(["dep"], ex.Completed.Select(s => s.PackageId).ToArray());
        Assert.Equal("app", ex.Interrupted.PackageId);
        Assert.Equal(PackageStepState.NotStarted, ex.InterruptedState);
        Assert.Equal(["dep"], rig.Started().ToArray());
    }

    [Fact]
    public async Task A_cancellation_before_any_step_finished_stays_a_plain_cancellation()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));
        using var cts = new CancellationTokenSource();
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "status", _ =>
        {
            cts.Cancel(); // queued first: the first poll
            return FakeNas.Json(PlanRig.Envelope("""{"finished":false}"""));
        });
        rig.Pipeline(PlanRig.Meta("dep", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => rig.Service.ExecutePlanAsync(plan.Approve(true), null, cts.Token));

        Assert.True(DsmException.IsCancellation(ex));
        Assert.IsNotType<PackagePlanException>(ex);
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation.Download", "check"));
        Assert.Empty(rig.Calls("SYNO.Entry.Request", "request"));
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "delete"));
    }

    [Fact]
    public async Task A_one_call_install_refuses_a_plan_with_dependencies_before_any_change()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"))
            .Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);

        var ex = await Assert.ThrowsAsync<PackageCenterException>(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(PackageIssue.DependenciesNeedReview, ex.Issue);
        Assert.Empty(rig.Mutations());
    }

    [Fact]
    public async Task Only_a_new_installation_can_be_approved_without_starting_and_dependencies_always_start()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"))
            .Pipeline(PlanRig.Meta("dep", "1.0"), PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        await rig.Service.ExecutePlanAsync(plan.Approve(runsAfterInstall: false));

        var compounds = rig.Calls("SYNO.Entry.Request", "request").Select(r => JsonDocument.Parse(r.Params["compound"]).RootElement[1].GetProperty("installrunpackage").GetBoolean()).ToArray();
        Assert.Equal([true, false], compounds);

        using var upgrade = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(PlanRig.Installed("app", "0.9"));
        var upgradePlan = await upgrade.Service.PlanInstallationAsync(PlanRig.Entry("app"), CatalogOperation.Upgrade);
        Assert.Throws<ArgumentException>(() => upgradePlan.Approve(runsAfterInstall: false));
    }

    [Fact]
    public async Task A_plan_runs_only_against_the_NAS_it_was_made_for()
    {
        using var planned = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages();
        using var other = new PlanRig().Pipeline(PlanRig.Meta("app", "1.0")).Compound(PlanRig.CompoundOk);
        var plan = await planned.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        await Assert.ThrowsAsync<ArgumentException>(() => other.Service.ExecutePlanAsync(plan.Approve(true)));

        Assert.Equal(planned.Endpoint, plan.Endpoint);
        Assert.Empty(other.Nas.Requests);
    }

    [Fact]
    public async Task A_plan_cannot_be_changed_after_it_was_made()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"dep"},{"pkg":"app"}]}""").InstalledPackages().Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("app"));
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));

        var steps = Assert.IsAssignableFrom<IList<PackagePlanNode>>(plan.Steps);
        Assert.True(steps.IsReadOnly);
        Assert.Throws<NotSupportedException>(() => steps[0] = plan.Target);
        Assert.Throws<NotSupportedException>(() => steps.RemoveAt(0));
    }

    [Fact]
    public async Task A_same_version_repair_sends_upgrade_with_the_install_download_operation()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(PlanRig.Installed("app", "1.0", status: "broken"))
            .Pipeline(PlanRig.Meta("app", "1.0", "broken")).Compound(PlanRig.CompoundOk);

        await rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.RepairSameVersion, true);

        var start = Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "upgrade"));
        Assert.Equal("\"install\"", start.Params["operation"]);
        Assert.Equal("false", Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "check")).Params["blupgrade"]);
        Assert.Equal("upgrade", JsonDocument.Parse(rig.Calls("SYNO.Entry.Request", "request")[0].Params["compound"]).RootElement[1].GetProperty("method").GetString());
    }
}

public sealed class PackageStagingTests
{
    [Fact]
    public async Task A_second_operation_on_a_package_being_staged_is_refused_before_any_request()
    {
        var shared = new PackageStagingRegistry();
        using var rig = new PlanRig(shared).InstalledPackages().Catalog(PlanRig.Pkg("app") + "," + PlanRig.Pkg("other"));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "get_queue", r => FakeNas.Json(r.Params["pkgs"].Contains("\"other\"", StringComparison.Ordinal)
            ? PlanRig.Envelope("""{"queue":[{"pkg":"app"},{"pkg":"other"}]}""")
            : PlanRig.Envelope("""{"queue":[{"pkg":"app"}]}""")));
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Nas.OnAsync("SYNO.Core.Package.Installation", "status", async (_, _) =>
        {
            await release.Task; // the only status route: every poll waits until the test releases it
            return FakeNas.Json(PlanRig.Envelope("""{"finished":true,"success":true}"""));
        });
        rig.Nas.On("SYNO.Core.Package.Installation", "check", """{"success":true}""");
        rig.Nas.On("SYNO.Core.Package.Installation", "install", PlanRig.Envelope("""{"taskid":"task1"}"""));
        rig.Nas.On("SYNO.Core.Package.Installation.Download", "check", PlanRig.Envelope(PlanRig.Meta("app", "1.0")));
        rig.Nas.On("SYNO.Core.Package.Installation", "delete", """{"success":true}""");
        rig.Compound(PlanRig.CompoundOk);
        var otherWindow = rig.NewService();
        var first = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));
        var second = await otherWindow.PlanInstallationAsync(PlanRig.Entry("app"));
        var dependent = await otherWindow.PlanInstallationAsync(PlanRig.Entry("other"));

        var running = rig.Service.ExecutePlanAsync(first.Approve(true));
        await PlanRig.WaitUntil(() => rig.Calls("SYNO.Core.Package.Installation", "status").Count == 1);
        var before = rig.Nas.Requests.Count;
        var limit = TimeSpan.FromSeconds(10); // a missing guard would block in the held status poll instead of failing fast
        var busy = await Assert.ThrowsAsync<PackageCenterException>(() => otherWindow.ExecutePlanAsync(second.Approve(true)).WaitAsync(limit));
        var busyAsDependency = await Assert.ThrowsAsync<PackageCenterException>(() => otherWindow.ExecutePlanAsync(dependent.Approve(true)).WaitAsync(limit));
        var sentWhileBusy = rig.Nas.Requests.Count - before;
        release.SetResult();
        await running.WaitAsync(limit);

        Assert.Equal(PackageIssue.PackageBusy, busy.Issue);
        Assert.Equal("app name", busy.Subject);
        Assert.Equal(PackageIssue.PackageBusy, busyAsDependency.Issue);
        Assert.Equal(0, sentWhileBusy);
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "install"));

        // The reservation ended with the first plan: the same package can be staged again.
        await otherWindow.ExecutePlanAsync(second.Approve(true));
        Assert.Equal(2, rig.Calls("SYNO.Core.Package.Installation", "install").Count);
        Assert.False(shared.IsReserved(rig.Endpoint, "app"));
    }

    [Fact]
    public async Task The_reservation_also_ends_when_a_plan_fails()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "0.1")).Compound(PlanRig.CompoundOk);

        await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.False(rig.Staging.IsReserved(rig.Endpoint, "app"));
    }

    [Fact]
    public void Reservations_are_per_NAS_and_ignore_the_case_of_the_id()
    {
        var registry = new PackageStagingRegistry();
        var a = new DsmEndpoint(true, "nas-a.example", 5001);
        var b = new DsmEndpoint(true, "nas-b.example", 5001);

        using var first = registry.TryReserve(a, ["App"], out _);
        using var elsewhere = registry.TryReserve(b, ["app"], out _);
        var again = registry.TryReserve(a, ["other", "APP"], out var busy);

        Assert.NotNull(first);
        Assert.NotNull(elsewhere);
        Assert.Null(again);
        Assert.Equal("app", busy);
        Assert.False(registry.IsReserved(a, "other")); // all or nothing
    }
}

public sealed class PackageBatchTests
{
    [Fact]
    public async Task Update_each_runs_exactly_the_listed_entries_skips_one_that_needs_dependencies_and_goes_on_after_a_failure()
    {
        using var rig = new PlanRig().InstalledPackages(PlanRig.Installed("a", "1.0"), PlanRig.Installed("b", "1.0"), PlanRig.Installed("c", "5.0"), PlanRig.Installed("d", "1.0"))
            .Catalog(PlanRig.Pkg("dep") + "," + PlanRig.Pkg("b", "2.0"));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "get_queue", r =>
        {
            var pkg = JsonDocument.Parse(r.Params["pkgs"]).RootElement[0].GetProperty("pkg").GetString();
            return FakeNas.Json(pkg == "b"
                ? PlanRig.Envelope("""{"queue":[{"pkg":"dep"},{"pkg":"b"}]}""")
                : PlanRig.Envelope("{\"queue\":[{\"pkg\":\"" + pkg + "\"}]}"));
        });
        rig.Pipeline(PlanRig.Meta("a", "2.0", "installed"), PlanRig.Meta("d", "2.0", "installed")).Compound(PlanRig.CompoundOk);
        var updates = new[] { PlanRig.Entry("a", "2.0"), PlanRig.Entry("b", "2.0"), PlanRig.Entry("c", "4.0"), PlanRig.Entry("d", "2.0") };
        var progress = new List<PackageBatchProgress>();

        var result = await rig.Service.UpdateEachAsync(updates, new Relay<PackageBatchProgress>(progress.Add));

        Assert.Equal(
            [PackageBatchState.Updated, PackageBatchState.NeedsReview, PackageBatchState.Failed, PackageBatchState.Updated],
            result.Items.Select(i => i.State).ToArray());
        Assert.False(result.WasCancelled);
        Assert.Equal(2, result.UpdatedCount);
        Assert.Equal(PackageIssue.Downgrade, Assert.IsType<PackageCenterException>(result.Items[2].Error).Issue);
        Assert.Equal(PackageIssue.DependenciesNeedReview, Assert.IsType<PackageCenterException>(result.Items[1].Error).Issue);
        Assert.Equal(["a", "d"], rig.Started().ToArray());
        Assert.Equal(
            ["\"" + PlanRig.Link("a", "2.0", "syno") + "\"", "\"" + PlanRig.Link("d", "2.0", "syno") + "\""],
            rig.Calls("SYNO.Core.Package.Installation", "upgrade").Select(r => r.Params["url"]).ToArray());
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "install"));
        Assert.Equal([1, 2, 3, 4], progress.Where(p => p.Step is null).Select(p => p.Index).ToArray());
    }

    [Fact]
    public async Task Update_each_stops_at_a_cancellation_and_reports_the_rest_as_not_started()
    {
        using var rig = new PlanRig().InstalledPackages(PlanRig.Installed("a", "1.0"), PlanRig.Installed("b", "1.0"));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "get_queue", r =>
            FakeNas.Json(PlanRig.Envelope("{\"queue\":[{\"pkg\":\"" + JsonDocument.Parse(r.Params["pkgs"]).RootElement[0].GetProperty("pkg").GetString() + "\"}]}")));
        using var cts = new CancellationTokenSource();
        rig.Nas.OnFunc("SYNO.Core.Package.Installation", "status", _ =>
        {
            cts.Cancel(); // queued first: the first poll of "a"
            return FakeNas.Json(PlanRig.Envelope("""{"finished":false}"""));
        });
        rig.Pipeline(PlanRig.Meta("a", "2.0")).Compound(PlanRig.CompoundOk);

        var result = await rig.Service.UpdateEachAsync([PlanRig.Entry("a", "2.0"), PlanRig.Entry("b", "2.0")], null, cts.Token);

        Assert.True(result.WasCancelled);
        Assert.Equal([PackageBatchState.Cancelled, PackageBatchState.NotStarted], result.Items.Select(i => i.State).ToArray());
        Assert.Equal(["a"], rig.Started().ToArray());
        Assert.Single(rig.Calls("SYNO.Core.Package.Installation", "get_queue"));
    }

    private sealed class Relay<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}

public sealed class PackageRepairTargetTests
{
    private static PackageInfo Installed(string? version, bool beta = false) =>
        new("app", "App", version, "broken", false, true, false, string.Empty, null, null, null, beta, null, [], null, null);

    [Fact]
    public void A_same_version_repair_uses_only_the_official_entry_of_the_installed_version_and_channel()
    {
        var exact = PlanRig.Entry("app", "1.2");
        var catalog = new[]
        {
            PlanRig.Entry("app", "1.1"), PlanRig.Entry("app", "1.2", beta: true, link: "https://global.download.synology.com/app-1.2-beta.spk"),
            exact, PlanRig.Entry("app", "1.2", source: "others"), PlanRig.Entry("app", "1.3"),
        };

        var target = PackageTargets.ForRepair(Installed("1.2"), catalog, update: null);

        Assert.NotNull(target);
        Assert.Same(exact, target!.Value.Entry);
        Assert.Equal(CatalogOperation.RepairSameVersion, target.Value.Operation);
        Assert.Equal(PackageOrigin.Synology, target.Value.Entry.Origin);
        Assert.False(target.Value.Entry.IsBeta);

        var beta = PackageTargets.ForRepair(Installed("1.2", beta: true), catalog, update: null);
        Assert.True(beta!.Value.Entry.IsBeta);
    }

    [Fact]
    public void Without_an_exact_official_entry_no_repair_is_offered()
    {
        Assert.Null(PackageTargets.ForRepair(Installed("1.2"), [PlanRig.Entry("app", "1.1"), PlanRig.Entry("app", "1.3")], null));
        Assert.Null(PackageTargets.ForRepair(Installed(null), [PlanRig.Entry("app", "1.2")], null));
        Assert.Null(PackageTargets.ForRepair(Installed("1.2"), [PlanRig.Entry("app", "1.2", source: "others")], null));
        Assert.Null(PackageTargets.ForRepair(
            Installed("1.2"), [PlanRig.Entry("app", "1.2"), PlanRig.Entry("app", "1.2", link: "https://mirror.synology.example/app.spk")], null));
    }

    [Fact]
    public void A_repair_with_a_newer_version_uses_the_update_that_is_shown()
    {
        var update = PlanRig.Entry("app", "1.3");

        var target = PackageTargets.ForRepair(Installed("1.2"), [PlanRig.Entry("app", "1.2")], update);

        Assert.Same(update, target!.Value.Entry);
        Assert.Equal(CatalogOperation.RepairWithNewerVersion, target.Value.Operation);
        Assert.Null(PackageTargets.ForRepair(Installed("1.2"), [], PlanRig.Entry("app", "1.3", source: "others")));
        Assert.Null(PackageTargets.ForRepair(Installed("1.2"), [], PlanRig.Entry("app", "1.2")));
    }
}

/// <summary>What the confirmation shows equals what is sent; texts in Polish and English. The process-wide language is switched here.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class PackagePlanTextTests
{
    private static T InLanguage<T>(string code, Func<T> work)
    {
        try
        {
            Strings.SetLanguage(code);
            return work();
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    [Fact]
    public async Task Every_step_line_names_what_its_requests_carry_and_the_requests_follow_the_plan_order()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"drv","version":"1.5-8","beta":false},{"pkg":"ffmpeg8","beta":false}]}""").InstalledPackages()
            .Catalog(string.Empty, PlanRig.Pkg("drv", "1.5-8", source: "others") + "," + PlanRig.Pkg("drv", "1.4-2", source: "others") + "," + PlanRig.Pkg("ffmpeg8", "8.1.2-3", source: "others"))
            .Pipeline(PlanRig.Meta("drv", "1.5-8"), PlanRig.Meta("ffmpeg8", "8.1.2-3")).Compound(PlanRig.CompoundOk);
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("ffmpeg8", "8.1.2-3", source: "others"));
        var polish = InLanguage("pl", () => plan.Steps.Select(Strings.PkgPlanLine).ToList());
        var english = InLanguage("en", () => plan.Steps.Select(Strings.PkgPlanLine).ToList());

        await rig.Service.ExecutePlanAsync(plan.Approve(true));

        var starts = rig.Calls("SYNO.Core.Package.Installation", "install");
        var checks = rig.Calls("SYNO.Core.Package.Installation", "check");
        Assert.Equal(plan.Steps.Count, starts.Count);
        for (var i = 0; i < plan.Steps.Count; i++)
        {
            var step = plan.Steps[i];
            var start = starts[i];
            Assert.Equal(JsonSerializer.Serialize(step.PackageId), start.Params["name"]);
            Assert.Equal(JsonSerializer.Serialize(step.DownloadUrl.AbsoluteUri), start.Params["url"]);
            Assert.Equal(JsonSerializer.Serialize(step.Checksum), start.Params["checksum"]);
            Assert.Equal(step.FileSize.ToString(System.Globalization.CultureInfo.InvariantCulture), start.Params["filesize"]);
            Assert.Equal(step.IsBeta ? "true" : "false", start.Params["beta"]);
            Assert.Equal(step.Origin == PackageOrigin.Synology ? "true" : "false", start.Params["is_syno"]);
            Assert.Equal("\"install\"", start.Params["operation"]);
            Assert.Equal(JsonSerializer.Serialize(step.Version), checks[i].Params["ver"]);
            foreach (var line in new[] { polish[i], english[i] })
            {
                Assert.StartsWith(step.DisplayName + " " + step.Version + ":", line);
                Assert.Contains(step.DownloadUrl.Host, line);
            }
        }

        Assert.Contains("kanał stabilny", polish[0]);
        Assert.Contains("Społeczność (packages.example.org)", polish[0]);
        Assert.Contains("pakiet wymagany", polish[0]);
        Assert.Contains("wersję wskazał DSM", polish[0]);
        Assert.Contains("stable channel", english[1]);
        Assert.Contains("will be installed", english[1]);
        Assert.Equal("""[{"pkg":"ffmpeg8","operation":"install","version":"8.1.2-3","beta":false}]""", rig.Calls("SYNO.Core.Package.Installation", "get_queue").Single().Params["pkgs"]);
    }

    [Fact]
    public async Task An_update_line_names_the_installed_version_and_a_repair_line_says_what_it_does()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(PlanRig.Installed("app", "1.0"));
        var update = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app", "1.1", beta: true), CatalogOperation.Upgrade);

        Assert.Equal(
            // The line now also ends with the signature policy its request carries.
            "app name 1.1: aktualizacja z wersji 1.0; kanał beta; źródło: Synology (global.download.synology.com); rozmiar 2 kB; kontrola podpisu kodu przez DSM: żądana",
            InLanguage("pl", () => Strings.PkgPlanLine(update.Target)));
        Assert.StartsWith("app name 1.1: update from version 1.0; beta channel; source: Synology (global.download.synology.com); size ", InLanguage("en", () => Strings.PkgPlanLine(update.Target)));

        using var repair = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages(PlanRig.Installed("app", "1.0", status: "broken"));
        var same = await repair.Service.PlanInstallationAsync(PlanRig.Entry("app", "1.0"), CatalogOperation.RepairSameVersion);
        Assert.Contains("ta sama wersja zostanie zainstalowana ponownie", InLanguage("pl", () => Strings.PkgPlanLine(same.Target)));
        Assert.Contains("the same version is installed again", InLanguage("en", () => Strings.PkgPlanLine(same.Target)));
    }

    [Fact]
    public void Every_package_issue_has_its_own_text_in_both_languages()
    {
        var fallbackPl = InLanguage("pl", () => Strings.PkgIssue(new PackageCenterException(PackageIssue.Unsafe)));
        var fallbackEn = InLanguage("en", () => Strings.PkgIssue(new PackageCenterException(PackageIssue.Unsafe)));
        foreach (var issue in Enum.GetValues<PackageIssue>().Where(i => i != PackageIssue.Unsafe))
        {
            var ex = new PackageCenterException(issue, "Pkg") { Planned = "2.0", Found = "1.0", PlannedBeta = false };
            var pl = InLanguage("pl", () => Strings.PkgIssue(ex));
            var en = InLanguage("en", () => Strings.PkgIssue(ex));
            Assert.NotEqual(fallbackPl, pl);
            Assert.NotEqual(fallbackEn, en);
            Assert.NotEqual(pl, en);
        }
    }

    [Fact]
    public void Refusals_name_the_versions_and_what_to_do()
    {
        var mismatch = new PackageCenterException(PackageIssue.DownloadMismatch, "FFmpeg 8") { Planned = "8.1.2-3", Found = "8.0.1-1" };
        var pl = InLanguage("pl", () => Strings.PkgIssue(mismatch));
        var en = InLanguage("en", () => Strings.PkgIssue(mismatch));
        Assert.Contains("8.1.2-3", pl);
        Assert.Contains("8.0.1-1", pl);
        Assert.Contains("Niczego nie zainstalowano", pl);
        Assert.Contains("Centrum pakietów DSM", pl);
        Assert.Contains("left untouched", en);

        var operation = new PackageCenterException(PackageIssue.QueueUnsupportedOperation, "dep") { Found = "uninstall" };
        Assert.Contains("„uninstall”", InLanguage("pl", () => Strings.PkgIssue(operation)));
        var installed = new PackageCenterException(PackageIssue.DependencyInstalled, "dep") { Planned = "2.0", Found = "1.0" };
        Assert.Contains("installed version: 1.0, version in the plan: 2.0", InLanguage("en", () => Strings.PkgIssue(installed)));
    }

    [Fact]
    public async Task A_plan_that_stopped_part_way_names_installed_interrupted_and_not_started_steps()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"d1"},{"pkg":"d2"},{"pkg":"app"}]}""").InstalledPackages()
            .Catalog(PlanRig.Pkg("d1") + "," + PlanRig.Pkg("d2") + "," + PlanRig.Pkg("app"))
            .Pipeline(PlanRig.Meta("d1", "1.0"), PlanRig.Meta("d2", "1.0")).Compound(PlanRig.CompoundOk, PlanRig.Envelope("""{"has_fail":false,"result":[{"success":true}]}"""));
        var plan = await rig.Service.PlanInstallationAsync(PlanRig.Entry("app"));
        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.ExecutePlanAsync(plan.Approve(true)));

        var pl = InLanguage("pl", () => Strings.PkgError(ex));
        var en = InLanguage("en", () => Strings.PkgError(ex));

        Assert.Contains("Zainstalowano: d1 name 1.0.", pl);
        Assert.Contains("Wynik dla pakietu d2 name 1.0 jest nieznany", pl);
        Assert.Contains("Nie rozpoczęto: app name 1.0.", pl);
        Assert.Contains("Zainstalowane pakiety zostają na NAS-ie.", pl); // nothing is undone
        Assert.Contains("The installed packages stay on the NAS.", en);
        Assert.Contains("Installed: d1 name 1.0.", en);
        Assert.Contains("Not started: app name 1.0.", en);
    }

    [Fact]
    public async Task A_one_step_refusal_keeps_its_plain_reason()
    {
        using var rig = new PlanRig().Queue("""{"queue":[{"pkg":"app"}]}""").InstalledPackages().Pipeline(PlanRig.Meta("app", "0.9")).Compound(PlanRig.CompoundOk);
        var ex = await Assert.ThrowsAsync<PackagePlanException>(() => rig.Service.InstallFromCatalogAsync(PlanRig.Entry("app"), CatalogOperation.Install, true));

        Assert.Equal(
            InLanguage("pl", () => Strings.PkgIssue((PackageCenterException)ex.InnerException!)),
            InLanguage("pl", () => Strings.PkgError(ex)));
    }

    [Fact]
    public void The_batch_summary_names_every_outcome()
    {
        var a = PlanRig.Entry("a", "2.0");
        var b = PlanRig.Entry("b", "2.0");
        var c = PlanRig.Entry("c", "2.0");
        var d = PlanRig.Entry("d", "2.0");
        var e = PlanRig.Entry("e", "2.0");
        var result = new PackageBatchResult(
            [
                new(a, PackageBatchState.Updated, null),
                new(b, PackageBatchState.NeedsReview, new PackageCenterException(PackageIssue.DependenciesNeedReview, "b name")),
                new(c, PackageBatchState.Failed, new PackageCenterException(PackageIssue.Downgrade, "c name") { Planned = "2.0", Found = "3.0" }),
                new(d, PackageBatchState.Cancelled, new OperationCanceledException()),
                new(e, PackageBatchState.NotStarted, null),
            ],
            WasCancelled: true);

        var pl = InLanguage("pl", () => Strings.PkgBatchSummary(result));
        var en = InLanguage("en", () => Strings.PkgBatchSummary(result));

        Assert.StartsWith("Zaktualizowano pakiety: 1.", pl);
        Assert.Contains("b name 2.0", pl);
        Assert.Contains("c name 2.0: Wersja 2.0 pakietu c name nie jest nowsza od zainstalowanej 3.0", pl);
        Assert.Contains("Zatrzymano na Twoje żądanie: d name 2.0", pl);
        Assert.Contains("Nie rozpoczęto: e name 2.0.", pl);
        Assert.Contains("Skipped because they need additional packages", en);
        Assert.DoesNotContain("a name", pl);
    }
}
