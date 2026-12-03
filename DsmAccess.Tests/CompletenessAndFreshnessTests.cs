using System.Text.Json;
using System.Windows.Forms;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Surveillance;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>Shared fixtures of the completeness and freshness tests: a fake NAS with a session and JSON helpers.</summary>
internal static class CompletenessRig
{
    public static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);

    public static (FakeNas Nas, DsmTransport Transport) Setup(params (string Api, int Min, int Max, string? Format)[] apis)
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

    public static HttpResponseMessage Data(string json) => FakeNas.Json("{\"success\":true,\"data\":" + json + "}");

    public static HttpResponseMessage Error(int code) => FakeNas.Json("{\"success\":false,\"error\":{\"code\":" + code + "}}");

    public static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting: " + what);
            await Task.Delay(5);
        }
    }
}

/// <summary>Per-object reads are bounded, keep their order, stop at a session end and honour cancellation.</summary>
public sealed class BoundedReadTests
{
    [Fact]
    public async Task At_most_the_bound_runs_at_once_and_results_keep_the_input_order()
    {
        var inFlight = 0;
        var peak = 0;
        var items = Enumerable.Range(0, 12).ToList();

        var results = await BoundedReads.ReadEachAsync(items, async (i, token) =>
        {
            var now = Interlocked.Increment(ref inFlight);
            InterlockedMax(ref peak, now);
            await Task.Delay(15 - i, token);
            Interlocked.Decrement(ref inFlight);
            return i * 10;
        }, maxConcurrency: 3);

        Assert.Equal(items.Select(i => i * 10), results.Select(r => r.Value));
        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.InRange(peak, 2, 3); // backpressure: never more than the bound, and actually concurrent
    }

    [Fact]
    public async Task A_session_end_stops_the_reads_not_started_and_is_rethrown_not_reported_per_object()
    {
        var started = 0;
        var items = Enumerable.Range(0, 20).ToList();

        var error = await Assert.ThrowsAsync<DsmException>(() => BoundedReads.ReadEachAsync(items, async (i, token) =>
        {
            Interlocked.Increment(ref started);
            await Task.Yield();
            if (i == 1)
            {
                throw new DsmException(DsmErrorKind.SessionExpired, "119") { Code = 119 };
            }

            await Task.Delay(50, token);
            return i;
        }, maxConcurrency: 2));

        Assert.Equal(DsmErrorKind.SessionExpired, error.Kind);
        Assert.True(started < items.Count, $"started {started} of {items.Count}");
    }

    [Fact]
    public async Task Other_failures_belong_to_their_object_only()
    {
        var results = await BoundedReads.ReadEachAsync(new[] { "a", "b", "c" }, (s, _) =>
            s == "b" ? Task.FromException<string>(new DsmException(DsmErrorKind.ApiError, "4400") { Code = 4400 }) : Task.FromResult(s.ToUpperInvariant()));

        Assert.Equal("A", results[0].Value);
        Assert.False(results[1].Succeeded);
        Assert.Equal(4400, Assert.IsType<DsmException>(results[1].Failure).Code);
        Assert.Equal("C", results[2].Value);
    }

    [Fact]
    public async Task The_callers_cancellation_is_a_cancellation()
    {
        using var cts = new CancellationTokenSource();
        var task = BoundedReads.ReadEachAsync(Enumerable.Range(0, 8).ToList(), async (i, token) =>
        {
            if (i == 2)
            {
                cts.Cancel();
            }

            await Task.Delay(Timeout.Infinite, token);
            return i;
        }, maxConcurrency: 4, cts.Token);

        var error = await Record.ExceptionAsync(() => task);
        Assert.True(error is not null && DsmException.IsCancellation(error), error?.GetType().Name);
    }

    [Theory]
    [InlineData(3, 3L, ListCompleteness.Complete, 3L)]
    [InlineData(3, 5L, ListCompleteness.Incomplete, 5L)]
    [InlineData(3, null, ListCompleteness.Unconfirmed, null)]
    [InlineData(3, 2L, ListCompleteness.Unconfirmed, null)] // a total below the count is not a total of this list
    public void A_list_read_in_one_request_is_complete_only_with_a_matching_total(int received, long? total, ListCompleteness expected, long? kept)
    {
        var reading = ListReading<int>.FromAll(Enumerable.Range(0, received).ToList(), total, cap: 100, DateTimeOffset.UnixEpoch);

        Assert.Equal(expected, reading.Completeness);
        Assert.Equal(kept, reading.ReportedTotal);
        Assert.Equal(received, reading.Items.Count);
    }

    [Fact]
    public void A_list_beyond_the_bound_is_cut_and_incomplete_even_with_a_matching_total()
    {
        var reading = ListReading<int>.FromAll(Enumerable.Range(0, 12).ToList(), 12, cap: 10, DateTimeOffset.UnixEpoch);

        Assert.Equal(ListCompleteness.Incomplete, reading.Completeness);
        Assert.Equal(10, reading.Items.Count);
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int current;
        while (value > (current = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, current) != current)
        {
        }
    }
}

/// <summary>The Hyper Backup task list reads live states bounded, propagates a session end and shows stale states as stale.</summary>
public sealed class HyperBackupFreshnessTests
{
    private const string TaskApi = "SYNO.Backup.Task";

    private static string Busy(params long[] ids) =>
        "{\"task_list\":[" + string.Join(",", ids.Select(id => $$"""{"task_id":{{id}},"name":"t{{id}}","state":"backupable","status":"backup"}""")) + "]}";

    private static HttpResponseMessage State(long id, int percent) =>
        CompletenessRig.Data("{\"task_id\":" + id + ",\"state\":\"backupable\",\"status\":\"backup\",\"progress\":{\"step\":\"data_backup\",\"progress\":" + percent
            + ",\"show_progress\":true,\"can_cancel\":true}}");

