using System.Text;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Tests;

/// <summary>
/// The one clipboard of the Files module: what a paste on the NAS refuses before anything is sent, how items copied or cut on the NAS are
/// listed for File Explorer, and how a paste in Windows is followed as an operation of the session. File Explorer itself is not involved:
/// the tests call what the clipboard object calls when Windows asks for a file or reports the end of a paste.
/// </summary>
public sealed class ClipboardTransferTests
{
    // ------------------------------------------------------------ paste rules on the NAS

    [Theory]
    [InlineData("/s/a", "/s", "a")]
    [InlineData("/s", "", "s")]
    [InlineData("/s/d/e.txt", "/s/d", "e.txt")]
    public void Parent_and_name_of_a_nas_path(string path, string parent, string name)
    {
        Assert.Equal(parent, NasPasteRules.ParentOf(path));
        Assert.Equal(name, NasPasteRules.NameOf(path));
    }

    [Fact]
    public void A_paste_into_the_folder_the_items_come_from_or_into_a_pasted_folder_is_refused()
    {
        Assert.Equal(NasPasteProblem.SameFolder, NasPasteRules.Check(["/s/a.txt", "/s/b"], "/s"));
        Assert.Equal(NasPasteProblem.IntoItself, NasPasteRules.Check(["/s/b"], "/s/b"));
        Assert.Equal(NasPasteProblem.IntoItself, NasPasteRules.Check(["/s/b"], "/s/b/c/d"));
        Assert.Equal(NasPasteProblem.None, NasPasteRules.Check(["/s/b"], "/s/bc")); // a name that only starts the same is another folder
        Assert.Equal(NasPasteProblem.None, NasPasteRules.Check(["/s/a.txt"], "/t"));
        Assert.Equal(NasPasteProblem.None, NasPasteRules.Check(["/s/a.txt", "/t/b"], "/t/c"));
    }

    [Theory]
    [InlineData("/dane/zdjęcia", "/dane/zdjęcia")]
    [InlineData("  /dane/zdjęcia/  ", "/dane/zdjęcia")]
    [InlineData("/dane", "/dane")]
    [InlineData("/", null)] // the shared folders themselves: nothing can be pasted beside them
    [InlineData("", null)]
    [InlineData("dane/zdjęcia", null)]
    [InlineData("\\\\nas\\dane", null)]
    [InlineData("/dane//zdjęcia", null)]
    [InlineData("/dane/../tajne", null)]
    [InlineData("/dane/./x", null)]
    [InlineData(null, null)]
    public void A_typed_folder_path_is_taken_only_in_the_form_the_nas_uses(string? typed, string? expected) =>
        Assert.Equal(expected, NasPasteRules.NormalizeTypedFolder(typed));

    // ------------------------------------------------------------ the listing for File Explorer

    /// <summary>A NAS of folders and files with sizes; every listing is counted and can be made to fail.</summary>
    private sealed class FakeNas : IExportSource
    {
        private readonly Dictionary<string, (long? Size, bool Directory)> _items = new(StringComparer.Ordinal);
        private readonly Dictionary<string, byte[]> _content = new(StringComparer.Ordinal);

        public List<string> Deleted { get; } = [];

        public List<string> Downloads { get; } = [];

        /// <summary>Bytes the transfer of a file ends with, instead of its content (a cut or overlong transfer).</summary>
        public Dictionary<string, byte[]> Served { get; } = new(StringComparer.Ordinal);

        public Func<string, FileStationPage, FileStationPage>? Page { get; set; }

        public ExportPlanOptions Options { get; set; } = ExportPlanOptions.Default;

        public FakeNas Folder(string path)
        {
            _items[path] = (null, true);
            return this;
        }

        public FakeNas File(string path, string content, long? size = null)
        {
            _items[path] = (size ?? Encoding.UTF8.GetByteCount(content), false);
            _content[path] = Encoding.UTF8.GetBytes(content);
            return this;
        }

        public FileStationItem Item(string path) =>
            _items[path] is var (size, directory)
                ? new FileStationItem(NasPasteRules.NameOf(path), path, directory, size, directory ? null : new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero))
                : throw new KeyNotFoundException(path);

        public Task<FileStationPage> ListAsync(string folder, int offset, int limit, CancellationToken token)
        {
            var children = _items.Keys.Where(p => NasPasteRules.ParentOf(p) == folder).Order(StringComparer.Ordinal).Select(Item).ToList();
            var page = new FileStationPage(children.Skip(offset).Take(limit).ToList(), children.Count, offset);
            return Task.FromResult(Page is null ? page : Page(folder, page));
        }

