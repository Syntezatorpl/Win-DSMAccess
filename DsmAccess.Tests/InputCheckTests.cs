using System.Net;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.UsbCopy;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// The local input checks of Core. Each rule is a fact that does not depend on a measurement of DSM (a separator in
/// a name, an address outside its own subnet, a value without a key) and is enforced twice: next to the field by the form and, for callers that
/// bypass the form, by the service before any request is sent. Nothing here trims a value or rewrites a path.
/// </summary>
public sealed class InputCheckTests
{
    private static (FakeNas Nas, DsmTransport Transport) Setup(params string[] apis) => AdminWriteFixture.Setup(apis);

    private static ContainerDraft Draft(IReadOnlyList<PortBinding>? ports = null, IReadOnlyList<VolumeBinding>? volumes = null, IReadOnlyList<EnvironmentVariable>? env = null,
        string name = "web", string image = "nginx:latest") =>
        new(name, image, "", false, false, 512, ports ?? [], volumes ?? [], env ?? []);

    private static string[] Issues(ContainerDraft draft) => ContainerDraftChecks.Check(draft).Select(p => p.Key + ":" + p.Issue).ToArray();

    // ------------------------------------------------------------ names

    [Theory]
    [InlineData("Photos", RemoteNameKind.ShareName, null)]
    [InlineData("My Photos 2026", RemoteNameKind.FolderName, null)]
    [InlineData("zażółć gęślą jaźń", RemoteNameKind.FolderName, null)]
    [InlineData(" padded ", RemoteNameKind.FolderName, null)]              // judged as typed: the form trims before it asks
    [InlineData("a.b", RemoteNameKind.ShareName, null)]
    [InlineData("...", RemoteNameKind.FolderName, null)]
    [InlineData("", RemoteNameKind.FolderName, InputIssue.NameMissing)]
    [InlineData("   ", RemoteNameKind.ShareName, InputIssue.NameMissing)]
    [InlineData(null, RemoteNameKind.ShareName, InputIssue.NameMissing)]
    [InlineData("a/b", RemoteNameKind.FolderName, InputIssue.NameHasSeparator)]
    [InlineData("/a", RemoteNameKind.ShareName, InputIssue.NameHasSeparator)]
    [InlineData("a\\b", RemoteNameKind.ShareName, InputIssue.NameHasSeparator)]
    [InlineData("a\\b", RemoteNameKind.FolderName, null)]                  // a backslash is only certain to be wrong in a share name
    [InlineData("a\nb", RemoteNameKind.FolderName, InputIssue.NameHasControlCharacter)]
    [InlineData("a\tb", RemoteNameKind.ShareName, InputIssue.NameHasControlCharacter)]
    [InlineData(".", RemoteNameKind.FolderName, InputIssue.NameIsDotEntry)]
    [InlineData("..", RemoteNameKind.ShareName, InputIssue.NameIsDotEntry)]
    public void A_name_is_refused_only_for_a_fact_that_cannot_be_otherwise(string? name, RemoteNameKind kind, InputIssue? expected)
    {
        var problem = RemoteNames.Check(name, kind);

        Assert.Equal(expected, problem?.Issue);
        Assert.Equal(expected is null ? null : "name", problem?.Key);
    }

    [Fact]
    public async Task A_folder_name_with_a_separator_or_a_dot_entry_is_refused_before_a_request_and_a_good_one_goes_out_as_typed()
    {
        var (nas, transport) = Setup();
        nas.Apis["SYNO.FileStation.CreateFolder"] = new FakeApi("entry.cgi", 1, 2);
        nas.Apis["SYNO.FileStation.Rename"] = new FakeApi("entry.cgi", 1, 2);
        nas.On("SYNO.FileStation.CreateFolder", "create", """{"success":true,"data":{"folders":[]}}""");
        nas.On("SYNO.FileStation.Rename", "rename", """{"success":true,"data":{"files":[]}}""");
        using var _ = transport;
        var service = new FileStationService(transport);

        foreach (var bad in new[] { "b/c", "..", "", "x\ry" })
        {
            var ex = await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateFolderAsync("/vol/a", bad));
            Assert.Equal("name", Assert.Single(ex.Problems).Key);
            await Assert.ThrowsAsync<InvalidInputException>(() => service.RenameAsync("/vol/a/x", bad));
        }

