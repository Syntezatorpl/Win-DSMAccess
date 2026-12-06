using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Upload planning never leaves the selected tree, reports every skipped source, is bounded and cancellable; every file is sent
/// from a handle that keeps it consistent. Only disposable folders under %TEMP% are read; the NAS is a fake.
/// </summary>
public sealed class UploadSafetyTests
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string Upload = "SYNO.FileStation.Upload";

    // ------------------------------------------------------------ planning

    [Fact]
    public void A_selected_root_that_is_a_junction_is_not_followed()
    {
        using var tree = new LinkFixture();
        var outside = tree.Dir("outside");
        tree.File("secret", "outside", "secret.txt");
        var pick = Path.Combine(tree.Root, "pick");
        LinkFixture.Junction(pick, outside);

        var plan = UploadPlan.Build([pick], "/docs");

        Assert.Empty(plan.Files);
        Assert.Empty(plan.EmptyFolders);
        var skip = Assert.Single(plan.Skipped);
        Assert.Equal((pick, "/docs/pick", UploadSkipReason.Link), (skip.LocalPath, skip.RemotePath, skip.Reason));
    }

    [Fact]
    public void Linked_subfolders_and_files_are_skipped_and_a_folder_holding_only_links_is_created_empty()
    {
        using var tree = new LinkFixture();
        var outside = tree.Dir("outside");
        tree.File("secret", "outside", "secret.txt");
        tree.File("a", "sel", "a.txt");
        var linkedFile = tree.File("x", "sel", "linked.txt");
        LinkFixture.MarkAsReparsePoint(linkedFile);
        LinkFixture.Junction(Path.Combine(tree.Root, "sel", "j"), outside);
        tree.Dir("sel", "only");
        LinkFixture.Junction(Path.Combine(tree.Root, "sel", "only", "j2"), outside);

        var plan = UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs");

        Assert.Equal(["a.txt"], plan.Files.Select(f => f.Name));
        Assert.Equal(1, plan.TotalBytes);
        Assert.Equal(
            ["/docs/sel/j", "/docs/sel/linked.txt", "/docs/sel/only/j2"],
            plan.Skipped.Where(s => s.Reason == UploadSkipReason.Link).Select(s => s.RemotePath).Order(StringComparer.Ordinal));
        Assert.Equal([("/docs/sel", "only")], plan.EmptyFolders.Select(f => (f.RemoteParent, f.Name)));
        Assert.DoesNotContain(plan.Files, f => f.LocalPath.Contains("outside", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Missing_and_unreadable_sources_are_reported_and_the_rest_is_planned()
    {
        using var tree = new LinkFixture();
        tree.File("b", "sel", "b.txt");
        var locked = tree.Dir("sel", "locked");
        tree.File("hidden", "sel", "locked", "inner.txt");
        tree.DenyListing(locked);
        var missing = Path.Combine(tree.Root, "nothing-here.txt");

        var plan = UploadPlan.Build([missing, Path.Combine(tree.Root, "sel")], "/docs");

        Assert.Equal(["b.txt"], plan.Files.Select(f => f.Name));
        Assert.Contains(plan.Skipped, s => s.LocalPath == missing && s.Reason == UploadSkipReason.Missing);
        Assert.Contains(plan.Skipped, s => s.LocalPath == locked && s.Reason == UploadSkipReason.AccessDenied);
        Assert.DoesNotContain(plan.EmptyFolders, f => f.Name == "locked"); // its content is unknown: not created as empty
    }

    [Fact]
    public void A_folder_that_disappears_while_planning_is_reported_and_not_created()
    {
        using var tree = new LinkFixture();
        tree.File("a", "sel", "a.txt");
        var gone = tree.Dir("sel", "gone");
        var options = new UploadPlanOptions
        {
            BeforeListing = path =>
            {
                if (path == gone)
                {
                    Directory.Delete(gone);
                }
            },
        };

        var plan = UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs", options);

        Assert.Contains(plan.Skipped, s => s.LocalPath == gone && s.Reason == UploadSkipReason.Disappeared);
        Assert.Empty(plan.EmptyFolders);
        Assert.Equal(["a.txt"], plan.Files.Select(f => f.Name));
    }

    [Fact]
    public void A_deep_tree_is_walked_without_recursion_and_a_folder_beyond_the_depth_limit_refuses_the_whole_plan()
    {
        using var tree = new LinkFixture();
        tree.File("top", "sel", "top.txt");
        var deepest = Path.Combine([tree.Root, "sel", .. Enumerable.Repeat("d", 120)]); // beyond 260 characters
        Directory.CreateDirectory(deepest);
        File.WriteAllText(Path.Combine(deepest, "bottom.txt"), "deep");

        var error = Assert.Throws<UploadPlanTooLargeException>(() =>
            UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs", new UploadPlanOptions { MaxDepth = 100 }));
        var whole = UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs", new UploadPlanOptions { MaxDepth = 128 });

        Assert.Equal((UploadPlanLimit.Depth, 100L), (error.Kind, error.Limit));
        Assert.Equal(101, error.Path!.Split('\\').Count(part => part == "d")); // names the first folder beyond the limit
        Assert.Equal(["bottom.txt", "top.txt"], whole.Files.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Empty(whole.Skipped);
        Assert.Equal(256, UploadPlanOptions.Default.MaxDepth);
        Assert.Equal(1_000_000, UploadPlanOptions.Default.MaxEntries);
    }

    [Fact]
    public void Too_many_entries_refuse_the_whole_plan_instead_of_cutting_it()
    {
        using var tree = new LinkFixture();
        for (var i = 0; i < 10; i++)
        {
            tree.File("x", "sel", $"f{i}.txt");
        }

        var error = Assert.Throws<UploadPlanTooLargeException>(() =>
            UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs", new UploadPlanOptions { MaxEntries = 5 }));

        Assert.Equal((UploadPlanLimit.Entries, 5L), (error.Kind, error.Limit));
    }

    [Fact]
    public void Byte_totals_are_checked_instead_of_wrapping()
    {
        Assert.Equal(3, UploadPlan.AddBytes(1, 2));
        var error = Assert.Throws<UploadPlanTooLargeException>(() => UploadPlan.AddBytes(long.MaxValue - 1, 2));
        Assert.Equal(UploadPlanLimit.TotalBytes, error.Kind);
    }

    [Fact]
    public void Planning_stops_when_cancelled_while_listing()
    {
        using var tree = new LinkFixture();
        tree.File("a", "sel", "one", "a.txt");
        tree.File("b", "sel", "two", "b.txt");
        using var cts = new CancellationTokenSource();
        var listed = 0;
        var options = new UploadPlanOptions
        {
            BeforeListing = _ =>
            {
                if (++listed == 2)
                {
                    cts.Cancel();
                }
            },
        };

        Assert.ThrowsAny<OperationCanceledException>(() => UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs", options, cts.Token));
        Assert.Equal(2, listed);
    }

    [Fact]
    public void Hidden_and_empty_files_are_part_of_the_selection()
    {
        using var tree = new LinkFixture();
        var hidden = tree.File("h", "sel", "hidden.txt");
        File.SetAttributes(hidden, FileAttributes.Hidden);
        tree.File(string.Empty, "sel", "empty.txt");

        var plan = UploadPlan.Build([Path.Combine(tree.Root, "sel")], "/docs");

        Assert.Equal(["empty.txt", "hidden.txt"], plan.Files.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(1, plan.TotalBytes);
    }

    // ------------------------------------------------------------ sending

    private sealed record Rig(FakeNas Nas, DsmTransport Transport, FileStationService Service, OperationRegistry Registry) : IDisposable
    {
        public void Dispose()
        {
            Registry.Dispose();
            Transport.Dispose();
        }

        public async Task<OperationSnapshot> UploadAsync(string[] paths) =>
            await Registry.TryStart(Service.UploadOperation(paths, "/docs", FileConflictPolicy.Skip)).Operation!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(20));

        public IReadOnlyList<RecordedRequest> Uploads => Nas.For(Upload, "upload").ToList();
    }

    private static Rig Setup()
    {
        var nas = new FakeNas();
        nas.Apis[Upload] = new FakeApi("entry.cgi", 1, 3);
        nas.Apis["SYNO.FileStation.CreateFolder"] = new FakeApi("entry.cgi", 1, 2);
        nas.On("SYNO.FileStation.CreateFolder", "create", """{"success":true,"data":{}}""");
        var transport = new DsmTransport(Endpoint, nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return new Rig(nas, transport, new FileStationService(transport), new OperationRegistry());
    }

    private static HttpResponseMessage Ok() => FakeNas.Json("""{"success":true,"data":{}}""");

    private static OperationItemResult Item(OperationSnapshot snapshot, string remote) => Assert.Single(snapshot.Items, i => i.Name == remote);

    private static UploadSkipReason ReasonOf(OperationItemResult item) => Assert.IsType<UploadSourceException>(item.Error).Reason;

    [Fact]
    public async Task Skipped_sources_are_reported_per_item_next_to_the_uploaded_ones()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var outside = tree.Dir("outside");
        tree.File("a", "sel", "a.txt");
        tree.File(string.Empty, "sel", "empty.txt");
        LinkFixture.MarkAsReparsePoint(tree.File("x", "sel", "linked.txt"));
        LinkFixture.Junction(Path.Combine(tree.Root, "sel", "j"), outside);
        rig.Nas.OnFunc(Upload, "upload", _ => Ok());

        var final = await rig.UploadAsync([Path.Combine(tree.Root, "sel")]);

        Assert.Equal(OperationState.PartiallySucceeded, final.State);
        Assert.Equal(OperationItemOutcome.Succeeded, Item(final, "/docs/sel/a.txt").Outcome);
        Assert.Equal(OperationItemOutcome.Succeeded, Item(final, "/docs/sel/empty.txt").Outcome); // a zero-byte file is uploaded
        Assert.Equal(UploadSkipReason.Link, ReasonOf(Item(final, "/docs/sel/linked.txt")));
        Assert.Equal(UploadSkipReason.Link, ReasonOf(Item(final, "/docs/sel/j")));
        Assert.Equal(2, rig.Uploads.Count);
        Assert.Contains(rig.Uploads, r => r.Body.Contains("filename=\"empty.txt\"", StringComparison.Ordinal));
    }

    // ------------------------------------------------------------ files cut in Windows: the originals after the upload

    private static async Task<OperationSnapshot> MoveAsync(Rig rig, string path) =>
        await rig.Registry.TryStart(rig.Service.UploadOperation([path], "/docs", FileConflictPolicy.Skip, moveSources: true))
            .Operation!.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(20));

    private static SourceKeptReason KeptReason(SourceRemoval removal, string path) =>
        Assert.IsType<SourceKeptException>(Assert.Single(removal.Kept, k => k.Name == path).Error).Reason;

    [Fact]
    public async Task A_move_from_this_computer_deletes_only_files_the_nas_shows_with_the_size_sent_and_keeps_a_folder_that_is_not_empty()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var confirmed = tree.File("aaaa", "sel", "a.txt");
        var otherSize = tree.File("bb", "sel", "sub", "b.txt");
        var empty = tree.Dir("sel", "empty");
        var selected = Path.Combine(tree.Root, "sel");
        rig.Nas.Apis["SYNO.FileStation.List"] = new FakeApi("entry.cgi", 1, 2, "JSON");
        rig.Nas.OnFunc(Upload, "upload", _ => Ok());
        rig.Nas.OnFunc("SYNO.FileStation.List", "getinfo", _ => FakeNas.Json("""
            {"success":true,"data":{"files":[
              {"name":"a.txt","path":"/docs/sel/a.txt","isdir":false,"additional":{"size":4}},
              {"name":"b.txt","path":"/docs/sel/sub/b.txt","isdir":false,"additional":{"size":1}}]}}
            """));

        var final = await MoveAsync(rig, selected);

        Assert.Equal(OperationKind.MoveFromComputer, final.Target.Kind);
        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.False(File.Exists(confirmed)); // the NAS shows it with the 4 bytes that were sent
        Assert.True(File.Exists(otherSize)); // the NAS shows another size: kept
        Assert.False(Directory.Exists(empty)); // created on the NAS and empty here
        Assert.True(Directory.Exists(selected));
        var removal = final.Removal!;
        Assert.Equal(RemovalOutcome.PartlyRemoved, removal.Outcome);
        Assert.Equal(SourceKeptReason.NotConfirmedOnNas, KeptReason(removal, otherSize));
        Assert.Equal(SourceKeptReason.FolderNotEmpty, KeptReason(removal, selected));
    }

    [Fact]
    public async Task A_move_from_this_computer_that_failed_on_the_nas_deletes_nothing_here_not_even_an_empty_folder()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var file = tree.File("aaaa", "sel", "a.txt");
        var empty = tree.Dir("sel", "empty");
        var selected = Path.Combine(tree.Root, "sel");
        rig.Nas.OnFunc(Upload, "upload", _ => FakeNas.Json("""{"success":false,"error":{"code":1100}}"""));

        var final = await MoveAsync(rig, selected);

        Assert.NotEqual(OperationState.Succeeded, final.State); // the empty folder was created on the NAS, the file was refused
        Assert.True(File.Exists(file));
        Assert.True(Directory.Exists(empty)); // the run did not reach its end: an empty folder stays too
        Assert.Equal(RemovalOutcome.NotRemoved, final.Removal!.Outcome);
        Assert.Equal(SourceKeptReason.NotConfirmedOnNas, KeptReason(final.Removal, selected));
        Assert.Empty(rig.Nas.For("SYNO.FileStation.List", "getinfo"));
    }

    [Fact]
    public async Task A_source_cannot_be_written_while_it_is_sent_and_a_file_that_grew_is_sent_whole()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var first = tree.File("first", "sel", "a.txt");
        var second = tree.File("old", "sel", "b.txt");
        Exception? writerRefused = null;
        rig.Nas.OnFunc(Upload, "upload", r =>
        {
            if (r.Body.Contains("filename=\"a.txt\"", StringComparison.Ordinal))
            {
                writerRefused = Record.Exception(() => new FileStream(first, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
                File.AppendAllText(second, " and new"); // b.txt changes after planning, before its turn
            }

            return Ok();
        });

        var final = await rig.UploadAsync([Path.Combine(tree.Root, "sel")]);

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.IsType<IOException>(writerRefused); // sharing violation: the file was locked against writers while it was sent
        var body = Assert.Single(rig.Uploads, r => r.Body.Contains("filename=\"b.txt\"", StringComparison.Ordinal)).Body;
        Assert.Contains("old and new", body, StringComparison.Ordinal);
        Assert.Equal(new FileInfo(first).Length + new FileInfo(second).Length, final.Progress!.TotalBytes);
    }

    [Fact]
    public async Task Files_open_for_writing_elsewhere_or_deleted_after_planning_are_skipped_and_the_rest_is_sent()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        tree.File("a", "sel", "a.txt");
        var busy = tree.File("b", "sel", "b.txt");
        var doomed = tree.File("c", "sel", "c.txt");
        tree.File("d", "sel", "d.txt");
        using var writer = new FileStream(busy, FileMode.Open, FileAccess.Write, FileShare.ReadWrite);
        rig.Nas.OnFunc(Upload, "upload", r =>
        {
            if (r.Body.Contains("filename=\"a.txt\"", StringComparison.Ordinal))
            {
                File.Delete(doomed);
            }

            return Ok();
        });

        var final = await rig.UploadAsync([Path.Combine(tree.Root, "sel")]);

        Assert.Equal(OperationState.PartiallySucceeded, final.State);
        Assert.Equal(UploadSkipReason.InUse, ReasonOf(Item(final, "/docs/sel/b.txt")));
        Assert.Equal(UploadSkipReason.Disappeared, ReasonOf(Item(final, "/docs/sel/c.txt")));
        Assert.Equal(OperationItemOutcome.Succeeded, Item(final, "/docs/sel/d.txt").Outcome);
        Assert.Equal(["a.txt", "d.txt"], rig.Uploads.Select(r => new[] { "a.txt", "b.txt", "c.txt", "d.txt" }
            .Single(n => r.Body.Contains($"filename=\"{n}\"", StringComparison.Ordinal))));
    }

    [Fact]
    public async Task A_folder_replaced_by_a_junction_after_planning_is_not_read_through()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        tree.File("a", "sel", "a.txt");
        tree.File("inside", "sel", "sub", "x.txt");
        var outside = tree.Dir("outside");
        tree.File("SECRET", "outside", "x.txt");
        rig.Nas.OnFunc(Upload, "upload", r =>
        {
            if (r.Body.Contains("filename=\"a.txt\"", StringComparison.Ordinal))
            {
                Directory.Move(Path.Combine(tree.Root, "sel", "sub"), Path.Combine(tree.Root, "sel", "sub-old"));
                LinkFixture.Junction(Path.Combine(tree.Root, "sel", "sub"), outside);
            }

            return Ok();
        });

        var final = await rig.UploadAsync([Path.Combine(tree.Root, "sel")]);

        Assert.Equal(UploadSkipReason.OutsideSelection, ReasonOf(Item(final, "/docs/sel/sub/x.txt")));
        Assert.DoesNotContain(rig.Uploads, r => r.Body.Contains("SECRET", StringComparison.Ordinal));
        Assert.Single(rig.Uploads);
    }

    [Fact]
    public async Task A_file_deeper_than_260_characters_is_opened_and_sent()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var deepest = Path.Combine([tree.Root, "sel", .. Enumerable.Repeat("d", 120)]);
        Directory.CreateDirectory(deepest);
        File.WriteAllText(Path.Combine(deepest, "bottom.txt"), "deep");
        rig.Nas.OnFunc(Upload, "upload", _ => Ok());
        rig.Service.UploadPlanning = new UploadPlanOptions { MaxDepth = 128 };

        var final = await rig.UploadAsync([Path.Combine(tree.Root, "sel")]);

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Contains("deep", Assert.Single(rig.Uploads).Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cancelling_while_the_selection_is_listed_sends_nothing()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        tree.File("a", "sel", "one", "a.txt");
        tree.File("b", "sel", "two", "b.txt");
        using var listing = new SemaphoreSlim(0);
        using var proceed = new SemaphoreSlim(0);
        rig.Service.UploadPlanning = new UploadPlanOptions
        {
            BeforeListing = _ =>
            {
                listing.Release();
                proceed.Wait();
            },
        };
        rig.Nas.OnFunc(Upload, "upload", _ => Ok());

        var operation = rig.Registry.TryStart(rig.Service.UploadOperation([Path.Combine(tree.Root, "sel")], "/docs", FileConflictPolicy.Skip)).Operation!;
        Assert.True(await listing.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(operation.RequestCancel());
        proceed.Release(10);
        var final = await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal((OperationState.CancelledConfirmed, false), (final.State, final.Sent));
        Assert.Empty(rig.Uploads);
    }

    [Fact]
    public async Task An_upload_by_path_holds_the_file_against_writers_for_the_whole_request()
    {
        using var rig = Setup();
        using var tree = new LinkFixture();
        var file = tree.File("config", "backup.dss");
        Exception? writerRefused = null;
        rig.Nas.OnFunc(Upload, "upload", _ =>
        {
            writerRefused = Record.Exception(() => new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite).Dispose());
            return Ok();
        });

        await rig.Transport.UploadFileAsync(FileStationService.UploadApi, new Dictionary<string, string> { ["path"] = "/docs" }, file, "backup.dss");

        Assert.IsType<IOException>(writerRefused);
        using var after = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite); // released after the request
    }
}