        public Task<ExportPlan> BuildExportPlanAsync(IReadOnlyList<FileStationItem> roots, CancellationToken cancellationToken) =>
            ExportPlan.BuildAsync(roots, ListAsync, Options, cancellationToken);

        public Task<IReadOnlyList<FileStationItem>> GetItemsAsync(IReadOnlyList<string> paths, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FileStationItem>>(paths.Where(_items.ContainsKey).Select(Item).ToList());

        public async Task<long> DownloadFileToStreamAsync(string path, Stream sink, CancellationToken cancellationToken)
        {
            lock (Downloads)
            {
                Downloads.Add(path);
            }

            var bytes = Served.TryGetValue(path, out var served) ? served : _content[path];
            await sink.WriteAsync(bytes, cancellationToken);
            await sink.FlushAsync(cancellationToken);
            return bytes.Length;
        }

        public async Task<OperationSnapshot> DeleteForMoveAsync(IReadOnlyList<string> paths, CancellationToken abort)
        {
            using var registry = new OperationRegistry();
            var start = registry.TryStart(new OperationRequest(
                new OperationTarget(OperationKind.Delete, paths, null, paths.Select(OperationResource.NasWrite)),
                OperationWork.FromDelegate(control =>
                {
                    control.MarkSent();
                    lock (Deleted)
                    {
                        Deleted.AddRange(paths);
                    }

                    foreach (var path in paths)
                    {
                        foreach (var key in _items.Keys.Where(k => k == path || k.StartsWith(path + "/", StringComparison.Ordinal)).ToList())
                        {
                            _items.Remove(key);
                        }
                    }

                    return Task.FromResult(new OperationResult(OperationState.Succeeded));
                })));
            return await start.Operation!.WhenSettledAsync();
        }
    }

    private static FakeNas Sample() => new FakeNas()
        .Folder("/s")
        .Folder("/s/d")
        .File("/s/d/a.txt", "hello")
        .Folder("/s/d/e")
        .File("/s/d/e/c.txt", "nested")
        .File("/s/b.txt", string.Empty);

    [Fact]
    public async Task Folders_come_before_their_content_with_paths_relative_to_the_pasted_folder()
    {
        var nas = Sample();
        var plan = await nas.BuildExportPlanAsync([nas.Item("/s/d"), nas.Item("/s/b.txt")], default);

        Assert.Equal(["d", "d\\a.txt", "d\\e", "d\\e\\c.txt", "b.txt"], plan.Entries.Select(e => e.RelativePath));
        Assert.Equal([true, false, true, false, false], plan.Entries.Select(e => e.IsDirectory));
        Assert.Equal(2, plan.Roots.Count);
        Assert.Equal(3, plan.FileCount);
        Assert.Equal(11, plan.TotalBytes);
        Assert.Empty(plan.Skipped);
    }

    [Fact]
    public async Task Names_windows_cannot_create_and_files_of_unknown_size_are_left_out_and_named()
    {
        var nas = new FakeNas()
            .Folder("/s/d")
            .File("/s/d/ok.txt", "x")
            .File("/s/d/a:b.txt", "x")
            .File("/s/d/CON", "x")
            .File("/s/d/trailing.", "x")
            .File("/s/d/nosize.bin", "x");
        nas.Page = (_, page) => page with { Items = page.Items.Select(i => i.Name == "nosize.bin" ? i with { Size = null } : i).ToList() };
        var plan = await nas.BuildExportPlanAsync([nas.Item("/s/d")], default);

        Assert.Equal(["d", "d\\ok.txt"], plan.Entries.Select(e => e.RelativePath));
        Assert.Equal(
            [("/s/d/CON", ExportSkipReason.NameNotAllowed), ("/s/d/a:b.txt", ExportSkipReason.NameNotAllowed),
             ("/s/d/nosize.bin", ExportSkipReason.SizeUnknown), ("/s/d/trailing.", ExportSkipReason.NameNotAllowed)],
            plan.Skipped.OrderBy(s => s.NasPath, StringComparer.Ordinal).Select(s => (s.NasPath, s.Reason)));
    }

    [Fact]
    public async Task A_folder_that_cannot_be_listed_completely_or_too_many_items_fail_the_whole_listing()
    {
        var nas = Sample();
        nas.Page = (folder, page) => folder == "/s/d/e" ? page with { TotalReported = false } : page;
        var incomplete = await Assert.ThrowsAsync<ExportListingIncompleteException>(() => nas.BuildExportPlanAsync([nas.Item("/s/d")], default));
        Assert.Equal(("/s/d/e", FolderScanGap.TotalMissing), (incomplete.Folder, incomplete.Gap));

        nas.Page = (folder, page) => folder == "/s/d" ? page with { Total = page.Total + 1 } : page;
        var ended = await Assert.ThrowsAsync<ExportListingIncompleteException>(() => nas.BuildExportPlanAsync([nas.Item("/s/d")], default));
        Assert.Equal(FolderScanGap.EndedBeforeTotal, ended.Gap);

        nas.Page = null;
        nas.Options = new ExportPlanOptions { MaxEntries = 3 };
        var large = await Assert.ThrowsAsync<ExportPlanTooLargeException>(() => nas.BuildExportPlanAsync([nas.Item("/s/d")], default));
        Assert.Equal(3, large.Limit);
    }

