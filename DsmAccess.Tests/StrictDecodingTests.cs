using System.Text.Json;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;
using DsmAccess.Core.SystemStorage;
using DsmAccess.Core.UsbCopy;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// Values that are sent back (package type and channel, USB Copy
/// filter, trigger and task settings, the package update channel) are never replaced by a default when DSM sent them unreadably; unpaired
/// UTF-16 surrogate escapes follow the display-only repair policy; an impossible uptime is unknown; only the probe decides a resumed session;
/// a session end inside a compound sub-result ends the session. Each test failed on the code before the fix.
/// </summary>
public sealed class StrictWriteBackDecodingTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params string[] apis)
    {
        var nas = new FakeNas();
        foreach (var api in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", 1, 9, "JSON");
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, transport);
    }

    // ------------------------------------------------------------ package catalog entries

    private static PackageUpdate? CatalogEntry(string extra)
    {
        using var doc = JsonDocument.Parse(
            """{"id":"pkg","version":"1.0","link":"https://cdn.example/pkg.spk","md5":"0123456789abcdef0123456789abcdef","size":10,"source":"syno" """
                .TrimEnd() + extra + "}");
        return PackageUpdate.Parse(doc.RootElement);
    }

    [Theory]
    [InlineData("", 0, false)]                              // absent: DSM's default, as the macOS client reads a third-party entry
    [InlineData(",\"type\":null,\"beta\":null", 0, false)]
    [InlineData(",\"type\":\"0\",\"beta\":true", 0, true)]
    [InlineData(",\"type\":3,\"beta\":\"false\"", 3, false)]
    public void A_catalog_entry_keeps_the_type_and_channel_it_reports(string extra, int type, bool beta)
    {
        var entry = CatalogEntry(extra)!;
        Assert.Equal(type, entry.PackageType);
        Assert.Equal(beta, entry.IsBeta);
    }

    [Theory]
    [InlineData(",\"type\":4294967297")]                    // an unchecked cast wrapped this into type 1
    [InlineData(",\"type\":\"x\"")]                         // became type 0
    [InlineData(",\"type\":1.5")]
    [InlineData(",\"type\":-1")]
    [InlineData(",\"beta\":\"maybe\"")]                     // became the stable channel
    [InlineData(",\"beta\":2.5")]
    public void A_catalog_entry_whose_type_or_channel_cannot_be_read_is_not_offered(string extra) => Assert.Null(CatalogEntry(extra));

    // ------------------------------------------------------------ package settings

    private static string Settings(string channel) =>
        """{"success":true,"data":{"enable_autoupdate":true,"autoupdateall":false,"autoupdateimportant":true,"enable_dsm":true,"enable_email":false,"update_channel":""" + channel + "}}";

    [Theory]
    [InlineData("\"preview\"")]
    [InlineData("\"\"")]
    [InlineData("1")]
    public async Task An_update_channel_that_is_neither_beta_nor_stable_is_not_written_back_as_stable(string channel)
    {
        var (nas, transport) = Setup("SYNO.Core.Package.Setting");
        nas.On("SYNO.Core.Package.Setting", "get", Settings(channel));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new PackageService(transport).GetSettingsAsync());
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
    }

    [Theory]
    [InlineData("\"BETA\"", true)]
    [InlineData("\"stable\"", false)]
    [InlineData("true", true)]
    [InlineData("false", false)]
    public async Task The_measured_channel_values_are_read(string channel, bool beta)
    {
        var (nas, transport) = Setup("SYNO.Core.Package.Setting");
        nas.On("SYNO.Core.Package.Setting", "get", Settings(channel));
        using var _ = transport;

        Assert.Equal(beta, (await new PackageService(transport).GetSettingsAsync()).BetaChannel);
    }

    // ------------------------------------------------------------ container network removal

    [Fact]
    public async Task A_status_code_beyond_int_is_unknown_instead_of_wrapped()
    {
        var (nas, transport) = Setup("SYNO.Docker.Network");
        nas.On("SYNO.Docker.Network", "remove", """{"success":true,"data":{"failed":[{"network":"app","statusCode":4294967300}]}}""");
        using var _ = transport;

        var failure = await new ContainerService(transport).RemoveNetworkAsync("app");

        Assert.Null(failure!.StatusCode); // (int)4294967300 was 4
    }

    // ------------------------------------------------------------ USB Copy filter

    private const string GoodList = """{"extensions":["jpg"],"names":["a.txt"]}""";

    private static string Filter(string white = GoodList, string? black = GoodList, string customized = GoodList)
    {
        var lists = new List<string> { "\"white_list\":" + white, "\"customized_list\":" + customized };
        if (black is not null)
        {
            lists.Add("\"black_list\":" + black);
        }

        return "{\"success\":true,\"data\":{\"task_filter\":{" + string.Join(",", lists) + "}}}";
    }

    [Theory]
    [InlineData(null, "black_list")]
    [InlineData("[]", "black_list")]
    [InlineData("""{"names":[]}""", "black_list.extensions")]
    [InlineData("""{"extensions":"jpg","names":[]}""", "black_list.extensions")]
    [InlineData("""{"extensions":["jpg",5],"names":[]}""", "black_list.extensions")]
    [InlineData("""{"extensions":[],"names":[null]}""", "black_list.names")]
    public async Task A_filter_that_cannot_be_read_whole_is_refused_instead_of_written_back_narrower_or_broader(string? black, string field)
    {
        var (nas, transport) = Setup("SYNO.USBCopy");
        nas.On("SYNO.USBCopy", "get_filter", Filter(black: black));
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new UsbCopyService(transport).GetFilterAsync(1));

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal(field, ex.Detail);
    }

    [Fact]
    public async Task A_complete_filter_is_written_back_exactly_as_it_was_read()
    {
        var (nas, transport) = Setup("SYNO.USBCopy");
        nas.On("SYNO.USBCopy", "get_filter", Filter(black: """{"extensions":["tmp"," b "],"names":[""]}"""));
        nas.On("SYNO.USBCopy", "set_filter", """{"success":true}""");
        using var _ = transport;
        var service = new UsbCopyService(transport);

        var filter = await service.GetFilterAsync(1);
        await service.SaveFilterAsync(1, filter);

        Assert.Equal(["tmp", " b "], filter.BlackList.Extensions);
        Assert.Equal([""], filter.BlackList.Names);
        using var sent = JsonDocument.Parse(nas.For("SYNO.USBCopy", "set_filter").Single().Params["task_filter"]);
        Assert.Equal("""{"extensions":["tmp"," b "],"names":[""]}""", sent.RootElement.GetProperty("black_list").GetRawText());
    }

    // ------------------------------------------------------------ USB Copy trigger

    private static UsbCopyTask Task(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return UsbCopyTask.Parse(doc.RootElement)!;
    }

    private const string BaseTask = """{"id":1,"name":"t","type":"export_general","source_path":"/a","destination_path":"/b","copy_strategy":"versioning","status":"successful" """;

    private static UsbCopyTask TaskWith(string extra) => Task(BaseTask.TrimEnd() + extra + "}");

    [Theory]
    [InlineData("""{"enable":true}""", "schedule")]
    [InlineData("""{"enable":true,"schedule":null}""", "schedule")]
    [InlineData("""{"enable":"maybe","schedule":{"hour":4}}""", "enable")]
    [InlineData("""{"enable":0.5,"schedule":{"hour":4}}""", "enable")]
    public async Task A_scheduler_answer_that_cannot_be_read_whole_is_refused_instead_of_replaced_by_defaults(string data, string field)
    {
        var (nas, transport) = Setup("SYNO.USBCopy", "SYNO.Core.TaskScheduler");
        nas.On("SYNO.Core.TaskScheduler", "get", "{\"success\":true,\"data\":" + data + "}");
        using var _ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new UsbCopyService(transport).GetTriggerAsync(TaskWith(",\"schedule_id\":9")));

        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal(field, ex.Detail);
    }

    [Fact]
    public async Task An_absent_enable_flag_keeps_the_measured_meaning_off()
    {
        var (nas, transport) = Setup("SYNO.USBCopy", "SYNO.Core.TaskScheduler");
        nas.On("SYNO.Core.TaskScheduler", "get", """{"success":true,"data":{"schedule":{"hour":4,"minute":30}}}""");
        using var _ = transport;

        var trigger = await new UsbCopyService(transport).GetTriggerAsync(TaskWith(",\"schedule_id\":9"));

        Assert.False(trigger.ScheduleEnabled);
        Assert.Equal(4, trigger.Schedule.Hour);
    }

    [Theory]
    [InlineData(",\"run_when_plug_in\":\"maybe\"", "run_when_plug_in")]
    [InlineData(",\"eject_when_task_done\":7.5", "eject_when_task_done")]
    public async Task A_trigger_flag_the_task_reports_unreadably_is_not_written_back_as_a_default(string extra, string field)
    {
        var (_, transport) = Setup("SYNO.USBCopy");
        using var __ = transport;

        var ex = await Assert.ThrowsAsync<DsmException>(() => new UsbCopyService(transport).GetTriggerAsync(TaskWith(extra)));
        Assert.Equal(field, ex.Detail);
    }

    // ------------------------------------------------------------ USB Copy task settings and running

    [Fact]
    public void A_task_of_an_unknown_direction_cannot_be_edited()
    {
        // Formerly the editor showed and saved an unknown direction as export_general.
        var task = Task("""{"id":1,"name":"t","type":"export_cloud","source_path":"/a","destination_path":"/b","copy_strategy":"versioning","status":"successful"}""");
        Assert.Equal("type", task.EditBlocker);
        var ex = Assert.Throws<DsmException>(task.RequireEditable);
        Assert.Equal(DsmErrorKind.Decoding, ex.Kind);
        Assert.Equal("type", ex.Detail);
        TaskWith(string.Empty).RequireEditable(); // a known task passes
    }

    [Theory]
    [InlineData(",\"remove_src_file\":\"maybe\"", "remove_src_file")]
    [InlineData(",\"enable_rotation\":2.5", "enable_rotation")]
    [InlineData(",\"not_keep_dir_structure\":\"\"", "not_keep_dir_structure")]
    [InlineData(",\"smart_create_date_dir\":\"x\"", "smart_create_date_dir")]
    [InlineData(",\"rename_photo_video\":[]", "rename_photo_video")]
    [InlineData(",\"rotation_policy\":\"keep_all\"", "rotation_policy")]
    [InlineData(",\"conflict_policy\":\"skip\"", "conflict_policy")]
    [InlineData(",\"max_version_count\":\"lots\"", "max_version_count")]
    [InlineData(",\"max_version_count\":0", "max_version_count")]
    [InlineData(",\"max_version_count\":70000", "max_version_count")]
    public void A_task_with_a_written_back_setting_the_editor_cannot_represent_cannot_be_edited(string extra, string field)
    {
        var task = TaskWith(extra);
        Assert.Contains(field, task.Unsupported);
        Assert.Equal(field, task.EditBlocker);
    }

    [Fact]
    public void An_unknown_copy_mode_blocks_the_editor_and_running_it_asks_first()
    {
        var task = Task("""{"id":1,"name":"t","type":"export_general","source_path":"/a","destination_path":"/b","copy_strategy":"sync_v2","status":"successful"}""");

        Assert.Equal("copy_strategy", task.EditBlocker);
        Assert.True(task.RunIsHighImpact);
    }

    [Fact]
    public void An_unreadable_delete_source_flag_makes_running_the_task_ask_first()
    {
        var task = Task("""{"id":1,"name":"t","type":"export_general","source_path":"/a","destination_path":"/b","copy_strategy":"incremental","status":"successful","remove_src_file":"maybe"}""");
        Assert.True(task.RunIsHighImpact);
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"remove_src_file\":false,\"enable_rotation\":true,\"rotation_policy\":\"smart_recycle\",\"max_version_count\":256,\"conflict_policy\":\"overwrite\"")]
    [InlineData(",\"remove_src_file\":null,\"rotation_policy\":null")]
    public void A_task_with_known_or_absent_settings_stays_editable_and_running_a_versioning_task_does_not_ask(string extra)
    {
        var task = TaskWith(extra);

        Assert.Null(task.EditBlocker);
        Assert.Empty(task.Unsupported);
        Assert.False(task.RunIsHighImpact);
    }

    [Fact]
    public void A_version_count_outside_the_editor_range_does_not_block_a_mode_that_does_not_use_it()
    {
        var task = Task("""{"id":1,"name":"t","type":"export_general","source_path":"/a","destination_path":"/b","copy_strategy":"incremental","status":"successful","max_version_count":0}""");
        Assert.Null(task.EditBlocker);
    }

    // ------------------------------------------------------------ uptime bound

    [Theory]
    [InlineData(long.MaxValue)]
    [InlineData(253402300800L)]
    [InlineData(-1L)]
    public void An_uptime_that_is_not_a_real_duration_is_unknown(long uptime)
    {
        var identity = NasUpgradeIdentity.From(new NasInfo("DS920+", "S1", "DSM 7.2", null, uptime, null, null));
        Assert.Null(identity.UptimeSeconds);
    }

    [Fact]
    public void A_real_uptime_is_kept()
    {
        Assert.Equal(864000, NasUpgradeIdentity.From(new NasInfo("DS920+", "S1", "DSM 7.2", null, 864000, null, null)).UptimeSeconds);
        Assert.Equal(253402300799L, NasUpgradeIdentity.UsableUptime(253402300799L));
    }

    // ------------------------------------------------------------ resume: only the probe decides

    [Theory]
    [InlineData(106)]
    [InlineData(119)]
    [InlineData(105)]
    public async Task An_error_code_of_the_unauthenticated_discovery_neither_ends_nor_proves_a_resumed_session(int code)
    {
        var nas = new FakeNas { InfoOverride = _ => FakeNas.Json("{\"success\":false,\"error\":{\"code\":" + code + "}}") };
        using var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        var auth = new DsmAuthenticationService(transport);

        var outcome = await auth.ResumeAsync(new StoredDsmSession("S", "T"));

        Assert.Equal(SessionResumeOutcome.Unverified, outcome); // before: 106/119 deleted the stored session (Expired), 105 resumed it
        Assert.DoesNotContain(nas.Requests, r => r.Api == "SYNO.DSM.Info");
        Assert.False(transport.HasSession);
    }

    // ------------------------------------------------------------ nested session end

    private static string TempSpk()
    {
        var path = Path.Combine(TestPaths.NewTempDirectory(), "app.spk");
        File.WriteAllText(path, "spk-bytes");
        return path;
    }

    private static PlanRig ManualRig(string compound)
    {
        var rig = new PlanRig();
        rig.Nas.On("SYNO.Core.Package.Installation", "upload", PlanRig.Envelope("""{"task_id":"up1","id":"Manual","name":"Manual App","version":"2.1-3","status":"non_installed"}"""));
        rig.Nas.On("SYNO.Core.Package", "feasibility_check", """{"success":true}""");
        rig.Compound(compound);
        rig.Nas.On("SYNO.Core.Package.Installation", "clean", """{"success":true}""");
        return rig;
    }

    [Theory]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(119)]
    public async Task A_session_end_reported_by_a_compound_sub_request_ends_the_session_once(int code)
    {
        using var rig = ManualRig(PlanRig.Envelope("""{"has_fail":true,"result":[{"success":true},{"success":false,"error":{"code":""" + code + "}}]}"));
        var ended = new List<int>();
        rig.Transport.SessionEnded += (_, e) => ended.Add(e.Code);

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallManualAsync(TempSpk()));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.Equal([code], ended);
        Assert.False(rig.Transport.HasSession);
        Assert.Single(rig.Calls("SYNO.Entry.Request", "request")); // nothing repeated; the cleanup cannot be sent without a session
        Assert.Empty(rig.Calls("SYNO.Core.Package.Installation", "clean"));
    }

    [Fact]
    public async Task An_ordinary_sub_request_failure_does_not_end_the_session()
    {
        using var rig = ManualRig(PlanRig.Envelope("""{"has_fail":true,"result":[{"success":true},{"success":false,"error":{"code":4501}}]}"""));
        var ended = 0;
        rig.Transport.SessionEnded += (_, _) => ended++;

        var ex = await Assert.ThrowsAsync<DsmException>(() => rig.Service.InstallManualAsync(TempSpk()));

        Assert.Equal(4501, ex.Code);
        Assert.Equal(0, ended);
        Assert.True(rig.Transport.HasSession);
    }

    // ------------------------------------------------------------ unknown numbers are not reformatted

    [Theory]
    [InlineData("""{"limit":12345678901234567890,"ratio":1.10,"tiny":1e-400}""")]
    [InlineData("""[9007199254740993,-0,0.30000000000000004]""")]
    public void Unedited_numbers_are_written_back_with_the_text_the_nas_sent(string json)
    {
        using var doc = JsonDocument.Parse(json);
        Assert.Equal(json, Jx.ToJson(Jx.Clone(doc.RootElement)));
    }
}

