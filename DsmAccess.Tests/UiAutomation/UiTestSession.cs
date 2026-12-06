using System.Diagnostics;

namespace DsmAccess.Tests.UiAutomation;

/// <summary>
/// The one decision whether a desktop (UI Automation / SendInput) test runs. It is taken at test discovery, so a skipped test is reported
/// as SKIPPED by the test framework and its body, its fixtures and the application are never started. A test that returned early instead would be
/// counted as a pass.
/// </summary>
public static class UiTestGate
{
    public const string SkipVariable = "DSMACCESS_SKIP_UI_TESTS";

    /// <summary>Why the desktop tests are skipped, or null when they may run. "1", "true" and "yes" all skip (a spelling that did not skip would drive the desktop).</summary>
    public static string? SkipReason(Func<string, string?> environment, bool userInteractive)
    {
        var value = environment(SkipVariable)?.Trim();
        if (value is not null && (value == "1" || value.Equals("true", StringComparison.OrdinalIgnoreCase) || value.Equals("yes", StringComparison.OrdinalIgnoreCase)))
        {
            return $"{SkipVariable}={value}: desktop tests are skipped (they send keyboard input to a real desktop and need an isolated session).";
        }

        if (!userInteractive)
        {
            return "No interactive desktop session: the UI Automation tests need one (an isolated, unlocked session).";
        }

        return null;
    }

    /// <summary>The decision for this process.</summary>
    public static string? CurrentSkipReason() => SkipReason(Environment.GetEnvironmentVariable, Environment.UserInteractive);
}

/// <summary>A test that drives the real program on a desktop. Skipped by the framework (not passed) when <see cref="UiTestGate"/> says so.</summary>
public sealed class UiFactAttribute : FactAttribute
{
    public UiFactAttribute()
    {
        if (UiTestGate.CurrentSkipReason() is { } reason)
        {
            Skip = reason;
        }
    }
}

/// <summary>
/// The desktop is one keyboard and one foreground window: UI tests never run beside each other or beside any other test. Only the tests
/// of this collection carry <c>Category=UI</c>.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class UiAutomationCollection
{
    public const string Name = "UiAutomation";
}

/// <summary>
/// A temporary folder that this process created and may delete again: it sits directly in the temp folder, has a recognisable name and holds a marker
/// file with the token of its creator. <see cref="Delete"/> refuses everything else (clean up only owned fixtures).
/// </summary>
public sealed class OwnedFolder
{
    public const string Prefix = "dsmaccess-ui-";
    public const string MarkerName = ".dsmaccess-ui-owned";

    private readonly string _token = Guid.NewGuid().ToString("N");

    private OwnedFolder(string path) => Path = path;

    public string Path { get; }

    public static OwnedFolder Create(string? parent = null)
    {
        var root = System.IO.Path.GetFullPath(parent ?? System.IO.Path.GetTempPath());
        var path = System.IO.Path.Combine(root, Prefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        var folder = new OwnedFolder(path);
        File.WriteAllText(System.IO.Path.Combine(path, MarkerName), folder._token);
        return folder;
    }

    /// <summary>True when the folder is still the one this instance created (marker intact, not a link).</summary>
    public bool IsOwned()
    {
        try
        {
            var info = new DirectoryInfo(Path);
            return info.Exists
                && info.Name.StartsWith(Prefix, StringComparison.Ordinal)
                && !info.Attributes.HasFlag(FileAttributes.ReparsePoint)
                && File.ReadAllText(System.IO.Path.Combine(Path, MarkerName)) == _token;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>Deletes the folder when it is still owned; returns false (and deletes nothing) otherwise or when a file is in use.</summary>
    public bool Delete()
    {
        if (!IsOwned())
        {
            return false;
        }

        try
        {
            Directory.Delete(Path, recursive: true);
            return true;
        }
        catch (IOException)
        {
            return false; // a leftover temp folder is harmless
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Writes the settings file of the program into this folder (the program reads <c>%APPDATA%\DSMAccess\settings.json</c>). The check for a
    /// new version at program start is off: the tests never ask GitHub, and no update window can open over the window a test drives.
    /// </summary>
    public void WriteSettings(string language)
    {
        var directory = System.IO.Path.Combine(Path, "DSMAccess");
        Directory.CreateDirectory(directory);
        File.WriteAllText(
            System.IO.Path.Combine(directory, "settings.json"),
            "{ \"uiLanguage\": \"" + language + "\", \"checkForUpdatesAtStartup\": false }");
    }
}

/// <summary>
/// One test run of the real program: its own mock NAS, its own APPDATA folder, an in-memory secret store, and the process it started. The session owns
/// exactly these and ends exactly these. It never touches another process, another temp folder or Credential Manager.
/// </summary>
public sealed class UiTestSession : IDisposable
{
    public const string SecretStoreVariable = "DSMACCESS_SECRET_STORE";

    private readonly OwnedFolder _appData;
    private bool _disposed;

    private UiTestSession(OwnedFolder appData, MockDsmServer server, Process process)
    {
        _appData = appData;
        Server = server;
        Process = process;
        Uia = new UiaDriver(process.Id);
    }

    public MockDsmServer Server { get; }

    public Process Process { get; }

    public UiaDriver Uia { get; }

    /// <summary>The environment of the started program: only the settings folder and the in-memory secret store differ from the user's own.</summary>
    public static IDictionary<string, string> LaunchEnvironment(string appData) =>
        new Dictionary<string, string> { ["APPDATA"] = appData, [SecretStoreVariable] = "memory" };

    public static UiTestSession Start(MockDsmServer server, string language = "pl")
    {
        var appData = OwnedFolder.Create();
        try
        {
            appData.WriteSettings(language);
            var process = UiaDriver.Launch(WindowsUiWalkthroughTests.LocateExecutable(), LaunchEnvironment(appData.Path));
            return new UiTestSession(appData, server, process);
        }
        catch
        {
            appData.Delete();
            server.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            if (!Process.HasExited)
            {
                Process.Kill(entireProcessTree: true);
                Process.WaitForExit(5000);
            }
        }
        catch (InvalidOperationException)
        {
            // The process ended between the check and the kill.
        }
        finally
        {
            Process.Dispose();
            Server.Dispose();
            _appData.Delete();
        }
    }
}
