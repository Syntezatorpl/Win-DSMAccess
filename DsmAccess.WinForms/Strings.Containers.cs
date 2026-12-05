using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>Strings of "Container Manager".</summary>
internal static partial class Strings
{
    public static string CtTitle => "Container Manager";
    public static string CtTabsName => L("CtTabsName");
    public static string CtTabContainers => L("CtTabContainers");
    public static string CtTabProjects => L("CtTabProjects");
    public static string CtTabImages => L("CtTabImages");
    public static string CtTabRegistries => L("CtTabRegistries");
    public static string CtTabNetworks => L("CtTabNetworks");
    public static string CtTabLog => L("CtTabLog");

    // Shared
    public static string CtRefresh => L("CtRefresh");
    public static string CtRefreshName => Plain(CtRefresh);
    public static string CtPause => L("CtPause");
    public static string CtResume => L("CtResume");
    public static string CtPauseName => Plain(CtPause);
    public static string CtResumeName => Plain(CtResume);
    public static string CtAutoOn => L("CtAutoOn");
    public static string CtAutoOff => L("CtAutoOff");
    public static string CtLoading(string what) => L("CtLoading", ("what", what));
    public static string CtLoadFailed(string reason) => L("CtLoadFailed", ("reason", reason));
    public static string CtNothingSelected => L("CtNothingSelected");
    public static string CtStatusLabel => L("CtStatusLabel");
    public static string CtSearchLabel => L("CtSearchLabel");
    public static string CtDelete => L("CtDelete");
    public static string CtDeleteButton => L("CtDeleteButton");
    public static string CtCancel => L("CtCancel");
    public static string CtCancelName => Plain(CtCancel);
    public static string CtSave => L("CtSave");
    public static string CtSaveName => Plain(CtSave);
    public static string CtCreate => L("CtCreate");
    public static string CtCreateName => Plain(CtCreate);
    public static string CtEdit => L("CtEdit");
    public static string CtUse => L("CtUse");
    public static string CtDetails => L("CtDetails");
    public static string CtDetailsName => NameOf(CtDetails);
    public static string CtYes => L("CtYes");
    public static string CtNo => L("CtNo");
    public static string CtEnabled => L("CtEnabled");
    public static string CtDisabled => L("CtDisabled");
    public static string CtNone => L("CtNone");

    // Containers
    public static string CtListLabel => L("CtListLabel");
    public static string CtListName => NameOf(CtListLabel);
    public static string CtSearchName => NameOf(CtSearchLabel);
    public static string CtSearchDescription => L("CtSearchDescription");
    public static string CtColContainer => L("CtColContainer");
    public static string CtColStatus => L("CtColStatus");
    public static string CtColImage => L("CtColImage");
    public static string CtColCpu => L("CtColCpu");
    public static string CtColMemory => L("CtColMemory");
    public static string CtRunning => L("CtRunning");
    public static string CtStopped => L("CtStopped");
    public static string CtStart => L("CtStart");
    public static string CtStartName => Plain(CtStart);
    public static string CtStop => L("CtStop");
    public static string CtStopName => Plain(CtStop);
    public static string CtRestart => L("CtRestart");
    public static string CtRestartName => Plain(CtRestart);
    public static string CtForceStop => L("CtForceStop");
    public static string CtForceStopName => NameOf(CtForceStop);
    public static string CtForceStopDescription => L("CtForceStopDescription");
    public static string CtReset => L("CtReset");
    public static string CtResetName => NameOf(CtReset);
    public static string CtResetDescription => L("CtResetDescription");
    public static string CtDeleteName => NameOf(CtDelete);
    public static string CtDeleteDescription => L("CtDeleteDescription");
    public static string CtTerminal => L("CtTerminal");
    public static string CtTerminalName => NameOf(CtTerminal);
    public static string CtSummary(int total, int running) => L("CtSummary", ("total", total), ("running", running));
    public static string CtNoContainers => L("CtNoContainers");
    public static string CtStartedOk(string name) => L("CtStartedOk", ("name", name));
    public static string CtStoppedOk(string name) => L("CtStoppedOk", ("name", name));
    public static string CtRestartedOk(string name) => L("CtRestartedOk", ("name", name));
    public static string CtForceStoppedOk(string name) => L("CtForceStoppedOk", ("name", name));
    public static string CtDeletedOk(string name) => L("CtDeletedOk", ("name", name));
    public static string CtResetOk(string name) => L("CtResetOk", ("name", name));
    public static string CtDeleteConfirmTitle(string name) => L("CtDeleteConfirmTitle", ("name", name));
    public static string CtDeleteConfirm(string name) => L("CtDeleteConfirm", ("name", name));
    public static string CtForceConfirmTitle(string name) => L("CtForceConfirmTitle", ("name", name));
    public static string CtForceConfirm(string name) => L("CtForceConfirm", ("name", name));
    public static string CtResetConfirmTitle(string name) => L("CtResetConfirmTitle", ("name", name));
    public static string CtResetConfirm(string name) => L("CtResetConfirm", ("name", name));
    public static string CtForceStopButton => L("CtForceStopButton");
    public static string CtResetButton => L("CtResetButton");

