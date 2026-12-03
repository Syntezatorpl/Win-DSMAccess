using System.Text;
using System.Text.Json;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Surveillance;
using DsmAccess.Core.UsbCopy;
using DsmAccess.Core.VirtualMachines;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>Contracts of the application modules: Hyper Backup, Download Station, USB Copy, VMM and Surveillance Station.</summary>
public class ApplicationModulesTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    private static (FakeNas Nas, DsmTransport Transport) Setup(params (string Api, int Min, int Max, string? Format)[] apis)
    {
        var nas = new FakeNas();
        foreach (var (api, min, max, format) in apis)
        {
            nas.Apis[api] = new FakeApi("entry.cgi", min, max, format);
        }

        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("sid", "token");
        return (nas, transport);
    }

    private static string Data(string json) => $$"""{"success":true,"data":{{json}}}""";

    private const string Ok = """{"success":true}""";

    // ------------------------------------------------------------ Hyper Backup

    [Fact]
    public async Task Hyper_backup_pins_task_to_version_1_and_versions_to_version_2()
    {
        var (nas, transport) = Setup(("SYNO.Backup.Task", 1, 2, "JSON"), ("SYNO.Backup.Version", 1, 2, "JSON"));
        nas.On("SYNO.Backup.Task", "list", Data("""{"task_list":[],"total":0}"""));
        nas.On("SYNO.Backup.Version", "list", Data("""{"version_info_list":[{"version_id":"3","status":"success","locked":false,"timestamp":100,"complete_time":160}],"total":1}"""));
        var service = new HyperBackupService(transport);

        await service.ListTasksAsync();
        var versions = await service.ListVersionsAsync(7);

        Assert.Equal("1", nas.For("SYNO.Backup.Task", "list").Single().Params["version"]);
        var request = nas.For("SYNO.Backup.Version", "list").Single();
        Assert.Equal("2", request.Params["version"]);
        Assert.Equal("7", request.Params["task_id"]);
        Assert.Equal("3", versions.Single().VersionId);
        Assert.Equal(TimeSpan.FromSeconds(60), versions.Single().Duration);
    }

    [Fact]
    public async Task Hyper_backup_reads_live_state_only_for_busy_tasks_and_never_infers_cancel()
    {
        var (nas, transport) = Setup(("SYNO.Backup.Task", 1, 2, "JSON"));
        nas.On("SYNO.Backup.Task", "list", Data("""
            {"task_list":[
              {"task_id":2,"name":"b-busy","state":"backupable","status":"backup","transfer_type":"image_local"},
              {"task_id":1,"name":"a-idle","state":"backupable","status":"none","type":"image:image_local"}]}
            """));
        nas.On("SYNO.Backup.Task", "status", Data("""{"task_id":2,"state":"backupable","status":"backup","progress":{"step":"data_backup","progress":"42","show_progress":true,"can_cancel":false}}"""));
        var service = new HyperBackupService(transport);

        var tasks = await service.ListTasksAsync();

        Assert.Equal(["a-idle", "b-busy"], tasks.Select(t => t.Name));
        Assert.Single(nas.For("SYNO.Backup.Task", "status"));
        var busy = tasks[1];
        Assert.True(busy.IsRunning);
        Assert.False(busy.CanCancel);
        Assert.Equal(42, busy.Live!.Progress!.Percentage);
        Assert.True(tasks[0].CanBackUp);
    }

    [Fact]
    public async Task Hyper_backup_cancel_sends_task_state_and_backup_sends_only_the_task_id()
    {
        var (nas, transport) = Setup(("SYNO.Backup.Task", 1, 2, "JSON"));
        nas.On("SYNO.Backup.Task", "cancel", Ok);
        nas.On("SYNO.Backup.Task", "backup", Ok);
        var service = new HyperBackupService(transport);
        var task = new HyperBackupTask(7, "t", 7, "x", "image", "image_local", "image", "backupable", "backup", null, false);

        await service.CancelAsync(task);
        await service.BackUpAsync(7);

        Assert.Equal("\"backupable\"", nas.For("SYNO.Backup.Task", "cancel").Single().Params["task_state"]);
        var backUp = nas.For("SYNO.Backup.Task", "backup").Single();
        Assert.False(backUp.Params.ContainsKey("task_state"));
    }

    [Fact]
    public async Task Hyper_backup_explorer_uses_a_bare_array_root_relative_nodes_and_the_backend_on_copy()
    {
        var (nas, transport) = Setup(
            ("SYNO.SDS.Backup.Client.Explore.Folder", 1, 1, "JSON"), ("SYNO.SDS.Backup.Client.Explore.File", 1, 1, "JSON"));
        nas.On("SYNO.SDS.Backup.Client.Explore.Folder", "list", Data("""[{"name":"Test","path":"Test","type":"Folder"},{"name":"a.txt","path":"a.txt","type":"File","size":"12","mtime":0}]"""));
        nas.On("SYNO.SDS.Backup.Client.Explore.File", "list", Data("""{"files":[{"name":"n.txt","path":"Test/n.txt","type":"File","size":5,"is_bad":true}]}"""));
        nas.On("SYNO.SDS.Backup.Client.Explore.File", "copy", Ok);
        nas.On("SYNO.SDS.Backup.Client.Explore.File", "restore", Ok);
        var service = new HyperBackupService(transport);

        var root = await service.GetRootAsync(7, "3");
        var folder = await service.ListEntriesAsync(7, "3", "/Test");
        await service.CopyAsync(7, "3", "Test", ["Test/n.txt"], "/volume1/Documents/2026", overwrite: false);
        // One entry, the measured shape; several entries in one restore are refused (HyperBackupRestoreTests).
        await service.RestoreInPlaceAsync(7, "3", "Test", ["Test/n.txt"]);

        Assert.True(root[0].IsFolder);
        Assert.Null(root[1].Modified);
        Assert.Equal("\"3\"", nas.For("SYNO.SDS.Backup.Client.Explore.Folder", "list").Single().Params["version_id"]);
        Assert.Equal("\"Test\"", nas.For("SYNO.SDS.Backup.Client.Explore.File", "list").Single().Params["node"]);
        Assert.True(folder.Single().IsDamaged);

        var copy = nas.For("SYNO.SDS.Backup.Client.Explore.File", "copy").Single().Params;
        Assert.Equal("\"HyperBackup-backend\"", copy["backend"]);
        Assert.Equal("[\"Test/n.txt\"]", copy["source_path"]);
        Assert.Equal("\"/volume1/Documents/2026\"", copy["dest_path"]);
        Assert.Equal("false", copy["overwrite"]);

        var restore = nas.For("SYNO.SDS.Backup.Client.Explore.File", "restore").Single().Params;
        Assert.Equal("true", restore["overwrite"]);
        Assert.Equal("\"Test/n.txt\"", restore["dest_path"]);
        Assert.Equal("[\"Test/n.txt\"]", restore["source_path"]);
    }

    [Fact]
    public void Hyper_backup_download_parameters_carry_a_single_path_string_and_a_fresh_id()
    {
        var parameters = HyperBackupService.DownloadParameters(7, "3", "Test", "Test/notes.txt", "id-1");
        var encoded = parameters.ToDictionary(p => p.Key, p => p.Value.Encoded("JSON"));

        Assert.Equal("\"Test/notes.txt\"", encoded["source_path"]);
        Assert.Equal("true", encoded["support_utf8_name"]);
        Assert.Equal("\"id-1\"", encoded["download_id"]);
        Assert.Equal("\"HyperBackup-backend\"", encoded["backend"]);
    }

    [Fact]
    public async Task Hyper_backup_download_appends_the_file_name_and_keeps_the_destination_when_dsm_answers_json()
    {
        var (nas, transport) = Setup(("SYNO.SDS.Backup.Client.Explore.File", 1, 1, "JSON"));
        nas.OnFunc("SYNO.SDS.Backup.Client.Explore.File", "download", _ => FakeNas.Json("""{"success":false,"error":{"code":4401}}"""));
        var service = new HyperBackupService(transport);
        var directory = TestPaths.NewTempDirectory();
        var destination = Path.Combine(directory, "notes.txt");
        await File.WriteAllTextAsync(destination, "keep me");

        await Assert.ThrowsAsync<DsmException>(() => service.DownloadAsync(7, "3", "Test", "Test/my notes.txt", "my notes.txt", destination));

        Assert.EndsWith("/webapi/entry.cgi/my%20notes.txt", nas.For("SYNO.SDS.Backup.Client.Explore.File", "download").Single().Uri.AbsolutePath);
        Assert.Equal("keep me", await File.ReadAllTextAsync(destination));
        Assert.Single(Directory.GetFiles(directory));
    }

    [Fact]
    public async Task Hyper_backup_download_writes_the_file_atomically()
    {
        var (nas, transport) = Setup(("SYNO.SDS.Backup.Client.Explore.File", 1, 1, "JSON"));
        nas.OnFunc("SYNO.SDS.Backup.Client.Explore.File", "download", _ => new HttpResponseMessage { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("payload")) });
        var service = new HyperBackupService(transport);
        var destination = Path.Combine(TestPaths.NewTempDirectory(), "out.bin");

        var bytes = await service.DownloadAsync(7, "3", "", "out.bin", "out.bin", destination);

        Assert.Equal(7, bytes);
        Assert.Equal("payload", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public void Hyper_backup_maps_share_paths_to_physical_paths_and_orders_folders_first()
    {
        var destinations = new[] { new HyperBackupDestination("Documents", "/Documents", "/volume1/Documents") };

        Assert.Equal("/volume1/Documents/2026", HyperBackupPaths.PhysicalPath("/Documents/2026", destinations));
        Assert.Equal("/volume1/Documents", HyperBackupPaths.PhysicalPath("/Documents", destinations));
        Assert.Null(HyperBackupPaths.PhysicalPath("/DocumentsX/a", destinations));
        Assert.Equal("a", HyperBackupPaths.Parent("a/b"));
        Assert.Equal(string.Empty, HyperBackupPaths.Parent("a"));

        var ordered = HyperBackupPaths.Order(
        [
            new HyperBackupEntry("b.txt", "b.txt", false, 1, null, false, false),
            new HyperBackupEntry("z", "z", true, null, null, false, false),
        ]).ToList();
        Assert.True(ordered[0].IsFolder);
    }

    [Fact]
    public void Hyper_backup_statistics_ignore_runs_without_an_end_time_and_destination_ignores_zero_integrity_time()
    {
        using var doc = JsonDocument.Parse("""
            {"source_previous_next_list":[{"end_time":0},{"end_time":200,"new_count":"3","modify_count":1,"delete_count":0,"source_size":"900"}],
             "target_previous_next_list":[{"end_time":0},{"end_time":200,"target_size":"500"}]}
            """);
        var stats = HyperBackupStatistics.Parse(doc.RootElement);

        Assert.Null(stats.PreviousRun);
        Assert.Equal(3, stats.LatestRun!.NewFiles);
        Assert.Equal(500, stats.LatestRun.TargetSize);

        using var target = JsonDocument.Parse("""{"capability":{"support_statistics":true},"last_detect_time":0}""");
        var parsed = HyperBackupTarget.Parse(target.RootElement);
        Assert.Null(parsed.LastIntegrityCheck);
        Assert.True(parsed.SupportsStatistics);
        Assert.False(parsed.SupportsDownload);
    }

    // ------------------------------------------------------------ Download Station

    [Fact]
    public async Task Download_station_lists_with_additional_blocks_and_derives_progress_and_actions()
    {
        var (nas, transport) = Setup(("SYNO.DownloadStation.Task", 1, 3, null));
        nas.On("SYNO.DownloadStation.Task", "list", Data("""
            {"tasks":[
              {"id":"dbid_1","title":"archive.zip","size":4096,"status":"downloading","additional":{"detail":{"destination":"downloads"},"transfer":{"size_downloaded":1024,"size_uploaded":16,"speed_download":500,"speed_upload":8}}},
              {"id":"dbid_2","title":"magnet","size":0,"status":"paused"}]}
            """));
        var tasks = await new DownloadStationService(transport).ListAsync();

        var request = nas.For("SYNO.DownloadStation.Task", "list").Single().Params;
        Assert.Equal("3", request["version"]);
        Assert.Equal("-1", request["limit"]);
        Assert.Equal("detail,transfer,file", request["additional"]);
        Assert.Equal(0.25, tasks[0].Progress);
        Assert.True(tasks[0].CanPause);
        Assert.Equal("downloads", tasks[0].Destination);
        Assert.Null(tasks[1].Progress);
        Assert.True(tasks[1].CanResume);
        Assert.False(tasks[1].CanPause);
    }

    [Fact]
    public async Task Download_station_sorts_ids_sends_nothing_for_an_empty_set_and_force_complete_on_delete()
    {
        var (nas, transport) = Setup(("SYNO.DownloadStation.Task", 1, 3, null));
        nas.On("SYNO.DownloadStation.Task", "pause", Ok);
        nas.On("SYNO.DownloadStation.Task", "delete", Ok);
        var service = new DownloadStationService(transport);

        await service.PauseAsync([]);
        await service.PauseAsync(["dbid_10", "dbid_2"]);
        await service.DeleteAsync(["dbid_1"], forceComplete: true);

        var pause = nas.For("SYNO.DownloadStation.Task", "pause").Single();
        Assert.Equal("dbid_10,dbid_2", pause.Params["id"]);
        var delete = nas.For("SYNO.DownloadStation.Task", "delete").Single();
        Assert.Equal("true", delete.Params["force_complete"]);
    }

    [Fact]
    public async Task Download_station_create_omits_an_empty_destination_and_statistics_failures_are_tolerated()
    {
        var (nas, transport) = Setup(("SYNO.DownloadStation.Task", 1, 3, null), ("SYNO.DownloadStation.Statistic", 1, 1, null));
        nas.On("SYNO.DownloadStation.Task", "create", Ok);
        nas.On("SYNO.DownloadStation.Statistic", "getinfo", """{"success":false,"error":{"code":105}}""");
        var service = new DownloadStationService(transport);

        await service.CreateAsync(" magnet:?xt=urn:btih:abc ", "  ");

        var create = nas.For("SYNO.DownloadStation.Task", "create").Single().Params;
        Assert.Equal("magnet:?xt=urn:btih:abc", create["uri"]);
        Assert.False(create.ContainsKey("destination"));
        Assert.Null(await service.GetStatisticAsync());
    }

    [Fact]
    public async Task Download_station_uploads_a_torrent_file_as_multipart_create()
    {
        var (nas, transport) = Setup(("SYNO.DownloadStation.Task", 1, 3, null));
        string? body = null;
        nas.OnFunc("SYNO.DownloadStation.Task", "create", request =>
        {
            body = request.Body;
            return FakeNas.Json(Ok);
        });
        var file = Path.Combine(TestPaths.NewTempDirectory(), "a.torrent");
        await File.WriteAllTextAsync(file, "d8:announce0:e");

        await new DownloadStationService(transport).CreateFromTorrentAsync(file, "downloads");

        var request = nas.For("SYNO.DownloadStation.Task", "create").Single();
        Assert.Equal(HttpMethod.Post, request.Method);
        Assert.Contains("filename=\"a.torrent\"", body);
        Assert.Contains("name=\"destination\"", body);
        Assert.Contains("d8:announce0:e", body);
    }

    // ------------------------------------------------------------ USB Copy

    private static UsbCopyTask Task(string status, bool? isDefault = false, bool? runnable = null, string strategy = "versioning", bool? removeSource = null) =>
        new(1, "t", "export_general", "/Documents", "/usbshare1/x", strategy, status, null, null, removeSource, null, null, null, null, null, null, null, null,
            null, null, runnable, isDefault, null, null, null);

    [Theory]
    [InlineData("initial", false, null, true, false)]
    [InlineData("successful", false, null, true, false)]
    [InlineData("failed", false, true, true, false)]
    [InlineData("failed", false, false, false, false)]
    [InlineData("copying", false, null, false, true)]
    [InlineData("waiting", false, null, false, true)]
    [InlineData("canceling", false, null, false, false)]
    public void Usb_copy_run_and_cancel_rules(string status, bool isDefault, bool? runnable, bool canRun, bool canCancel)
    {
        var task = Task(status, isDefault, runnable);
        Assert.Equal(canRun, task.CanRun);
        Assert.Equal(canCancel, task.CanCancel);
    }

    [Fact]
    public void Usb_copy_only_the_default_task_toggles_and_only_other_tasks_are_deleted()
    {
        Assert.True(Task("successful", isDefault: true).CanDisable);
        Assert.False(Task("successful", isDefault: false).CanDisable);
        Assert.True(Task("disabled", isDefault: true).CanEnable);
        Assert.False(Task("disabled", isDefault: true).CanDisable);
        Assert.False(Task("successful", isDefault: true).CanDelete);
        Assert.True(Task("successful", isDefault: false).CanDelete);
        Assert.False(Task("canceling", isDefault: false).CanDelete);
        Assert.False(Task("successful", isDefault: null).CanDelete);
        Assert.True(Task("successful", strategy: "mirror").RunIsHighImpact);
        Assert.True(Task("successful", strategy: "incremental", removeSource: true).RunIsHighImpact);
        Assert.False(Task("successful").RunIsHighImpact);
    }

    [Fact]
    public async Task Usb_copy_create_omits_null_optionals_and_normalizes_photo_import()
    {
        var (nas, transport) = Setup(("SYNO.USBCopy", 1, 1, "JSON"));
        nas.On("SYNO.USBCopy", "create", Data("""{"task_id":42}"""));
        var creation = new UsbCopyTaskCreation(
            UsbCopyTypes.ImportPhoto, "Photos", "/usbshare1", "/photo", "versioning", true, "smart_recycle", 32, false, null, null, null, null, true, true, true,
            UsbCopySchedule.Default(), UsbCopyFilter.DefaultFor(UsbCopyTypes.ImportPhoto));

        var id = await new UsbCopyService(transport).CreateAsync(creation);

        Assert.Equal(42, id);
        using var doc = JsonDocument.Parse(nas.For("SYNO.USBCopy", "create").Single().Params["task"]);
        var task = doc.RootElement;
        Assert.Equal("incremental", task.GetProperty("copy_strategy").GetString());
        Assert.False(task.TryGetProperty("enable_rotation", out _));
        Assert.False(task.TryGetProperty("rotation_policy", out _));
        Assert.False(task.TryGetProperty("max_version_count", out _));
        Assert.True(task.GetProperty("not_keep_dir_structure").GetBoolean());
        Assert.True(task.GetProperty("smart_create_date_dir").GetBoolean());
        Assert.True(task.GetProperty("rename_photo_video").GetBoolean());
        Assert.Equal("rename", task.GetProperty("conflict_policy").GetString());
        Assert.False(task.GetProperty("schedule_enabled").GetBoolean());
        Assert.Equal(JsonValueKind.Object, task.GetProperty("schedule_content").ValueKind);
        Assert.Equal(JsonValueKind.Object, task.GetProperty("filter").ValueKind);
    }

    [Fact]
    public void Usb_copy_task_settings_for_a_photo_import_are_forced_to_the_documented_values()
    {
        var settings = new UsbCopyTaskSettings(5, UsbCopyTypes.ImportPhoto, "p", "/usbshare1", "/photo", "versioning", true, "oldest_version", 10, true, false, false, false, "overwrite");
        var json = settings.ToJson();

        Assert.Equal("incremental", json["copy_strategy"]!.GetValue<string>());
        Assert.False(json["enable_rotation"]!.GetValue<bool>());
        Assert.True(json["not_keep_dir_structure"]!.GetValue<bool>());
        Assert.True(json["smart_create_date_dir"]!.GetValue<bool>());
        Assert.True(json["rename_photo_video"]!.GetValue<bool>());
        Assert.Equal("rename", json["conflict_policy"]!.GetValue<string>());
        Assert.Equal(14, json.Count);
    }

    [Fact]
    public void Usb_copy_filter_round_trips_the_default_export_filter_with_a_removed_extension_and_custom_rules()
    {
        var selection = UsbCopyFilterSelection.FromFilter(UsbCopyFilter.DefaultFor(UsbCopyTypes.ExportGeneral));
        Assert.True(selection.IncludesOtherFiles);
        selection.SelectedExtensions.Remove("mp3");
        Assert.Null(selection.AddRule("*.ABC"));
        Assert.Null(selection.AddRule("README"));

        var filter = selection.ToFilter();

        Assert.Equal(["*", "abc"], filter.WhiteList.Extensions);
        Assert.Equal(["*", "README"], filter.WhiteList.Names.OrderBy(n => n, StringComparer.Ordinal).ToList());
        Assert.Contains("mp3", filter.BlackList.Extensions);
        Assert.Contains(UsbCopyFilterSelection.ConfigFileName, filter.BlackList.Names);
        Assert.Equal(["abc"], filter.CustomizedList.Extensions);
    }

    [Fact]
    public void Usb_copy_filter_keeps_rules_the_editor_does_not_manage()
    {
        var original = new UsbCopyFilter(
            new UsbCopyRuleList(["*", "xyz"], ["*", "keep.txt"]),
            new UsbCopyRuleList(["mp3", "tmp"], [UsbCopyFilterSelection.ConfigFileName, "skip.db"]),
            UsbCopyRuleList.Empty);

        var filter = UsbCopyFilterSelection.FromFilter(original).ToFilter();

        Assert.Contains("xyz", filter.WhiteList.Extensions);
        Assert.Contains("keep.txt", filter.WhiteList.Names);
        Assert.Contains("tmp", filter.BlackList.Extensions);
        Assert.Contains("skip.db", filter.BlackList.Names);
        Assert.Contains("mp3", filter.BlackList.Extensions);
    }

    [Theory]
    [InlineData("a:b", "character")]
    [InlineData("*.", "extension")]
    [InlineData("*.a*", "extension")]
    [InlineData("na*me", "name")]
    public void Usb_copy_rule_validation(string rule, string problem)
    {
        var selection = UsbCopyFilterSelection.FromFilter(UsbCopyFilter.DefaultFor(UsbCopyTypes.ExportGeneral));
        Assert.Equal(problem, selection.AddRule(rule));
    }

    [Fact]
    public void Usb_copy_photo_filter_selects_images_and_videos_without_other_files()
    {
        var selection = UsbCopyFilterSelection.FromFilter(UsbCopyFilter.DefaultFor(UsbCopyTypes.ImportPhoto));

        Assert.False(selection.IncludesOtherFiles);
        Assert.Contains("jpg", selection.SelectedExtensions);
        Assert.Contains("mp4", selection.SelectedExtensions);
        Assert.DoesNotContain("mp3", selection.SelectedExtensions);
        Assert.Equal(34, UsbCopyFileCategory.Audio.Extensions.Count);
        Assert.Equal(52, UsbCopyFileCategory.Video.Extensions.Count); // the macOS source lists 52
        Assert.Equal(78, UsbCopyFileCategory.Image.Extensions.Count);
        Assert.Equal(21, UsbCopyFileCategory.Document.Extensions.Count);
    }

    [Fact]
    public async Task Usb_copy_trigger_without_a_schedule_is_built_locally_and_with_one_reads_the_scheduler_v2()
    {
        var (nas, transport) = Setup(("SYNO.USBCopy", 1, 1, "JSON"), ("SYNO.Core.TaskScheduler", 1, 4, "JSON"));
        nas.On("SYNO.Core.TaskScheduler", "get", Data("""{"enable":true,"schedule":{"date_type":0,"week_day":"1,3","date":"2026/08/03","repeat_date":0,"hour":4,"minute":30,"repeat_hour":0,"last_work_hour":0}}"""));
        var service = new UsbCopyService(transport);
        var without = Task("successful") with { ScheduleId = -1, RunWhenPlugIn = null, EjectWhenTaskDone = null };
        var with = Task("successful") with { ScheduleId = 9, RunWhenPlugIn = true, EjectWhenTaskDone = false };

        var local = await service.GetTriggerAsync(without);
        var remote = await service.GetTriggerAsync(with);

        Assert.False(local.RunWhenPlugIn);
        Assert.True(local.EjectWhenTaskDone);
        Assert.False(local.ScheduleEnabled);
        Assert.True(remote.ScheduleEnabled);
        Assert.Equal(new[] { 1, 3 }, remote.Schedule.Weekdays.OrderBy(d => d));
        Assert.Equal("2", nas.For("SYNO.Core.TaskScheduler", "get").Single().Params["version"]);
    }

    [Fact]
    public void Usb_copy_schedule_validates_weekdays_and_dates_strictly()
    {
        var schedule = UsbCopySchedule.Default(new DateTime(2026, 8, 3));

        Assert.True(schedule.HasSelectedWeekday);
        Assert.True(schedule.HasValidReferenceDate);
        Assert.False((schedule with { Date = "2026/02/31" }).HasValidReferenceDate);
        Assert.False((schedule with { WeekDay = "" }).HasSelectedWeekday);
        Assert.Equal("1,3,5", schedule.WithWeekdays([5, 1, 3]).WeekDay);
    }

    [Fact]
    public void Usb_copy_log_filter_omits_nulls_and_computes_day_boundaries()
    {
        var json = UsbCopyLogFilter.All.ToJson();

        Assert.Equal(13, json["log_desc_id_list"]!.AsArray().Count);
        Assert.Equal(7, json["log_type"]!.GetValue<int>());
        Assert.False(json.ContainsKey("key_word"));
        Assert.False(json.ContainsKey("from_timestamp"));

        var (from, to) = UsbCopyLogFilter.DayRange(new DateTime(2026, 8, 1, 15, 0, 0), new DateTime(2026, 8, 1, 3, 0, 0));
        Assert.Equal(86399, to - from);
    }

    [Fact]
    public void Usb_copy_log_entry_decodes_parameters_and_errors()
    {
        var entry = new UsbCopyLogEntry(103, 2, DateTimeOffset.FromUnixTimeSeconds(10), "[\"a\",\"b\"]", "-19", 4);

        Assert.Equal(["a", "b"], entry.ParameterItems);
        Assert.Equal(-19, entry.ErrorCode);
        Assert.True(entry.HasError);
        Assert.Equal(["plain"], new UsbCopyLogEntry(1, 1, DateTimeOffset.UnixEpoch, "plain", "0", null).ParameterItems);
        Assert.False(new UsbCopyLogEntry(1, 1, DateTimeOffset.UnixEpoch, null, "0", null).HasError);
        Assert.Empty(new UsbCopyLogEntry(1, 1, DateTimeOffset.UnixEpoch, "", null, null).ParameterItems);
        Assert.Null(new UsbCopyLogEntry(1, 1, DateTimeOffset.UnixEpoch, null, "oops", null).ErrorCode);
    }

    [Fact]
    public async Task Usb_copy_keeps_only_volumes_with_a_size_and_the_global_range_is_enforced()
    {
        var (nas, transport) = Setup(("SYNO.Core.Storage.Volume", 1, 1, "JSON"), ("SYNO.USBCopy", 1, 1, "JSON"));
        nas.On("SYNO.Core.Storage.Volume", "list", Data("""{"volumes":[{"volume_path":"/volume1","size_total_byte":"1000"},{"volume_path":"/volume2","size_total_byte":0}]}"""));
        var service = new UsbCopyService(transport);

        Assert.Equal(["/volume1"], await service.ListVolumesAsync());
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.SaveGlobalSettingsAsync(new UsbCopyGlobalSettings("/volume1", 3, true)));
        Assert.Equal(2, UsbCopyGlobalSettings.VolumeNumber("/volume2"));
        Assert.Null(UsbCopyGlobalSettings.VolumeNumber("/usbshare1"));
    }

    // ------------------------------------------------------------ Virtual Machine Manager

    [Fact]
    public async Task Vmm_lists_guests_and_maps_power_actions_to_the_documented_methods()
    {
        var (nas, transport) = Setup(("SYNO.Virtualization.API.Guest", 1, 1, null), ("SYNO.Virtualization.API.Guest.Action", 1, 1, null));
        nas.On("SYNO.Virtualization.API.Guest", "list", Data("""
            {"guests":[{"guest_id":"g1","guest_name":"web","status":"running","vcpu_num":2,"memory":2048,"autorun":1,
              "vnics":[{"vnic_id":"n1","network_name":"Default","mac":"00:11","ip":"10.0.0.5"}],"vdisks":[{"vdisk_id":"d1","size":1073741824}]}]}
            """));
        nas.On("SYNO.Virtualization.API.Guest.Action", "poweron", Ok);
        nas.On("SYNO.Virtualization.API.Guest.Action", "shutdown", Ok);
        nas.On("SYNO.Virtualization.API.Guest.Action", "poweroff", Ok);
        var service = new VirtualMachineService(transport);

        var guest = (await service.ListAsync()).Single();
        await service.PerformAsync("g1", VirtualMachinePowerAction.PowerOn);
        await service.PerformAsync("g1", VirtualMachinePowerAction.Shutdown);
        await service.PerformAsync("g1", VirtualMachinePowerAction.PowerOff);

        Assert.Equal("true", nas.For("SYNO.Virtualization.API.Guest", "list").Single().Params["additional"]);
        Assert.True(guest.IsRunning && guest.CanStop && !guest.CanStart);
        Assert.Equal(2048L * 1_048_576, guest.MemoryBytes);
        Assert.True(guest.AutoRun);
        Assert.Equal("10.0.0.5", guest.IpAddress);
        Assert.Equal("g1", nas.For("SYNO.Virtualization.API.Guest.Action", "poweroff").Single().Params["guest_id"]);
    }

    [Theory]
    [InlineData("shutdown", true, false)]
    [InlineData("crashed", true, false)]
    [InlineData("running", false, true)]
    [InlineData("booting", false, true)]
    [InlineData("shutting_down", false, false)]
    public void Vmm_start_and_stop_rules(string status, bool canStart, bool canStop)
    {
        var vm = new VirtualMachine("g", "n", status, null, null, null, 1, 1, false, [], []);
        Assert.Equal(canStart, vm.CanStart);
        Assert.Equal(canStop, vm.CanStop);
    }

    [Fact]
    public async Task Vmm_restart_waits_for_the_guest_to_stop_before_powering_on()
    {
        var (nas, transport) = Setup(("SYNO.Virtualization.API.Guest", 1, 1, null), ("SYNO.Virtualization.API.Guest.Action", 1, 1, null));
        nas.On("SYNO.Virtualization.API.Guest.Action", "shutdown", Ok);
        nas.On("SYNO.Virtualization.API.Guest.Action", "poweron", Ok);
        nas.On("SYNO.Virtualization.API.Guest", "list", Data("""{"guests":[{"guest_id":"g1","guest_name":"web","status":"shutting_down"}]}"""), Data("""{"guests":[{"guest_id":"g1","guest_name":"web","status":"shutdown"}]}"""));
        var service = new VirtualMachineService(transport);

        var restarted = await service.RestartAsync("g1", TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(1));

        Assert.True(restarted);
        Assert.Single(nas.For("SYNO.Virtualization.API.Guest.Action", "poweron"));
    }

    [Fact]
    public async Task Vmm_restart_does_not_power_on_when_the_guest_never_stops()
    {
        var (nas, transport) = Setup(("SYNO.Virtualization.API.Guest", 1, 1, null), ("SYNO.Virtualization.API.Guest.Action", 1, 1, null));
        nas.On("SYNO.Virtualization.API.Guest.Action", "shutdown", Ok);
        nas.On("SYNO.Virtualization.API.Guest", "list", Data("""{"guests":[{"guest_id":"g1","guest_name":"web","status":"running"}]}"""));
        var service = new VirtualMachineService(transport);

        var restarted = await service.RestartAsync("g1", TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(5));

        Assert.False(restarted);
        Assert.Empty(nas.For("SYNO.Virtualization.API.Guest.Action", "poweron"));
    }

    // ------------------------------------------------------------ Surveillance Station

    [Fact]
    public async Task Surveillance_lists_cameras_from_either_array_key_with_fallbacks()
    {
        var (nas, transport) = Setup(("SYNO.SurveillanceStation.Camera", 1, 9, null));
        nas.On("SYNO.SurveillanceStation.Camera", "List", Data("""
            {"camera":[{"id":"2","name":"Gate","status":1,"host":"10.0.0.9","port":554,"vendor":"Axis","model":"P1","videoCodec":3,"stream1":{"resolution":"1920x1080","fps":25},"recStatus":0},
                       {"id":"1","name":"Yard","status":7}]}
            """));

        var cameras = await new SurveillanceService(transport).ListAsync();

        var request = nas.For("SYNO.SurveillanceStation.Camera", "List").Single().Params;
        Assert.Equal("9", request["version"]);
        Assert.Equal("1", request["privCamType"]);
        Assert.Equal("true", request["streamInfo"]);
        Assert.Equal(["Gate", "Yard"], cameras.Select(c => c.Name).OrderByDescending(n => n).Reverse());
        var gate = cameras.Single(c => c.Id == "2");
        Assert.Equal("10.0.0.9:554", gate.AddressWithPort);
        Assert.Equal("1920x1080", gate.Resolution);
        Assert.Equal(25, gate.FramesPerSecond);
        Assert.Equal("H.264", SurveillanceCamera.CodecName(gate.VideoCodec));
        Assert.True(gate.IsAvailable);
        Assert.False(gate.Recording);
        Assert.False(cameras.Single(c => c.Id == "1").Enabled);
    }

    [Theory]
    [InlineData(9, "idList")]
    [InlineData(8, "cameraIds")]
    public async Task Surveillance_enable_uses_the_id_parameter_of_the_resolved_version(int max, string parameter)
    {
        var (nas, transport) = Setup(("SYNO.SurveillanceStation.Camera", 1, max, null));
        nas.On("SYNO.SurveillanceStation.Camera", "Enable", Ok);
        var service = new SurveillanceService(transport);

        await service.SetEnabledAsync([], true);
        await service.SetEnabledAsync(["10", "2"], true);

        Assert.Equal(parameter, SurveillanceService.IdParameterName(max));
        var request = nas.For("SYNO.SurveillanceStation.Camera", "Enable").Single();
        Assert.Equal("10,2", request.Params[parameter]);
    }

    [Fact]
    public async Task Surveillance_snapshot_needs_version_9_and_a_jpeg_body()
    {
        var (nas, transport) = Setup(("SYNO.SurveillanceStation.Camera", 1, 9, null));
        var jpeg = new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 1, 2 };
        nas.OnFunc("SYNO.SurveillanceStation.Camera", "GetSnapshot", _ => new HttpResponseMessage { Content = new ByteArrayContent(jpeg) });
        var service = new SurveillanceService(transport);

        Assert.Equal(jpeg, await service.GetSnapshotAsync("2"));
        var request = nas.For("SYNO.SurveillanceStation.Camera", "GetSnapshot").Single().Params;
        Assert.Equal("1", request["profileType"]);
        Assert.Equal("2", request["id"]);

        var (oldNas, oldTransport) = Setup(("SYNO.SurveillanceStation.Camera", 1, 8, null));
        await Assert.ThrowsAsync<DsmException>(() => new SurveillanceService(oldTransport).GetSnapshotAsync("2"));
        Assert.Empty(oldNas.For("SYNO.SurveillanceStation.Camera", "GetSnapshot"));

        // A JSON error body is not a JPEG.
        var (errorNas, errorTransport) = Setup(("SYNO.SurveillanceStation.Camera", 1, 9, null));
        errorNas.OnFunc("SYNO.SurveillanceStation.Camera", "GetSnapshot", _ => FakeNas.Json("""{"success":false,"error":{"code":400}}"""));
        await Assert.ThrowsAsync<DsmException>(() => new SurveillanceService(errorTransport).GetSnapshotAsync("2"));
        Assert.False(SurveillanceService.IsJpeg([0xFF, 0xD8]));
        Assert.True(SurveillanceService.IsJpeg([0xFF, 0xD8, 0x00]));
    }

    [Fact]
    public async Task Surveillance_recording_sends_start_or_stop_for_one_camera()
    {
        var (nas, transport) = Setup(("SYNO.SurveillanceStation.ExternalRecording", 1, 3, null));
        nas.On("SYNO.SurveillanceStation.ExternalRecording", "Record", Ok);
        var service = new SurveillanceService(transport);

        await service.SetRecordingAsync("2", start: true);
        await service.SetRecordingAsync("2", start: false);

        var requests = nas.For("SYNO.SurveillanceStation.ExternalRecording", "Record").ToList();
        Assert.Equal("start", requests[0].Params["action"]);
        Assert.Equal("stop", requests[1].Params["action"]);
        Assert.Equal("2", requests[0].Params["cameraId"]);
    }
}