    [Theory]
    [InlineData(106)]
    [InlineData(107)]
    [InlineData(119)]
    public async Task An_expired_session_in_a_status_read_ends_the_list_and_the_session(int code)
    {
        var (nas, transport) = CompletenessRig.Setup((TaskApi, 1, 2, "JSON"));
        nas.OnFunc(TaskApi, "list", _ => CompletenessRig.Data(Busy(1, 2, 3)));
        nas.OnFunc(TaskApi, "status", r => r.Params["task_id"] == "2" ? CompletenessRig.Error(code) : State(long.Parse(r.Params["task_id"]), 10));
        var ended = 0;
        transport.SessionEnded += (_, _) => ended++;

        var error = await Assert.ThrowsAsync<DsmException>(() => new HyperBackupService(transport).ReadTasksAsync(null));

        Assert.Equal(DsmErrorKind.SessionExpired, error.Kind);
        Assert.False(transport.HasSession);
        Assert.Equal(1, ended);
    }

    [Fact]
    public async Task A_failed_status_read_marks_only_that_task_and_keeps_the_earlier_state_as_stale_with_its_time()
    {
        var time = new ManualTimeProvider();
        var (nas, transport) = CompletenessRig.Setup((TaskApi, 1, 2, "JSON"));
        nas.OnFunc(TaskApi, "list", _ => CompletenessRig.Data(Busy(1, 2)));
        var secondRound = false; // one responder whose answer the test switches (queued answers would be consumed in order)
        nas.OnFunc(TaskApi, "status", r => !secondRound ? State(long.Parse(r.Params["task_id"]), 40)
            : r.Params["task_id"] == "2" ? CompletenessRig.Error(4400) : State(1, 55));
        var service = new HyperBackupService(transport, time);
        var first = await service.ReadTasksAsync(null);
        var firstReadAt = first.ReadAt;

        time.Advance(TimeSpan.FromSeconds(3));
        secondRound = true;
        var second = await service.ReadTasksAsync(first.Tasks);

        var fresh = second.Tasks[0];
        Assert.Null(fresh.LiveFailure);
        Assert.Equal(55, fresh.Live!.Progress!.Percentage);
        Assert.True(fresh.CanCancel);

        var stale = second.Tasks[1];
        Assert.True(stale.LiveUnavailable);
        Assert.Null(stale.Live);
        Assert.Equal(40, stale.PreviousLive!.Progress!.Percentage);
        Assert.Equal(firstReadAt, stale.PreviousLiveReadAt);
        Assert.NotEqual(second.ReadAt, stale.PreviousLiveReadAt);
        Assert.False(stale.CanCancel); // a stale progress block never offers an action
        Assert.False(stale.CanBackUp);
        Assert.True(stale.IsRunning); // the list itself (current) still says it runs
        Assert.Equal([stale], second.Unavailable);

        // A third failed read keeps the same stale state and its original time.
        time.Advance(TimeSpan.FromSeconds(3));
        var third = await service.ReadTasksAsync(second.Tasks);
        Assert.Equal(firstReadAt, third.Tasks[1].PreviousLiveReadAt);
    }

    [Fact]
    public async Task Status_reads_run_bounded_and_every_busy_task_is_read_once()
    {
        var (nas, transport) = CompletenessRig.Setup((TaskApi, 1, 2, "JSON"));
        nas.OnFunc(TaskApi, "list", _ => CompletenessRig.Data(Busy(1, 2, 3, 4, 5, 6, 7)));
        var inFlight = 0;
        var peak = 0;
        var release = new TaskCompletionSource();
        nas.OnAsync(TaskApi, "status", async (r, token) =>
        {
            var now = Interlocked.Increment(ref inFlight);
            lock (nas)
            {
                peak = Math.Max(peak, now);
            }

            await release.Task.WaitAsync(token);
            Interlocked.Decrement(ref inFlight);
            return State(long.Parse(r.Params["task_id"]), 1);
        });

        var reading = new HyperBackupService(transport).ReadTasksAsync(null);
        await CompletenessRig.WaitUntilAsync(() => Volatile.Read(ref inFlight) == HyperBackupService.StatusConcurrency, "the bound to be reached");
        await Task.Delay(50);
        Assert.Equal(HyperBackupService.StatusConcurrency, Volatile.Read(ref inFlight));
        release.SetResult();
        var list = await reading;

        Assert.Equal(HyperBackupService.StatusConcurrency, peak);
        Assert.Equal(7, nas.For(TaskApi, "status").Count());
        Assert.All(list.Tasks, t => Assert.NotNull(t.Live));
    }

    [Fact]
    public async Task Cancelling_the_list_while_status_reads_wait_is_a_cancellation()
    {
        var (nas, transport) = CompletenessRig.Setup((TaskApi, 1, 2, "JSON"));
        nas.OnFunc(TaskApi, "list", _ => CompletenessRig.Data(Busy(1, 2, 3)));
        nas.OnAsync(TaskApi, "status", async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return CompletenessRig.Error(100);
        });
        using var cts = new CancellationTokenSource();

        var reading = new HyperBackupService(transport).ReadTasksAsync(null, cts.Token);
        await CompletenessRig.WaitUntilAsync(() => nas.For(TaskApi, "status").Any(), "a status read");
        cts.Cancel();