    // Container details
    public static string CtDetailsTitle(string name) => L("CtDetailsTitle", ("name", name));
    public static string CtDetailsTabs => L("CtDetailsTabs");
    public static string CtDetInfo => L("CtDetInfo");
    public static string CtDetStats => L("CtDetStats");
    public static string CtDetLog => L("CtDetLog");
    public static string CtDetProcesses => L("CtDetProcesses");
    public static string CtColProperty => L("CtColProperty");
    public static string CtColValue => L("CtColValue");
    public static string CtColTime => L("CtColTime");
    public static string CtColStream => L("CtColStream");
    public static string CtColMessage => L("CtColMessage");
    public static string CtColPid => "PID";
    public static string CtColCommand => L("CtColCommand");
    public static string CtFieldName => L("CtFieldName");
    public static string CtFieldAutoRestart => L("CtFieldAutoRestart");
    public static string CtFieldUptime => L("CtFieldUptime");
    public static string CtFieldStarted => L("CtFieldStarted");
    public static string CtFieldMemoryLimit => L("CtFieldMemoryLimit");
    public static string CtFieldMemoryShare => L("CtFieldMemoryShare");
    public static string CtFieldReceived => L("CtFieldReceived");
    public static string CtFieldSent => L("CtFieldSent");
    public static string CtNotMeasurable => L("CtNotMeasurable");
    public static string CtStatsUnavailable => L("CtStatsUnavailable");
    public static string CtEmptyLog => L("CtEmptyLog");
    public static string CtNoProcesses => L("CtNoProcesses");
    public static string CtSelectedMessageLabel => L("CtSelectedMessageLabel");
    public static string CtSelectedMessageName => NameOf(CtSelectedMessageLabel);
    public static string CtLogLines(int count) => L("CtLogLines", ("count", count));
    public static string CtProcessCount(int count) => L("CtProcessCount", ("count", count));
    public static string CtDetailsRefreshed(string tab) => L("CtDetailsRefreshed", ("tab", tab));