/// <summary>Unpaired UTF-16 surrogate escapes follow the same display-only repair as malformed UTF-8.</summary>
public sealed class SurrogateRepairTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    /// <summary>JSON text with '~' standing for a backslash, so that the escapes under test stay escapes in this source file.</summary>
    private static string J(string text) => text.Replace('~', '\\');

    private static readonly string Replacement = ((char)0xFFFD).ToString();

    [Theory]
    [InlineData("""{"n":"a~ud800b"}""", """{"n":"a~ufffdb"}""")]
    [InlineData("""{"n":"a~uDC00"}""", """{"n":"a~ufffd"}""")]
    [InlineData("""{"n":"~udc00~ud800"}""", """{"n":"~ufffd~ufffd"}""")]   // a low before a high is no pair
    [InlineData("""{"n":"~ud800~u0041"}""", """{"n":"~ufffd~u0041"}""")]   // a high followed by a non-surrogate escape
    [InlineData("""{"n":"~ud800"}""", """{"n":"~ufffd"}""")]
    [InlineData("""{"n":"~~~ud800"}""", """{"n":"~~~ufffd"}""")]           // an escaped backslash, then the escape
    public void Unpaired_surrogate_escapes_become_the_replacement_escape(string json, string expected)
    {
        Assert.Equal(J(expected), DsmEnvelope.RepairUnpairedSurrogates(J(json), out var repaired));
        Assert.True(repaired);
    }

    [Theory]
    [InlineData("""{"n":"~ud83d~ude00"}""")]  // a valid escaped pair (an emoji)
    [InlineData("""{"n":"~~ud800"}""")]       // an escaped backslash followed by text: no escape at all
    [InlineData("""{"n":"~u00e9~"~~~n"}""")]
    [InlineData("""{"n":"~uZZZZ"}""")]        // malformed: left for the parser to refuse
    [InlineData("""{"n":"plain"}""")]
    public void Valid_pairs_other_escapes_and_malformed_escapes_are_left_alone(string json)
    {
        var text = J(json);
        Assert.Same(text, DsmEnvelope.RepairUnpairedSurrogates(text, out var repaired));
        Assert.False(repaired);
    }

    [Fact]
    public void A_raw_unpaired_surrogate_in_text_is_repaired_too()
    {
        var json = "{\"n\":\"a" + (char)0xD800 + "b\"}";
        Assert.Equal(J("""{"n":"a~ufffdb"}"""), DsmEnvelope.RepairUnpairedSurrogates(json, out var repaired));
        Assert.True(repaired);
        var pair = "{\"n\":\"" + char.ConvertFromUtf32(0x1F600) + "\"}";
        Assert.Same(pair, DsmEnvelope.RepairUnpairedSurrogates(pair, out var pairRepaired));
        Assert.False(pairRepaired);
    }

    [Fact]
    public void A_valid_answer_is_not_flagged()
    {
        using var envelope = DsmEnvelope.Parse(J("""{"success":true,"data":{"name":"~ud83d~ude00 caf~u00e9"}}"""));
        Assert.False(envelope.RepairedInvalidUtf8);
        Assert.Equal(char.ConvertFromUtf32(0x1F600) + " caf" + (char)0xE9, envelope.RequireData().GetProperty("name").GetString());
    }

    [Fact]
    public void A_repaired_answer_is_flagged_and_shows_the_replacement_character()
    {
        using var envelope = DsmEnvelope.Parse(J("""{"success":true,"data":{"name":"a~udfffb"}}"""));
        Assert.True(envelope.RepairedInvalidUtf8);
        Assert.Equal("a" + Replacement + "b", envelope.RequireData().GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_name_with_an_unpaired_surrogate_is_listed_and_never_sent_back()
    {
        // Formerly the escape made JsonElement.GetString throw InvalidOperationException, so the whole folder failed to load.
        var nas = new FakeNas();
        nas.Apis["SYNO.FileStation.List"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        nas.Apis["SYNO.FileStation.Rename"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        nas.Apis["SYNO.FileStation.Delete"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        nas.OnFunc("SYNO.FileStation.List", "list", _ => FakeNas.Json(
            J("""{"success":true,"data":{"total":2,"offset":0,"files":[{"name":"a~ud800b","path":"/docs/a~ud800b","isdir":false},{"name":"ok","path":"/docs/ok","isdir":true}]}}""")));
        nas.On("SYNO.FileStation.Rename", "rename", """{"success":true,"data":{}}""");
        nas.On("SYNO.FileStation.Delete", "start", """{"success":true,"data":{"taskid":"t"}}""");
        using var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        var service = new FileStationService(transport);

        var page = await service.ListAsync("/docs");

        Assert.Equal(["/docs/a" + Replacement + "b", "/docs/ok"], page.Items.Select(i => i.Path));
        var rename = await Assert.ThrowsAsync<DsmException>(() => service.RenameAsync(page.Items[0].Path, "c"));
        var delete = await Assert.ThrowsAsync<DsmException>(() => service.DeleteAsync([page.Items[0].Path]));
        Assert.Equal(DsmErrorKind.UnusableIdentifier, rename.Kind);
        Assert.Equal(DsmErrorKind.UnusableIdentifier, delete.Kind);
        Assert.Empty(nas.For("SYNO.FileStation.Rename", "rename"));
        Assert.Empty(nas.For("SYNO.FileStation.Delete", "start"));
    }
}

/// <summary>The refusals of strict decoding and of the version negotiation have their own Polish and English texts.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class StrictDecodingTextTests
{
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

    [Fact]
    public void A_refused_field_is_named_in_both_languages_without_the_english_diagnostic()
    {
        var ex = new DsmException(DsmErrorKind.Decoding, "Missing or unreadable \"enable_samba\".") { Detail = "enable_samba" };

        var (pl, en) = Both(() => FileStationForm.ErrorText(ex));

        Assert.Contains("„enable_samba”", pl);
        Assert.Contains("\"enable_samba\"", en);
        Assert.Contains("niepełna lub nieczytelna", pl);
        Assert.Contains("incomplete or unreadable", en);
        Assert.DoesNotContain(ex.Message, pl);
        Assert.DoesNotContain(ex.Message, en);
    }

    [Theory]
    [InlineData("invalid JSON")]
    [InlineData("unsafe API path")]
    [InlineData(null)]
    public void A_detail_that_is_not_a_field_name_is_not_shown_as_one(string? detail)
    {
        var (pl, en) = Both(() => FileStationForm.ErrorText(new DsmException(DsmErrorKind.Decoding, "x") { Detail = detail }));

        Assert.DoesNotContain("pole", pl);
        Assert.DoesNotContain("field", en);
        Assert.NotEqual(pl, en);
    }

    [Fact]
    public void A_version_range_without_a_common_version_has_its_own_text()
    {
        var (pl, en) = Both(() => FileStationForm.ErrorText(new DsmException(DsmErrorKind.UnsupportedApiVersion, "UnsupportedApiVersion: SYNO.X")));

        Assert.Contains("DSM", pl);
        Assert.Contains("DSM", en);
        Assert.DoesNotContain("UnsupportedApiVersion", pl);
        Assert.DoesNotContain("UnsupportedApiVersion", en);
    }

    [Fact]
    public void The_usb_copy_refusals_exist_in_both_languages()
    {
        var edit = Both(() => Strings.UsEditUnsupported("Kopia", "copy_strategy"));
        var run = Both(() => Strings.UsRunUnknownMessage("Kopia"));

        Assert.Contains("„copy_strategy”", edit.Pl);
        Assert.Contains("\"copy_strategy\"", edit.En);
        Assert.Contains("DSM", edit.Pl);
        Assert.Contains("DSM", edit.En);
        Assert.Contains("„Kopia”", run.Pl);
        Assert.Contains("\"Kopia\"", run.En);
        Assert.NotEqual(run.Pl, run.En);
    }
}