        var error = await Record.ExceptionAsync(() => reading);
        Assert.True(error is not null && DsmException.IsCancellation(error), error?.GetType().Name);
    }

    [Theory]
    [InlineData("none", true)]
    [InlineData("backup", false)]
    [InlineData("canceling", false)]
    [InlineData("defragmenting", false)] // an unknown status is not proof that nothing runs
    public void A_backup_may_be_started_only_from_the_measured_idle_status(string status, bool canStart)
    {
        var task = new HyperBackupTask(1, "t", 1, "t.hbk", "image", "image_local", "image", "backupable", status, null, false);

        Assert.Equal(canStart, task.CanBackUp);
    }

    [Fact]
    public async Task Unreported_progress_figures_and_log_counters_stay_unknown()
    {
        var (nas, transport) = CompletenessRig.Setup((TaskApi, 1, 2, "JSON"), ("SYNO.SDS.Backup.Client.Common.Log", 1, 1, "JSON"));
        nas.OnFunc(TaskApi, "status", _ => CompletenessRig.Data("""{"task_id":1,"state":"backupable","status":"backup","progress":{"step":"data_backup","show_progress":true}}"""));
        nas.OnFunc("SYNO.SDS.Backup.Client.Common.Log", "list", _ => CompletenessRig.Data("""{"log_list":[]}"""));
        var service = new HyperBackupService(transport);

        var progress = (await service.GetStateAsync(1))!.Progress!;
        var log = await service.GetLogAsync(1);

        Assert.Null(progress.Percentage);
        Assert.Null(progress.TotalSize);
        Assert.Null(progress.ProcessedSize);
        Assert.Null(log.ReportedErrors);
        Assert.Null(log.ReportedTotal);
        Assert.Equal(0, log.ErrorCount); // display default kept for the log window
    }
}

/// <summary>The end of a run is judged from DSM's versions and log counters; leaving "running" alone is never success.</summary>
public sealed class HyperBackupRunOutcomeTests
{
    private static readonly HyperBackupTask Nightly = new(7, "nightly", 7, "t.hbk", "image", "image_local", "image", "backupable", "none", null, false);
    private static readonly DateTimeOffset Seen = new(2026, 11, 21, 10, 0, 0, TimeSpan.Zero);

    private static HyperBackupVersion V(string id, string status) => new(id, status, false, false, null, null);

    private static HyperBackupRunEvidence E(long? errors, params HyperBackupVersion[] versions) => new(versions, errors, 0, Seen);

    private static HyperBackupRunResult Judge(HyperBackupRunEvidence? before, HyperBackupRunEvidence? after, bool cancel = false) =>
        HyperBackupRunJudge.Judge(Nightly, before, after, cancel, Seen, Seen.AddMinutes(5));

    [Fact]
    public void A_backup_that_logged_errors_and_recorded_no_version_after_running_failed()
    {
        var result = Judge(E(1, V("1", "success")), E(3, V("1", "success")));

        Assert.Equal(HyperBackupRunOutcome.Failed, result.Outcome);
        Assert.Equal(HyperBackupRunReason.ErrorsLogged, result.Reason);
        Assert.Equal(2, result.NewErrors);
    }

    [Fact]
    public void The_version_that_was_in_progress_decides_the_outcome()
    {
        Assert.Equal(HyperBackupRunOutcome.Succeeded, Judge(E(0, V("1", "success"), V("2", "backup")), E(0, V("1", "success"), V("2", "success"))).Outcome);
        Assert.Equal(HyperBackupRunOutcome.Cancelled, Judge(E(0, V("2", "backup")), E(1, V("2", "cancel"))).Outcome);
        var still = Judge(E(0, V("2", "backup")), E(0, V("2", "backup")));
        Assert.Equal((HyperBackupRunOutcome.Unknown, HyperBackupRunReason.VersionStillInProgress), (still.Outcome, still.Reason));
    }

    [Fact]
    public void A_new_successful_version_is_success_and_new_errors_are_kept_with_it()
    {
        var result = Judge(E(0, V("1", "success")), E(2, V("1", "success"), V("3", "success")));

        Assert.Equal(HyperBackupRunOutcome.Succeeded, result.Outcome);
        Assert.Equal("3", result.VersionId);
        Assert.Equal(2, result.NewErrors);
    }

    [Fact]
    public void A_status_the_program_does_not_know_is_failure_only_with_new_errors()
    {
        var quiet = Judge(E(0), E(0, V("4", "partial")));
        var noisy = Judge(E(0), E(5, V("4", "partial")));

        Assert.Equal((HyperBackupRunOutcome.Unknown, HyperBackupRunReason.VersionOtherStatus, "partial"), (quiet.Outcome, quiet.Reason, quiet.VersionStatus));
        Assert.Equal((HyperBackupRunOutcome.Failed, HyperBackupRunReason.VersionOtherStatusWithErrors), (noisy.Outcome, noisy.Reason));
    }

    [Fact]
    public void Without_evidence_the_outcome_is_unknown_never_success()
    {
        Assert.Equal(HyperBackupRunReason.NoEvidence, Judge(E(0, V("1", "success")), E(0, V("1", "success"))).Reason);
        Assert.Equal(HyperBackupRunReason.NoEvidence, Judge(E(5, V("1", "success")), E(1, V("1", "success"))).Reason); // log cleared: unknown
        Assert.Equal(HyperBackupRunReason.NoEvidence, Judge(E(null), E(null)).Reason);
        Assert.Equal(HyperBackupRunReason.AmbiguousVersions, Judge(E(0), E(0, V("5", "success"), V("6", "success"))).Reason);
        Assert.Equal(HyperBackupRunReason.BaselineUnavailable, Judge(null, E(0, V("5", "success"))).Reason);
        Assert.Equal(HyperBackupRunReason.EvidenceUnreadable, Judge(E(0), null).Reason);
        foreach (var r in new[] { Judge(E(0), E(0)), Judge(null, null), Judge(E(0), null) })
        {
            Assert.Equal(HyperBackupRunOutcome.Unknown, r.Outcome);
        }
    }