    // Projects
    public static string CtProjectsListLabel => L("CtProjectsListLabel");
    public static string CtProjectsListName => NameOf(CtProjectsListLabel);
    public static string CtColProject => L("CtColProject");
    public static string CtColContainers => L("CtColContainers");
    public static string CtColPath => L("CtColPath");
    public static string CtColUpdated => L("CtColUpdated");
    public static string CtProjectRunning => L("CtProjectRunning");
    public static string CtProjectStopped => L("CtProjectStopped");
    public static string CtProjectBuildFailed => L("CtProjectBuildFailed");
    public static string CtProjectUnknown(string raw) => string.IsNullOrWhiteSpace(raw) ? L("CtProjectUnknown") : raw;
    public static string CtProjectUp => L("CtProjectUp");
    public static string CtProjectUpName => Plain(CtProjectUp);
    public static string CtProjectStop => L("CtProjectStop");
    public static string CtProjectStopName => Plain(CtProjectStop);
    public static string CtProjectRestart => L("CtProjectRestart");
    public static string CtProjectRestartName => Plain(CtProjectRestart);
    public static string CtProjectBuild => L("CtProjectBuild");
    public static string CtProjectBuildName => Plain(CtProjectBuild);
    public static string CtProjectDown => L("CtProjectDown");
    public static string CtProjectDownName => NameOf(CtProjectDown);
    public static string CtProjectDelete => L("CtProjectDelete");
    public static string CtProjectDeleteName => NameOf(CtProjectDelete);
    public static string CtProjectDetailsName => L("CtProjectDetailsName");
    public static string CtProjectsSummary(int total, int running) => L("CtProjectsSummary", ("total", total), ("running", running));
    public static string CtNoProjects => L("CtNoProjects");
    public static string CtProjectActionLabel(ProjectAction action) => action switch
    {
        ProjectAction.Start => L("CtProjectActionLabel.Start"),
        ProjectAction.Stop => L("CtProjectActionLabel.Stop"),
        ProjectAction.Restart => L("CtProjectActionLabel.Restart"),
        ProjectAction.Build => L("CtProjectActionLabel.Build"),
        _ => L("CtProjectActionLabel.Other"),
    };
    public static string CtProjectInProgress(ProjectAction action, string project) => L("CtProjectInProgress", ("action", CtProjectActionLabel(action)), ("project", project));
    public static string CtProjectOk(ProjectAction action, string project) => L("CtProjectOk", ("action", CtProjectActionLabel(action)), ("project", project));
    public static string CtProjectFailedExit(ProjectAction action, string project, int code) =>
        L("CtProjectFailedExit", ("action", CtProjectActionLabel(action)), ("project", project), ("code", code));
    public static string CtProjectFailedNoExit(ProjectAction action, string project) =>
        L("CtProjectFailedNoExit", ("action", CtProjectActionLabel(action)), ("project", project));
    public static string CtProjectReportTitle(ProjectAction action, string project) => $"{CtProjectActionLabel(action)}: {project}";
    public static string CtProjectReportLabel(string project) => L("CtProjectReportLabel", ("project", project));
    public static string CtProjectReportEmpty => L("CtProjectReportEmpty");
    public static string CtProjectCleanTitle(string name) => L("CtProjectCleanTitle", ("name", name));
    public static string CtProjectCleanConfirm(string name) => L("CtProjectCleanConfirm", ("name", name));
    public static string CtProjectDeleteTitle(string name) => L("CtProjectDeleteTitle", ("name", name));
    public static string CtProjectDeleteConfirm(string name) => L("CtProjectDeleteConfirm", ("name", name));
    public static string CtProjectDeleted(string name) => L("CtProjectDeleted", ("name", name));
    public static string CtProjectDetailsTitle(string name) => L("CtProjectDetailsTitle", ("name", name));
    public static string CtFieldStatus => L("CtFieldStatus");
    public static string CtFieldPath => L("CtFieldPath");
    public static string CtFieldContainers => L("CtFieldContainers");
    public static string CtFieldUpdated => L("CtFieldUpdated");
    public static string CtCleanButton => L("CtCleanButton");

    // Images
    public static string CtImagesListLabel => L("CtImagesListLabel");
    public static string CtImagesListName => NameOf(CtImagesListLabel);
    public static string CtColImageName => L("CtColImageName");
    public static string CtColTag => L("CtColTag");
    public static string CtColSize => L("CtColSize");
    public static string CtColCreated => L("CtColCreated");
    public static string CtColUpdate => L("CtColUpdate");
    public static string CtUpdateAvailable => L("CtUpdateAvailable");
    public static string CtUpToDate => L("CtUpToDate");
    public static string CtPull => L("CtPull");
    public static string CtPullName => NameOf(CtPull);
    public static string CtImageUpdate => L("CtImageUpdate");
    public static string CtImageUpdateName => Plain(CtImageUpdate);
    public static string CtImageUpdateDescription => L("CtImageUpdateDescription");
    public static string CtImageDeleteName => L("CtImageDeleteName");
    public static string CtPrune => L("CtPrune");
    public static string CtPruneName => NameOf(CtPrune);
    public static string CtImagesSummary(int count, string size) => L("CtImagesSummary", ("count", count), ("size", size));
    public static string CtNoImages => L("CtNoImages");
    public static string CtPullTitle => L("CtPullTitle");
    public static string CtPullNameLabel => L("CtPullNameLabel");
    public static string CtPullNameName => NameOf(CtPullNameLabel);
    public static string CtPullTagLabel => L("CtPullTagLabel");
    public static string CtPullTagName => NameOf(CtPullTagLabel);
    public static string CtPullRegistryNote(string registry) => L("CtPullRegistryNote", ("registry", registry));
    public static string CtPullButton => L("CtPullButton");
    public static string CtPullButtonName => Plain(CtPullButton);
    public static string CtPullNeedName => L("CtPullNeedName");
    public static string CtPullProgress(string image) => L("CtPullProgress", ("image", image));
    public static string CtPullProgressBytes(string image, string bytes) => L("CtPullProgressBytes", ("image", image), ("bytes", bytes));
    public static string CtPullDone(string image) => L("CtPullDone", ("image", image));
    public static string CtUpgradeProgress(string image) => L("CtUpgradeProgress", ("image", image));
    public static string CtUpgradeDone(string image) => L("CtUpgradeDone", ("image", image));
    public static string CtImageDeleted(string image) => L("CtImageDeleted", ("image", image));
    public static string CtImageDeleteTitle(string image) => L("CtImageDeleteTitle", ("image", image));
    public static string CtImageDeleteConfirm(string image) => L("CtImageDeleteConfirm", ("image", image));
    public static string CtPruneTitle => L("CtPruneTitle");
    public static string CtPruneConfirm => L("CtPruneConfirm");
    public static string CtPruned => L("CtPruned");