        Assert.Empty(nas.For("SYNO.FileStation.CreateFolder", "create"));
        Assert.Empty(nas.For("SYNO.FileStation.Rename", "rename"));

        await service.CreateFolderAsync("/vol/a", "  My folder  ");
        await service.RenameAsync("/vol/a/x", "New name.txt");
        Assert.Equal("""["  My folder  "]""", nas.For("SYNO.FileStation.CreateFolder", "create").Single().Params["name"]);
        Assert.Equal("""["New name.txt"]""", nas.For("SYNO.FileStation.Rename", "rename").Single().Params["name"]);
    }

    [Fact]
    public async Task A_shared_folder_name_with_a_separator_is_refused_before_a_request()
    {
        var (nas, transport) = Setup("SYNO.Core.Share");
        nas.On("SYNO.Core.Share", "create", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        foreach (var bad in new[] { "a/b", "a\\b", "  ", ".." })
        {
            await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateShareAsync(
                new ShareDraft(bad, "/volume1", "", true, true, false, false, false, false, 0, false, false, false, null)));
        }

        Assert.Empty(nas.For("SYNO.Core.Share", "create"));
        await service.CreateShareAsync(new ShareDraft("Photos 2026", "/volume1", "", true, true, false, false, false, false, 0, false, false, false, null));
        Assert.Single(nas.For("SYNO.Core.Share", "create"));
    }

    // ------------------------------------------------------------ addresses

    [Theory]
    [InlineData("172.31.0.0/16", true)]
    [InlineData(" 172.31.0.0/16 ", true)]
    [InlineData("10.0.0.0/8", true)]
    [InlineData("0.0.0.0/0", true)]
    [InlineData("192.168.1.10/32", true)]
    [InlineData("fd00::/64", true)]
    [InlineData("::1/128", true)]
    [InlineData("172.31.0.0", false)]
    [InlineData("172.31.0.0/", false)]
    [InlineData("172.31.0.0/33", false)]
    [InlineData("fd00::/129", false)]
    [InlineData("172.31.0.0/-1", false)]
    [InlineData("172.31.0.0/1 6", false)]
    [InlineData("172.31.0.0/+8", false)]
    [InlineData("1/8", false)]                                             // IPAddress.TryParse reads "1" as 0.0.0.1: not a dotted quad
    [InlineData("172.31/16", false)]
    [InlineData("172.31.0.0/16/1", false)]
    [InlineData("fe80::1%3/64", false)]                                    // a scope id is not part of a Docker network
    [InlineData("a.b.c.d/8", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void A_network_in_prefix_notation_is_parsed_strictly(string? text, bool valid) => Assert.Equal(valid, IpNetwork.TryParse(text, out _));

    [Fact]
    public void A_network_contains_the_addresses_and_networks_inside_it_and_nothing_else()
    {
        Assert.True(IpNetwork.TryParse("172.31.0.0/16", out var subnet));

        Assert.True(subnet.Contains(IPAddress.Parse("172.31.0.1")));
        Assert.True(subnet.Contains(IPAddress.Parse("172.31.255.254")));
        Assert.False(subnet.Contains(IPAddress.Parse("172.32.0.1")));
        Assert.False(subnet.Contains(IPAddress.Parse("10.0.0.1")));
        Assert.False(subnet.Contains(IPAddress.Parse("fd00::1")));         // another family is never inside
        Assert.True(IpNetwork.TryParse("172.31.0.0/17", out var half));
        Assert.True(subnet.Contains(half));
        Assert.False(half.Contains(subnet));                               // a wider network is not inside a narrower one
        Assert.True(IpNetwork.TryParse("172.31.128.0/17", out var upper));
        Assert.False(half.Contains(upper));
        Assert.True(IpNetwork.TryParse("172.30.0.0/15", out var wider));
        Assert.False(subnet.Contains(wider));
        Assert.True(IpNetwork.TryParse("10.1.2.0/23", out var odd));        // a prefix that is not a multiple of 8
        Assert.True(odd.Contains(IPAddress.Parse("10.1.3.200")));
        Assert.False(odd.Contains(IPAddress.Parse("10.1.4.1")));
        Assert.True(IpNetwork.TryParse("fd00::/64", out var v6));
        Assert.True(v6.Contains(IPAddress.Parse("fd00::beef")));
        Assert.False(v6.Contains(IPAddress.Parse("fd01::1")));
    }

    [Theory]
    [InlineData("172.31.0.0/16", "172.31.0.0/17", "172.31.0.1", new string[0])]
    [InlineData("172.31.0.0/16", "172.31.0.0/17", "172.31.0.1 ", new string[0])]
    [InlineData("", "", "", new[] { "subnet:AddressesIncomplete", "range:AddressesIncomplete", "gateway:AddressesIncomplete" })]
    [InlineData("172.31.0.0/16", "", "", new[] { "range:AddressesIncomplete", "gateway:AddressesIncomplete" })]
    [InlineData("172.31.0.0", "172.31.0.0/17", "172.31.0.1", new[] { "subnet:SubnetInvalid" })]
    [InlineData("172.31.0.0/16", "172.31.0.0", "172.31.0.1", new[] { "range:RangeInvalid" })]
    [InlineData("172.31.0.0/16", "172.31.0.0/17", "172.31.0.1/16", new[] { "gateway:GatewayInvalid" })]
    [InlineData("172.31.0.0/16", "172.31.0.0/17", "10.0.0.1", new[] { "gateway:GatewayOutsideSubnet" })]
    [InlineData("172.31.0.0/16", "10.0.0.0/8", "172.31.0.1", new[] { "range:RangeOutsideSubnet" })]
    [InlineData("172.31.0.0/16", "172.30.0.0/15", "172.31.0.1", new[] { "range:RangeOutsideSubnet" })]
    [InlineData("172.31.0.0/16", "10.0.0.0/8", "10.0.0.1", new[] { "range:RangeOutsideSubnet", "gateway:GatewayOutsideSubnet" })]
    [InlineData("bad", "172.31.0.0/17", "172.31.0.1", new[] { "subnet:SubnetInvalid" })]   // nothing is judged against a subnet that cannot be read
    public void Manual_network_addressing_needs_all_three_addresses_and_each_inside_the_subnet(string subnet, string range, string gateway, string[] expected) =>
        Assert.Equal(expected, NetworkAddressing.Check(subnet, range, gateway).Select(p => p.Key + ":" + p.Issue).ToArray());

    [Fact]
    public void A_range_or_gateway_outside_the_subnet_names_the_subnet_as_the_related_field()
    {
        var problems = NetworkAddressing.Check("172.31.0.0/16", "10.0.0.0/8", "10.0.0.1");

        Assert.All(problems, p => Assert.Equal("subnet", p.RelatedKey));
    }

    [Fact]
    public async Task Network_creation_refuses_partial_or_inconsistent_addresses_before_a_request_and_sends_automatic_and_valid_manual_ones()
    {
        var (nas, transport) = Setup("SYNO.Docker.Network");
        nas.On("SYNO.Docker.Network", "create", """{"success":true}""");
        using var _ = transport;
        var service = new ContainerService(transport);

        // Giving only some of the three addresses used to drop all of them without a word and create an automatic network.
        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateNetworkAsync("app", false, false, "172.31.0.0/16", null, null));
        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateNetworkAsync("app", false, false, "172.31.0.0/16", "172.31.0.0/17", "10.0.0.1"));
        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateNetworkAsync("app", false, false, "172.31.0.0", "172.31.0.0/17", "172.31.0.1"));
        Assert.Empty(nas.For("SYNO.Docker.Network", "create"));

        await service.CreateNetworkAsync("auto", false, false, null, null, null);
        await service.CreateNetworkAsync("manual", false, false, " 172.31.0.0/16", "172.31.0.0/17", "172.31.0.1");
        var sent = nas.For("SYNO.Docker.Network", "create").ToList();
        Assert.Equal(2, sent.Count);
        Assert.DoesNotContain("subnet", sent[0].Params.Keys);
        Assert.Equal("\"172.31.0.0/16\"", sent[1].Params["subnet"]);
    }

    // ------------------------------------------------------------ containers

    [Fact]
    public void A_complete_container_draft_has_no_findings()
    {
        var draft = Draft(
            [new PortBinding(80, 8080, false), new PortBinding(80, 8081, false), new PortBinding(53, 8080, true), new PortBinding(9000, 0, false), new PortBinding(9001, 0, false)],
            [new VolumeBinding("/docker/web", "/usr/share/nginx/html", true), new VolumeBinding("/docker/log", "/var/log", false)],
            [new EnvironmentVariable("TZ", "Europe/Warsaw"), new EnvironmentVariable("EMPTY", ""), new EnvironmentVariable("Mixed", "a"), new EnvironmentVariable("mixed", "b"), new EnvironmentVariable("", "")]);

        Assert.Empty(ContainerDraftChecks.Check(draft));
    }

    [Fact]
    public void The_container_checks_name_every_fault_with_its_row_in_screen_order()
    {
        var draft = Draft(
            [new PortBinding(0, 8080, false), new PortBinding(80, 70000, false), new PortBinding(81, 8080, false), new PortBinding(70000, 8080, true), new PortBinding(82, 8080, false)],
            [new VolumeBinding("", "data", false), new VolumeBinding("/docker/b", "/data", false), new VolumeBinding("/docker/c", "/data", true)],
            [new EnvironmentVariable("", "value"), new EnvironmentVariable(" A", "1"), new EnvironmentVariable("B=1", "1"), new EnvironmentVariable("C", "1"), new EnvironmentVariable("C", "2")],
            name: " ", image: "");

        Assert.Equal(
            [
                "name:NameMissing", "image:ImageMissing",
                "port.1.container:ContainerPortOutOfRange", "port.2.host:HostPortOutOfRange", "port.3.host:HostPortRepeated",
                "port.4.container:ContainerPortOutOfRange", "port.5.host:HostPortRepeated",
                "folder.1.host:HostFolderMissing", "folder.1.mount:MountPointNotAbsolute", "folder.3.mount:MountPointRepeated",
                "env.1.key:EnvironmentKeyMissing", "env.2.key:EnvironmentKeyPadded", "env.3.key:EnvironmentKeyHasEquals", "env.5.key:EnvironmentKeyRepeated",
            ],
            Issues(draft));
        var repeated = ContainerDraftChecks.Check(draft).Where(p => p.Issue == InputIssue.HostPortRepeated).ToList();
        Assert.Equal(["port.1.host", "port.1.host"], repeated.Select(p => p.RelatedKey));     // both name the first mapping of 8080/tcp
        Assert.Equal(8080, repeated[0].Number);
    }

    [Fact]
    public void The_same_host_port_may_be_published_for_tcp_and_for_udp_and_zero_means_docker_chooses()
    {
        Assert.Empty(ContainerDraftChecks.Check(Draft([new PortBinding(53, 5353, false), new PortBinding(53, 5353, true)])));
        Assert.Empty(ContainerDraftChecks.Check(Draft([new PortBinding(80, 0, false), new PortBinding(81, 0, false)])));
        Assert.Equal(["port.1.container:ContainerPortOutOfRange"], Issues(Draft([new PortBinding(0, 0, false)])));   // port 0 as a service port is not measured
    }

    [Fact]
    public void A_variable_value_is_never_judged_and_a_value_without_a_name_is_reported_not_dropped()
    {
        Assert.Empty(ContainerDraftChecks.Check(Draft(env: [new EnvironmentVariable("A", " keeps its spaces "), new EnvironmentVariable("B", "")])));
        Assert.Equal(["env.1.key:EnvironmentKeyMissing"], Issues(Draft(env: [new EnvironmentVariable("   ", "x")])));
        Assert.Empty(ContainerDraftChecks.Check(Draft(env: [new EnvironmentVariable("", "")])));                      // an empty row is ignored
        Assert.DoesNotContain("secret-value", string.Concat(ContainerDraftChecks.Check(Draft(env: [new EnvironmentVariable("", "secret-value")])).Select(p => p.ToString())));
    }

    [Fact]
    public async Task Container_creation_refuses_an_inconsistent_draft_before_a_request_and_sends_a_good_one_unchanged()
    {
        var (nas, transport) = Setup("SYNO.Docker.Container");
        nas.On("SYNO.Docker.Container", "create", """{"success":true}""");
        using var _ = transport;
        var service = new ContainerService(transport);

        var ex = await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateContainerAsync(
            Draft([new PortBinding(0, 8080, false)], [new VolumeBinding("/docker/a", "relative", false)], [new EnvironmentVariable("", "secret-value")]), true));
        Assert.Equal(["port.1.container", "folder.1.mount", "env.1.key"], ex.Problems.Select(p => p.Key));
        Assert.DoesNotContain("secret-value", ex.Message);
        Assert.Empty(nas.For("SYNO.Docker.Container", "create"));

        await service.CreateContainerAsync(Draft([new PortBinding(80, 8080, false)], [new VolumeBinding("/docker/a", "/data", true)], [new EnvironmentVariable("TZ", " UTC ")]), true);
        using var profile = System.Text.Json.JsonDocument.Parse(nas.For("SYNO.Docker.Container", "create").Single().Params["profile"]);
        Assert.Equal(" UTC ", profile.RootElement.GetProperty("env_variables")[0].GetProperty("value").GetString());
        Assert.Equal("/data", profile.RootElement.GetProperty("volume_bindings")[0].GetProperty("mount_point").GetString());
    }

    // ------------------------------------------------------------ dates and schedules

    [Fact]
    public void A_sharing_link_must_expire_on_a_later_day_than_today()
    {
        var today = new DateTime(2026, 11, 21, 23, 59, 0);

        Assert.Null(SharingLinkExpiry.Check(new DateTime(2026, 11, 22), today));
        Assert.Null(SharingLinkExpiry.Check(new DateTime(2026, 11, 22, 0, 0, 1), today));
        Assert.Equal(InputIssue.ExpiryNotInFuture, SharingLinkExpiry.Check(new DateTime(2026, 11, 21, 23, 59, 59), today)?.Issue);   // the time of day is not part of it
        Assert.Equal(InputIssue.ExpiryNotInFuture, SharingLinkExpiry.Check(new DateTime(2026, 11, 20), today)?.Issue);
    }

    [Fact]
    public async Task Sharing_link_creation_refuses_a_past_expiry_and_sends_only_the_calendar_day()
    {
        var (nas, transport) = Setup();
        nas.Apis["SYNO.FileStation.Sharing"] = new FakeApi("entry.cgi", 1, 3);
        nas.On("SYNO.FileStation.Sharing", "create", """{"success":true,"data":{"links":[{"id":"L1","url":"https://gofile.me/x","path":"/a"}]}}""");
        using var _ = transport;
        var service = new FileStationService(transport);
        var today = new DateTime(2026, 11, 21, 10, 30, 0);

        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateSharingLinkAsync("/a", null, today.AddDays(-1), default, today));
        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateSharingLinkAsync("/a", null, today, default, today));
        Assert.Empty(nas.For("SYNO.FileStation.Sharing", "create"));

        await service.CreateSharingLinkAsync("/a", null, new DateTime(2026, 12, 1, 18, 45, 0), default, today);
        await service.CreateSharingLinkAsync("/a", null, null, default, today);
        var sent = nas.For("SYNO.FileStation.Sharing", "create").ToList();
        Assert.Equal("2026-12-01", sent[0].Params["date_expired"].Trim('"'));        // no hour, no zone: a measured-nothing field stays a day
        Assert.DoesNotContain("date_expired", sent[1].Params.Keys);
    }

    [Fact]
    public void A_schedule_that_is_on_needs_a_weekday_and_a_real_reference_date()
    {
        var ok = UsbCopySchedule.Default(new DateTime(2026, 11, 21));

        Assert.Empty(ok.Problems());
        Assert.Equal(["days:ScheduleNoWeekday"], ok.WithWeekdays([]).Problems().Select(p => p.Key + ":" + p.Issue));
        Assert.Equal(["date:ScheduleDateInvalid"], (ok with { Date = "2026/02/31" }).Problems().Select(p => p.Key + ":" + p.Issue));
        Assert.Equal(["days:ScheduleNoWeekday", "date:ScheduleDateInvalid"], (ok.WithWeekdays([]) with { Date = "21.11.2026" }).Problems().Select(p => p.Key + ":" + p.Issue));
        Assert.Empty(new UsbCopyTrigger(false, true, false, ok.WithWeekdays([]) with { Date = "x" }).Problems());     // off: not judged
        Assert.NotEmpty(new UsbCopyTrigger(false, true, true, ok.WithWeekdays([])).Problems());
    }

    [Fact]
    public async Task The_usb_copy_service_refuses_an_unusable_schedule_that_is_switched_on_before_a_request()
    {
        var (nas, transport) = Setup("SYNO.USBCopy");
        nas.On("SYNO.USBCopy", "set_trigger_time", """{"success":true}""");
        nas.On("SYNO.USBCopy", "create", """{"success":true,"data":{"task_id":7}}""");
        using var _ = transport;
        var service = new UsbCopyService(transport);
        var broken = UsbCopySchedule.Default(new DateTime(2026, 11, 21)).WithWeekdays([]);

        await Assert.ThrowsAsync<InvalidInputException>(() => service.SaveTriggerAsync(5, new UsbCopyTrigger(true, true, true, broken)));
        await Assert.ThrowsAsync<InvalidInputException>(() => service.CreateAsync(Creation(UsbCopyTypes.ExportGeneral, scheduled: true, broken)));
        Assert.Empty(nas.For("SYNO.USBCopy", "set_trigger_time"));
        Assert.Empty(nas.For("SYNO.USBCopy", "create"));

        await service.SaveTriggerAsync(5, new UsbCopyTrigger(true, true, false, broken));                 // a schedule that is off is not judged
        await service.CreateAsync(Creation(UsbCopyTypes.ImportPhoto, scheduled: true, broken));           // a photo import never schedules
        Assert.Single(nas.For("SYNO.USBCopy", "set_trigger_time"));
        Assert.Single(nas.For("SYNO.USBCopy", "create"));
    }

    private static UsbCopyTaskCreation Creation(string type, bool scheduled, UsbCopySchedule schedule) =>
        new(type, "Task", "/usbshare1", "/photo", "incremental", null, null, null, false, true, true, true, "rename", true, true, scheduled, schedule, UsbCopyFilter.DefaultFor(type));

    // ------------------------------------------------------------ SMB protocols

    [Theory]
    [InlineData(0, 3, false)]
    [InlineData(1, 1, false)]
    [InlineData(2, 2, false)]
    [InlineData(2, 1, true)]
    [InlineData(3, 1, true)]
    [InlineData(3, 2, true)]
    public void The_minimum_smb_protocol_may_not_be_higher_than_the_maximum(int minimum, int maximum, bool inverted)
    {
        var settings = new SmbSettings();
        settings.Enums["smb_min_protocol"] = minimum;
        settings.Enums["smb_max_protocol"] = maximum;

        var problem = settings.ProtocolRangeProblem();

        Assert.Equal(inverted, problem is not null);
        if (inverted)
        {
            Assert.Equal(("min", InputIssue.ProtocolRangeInverted, "max"), (problem!.Key, problem.Issue, problem.RelatedKey));
        }
    }

    [Fact]
    public async Task Applying_an_inverted_smb_range_is_refused_before_anything_is_read_or_sent_and_an_existing_range_is_not_judged()
    {
        var (nas, transport) = AdminWriteFixture.Setup("SYNO.Core.FileServ.SMB", "SYNO.Core.SyslogClient.FileTransfer");
        nas.On("SYNO.Core.FileServ.SMB", "get", AdminWriteFixture.Smb(), AdminWriteFixture.Smb(), AdminWriteFixture.Smb());
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        nas.On("SYNO.Core.SyslogClient.FileTransfer", "get", """{"success":true,"data":{"cifs":false}}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var baseline = await service.GetSmbStateAsync();
        var readsBefore = nas.For("SYNO.Core.FileServ.SMB", "get").Count();
        var draft = baseline.Settings.Clone();
        draft.Enums["smb_min_protocol"] = 3;                  // the baseline holds a maximum of 1

        var ex = await Assert.ThrowsAsync<InvalidInputException>(() => service.ApplySmbChangesAsync(baseline, draft, false));

        Assert.Equal("min", Assert.Single(ex.Problems).Key);
        Assert.Equal(readsBefore, nas.For("SYNO.Core.FileServ.SMB", "get").Count());   // refused before the re-read
        Assert.Empty(nas.For("SYNO.Core.FileServ.SMB", "set"));

        draft.Enums["smb_min_protocol"] = 1;
        draft.Enums["smb_max_protocol"] = 3;
        Assert.True((await service.ApplySmbChangesAsync(baseline, draft, false)).IsComplete);
    }
}
