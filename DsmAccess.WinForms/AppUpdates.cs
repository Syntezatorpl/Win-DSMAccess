using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using DsmAccess.Core.Updates;
using Microsoft.Win32;

namespace DsmAccess.WinForms;

/// <summary>An update that is downloaded and checked, waiting for the program to close so it can be installed.</summary>
/// <param name="Folder">The update folder in %TEMP% (<see cref="AppUpdates.CreateFolder"/>).</param>
/// <param name="Package">Setup (<see cref="PackageKind.Installer"/>) or the folder of the extracted ZIP package (<see cref="PackageKind.Portable"/>).</param>
/// <param name="Sha256">The SHA-256 of Setup, checked again before it runs; the extracted package has none.</param>
internal sealed record PreparedUpdate(PackageKind Kind, ReleaseVersion Version, string Folder, string Package, string? Sha256);

/// <summary>Why the installation of an update failed, as the installing copy of the program reports it (<see cref="UpdateOutcome"/>).</summary>
internal enum UpdateFailure
{
    Unexpected,
    NotClosed,
    InstallerStart,
    InstallerExit,
    Version,
    File,
    Restore,
    Changed,
}

/// <summary>
/// What the program hands to the copy of itself that installs an update (<see cref="UpdateRunner"/>), as update.json in the update folder.
/// The installing copy is the version that downloaded the update, so the two always agree on this format.
/// </summary>
internal sealed record UpdateManifest(
    string Kind,
    string Version,
    string InstalledVersion,
    string AppDirectory,
    string Executable,
    int ProcessId,
    string Package,
    string? Sha256);

/// <summary>
/// The result of an installation, as result.json in the update folder, read by the program that the installing copy starts with
/// <see cref="AppUpdates.FinishedArgument"/>. That program can be the new version: a later version must keep reading this format.
/// </summary>
internal sealed record UpdateOutcome(bool Succeeded, string Version, string? Failure, int? Code, string? File, string? Found, string? Log);

/// <summary>
/// The update of the program: its version and how it was installed, the check at program start, the offer over the sign-in window or the
/// module list, and the hand-over of a downloaded update to a copy of the program that installs it after this one has closed.
/// </summary>
internal static class AppUpdates
{
    /// <summary>The AppId of installer\DsmAccess.iss: Setup writes the uninstall entry of a per-user installation under this name.</summary>
    public const string InstallerAppId = "{09660121-C748-4180-8DCB-5FB250833B8F}";

    /// <summary>Starts the copy of the program that installs an update: <c>--apply-update &lt;update.json&gt;</c>.</summary>
    public const string ApplyArgument = "--apply-update";

    /// <summary>Starts the program after an installation: <c>--update-finished &lt;update folder&gt;</c>.</summary>
    public const string FinishedArgument = "--update-finished";

    public const string FolderPrefix = "DSMAccess-update-";
    public const string MarkerName = "dsmaccess-update.marker";
    public const string ManifestName = "update.json";
    public const string OutcomeName = "result.json";

    private const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + InstallerAppId + "_is1";

    private static readonly Lazy<HttpClient> Http = new(() => UpdateSource.CreateHttpClient(ReadVersion(typeof(AppUpdates).Assembly).ToString()));
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static Task<UpdateCheckResult?>? _startupCheck;
    private static bool _startupOffered;

    /// <summary>The version of this program (<c>&lt;Version&gt;</c> of Directory.Build.props, without build metadata).</summary>
    public static ReleaseVersion InstalledVersion { get; } = ReadVersion(typeof(AppUpdates).Assembly);

    /// <summary>Where releases are looked for; null when updates are turned off for this run (<see cref="UpdateEndpoint.EnvironmentVariable"/>).</summary>
    public static UpdateEndpoint? Endpoint { get; } = UpdateEndpoint.FromEnvironment();

    /// <summary>The folder of dsm-access.exe, without a trailing separator.</summary>
    public static string AppDirectory => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    public static string ExecutablePath => Path.Combine(AppDirectory, PortablePackage.ExecutableName);

    /// <summary>An update that is downloaded and waits for the program to close; installed by <see cref="LaunchPending"/>.</summary>
    public static PreparedUpdate? Pending { get; private set; }

    public static UpdateSource? CreateSource() => Endpoint is { } endpoint ? new UpdateSource(Http.Value, endpoint) : null;

    /// <summary>
    /// <see cref="PackageKind.Installer"/> when Setup installed the program into this folder for the current user (its uninstall entry names this
    /// folder and unins000.exe is here), otherwise <see cref="PackageKind.Portable"/>.
    /// </summary>
    public static PackageKind DetectKind() => DetectKind(AppDirectory, ReadInstallLocation());

