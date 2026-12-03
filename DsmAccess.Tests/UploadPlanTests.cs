using DsmAccess.Core.FileStation;

namespace DsmAccess.Tests;

public sealed class UploadPlanTests
{
    [Fact]
    public void BuildsRecursivePlanWithEmptyFolders()
    {
        var root = Path.Combine(Path.GetTempPath(), "plan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "dir", "sub"));
        Directory.CreateDirectory(Path.Combine(root, "dir", "empty"));
        File.WriteAllText(Path.Combine(root, "dir", "a.txt"), "abc");
        File.WriteAllText(Path.Combine(root, "dir", "sub", "b.txt"), "12");
        try
        {
            var plan = UploadPlan.Build([Path.Combine(root, "dir")], "/share/");

            Assert.Equal(5, plan.TotalBytes);
            Assert.Contains(plan.Files, f => f.Name == "a.txt" && f.RemoteFolder == "/share/dir");
            Assert.Contains(plan.Files, f => f.Name == "b.txt" && f.RemoteFolder == "/share/dir/sub");
            Assert.Contains(plan.EmptyFolders, f => f.Name == "empty" && f.RemoteParent == "/share/dir");
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