    // Registries
    public static string CtRegistriesListLabel => L("CtRegistriesListLabel");
    public static string CtRegistriesListName => NameOf(CtRegistriesListLabel);
    public static string CtColRegistry => L("CtColRegistry");
    public static string CtColUrl => "URL";
    public static string CtColInUse => L("CtColInUse");
    public static string CtColAccount => L("CtColAccount");
    public static string CtInUse => L("CtInUse");
    public static string CtNotInUse => L("CtNotInUse");
    public static string CtRegistryAdd => L("CtRegistryAdd");
    public static string CtRegistryAddName => NameOf(CtRegistryAdd);
    public static string CtRegistryEditName => L("CtRegistryEditName");
    public static string CtRegistryUseName => L("CtRegistryUseName");
    public static string CtRegistryUseDescription => L("CtRegistryUseDescription");
    public static string CtRegistryDeleteName => L("CtRegistryDeleteName");
    public static string CtRegistriesSummary(int count) => L("CtRegistriesSummary", ("count", count));
    public static string CtRegistriesSummaryUsing(int count, string name) => L("CtRegistriesSummaryUsing", ("count", count), ("name", name));
    public static string CtRegistryTitleAdd => L("CtRegistryTitleAdd");
    public static string CtRegistryTitleEdit => L("CtRegistryTitleEdit");
    public static string CtRegistryNameLabel => L("CtRegistryNameLabel");
    public static string CtRegistryNameName => NameOf(CtRegistryNameLabel);
    public static string CtRegistryUrlLabel => L("CtRegistryUrlLabel");
    public static string CtRegistryUrlName => NameOf(CtRegistryUrlLabel);
    public static string CtRegistryUserLabel => L("CtRegistryUserLabel");

    // Not the bare label: the word "registry" is what marks this box as a credential for the UI test diagnostics (UiaSecretPolicy).
    public static string CtRegistryUserName => L("CtRegistryUserName");
    public static string CtRegistryUserHint => L("CtRegistryUserHint");
    public static string CtRegistryPasswordLabel => L("CtRegistryPasswordLabel");
    public static string CtRegistryPasswordName => NameOf(CtRegistryPasswordLabel);
    public static string CtRegistryPasswordHintEdit => L("CtRegistryPasswordHintEdit");
    public static string CtRegistryTrust => L("CtRegistryTrust");
    public static string CtRegistryTrustName => Plain(CtRegistryTrust);
    public static string CtRegistryNeedFields => L("CtRegistryNeedFields");
    public static string CtRegistryNameTaken => L("CtRegistryNameTaken");
    public static string CtRegistryAdded(string name) => L("CtRegistryAdded", ("name", name));
    public static string CtRegistrySaved(string name) => L("CtRegistrySaved", ("name", name));
    public static string CtRegistryRemoved(string name) => L("CtRegistryRemoved", ("name", name));
    public static string CtRegistryNowUsing(string name) => L("CtRegistryNowUsing", ("name", name));
    public static string CtRegistryDeleteTitle(string name) => L("CtRegistryDeleteTitle", ("name", name));
    public static string CtRegistryDeleteConfirm(string name) => L("CtRegistryDeleteConfirm", ("name", name));
    public static string CtRegistryDeleteConfirmActive(string name) => L("CtRegistryDeleteConfirmActive", ("name", name));