    [Fact]
    public void The_tracker_follows_a_run_across_refreshes_and_keeps_the_result_for_the_session()
    {
        var tracker = new HyperBackupRunTracker();
        var running = Nightly with { Status = "backup" };
        var cancelling = Nightly with { Status = "canceling" };

        Assert.Equal([running], tracker.Observe([running], Seen).Started);
        Assert.Empty(tracker.Observe([running], Seen.AddSeconds(3)).Started); // the same run, not a new one
        tracker.SetBaseline(7, E(0, V("1", "success")));
        tracker.Observe([cancelling], Seen.AddSeconds(6));
        Assert.True(tracker.IsWatching(7));
        Assert.Equal(Seen, tracker.WatchedSince(7));

        var transitions = tracker.Observe([Nightly], Seen.AddSeconds(9));
        var (task, watch) = Assert.Single(transitions.Ended);
        Assert.True(watch.CancelRequested);
        var result = tracker.Complete(task, watch, E(1, V("1", "success"), V("2", "cancel")), Seen.AddSeconds(10));

        Assert.Equal(HyperBackupRunOutcome.Cancelled, result.Outcome);
        Assert.False(tracker.IsWatching(7));
        Assert.Same(result, tracker.LastResult(7)); // readable later (the window may be closed and reopened)
        Assert.Empty(tracker.Observe([Nightly], Seen.AddSeconds(12)).Ended);
    }

    [Fact]
    public void A_watched_task_that_disappears_from_the_list_is_kept_as_unknown()
    {
        var tracker = new HyperBackupRunTracker();
        tracker.Observe([Nightly with { Status = "backup" }], Seen);

        tracker.Observe([], Seen.AddSeconds(3));

        var result = tracker.LastResult(7)!;
        Assert.Equal((HyperBackupRunOutcome.Unknown, HyperBackupRunReason.TaskGone, "nightly"), (result.Outcome, result.Reason, result.TaskName));
    }

    [Fact]
    public async Task The_evidence_is_the_version_list_and_the_counters_of_the_first_log_page()
    {
        var (nas, transport) = CompletenessRig.Setup(("SYNO.Backup.Version", 1, 2, "JSON"), ("SYNO.SDS.Backup.Client.Common.Log", 1, 1, "JSON"));
        nas.OnFunc("SYNO.Backup.Version", "list", _ => CompletenessRig.Data("""{"version_info_list":[{"version_id":"4","status":"cancel"}]}"""));
        nas.OnFunc("SYNO.SDS.Backup.Client.Common.Log", "list", _ => CompletenessRig.Data("""{"total":3,"error_count":2,"warn_count":0,"log_list":[{"event":"x","level":"err","time":"2026/08/03 04:42:19"}]}"""));

        var evidence = await new HyperBackupService(transport).ReadRunEvidenceAsync(7);

        Assert.Equal("cancel", Assert.Single(evidence.Versions).Status);
        Assert.Equal(2, evidence.LogErrors);
        Assert.Equal(0, evidence.LogWarnings);
        var log = nas.For("SYNO.SDS.Backup.Client.Common.Log", "list").Single().Params;
        Assert.Equal("0", log["offset"]);
        Assert.Equal("1", log["limit"]);
    }
}

/// <summary>Restoring is one entry per request, the measured shape; several entries are refused before anything is sent.</summary>
public sealed class HyperBackupRestoreTests
{
    private const string Explore = "SYNO.SDS.Backup.Client.Explore.File";

    [Fact]
    public async Task An_ambiguous_multi_item_restore_in_place_is_refused_and_nothing_is_sent()
    {
        var (nas, transport) = CompletenessRig.Setup((Explore, 1, 1, "JSON"));
        nas.OnFunc(Explore, "restore", _ => FakeNas.Json("""{"success":true}"""));
        var service = new HyperBackupService(transport);

        await Assert.ThrowsAsync<ArgumentException>(() => service.RestoreInPlaceAsync(7, "3", "Test", ["Test/a.txt", "Other/b.txt"]));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RestoreInPlaceAsync(7, "3", "Test", Array.Empty<string>()));
        await Assert.ThrowsAsync<ArgumentException>(() => service.RestoreInPlaceAsync(7, "3", "Test", string.Empty));

        Assert.Empty(nas.For(Explore, "restore"));
    }

    [Fact]
    public async Task A_multi_item_copy_is_refused_too_because_it_is_not_measured()
    {
        var (nas, transport) = CompletenessRig.Setup((Explore, 1, 1, "JSON"));
        nas.OnFunc(Explore, "copy", _ => FakeNas.Json("""{"success":true}"""));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            new HyperBackupService(transport).CopyAsync(7, "3", "", ["a.txt", "b.txt"], "/volume1/Documents", overwrite: false));

        Assert.Empty(nas.For(Explore, "copy"));
    }

    [Fact]
    public async Task One_entry_is_restored_to_its_own_path_with_the_measured_parameters()
    {
        var (nas, transport) = CompletenessRig.Setup((Explore, 1, 1, "JSON"));
        nas.OnFunc(Explore, "restore", _ => FakeNas.Json("""{"success":true}"""));

        await new HyperBackupService(transport).RestoreInPlaceAsync(7, "3", "Test", "Test/notes");

        var request = Assert.Single(nas.For(Explore, "restore")).Params;
        Assert.Equal("[\"Test/notes\"]", request["source_path"]);
        Assert.Equal("\"Test/notes\"", request["dest_path"]);
        Assert.Equal("true", request["overwrite"]);
        Assert.Equal("\"restore\"", request["action"]);
        Assert.Equal("\"HyperBackup-backend\"", request["backend"]);
    }
}

/// <summary>The upload/paste conflict check reads the whole target folder page by page and never trusts a partial read.</summary>
public sealed class FolderNameScanTests
{
    private const string List = "SYNO.FileStation.List";

