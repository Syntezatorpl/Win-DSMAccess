using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using DsmAccess.Core.Updates;

namespace DsmAccess.WinForms;

/// <summary>
/// The copy of the program that installs an update (<c>dsm-access.exe --apply-update &lt;update.json&gt;</c>). It runs from the update folder in
/// %TEMP%, so no file of the program folder is in use: it waits for the program to end, runs Setup silently or replaces the files of a ZIP
/// copy, writes result.json and starts the program again, which reports the result in its sign-in window.
/// </summary>
internal static class UpdateRunner
{
    /// <summary>Setup of Inno Setup without any window or question, without a restart of Windows, with its log in the update folder.</summary>
    internal static IReadOnlyList<string> SetupArguments(string log) => ["/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/NOCANCEL", "/LOG=" + log];

    public static void Run(IReadOnlyList<string> args)
    {
        var index = AppUpdates.IndexOf(args, AppUpdates.ApplyArgument);
        if (index < 0 || index + 1 >= args.Count || Read(args[index + 1]) is not { } manifest)
        {
            MessageBox.Show(Strings.AppUpdRunnerInvalid, Strings.AppUpdRunnerTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(args[index + 1]))!;
        using var window = new UpdateRunnerForm(manifest, folder);
        Application.Run(window);
    }

    /// <summary>The manifest in an update folder of this program, or null when it is missing, unreadable or names an unexpected file.</summary>
    internal static UpdateManifest? Read(string path)
    {
        try
        {
            var full = Path.GetFullPath(path);
            var folder = Path.GetDirectoryName(full);
            if (!AppUpdates.IsOwnFolder(folder) || !string.Equals(Path.GetFileName(full), AppUpdates.ManifestName, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var manifest = JsonSerializer.Deserialize<UpdateManifest>(File.ReadAllText(full));
            if (manifest is null
                || manifest.Kind is not ("installer" or "portable")
                || ReleaseVersion.Parse(manifest.Version) is null
                || !Path.IsPathFullyQualified(manifest.AppDirectory)
                || !string.Equals(Path.GetFileName(manifest.Executable), PortablePackage.ExecutableName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(Path.GetDirectoryName(manifest.Executable), manifest.AppDirectory, StringComparison.OrdinalIgnoreCase)
                || !Path.GetFullPath(manifest.Package).StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return manifest;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Waits for the program to end, installs the update and returns the result; <paramref name="status"/> receives each stage.</summary>
    internal static async Task<UpdateOutcome> InstallAsync(UpdateManifest manifest, string folder, Action<string> status)
    {
        status(Strings.AppUpdRunnerWaiting);
        if (!await WaitForExitAsync(manifest.ProcessId, manifest.Executable, TimeSpan.FromMinutes(1)))
        {
            return Failed(manifest, UpdateFailure.NotClosed);
        }

        status(Strings.AppUpdRunnerInstalling(manifest.Version));
        try
        {
            return manifest.Kind == "installer"
                ? await Task.Run(() => RunSetup(manifest, folder))
                : await Task.Run(() => ReplaceFiles(manifest));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            return Failed(manifest, UpdateFailure.Unexpected);
        }
    }

    /// <summary>Writes result.json and starts the program with <see cref="AppUpdates.FinishedArgument"/>; false when it could not be started.</summary>
    internal static bool Finish(UpdateManifest manifest, string folder, UpdateOutcome outcome)
    {
        try
        {
            File.WriteAllText(Path.Combine(folder, AppUpdates.OutcomeName), JsonSerializer.Serialize(outcome));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The program still starts; it says nothing about the update then.
        }

        try
        {
            var start = new ProcessStartInfo(manifest.Executable) { UseShellExecute = false, WorkingDirectory = manifest.AppDirectory };
            start.ArgumentList.Add(AppUpdates.FinishedArgument);
            start.ArgumentList.Add(folder);
            using var process = Process.Start(start);
            return process is not null;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    private static async Task<bool> WaitForExitAsync(int processId, string executable, TimeSpan timeout)
    {
        Process process;
        try
        {
            process = Process.GetProcessById(processId);
        }
        catch (ArgumentException)
        {
            return true; // already ended
        }

        using (process)
        {
            try
            {
                if (process.HasExited || !string.Equals(process.MainModule?.FileName, executable, StringComparison.OrdinalIgnoreCase))
                {
                    return true; // ended, and the number now belongs to another program
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
            {
                // Its file cannot be read: wait for it as if it were the program.
            }

            using var limit = new CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token);
                return true;
            }
            catch (OperationCanceledException)
            {
                return process.HasExited;
            }
        }
    }

    private static UpdateOutcome RunSetup(UpdateManifest manifest, string folder)
    {
        if (manifest.Sha256 is not { } expected || !File.Exists(manifest.Package) || UpdateSource.Sha256Of(manifest.Package) != expected)
        {
            return Failed(manifest, UpdateFailure.Changed);
        }

        var log = Path.Combine(folder, "setup.log");
        var start = new ProcessStartInfo(manifest.Package) { UseShellExecute = false, WorkingDirectory = folder };
        foreach (var argument in SetupArguments(log))
        {
            start.ArgumentList.Add(argument);
        }

        int exitCode;
        try
        {
            using var setup = Process.Start(start);
            if (setup is null)
            {
                return Failed(manifest, UpdateFailure.InstallerStart);
            }

            setup.WaitForExit();
            exitCode = setup.ExitCode;
        }
        catch (Win32Exception)
        {
            return Failed(manifest, UpdateFailure.InstallerStart);
        }

        if (exitCode != 0)
        {
            return Failed(manifest, UpdateFailure.InstallerExit, code: exitCode, log: KeepLog(log, manifest.Version));
        }

        // The log of a successful installation goes with the update folder.
        var outcome = Verify(manifest);
        return outcome.Succeeded ? outcome : outcome with { Log = KeepLog(log, manifest.Version) };
    }

    private static UpdateOutcome ReplaceFiles(UpdateManifest manifest)
    {
        var target = ReleaseVersion.Parse(manifest.Version)!;
        if (AppUpdates.VersionOfFile(Path.Combine(manifest.Package, PortablePackage.ExecutableName)) is not { } packaged || !packaged.Equals(target))
        {
            return Failed(manifest, UpdateFailure.Changed);
        }

        var backup = Path.Combine(manifest.AppDirectory, PortablePackage.BackupPrefix + Guid.NewGuid().ToString("N"));
        string? failed = null;
        try
        {
            PortablePackage.Install(manifest.Package, manifest.AppDirectory, backup, out failed);
        }
        catch (UpdateException ex)
        {
            if (ex.Problem == UpdateProblem.RestoreFailed)
            {
                return Failed(manifest, UpdateFailure.Restore, file: failed); // the backup folder keeps what could not be put back
            }

            DeleteBackup(backup);
            return Failed(manifest, UpdateFailure.File, file: failed);
        }

        DeleteBackup(backup);
        return Verify(manifest);
    }

    /// <summary>The installation counts only when dsm-access.exe in the program folder now has the new version.</summary>
    private static UpdateOutcome Verify(UpdateManifest manifest)
    {
        var found = AppUpdates.VersionOfFile(manifest.Executable);
        return found is not null && found.Equals(ReleaseVersion.Parse(manifest.Version))
            ? new UpdateOutcome(true, manifest.Version, null, null, null, null, null)
            : Failed(manifest, UpdateFailure.Version, found: found?.ToString());
    }

    /// <summary>The log of a Setup run that failed is kept in %TEMP% under its own name, since the update folder is deleted.</summary>
    private static string? KeepLog(string log, string version)
    {
        try
        {
            if (!File.Exists(log))
            {
                return null;
            }

            var kept = Path.Combine(Path.GetTempPath(), $"DSMAccess-setup-{version}-{DateTime.Now:yyyyMMdd-HHmmss}.log");
            File.Copy(log, kept, overwrite: true);
            return kept;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void DeleteBackup(string backup)
    {
        try
        {
            if (Directory.Exists(backup))
            {
                Directory.Delete(backup, recursive: true);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Deleted at the next start of the program (PortablePackage.DeleteBackups).
        }
    }

    private static UpdateOutcome Failed(UpdateManifest manifest, UpdateFailure failure, int? code = null, string? file = null, string? found = null, string? log = null) =>
        new(false, manifest.Version, failure.ToString(), code, file, found, log);
}

/// <summary>
/// The window of the installing copy: what it is doing now, a progress bar without a percentage, and "Zamknij podgląd", which only hides the
/// window. The installation goes on, and the program starts again when it is finished.
/// </summary>
internal sealed class UpdateRunnerForm : Form
{
    private readonly TextBox _status;
    private bool _done;

    public UpdateRunnerForm(UpdateManifest manifest, string folder)
    {
        DialogUi.Setup(this, Strings.AppUpdRunnerTitle, new Size(520, 220), modal: false);
        StartPosition = FormStartPosition.CenterScreen;
        ShowInTaskbar = true;

        var statusLabel = DialogUi.Caption(Strings.AppUpdStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.AppUpdStatusName, true, 70);
        var progress = new ProgressBar { Style = ProgressBarStyle.Marquee, Dock = DockStyle.Fill, TabStop = false, AccessibleName = Strings.AppUpdRunnerProgressName };
        var hide = DialogUi.Action(Strings.AppUpdRunnerHide, Strings.AppUpdRunnerHideName);
        hide.Click += (_, _) => Hide();
        DialogUi.Stack(this, _status, statusLabel, _status, progress, DialogUi.ButtonRow(hide));
        AcceptButton = hide;
        CancelButton = hide;
        hide.DialogResult = DialogResult.None;
        ActiveControl = _status;

        FormClosing += (_, e) =>
        {
            if (!_done && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; // closing the window does not stop the installation; it only hides the window
                Hide();
            }
        };

        Shown += async (_, _) =>
        {
            var outcome = await UpdateRunner.InstallAsync(manifest, folder, SetStatus);
            SetStatus(Strings.AppUpdRunnerStarting);
            if (!UpdateRunner.Finish(manifest, folder, outcome))
            {
                var message = Strings.AppUpdRunnerStartFailed(manifest.Executable);
                if (!outcome.Succeeded)
                {
                    var failure = Enum.TryParse<UpdateFailure>(outcome.Failure, out var parsed) ? parsed : UpdateFailure.Unexpected;
                    message = Strings.AppUpdFinishedFailed(outcome.Version, Strings.AppUpdFailure(failure, outcome.Code, outcome.File, outcome.Found, outcome.Version), manifest.InstalledVersion)
                        + "\n\n" + message;
                }

                MessageBox.Show(message, Strings.AppUpdRunnerTitle, MessageBoxButtons.OK, outcome.Succeeded ? MessageBoxIcon.Warning : MessageBoxIcon.Error);
            }

            _done = true;
            Close();
        };
    }

    private void SetStatus(string text)
    {
        if (IsDisposed)
        {
            return;
        }

        DialogUi.ReplaceText(_status, text);
        DialogUi.Announce(_status, text, NoticeKind.Progress);
    }
}
