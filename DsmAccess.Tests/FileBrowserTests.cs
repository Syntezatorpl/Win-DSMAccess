using DsmAccess.Core.FileStation;
using DsmAccess.Core.Operations;

namespace DsmAccess.Tests;

/// <summary>
/// One committed File Station state and one operation gate. Listings and mutations are fakes whose answers the test releases
/// in any order (TaskCompletionSource without asynchronous continuations, so every step runs to completion before the next line).
/// </summary>
public sealed class FileBrowserTests
{
    private const int PageSize = 200;

    // ------------------------------------------------------------ fakes

    private sealed class Listing
    {
        public sealed record Call(string? Path, int Offset, CancellationToken Token, TaskCompletionSource<FileStationPage> Answer);

        public List<Call> Calls { get; } = [];

        public Task<FileStationPage> Load(string? path, int offset, int limit, CancellationToken token)
        {
            var answer = new TaskCompletionSource<FileStationPage>();
            Calls.Add(new Call(path, offset, token, answer));
            return answer.Task;
        }

        public Call Last(string? path) => Calls.Last(c => c.Path == path);
    }

    private static FileStationPage Page(string folder, int offset, int total, params string[] names) =>
        new(names.Select(n => new FileStationItem(n, folder + "/" + n, n.StartsWith("dir", StringComparison.Ordinal), 1, null)).ToList(), total, offset);

    private static FileStationPage Shares(params string[] names) =>
        new(names.Select(n => new FileStationItem(n, "/" + n, true, null, null)).ToList(), names.Length, 0);

    private sealed class Mutations : IFileStationMutations
    {
        public List<string> Calls { get; } = [];

        public TaskCompletionSource? Hold { get; set; }

        private async Task Record(string call)
        {
            Calls.Add(call);
            if (Hold is { } hold)
            {
                await hold.Task;
            }
        }

        public Task CreateFolderAsync(string parentPath, string name, bool forceParent = false, CancellationToken cancellationToken = default) =>
            Record($"create {parentPath} {name}");

        public Task RenameAsync(string path, string newName, CancellationToken cancellationToken = default) => Record($"rename {path} {newName}");

        public OperationRequest DeleteOperation(IReadOnlyList<string> paths) =>
            Operation(OperationKind.Delete, paths, null, "delete " + string.Join(",", paths));

        public OperationRequest CopyMoveOperation(IReadOnlyList<string> sourcePaths, string destinationFolder, bool move, FileConflictPolicy policy) =>
            Operation(move ? OperationKind.Move : OperationKind.Copy, sourcePaths, destinationFolder,
                $"{(move ? "move" : "copy")} {string.Join(",", sourcePaths)} -> {destinationFolder}");

        /// <summary>A session operation whose single NAS call is <see cref="Record"/>.</summary>
        private OperationRequest Operation(OperationKind kind, IReadOnlyList<string> paths, string? destination, string call) => new(
            new OperationTarget(kind, paths, destination, paths.Select(OperationResource.NasWrite)),
            OperationWork.FromDelegate(async control =>
            {
                control.MarkSent();
                await Record(call);
                return new OperationResult(OperationState.Succeeded);
            }));
    }

    private static (Listing Listing, FileBrowserNavigator Navigator, Mutations Mutations, FileBrowserCommands Commands) Create()
    {
        var listing = new Listing();
        var navigator = new FileBrowserNavigator(listing.Load, PageSize);
        var mutations = new Mutations();
        return (listing, navigator, mutations, new FileBrowserCommands(navigator, new FileOperationGate(), mutations, new OperationRegistry()));
    }

    /// <summary>The listing call after the first <paramref name="known"/> ones, once it was made (at most 10 s).</summary>
    private static async Task<Listing.Call> WaitForCallAsync(Listing listing, int known)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (listing.Calls.Count <= known)
        {
            Assert.True(DateTime.UtcNow < deadline, "The command did not reload the folder.");
            await Task.Delay(10);
        }