    /// <summary>Serves a folder of <paramref name="count"/> files named f000.. with the given paging faults.</summary>
    private static (FakeNas Nas, FileStationService Service) Folder(
        int count, bool total = true, bool ignoreOffset = false, bool ignoreLimit = false, Func<int, int>? totalForOffset = null,
        bool echoWrongOffset = false, int? endAfter = null, string? extraName = null)
    {
        var names = Enumerable.Range(0, count).Select(i => $"f{i:000}").ToList();
        if (extraName is not null)
        {
            names[^1] = extraName;
        }

        var (nas, transport) = CompletenessRig.Setup((List, 1, 2, null));
        nas.OnFunc(List, "list", r =>
        {
            var offset = ignoreOffset ? 0 : int.Parse(r.Params["offset"]);
            var limit = int.Parse(r.Params["limit"]);
            var take = ignoreLimit || limit <= 0 ? names.Count : limit;
            var visible = endAfter is { } end ? names.Take(end).ToList() : names;
            var page = visible.Skip(offset).Take(take)
                .Select(n => JsonSerializer.Serialize(new { name = n, path = "/docs/" + n, isdir = n.StartsWith('d') }));
            var head = (total ? $"\"total\":{totalForOffset?.Invoke(offset) ?? names.Count}," : string.Empty) + $"\"offset\":{(echoWrongOffset ? 0 : offset)},";
            return CompletenessRig.Data("{" + head + "\"files\":[" + string.Join(",", page) + "]}");
        });
        return (nas, new FileStationService(transport));
    }

    private static IEnumerable<string> Offsets(FakeNas nas) => nas.For(List, "list").Select(r => r.Params["offset"]);

    [Fact]
    public async Task A_conflict_outside_the_loaded_page_is_found_in_a_multi_page_folder()
    {
        var (nas, service) = Folder(8);

        var scan = await service.FindExistingNamesAsync("/docs", ["f007", "f001", "new.txt"], pageSize: 3);

        Assert.True(scan.Complete);
        Assert.Equal(["f001", "f007"], scan.Found.Order());
        Assert.Equal(8, scan.Listed);
        Assert.Equal(["0", "3", "6"], Offsets(nas));
        Assert.All(nas.For(List, "list"), r => Assert.Equal("3", r.Params["limit"]));
    }

    [Fact]
    public async Task An_ignored_offset_is_detected_and_the_scan_is_incomplete()
    {
        var (_, service) = Folder(8, ignoreOffset: true);

        var scan = await service.FindExistingNamesAsync("/docs", ["f007"], pageSize: 3);

        Assert.False(scan.Complete);
        Assert.Equal(FolderScanGap.OffsetIgnored, scan.Gap);
        Assert.Empty(scan.Found); // f007 was never seen: not "no conflict", an incomplete check
        Assert.Equal(3, scan.Listed);
    }

    [Fact]
    public async Task A_page_answered_for_another_offset_is_an_ignored_offset()
    {
        var (_, service) = Folder(8, echoWrongOffset: true);

        var scan = await service.FindExistingNamesAsync("/docs", ["f001"], pageSize: 3);

        Assert.Equal(FolderScanGap.OffsetIgnored, scan.Gap);
        Assert.Equal(["f001"], scan.Found);
    }

    [Fact]
    public async Task A_missing_total_reads_to_a_short_page_but_is_never_complete()
    {
        var (nas, service) = Folder(7, total: false);

        var scan = await service.FindExistingNamesAsync("/docs", ["f006"], pageSize: 3);

        Assert.Equal(FolderScanGap.TotalMissing, scan.Gap);
        Assert.Null(scan.ReportedTotal);
        Assert.Equal(["f006"], scan.Found);
        Assert.Equal(7, scan.Listed);
        Assert.Equal(["0", "3", "6"], Offsets(nas));
    }

    [Fact]
    public async Task A_total_that_changes_between_pages_makes_the_scan_incomplete()
    {
        var (_, service) = Folder(8, totalForOffset: offset => offset == 0 ? 8 : 9);

        var scan = await service.FindExistingNamesAsync("/docs", ["f007"], pageSize: 3);

        Assert.Equal(FolderScanGap.TotalChanged, scan.Gap);
    }

    [Fact]
    public async Task A_list_that_ends_before_its_total_is_incomplete()
    {
        var (_, service) = Folder(8, endAfter: 5);

        var scan = await service.FindExistingNamesAsync("/docs", ["f007"], pageSize: 3);

        Assert.Equal(FolderScanGap.EndedBeforeTotal, scan.Gap);
        Assert.Equal(5, scan.Listed);
    }

    [Fact]
    public async Task The_entry_bound_stops_the_scan_and_says_so()
    {
        var (nas, service) = Folder(10);

        var scan = await service.FindExistingNamesAsync("/docs", ["f009"], pageSize: 3, maxEntries: 6);

        Assert.Equal(FolderScanGap.LimitReached, scan.Gap);
        Assert.Equal(6, scan.Listed);
        Assert.Equal(2, nas.For(List, "list").Count());
    }

    [Fact]
    public async Task A_nas_that_ignores_the_limit_answers_everything_at_once_and_one_request_suffices()
    {
        var (nas, service) = Folder(8, ignoreLimit: true);

        var scan = await service.FindExistingNamesAsync("/docs", ["f007"], pageSize: 3);

        Assert.True(scan.Complete);
        Assert.Single(nas.For(List, "list"));
    }

    [Fact]
    public async Task Names_are_compared_exactly_and_folders_are_not_files()
    {
        var (_, service) = Folder(3, extraName: "dir");

        var scan = await service.FindExistingNamesAsync("/docs", ["F000", "f001", "dir"], pageSize: 10);

        Assert.Equal(["dir", "f001"], scan.Found.Order());
        Assert.Equal(["f001"], scan.FoundFiles);
    }