    // Networks
    public static string CtNetworksListLabel => L("CtNetworksListLabel");
    public static string CtNetworksListName => NameOf(CtNetworksListLabel);
    public static string CtColNetwork => L("CtColNetwork");
    public static string CtColDriver => L("CtColDriver");
    public static string CtColSubnet => L("CtColSubnet");
    public static string CtColGateway => L("CtColGateway");
    public static string CtColIpv6 => "IPv6";
    public static string CtNetworkCreate => L("CtNetworkCreate");
    public static string CtNetworkCreateName => NameOf(CtNetworkCreate);
    public static string CtNetworkDeleteName => L("CtNetworkDeleteName");
    public static string CtNetworksSummary(int count) => L("CtNetworksSummary", ("count", count));
    public static string CtNetworkCreateTitle => L("CtNetworkCreateTitle");
    public static string CtNetworkNameLabel => L("CtNetworkNameLabel");
    public static string CtNetworkNameName => NameOf(CtNetworkNameLabel);
    public static string CtNetworkAddressingLabel => L("CtNetworkAddressingLabel");
    public static string CtNetworkAddressingName => NameOf(CtNetworkAddressingLabel);
    public static string CtNetworkAuto => L("CtNetworkAuto");
    public static string CtNetworkManual => L("CtNetworkManual");
    public static string CtNetworkSubnetLabel => L("CtNetworkSubnetLabel");
    public static string CtNetworkSubnetName => NameOf(CtNetworkSubnetLabel);
    public static string CtNetworkRangeLabel => L("CtNetworkRangeLabel");
    public static string CtNetworkRangeName => NameOf(CtNetworkRangeLabel);
    public static string CtNetworkGatewayLabel => L("CtNetworkGatewayLabel");
    public static string CtNetworkGatewayName => NameOf(CtNetworkGatewayLabel);
    public static string CtNetworkIpv6 => L("CtNetworkIpv6");
    public static string CtNetworkIpv6Name => Plain(CtNetworkIpv6);
    public static string CtNetworkMasquerade => L("CtNetworkMasquerade");
    public static string CtNetworkMasqueradeName => Plain(CtNetworkMasquerade);
    public static string CtNetworkNeedName => L("CtNetworkNeedName");
    public static string CtNetworkNameTaken => L("CtNetworkNameTaken");
    public static string CtNetworkCreated(string name) => L("CtNetworkCreated", ("name", name));
    public static string CtNetworkRemoved(string name) => L("CtNetworkRemoved", ("name", name));
    public static string CtNetworkRemoveFailed(string name, string? message) => message is null ? L("CtNetworkRemoveFailed.1", ("name", name))
        : L("CtNetworkRemoveFailed.2", ("name", name), ("message", message));
    public static string CtNetworkDeleteTitle(string name) => L("CtNetworkDeleteTitle", ("name", name));
    public static string CtNetworkDeleteConfirm(string name) => L("CtNetworkDeleteConfirm", ("name", name));
    public static string CtNetworkDeleteConfirmInUse(string name, string containers) => L("CtNetworkDeleteConfirmInUse", ("name", name), ("containers", containers));
    public static string CtNetworkExists(string name) => L("CtNetworkExists", ("name", name));
    public static string CtNetworkGatewayUsed => L("CtNetworkGatewayUsed");
    public static string CtNetworkGatewayOutside => L("CtNetworkGatewayOutside");

