using System.Text.Json;
using System.Text.RegularExpressions;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Files opened from the NAS in programs of this computer: where their copies live and how they are removed, and how the session saves a
/// changed copy back. A save waits until the program has stopped writing, sends a snapshot, never overwrites a NAS file that is not the version
/// the copy was made from (unless the user says so), and is not repeated after a refusal until the copy changes again. The NAS is a fake; only
/// disposable folders under %TEMP% are written.
/// </summary>
public sealed class OpenedFileTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    // ------------------------------------------------------------ copies on this computer

    [Fact]
    public void Each_copy_has_a_random_folder_of_its_own_and_keeps_a_windows_safe_name_with_its_extension()
    {
        var store = new LocalCopyStore(Path.Combine(TestPaths.NewTempDirectory(), "Opened"));

        var first = store.CreateCopyPath("report.docx");
        var second = store.CreateCopyPath("report.docx");
        var odd = store.CreateCopyPath("a:b?.txt");
        var longName = store.CreateCopyPath(new string('x', 300) + ".docx");

        Assert.NotEqual(Path.GetDirectoryName(first), Path.GetDirectoryName(second));
        Assert.Equal(["report.docx", "report.docx"], new[] { first, second }.Select(Path.GetFileName));
        Assert.All(new[] { first, second, odd, longName }, path =>
        {
            Assert.True(Directory.Exists(Path.GetDirectoryName(path)));
            Assert.False(File.Exists(path)); // only the folder is created
            Assert.Matches("^[0-9a-f]{16}$", Path.GetFileName(Path.GetDirectoryName(path))!);
            Assert.Equal(store.Root, Path.GetDirectoryName(Path.GetDirectoryName(path)));
            Assert.True(store.Owns(path));
            Assert.True(path.Length <= LocalCopyStore.MaxCopyPathLength);
        });
        Assert.DoesNotContain(Path.GetFileName(odd), c => Path.GetInvalidFileNameChars().Contains(c));
        Assert.EndsWith(".txt", odd, StringComparison.Ordinal);
        Assert.EndsWith(".docx", longName, StringComparison.Ordinal); // shortened before the extension, so the right program opens it
        Assert.EndsWith(".save", LocalCopyStore.StagingPath(first), StringComparison.Ordinal);
        Assert.Equal(Path.GetDirectoryName(first) + ".save", LocalCopyStore.StagingPath(first)); // beside the folder, never in it
    }

    [Fact]
    public void A_name_is_shortened_before_its_extension_only_when_it_does_not_fit()
    {
        Assert.Equal("report.docx", LocalCopyStore.FitName("report.docx", 100));
        Assert.Equal(new string('a', 15) + ".docx", LocalCopyStore.FitName(new string('a', 50) + ".docx", 20));
        Assert.Equal(new string('a', 20), LocalCopyStore.FitName(new string('a', 30) + "." + new string('e', 15), 20)); // an extension too long to keep
        Assert.Equal("file.txt", LocalCopyStore.FitName(new string(' ', 40) + ".txt", 20));
        Assert.Equal(new string('a', 50), LocalCopyStore.FitName(new string('a', 50), 10)); // no usable room: unchanged
    }

    [Fact]
    public void Deleting_a_copy_removes_its_folder_and_staging_file_and_never_anything_outside_the_store()
    {
        var temp = TestPaths.NewTempDirectory();
        var store = new LocalCopyStore(Path.Combine(temp, "Opened"));
        var copy = store.CreateCopyPath("notes.txt");
        File.WriteAllText(copy, "notes");
        File.SetAttributes(copy, FileAttributes.ReadOnly); // a copy of a file the account may not change
        File.WriteAllText(LocalCopyStore.StagingPath(copy), "staged");
        var outside = Path.Combine(temp, "outside.txt");
        File.WriteAllText(outside, "keep");
        var notAToken = Path.Combine(store.Root, "not-a-copy", "file.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(notAToken)!);
        File.WriteAllText(notAToken, "keep");

        Assert.True(store.Delete(copy));
        Assert.False(store.Delete(outside));
        Assert.False(store.Delete(notAToken));

        Assert.False(Directory.Exists(Path.GetDirectoryName(copy)));
        Assert.False(File.Exists(LocalCopyStore.StagingPath(copy)));
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(notAToken));
        Assert.True(store.Delete(copy)); // nothing left: still true
    }

    [Fact]
    public void A_snapshot_is_taken_while_the_program_keeps_the_copy_open_for_writing_and_matches_its_fingerprint()
    {
        var store = new LocalCopyStore(Path.Combine(TestPaths.NewTempDirectory(), "Opened"));
        var copy = store.CreateCopyPath("budget.xlsx");
        File.WriteAllText(copy, "cells");
        var staging = LocalCopyStore.StagingPath(copy);

        LocalFileStamp snapshot;
        using (new FileStream(copy, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete))
        {
            snapshot = LocalCopyStore.Snapshot(copy, staging);
        }

        Assert.Equal("cells", File.ReadAllText(staging));
        Assert.True(snapshot.SameContent(LocalCopyStore.Fingerprint(copy)));
        Assert.Equal(LocalCopyStore.Stat(copy), snapshot.Stat);
        Assert.Null(LocalCopyStore.Stat(Path.Combine(Path.GetDirectoryName(copy)!, "missing.txt")));
        Assert.Throws<FileNotFoundException>(() => LocalCopyStore.Fingerprint(Path.Combine(Path.GetDirectoryName(copy)!, "missing.txt")));
    }

    // ------------------------------------------------------------ saving changes back

    [Fact]
    public async Task A_changed_copy_is_saved_over_its_nas_file_once_the_program_has_stopped_writing()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var file = rig.Open("/docs/report.txt", "v1");

        rig.Tracker.Poll();
        Assert.Equal(OpenedFileState.Unchanged, file.State);

        Rig.Edit(file.LocalPath, "v2 and more", minutes: 1);
        rig.Tracker.Poll();
        Assert.Equal(OpenedFileState.Changed, file.State);
        Assert.True(file.HasUnsavedChanges);
        await rig.Tracker.WhenSavesEndedAsync().WaitAsync(Timeout);
        Assert.Empty(rig.Uploads); // the program may still be writing

        await rig.SettleAndSaveAsync();

        var upload = Assert.Single(rig.Uploads);
        Assert.Contains("filename=\"report.txt\"", upload.Body, StringComparison.Ordinal);
        Assert.Contains("v2 and more", upload.Body, StringComparison.Ordinal);
        Assert.Equal("overwrite", Field(upload.Body, "overwrite"));
        Assert.Equal("/docs", Field(upload.Body, "path"));
        Assert.Equal("false", Field(upload.Body, "create_parents")); // a save never creates folders
        Assert.Equal(OpenedFileState.Unchanged, file.State);
        Assert.Equal(OperationState.Succeeded, file.LastSave!.State);
        Assert.Equal(OperationKind.Save, file.LastSave.Target.Kind);
        Assert.Equal(rig.NasVersion, file.NasVersion); // read after the upload, for the next save's check
        Assert.NotNull(file.SavedAt);
        Assert.False(File.Exists(LocalCopyStore.StagingPath(file.LocalPath)));
        Assert.Empty(rig.Tracker.Unsaved());

        // The next change is checked against the version the save wrote, and saved too.
        Rig.Edit(file.LocalPath, "v3", minutes: 2);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();
        Assert.Equal(2, rig.Uploads.Count);
        Assert.Equal(OpenedFileState.Unchanged, file.State);
    }

    [Fact]
    public async Task A_copy_only_touched_or_changed_back_sends_nothing()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var file = rig.Open("/docs/same.txt", "same");

        Rig.Edit(file.LocalPath, "same", minutes: 1);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();

        Assert.Empty(rig.Uploads);
        Assert.Empty(rig.InfoRequests); // the NAS is not even asked
        Assert.Equal(OpenedFileState.Unchanged, file.State);
        Assert.Equal(LocalCopyStore.Stat(file.LocalPath), file.Synced.Stat);
        Assert.Equal(SaveRequestOutcome.NothingToSave, (await rig.Tracker.SaveNowAsync(file, replace: false)).Outcome);
        Assert.Empty(rig.Uploads);
    }

    [Fact]
    public async Task A_nas_file_changed_by_someone_else_is_not_overwritten_until_the_user_chooses_to_replace_it()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var file = rig.Open("/docs/plan.txt", "mine v1");
        rig.NasVersion = rig.NasVersion with { Modified = rig.NasVersion.Modified.AddMinutes(5) }; // someone else saved it

        Rig.Edit(file.LocalPath, "mine v2", minutes: 1);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();

        Assert.Empty(rig.Uploads);
        Assert.Equal(OpenedFileState.Conflict, file.State);
        Assert.IsType<NasFileChangedException>(file.LastSave!.Error);
        Assert.Equal(OperationState.Failed, file.LastSave.State);
        Assert.True(file.HasUnsavedChanges);
        Assert.Contains(file, rig.Tracker.Unsaved());

        // Later changes wait for the user as well: nothing is sent and the NAS is not asked again.
        Rig.Edit(file.LocalPath, "mine v3", minutes: 2);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();
        Assert.Empty(rig.Uploads);
        Assert.Single(rig.InfoRequests);
        Assert.Equal(OpenedFileState.Conflict, file.State);

        // The user's answer: the copy replaces the NAS file whatever version it has.
        var result = await rig.Tracker.SaveNowAsync(file, replace: true).WaitAsync(Timeout);

        Assert.Equal(SaveRequestOutcome.Ran, result.Outcome);
        Assert.Contains("mine v3", Assert.Single(rig.Uploads).Body, StringComparison.Ordinal);
        Assert.Equal(OpenedFileState.Unchanged, file.State);
        Assert.Equal(rig.NasVersion, file.NasVersion);
    }

    [Fact]
    public async Task A_nas_file_deleted_meanwhile_or_of_unknown_version_is_a_conflict_and_nothing_is_sent()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var deleted = rig.Open("/docs/gone.txt", "a");
        var unknown = rig.Open("/docs/unknown.txt", "b", unknownVersion: true);
        rig.Missing = true;

        Rig.Edit(deleted.LocalPath, "a2", minutes: 1);
        Rig.Edit(unknown.LocalPath, "b2", minutes: 1);
        rig.Tracker.Poll();
        rig.Clock.Advance(OpenedFileTracker.SettleTime);
        rig.Tracker.Poll(); // one save at a time: the second copy is tried at a later poll
        await rig.Tracker.WhenSavesEndedAsync().WaitAsync(Timeout);
        rig.Tracker.Poll();
        await rig.Tracker.WhenSavesEndedAsync().WaitAsync(Timeout);

        Assert.Empty(rig.Uploads);
        Assert.Equal([OpenedFileState.Conflict, OpenedFileState.Conflict], new[] { deleted.State, unknown.State });
    }

    [Fact]
    public async Task A_save_the_nas_refuses_is_not_repeated_until_the_copy_changes_again()
    {
        using var rig = new Rig();
        rig.Nas.OnFunc(Rig.Upload, "upload", _ => FakeNas.Json("""{"success":false,"error":{"code":407}}"""));
        rig.AcceptUploads();
        var file = rig.Open("/docs/locked.txt", "v1");

        Rig.Edit(file.LocalPath, "v2", minutes: 1);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();

        Assert.Equal(OpenedFileState.Failed, file.State);
        Assert.Equal(OperationState.Failed, file.LastSave!.State);
        Assert.Single(rig.Uploads);
        Assert.True(file.HasUnsavedChanges);

        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();
        Assert.Single(rig.Uploads);

        Rig.Edit(file.LocalPath, "v3", minutes: 2);
        rig.Tracker.Poll();
        Assert.Equal(OpenedFileState.Changed, file.State);
        await rig.SettleAndSaveAsync();
        Assert.Equal(2, rig.Uploads.Count);
        Assert.Equal(OpenedFileState.Unchanged, file.State);
    }

    [Fact]
    public async Task An_automatic_save_waits_while_another_file_operation_runs()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var file = rig.Open("/docs/wait.txt", "v1");
        var lease = rig.Gate.TryEnter("upload")!;

        Rig.Edit(file.LocalPath, "v2", minutes: 1);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();
        Assert.Empty(rig.Uploads);
        Assert.Equal(OpenedFileState.Changed, file.State);
        Assert.Equal(SaveRequestOutcome.Busy, (await rig.Tracker.SaveNowAsync(file, replace: false)).Outcome);

        lease.Dispose();
        rig.Tracker.Poll();
        await rig.Tracker.WhenSavesEndedAsync().WaitAsync(Timeout);
        Assert.Single(rig.Uploads);
        Assert.Equal(OpenedFileState.Unchanged, file.State);
    }

    [Fact]
    public async Task A_copy_deleted_on_this_computer_is_missing_and_holds_nothing_to_save()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var file = rig.Open("/docs/temp.txt", "v1");

        File.Delete(file.LocalPath);
        rig.Tracker.Poll();
        await rig.SettleAndSaveAsync();

        Assert.Equal(OpenedFileState.Missing, file.State);
        Assert.False(file.HasUnsavedChanges);
        Assert.Empty(rig.Tracker.Unsaved());
        Assert.Empty(rig.Uploads);
    }

    [Fact]
    public void Ending_the_session_deletes_clean_copies_and_keeps_the_ones_the_nas_may_lack()
    {
        using var rig = new Rig();
        rig.AcceptUploads();
        var clean = rig.Open("/docs/a.txt", "a");
        var edited = rig.Open("/docs/b.txt", "b");
        Rig.Edit(edited.LocalPath, "b2", minutes: 1); // saved by the program a moment ago, not seen by a poll yet

        var kept = rig.Tracker.End();

        Assert.Equal([edited], kept);
        Assert.False(Directory.Exists(Path.GetDirectoryName(clean.LocalPath)));
        Assert.Equal("b2", File.ReadAllText(edited.LocalPath));
        Assert.True(rig.Tracker.IsEnded);
        Assert.Empty(rig.Tracker.Files);
        Assert.Empty(rig.Tracker.End());
        rig.Tracker.Poll();
        Assert.Empty(rig.Uploads);
    }

    [Fact]
    public void A_file_opened_again_after_it_changed_on_the_nas_is_found_as_its_newest_copy()
    {
        using var rig = new Rig();
        var older = rig.Open("/docs/x.txt", "old");
        var newer = rig.Open("/docs/x.txt", "new");

        Assert.Same(newer, rig.Tracker.Find("/docs/x.txt"));
        Assert.Null(rig.Tracker.Find("/docs/X.txt")); // NAS paths are compared exactly
        Assert.True(rig.Tracker.Remove(newer, deleteCopy: true));
        Assert.Same(older, rig.Tracker.Find("/docs/x.txt"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(newer.LocalPath)));
        Assert.False(rig.Tracker.Remove(newer, deleteCopy: true));
    }

    // ------------------------------------------------------------ rig

    private static string Field(string body, string name)
    {
        var match = Regex.Match(body, "name=\"" + Regex.Escape(name) + "\"\r\n(?:[^\r\n]+\r\n)*\r\n(?<value>[^\r\n]*)\r\n");
        Assert.True(match.Success, "No field " + name);
        return match.Groups["value"].Value;
    }

    private sealed class Rig : IDisposable
    {
        public const string Upload = "SYNO.FileStation.Upload";
        public const string List = "SYNO.FileStation.List";
        private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
        private static readonly DateTime Base = new(2026, 11, 20, 10, 0, 0, DateTimeKind.Utc);

        private readonly DsmTransport _transport;
        private readonly OperationRegistry _registry = new();

        public Rig()
        {
            Nas.Apis[Upload] = new FakeApi("entry.cgi", 1, 3);
            Nas.Apis[List] = new FakeApi("entry.cgi", 1, 2);
            Nas.OnFunc(List, "getinfo", r => Missing ? FakeNas.Json("""{"success":false,"error":{"code":408}}""") : FakeNas.Json(Info(r)));
            _transport = new DsmTransport(Endpoint, Nas) { RetryDelay = TimeSpan.Zero };
            _transport.AdoptSession("SID", "TOK");
            Store = new LocalCopyStore(Path.Combine(TestPaths.NewTempDirectory(), "Opened"));
            Tracker = new OpenedFileTracker(new FileStationService(_transport), _registry, Gate, Store, Clock);
        }

        public FakeNas Nas { get; } = new();

        public ManualTimeProvider Clock { get; } = new();

        public FileOperationGate Gate { get; } = new();

        public LocalCopyStore Store { get; }

        public OpenedFileTracker Tracker { get; }

        /// <summary>What getinfo reports for every file; an accepted upload moves its time on.</summary>
        public NasFileStamp NasVersion { get; set; } = new(100, new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));

        /// <summary>getinfo answers "no such file".</summary>
        public bool Missing { get; set; }

        public IReadOnlyList<RecordedRequest> Uploads => Nas.For(Upload, "upload").ToList();

        public IReadOnlyList<RecordedRequest> InfoRequests => Nas.For(List, "getinfo").ToList();

        public void AcceptUploads() =>
            Nas.OnFunc(Upload, "upload", _ =>
            {
                NasVersion = NasVersion with { Modified = NasVersion.Modified.AddHours(1) };
                return FakeNas.Json("""{"success":true,"data":{}}""");
            });

        /// <summary>A copy as the Open command leaves it: downloaded, fingerprinted and watched.</summary>
        public OpenedFile Open(string nasPath, string content, bool unknownVersion = false)
        {
            var version = unknownVersion ? null : NasVersion;
            var copy = Store.CreateCopyPath(nasPath[(nasPath.LastIndexOf('/') + 1)..]);
            File.WriteAllText(copy, content);
            File.SetLastWriteTimeUtc(copy, Base);
            return Tracker.Add(nasPath, copy, version, LocalCopyStore.Fingerprint(copy), readOnlyOnNas: false);
        }

        /// <summary>A program saves the copy; the time is set, so two quick saves never share it.</summary>
        public static void Edit(string path, string content, int minutes)
        {
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, Base.AddMinutes(minutes));
        }

        /// <summary>The settle time passes and the next poll saves whatever is due; returns when those saves have ended.</summary>
        public async Task SettleAndSaveAsync()
        {
            Clock.Advance(OpenedFileTracker.SettleTime);
            Tracker.Poll();
            await Tracker.WhenSavesEndedAsync().WaitAsync(Timeout);
        }

        /// <summary>The getinfo answer for the path asked about, with <see cref="NasVersion"/>.</summary>
        private string Info(RecordedRequest request)
        {
            var path = JsonSerializer.Deserialize<string[]>(request.Params.GetValueOrDefault("path", "[\"/x\"]"))?.FirstOrDefault() ?? "/x";
            var file = new
            {
                name = path[(path.LastIndexOf('/') + 1)..],
                path,
                isdir = false,
                additional = new { size = NasVersion.Size, time = new { mtime = NasVersion.Modified.ToUnixTimeSeconds() } },
            };
            return JsonSerializer.Serialize(new { success = true, data = new { files = new[] { file } } });
        }

        public void Dispose()
        {
            Tracker.End();
            _registry.Dispose();
            _transport.Dispose();
        }
    }
}