    [Fact]
    public async Task Only_items_handed_over_completely_and_unchanged_since_may_be_deleted_after_a_move()
    {
        var nas = Sample();
        var plan = await nas.BuildExportPlanAsync([nas.Item("/s/d"), nas.Item("/s/b.txt")], default);
        var everything = plan.RemovableAfter(_ => true);
        Assert.Equal(["/s/d", "/s/b.txt"], everything);

        // c.txt (index 3) was not handed over: d and e stay, a.txt (fully handed over) may go, and so may b.txt.
        var partly = plan.RemovableAfter(i => i != 3);
        Assert.Equal(["/s/d/a.txt", "/s/b.txt"], partly);

        nas.File("/s/d/e/new.txt", "added later");
        var now = await nas.BuildExportPlanAsync(await nas.GetItemsAsync(everything, default), default);
        Assert.Equal(["/s/b.txt"], plan.UnchangedSince(everything, now)); // d gained a file after the copy: it is kept
    }

    [Fact]
    public async Task A_skipped_item_keeps_its_folder_on_the_nas()
    {
        var nas = new FakeNas().Folder("/s/d").File("/s/d/ok.txt", "x").File("/s/d/a|b", "x");
        var plan = await nas.BuildExportPlanAsync([nas.Item("/s/d")], default);

        Assert.Equal(["/s/d/ok.txt"], plan.RemovableAfter(_ => true));
    }

    // ------------------------------------------------------------ a paste in Windows as an operation of the session

    private static readonly ExportTimings Fast = new()
    {
        PollInterval = TimeSpan.FromMilliseconds(10),
        IdleLimit = TimeSpan.FromMinutes(5),
        ConfirmWait = TimeSpan.FromMilliseconds(200),
    };

    private static string ReadAll(ExportFileReader reader)
    {
        var bytes = new List<byte>();
        var buffer = new byte[3];
        int n;
        while ((n = reader.Read(buffer)) > 0)
        {
            bytes.AddRange(buffer.AsSpan(0, n).ToArray());
        }

        return Encoding.UTF8.GetString([.. bytes]);
    }