    // Log
    public static string CtLogLevelLabel => L("CtLogLevelLabel");
    public static string CtLogLevelName => NameOf(CtLogLevelLabel);
    public static string CtLogAll => L("CtLogAll");
    public static string CtLogInfo => L("CtLogInfo");
    public static string CtLogWarning => L("CtLogWarning");
    public static string CtLogError => L("CtLogError");
    public static string CtLogSearchName => L("CtLogSearchName");
    public static string CtLogSearchDescription => L("CtLogSearchDescription");
    public static string CtLogListLabel => L("CtLogListLabel");
    public static string CtLogListName => NameOf(CtLogListLabel);
    public static string CtColLevel => L("CtColLevel");
    public static string CtColUser => L("CtColUser");
    public static string CtColEvent => L("CtColEvent");
    public static string CtLogDetailLabel => L("CtLogDetailLabel");
    public static string CtLogDetailName => NameOf(CtLogDetailLabel);
    public static string CtLogExportCsv => L("CtLogExportCsv");
    public static string CtLogExportCsvName => NameOf(CtLogExportCsv);
    public static string CtLogExportHtml => L("CtLogExportHtml");
    public static string CtLogExportHtmlName => NameOf(CtLogExportHtml);
    public static string CtLogExportNote => L("CtLogExportNote");
    public static string CtLogClear => L("CtLogClear");
    public static string CtLogClearName => NameOf(CtLogClear);
    public static string CtLogSummary(int count) => L("CtLogSummary", ("count", count));
    public static string CtLogSummaryPartial(int shown, int total) => L("CtLogSummaryPartial", ("shown", shown), ("total", total));
    public static string CtLogEmpty => L("CtLogEmpty");
    public static string CtLogClearTitle => L("CtLogClearTitle");
    public static string CtLogClearConfirm => L("CtLogClearConfirm");
    public static string CtLogClearButton => L("CtLogClearButton");
    public static string CtLogCleared => L("CtLogCleared");
    public static string CtLogExported(string file) => L("CtLogExported", ("file", file));
    public static string CtLogExporting => L("CtLogExporting");
    public static string CtLogExportFailed(string reason) => L("CtLogExportFailed", ("reason", reason));
    public static string CtLogLevelText(string raw) => raw.ToLowerInvariant() switch
    {
        "info" or "information" => CtLogInfo,
        "warn" or "warning" => CtLogWarning,
        "err" or "error" => CtLogError,
        _ => raw,
    };

    // Terminal
    public static string CtTerminalTitle(string name) => L("CtTerminalTitle", ("name", name));
    public static string CtTermHistoryLabel => L("CtTermHistoryLabel");
    public static string CtTermHistoryName => NameOf(CtTermHistoryLabel);
    public static string CtTermInputLabel => L("CtTermInputLabel");
    public static string CtTermInputName => NameOf(CtTermInputLabel);
    public static string CtTermInputDescription => L("CtTermInputDescription");
    public static string CtTermStateLabel => L("CtTermStateLabel");
    public static string CtTermStateName => NameOf(CtTermStateLabel);
    public static string CtTermSend => L("CtTermSend");
    public static string CtTermSendName => Plain(CtTermSend);
    public static string CtTermInterrupt => L("CtTermInterrupt");
    public static string CtTermInterruptName => Plain(CtTermInterrupt);
    public static string CtTermClear => L("CtTermClear");
    public static string CtTermClearName => Plain(CtTermClear);
    public static string CtTermCopy => L("CtTermCopy");
    public static string CtTermCopyName => Plain(CtTermCopy);
    public static string CtTermReopen => L("CtTermReopen");
    public static string CtTermReopenName => Plain(CtTermReopen);
    public static string CtTermCopied => L("CtTermCopied");
    public static string CtTermNothingToCopy => L("CtTermNothingToCopy");
    public static string CtTermCleared => L("CtTermCleared");
    public static string CtTermSent(string line) => L("CtTermSent", ("line", line));
    public static string CtTermReceived => L("CtTermReceived");
    public static string CtTermInterruptBlock => "Control-C";
    public static string CtTermPausedNote => L("CtTermPausedNote");
    public static string CtTermPauseDescription => L("CtTermPauseDescription");

