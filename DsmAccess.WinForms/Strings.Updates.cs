using DsmAccess.Core.Updates;

namespace DsmAccess.WinForms;

internal static partial class Strings
{
    // Help menu and program settings
    public static string MenuCheckUpdates => L("MenuCheckUpdates");
    public static string PrefsUpdatesCheck => L("PrefsUpdatesCheck");
    public static string PrefsUpdatesCheckName => Plain(PrefsUpdatesCheck);
    public static string PrefsChannelLabel => L("PrefsChannelLabel");
    public static string PrefsChannelName => NameOf(PrefsChannelLabel);
    public static string PrefsChannelHint => L("PrefsChannelHint");
    public static string PrefsChannelStable => L("PrefsChannelStable");
    public static string PrefsChannelBeta => L("PrefsChannelBeta");

    public static string UpdateChannelName(UpdateChannel channel) =>
        channel == UpdateChannel.Beta ? L("UpdateChannelName.Beta") : L("UpdateChannelName.Stable");

    // The update window
    public static string AppUpdTitle => L("AppUpdTitle");
    public static string AppUpdSummaryLabel => L("AppUpdSummaryLabel");
    public static string AppUpdSummaryName => NameOf(AppUpdSummaryLabel);
    public static string AppUpdChangesLabel => L("AppUpdChangesLabel");
    public static string AppUpdChangesName => NameOf(AppUpdChangesLabel);
    public static string AppUpdStatusLabel => L("AppUpdStatusLabel");
    public static string AppUpdStatusName => NameOf(AppUpdStatusLabel);
    public static string AppUpdProgressName => L("AppUpdProgressName");
    public static string AppUpdInstall => L("AppUpdInstall");
    public static string AppUpdInstallName => Plain(AppUpdInstall);
    public static string AppUpdOpenPage => L("AppUpdOpenPage");
    public static string AppUpdOpenPageName => Plain(AppUpdOpenPage);
    public static string AppUpdNotNow => L("AppUpdNotNow");
    public static string AppUpdNotNowName => Plain(AppUpdNotNow);
    public static string AppUpdClose => L("AppUpdClose");
    public static string AppUpdCloseName => Plain(AppUpdClose);
    public static string AppUpdCancelDownload => L("AppUpdCancelDownload");
    public static string AppUpdCancelDownloadName => Plain(AppUpdCancelDownload);

    public static string AppUpdSummaryAvailable(string version) => L("AppUpdSummaryAvailable", ("version", version));
    public static string AppUpdSummaryBeta => L("AppUpdSummaryBeta");
    public static string AppUpdSummaryPublished(string date) => L("AppUpdSummaryPublished", ("date", date));
    public static string AppUpdSummaryInstalled(string version) => L("AppUpdSummaryInstalled", ("version", version));
    public static string AppUpdSummaryChannel(UpdateChannel channel) => L("AppUpdSummaryChannel", ("channel", UpdateChannelName(channel)));

    public static string AppUpdSummaryHow(PackageKind kind, string folder) => kind == PackageKind.Installer
        ? L("AppUpdSummaryHow.Installer", ("folder", folder))
        : L("AppUpdSummaryHow.Portable", ("folder", folder));

    public static string AppUpdChangesHeading(string version, string? date) => string.IsNullOrWhiteSpace(date)
        ? L("AppUpdChangesHeading.NoDate", ("version", version))
        : L("AppUpdChangesHeading.Dated", ("version", version), ("date", date));

    public static string AppUpdChangesNone => L("AppUpdChangesNone");
    public static string AppUpdChangesPending => L("AppUpdChangesPending");
    public static string AppUpdChangesNoUpdate => L("AppUpdChangesNoUpdate");

