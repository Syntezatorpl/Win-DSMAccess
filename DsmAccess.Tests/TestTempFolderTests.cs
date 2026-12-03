using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Temporary folders of the non-UI tests are marked, owned and cleaned up. Every scenario works in a private parent
/// folder; only the first test looks at the real temp folder, and only at the folder it created itself.
/// </summary>
public sealed class TestTempFolderTests
{
    [Fact]
    public void A_new_temp_directory_is_empty_and_its_marker_lies_next_to_it_in_the_temp_folder()
    {
        var path = TestPaths.NewTempDirectory();

        Assert.Equal(Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar), Path.GetDirectoryName(path));
        Assert.Matches("^dsmaccess-tests-[0-9a-f]{32}$", Path.GetFileName(path));
        Assert.Empty(Directory.EnumerateFileSystemEntries(path)); // tests assert the exact content of their folder
        Assert.True(File.Exists(path + TestPaths.MarkerSuffix));
        Assert.True(TestPaths.IsOwnedFolder(path, token: null));
    }

    [Fact]
    public void An_owned_folder_is_deleted_with_its_nested_and_read_only_files_and_then_its_marker()
    {
        var parent = TestPaths.NewTempDirectory();
        var folder = TestPaths.CreateOwnedFolder(parent, "token-a");
        Directory.CreateDirectory(Path.Combine(folder, "a", "b"));
        var readOnly = Path.Combine(folder, "a", "b", "out.bin");
        File.WriteAllBytes(readOnly, [1, 2, 3]);
        File.SetAttributes(readOnly, FileAttributes.ReadOnly);

        Assert.True(TestPaths.DeleteOwnedFolder(folder, "token-a"));
        Assert.False(Directory.Exists(folder));
        Assert.False(File.Exists(TestPaths.MarkerOf(folder)));
    }

    [Fact]
    public void A_folder_that_is_not_owned_is_kept()
    {
        var parent = TestPaths.NewTempDirectory();
        var unmarked = Path.Combine(parent, TestPaths.Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unmarked);
        var otherToken = TestPaths.CreateOwnedFolder(parent, "token-b");
        var otherName = Path.Combine(parent, "other-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(otherName);
        File.WriteAllText(otherName + TestPaths.MarkerSuffix, "token-c");

        Assert.False(TestPaths.DeleteOwnedFolder(unmarked, token: null));
        Assert.False(TestPaths.DeleteOwnedFolder(otherToken, "token-x"));
        Assert.False(TestPaths.DeleteOwnedFolder(otherName, "token-c"));
        Assert.True(Directory.Exists(unmarked));
        Assert.True(Directory.Exists(otherToken) && File.Exists(TestPaths.MarkerOf(otherToken)));
        Assert.True(Directory.Exists(otherName) && File.Exists(otherName + TestPaths.MarkerSuffix));
    }

    [Fact]
    public void A_junction_inside_an_owned_folder_is_removed_as_a_link_and_its_target_is_kept()
    {
        var parent = TestPaths.NewTempDirectory();
        var target = Path.Combine(parent, "target");
        Directory.CreateDirectory(target);
        var kept = Path.Combine(target, "keep.txt");
        File.WriteAllText(kept, "outside the owned folder");
        var folder = TestPaths.CreateOwnedFolder(parent, "token-d");
        LinkFixture.Junction(Path.Combine(folder, "link"), target);

        Assert.True(TestPaths.DeleteOwnedFolder(folder, "token-d"));
        Assert.False(Directory.Exists(folder));
        Assert.True(File.Exists(kept));
    }

    [Fact]
    public void A_junction_named_and_marked_like_an_owned_folder_is_not_deleted_and_its_target_is_kept()
    {
        var parent = TestPaths.NewTempDirectory();
        var target = Path.Combine(parent, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "the target of a link");
        var link = Path.Combine(parent, TestPaths.Prefix + Guid.NewGuid().ToString("N"));
        LinkFixture.Junction(link, target);
        File.WriteAllText(TestPaths.MarkerOf(link), "token-e");

        Assert.False(TestPaths.IsOwnedFolder(link, "token-e"));
        Assert.False(TestPaths.DeleteOwnedFolder(link, "token-e"));
        Assert.True(Directory.Exists(link));
        Assert.True(File.Exists(Path.Combine(target, "keep.txt")));
    }

    [Fact]
    public void The_marker_of_a_folder_a_test_deleted_itself_is_removed_only_with_the_matching_token()
    {
        var parent = TestPaths.NewTempDirectory();
        var deletedByTest = TestPaths.CreateOwnedFolder(parent, "token-i");
        Directory.Delete(deletedByTest);
        var stillThere = TestPaths.CreateOwnedFolder(parent, "token-j");
        var otherProcess = TestPaths.CreateOwnedFolder(parent, "token-k");
        Directory.Delete(otherProcess);

        Assert.True(TestPaths.DeleteOrphanedMarker(deletedByTest, "token-i"));
        Assert.False(File.Exists(TestPaths.MarkerOf(deletedByTest)));
        Assert.False(TestPaths.DeleteOrphanedMarker(stillThere, "token-j"));
        Assert.True(File.Exists(TestPaths.MarkerOf(stillThere)));
        Assert.False(TestPaths.DeleteOrphanedMarker(otherProcess, "token-x"));
        Assert.True(File.Exists(TestPaths.MarkerOf(otherProcess)));
    }

    [Fact]
    public void Stale_cleanup_deletes_only_marked_folders_older_than_the_limit_and_their_orphaned_markers()
    {
        var parent = TestPaths.NewTempDirectory();
        var now = DateTime.UtcNow;
        var stale = TestPaths.CreateOwnedFolder(parent, "token-f");
        File.SetLastWriteTimeUtc(TestPaths.MarkerOf(stale), now - TimeSpan.FromHours(25));
        var fresh = TestPaths.CreateOwnedFolder(parent, "token-g");
        var unmarkedOld = Path.Combine(parent, TestPaths.Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(unmarkedOld);
        Directory.SetCreationTimeUtc(unmarkedOld, now - TimeSpan.FromDays(10));
        Directory.SetLastWriteTimeUtc(unmarkedOld, now - TimeSpan.FromDays(10));
        var orphan = Path.Combine(parent, TestPaths.Prefix + Guid.NewGuid().ToString("N") + TestPaths.MarkerSuffix);
        File.WriteAllText(orphan, "token-h");
        File.SetLastWriteTimeUtc(orphan, now - TimeSpan.FromHours(25));

        Assert.Equal(1, TestPaths.DeleteStaleFolders(parent, now, TestPaths.StaleAfter));
        Assert.False(Directory.Exists(stale));
        Assert.False(File.Exists(TestPaths.MarkerOf(stale)));
        Assert.False(File.Exists(orphan));
        Assert.True(Directory.Exists(fresh) && File.Exists(TestPaths.MarkerOf(fresh)));
        Assert.True(Directory.Exists(unmarkedOld));
    }
}