    // Truncation markers of the bounded terminal history
    public static string CtTermHistoryTrimmed => L("CtTermHistoryTrimmed");
    public static string CtTermFrameDropped(long bytes) => L("CtTermFrameDropped", ("kilobytes", Math.Ceiling(bytes / 1024.0).ToString(System.Globalization.CultureInfo.CurrentCulture)));
    public static string CtTermStateIdle => L("CtTermStateIdle");
    public static string CtTermStateOpening => L("CtTermStateOpening");
    public static string CtTermStateRunning => L("CtTermStateRunning");
    public static string CtTermStateExited => L("CtTermStateExited");
    public static string CtTermStateClosed => L("CtTermStateClosed");
    public static string CtTermStateEndedRemotely => L("CtTermStateEndedRemotely");
    public static string CtTermStateRunningUnconfirmed => L("CtTermStateRunningUnconfirmed");
    public static string CtTermClosing => L("CtTermClosing");
    public static string CtTermCloseDescription => L("CtTermCloseDescription");

    /// <summary>What happened to the NAS session, appended to the state of an ended session.</summary>
    public static string CtTermCleanup(TerminalCleanup cleanup) => cleanup.Outcome switch
    {
        TerminalCleanupOutcome.Deleted => L("CtTermCleanup.Deleted"),
        TerminalCleanupOutcome.DeleteUnconfirmed => L("CtTermCleanup.DeleteUnconfirmed"),
        TerminalCleanupOutcome.DeleteNotSent => L("CtTermCleanup.DeleteNotSent"),
        TerminalCleanupOutcome.HeldByAnotherClient => L("CtTermCleanup.HeldByAnotherClient"),
        TerminalCleanupOutcome.NotIdentified => L("CtTermCleanup.NotIdentified"),
        _ => string.Empty,
    };

    public static string CtTermCleanupWarning(TerminalCleanup cleanup) => L("CtTermCleanupWarning", ("cleanup", CtTermCleanup(cleanup)));
    /// <summary>
    /// The terminal (a WebSocket) has no certificate dialog of its own and "Otwórz sesję ponownie" sends no request that could
    /// show one, so a certificate that may be approved is accepted where the session asks: the container list, refreshed after the modal terminal
    /// window is closed. Nothing is added for a certificate that cannot be approved (another host or port, or a defect no exception covers).
    /// </summary>
    private static string CtTermCertificateHint(TerminalSnapshot s, bool rejectedInSession) => s.RejectedCertificate switch
    {
        { CanBeApproved: true } when rejectedInSession => " " + L("CtTermCertificateHint.true"),
        { CanBeApproved: true } => " " + L("CtTermCertificateHint.true_2"),
        _ => string.Empty,
    };

    public static string CtTermStateFailed(string reason) => L("CtTermStateFailed", ("reason", reason));
    public static string CtTermEmpty => L("CtTermEmpty");
    /// <param name="certificateRejectedInSession">True when the user rejected the terminal's certificate in this session, so no dialog asks again.</param>
    public static string CtTermError(TerminalSnapshot s, string container, bool certificateRejectedInSession = false) => s.Error switch
    {
        TerminalError.EnterRefused => L("CtTermError.EnterRefused", ("container", container)),
        TerminalError.CreateFailed => L("CtTermError.CreateFailed"),
        TerminalError.AnotherClientHoldsSession => L("CtTermError.AnotherClientHoldsSession"),
        TerminalError.AmbiguousSession => L("CtTermError.AmbiguousSession"),
        TerminalError.SendQueueFull => L("CtTermError.SendQueueFull"),
        TerminalError.ConnectionLost => s.ErrorDetail is { Length: > 0 } reason
            ? L("CtTermError.ConnectionLost", ("reason", reason))
            : L("CtTermError.ConnectionLost_2"),
        TerminalError.AttachRefused => L("CtTermError.AttachRefused"),
        TerminalError.OpenTimeout => L("CtTermError.OpenTimeout"),
        TerminalError.SendFailed => L("CtTermError.SendFailed", ("errorDetail", s.ErrorDetail)),
        TerminalError.AddressRefused => L("CtTermError.AddressRefused", ("errorDetail", s.ErrorDetail)),
        TerminalError.CertificateRejected => L("CtTermError.CertificateRejected", ("errorDetail", s.ErrorDetail), ("problems", CertProblemsSentence(s.CertificateProblems, s.ErrorDetail ?? string.Empty)))
            + CtTermCertificateHint(s, certificateRejectedInSession),
        TerminalError.RouteRefused => L("CtTermError.RouteRefused", ("errorDetail", s.ErrorDetail)),
        _ => s.ErrorDetail ?? string.Empty,
    };
}