    private static async Task<OperationSnapshot> SettledAsync(ClipboardExport export)
    {
        var operation = export.CurrentOperation ?? throw new InvalidOperationException("No paste started.");
        return await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(30));
    }

    [Fact]
    public async Task A_copy_pasted_in_windows_is_one_operation_that_hands_over_every_file_and_deletes_nothing()
    {
        var nas = Sample();
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d"), nas.Item("/s/b.txt")], move: false, Fast);
        var plan = await export.Plan;

        Assert.Equal("hello", ReadAll(export.OpenFile(1)));
        Assert.Equal("nested", ReadAll(export.OpenFile(3)));
        export.OpenFile(4).Dispose(); // 0 bytes: confirmed without a read
        var final = await SettledAsync(export);

        Assert.Equal(OperationKind.CopyToComputer, final.Target.Kind);
        Assert.False(final.Target.ChangesNas);
        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Equal(plan.FileCount, final.CountItems(OperationItemOutcome.Succeeded));
        Assert.Null(final.Removal);
        Assert.Empty(nas.Deleted);
        Assert.Throws<ArgumentOutOfRangeException>(() => export.OpenFile(0)); // a folder has no content to read
    }

    [Fact]
    public async Task A_cut_pasted_in_windows_deletes_the_originals_only_after_windows_confirmed_the_move()
    {
        var nas = Sample();
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d"), nas.Item("/s/b.txt")], move: true, Fast);
        await export.Plan;

        export.ReportPasteStarted();
        Assert.Equal("hello", ReadAll(export.OpenFile(1)));
        Assert.Equal("nested", ReadAll(export.OpenFile(3)));
        export.OpenFile(4).Dispose();
        export.ReportPasteEnded(true, PasteEffect.Move);
        var final = await SettledAsync(export);

        Assert.Equal(OperationKind.MoveToComputer, final.Target.Kind);
        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Equal(RemovalOutcome.Removed, final.Removal!.Outcome);
        Assert.Equal(2, final.Removal.Removed);
        Assert.Equal(["/s/d", "/s/b.txt"], nas.Deleted);
    }

    [Fact]
    public async Task A_cut_whose_paste_windows_never_confirmed_keeps_every_original()
    {
        var nas = Sample();
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d"), nas.Item("/s/b.txt")], move: true, Fast);
        await export.Plan;

        Assert.Equal("hello", ReadAll(export.OpenFile(1)));
        Assert.Equal("nested", ReadAll(export.OpenFile(3)));
        export.OpenFile(4).Dispose();
        var final = await SettledAsync(export); // every file handed over, then no confirmation within the wait

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Equal(RemovalOutcome.NotRemoved, final.Removal!.Outcome);
        Assert.All(final.Removal.Kept, k => Assert.Equal(SourceKeptReason.PasteNotConfirmed, Assert.IsType<SourceKeptException>(k.Error).Reason));
        Assert.Empty(nas.Deleted);
    }

    [Fact]
    public async Task A_cut_pasted_as_a_copy_keeps_the_originals()
    {
        var nas = Sample();
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/b.txt")], move: true, Fast);
        await export.Plan;

        export.OpenFile(0).Dispose();
        export.ReportPasteEnded(true, PasteEffect.Copy);
        var final = await SettledAsync(export);

        Assert.Equal(RemovalOutcome.NotRemoved, final.Removal!.Outcome);
        Assert.Empty(nas.Deleted);
    }

    [Theory]
    [InlineData("hel")] // the NAS ended the transfer early
    [InlineData("hello!")] // the NAS sent more than it listed
    public async Task A_file_whose_transfer_does_not_match_its_listed_size_fails_and_its_folder_stays_on_the_nas(string served)
    {
        var nas = Sample();
        nas.Served["/s/d/a.txt"] = Encoding.UTF8.GetBytes(served);
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d"), nas.Item("/s/b.txt")], move: true, Fast);
        await export.Plan;

        Assert.Throws<TransferIntegrityException>(() => ReadAll(export.OpenFile(1)));
        Assert.Equal("nested", ReadAll(export.OpenFile(3)));
        export.OpenFile(4).Dispose();
        export.ReportPasteEnded(true, PasteEffect.Move);
        var final = await SettledAsync(export);

        Assert.Equal(OperationState.PartiallySucceeded, final.State);
        var failed = Assert.Single(final.Items, i => i.Outcome == OperationItemOutcome.Failed);
        Assert.Equal("d\\a.txt", failed.Name);
        Assert.IsType<TransferIntegrityException>(failed.Error);
        Assert.Equal(["/s/d/e", "/s/b.txt"], nas.Deleted); // e and b.txt were handed over completely; d holds the failed file
        Assert.Equal(RemovalOutcome.Removed, final.Removal!.Outcome);
    }

    [Fact]
    public async Task An_original_changed_on_the_nas_after_the_paste_is_kept_with_its_reason()
    {
        var nas = Sample();
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d"), nas.Item("/s/b.txt")], move: true, Fast);
        await export.Plan;

        Assert.Equal("hello", ReadAll(export.OpenFile(1)));
        Assert.Equal("nested", ReadAll(export.OpenFile(3)));
        export.OpenFile(4).Dispose();
        nas.File("/s/b.txt", "changed meanwhile");
        export.ReportPasteEnded(true, PasteEffect.Move);
        var final = await SettledAsync(export);

        Assert.Equal(["/s/d"], nas.Deleted);
        Assert.Equal(RemovalOutcome.PartlyRemoved, final.Removal!.Outcome);
        var kept = Assert.Single(final.Removal.Kept);
        Assert.Equal("/s/b.txt", kept.Name);
        Assert.Equal(SourceKeptReason.ChangedSinceTransfer, Assert.IsType<SourceKeptException>(kept.Error).Reason);
    }

    [Fact]
    public async Task Items_the_listing_left_out_are_reported_as_skipped_in_the_paste()
    {
        var nas = new FakeNas().Folder("/s/d").File("/s/d/ok.txt", "x").File("/s/d/a|b", "x");
        using var registry = new OperationRegistry();
        using var export = new ClipboardExport(nas, registry, [nas.Item("/s/d")], move: false, Fast);
        await export.Plan;

        Assert.Equal("x", ReadAll(export.OpenFile(1)));
        export.ReportPasteEnded(true, PasteEffect.Copy);
        var final = await SettledAsync(export);

        var skipped = Assert.Single(final.Items, i => i.Outcome == OperationItemOutcome.Skipped);
        Assert.Equal(ExportSkipReason.NameNotAllowed, Assert.IsType<ExportSkippedException>(skipped.Error).Reason);
    }
}
