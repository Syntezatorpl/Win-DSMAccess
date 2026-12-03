using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Contracts of the System, Storage and Administration services.</summary>
public class SystemAdministrationTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 3, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", null);
        return (nas, transport);
    }

    // ------------------------------------------------------------ system

    [Fact]
    public async Task Utilization_divides_load_averages_and_excludes_cache_from_used_memory()
    {
        var (nas, transport) = Setup("SYNO.Core.System.Utilization");
        nas.On("SYNO.Core.System.Utilization", "get", """
            {"success":true,"data":{"cpu":{"user_load":10,"system_load":5,"other_load":2,"1min_load":57,"5min_load":"80","15min_load":120},
            "memory":{"real_usage":17,"total_real":3856560,"avail_real":144700,"cached":3024532,"buffer":10240,"swap_usage":3},
            "network":[{"device":"eth0","rx":1,"tx":2},{"device":"total","rx":100,"tx":200}],
            "disk":{"disk":[{"device":"sda","display_name":"Drive 1","utilization":4,"read_byte":10,"write_byte":20}],"total":{"utilization":4}}}}
            """);
        using var _ = transport;
        var usage = await new SystemService(transport).GetUtilizationAsync();

        Assert.Equal(17, usage.CpuPercent);
        Assert.Equal(0.57, usage.Load1);
        Assert.Equal(0.8, usage.Load5);
        Assert.Equal(677088, usage.MemoryUsedKiB);
        Assert.Equal(100, usage.NetworkReceivedBytes);
        Assert.Equal("Drive 1", Assert.Single(usage.Disks).Name);
        Assert.Empty(usage.Volumes);
    }

    [Fact]
    public async Task Minimal_utilization_payload_still_decodes_and_dash_values_stay_missing()
    {
        var (nas, transport) = Setup("SYNO.Core.System.Utilization", "SYNO.Core.System.ProcessGroup");
        nas.On("SYNO.Core.System.Utilization", "get", """{"success":true,"data":{}}""");
        nas.On("SYNO.Core.System.ProcessGroup", "list", """
            {"success":true,"data":{"slices":[{"name_i18n":"storage_pool:raid_process","unit_name":"a.slice","cpu_utilization":0.0121,"memory":"-","process":[{},{}]}]}}
            """);
        using var _ = transport;
        var service = new SystemService(transport);

        Assert.Null((await service.GetUtilizationAsync()).CpuPercent);
        var group = Assert.Single(await service.ListProcessGroupsAsync());
        Assert.Equal("Raid process", group.DisplayName);
        Assert.Equal(1.21, group.CpuPercent!.Value, 2);
        Assert.Null(group.MemoryBytes);
        Assert.Equal(2, group.ProcessCount);
    }

    [Fact]
    public async Task Kick_sends_web_sessions_and_services_in_separate_lists_and_is_not_replayed()
    {
        var (nas, transport) = Setup("SYNO.Core.CurrentConnection");
        nas.On("SYNO.Core.CurrentConnection", "get", """
            {"success":true,"data":{"items":[
            {"who":"tester","from":"10.0.0.2","type":"HTTP/HTTPS","descr":"DiskStation Manager","did":"token","can_be_kicked":true,"time":"2026/07/30 09:05:12"},
            {"who":"smbuser","from":"10.0.0.3","type":"SMB3","pid":77,"can_be_kicked":true},
            {"who":"root","from":"1.1.1.1","type":"SSH","can_be_kicked":false}]}}
            """);
        nas.On("SYNO.Core.CurrentConnection", "kick_connection", """{"success":true}""");
        using var _ = transport;
        var service = new SystemService(transport);

        var connections = await service.ListConnectionsAsync();
        Assert.Equal(2, connections.Count(c => c.IsKickable));
        await service.KickConnectionsAsync(connections);

        var kick = Assert.Single(nas.For("SYNO.Core.CurrentConnection", "kick_connection"));
        Assert.Equal("""[{"did":"token","who":"tester","descr":"DiskStation Manager","from":"10.0.0.2"}]""", kick.Params["http_conn"]);
        Assert.Equal("""[{"pid":77,"type":"SMB3","who":"smbuser","from":"10.0.0.3"}]""", kick.Params["service_conn"]);
    }

    [Fact]
    public async Task Open_files_skip_dash_values_and_use_capital_key()
    {
        var (nas, transport) = Setup("SYNO.Core.FileHandle");
        nas.On("SYNO.Core.FileHandle", "get", """
            {"success":true,"total":9,"data":{"total":9,"OpenedFiles":[{"filename":"a.txt","path":"share/dir/a.txt","service":"SMB","user":"-","host":"","pid":"12"}]}}
            """);
        using var _ = transport;
        var page = await new SystemService(transport).ListOpenedFilesAsync();

        Assert.Equal(9, page.Total);
        var file = Assert.Single(page.Files);
        Assert.Equal("share/dir", file.Folder);
        Assert.Null(file.User);
        Assert.Null(file.Host);
        Assert.Equal("500", nas.For("SYNO.Core.FileHandle", "get").Single().Params["limit"]);
    }

    [Fact]
    public async Task Storage_parses_string_sizes_and_health_prefers_smart_status()
    {
        var (nas, transport) = Setup("SYNO.Storage.CGI.Storage");
        nas.On("SYNO.Storage.CGI.Storage", "load_info", """
            {"success":true,"data":{"disks":[{"id":"sata1","name":"Drive 1","model":"WD ","status":"normal","smart_status":"warning","temp":35,"size_total":"4000787030016","unc":3}],
            "volumes":[{"id":"volume_1","num_id":1,"status":"normal","fs_type":"btrfs","size":{"total":"1000","used":"250"},"vol_path":"/volume1"}],
            "storagePools":[{"id":"reuse_1","num_id":1,"device_type":"shr_with_2_disk_protect","disks":["sata1","sata2"],"size":{"total":"2000"}}]}}
            """);
        using var _ = transport;
        var storage = await new SystemService(transport).LoadStorageAsync();

        var disk = Assert.Single(storage.Disks);
        Assert.Equal("Drive 1 — WD", disk.DisplayName);
        Assert.Equal("warning", disk.Health);
        Assert.Equal(4000787030016, disk.SizeBytes);
        Assert.Equal(25, Assert.Single(storage.Volumes).UsagePercent);
        Assert.Equal(2, Assert.Single(storage.Pools).DiskCount);
    }

    [Fact]
    public async Task External_devices_request_all_fields_skip_missing_esata_and_eject_by_id()
    {
        var (nas, transport) = Setup("SYNO.Core.ExternalDevice.Storage.USB");
        nas.On("SYNO.Core.ExternalDevice.Storage.USB", "list", """
            {"success":true,"data":{"devices":[{"dev_id":"usb1","dev_title":"Stick","status":"formating","partitions":[{"name_id":"usb1p1","share_name":"usbshare1","filesystem":""}]}]}}
            """);
        nas.On("SYNO.Core.ExternalDevice.Storage.USB", "eject", """{"success":true}""");
        using var _ = transport;
        var service = new SystemService(transport);
        await transport.DiscoverAllAsync();

        var device = Assert.Single(await service.ListExternalDevicesAsync());
        Assert.True(device.IsFormatting);
        Assert.False(device.Formattable);
        Assert.Null(device.Partitions[0].FileSystem);
        Assert.Equal("""["all"]""", nas.For("SYNO.Core.ExternalDevice.Storage.USB", "list").Single().Params["additional"]);

        await service.EjectAsync(device);
        Assert.Equal("\"usb1\"", nas.For("SYNO.Core.ExternalDevice.Storage.USB", "eject").Single().Params["dev_id"]);
    }

    // ------------------------------------------------------------ accounts

    [Fact]
    public async Task Create_user_never_sends_group_and_attempts_every_group_reporting_refusals()
    {
        var (nas, transport) = Setup("SYNO.Core.User", "SYNO.Core.Group.Member");
        nas.On("SYNO.Core.User", "create", """{"success":true}""");
        nas.OnFunc("SYNO.Core.Group.Member", "change", r => r.Params["group"] == "\"bad\""
            ? FakeNas.Json("""{"success":false,"error":{"code":3216}}""")
            : FakeNas.Json("""{"success":true}"""));
        using var _ = transport;

        var refused = await new AdministrationService(transport).CreateUserAsync(new UserDraft("martine", "Secret1!", "d", "m@x", ["bad", "good", "users"]));

        Assert.Equal(["bad"], refused);
        var create = Assert.Single(nas.For("SYNO.Core.User", "create"));
        Assert.False(create.Params.ContainsKey("group"));
        Assert.Equal("\"martine\"", create.Params["name"]);
        Assert.Equal("normal", create.Params["expired"].Trim('"'));
        var changes = nas.For("SYNO.Core.Group.Member", "change").ToList();
        Assert.Equal(2, changes.Count);
        Assert.Equal("""["martine"]""", changes[1].Params["add_member"]);
        Assert.All(changes, c => Assert.False(c.Params.ContainsKey("remove_member")));
    }

    [Fact]
    public async Task Disable_and_delete_user_use_expired_flag_and_name_list()
    {
        var (nas, transport) = Setup("SYNO.Core.User");
        nas.On("SYNO.Core.User", "set", """{"success":true}""");
        nas.On("SYNO.Core.User", "delete", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        await service.SetUserDisabledAsync("bob", true);
        await service.UpdateUserAsync(new UserEdit("bob", "N3wPass!", null, "desc"));
        await service.DeleteUserAsync("bob");

        var sets = nas.For("SYNO.Core.User", "set").ToList();
        Assert.Equal("\"now\"", sets[0].Params["expired"]);
        Assert.Equal("\"N3wPass!\"", sets[1].Params["password"]);
        Assert.False(sets[1].Params.ContainsKey("email"));
        Assert.Equal("""["bob"]""", nas.For("SYNO.Core.User", "delete").Single().Params["name"]);
    }

    [Fact]
    public async Task Groups_fetch_members_one_group_at_a_time_without_members_in_additional()
    {
        var (nas, transport) = Setup("SYNO.Core.Group", "SYNO.Core.Group.Member");
        nas.On("SYNO.Core.Group", "list", """{"success":true,"data":{"groups":[{"name":"b"},{"name":"a","desc":"x"}]}}""");
        nas.On("SYNO.Core.Group.Member", "list", """{"success":true,"data":{"users":[{"name":"u1"}]}}""");
        using var _ = transport;

        var groups = await new AdministrationService(transport).ListGroupsAsync();

        Assert.Equal(["a", "b"], groups.Select(g => g.Name));
        Assert.Equal(2, nas.For("SYNO.Core.Group.Member", "list").Count());
        Assert.Equal("""["description"]""", nas.For("SYNO.Core.Group", "list").Single().Params["additional"]);
    }

    [Fact]
    public void Generated_password_meets_the_policy_and_avoids_lookalikes()
    {
        var policy = new PasswordPolicy(20, true, true, true, false, false);
        for (var i = 0; i < 50; i++)
        {
            var password = PasswordPolicy.Generate(policy);
            Assert.Equal(20, password.Length);
            Assert.Contains(password, char.IsUpper);
            Assert.Contains(password, char.IsLower);
            Assert.Contains(password, char.IsDigit);
            Assert.Contains(password, c => "!@#$%*-_=+".Contains(c));
            Assert.DoesNotContain(password, c => "l1IO0".Contains(c));
        }

        Assert.Equal(16, PasswordPolicy.Generate(null).Length);
    }

    // ------------------------------------------------------------ shares and permissions

    [Fact]
    public async Task Share_create_omits_encryption_keys_unless_a_key_is_given()
    {
        var (nas, transport) = Setup("SYNO.Core.Share");
        nas.On("SYNO.Core.Share", "create", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        await service.CreateShareAsync(new ShareDraft("photo", "/volume1", " d ", true, true, false, false, false, false, 2048, false, false, false, null));
        await service.CreateShareAsync(new ShareDraft("vault", "/volume1", "", true, true, false, false, false, false, 0, false, false, false, "12345678"));

        var requests = nas.For("SYNO.Core.Share", "create").ToList();
        Assert.DoesNotContain("encryption", requests[0].Params["shareinfo"]);
        Assert.DoesNotContain("enc_passwd", requests[0].Params["shareinfo"]);
        Assert.Contains("\"share_quota\":2048", requests[0].Params["shareinfo"]);
        Assert.Contains("\"desc\":\"d\"", requests[0].Params["shareinfo"]);
        Assert.Contains("\"encryption\":true", requests[1].Params["shareinfo"]);
        Assert.Contains("\"enc_passwd\":\"12345678\"", requests[1].Params["shareinfo"]);
    }

    [Fact]
    public async Task Share_edit_is_sparse_always_carries_volume_and_sends_advanced_permissions_nested()
    {
        var (nas, transport) = Setup("SYNO.Core.Share");
        nas.On("SYNO.Core.Share", "list", """
            {"success":true,"data":{"shares":[{"name":"photo","vol_path":"/volume1","desc":"old","enable_recycle_bin":true,"quota_value":0,"encryption":0,"disable_list":false,"disable_modify":false,"disable_download":false}]}}
            """);
        nas.On("SYNO.Core.Share", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);
        var share = Assert.Single(await service.ListSharesAsync());

        var same = new ShareDraft("photo", "/volume1", "old", true, false, false, false, false, false, 0, false, false, false, null);
        Assert.False(await service.UpdateShareAsync(share, same));
        Assert.Empty(nas.For("SYNO.Core.Share", "set"));

        var changed = same with { Description = "new", DisableDownload = true };
        Assert.True(await service.UpdateShareAsync(share, changed));
        var info = nas.For("SYNO.Core.Share", "set").Single().Params["shareinfo"];
        Assert.Contains("\"vol_path\":\"/volume1\"", info);
        Assert.Contains("\"desc\":\"new\"", info);
        Assert.Contains("\"advanceperm\":{\"disable_list\":false,\"disable_modify\":false,\"disable_download\":true}", info);
        Assert.DoesNotContain("enable_recycle_bin", info);
        Assert.DoesNotContain("enable_share_cow", info);
    }

    [Fact]
    public async Task Permissions_read_with_inheritance_compute_effective_right_and_write_only_changed_rows()
    {
        var (nas, transport) = Setup("SYNO.Core.Share.Permission");
        nas.On("SYNO.Core.Share.Permission", "list", """
            {"success":true,"data":{"items":[{"name":"alice","is_readonly":true,"inherit":"rw","is_custom":true},{"name":"bob","is_writable":true,"inherit":"na"},{"name":"carol","inherit":"-"}]}}
            """);
        nas.On("SYNO.Core.Share.Permission", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var rows = await service.ListFolderPermissionsAsync("photo");

        var request = nas.For("SYNO.Core.Share.Permission", "list").First();
        Assert.Equal("true", request.Params["with_inherit"]);
        Assert.Equal("\"local_user\"", request.Params["user_group_type"]);
        Assert.Equal(PermissionLevel.ReadWrite, rows.First(r => r.Name == "alice").Effective);
        Assert.Equal(PermissionLevel.NoAccess, rows.First(r => r.Name == "bob").Effective);
        Assert.Equal(PermissionLevel.NoAccess, rows.First(r => r.Name == "carol").Effective);

        var alice = rows.First(r => r.Name == "alice" && r.HolderType == SharePermission.UserType);
        await service.SetFolderPermissionsAsync("photo", [alice with { Granted = PermissionLevel.NoAccess }]);
        var set = Assert.Single(nas.For("SYNO.Core.Share.Permission", "set"));
        Assert.Contains("\"is_deny\":true", set.Params["permissions"]);
        Assert.Contains("\"is_custom\":true", set.Params["permissions"]);

        await service.SetHolderPermissionsAsync("alice", SharePermission.UserType, []);
        Assert.Empty(nas.For("SYNO.Core.Share.Permission", "set_by_user_group"));
    }

    // ------------------------------------------------------------ file services

    [Fact]
    public async Task Rsync_uses_the_network_backup_api_and_only_the_enable_key()
    {
        var (nas, transport) = Setup("SYNO.Backup.Service.NetworkBackup");
        nas.On("SYNO.Backup.Service.NetworkBackup", "get", """{"success":true,"data":{"enable":true}}""");
        nas.On("SYNO.Backup.Service.NetworkBackup", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        Assert.True(await service.GetServiceEnabledAsync(FileService.Rsync));
        await service.SetServiceEnabledAsync(FileService.Rsync, false);

        var set = nas.For("SYNO.Backup.Service.NetworkBackup", "set").Single();
        Assert.Equal("false", set.Params["enable"]);
        Assert.DoesNotContain(set.Params.Keys, k => k is not ("api" or "method" or "version" or "_sid" or "enable" or "SynoToken"));
    }

    [Fact]
    public async Task Smb_basic_sends_five_fields_and_advanced_sends_all_29_together()
    {
        var (nas, transport) = Setup("SYNO.Core.FileServ.SMB");
        var fields = string.Join(",", SmbSettings.BoolFields.Select(f => $"\"{f}\":false")
            .Concat(SmbSettings.EnumFields.Select(f => $"\"{f}\":1"))
            .Append("\"enable_samba\":true").Append("\"workgroup\":\"WG\"").Append("\"wins\":\"\"")
            .Append("\"disable_shadow_copy\":false").Append("\"enable_access_based_share_enum\":false"));
        nas.On("SYNO.Core.FileServ.SMB", "get", "{\"success\":true,\"data\":{" + fields + "}}");
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var settings = await service.GetSmbSettingsAsync();
        await service.ApplySmbBasicAsync(settings, true);
        await service.ApplySmbAdvancedAsync(settings);

        var sets = nas.For("SYNO.Core.FileServ.SMB", "set").ToList();
        var routing = new[] { "api", "method", "version", "_sid", "SynoToken" };
        Assert.Equal(5, sets[0].Params.Keys.Count(k => !routing.Contains(k)));
        Assert.Equal("true", sets[0].Params["smb_transfer_log_enable"]);
        Assert.Equal(29, sets[1].Params.Keys.Count(k => !routing.Contains(k)));
        Assert.True(sets[1].Params.ContainsKey("enable_vetofile"));
        Assert.False(sets[1].Params.ContainsKey("vetofile"));
    }

    [Fact]
    public async Task Smb_unknown_enum_value_fails_the_whole_read()
    {
        var (nas, transport) = Setup("SYNO.Core.FileServ.SMB");
        var fields = string.Join(",", SmbSettings.EnumFields.Select(f => $"\"{f}\":9"));
        nas.On("SYNO.Core.FileServ.SMB", "get", "{\"success\":true,\"data\":{" + fields + "}}");
        using var _ = transport;

        await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).GetSmbSettingsAsync());
    }

    // ------------------------------------------------------------ logs and blocking

    [Fact]
    public async Task Log_list_always_sends_logtype_and_keyword_only_when_present()
    {
        var (nas, transport) = Setup("SYNO.Core.SyslogClient.Log");
        nas.On("SYNO.Core.SyslogClient.Log", "list", """
            {"success":true,"data":{"total":2,"items":[{"time":"2026/7/30 9:05:12","level":"err","who":"-","descr":"x","orginalLogType":"system"},
            {"time":"2026/07/30 09:05:13","descr":"/share/a.txt","ip":"1.2.3.4","cmd":"read","isdir":false,"filesize":"10"}]}}
            """);
        using var _ = transport;
        var service = new AdministrationService(transport);

        var page = await service.ListLogAsync("filestation", 0, 1000, "  ");
        await service.ListLogAsync("system", 1000, 1000, " ssh ");

        var requests = nas.For("SYNO.Core.SyslogClient.Log", "list").ToList();
        Assert.Equal("\"filestation\"", requests[0].Params["logtype"]);
        Assert.False(requests[0].Params.ContainsKey("keyword"));
        Assert.Equal("1000", requests[1].Params["offset"]);
        Assert.Equal("\"ssh\"", requests[1].Params["keyword"]);
        Assert.Equal(2, page.Total);
        Assert.Null(page.Entries[0].Account);
        Assert.Equal(new DateTime(2026, 7, 30, 9, 5, 12), page.Entries[0].Date);
        Assert.Equal(10, page.Entries[1].FileSize);
        Assert.Null(page.Entries[1].Level);
    }

    [Fact]
    public async Task Block_list_uses_rules_api_with_action_type_and_permanent_expiry()
    {
        var (nas, transport) = Setup("SYNO.Core.Security.AutoBlock.Rules");
        nas.On("SYNO.Core.Security.AutoBlock.Rules", "list", """
            {"success":true,"data":{"ip_info":[{"ip":"1.2.3.4","country":"PL","record_date":1785000000,"expire_date":0},{"country":"FR"}]}}
            """);
        nas.On("SYNO.Core.Security.AutoBlock.Rules", "delete", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var blocked = Assert.Single(await service.ListBlockedAsync());
        Assert.Null(blocked.ExpiresAt);
        Assert.NotNull(blocked.BlockedAt);
        var list = nas.For("SYNO.Core.Security.AutoBlock.Rules", "list").Single();
        Assert.Equal("\"load\"", list.Params["action"]);
        Assert.Equal("\"deny\"", list.Params["type"]);

        await service.UnblockAsync(["1.2.3.4"]);
        Assert.Equal("""["1.2.3.4"]""", nas.For("SYNO.Core.Security.AutoBlock.Rules", "delete").Single().Params["ip"]);
    }

    // ------------------------------------------------------------ DSM update

    [Fact]
    public async Task Patch_upload_refuses_non_pat_files_before_any_request()
    {
        var (nas, transport) = Setup("SYNO.Core.Upgrade.Patch");
        using var _ = transport;
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var wrong = Path.Combine(directory, "update.zip");
            var empty = Path.Combine(directory, "empty.pat");
            await File.WriteAllTextAsync(wrong, "x");
            await File.WriteAllTextAsync(empty, string.Empty);
            var service = new AdministrationService(transport);

            await Assert.ThrowsAsync<DsmException>(() => service.UploadPatchAsync(wrong));
            await Assert.ThrowsAsync<DsmException>(() => service.UploadPatchAsync(empty));
            Assert.Empty(nas.Requests);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Patch_upload_is_a_post_with_routing_in_the_query_and_target_in_the_body()
    {
        var (nas, transport) = Setup("SYNO.Core.Upgrade.Patch");
        nas.On("SYNO.Core.Upgrade.Patch", "upload", """{"success":true}""");
        using var _ = transport;
        var directory = TestPaths.NewTempDirectory();
        try
        {
            var path = Path.Combine(directory, "DSM_7.2.pat");
            await File.WriteAllTextAsync(path, "payload");

            await new AdministrationService(transport).UploadPatchAsync(path);

            var request = nas.For("SYNO.Core.Upgrade.Patch", "upload").Single();
            Assert.Equal(HttpMethod.Post, request.Method);
            Assert.Contains("api=SYNO.Core.Upgrade.Patch", request.Uri.Query);
            var body = request.Body.Replace("\"", string.Empty);
            Assert.Contains("name=target", body);
            Assert.Contains("active", body);
            Assert.Contains("name=file", body);
            Assert.DoesNotContain("api=", body);
        }
        finally
        {
            Directory.Delete(directory, true);
        }
    }

    [Fact]
    public async Task Pre_check_reads_strings_and_objects_and_flags_unknown_shapes()
    {
        var (nas, transport) = Setup("SYNO.Core.Upgrade.PreCheck", "SYNO.Core.Upgrade");
        // The blank entry "" that used to be dropped is now "not understood" (DsmUpgradeTests); this fixture keeps the named entries.
        nas.On("SYNO.Core.Upgrade.PreCheck", "get", """{"success":true,"data":{"unsupported_packages":["B"],"break_pkgs":[{"display_name":"A"},{"name":"B"}]}}""", """{"success":true,"data":{"something":1}}""");
        nas.On("SYNO.Core.Upgrade", "progress", """{"success":true,"data":{"progress":150}}""", """{"success":true,"data":{"status":"done"}}""");
        nas.On("SYNO.Core.Upgrade", "start", """{"success":true}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var known = await service.PreCheckAsync();
        Assert.True(known.IsUnderstood);
        Assert.Equal(["A", "B"], known.AffectedPackages);
        Assert.False((await service.PreCheckAsync()).IsUnderstood);

        // An out-of-range 150 is unknown, not clamped into "100 %".
        var first = await service.GetUpgradeProgressAsync();
        Assert.Null(first.Percentage);
        Assert.False(first.IsFinished);
        Assert.True((await service.GetUpgradeProgressAsync()).IsFinished);

        await service.StartUpgradeAsync();
        Assert.Single(nas.For("SYNO.Core.Upgrade", "start"));
    }

    [Fact]
    public async Task Online_update_check_reads_availability_and_download_waits_until_finished()
    {
        var (nas, transport) = Setup("SYNO.Core.Upgrade.Server", "SYNO.Core.Upgrade.Server.Download");
        nas.On("SYNO.Core.Upgrade.Server", "check", """{"success":true,"data":{"update":{"available":true,"version_details":"DSM 7.2.2-72806"}}}""");
        nas.On("SYNO.Core.Upgrade.Server.Download", "start", """{"success":true}""");
        nas.On("SYNO.Core.Upgrade.Server.Download", "status", """{"success":true,"data":{"progress":40}}""", """{"success":true,"data":{"progress":100,"status":"downloaded"}}""");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var update = await service.CheckOnlineUpdateAsync();
        Assert.True(update.Available);
        Assert.Equal("DSM 7.2.2-72806", update.Version);

        var seen = new List<int?>();
        await service.DownloadOnlineUpdateAsync(new SyncProgress(seen.Add), TimeSpan.Zero);
        Assert.Equal([40, 100], seen);
    }

    private sealed class SyncProgress(Action<int?> handler) : IProgress<int?>
    {
        public void Report(int? value) => handler(value);
    }
}