    [Fact]
    public async Task A_failed_page_and_an_expired_session_propagate_instead_of_falling_back_to_a_page()
    {
        var (nas, transport) = CompletenessRig.Setup((List, 1, 2, null));
        nas.OnFunc(List, "list", r => r.Params["offset"] == "0"
            ? CompletenessRig.Data("""{"total":6,"offset":0,"files":[{"name":"a","path":"/d/a","isdir":false},{"name":"b","path":"/d/b","isdir":false},{"name":"c","path":"/d/c","isdir":false}]}""")
            : CompletenessRig.Error(119));

        var error = await Assert.ThrowsAsync<DsmException>(() => new FileStationService(transport).FindExistingNamesAsync("/d", ["a"], pageSize: 3));

        Assert.Equal(DsmErrorKind.SessionExpired, error.Kind);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Cancellation_ends_the_scan()
    {
        var (nas, transport) = CompletenessRig.Setup((List, 1, 2, null));
        nas.OnAsync(List, "list", async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return CompletenessRig.Error(100);
        });
        using var cts = new CancellationTokenSource();

        var scan = new FileStationService(transport).FindExistingNamesAsync("/d", ["a"], cts.Token);
        await CompletenessRig.WaitUntilAsync(() => nas.For(List, "list").Any(), "the first page");
        cts.Cancel();

        var error = await Record.ExceptionAsync(() => scan);
        Assert.True(error is not null && DsmException.IsCancellation(error), error?.GetType().Name);
    }
}

/// <summary>With "keep existing", a selected file found in the target is not sent and is reported as kept, not as uploaded.</summary>
public sealed class UploadKeepExistingTests
{
    private const string Upload = "SYNO.FileStation.Upload";

