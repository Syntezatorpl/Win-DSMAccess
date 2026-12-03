using System.Net;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// File Station tasks and transfers as session operations. A fake NAS (no real NAS, no real credentials) answers start, status,
/// stop and upload; answers the test holds back are TaskCompletionSources. Each test states the outcome the user must be told.
/// </summary>
public sealed class OperationLifecycleTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string CopyMove = "SYNO.FileStation.CopyMove";
    private const string Delete = "SYNO.FileStation.Delete";
    private const string Upload = "SYNO.FileStation.Upload";

    private sealed record Rig(FakeNas Nas, DsmTransport Transport, FileStationService Service, OperationRegistry Registry) : IDisposable
    {
        public void Dispose()
        {
            Registry.Dispose();
            Transport.Dispose();
        }
    }

    private static Rig Setup(TimeProvider? time = null, int deleteVersion = 2, TimeSpan? poll = null)
    {
        var nas = new FakeNas();
        nas.Apis[CopyMove] = new FakeApi("entry.cgi", 1, 3);
        nas.Apis[Delete] = new FakeApi("entry.cgi", 1, deleteVersion);
        nas.Apis[Upload] = new FakeApi("entry.cgi", 1, 3);
        nas.Apis["SYNO.FileStation.CreateFolder"] = new FakeApi("entry.cgi", 1, 2);
        nas.Apis["SYNO.FileStation.Download"] = new FakeApi("entry.cgi", 1, 2);
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        var service = new FileStationService(transport) { TaskTracking = new TaskTrackingPolicy { PollInterval = poll ?? TimeSpan.Zero } };
        return new Rig(nas, transport, service, new OperationRegistry(time));
    }

    private static HttpResponseMessage Ok(string data) => FakeNas.Json("{\"success\":true,\"data\":" + data + "}");

    private static HttpResponseMessage Error(int code) => FakeNas.Json("{\"success\":false,\"error\":{\"code\":" + code + "}}");

    private static HttpResponseMessage Running(double progress) =>
        Ok("{\"finished\":false,\"progress\":" + progress.ToString(System.Globalization.CultureInfo.InvariantCulture) + "}");

    private static HttpResponseMessage Finished() => Ok("""{"finished":true,"progress":1}""");

    private static HttpResponseMessage Reset(RecordedRequest _) => throw new HttpRequestException("The connection was reset.");

    private static TrackedOperation Start(Rig rig, OperationRequest request) =>
        rig.Registry.TryStart(request).Operation ?? throw new InvalidOperationException("Not started.");

    private static OperationRequest Copy(Rig rig) => rig.Service.CopyMoveOperation(["/src/a.txt"], "/dest", move: false, FileConflictPolicy.Skip);

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "Timed out waiting: " + what);
            await Task.Delay(5);
        }
    }

    private static async Task<OperationSnapshot> Settled(TrackedOperation operation) =>
        await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(10));

    // ------------------------------------------------------------ outcomes of NAS tasks

    [Fact]
    public async Task Error_599_after_the_start_is_an_unknown_outcome_with_its_task_id_never_a_success()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T1"}"""));
        rig.Nas.OnFunc(CopyMove, "status", _ => Running(0.5));
        rig.Nas.OnFunc(CopyMove, "status", _ => Error(599));

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationReason.TaskNoLongerAvailable, final.Reason);
        Assert.Equal("T1", final.TaskId);
        Assert.Equal(0.5, final.Progress!.Fraction); // the last progress the NAS reported is kept
        Assert.Empty(rig.Nas.For(CopyMove, "stop"));
    }

    [Fact]
    public async Task Finished_alone_completes_the_task_without_claiming_per_item_results()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T1"}"""));
        rig.Nas.OnFunc(CopyMove, "status", _ => Finished());

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.False(final.ItemsReported);
        Assert.Empty(final.Items);
    }

    [Fact]
    public async Task A_status_failure_keeps_the_task_id_and_reconciliation_reads_it_again_without_restarting()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T7"}"""));
        for (var i = 0; i <= TaskTrackingPolicy.Default.TolerableStatusFailures; i++)
        {
            rig.Nas.OnFunc(CopyMove, "status", Reset);
        }

        rig.Nas.OnFunc(CopyMove, "status", _ => Finished());
        var operation = Start(rig, Copy(rig));

        var lost = await Settled(operation);
        Assert.Equal(OperationState.OutcomeUnknown, lost.State);
        Assert.Equal(OperationReason.StatusUnavailable, lost.Reason);
        Assert.Equal("T7", lost.TaskId);
        Assert.True(operation.CanReconcile);

        Assert.True(operation.Reconcile());
        var checkedAgain = await Settled(operation);

        Assert.Equal(OperationState.Succeeded, checkedAgain.State);
        Assert.Single(rig.Nas.For(CopyMove, "start")); // the mutation was never replayed
        Assert.All(rig.Nas.For(CopyMove, "status"), r => Assert.Equal("T7", r.Params["taskid"]));
        Assert.Equal(TaskTrackingPolicy.Default.TolerableStatusFailures + 2, rig.Nas.For(CopyMove, "status").Count());
    }

    [Fact]
    public async Task Transient_status_failures_within_the_tolerance_do_not_end_tracking()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T1"}"""));
        rig.Nas.OnFunc(CopyMove, "status", Reset);
        rig.Nas.OnFunc(CopyMove, "status", Reset);
        rig.Nas.OnFunc(CopyMove, "status", _ => Running(0.4));
        rig.Nas.OnFunc(CopyMove, "status", Reset);
        rig.Nas.OnFunc(CopyMove, "status", _ => Finished());

        Assert.Equal(OperationState.Succeeded, (await Settled(Start(rig, Copy(rig)))).State);
    }

    [Fact]
    public async Task An_error_answer_to_the_status_read_is_an_unknown_outcome_naming_the_failed_items()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T1"}"""));
        rig.Nas.OnFunc(CopyMove, "status", _ => FakeNas.Json("""{"success":false,"error":{"code":1000,"errors":[{"code":1002,"path":"/dest/a.txt"}]}}"""));

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationReason.StatusError, final.Reason);
        Assert.Equal("T1", final.TaskId);
        var item = Assert.Single(final.Items);
        Assert.Equal(("/dest/a.txt", OperationItemOutcome.Failed), (item.Name, item.Outcome));
    }

    [Fact]
    public async Task A_start_without_an_answer_is_not_repeated_and_its_outcome_is_unknown()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", Reset);

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationReason.RequestUnconfirmed, final.Reason);
        Assert.Null(final.TaskId);
        Assert.Single(rig.Nas.For(CopyMove, "start"));
        Assert.Empty(rig.Nas.For(CopyMove, "status"));
    }

    [Fact]
    public async Task A_start_the_NAS_refuses_failed_and_changed_nothing()
    {
        using var rig = Setup();
        rig.Nas.OnFunc(CopyMove, "start", _ => Error(408));

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.Failed, final.State);
        Assert.Equal(OperationReason.NotStarted, final.Reason);
        Assert.Equal(408, Assert.IsType<DsmException>(final.Error).Code);
    }

    [Fact]
    public async Task A_task_without_progress_stops_being_followed_and_is_not_stopped()
    {
        var clock = new ManualTimeProvider();
        using var rig = Setup(clock);
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T3"}"""));
        rig.Nas.OnFunc(CopyMove, "status", _ =>
        {
            clock.Advance(TimeSpan.FromMinutes(10)); // every poll: ten minutes later, same progress
            return Running(0.3);
        });

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.OutcomeUnknown, final.State);
        Assert.Equal(OperationReason.NoProgress, final.Reason);
        Assert.Equal("T3", final.TaskId);
        Assert.Empty(rig.Nas.For(CopyMove, "stop"));
        Assert.InRange(rig.Nas.For(CopyMove, "status").Count(), 6, 8);
    }

    [Fact]
    public async Task A_slow_task_that_keeps_progressing_is_followed_past_the_no_progress_limit()
    {
        var clock = new ManualTimeProvider();
        using var rig = Setup(clock);
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T4"}"""));
        var polls = 0;
        rig.Nas.OnFunc(CopyMove, "status", _ =>
        {
            clock.Advance(TimeSpan.FromMinutes(20));
            polls++;
            return polls < 20 ? Running(polls / 20.0) : Finished(); // 6 h 40 min in total, a little progress every poll
        });

        var final = await Settled(Start(rig, Copy(rig)));

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Equal(20, polls);
    }

    // ------------------------------------------------------------ cancellation

    [Fact]
    public async Task Cancelling_while_the_start_is_in_flight_stops_the_task_with_the_id_the_start_returned()
    {
        using var rig = Setup();
        var startAnswer = new TaskCompletionSource<HttpResponseMessage>();
        var startToken = CancellationToken.None;
        rig.Nas.OnAsync(CopyMove, "start", (_, token) =>
        {
            startToken = token;
            return startAnswer.Task;
        });
        rig.Nas.OnFunc(CopyMove, "stop", _ => Ok("{}"));
        var operation = Start(rig, Copy(rig));
        await WaitUntilAsync(() => rig.Nas.For(CopyMove, "start").Any(), "start sent");

        Assert.True(operation.RequestCancel());
        Assert.Equal(OperationState.CancelRequested, operation.Snapshot.State);
        Assert.False(startToken.IsCancellationRequested); // the start is not aborted: its answer carries the id to stop
        startAnswer.SetResult(Ok("""{"taskid":"T9"}"""));
        var final = await Settled(operation);

        Assert.Equal(OperationState.CancelledConfirmed, final.State);
        Assert.Equal(OperationReason.CancelledByUser, final.Reason);
        Assert.Equal("T9", Assert.Single(rig.Nas.For(CopyMove, "stop")).Params["taskid"]);
        Assert.Empty(rig.Nas.For(CopyMove, "status"));
    }

    [Fact]
    public async Task A_requested_cancellation_is_shown_as_requested_until_the_NAS_acknowledges_the_stop()
    {
        using var rig = Setup(poll: TimeSpan.FromMilliseconds(10));
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T2"}"""));
        rig.Nas.OnAsync(CopyMove, "status", async (_, token) =>
        {
            await Task.Delay(5, token);
            return Running(0.1);
        });
        var stopAnswer = new TaskCompletionSource<HttpResponseMessage>();
        rig.Nas.OnAsync(CopyMove, "stop", (_, _) => stopAnswer.Task);
        var operation = Start(rig, Copy(rig));
        await WaitUntilAsync(() => rig.Nas.For(CopyMove, "status").Any(), "first status");

        Assert.True(operation.RequestCancel());
        await WaitUntilAsync(() => rig.Nas.For(CopyMove, "stop").Any(), "stop sent");

        Assert.Equal(OperationState.CancelRequested, operation.Snapshot.State);
        Assert.False(operation.CanCancel); // requested once; not "cancelled" yet
        stopAnswer.SetResult(Ok("{}"));
        var final = await Settled(operation);
        Assert.Equal(OperationState.CancelledConfirmed, final.State);
        Assert.Single(rig.Nas.For(CopyMove, "stop"));
    }

    [Fact]
    public async Task A_stop_without_acknowledgement_is_an_unknown_outcome_and_a_later_finish_does_not_become_a_success()
    {
        using var rig = Setup(poll: TimeSpan.FromMilliseconds(10));
        rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"T5"}"""));
        rig.Nas.OnAsync(CopyMove, "status", async (_, token) =>
        {
            await Task.Delay(5, token);
            return Running(0.2);
        });
        rig.Nas.OnFunc(CopyMove, "stop", Reset);
        var operation = Start(rig, Copy(rig));
        await WaitUntilAsync(() => rig.Nas.For(CopyMove, "status").Any(), "first status");

        operation.RequestCancel();
        var unconfirmed = await Settled(operation);
        Assert.Equal(OperationState.OutcomeUnknown, unconfirmed.State);
        Assert.Equal(OperationReason.StopNotConfirmed, unconfirmed.Reason);
        Assert.Equal("T5", unconfirmed.TaskId);
        Assert.True(unconfirmed.CancelWasRequested);

        rig.Nas.OnFunc(CopyMove, "status", _ => Finished());
        Assert.True(operation.Reconcile());
        var after = await Settled(operation);

        Assert.Equal(OperationState.OutcomeUnknown, after.State); // stopped or completed: the NAS does not say
        Assert.Equal(OperationReason.EndedAfterStopRequest, after.Reason);
        Assert.Single(rig.Nas.For(CopyMove, "stop"));
        Assert.Single(rig.Nas.For(CopyMove, "start"));
    }

    [Fact]
    public async Task Cancelling_an_upload_before_anything_was_sent_sends_nothing()
    {
        using var rig = Setup();
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var file = Path.Combine(folder, "a.txt");
            File.WriteAllText(file, "content");
            rig.Nas.OnFunc(Upload, "upload", _ => Ok("{}"));

            // The order "cancel requested, then the work decides whether to send" is fixed by holding the work at its API
            // discovery, which comes after the plan and before the first upload request. Before, the test called RequestCancel while
            // the work ran on the thread pool and failed once (Sent = true) when the work reached the request first.
            var reachedDiscovery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var releaseDiscovery = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            rig.Nas.Intercept = async (request, _) =>
            {
                if (request.RequestUri!.Query.Contains("SYNO.API.Info", StringComparison.Ordinal))
                {
                    reachedDiscovery.TrySetResult();
                    await releaseDiscovery.Task;
                }

                return null;
            };

            var operation = Start(rig, rig.Service.UploadOperation([file], "/dest", FileConflictPolicy.Skip));
            await reachedDiscovery.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.True(operation.RequestCancel());
            releaseDiscovery.SetResult();
            var final = await Settled(operation);

            Assert.Equal(OperationState.CancelledConfirmed, final.State);
            Assert.Equal(OperationReason.CancelledByUser, final.Reason);
            Assert.False(final.Sent);
            Assert.Empty(rig.Nas.For(Upload, "upload"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    // ------------------------------------------------------------ per-item results

    [Fact]
    public async Task A_partial_upload_failure_reports_each_item_and_does_not_send_the_rest()
    {
        using var rig = Setup();
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var files = new[] { "a.txt", "b.txt", "c.txt" }.Select(n => Path.Combine(folder, n)).ToArray();
            foreach (var file in files)
            {
                File.WriteAllText(file, Path.GetFileName(file));
            }

            rig.Nas.OnFunc(Upload, "upload", _ => Ok("{}"));
            rig.Nas.OnFunc(Upload, "upload", _ => FakeNas.Json("""{"success":false,"error":{"code":1100,"errors":[{"code":414,"path":"/dest/b.txt"}]}}"""));

            var final = await Settled(Start(rig, rig.Service.UploadOperation(files, "/dest", FileConflictPolicy.Skip)));

            Assert.Equal(OperationState.PartiallySucceeded, final.State);
            Assert.True(final.ItemsReported);
            Assert.Equal(
                [OperationItemOutcome.Succeeded, OperationItemOutcome.Failed, OperationItemOutcome.NotAttempted],
                final.Items.Select(i => i.Outcome));
            Assert.Equal(2, rig.Nas.For(Upload, "upload").Count());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task An_upload_whose_answer_is_lost_after_the_whole_body_was_sent_is_unknown_and_not_repeated()
    {
        using var rig = Setup();
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var files = new[] { "a.bin", "b.bin" }.Select(n => Path.Combine(folder, n)).ToArray();
            foreach (var file in files)
            {
                File.WriteAllBytes(file, new byte[200_000]);
            }

            var uploads = 0;
            rig.Nas.Intercept = async (request, token) =>
            {
                if (!request.RequestUri!.Query.Contains("method=upload", StringComparison.Ordinal))
                {
                    return null;
                }

                Interlocked.Increment(ref uploads);
                await request.Content!.CopyToAsync(Stream.Null, token); // the NAS received every byte...
                throw new HttpRequestException("The connection was reset."); // ...and its answer was lost
            };

            var final = await Settled(Start(rig, rig.Service.UploadOperation(files, "/dest", FileConflictPolicy.Skip)));

            Assert.Equal(OperationState.OutcomeUnknown, final.State);
            Assert.Equal(OperationReason.RequestUnconfirmed, final.Reason);
            Assert.Equal([OperationItemOutcome.Unknown, OperationItemOutcome.NotAttempted], final.Items.Select(i => i.Outcome));
            Assert.Equal(1, uploads);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Delete_through_version_1_reports_each_path_and_stops_at_the_first_refusal()
    {
        using var rig = Setup(deleteVersion: 1);
        rig.Nas.OnFunc(Delete, "delete", _ => Ok("{}"));
        rig.Nas.OnFunc(Delete, "delete", _ => Error(1100));

        var final = await Settled(Start(rig, rig.Service.DeleteOperation(["/a/x", "/a/y", "/a/z"])));

        Assert.Equal(OperationState.PartiallySucceeded, final.State);
        Assert.Equal(
            [OperationItemOutcome.Succeeded, OperationItemOutcome.Failed, OperationItemOutcome.NotAttempted],
            final.Items.Select(i => i.Outcome));
        Assert.Equal(2, rig.Nas.For(Delete, "delete").Count());
        Assert.Empty(rig.Nas.For(Delete, "start"));
    }

    // ------------------------------------------------------------ lifetime and authority

    [Fact]
    public async Task Closing_the_window_that_started_a_delete_neither_cancels_nor_stops_it_and_its_late_completion_is_recorded()
    {
        using var rig = Setup(poll: TimeSpan.FromMilliseconds(10));
        var navigator = new FileBrowserNavigator((path, _, _, _) => path is null
            ? Task.FromResult(new FileStationPage([], 0, 0))
            : Task.FromResult(new FileStationPage([new FileStationItem("x", "/a/x", false, 1, null)], 1, 0)), 200);
        var commands = new FileBrowserCommands(navigator, new FileOperationGate(), rig.Service, rig.Registry);
        var shown = (await navigator.NavigateAsync("/a")).View!;
        var finish = new TaskCompletionSource();
        rig.Nas.OnFunc(Delete, "start", _ => Ok("""{"taskid":"D1"}"""));
        rig.Nas.OnAsync(Delete, "status", async (_, token) =>
        {
            await Task.Delay(5, token);
            return finish.Task.IsCompleted ? Finished() : Running(0.5);
        });

        var deleting = commands.DeleteAsync(shown.Items, _ => Task.FromResult(true));
        await WaitUntilAsync(() => rig.Nas.For(Delete, "status").Any(), "the task is followed");
        navigator.Dispose(); // the File Station window closes
        finish.SetResult();
        var result = await deleting.WaitAsync(TimeSpan.FromSeconds(10));

        var operation = Assert.Single(rig.Registry.Operations);
        Assert.Equal(OperationState.Succeeded, operation.Snapshot.State);
        Assert.Equal(FileCommandStatus.Done, result.Status);
        Assert.Null(result.Refresh); // nothing is rendered into a closed window
        Assert.Empty(rig.Nas.For(Delete, "stop"));
        Assert.False(commands.Gate.IsBusy);
    }

    [Fact]
    public async Task Two_starts_for_the_same_resource_keep_one_authoritative_operation()
    {
        using var rig = Setup();
        var release = new TaskCompletionSource<OperationResult>();
        var runs = 0;
        OperationRequest Download(string nasPath, string local) => new(
            new OperationTarget(OperationKind.Download, [nasPath], local, [OperationResource.NasRead(nasPath), OperationResource.LocalWrite(local)]),
            OperationWork.FromDelegate(control =>
            {
                Interlocked.Increment(ref runs);
                control.MarkSent();
                return release.Task;
            }));

        var first = rig.Registry.TryStart(Download("/a/x.zip", @"C:\Temp\Downloads\x.zip"));
        var second = rig.Registry.TryStart(Download("/a/x.zip", @"c:\temp\DOWNLOADS\X.ZIP")); // the same local file, other spelling
        var deleteOfFolder = rig.Registry.TryStart(rig.Service.DeleteOperation(["/a"])); // removes what is being read
        var other = rig.Registry.TryStart(Download("/a/y.zip", @"C:\Temp\Downloads\y.zip"));

        Assert.NotNull(first.Operation);
        Assert.Equal(OperationStartRefusal.ConflictActive, second.Refusal);
        Assert.Same(first.Operation, second.Conflict);
        Assert.Equal(OperationStartRefusal.ConflictActive, deleteOfFolder.Refusal);
        Assert.NotNull(other.Operation);
        Assert.Equal(2, runs);
        Assert.Empty(rig.Nas.For(Delete, "start"));

        release.SetResult(OperationResult.Unknown(OperationReason.RequestUnconfirmed));
        await Settled(first.Operation!);
        var afterUnknown = rig.Registry.TryStart(Download("/a/x.zip", @"C:\Temp\Downloads\x.zip"));
        Assert.Equal(OperationStartRefusal.ConflictUncertain, afterUnknown.Refusal);
        var confirmed = rig.Registry.TryStart(Download("/a/x.zip", @"C:\Temp\Downloads\x.zip"), allowOverUncertain: true);
        Assert.NotNull(confirmed.Operation);
        Assert.Equal(3, rig.Registry.Operations.Count); // first, other and the confirmed one; refusals register nothing
    }

    [Fact]
    public async Task Ending_the_session_aborts_transfers_and_stops_following_tasks_without_stopping_them()
    {
        using var rig = Setup(poll: TimeSpan.FromMilliseconds(10));
        var folder = TestPaths.NewTempDirectory();
        try
        {
            var destination = Path.Combine(folder, "keep.txt");
            File.WriteAllText(destination, "old content");
            rig.Nas.OnAsync("SYNO.FileStation.Download", "download", (_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new StallingStream("partial"u8.ToArray())),
            }));
            rig.Nas.OnFunc(CopyMove, "start", _ => Ok("""{"taskid":"C1"}"""));
            rig.Nas.OnAsync(CopyMove, "status", async (_, token) =>
            {
                await Task.Delay(5, token);
                return Running(0.3);
            });
            var download = Start(rig, rig.Service.DownloadOperation(["/a/keep.txt"], destination));
            var copy = Start(rig, Copy(rig));
            await WaitUntilAsync(() => rig.Nas.For(CopyMove, "status").Any() && download.Snapshot.Progress is not null, "both running");

            await rig.Registry.ShutdownAsync(TimeSpan.FromSeconds(10));

            Assert.Equal((OperationState.CancelledConfirmed, OperationReason.SessionEnded), (download.Snapshot.State, download.Snapshot.Reason));
            Assert.Equal((OperationState.OutcomeUnknown, OperationReason.SessionEnded), (copy.Snapshot.State, copy.Snapshot.Reason));
            Assert.Equal("C1", copy.Snapshot.TaskId);
            Assert.Empty(rig.Nas.For(CopyMove, "stop")); // the NAS task is not stopped by the end of the session
            Assert.Equal("old content", File.ReadAllText(destination));
            Assert.Equal(["keep.txt"], Directory.GetFiles(folder).Select(Path.GetFileName));
            Assert.Equal(OperationStartRefusal.ShuttingDown, rig.Registry.TryStart(Copy(rig)).Refusal);
            Assert.False(copy.CanReconcile);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void Resources_overlap_by_path_prefix_and_only_when_one_side_writes()
    {
        Assert.True(OperationResource.NasWrite("/a").Overlaps(OperationResource.NasRead("/a/b")));
        Assert.True(OperationResource.NasRead("/a/b/").Overlaps(OperationResource.NasWrite("/a/b")));
        Assert.False(OperationResource.NasWrite("/a").Overlaps(OperationResource.NasRead("/ab")));
        Assert.False(OperationResource.NasWrite("/A").Overlaps(OperationResource.NasWrite("/a"))); // NAS paths are case-sensitive
        Assert.False(OperationResource.NasRead("/a").Overlaps(OperationResource.NasRead("/a")));
        Assert.False(OperationResource.NasWrite("/a").Overlaps(OperationResource.LocalWrite(@"C:\a")));
        Assert.True(OperationResource.LocalWrite(@"C:\Data\x.zip").Overlaps(OperationResource.LocalWrite(@"c:\data\X.zip")));
    }
}

/// <summary>A response body that yields <paramref name="prefix"/> and then never ends, honouring cancellation.</summary>
internal sealed class StallingStream(byte[] prefix) : Stream
{
    private int _position;

    public bool SawCancellation { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_position < prefix.Length)
        {
            var count = Math.Min(buffer.Length, prefix.Length - _position);
            prefix.AsMemory(_position, count).CopyTo(buffer);
            _position += count;
            return count;
        }

        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            SawCancellation = true;
            throw;
        }

        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();
    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