    internal static PackageKind DetectKind(string appDirectory, string? installLocation) =>
        installLocation is { Length: > 0 }
        && string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(installLocation)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(appDirectory)), StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.Combine(appDirectory, "unins000.exe"))
            ? PackageKind.Installer
            : PackageKind.Portable;

    /// <summary>The version in the product version of a file such as dsm-access.exe, or null.</summary>
    public static ReleaseVersion? VersionOfFile(string path)
    {
        try
        {
            return File.Exists(path) ? ReleaseVersion.Parse(FileVersionInfo.GetVersionInfo(path).ProductVersion) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    internal static ReleaseVersion ReadVersion(Assembly assembly) =>
        ReleaseVersion.Parse(assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
        ?? ReleaseVersion.Parse(assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{Math.Max(v.Build, 0)}" : null)
        ?? ReleaseVersion.Parse("0.0.0")!;

    // ------------------------------------------------------------------ The check at program start

    /// <summary>
    /// Starts the check in the background when the user has not turned it off. Its result is offered once in this run, by
    /// <see cref="OfferWhenIdle"/>; a failure or the newest version says nothing.
    /// </summary>
    public static void BeginStartupCheck()
    {
        if (!AppSettings.CheckForUpdatesAtStartup || CreateSource() is not { } source)
        {
            return;
        }

        var installed = InstalledVersion;
        var channel = AppSettings.UpdateChannel;
        _startupCheck = Task.Run(async () =>
        {
            try
            {
                return await UpdateCheck.RunAsync(source, installed, channel, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is UpdateException or OperationCanceledException)
            {
                return null;
            }
        });
    }

    /// <summary>
    /// Offers the update found at program start over <paramref name="host"/>, once in this run: when the check has found one and the host is the
    /// active window, with no other dialog over it, and <paramref name="isIdle"/> says it is not busy (a sign-in in progress). The host is asked
    /// about twice a second until then; nothing moves the focus before the offer opens. <paramref name="install"/> closes the host when the
    /// user chose to install the update.
    /// </summary>
    public static void OfferWhenIdle(Form host, Func<bool> isIdle, Action install)
    {
        if (_startupCheck is null || _startupOffered)
        {
            return;
        }

        var timer = new System.Windows.Forms.Timer { Interval = 500 };
        var stopped = false;
        void Stop()
        {
            if (!stopped)
            {
                stopped = true;
                timer.Stop();
                timer.Dispose();
            }
        }

        timer.Tick += (_, _) =>
        {
            if (host.IsDisposed || _startupOffered)
            {
                Stop();
                return;
            }

            if (_startupCheck is not { IsCompleted: true } check)
            {
                return;
            }

            if (check.Result?.Offer is not { } offer)
            {
                _startupOffered = true; // nothing to offer in this run
                Stop();
                return;
            }

            if (!ReferenceEquals(Form.ActiveForm, host) || host.OwnedForms.Any(f => f.Visible) || !isIdle())
            {
                return;
            }

            _startupOffered = true;
            Stop();
            using var dialog = UpdateForm.ForOffer(offer);
            if (dialog.ShowDialog(host) == DialogResult.OK && dialog.Prepared is { } prepared)
            {
                Pending = prepared;
                install();
            }
        };
        host.FormClosed += (_, _) => Stop();
        timer.Start();
    }

    /// <summary>The check of Help > Check for updates; an update the user chose to install closes the host through <paramref name="install"/>.</summary>
    public static void CheckNow(Form host, Action install)
    {
        _startupOffered = true; // the user has seen the answer; the check at start offers nothing more in this run
        using var dialog = UpdateForm.ForCheck();
        if (dialog.ShowDialog(host) == DialogResult.OK && dialog.Prepared is { } prepared)
        {
            Pending = prepared;
            install();
        }
    }

    /// <summary>The program stays open after all (the user kept the session): the downloaded update is dropped and the user is told.</summary>
    public static void DropPending(IWin32Window owner)
    {
        if (Pending is not { } pending)
        {
            return;
        }

        Pending = null;
        DeleteFolder(pending.Folder);
        MessageBox.Show(owner, Strings.AppUpdNotInstalledProgramOpen, Strings.AppUpdTitle, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    // ------------------------------------------------------------------ Installing after the program has closed

    /// <summary>
    /// After every window has closed and the session has ended: copies the program into the update folder and starts that copy with
    /// <see cref="ApplyArgument"/>. The copy waits for this process to end, installs the update and starts the program again. Nothing of the
    /// program folder is in use while Setup or the file replacement runs.
    /// </summary>
    public static void LaunchPending()
    {
        if (Pending is not { } pending)
        {
            return;
        }

        Pending = null;
        try
        {
            var runner = Path.Combine(pending.Folder, "runner");
            Directory.CreateDirectory(runner);
            foreach (var file in Directory.EnumerateFiles(AppDirectory))
            {
                File.Copy(file, Path.Combine(runner, Path.GetFileName(file)), overwrite: true);
            }

            var manifest = new UpdateManifest(
                pending.Kind == PackageKind.Installer ? "installer" : "portable",
                pending.Version.ToString(),
                InstalledVersion.ToString(),
                AppDirectory,
                ExecutablePath,
                Environment.ProcessId,
                pending.Package,
                pending.Sha256);
            var manifestPath = Path.Combine(pending.Folder, ManifestName);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(manifest, Json));

            var start = new ProcessStartInfo(Path.Combine(runner, PortablePackage.ExecutableName)) { UseShellExecute = false, WorkingDirectory = runner };
            start.ArgumentList.Add(ApplyArgument);
            start.ArgumentList.Add(manifestPath);
            using var process = Process.Start(start) ?? throw new InvalidOperationException("The installing copy did not start.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            DeleteFolder(pending.Folder);
            MessageBox.Show(Strings.AppUpdLaunchFailed, Strings.AppUpdTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    // ------------------------------------------------------------------ After an installation, and cleaning up

    /// <summary>
    /// The notice for the sign-in window when the program was started with <see cref="FinishedArgument"/> after an installation, or null. The
    /// update folder is deleted in the background once the installing copy has ended.
    /// </summary>
    public static string? FinishedNotice(IReadOnlyList<string> args)
    {
        var index = IndexOf(args, FinishedArgument);
        if (index < 0 || index + 1 >= args.Count || !IsOwnFolder(args[index + 1]))
        {
            return null;
        }

        var folder = Path.GetFullPath(args[index + 1]);
        UpdateOutcome? outcome = null;
        try
        {
            outcome = JsonSerializer.Deserialize<UpdateOutcome>(File.ReadAllText(Path.Combine(folder, OutcomeName)));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
        }

        DeleteFolderLater(folder);
        if (outcome is null)
        {
            return null;
        }

        if (outcome.Succeeded)
        {
            return Strings.AppUpdFinishedSucceeded(outcome.Version);
        }

        var failure = Enum.TryParse<UpdateFailure>(outcome.Failure, out var parsed) ? parsed : UpdateFailure.Unexpected;
        var reason = Strings.AppUpdFailure(failure, outcome.Code, outcome.File, outcome.Found, outcome.Version);
        var notice = Strings.AppUpdFinishedFailed(outcome.Version, reason, InstalledVersion.ToString());
        return outcome.Log is { Length: > 0 } log ? notice + Strings.AppUpdFinishedLog(log) : notice;
    }

    /// <summary>
    /// Deletes, in the background, what earlier updates left behind: update folders in %TEMP% older than a day, and backup folders in the
    /// program folder. Only folders with the program's own names and marker are touched.
    /// </summary>
    public static void CleanUpLeftovers() => Task.Run(() =>
    {
        PortablePackage.DeleteBackups(AppDirectory);
        try
        {
            foreach (var folder in Directory.EnumerateDirectories(Path.GetTempPath(), FolderPrefix + "*"))
            {
                var marker = Path.Combine(folder, MarkerName);
                if (IsOwnFolder(folder) && File.GetLastWriteTimeUtc(marker) < DateTime.UtcNow.AddDays(-1))
                {
                    DeleteFolder(folder);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    });

    /// <summary>A new, empty update folder in %TEMP% with the program's marker.</summary>
    public static string CreateFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), FolderPrefix + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, MarkerName), string.Empty);
        return folder;
    }

    /// <summary>True for a folder this program created for an update: in %TEMP%, with its name prefix and its marker.</summary>
    public static bool IsOwnFolder(string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return false;
        }

        try
        {
            var full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder));
            var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
            return string.Equals(Path.GetDirectoryName(full), temp, StringComparison.OrdinalIgnoreCase)
                && Path.GetFileName(full).StartsWith(FolderPrefix, StringComparison.OrdinalIgnoreCase)
                && File.Exists(Path.Combine(full, MarkerName))
                && !new DirectoryInfo(full).Attributes.HasFlag(FileAttributes.ReparsePoint);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Deletes an update folder of this program; links inside it are removed as links, never followed. Failures are ignored.</summary>
    public static void DeleteFolder(string folder)
    {
        if (!IsOwnFolder(folder))
        {
            return;
        }

        try
        {
            DeleteTree(new DirectoryInfo(folder));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    internal static int IndexOf(IReadOnlyList<string> args, string name)
    {
        for (var i = 0; i < args.Count; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>The installing copy runs from the folder for a moment after it started the program; the folder is deleted once it can be.</summary>
    private static void DeleteFolderLater(string folder) => Task.Run(async () =>
    {
        for (var attempt = 0; attempt < 30 && Directory.Exists(folder); attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            DeleteFolder(folder);
        }
    });

    private static void DeleteTree(DirectoryInfo directory)
    {
        foreach (var entry in directory.EnumerateFileSystemInfos())
        {
            if (entry is DirectoryInfo sub && !sub.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                DeleteTree(sub);
            }
            else
            {
                entry.Attributes = FileAttributes.Normal;
                entry.Delete();
            }
        }

        directory.Delete();
    }

    private static string? ReadInstallLocation()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(UninstallKey);
            return key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