    public static string AppUpdChecking => L("AppUpdChecking");
    public static string AppUpdUpToDate(UpdateChannel channel, string version) => L("AppUpdUpToDate", ("channel", UpdateChannelName(channel)), ("version", version));
    public static string AppUpdCheckFailed(string reason) => L("AppUpdCheckFailed", ("reason", reason));
    public static string AppUpdDisabled(string variable) => L("AppUpdDisabled", ("variable", variable));
    public static string AppUpdReady(string version) => L("AppUpdReady", ("version", version));
    public static string AppUpdBlockedNoAsset(string file) => L("AppUpdBlockedNoAsset", ("file", file));
    public static string AppUpdBlockedNoDigest(string file) => L("AppUpdBlockedNoDigest", ("file", file));
    public static string AppUpdBlockedReadOnly(string folder) => L("AppUpdBlockedReadOnly", ("folder", folder));
    public static string AppUpdDownloading(string file, string size) => L("AppUpdDownloading", ("file", file), ("size", size));
    public static string AppUpdExtracting => L("AppUpdExtracting");
    public static string AppUpdDownloadFailed(string reason) => L("AppUpdDownloadFailed", ("reason", reason));
    public static string AppUpdDownloadCancelled => L("AppUpdDownloadCancelled");
    public static string AppUpdClosingToInstall(string version) => L("AppUpdClosingToInstall", ("version", version));
    public static string AppUpdNotInstalledProgramOpen => L("AppUpdNotInstalledProgramOpen");
    public static string AppUpdLaunchFailed => L("AppUpdLaunchFailed");
    public static string AppUpdPageNotOpened(string url) => L("AppUpdPageNotOpened", ("url", url));

    /// <summary>Why a check, a download or the preparation of an update failed: the end of a sentence, starting in lowercase.</summary>
    public static string AppUpdProblem(UpdateException ex) => ex.Problem switch
    {
        UpdateProblem.Network => L("AppUpdProblem.Network"),
        UpdateProblem.Timeout => L("AppUpdProblem.Timeout"),
        UpdateProblem.RateLimited => L("AppUpdProblem.RateLimited"),
        UpdateProblem.HttpStatus => L("AppUpdProblem.HttpStatus", ("status", ex.HttpStatus?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?")),
        UpdateProblem.InvalidResponse => L("AppUpdProblem.InvalidResponse"),
        UpdateProblem.TooLarge => L("AppUpdProblem.TooLarge"),
        UpdateProblem.UnexpectedAddress => L("AppUpdProblem.UnexpectedAddress"),
        UpdateProblem.NoDigest => L("AppUpdProblem.NoDigest"),
        UpdateProblem.SizeMismatch => L("AppUpdProblem.SizeMismatch"),
        UpdateProblem.HashMismatch => L("AppUpdProblem.HashMismatch"),
        UpdateProblem.InvalidPackage => L("AppUpdProblem.InvalidPackage"),
        UpdateProblem.RestoreFailed => L("AppUpdProblem.RestoreFailed"),
        _ => L("AppUpdProblem.LocalFile"),
    };

    // The window of the installation, shown by the copy of the program that installs the update
    public static string AppUpdRunnerTitle => L("AppUpdRunnerTitle");
    public static string AppUpdRunnerProgressName => L("AppUpdRunnerProgressName");
    public static string AppUpdRunnerHide => L("AppUpdRunnerHide");
    public static string AppUpdRunnerHideName => Plain(AppUpdRunnerHide);
    public static string AppUpdRunnerWaiting => L("AppUpdRunnerWaiting");
    public static string AppUpdRunnerInstalling(string version) => L("AppUpdRunnerInstalling", ("version", version));
    public static string AppUpdRunnerStarting => L("AppUpdRunnerStarting");
    public static string AppUpdRunnerStartFailed(string path) => L("AppUpdRunnerStartFailed", ("path", path));
    public static string AppUpdRunnerInvalid => L("AppUpdRunnerInvalid");

    // The result, shown in the sign-in window of the program that the installation started
    public static string AppUpdFinishedSucceeded(string version) => L("AppUpdFinishedSucceeded", ("version", version));
    public static string AppUpdFinishedFailed(string version, string reason, string installed) =>
        L("AppUpdFinishedFailed", ("version", version), ("reason", reason), ("installed", installed));
    public static string AppUpdFinishedLog(string path) => L("AppUpdFinishedLog", ("path", path));

    public static string AppUpdFailure(UpdateFailure failure, int? code, string? file, string? found, string expected) => failure switch
    {
        UpdateFailure.NotClosed => L("AppUpdFail.NotClosed"),
        UpdateFailure.InstallerExit => L("AppUpdFail.InstallerExit", ("code", code?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?")),
        UpdateFailure.InstallerStart => L("AppUpdFail.InstallerStart"),
        UpdateFailure.Version => L("AppUpdFail.Version", ("found", found ?? "?"), ("expected", expected)),
        UpdateFailure.File => L("AppUpdFail.File", ("file", file ?? "?")),
        UpdateFailure.Restore => L("AppUpdFail.Restore", ("file", file ?? "?")),
        UpdateFailure.Changed => L("AppUpdFail.Changed"),
        _ => L("AppUpdFail.Unexpected"),
    };
}