        return listing.Calls[known];
    }

    /// <summary>Displays <paramref name="page"/> for <paramref name="folder"/> through a real navigation.</summary>
    private static FileBrowserView Show(Listing listing, FileBrowserNavigator navigator, string? folder, FileStationPage page)
    {
        var navigation = navigator.NavigateAsync(folder);
        listing.Last(folder).Answer.SetResult(page);
        var result = navigation.GetAwaiter().GetResult();
        Assert.Equal(FileBrowserOutcome.Committed, result.Outcome);
        return result.View!;
    }

    /// <summary>The invariant: everything displayed and every row comes from the one committed request.</summary>
    private static void AssertCoherent(FileBrowserNavigator navigator, string? expectedPath, FileStationPage expectedPage)
    {
        var view = navigator.Committed!;
        Assert.Equal(expectedPath, view.Path);
        Assert.Same(expectedPage.Items, view.Items);
        Assert.All(view.Items, item => Assert.StartsWith((expectedPath ?? string.Empty) + "/", item.Path, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------ navigation

    [Fact]
    public async Task A_then_B_with_reversed_completion_shows_B_and_discards_A()
    {
        var (listing, navigator, _, _) = Create();
        var toA = navigator.NavigateAsync("/a");
        var toB = navigator.NavigateAsync("/b");
        Assert.True(listing.Last("/a").Token.IsCancellationRequested); // the older load is cancelled
        var pageA = Page("/a", 0, 1, "fromA");
        var pageB = Page("/b", 0, 1, "fromB");

        listing.Last("/b").Answer.SetResult(pageB);
        listing.Last("/a").Answer.SetResult(pageA); // a late answer that ignored the cancellation

        Assert.Equal(FileBrowserOutcome.Committed, (await toB).Outcome);
        Assert.Equal(FileBrowserOutcome.Discarded, (await toA).Outcome);
        AssertCoherent(navigator, "/b", pageB);
        Assert.Null(navigator.Desired);
    }

    [Fact]
    public async Task A_answer_arriving_before_B_is_never_rendered_under_B()
    {
        var (listing, navigator, _, _) = Create();
        var toA = navigator.NavigateAsync("/a");
        var toB = navigator.NavigateAsync("/b");

        listing.Last("/a").Answer.SetResult(Page("/a", 0, 1, "fromA")); // the old bug: A shown with the title and path of B
        Assert.Equal(FileBrowserOutcome.Discarded, (await toA).Outcome);
        Assert.Null(navigator.Committed);
        Assert.Equal("/b", navigator.Desired!.Path);

        var pageB = Page("/b", 0, 1, "fromB");
        listing.Last("/b").Answer.SetResult(pageB);
        await toB;
        AssertCoherent(navigator, "/b", pageB);
    }

    [Fact]
    public async Task Page_changes_during_a_load_build_on_the_requested_page_and_only_the_last_one_commits()
    {
        var (listing, navigator, _, _) = Create();
        Show(listing, navigator, "/f", Page("/f", 0, 450, "p1"));

        var second = navigator.ChangePageAsync(1);
        var third = navigator.ChangePageAsync(1); // pressed again before page 2 arrived
        Assert.Equal([200, 400], listing.Calls.Skip(1).Select(c => c.Offset));

        listing.Calls[1].Answer.SetResult(Page("/f", 200, 450, "p2"));
        var page3 = Page("/f", 400, 450, "p3");
        listing.Calls[2].Answer.SetResult(page3);

        Assert.Equal(FileBrowserOutcome.Discarded, (await second).Outcome);
        Assert.Equal(FileBrowserOutcome.Committed, (await third).Outcome);
        AssertCoherent(navigator, "/f", page3);
        Assert.Equal(400, navigator.Committed!.Offset);
        Assert.True(navigator.Committed.HasPrevious);
    }

    [Fact]
    public async Task A_page_change_while_another_folder_loads_is_ignored()
    {
        var (listing, navigator, _, _) = Create();
        var pageF = Page("/f", 0, 450, "p1");
        Show(listing, navigator, "/f", pageF);
        var elsewhere = navigator.NavigateAsync("/g");

        var paging = await navigator.ChangePageAsync(1);

        Assert.Equal(FileBrowserOutcome.Ignored, paging.Outcome);
        Assert.Equal(2, listing.Calls.Count); // no request for /f page 2 and none for /g page 2
        listing.Last("/g").Answer.SetResult(Page("/g", 0, 1, "g1"));
        await elsewhere;
        Assert.Equal("/g", navigator.Committed!.Path);
    }

    [Fact]
    public async Task Pages_outside_the_range_are_not_requested()
    {
        var (listing, navigator, _, _) = Create();
        Show(listing, navigator, "/f", Page("/f", 0, 5, "a"));

        Assert.Equal(FileBrowserOutcome.Ignored, (await navigator.ChangePageAsync(-1)).Outcome);
        Assert.Equal(FileBrowserOutcome.Ignored, (await navigator.ChangePageAsync(1)).Outcome);
        Assert.Single(listing.Calls);
    }

    [Fact]
    public async Task A_page_past_the_end_falls_back_to_the_last_page_of_the_same_request()
    {
        var (listing, navigator, _, _) = Create();
        Show(listing, navigator, "/f", Page("/f", 0, 450, "p1"));
        var paging = navigator.ChangePageAsync(1);

        listing.Calls[1].Answer.SetResult(new FileStationPage([], 150, 200)); // items deleted meanwhile
        var last = Page("/f", 0, 150, "only");
        listing.Calls[2].Answer.SetResult(last);

        Assert.Equal(FileBrowserOutcome.Committed, (await paging).Outcome);
        Assert.Equal(0, listing.Calls[2].Offset);
        AssertCoherent(navigator, "/f", last);
    }

    [Fact]
    public async Task A_failed_B_after_a_successful_A_keeps_A_complete_and_targetable()
    {
        var (listing, navigator, _, _) = Create();
        var pageA = Page("/a", 0, 1, "x");
        var shown = Show(listing, navigator, "/a", pageA);
        var toB = navigator.NavigateAsync("/b");

        listing.Last("/b").Answer.SetException(new IOException("B is gone"));
        var result = await toB;

        Assert.Equal(FileBrowserOutcome.Failed, result.Outcome);
        Assert.Equal("/b", result.Request!.Path);
        Assert.Same(shown, result.View);
        Assert.Same(shown, navigator.Committed);
        Assert.Equal("/a", navigator.Capture(shown.Items)!.Path);
    }

    [Fact]
    public async Task A_failed_first_load_leaves_an_explicit_unavailable_state_with_no_action_context()
    {
        var (listing, navigator, mutations, commands) = Create();
        var root = navigator.NavigateAsync(null);
        listing.Last(null).Answer.SetException(new IOException("offline"));

        var result = await root;

        Assert.Equal(FileBrowserOutcome.Failed, result.Outcome);
        Assert.Null(result.View);
        Assert.Null(navigator.Committed);
        Assert.Null(navigator.Capture([]));
        Assert.Equal(FileCommandStatus.NothingDisplayed, (await commands.CreateFolderAsync(_ => Task.FromResult<string?>("n"), default)).Status);
        Assert.Empty(mutations.Calls);
    }

    [Fact]
    public async Task Going_up_starts_from_the_displayed_folder_and_focuses_the_folder_left()
    {
        var (listing, navigator, _, _) = Create();
        Show(listing, navigator, "/share/sub", Page("/share/sub", 0, 1, "f"));

        var up = navigator.GoUpAsync();
        Assert.Equal("/share", listing.Calls[^1].Path);
        listing.Calls[^1].Answer.SetResult(Page("/share", 0, 1, "sub"));

        var view = (await up).View!;
        Assert.Equal("sub", view.FocusName);
        Assert.Equal("/share", view.Path);
    }

    [Fact]
    public async Task Closing_during_a_load_discards_the_answer_and_later_requests_without_an_exception()
    {
        var (listing, navigator, _, _) = Create();
        var shares = Shares("photo");
        Show(listing, navigator, null, shares);
        var loading = navigator.NavigateAsync("/photo");

        navigator.Dispose();
        listing.Last("/photo").Answer.SetResult(Page("/photo", 0, 1, "late"));

        Assert.Equal(FileBrowserOutcome.Discarded, (await loading).Outcome);
        Assert.True(listing.Last("/photo").Token.IsCancellationRequested);
        Assert.Equal(FileBrowserOutcome.Discarded, (await navigator.NavigateAsync("/other")).Outcome);
        Assert.Same(shares.Items, navigator.Committed!.Items); // nothing was committed after closing
    }

    // ------------------------------------------------------------ frozen targets and the gate

    [Fact]
    public async Task Navigating_while_the_rename_dialog_is_open_renames_the_item_that_was_shown_and_does_not_refresh_the_new_folder()
    {
        var (listing, navigator, mutations, commands) = Create();
        var pageA = Page("/a", 0, 1, "report.txt");
        var shown = Show(listing, navigator, "/a", pageA);
        var dialog = new TaskCompletionSource<string?>();
        FileActionContext? asked = null;

        var renaming = commands.RenameAsync(shown.Items, (context, item) =>
        {
            asked = context;
            return dialog.Task;
        }, default);
        var pageB = Page("/b", 0, 1, "other");
        Show(listing, navigator, "/b", pageB); // a load that completes while the dialog is open
        var callsBefore = listing.Calls.Count;
        dialog.SetResult("final.txt");
        var result = await renaming;

        Assert.Equal(FileCommandStatus.Done, result.Status);
        Assert.Equal(["rename /a/report.txt final.txt"], mutations.Calls);
        Assert.Equal("/a", asked!.Path);
        Assert.Null(result.Refresh); // /a is no longer displayed: /b is not reloaded with /a's change
        Assert.Equal(callsBefore, listing.Calls.Count);
        AssertCoherent(navigator, "/b", pageB);
    }

    [Fact]
    public async Task Repeated_delete_sends_one_request_for_the_frozen_selection()
    {
        var (listing, navigator, mutations, commands) = Create();
        var shown = Show(listing, navigator, "/a", Page("/a", 0, 2, "x", "y"));
        var confirm = new TaskCompletionSource<bool>();
        mutations.Hold = new TaskCompletionSource();

        var first = commands.DeleteAsync(shown.Items, _ => confirm.Task);
        var second = await commands.DeleteAsync(shown.Items, _ => Task.FromResult(true)); // Delete pressed again
        var third = await commands.DeleteAsync([shown.Items[0]], _ => Task.FromResult(true)); // menu entry
        confirm.SetResult(true);
        var whileRunning = await commands.DeleteAsync(shown.Items, _ => Task.FromResult(true)); // during the NAS call
        var callsBefore = listing.Calls.Count;
        mutations.Hold.SetResult();

        // The delete is a session operation; it settles (and the command reloads) on whatever thread the work finishes.
        var refresh = await WaitForCallAsync(listing, callsBefore);
        refresh.Answer.SetResult(Page("/a", 0, 0));
        var done = await first;

        Assert.Equal(FileCommandStatus.Busy, second.Status);
        Assert.Equal(FileCommandStatus.Busy, third.Status);
        Assert.Equal(FileCommandStatus.Busy, whileRunning.Status);
        Assert.Equal(FileCommandStatus.Done, done.Status);
        Assert.Equal(["delete /a/x,/a/y"], mutations.Calls);
        Assert.Equal(("/a", 0), (refresh.Path, refresh.Offset)); // the folder was still displayed: it is reloaded
        Assert.Equal(FileBrowserOutcome.Committed, done.Refresh!.Outcome);
        Assert.False(commands.Gate.IsBusy);
    }

    [Fact]
    public async Task Paste_and_create_share_the_gate_with_every_other_mutation()
    {
        var (listing, navigator, mutations, commands) = Create();
        Show(listing, navigator, "/dest", Page("/dest", 0, 0));
        var ask = new TaskCompletionSource<FileConflictPolicy?>();

        var paste = commands.PasteAsync(["/src/a"], move: false, _ => ask.Task);
        var secondPaste = await commands.PasteAsync(["/src/a"], move: false, _ => Task.FromResult<FileConflictPolicy?>(FileConflictPolicy.Skip));
        var create = await commands.CreateFolderAsync(_ => Task.FromResult<string?>("n"), default);
        var transferLease = commands.Gate.TryEnter("upload");
        ask.SetResult(FileConflictPolicy.Overwrite);
        listing.Calls[^1].Answer.SetResult(Page("/dest", 0, 1, "a"));
        await paste;

        Assert.Equal(FileCommandStatus.Busy, secondPaste.Status);
        Assert.Equal(FileCommandStatus.Busy, create.Status);
        Assert.Null(transferLease); // an upload cannot start while the paste holds the gate
        Assert.Equal(["copy /src/a -> /dest"], mutations.Calls);

        var created = commands.CreateFolderAsync(_ => Task.FromResult<string?>("new"), default);
        listing.Calls[^1].Answer.SetResult(Page("/dest", 0, 2, "a", "new"));
        Assert.Equal(FileCommandStatus.Done, (await created).Status);
        Assert.Equal("create /dest new", mutations.Calls[^1]);
        Assert.Equal("new", navigator.Committed!.FocusName);
    }

    [Fact]
    public async Task A_paste_into_the_folder_of_the_items_or_into_a_pasted_folder_is_refused_before_anything_is_asked_or_sent()
    {
        var (listing, navigator, mutations, commands) = Create();
        Show(listing, navigator, "/src", Page("/src", 0, 2, "a", "dir1"));
        var asked = 0;
        Task<FileConflictPolicy?> Ask(FileActionContext _)
        {
            asked++;
            return Task.FromResult<FileConflictPolicy?>(FileConflictPolicy.Skip);
        }

        var same = await commands.PasteAsync(["/src/a"], move: true, Ask);
        Show(listing, navigator, "/src/dir1", Page("/src/dir1", 0, 0));
        var into = await commands.PasteAsync(["/src/dir1"], move: false, Ask);

        Assert.Equal(FileCommandStatus.SameFolder, same.Status);
        Assert.Equal(FileCommandStatus.IntoItself, into.Status);
        Assert.Equal(0, asked);
        Assert.Empty(mutations.Calls);
        Assert.False(commands.Gate.IsBusy);
    }

    [Fact]
    public async Task Copy_to_and_move_to_send_the_frozen_selection_to_the_chosen_folder_or_nothing_when_cancelled()
    {
        var (listing, navigator, mutations, commands) = Create();
        var view = Show(listing, navigator, "/src", Page("/src", 0, 2, "a", "dir1"));
        Task<FileConflictPolicy?> Keep(FileActionContext _, string __) => Task.FromResult<FileConflictPolicy?>(FileConflictPolicy.Skip);

        var cancelled = await commands.TransferToAsync(view.Items, move: false, _ => Task.FromResult<string?>(null), Keep);
        var same = await commands.TransferToAsync(view.Items, move: true, _ => Task.FromResult<string?>("/src"), Keep);
        var into = await commands.TransferToAsync(view.Items, move: true, _ => Task.FromResult<string?>("/src/dir1/x"), Keep);
        var nothing = await commands.TransferToAsync([], move: true, _ => Task.FromResult<string?>("/dest"), Keep);
        Assert.Equal(FileCommandStatus.Cancelled, cancelled.Status);
        Assert.Equal(FileCommandStatus.SameFolder, same.Status);
        Assert.Equal(FileCommandStatus.IntoItself, into.Status);
        Assert.Equal(FileCommandStatus.NothingSelected, nothing.Status);
        Assert.Empty(mutations.Calls);

        string? shownFolder = null;
        var callsBefore = listing.Calls.Count;
        var moved = commands.TransferToAsync(
            [view.Items[0]],
            move: true,
            context =>
            {
                shownFolder = context.Path; // the chooser starts where the items are
                return Task.FromResult<string?>("/dest");
            },
            (_, destination) =>
            {
                Assert.Equal("/dest", destination); // the conflict check looks at the chosen folder, not the displayed one
                return Task.FromResult<FileConflictPolicy?>(FileConflictPolicy.Overwrite);
            });
        var refresh = await WaitForCallAsync(listing, callsBefore);
        refresh.Answer.SetResult(Page("/src", 0, 1, "dir1"));
        var done = await moved;

        Assert.Equal("/src", shownFolder);
        Assert.Equal(FileCommandStatus.Done, done.Status);
        Assert.Equal(["move /src/a -> /dest"], mutations.Calls);
        Assert.Equal(("/src", 0), (refresh.Path, refresh.Offset)); // the source folder is still displayed: it is reloaded
    }

    [Fact]
    public async Task Rows_of_an_older_view_are_never_used_as_targets()
    {
        var (listing, navigator, mutations, commands) = Create();
        var old = Show(listing, navigator, "/a", Page("/a", 0, 1, "stale"));
        Show(listing, navigator, "/a", Page("/a", 0, 1, "fresh")); // a refresh replaced the rows

        var result = await commands.DeleteAsync(old.Items, _ => Task.FromResult(true));

        Assert.Equal(FileCommandStatus.NothingSelected, result.Status);
        Assert.Empty(mutations.Calls);
    }

    [Fact]
    public async Task Actions_on_the_share_list_are_refused_before_any_prompt()
    {
        var (listing, navigator, mutations, commands) = Create();
        var shares = Show(listing, navigator, null, Shares("photo"));
        var prompted = false;

        var result = await commands.RenameAsync(shares.Items, (_, _) =>
        {
            prompted = true;
            return Task.FromResult<string?>("x");
        }, default);

        Assert.Equal(FileCommandStatus.NotInFolder, result.Status);
        Assert.False(prompted);
        Assert.Empty(mutations.Calls);
    }

    [Fact]
    public async Task A_failed_mutation_releases_the_gate_and_reports_its_frozen_target()
    {
        var listing = new Listing();
        var navigator = new FileBrowserNavigator(listing.Load, PageSize);
        var commands = new FileBrowserCommands(navigator, new FileOperationGate(), new FailingMutations(), new OperationRegistry());
        var shown = Show(listing, navigator, "/a", Page("/a", 0, 1, "x"));

        var result = await commands.DeleteAsync(shown.Items, _ => Task.FromResult(true));

        Assert.Equal(FileCommandStatus.Failed, result.Status);
        Assert.Equal("/a", result.Context!.Path);
        Assert.IsType<IOException>(result.Error);
        Assert.False(commands.Gate.IsBusy);
    }

    [Fact]
    public void A_lease_releases_the_gate_once()
    {
        var gate = new FileOperationGate();
        var lease = gate.TryEnter("upload")!;
        Assert.Equal("upload", gate.Current);
        Assert.Null(gate.TryEnter("delete"));

        lease.Dispose();
        var next = gate.TryEnter("delete");
        lease.Dispose(); // a second dispose must not release the new holder

        Assert.NotNull(next);
        Assert.Equal("delete", gate.Current);
    }

    private sealed class FailingMutations : IFileStationMutations
    {
        public Task CreateFolderAsync(string parentPath, string name, bool forceParent = false, CancellationToken cancellationToken = default) =>
            throw new IOException("create");

        public Task RenameAsync(string path, string newName, CancellationToken cancellationToken = default) => throw new IOException("rename");

        public OperationRequest DeleteOperation(IReadOnlyList<string> paths) => new(
            new OperationTarget(OperationKind.Delete, paths, null, paths.Select(OperationResource.NasWrite)),
            OperationWork.FromDelegate(control =>
            {
                control.MarkSent();
                return Task.FromResult(new OperationResult(OperationState.Failed, OperationReason.NotStarted, new IOException("delete")));
            }));

        public OperationRequest CopyMoveOperation(IReadOnlyList<string> sourcePaths, string destinationFolder, bool move, FileConflictPolicy policy) =>
            throw new IOException("copy");
    }
}
