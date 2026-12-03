using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Surveillance;
using DsmAccess.Core.UsbCopy;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Regression tests: error precedence, exact identities, numeric/date bounds, required write-back fields, API version caps, discovery
/// path validation and streaming response limits. Every test here describes the corrected behaviour; none asserts the old bug.
/// </summary>
public class ProtocolHardeningTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params (string Api, int Min, int Max)[] apis)
    {
        var nas = new FakeNas();
        foreach (var (api, min, max) in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", min, max, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return (nas, transport);
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static DsmException MapError(string json)
    {
        using var envelope = DsmEnvelope.Parse(json);
        return DsmEnvelope.MapError(envelope.Error);
    }

    // ------------------------------------------------------------ error precedence and item results

    [Theory]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(119)]
    public void A_session_end_code_wins_over_item_details_and_keeps_them(int code)
    {
        // Formerly the first item (code 400) won and the session expiry was reported as an ordinary item failure.
        var ex = MapError("""{"success":false,"error":{"code":""" + code + ""","errors":[{"code":400,"path":"/docs/a.txt"}]}}""");

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.Equal(code, ex.Code);
        var item = Assert.Single(ex.ItemErrors);
        Assert.Equal(400, item.Code);
        Assert.Equal("/docs/a.txt", item.Identity);
    }

    [Fact]
    public void Every_item_failure_is_kept_in_order_and_the_first_is_summarised()
    {
        var ex = MapError("""
            {"success":false,"error":{"code":1100,"errors":[
              {"code":408,"path":"/docs/a.txt"},{"code":414,"name":"b.txt"},{"code":418,"id":"c-id"}]}}
            """);

        Assert.Equal(DsmErrorKind.ItemOperationFailed, ex.Kind);
        Assert.Equal(408, ex.ItemCode);
        Assert.Equal("/docs/a.txt", ex.Item);
        Assert.Equal(["/docs/a.txt", "b.txt", "c-id"], ex.ItemErrors.Select(d => d.Identity));
        Assert.Equal([408, 414, 418], ex.ItemErrors.Select(d => d.Code));
        Assert.Contains("2 more", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Plain_errors_keep_their_details_too()
    {
        var ex = MapError("""{"success":false,"error":{"code":105,"errors":[{"code":105}]}}""");

        Assert.Equal(DsmErrorKind.PermissionDenied, ex.Kind);
        Assert.Single(ex.ItemErrors);
        Assert.True(ex.ProvesSessionIsAlive);
    }

    [Fact]
    public async Task A_perform_answered_with_106_and_an_item_error_reports_the_expired_session()
    {
        var (nas, transport) = Setup(("SYNO.FileStation.Rename", 1, 2));
        nas.On("SYNO.FileStation.Rename", "rename", """{"success":false,"error":{"code":119,"errors":[{"code":400,"path":"/a"}]}}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new FileStationService(transport).RenameAsync("/a", "b"));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.Equal(400, Assert.Single(ex.ItemErrors).Code);
    }

    [Fact]
    public async Task Resume_does_not_accept_an_api_error_as_proof_of_a_live_session()
    {
        var nas = new FakeNas();
        using var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport, true) { Delay = (_, _) => Task.CompletedTask };

        var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"),
            (_, _) => throw DsmEnvelope.MapError(new DsmErrorBody(4562, null)));

        Assert.Equal(SessionResumeOutcome.Unverified, outcome);
        Assert.False(transport.HasSession);
    }

    // ------------------------------------------------------------ malformed UTF-8 identities

    private static HttpResponseMessage RawJson(byte[] body) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) { Headers = { ContentType = new("application/json") } } };

    private static byte[] ListingWithLatin1Name()
    {
        // "/docs/caf\xE9.txt": a Latin-1 byte, not valid UTF-8.
        var head = Encoding.UTF8.GetBytes("""{"success":true,"data":{"total":1,"offset":0,"files":[{"name":"caf""");
        var mid = Encoding.UTF8.GetBytes(""".txt","path":"/docs/caf""");
        var tail = Encoding.UTF8.GetBytes(""".txt","isdir":false}]}}""");
        return [.. head, 0xE9, .. mid, 0xE9, .. tail];
    }

    [Fact]
    public async Task A_path_repaired_from_malformed_utf8_is_listed_but_never_sent_to_a_mutation()
    {
        var (nas, transport) = Setup(("SYNO.FileStation.List", 1, 2), ("SYNO.FileStation.Delete", 1, 2), ("SYNO.FileStation.Rename", 1, 2));
        nas.OnFunc("SYNO.FileStation.List", "list", _ => RawJson(ListingWithLatin1Name()));
        nas.On("SYNO.FileStation.Delete", "start", """{"success":true,"data":{"taskid":"t"}}""");
        nas.On("SYNO.FileStation.Rename", "rename", """{"success":true,"data":{}}""");
        using var _ = transport;
        var service = new FileStationService(transport);

        var page = await service.ListAsync("/docs");
        var item = Assert.Single(page.Items);
        Assert.Equal("/docs/caf�.txt", item.Path);

        var delete = await Assert.ThrowsAsync<DsmException>(() => service.DeleteAsync([item.Path]));
        var rename = await Assert.ThrowsAsync<DsmException>(() => service.RenameAsync(item.Path, "new.txt"));

        Assert.Equal(DsmErrorKind.UnusableIdentifier, delete.Kind);
        Assert.Equal(DsmErrorKind.UnusableIdentifier, rename.Kind);
        Assert.Empty(nas.For("SYNO.FileStation.Delete", "start"));
        Assert.Empty(nas.For("SYNO.FileStation.Rename", "rename"));
    }

    [Theory]
    [InlineData("/docs/caf�.txt")]
    [InlineData("[\"/docs/caf\\ufffd.txt\"]")]
    [InlineData("[\"/docs/caf\\uFFFD.txt\"]")]
    public void Replacement_characters_are_refused_raw_or_json_escaped(string value)
    {
        var ex = Assert.Throws<DsmException>(() => DsmTransport.RequireExactText("path", value));
        Assert.Equal(DsmErrorKind.UnusableIdentifier, ex.Kind);
        Assert.Equal("path", ex.Detail);
        Assert.Equal("/docs/café.txt", DsmTransport.RequireExactText("path", "/docs/café.txt"));
    }

    [Fact]
    public async Task Upload_fields_and_file_names_follow_the_same_rule()
    {
        var (nas, transport) = Setup(("SYNO.FileStation.Upload", 1, 3));
        using var _ = transport;
        var local = Path.Combine(TestPaths.NewTempDirectory(), "a.txt");
        await File.WriteAllTextAsync(local, "x");

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.UploadFileAsync(
            new DsmApi("SYNO.FileStation.Upload", 3), new Dictionary<string, string> { ["path"] = "/caf�" }, local, "a.txt"));

        Assert.Equal(DsmErrorKind.UnusableIdentifier, ex.Kind);
        Assert.DoesNotContain(nas.Requests, r => r.Api == "SYNO.FileStation.Upload");
    }

    // ------------------------------------------------------------ exact numbers

    [Theory]
    [InlineData("""{"v":42}""", 42L)]
    [InlineData("""{"v":"42"}""", 42L)]
    [InlineData("""{"v":" -7 "}""", -7L)]
    [InlineData("""{"v":"100.0"}""", 100L)]
    [InlineData("""{"v":1e3}""", 1000L)]
    [InlineData("""{"v":9007199254740993}""", 9007199254740993L)]
    [InlineData("""{"v":"9223372036854775807"}""", long.MaxValue)]
    public void Exact_integers_are_read_exactly(string json, long expected) => Assert.Equal(expected, Flex.Long(Json(json), "v"));

    [Theory]
    [InlineData("""{"v":1.5}""")]
    [InlineData("""{"v":"1.9"}""")]
    [InlineData("""{"v":12345678901234567890}""")]
    [InlineData("""{"v":"12345678901234567890"}""")]
    [InlineData("""{"v":1.8446744073709552e19}""")]
    [InlineData("""{"v":9007199254740993.0}""")]
    [InlineData("""{"v":"NaN"}""")]
    [InlineData("""{"v":"Infinity"}""")]
    [InlineData("""{"v":"-Infinity"}""")]
    [InlineData("""{"v":""}""")]
    [InlineData("""{"v":true}""")]
    [InlineData("""{}""")]
    public void Fractions_huge_values_and_non_finite_text_are_unknown_not_truncated(string json)
    {
        Assert.Null(Flex.Long(Json(json), "v"));
        Assert.Null(Flex.Int(Json(json), "v"));
    }

    [Theory]
    [InlineData("""{"v":2147483648}""")]
    [InlineData("""{"v":-2147483649}""")]
    public void Int_reads_are_checked_never_wrapped(string json) => Assert.Null(Flex.Int(Json(json), "v"));

    [Theory]
    [InlineData("""{"v":"NaN"}""")]
    [InlineData("""{"v":"Infinity"}""")]
    [InlineData("""{"v":"-Infinity"}""")]
    [InlineData("""{"v":"1e400"}""")]
    public void Non_finite_numbers_are_unknown(string json)
    {
        Assert.Null(Flex.Double(Json(json), "v"));
        Assert.Null(Jx.Percent(Json(json), "v"));
        Assert.Null(Flex.Percent(Json(json), "v"));
        Assert.Null(Flex.Bool(Json(json), "v"));
    }

    [Fact]
    public void Sizes_counts_and_percentages_must_be_in_range()
    {
        Assert.Null(Flex.NonNegativeLong(Json("""{"v":-1}"""), "v"));
        Assert.Equal(0, Flex.NonNegativeLong(Json("""{"v":0}"""), "v"));
        Assert.Null(Flex.Percent(Json("""{"v":150}"""), "v"));
        Assert.Null(Flex.Percent(Json("""{"v":-5}"""), "v"));
        Assert.Equal(56, Flex.Percent(Json("""{"v":"55.5"}"""), "v"));
        Assert.Null(Jx.Percent(Json("""{"v":"-3 %"}"""), "v"));
    }

    [Theory]
    [InlineData("""{"v":"yes"}""", true)]
    [InlineData("""{"v":"ON"}""", true)]
    [InlineData("""{"v":1}""", true)]
    [InlineData("""{"v":"no"}""", false)]
    [InlineData("""{"v":"0"}""", false)]
    [InlineData("""{"v":0}""", false)]
    [InlineData("""{"v":"maybe"}""", null)]
    [InlineData("""{"v":""}""", null)]
    [InlineData("""{"v":0.5}""", null)]
    [InlineData("""{"v":null}""", null)]
    public void Unknown_booleans_stay_unknown(string json, bool? expected) => Assert.Equal(expected, Flex.Bool(Json(json), "v"));

    [Fact]
    public void A_fractional_or_huge_task_id_never_becomes_another_task()
    {
        Assert.Null(HyperBackupTask.Parse(Json("""{"task_id":1.9,"name":"n","state":"s","status":"none"}""")));
        Assert.Null(HyperBackupTask.Parse(Json("""{"task_id":"12345678901234567890","name":"n","state":"s","status":"none"}""")));
        Assert.Equal(9007199254740993L, HyperBackupTask.Parse(Json("""{"task_id":9007199254740993,"name":"n","state":"s","status":"none"}"""))!.TaskId);
    }

    [Fact]
    public void A_negative_size_is_unknown()
    {
        var item = FileStationItem.Parse(Json("""{"name":"a","path":"/a","isdir":false,"additional":{"size":-5}}"""));
        Assert.Null(item.Size);
    }

    // ------------------------------------------------------------ dates

    [Theory]
    [InlineData("99999999999999")]
    [InlineData("-62135596801")]
    [InlineData("253402300800")]
    [InlineData("\"NaN\"")]
    [InlineData("0")]
    public void Out_of_range_timestamps_are_unknown_instead_of_failing_the_listing(string mtime)
    {
        // Formerly FromUnixTimeSeconds threw ArgumentOutOfRangeException and the whole folder failed to load.
        var item = FileStationItem.Parse(Json("""{"name":"a","path":"/a","isdir":false,"additional":{"time":{"mtime":""" + mtime + "}}}"));
        Assert.Null(item.Modified);

        var version = HyperBackupVersion.Parse(Json("""{"version_id":"1","status":"ok","timestamp":""" + mtime + ""","complete_time":""" + mtime + "}"));
        Assert.Null(version!.Started);
        Assert.Null(version.Completed);
    }

    [Fact]
    public void The_last_representable_second_is_accepted()
    {
        Assert.Equal(DateTimeOffset.MaxValue.ToUnixTimeSeconds(), Flex.UnixSeconds(Json("""{"t":253402300799}"""), "t")!.Value.ToUnixTimeSeconds());
        Assert.Equal(1_700_000_000, Flex.UnixSeconds(Json("""{"t":"1700000000"}"""), "t")!.Value.ToUnixTimeSeconds());
    }

    // ------------------------------------------------------------ required flags and lists

    [Fact]
    public void A_file_without_a_readable_isdir_flag_is_rejected_not_assumed_to_be_a_file()
    {
        var missing = Assert.Throws<DsmException>(() => FileStationItem.Parse(Json("""{"name":"a","path":"/a"}""")));
        var garbage = Assert.Throws<DsmException>(() => FileStationItem.Parse(Json("""{"name":"a","path":"/a","isdir":"maybe"}""")));
        Assert.Equal(DsmErrorKind.Decoding, missing.Kind);
        Assert.Equal(DsmErrorKind.Decoding, garbage.Kind);
    }

    private static string SmbJson(string? omit = null, string? replaceWith = null)
    {
        var fields = SmbSettings.BoolFields.Select(f => (f, "false"))
            .Concat(SmbSettings.EnumFields.Select(f => (f, "1")))
            .Append(("enable_samba", "true")).Append(("workgroup", "\"WG\"")).Append(("wins", "\"\""))
            .Append(("disable_shadow_copy", "false")).Append(("enable_access_based_share_enum", "true"))
            .Where(p => p.Item1 != omit || replaceWith is not null)
            .Select(p => $"\"{p.Item1}\":{(p.Item1 == omit ? replaceWith : p.Item2)}");
        return "{\"success\":true,\"data\":{" + string.Join(",", fields) + "}}";
    }

    [Theory]
    [InlineData("enable_vetofile", null)]
    [InlineData("enable_samba", null)]
    [InlineData("disable_shadow_copy", null)]
    [InlineData("workgroup", null)]
    [InlineData("wins", null)]
    [InlineData("enable_op_lock", "\"maybe\"")]
    [InlineData("enable_ntlmv1_auth", "null")]
    public async Task Smb_settings_with_a_missing_or_unreadable_written_field_fail_instead_of_becoming_false(string field, string? replaceWith)
    {
        var (nas, transport) = Setup(("SYNO.Core.FileServ.SMB", 1, 3));
        nas.On("SYNO.Core.FileServ.SMB", "get", SmbJson(field, replaceWith));
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).GetSmbSettingsAsync());

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal(field, ex.Detail);
        Assert.Empty(nas.For("SYNO.Core.FileServ.SMB", "set"));
    }

    [Fact]
    public async Task Complete_smb_settings_still_load()
    {
        var (nas, transport) = Setup(("SYNO.Core.FileServ.SMB", 1, 3));
        nas.On("SYNO.Core.FileServ.SMB", "get", SmbJson());
        using var _ = transport;

        var settings = await new AdministrationService(transport).GetSmbSettingsAsync();

        Assert.True(settings.Enabled);
        Assert.True(settings.HidesUnauthorizedShares);
        Assert.Equal(SmbSettings.BoolFields.Length, settings.Flags.Count);
    }

    [Theory]
    [InlineData("""{"afp":true}""")]
    [InlineData("""{"cifs":"unknown"}""")]
    public async Task The_smb_transfer_log_flag_written_back_by_the_basic_apply_must_be_reported(string data)
    {
        var (nas, transport) = Setup(("SYNO.Core.SyslogClient.FileTransfer", 1, 1));
        nas.On("SYNO.Core.SyslogClient.FileTransfer", "get", "{\"success\":true,\"data\":" + data + "}");
        using var _ = transport;
        var service = new AdministrationService(transport);

        var ex = await Assert.ThrowsAsync<DsmException>(() => service.GetSmbTransferLogAsync());

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal("cifs", ex.Detail);
    }

    [Fact]
    public void Unreported_advanced_share_permissions_are_never_written_as_false()
    {
        var original = SharedFolder.Parse(Json("""{"name":"docs","vol_path":"/volume1","disable_list":true}"""))!;
        Assert.False(original.AdvancedPermissionsKnown);
        var draft = new ShareDraft("docs", "/volume1", "", false, false, false, false, false, false, 0, true, true, false, null);

        var ex = Assert.Throws<DsmException>(() => draft.ToUpdateInfo(original));
        Assert.Equal("advanceperm", ex.Detail);

        // Other fields can still be changed without touching advanceperm.
        var describe = draft with { DisableModify = false, Description = "new" };
        var info = describe.ToUpdateInfo(original)!;
        Assert.False(info.ContainsKey("advanceperm"));
        Assert.Equal("new", info["desc"]);
    }

    [Theory]
    [InlineData("""{"hour":25}""")]
    [InlineData("""{"minute":-1}""")]
    [InlineData("""{"hour":"7.5"}""")]
    [InlineData("""{"date_type":4294967296}""")]
    public void A_present_but_invalid_schedule_value_is_not_wrapped_or_zeroed(string json)
    {
        var ex = Assert.Throws<DsmException>(() => UsbCopySchedule.Parse(Json(json)));
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    [Fact]
    public void An_absent_schedule_value_keeps_the_documented_default()
    {
        var schedule = UsbCopySchedule.Parse(Json("""{"hour":7}"""));
        Assert.Equal(7, schedule.Hour);
        Assert.Equal(0, schedule.Minute);
    }

    [Theory]
    [InlineData("0.5")]
    [InlineData("134217728.5")]
    [InlineData("9007199254740993.0")]
    [InlineData("-1")]
    [InlineData("\"lots\"")]
    public void An_unreadable_container_memory_limit_is_not_turned_into_no_limit(string value)
    {
        var profile = JsonNode.Parse("{\"memory_limit\":" + value + "}")!.AsObject();
        var ex = Assert.Throws<DsmException>(() => ContainerProfile.MemoryLimitBytes(profile));
        Assert.Equal("memory_limit", ex.Detail);
    }

    [Fact]
    public void Container_memory_limits_are_read_exactly()
    {
        Assert.Equal(134217728, ContainerProfile.MemoryLimitBytes(JsonNode.Parse("""{"memory_limit":134217728}""")!.AsObject()));
        Assert.Equal(150_000_000L, ContainerProfile.MemoryLimitBytes(JsonNode.Parse("""{"memory_limit":150000000.0}""")!.AsObject()));
        Assert.Equal(1_048_576L, ContainerProfile.MemoryLimitBytes(JsonNode.Parse("""{"memory_limit":"1048576"}""")!.AsObject()));
        Assert.Equal(0, ContainerProfile.MemoryLimitBytes(JsonNode.Parse("""{"name":"web"}""")!.AsObject()));
    }

    // ------------------------------------------------------------ advertised future versions

    [Fact]
    public async Task Services_that_used_to_take_the_server_maximum_are_capped_at_their_contract()
    {
        var (nas, transport) = Setup(
            ("SYNO.SurveillanceStation.Camera", 1, 999), ("SYNO.DownloadStation.Task", 1, 999), ("SYNO.Core.FileServ.SMB", 1, 999));
        nas.On("SYNO.SurveillanceStation.Camera", "List", """{"success":true,"data":{"cameras":[]}}""");
        nas.On("SYNO.DownloadStation.Task", "list", """{"success":true,"data":{"tasks":[]}}""");
        nas.On("SYNO.Core.FileServ.SMB", "set", """{"success":true}""");
        using var _ = transport;

        await new SurveillanceService(transport).ListAsync();
        await new DownloadStationService(transport).ListAsync();
        await new AdministrationService(transport).SetServiceEnabledAsync(FileService.Smb, true);

        Assert.Equal("9", nas.For("SYNO.SurveillanceStation.Camera", "List").Single().Params["version"]);
        Assert.Equal("3", nas.For("SYNO.DownloadStation.Task", "list").Single().Params["version"]);
        Assert.Equal("3", nas.For("SYNO.Core.FileServ.SMB", "set").Single().Params["version"]);
    }

    [Fact]
    public async Task Stopping_a_background_task_only_targets_known_file_station_apis()
    {
        var (nas, transport) = Setup(("SYNO.Core.Upgrade", 1, 1));
        using var _ = transport;
        var task = new BackgroundTaskInfo("SYNO.Core.Upgrade", "t1", false, null, null, null, null, null, null);

        var ex = await Assert.ThrowsAsync<DsmException>(() => new FileStationService(transport).StopBackgroundTaskAsync(task));

        Assert.Equal(DsmErrorKind.UnsupportedApi, ex.Kind);
        Assert.Empty(nas.Requests);
    }

    // ------------------------------------------------------------ discovery paths

    [Theory]
    [InlineData("../../webman/index.cgi")]
    [InlineData("entry.cgi/..")]
    [InlineData("./entry.cgi")]
    [InlineData("/entry.cgi")]
    [InlineData("a//entry.cgi")]
    [InlineData("entry.cgi?api=SYNO.Core.Upgrade")]
    [InlineData("entry.cgi#x")]
    [InlineData("%2e%2e/entry.cgi")]
    [InlineData("entry.cgi\\x")]
    [InlineData("https://evil.example/entry.cgi")]
    [InlineData("entry cgi")]
    [InlineData("")]
    public void Unsafe_discovery_paths_are_rejected(string path) => Assert.False(DsmCapabilities.IsSafeApiPath(path));

    [Theory]
    [InlineData("entry.cgi")]
    [InlineData("query.cgi")]
    [InlineData("DownloadStation/task.cgi")]
    [InlineData("FileStation/file_share.cgi")]
    [InlineData("_______________________________________________________entry.cgi")]
    public void Known_dsm_paths_are_accepted(string path) => Assert.True(DsmCapabilities.IsSafeApiPath(path));

    [Fact]
    public async Task One_unsafe_entry_does_not_block_discovery_and_is_never_requested()
    {
        var handler = new DelegateHandler((request, _) =>
        {
            var query = request.RequestUri!.Query;
            return Task.FromResult(query.Contains("SYNO.API.Info", StringComparison.Ordinal)
                ? FakeNas.Json("""{"success":true,"data":{"SYNO.Good":{"path":"entry.cgi","minVersion":1,"maxVersion":1},"SYNO.Bad":{"path":"../x.cgi?a=b","minVersion":1,"maxVersion":1},"SYNO.Range":{"path":"entry.cgi","minVersion":3,"maxVersion":2}}}""")
                : FakeNas.Json("""{"success":true,"data":{}}"""));
        });
        using var transport = new DsmTransport(Endpoint, handler) { RetryDelay = TimeSpan.Zero };

        await transport.DiscoverAllAsync();

        Assert.True(transport.Capabilities.Supports("SYNO.Good"));
        Assert.False(transport.Capabilities.Supports("SYNO.Bad"));
        Assert.True(transport.Capabilities.IsRejected("SYNO.Bad"));
        Assert.True(transport.Capabilities.IsRejected("SYNO.Range"));
        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.SendAsync(new DsmApi("SYNO.Bad", 1), "get", authenticated: false));
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal("SYNO.Bad", ex.ApiName);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public void Build_url_refuses_an_unsafe_path_and_encodes_a_file_name_as_one_segment()
    {
        using var transport = new DsmTransport(Endpoint, new FakeNas());

        Assert.Equal(DsmErrorKind.Decoding, Assert.Throws<DsmException>(() => transport.BuildUrl("../entry.cgi", null)).Kind);

        var url = transport.BuildUrl("entry.cgi", new Dictionary<string, string> { ["api"] = "SYNO.X" }, "a b?c=d#e/../f.txt");
        Assert.Equal("nas.local", url.Host);
        Assert.Equal("/webapi/entry.cgi/a%20b%3Fc%3Dd%23e%2F..%2Ff.txt", url.AbsolutePath);
        Assert.Equal("?api=SYNO.X", url.Query);
        Assert.Equal(string.Empty, url.Fragment);
        Assert.Throws<ArgumentException>(() => transport.BuildUrl("entry.cgi", null, ".."));
        Assert.Throws<ArgumentException>(() => transport.BuildUrl("entry.cgi", null, "."));
    }

    // ------------------------------------------------------------ response size limits

    /// <summary>A non-seekable body with no Content-Length (sent chunked by a real server) that counts what was read from it.</summary>
    private sealed class EndlessStream(long length, byte fill) : Stream
    {
        public long Served { get; private set; }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count)
        {
            var n = (int)Math.Min(count, length - Served);
            Array.Fill(buffer, fill, offset, n);
            Served += n;
            return n;
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private const long HundredMegabytes = 100L * 1024 * 1024;

    [Fact]
    public async Task An_oversized_chunked_json_answer_is_cut_off_while_streaming()
    {
        var body = new EndlessStream(HundredMegabytes, (byte)' ');
        var handler = new DelegateHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(body) }));
        using var transport = new DsmTransport(Endpoint, handler)
        {
            RetryDelay = TimeSpan.Zero,
            Limits = new DsmResponseLimits { MaxJsonBytes = 1024 * 1024 },
        };

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.ResponseTooLarge, ex.Kind);
        Assert.InRange(body.Served, 1024 * 1024, 1024 * 1024 + 256 * 1024);
        Assert.Equal(1, handler.CallCount);
    }

    [Fact]
    public async Task A_declared_oversized_length_is_refused_before_reading()
    {
        var body = new EndlessStream(HundredMegabytes, (byte)' ');
        var handler = new DelegateHandler((_, _) =>
        {
            var content = new StreamContent(body);
            content.Headers.ContentLength = HundredMegabytes;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });
        using var transport = new DsmTransport(Endpoint, handler) { Limits = new DsmResponseLimits { MaxJsonBytes = 1024 } };

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());

        Assert.Equal(DsmErrorKind.ResponseTooLarge, ex.Kind);
        Assert.Equal(0, body.Served);
    }

    [Fact]
    public async Task Binary_and_text_bodies_have_their_own_limits_and_a_large_json_download_is_a_file()
    {
        // The third part: a JSON-labelled download above MaxErrorBodyBytes used to fail with
        // ResponseTooLarge, which refused every legitimate JSON file larger than the limit. MaxErrorBodyBytes is now the
        // window in which an answer can still be a DSM error envelope; a larger answer is the file and streams to disk.
        var (nas, transport) = Setup(("SYNO.SurveillanceStation.Camera", 1, 9), ("SYNO.Docker.Project", 1, 1), ("SYNO.FileStation.Download", 1, 2));
        transport.Limits = new DsmResponseLimits { MaxBinaryBytes = 4096, MaxTextBytes = 4096, MaxErrorBodyBytes = 4096 };
        nas.OnFunc("SYNO.SurveillanceStation.Camera", "GetSnapshot", _ => new HttpResponseMessage { Content = new StreamContent(new EndlessStream(HundredMegabytes, 0xFF)) });
        nas.OnFunc("SYNO.Docker.Project", "stream", _ => new HttpResponseMessage { Content = new StreamContent(new EndlessStream(HundredMegabytes, (byte)'a')) });
        var document = "{\"records\":[" + string.Join(",", Enumerable.Range(0, 4000)) + "]}"; // far above 4096 bytes
        nas.OnFunc("SYNO.FileStation.Download", "download", _ =>
        {
            var content = new StringContent(document, Encoding.UTF8, "application/json");
            return new HttpResponseMessage { Content = content };
        });
        using var _ = transport;
        var destination = Path.Combine(TestPaths.NewTempDirectory(), "out.json");
        await File.WriteAllTextAsync(destination, "precious");

        var snapshot = await Assert.ThrowsAsync<DsmException>(() => new SurveillanceService(transport).GetSnapshotAsync("1"));
        var text = await Assert.ThrowsAsync<DsmException>(() => transport.GetTextAsync(new DsmApi("SYNO.Docker.Project", 1), "stream", null, TimeSpan.FromSeconds(5)));
        var written = await transport.DownloadToFileAsync(new DsmApi("SYNO.FileStation.Download", 2), "download", null, destination);

        Assert.Equal(DsmErrorKind.ResponseTooLarge, snapshot.Kind);
        Assert.Equal(DsmErrorKind.ResponseTooLarge, text.Kind);
        Assert.Equal(document.Length, written);
        Assert.Equal(document, await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task Answers_within_the_limit_are_read_whole()
    {
        var (nas, transport) = Setup(("SYNO.Example", 1, 3));
        transport.Limits = new DsmResponseLimits { MaxJsonBytes = 200 };
        nas.On("SYNO.Example", "get", """{"success":true,"data":{"value":"ok"}}""");
        using var _ = transport;

        using var envelope = await transport.ReadAsync(new DsmApi("SYNO.Example", 3), "get");

        Assert.Equal("ok", envelope.RequireData().GetProperty("value").GetString());
    }
}