    private static async Task<(OperationSnapshot Final, FakeNas Nas)> RunAsync(FileConflictPolicy policy, IReadOnlySet<string>? existing, string[] files)
    {
        var (nas, transport) = CompletenessRig.Setup((Upload, 1, 3, null));
        nas.OnFunc(Upload, "upload", _ => CompletenessRig.Data("{}"));
        using var registry = new OperationRegistry();
        var service = new FileStationService(transport);
        var operation = registry.TryStart(service.UploadOperation(files, "/dest", policy, existing)).Operation!;
        return (await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(10)), nas);
    }

    [Fact]
    public async Task A_file_found_in_the_target_is_kept_and_named_as_kept()
    {
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var files = new[] { "a.txt", "b.txt" }.Select(n => Path.Combine(folder, n)).ToArray();
            foreach (var file in files)
            {
                File.WriteAllText(file, "x");
            }

            var (final, nas) = await RunAsync(FileConflictPolicy.Skip, new HashSet<string> { "a.txt" }, files);

            var sent = Assert.Single(nas.For(Upload, "upload"));
            Assert.Contains("b.txt", sent.Body);
            var kept = final.Items.Single(i => i.Outcome == OperationItemOutcome.Skipped);
            Assert.Equal(UploadSkipReason.KeptExisting, Assert.IsType<UploadSourceException>(kept.Error).Reason);
            Assert.Contains(final.Items, i => i.Outcome == OperationItemOutcome.Succeeded);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Replace_sends_every_file_and_no_list_means_nothing_is_held_back()
    {
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var file = Path.Combine(folder, "a.txt");
            File.WriteAllText(file, "x");

            var (_, replaced) = await RunAsync(FileConflictPolicy.Overwrite, new HashSet<string> { "a.txt" }, [file]);
            var (_, unchecked_) = await RunAsync(FileConflictPolicy.Skip, null, [file]);

            Assert.Single(replaced.For(Upload, "upload"));
            Assert.Single(unchecked_.For(Upload, "upload"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>Download Station and Surveillance lists say how complete they are; unknown figures stay unknown.</summary>
public sealed class AppListCompletenessTests
{
    private const string DsTask = "SYNO.DownloadStation.Task";
    private const string Camera = "SYNO.SurveillanceStation.Camera";

    [Theory]
    [InlineData(",\"total\":2", ListCompleteness.Complete)]
    [InlineData(",\"total\":5", ListCompleteness.Incomplete)]
    [InlineData("", ListCompleteness.Unconfirmed)]
    [InlineData(",\"total\":\"x\"", ListCompleteness.Unconfirmed)]
    public async Task Download_station_states_the_completeness_of_its_one_request(string total, ListCompleteness expected)
    {
        var (nas, transport) = CompletenessRig.Setup((DsTask, 1, 3, null));
        nas.OnFunc(DsTask, "list", _ => CompletenessRig.Data("{\"tasks\":[{\"id\":\"a\",\"status\":\"paused\"},{\"id\":\"b\",\"status\":\"paused\"}]" + total + "}"));

        var reading = await new DownloadStationService(transport).ReadListAsync();

        Assert.Equal(expected, reading.Completeness);
        var request = nas.For(DsTask, "list").Single().Params;
        Assert.Equal(("0", "-1"), (request["offset"], request["limit"])); // the measured shape; paging is not measured
    }

    [Fact]
    public async Task Unreported_sizes_and_speeds_are_unknown_not_zero()
    {
        var (nas, transport) = CompletenessRig.Setup((DsTask, 1, 3, null), ("SYNO.DownloadStation.Statistic", 1, 1, null));
        nas.OnFunc(DsTask, "list", _ => CompletenessRig.Data("""{"tasks":[{"id":"a","status":"downloading","size":"-5","additional":{"transfer":{"speed_download":0}}}]}"""));
        nas.OnFunc("SYNO.DownloadStation.Statistic", "getinfo", _ => CompletenessRig.Data("""{"speed_upload":12}"""));
        var service = new DownloadStationService(transport);

        var task = (await service.ListAsync()).Single();
        var statistic = (await service.GetStatisticAsync())!;

        Assert.Null(task.Size);
        Assert.Null(task.Downloaded);
        Assert.Null(task.Progress);
        Assert.Equal(0, task.DownloadSpeed);
        Assert.Null(task.UploadSpeed);
        Assert.Null(statistic.DownloadSpeed);
        Assert.Equal(12, statistic.UploadSpeed);
    }

    [Theory]
    [InlineData(",\"total\":1", ListCompleteness.Complete)]
    [InlineData(",\"total\":4", ListCompleteness.Incomplete)]
    [InlineData("", ListCompleteness.Unconfirmed)]
    public async Task Surveillance_states_the_completeness_of_its_one_request(string total, ListCompleteness expected)
    {
        var (nas, transport) = CompletenessRig.Setup((Camera, 1, 9, null));
        nas.OnFunc(Camera, "List", _ => CompletenessRig.Data("{\"cameras\":[{\"id\":\"1\",\"name\":\"gate\",\"status\":1}]" + total + "}"));

        var reading = await new SurveillanceService(transport).ReadListAsync();

        Assert.Equal(expected, reading.Completeness);
        Assert.Equal("-1", nas.For(Camera, "List").Single().Params["limit"]);
    }
}

/// <summary>Group members are read only when needed, bounded, and one failing read marks only its group.</summary>
public sealed class GroupMemberReadTests
{
    private const string Group = "SYNO.Core.Group";
    private const string Member = "SYNO.Core.Group.Member";

    private static (FakeNas Nas, DsmTransport Transport) Groups(params string[] names)
    {
        var (nas, transport) = CompletenessRig.Setup((Group, 1, 1, null), (Member, 1, 1, null));
        nas.OnFunc(Group, "list", _ => CompletenessRig.Data("{\"groups\":[" + string.Join(",", names.Select(n => $"{{\"name\":\"{n}\"}}")) + "]}"));
        return (nas, transport);
    }

    [Fact]
    public async Task One_failing_member_read_marks_only_its_group()
    {
        var (nas, transport) = Groups("a", "b", "c");
        nas.OnFunc(Member, "list", r => r.Params["group"] == "b" ? CompletenessRig.Error(3299) : CompletenessRig.Data("""{"users":[{"name":"u1"},{"name":"u2"}]}"""));

        var groups = await new AdministrationService(transport).ListGroupsAsync();

        Assert.Equal(["a", "b", "c"], groups.Select(g => g.Name));
        Assert.True(groups[0].MembersKnown);
        Assert.Equal(["u1", "u2"], groups[0].Members);
        Assert.False(groups[1].MembersKnown);
        Assert.Equal(3299, Assert.IsType<DsmException>(groups[1].MembersFailure).Code);
        Assert.Empty(groups[1].Members);
        Assert.True(groups[2].MembersKnown);
    }

    [Fact]
    public async Task An_expired_session_in_a_member_read_ends_the_whole_list()
    {
        var (nas, transport) = Groups("a", "b", "c", "d", "e", "f");
        nas.OnFunc(Member, "list", r => r.Params["group"] == "b" ? CompletenessRig.Error(106) : CompletenessRig.Data("""{"users":[]}"""));

        var error = await Assert.ThrowsAsync<DsmException>(() => new AdministrationService(transport).ListGroupsAsync());

        Assert.Equal(DsmErrorKind.SessionExpired, error.Kind);
        Assert.False(transport.HasSession);
    }

    [Fact]
    public async Task Names_only_reads_no_member_at_all()
    {
        var (nas, transport) = Groups("a", "b");

        var groups = await new AdministrationService(transport).ListGroupsAsync(includeMembers: false);

        Assert.Empty(nas.For(Member, "list"));
        Assert.All(groups, g => Assert.False(g.MembersKnown));
        Assert.All(groups, g => Assert.Null(g.MembersFailure));
    }
}

/// <summary>The texts of completeness, staleness, conflict scans and run outcomes exist in Polish and English and claim no more than known.</summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class CompletenessTextTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 11, 21, 10, 15, 30, TimeSpan.Zero);

    public void Dispose() => Strings.SetLanguage(null);

    private static (string Pl, string En) Both(Func<string> text)
    {
        Strings.SetLanguage("pl");
        var pl = text();
        Strings.SetLanguage("en");
        var en = text();
        return (pl, en);
    }

    private static HyperBackupRunResult Result(HyperBackupRunOutcome outcome, HyperBackupRunReason reason, long? errors = null, bool cancel = false) =>
        new(7, "nightly", outcome, reason, "4", outcome == HyperBackupRunOutcome.Failed ? "partial" : null, errors, cancel, At, At.AddMinutes(9));

    [Fact]
    public void Only_a_successful_version_is_called_a_success_and_every_other_end_says_what_is_known()
    {
        var success = Both(() => Strings.HbRunResult(Result(HyperBackupRunOutcome.Succeeded, HyperBackupRunReason.VersionSucceeded, 2)));
        Assert.Contains("powodzeniem", success.Pl);
        Assert.Contains("succeeded", success.En);
        Assert.Contains("nowe błędy (2)", success.Pl);

        var failed = Both(() => Strings.HbRunResult(Result(HyperBackupRunOutcome.Failed, HyperBackupRunReason.ErrorsLogged, 3)));
        Assert.Contains("nie powiodła się", failed.Pl);
        Assert.Contains("failed", failed.En);
        Assert.Contains("(3)", failed.En);

        foreach (var reason in Enum.GetValues<HyperBackupRunReason>().Where(r => r is not (HyperBackupRunReason.VersionSucceeded or HyperBackupRunReason.VersionCancelled
                     or HyperBackupRunReason.ErrorsLogged or HyperBackupRunReason.VersionOtherStatusWithErrors)))
        {
            var unknown = Both(() => Strings.HbRunResult(Result(HyperBackupRunOutcome.Unknown, reason, cancel: true)));
            Assert.Contains("niepotwierdzony", unknown.Pl);
            Assert.Contains("not confirmed", unknown.En);
            Assert.Contains("zażądano anulowania", unknown.Pl);
            Assert.DoesNotContain("powodzeniem", unknown.Pl);
            Assert.DoesNotContain("succeeded", unknown.En);
            Assert.NotEqual(unknown.Pl, unknown.En);
        }
    }

    [Fact]
    public void A_stale_or_unread_task_state_is_never_shown_as_current()
    {
        var progress = new HyperBackupProgress("data_backup", 40, true, true, null, null, null, null, null, null, null);
        var stale = new HyperBackupTask(1, "t", 1, "", "", "", "", "backupable", "backup", null, false)
        {
            LiveFailure = new DsmException(DsmErrorKind.ApiError, "4400"),
            PreviousLive = new HyperBackupTaskState(1, "backupable", "backup", progress),
            PreviousLiveReadAt = At,
        };
        var unread = stale with { PreviousLive = null, PreviousLiveReadAt = null };
        var unknownPercent = new HyperBackupTask(1, "t", 1, "", "", "", "", "backupable", "backup", null, false,
            new HyperBackupTaskState(1, "backupable", "backup", progress with { Percentage = null }));

        var cell = Both(() => Strings.HbProgressCell(stale));
        Assert.StartsWith("Nieaktualne", cell.Pl);
        Assert.StartsWith("Out of date", cell.En);
        Assert.Contains("40%", cell.Pl);
        Assert.Contains("nieznany", Both(() => Strings.HbProgressCell(unread)).Pl);
        Assert.Contains("progress unknown", Both(() => Strings.HbProgressCell(unknownPercent)).En);
        Assert.Contains("bieżącego stanu nie odczytano", Both(() => Strings.HbStateCell(stale)).Pl);
        var summary = Both(() => Strings.HbUnavailableSummary([stale], "x."));
        Assert.Contains("nie można ich uruchomić ani anulować", summary.Pl);
        Assert.Contains("cannot be started or cancelled", summary.En);
    }

    [Fact]
    public void Completeness_staleness_and_filter_scope_are_named()
    {
        Assert.Equal(string.Empty, Both(() => Strings.ApCompleteness(ListCompleteness.Complete, 3, 3, 10)).Pl);
        var partial = Both(() => Strings.ApCompleteness(ListCompleteness.Incomplete, 3, 7, 10));
        Assert.Contains("3 z 7", partial.Pl);
        Assert.Contains("3 of the 7", partial.En);
        Assert.Contains("(10)", Both(() => Strings.ApCompleteness(ListCompleteness.Incomplete, 10, null, 10)).En);
        Assert.Contains("nie potwierdzono", Both(() => Strings.ApCompleteness(ListCompleteness.Unconfirmed, 3, null, 10)).Pl);
        var stale = Both(() => Strings.ApStaleData(At, "x."));
        Assert.Contains("mogą być nieaktualne", stale.Pl);
        Assert.Contains("may be out of date", stale.En);
        Assert.Equal(string.Empty, Both(() => Strings.ApFilterScope("", 1, 2)).Pl);
        Assert.Contains("1 of the 2 loaded", Both(() => Strings.ApFilterScope("abc", 1, 2)).En);
        Assert.Contains("wczytanej liście", Both(() => Strings.ApSearchLabel("nazwa")).Pl);
        Assert.Contains("unknown", Both(() => Strings.DsRate(null)).En);
        Assert.Equal("—", Strings.DsRate(0));
        var members = Both(() => Strings.GroupsMembersUnread(["a", "b"], "x."));
        Assert.Contains("a, b", members.Pl);
        Assert.Contains("member count is unknown", members.En);
        Assert.Contains("zachowano istniejący plik", Both(() => Strings.UploadSkipReasonText(UploadSkipReason.KeptExisting)).Pl);
    }

    [Theory]
    [InlineData(FolderScanGap.TotalMissing)]
    [InlineData(FolderScanGap.OffsetIgnored)]
    [InlineData(FolderScanGap.TotalChanged)]
    [InlineData(FolderScanGap.EndedBeforeTotal)]
    [InlineData(FolderScanGap.LimitReached)]
    public void An_incomplete_conflict_check_says_how_much_was_checked_and_what_each_choice_does(FolderScanGap gap)
    {
        var scan = new ExistingNames(new HashSet<string>(), new HashSet<string>(), gap, 1000, gap == FolderScanGap.TotalMissing ? null : 2500);

        var note = Both(() => Strings.ConflictScanIncomplete(scan, "/docs"));

        Assert.Contains("1000", note.Pl);
        Assert.Contains("/docs", note.En);
        Assert.Contains("niewykryte", note.Pl);
        Assert.Contains("those not found", note.En);
        if (scan.ReportedTotal is not null)
        {
            Assert.Contains("1000 z 2500", note.Pl);
        }
    }

    [Fact]
    public void The_conflict_dialog_shows_the_scope_note_as_a_focusable_read_only_box_only_when_the_check_was_incomplete()
    {
        Strings.SetLanguage("pl");
        using var complete = new ConflictPolicyForm("t", ["a.txt"], "&Wyślij", "Wyślij");
        using var partial = new ConflictPolicyForm("t", [], "&Wyślij", "Wyślij", "Sprawdzono 3 z 9.");

        Assert.Null(complete.ScopeNote);
        var note = partial.ScopeNote!;
        Assert.True(note.ReadOnly);
        Assert.True(note.Multiline);
        Assert.True(note.TabStop);
        Assert.Equal(Strings.ConflictScanName, note.AccessibleName);
        var controls = note.Parent!.Controls.Cast<Control>().ToList();
        var label = Assert.IsType<Label>(controls[controls.IndexOf(note) - 1]);
        Assert.True(label.UseMnemonic);
        Assert.Equal(note.TabIndex - 1, label.TabIndex);
        Assert.Contains(partial.Controls.Cast<Control>().SelectMany(c => c.Controls.Cast<Control>()).OfType<TextBox>(), t => t.Text == Strings.ConflictNoneFound);
    }
}
