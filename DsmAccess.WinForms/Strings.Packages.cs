using DsmAccess.Core.Networking;
using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>Strings of "Centrum pakietów".</summary>
internal static partial class Strings
{
    public static string PkgTitle => L("PkgTitle");
    public static string PkgTabsName => L("PkgTabsName");
    public static string PkgTabInstalled => L("PkgTabInstalled");
    public static string PkgTabCatalog => L("PkgTabCatalog");

    public static string PkgSearchLabel => L("PkgSearchLabel");
    public static string PkgSearchName => NameOf(PkgSearchLabel);
    public static string PkgSearchDescription => L("PkgSearchDescription");
    public static string PkgFilterLabel => L("PkgFilterLabel");
    public static string PkgFilterName => NameOf(PkgFilterLabel);

    public static string PkgFilterAll => L("PkgFilterAll");
    public static string PkgFilterRunning => L("PkgFilterRunning");
    public static string PkgFilterStopped => L("PkgFilterStopped");
    public static string PkgFilterUpdates => L("PkgFilterUpdates");
    public static string PkgFilterRepair => L("PkgFilterRepair");
    public static string PkgFilterNotInstalled => L("PkgFilterNotInstalled");
    public static string PkgFilterInstalled => L("PkgFilterInstalled");
    public static string PkgFilterSynology => "Synology";
    public static string PkgFilterCommunity => L("PkgFilterCommunity");
    public static string PkgFilterBeta => L("PkgFilterBeta");

    public static string PkgInstalledListLabel => L("PkgInstalledListLabel");
    public static string PkgInstalledListName => NameOf(PkgInstalledListLabel);
    public static string PkgCatalogListLabel => L("PkgCatalogListLabel");
    public static string PkgCatalogListName => NameOf(PkgCatalogListLabel);

    public static string PkgColName => L("PkgColName");
    public static string PkgColId => L("PkgColId");
    public static string PkgColVersion => L("PkgColVersion");
    public static string PkgColUpdate => L("PkgColUpdate");
    public static string PkgColStatus => L("PkgColStatus");
    public static string PkgColUninstall => L("PkgColUninstall");
    public static string PkgColPublisher => L("PkgColPublisher");
    public static string PkgColSize => L("PkgColSize");
    public static string PkgColSource => L("PkgColSource");
    public static string PkgColInstalledVersion => L("PkgColInstalledVersion");

    public static string PkgStart => L("PkgStart");
    public static string PkgStartName => Plain(PkgStart);
    public static string PkgStop => L("PkgStop");
    public static string PkgStopName => Plain(PkgStop);
    public static string PkgUpdate => L("PkgUpdate");
    public static string PkgUpdateName => NameOf(PkgUpdate);
    public static string PkgRepair => L("PkgRepair");
    public static string PkgRepairName => NameOf(PkgRepair);
    public static string PkgUninstall => L("PkgUninstall");
    public static string PkgUninstallName => NameOf(PkgUninstall);
    public static string PkgDetails => L("PkgDetails");
    public static string PkgDetailsName => NameOf(PkgDetails);
    public static string PkgInstall => L("PkgInstall");
    public static string PkgInstallName => NameOf(PkgInstall);
    public static string PkgRefresh => L("PkgRefresh");
    public static string PkgRefreshName => Plain(PkgRefresh);
    public static string PkgRefreshDescription => L("PkgRefreshDescription");
    public static string PkgSources => L("PkgSources");
    public static string PkgSourcesName => NameOf(PkgSources);
    public static string PkgManual => L("PkgManual");
    public static string PkgManualName => NameOf(PkgManual);
    public static string PkgStatusLabel => L("PkgStatusLabel");
    public static string PkgStatusName => NameOf(PkgStatusLabel);

    // Status texts
    public static string PkgStateRunning => L("PkgStateRunning");
    public static string PkgStateStopped => L("PkgStateStopped");
    public static string PkgStateUnsupported => L("PkgStateUnsupported");
    public static string PkgStateRepair => L("PkgStateRepair");
    public static string PkgStateOther(string raw) => L("PkgStateOther", ("raw", raw));
    public static string PkgBusyFor(string name) => L("PkgBusyFor", ("name", name));
    public static string PkgAsksQuestions => L("PkgAsksQuestions");
    public static string PkgNotInstalled => L("PkgNotInstalled");
    public static string PkgInstalledUnknownVersion => L("PkgInstalledUnknownVersion");
    public static string PkgUpdateAvailable => L("PkgUpdateAvailable");
    public static string PkgUpToDate => L("PkgUpToDate");
    public static string PkgNeedsDsmWizard => L("PkgNeedsDsmWizard");
    public static string PkgInstallUnavailable => L("PkgInstallUnavailable");
    public static string PkgOriginSynology => "Synology";
    public static string PkgOriginCommunity => L("PkgOriginCommunity");
    public static string PkgOriginBeta(string origin) => L("PkgOriginBeta", ("origin", origin));

    // Summaries and progress
    public static string PkgSummary(int installed, int updates) => updates > 0
        ? L("PkgSummary.1", ("installed", installed), ("updates", updates))
        : L("PkgSummary.2", ("installed", installed));
    public static string PkgSummaryCatalogError(string summary, string error) => L("PkgSummaryCatalogError", ("summary", summary), ("error", error));
    public static string PkgLoading => L("PkgLoading");
    public static string PkgLoadFailed(string reason) => L("PkgLoadFailed", ("reason", reason));
    public static string PkgCatalogNotAvailable => L("PkgCatalogNotAvailable");
    public static string PkgCatalogRefreshed(int count) => L("PkgCatalogRefreshed", ("count", count));

    // Operations
    public static string PkgOpTitle(string name) => L("PkgOpTitle", ("name", name));
    public static string PkgOpStarting(string name) => L("PkgOpStarting", ("name", name));
    public static string PkgOpStopping(string name) => L("PkgOpStopping", ("name", name));
    public static string PkgOpUninstalling(string name) => L("PkgOpUninstalling", ("name", name));
    public static string PkgOpUpdating(string name) => L("PkgOpUpdating", ("name", name));
    public static string PkgOpRepairing(string name) => L("PkgOpRepairing", ("name", name));
    public static string PkgOpInstalling(string name) => L("PkgOpInstalling", ("name", name));
    public static string PkgOpPreparing(string name) => L("PkgOpPreparing", ("name", name));
    public static string PkgOpPlanning(string name) => L("PkgOpPlanning", ("name", name));
    public static string PkgOpStatusCheck(string name, int check) => L("PkgOpStatusCheck", ("name", name), ("check", check));
    public static string PkgOpDownloadingStep(string name, int step, int count, int check) =>
        L("PkgOpDownloadingStep", ("name", name), ("step", step), ("count", count), ("check", check));
    public static string PkgOpUpload(string file, string percent) => L("PkgOpUpload", ("file", file), ("percent", percent));
    public static string PkgOpInstallingOnNas(string file) => L("PkgOpInstallingOnNas", ("file", file));
    public static string PkgStarted(string name) => L("PkgStarted", ("name", name));
    public static string PkgStopped(string name) => L("PkgStopped", ("name", name));
    public static string PkgUninstalled(string name) => L("PkgUninstalled", ("name", name));
    public static string PkgUpdated(string name) => L("PkgUpdated", ("name", name));
    public static string PkgInstalled(string name) => L("PkgInstalled", ("name", name));
    public static string PkgRepaired(string name) => L("PkgRepaired", ("name", name));
    public static string PkgRepairedUpdated(string name) => L("PkgRepairedUpdated", ("name", name));
    public static string PkgOpFailedFor(string name, string reason) => L("PkgOpFailedFor", ("name", name), ("reason", reason));
    public static string PkgOpCancelled => L("PkgOpCancelled");
    public static string PkgBusy => L("PkgBusy");
    public static string PkgCloseBusy => L("PkgCloseBusy");
    public static string PkgNothingSelected => L("PkgNothingSelected");
    public static string PkgNoUpdate(string name) => L("PkgNoUpdate", ("name", name));
    public static string PkgAlreadyInstalled(string name) => L("PkgAlreadyInstalled", ("name", name));
    public static string PkgNoOfficialPackage(string name) => L("PkgNoOfficialPackage", ("name", name));

    // Confirmations
    public static string PkgConfirmUninstallTitle => L("PkgConfirmUninstallTitle");
    public static string PkgConfirmUninstall(string name) => L("PkgConfirmUninstall", ("name", name));
    public static string PkgConfirmUpdateTitle => L("PkgConfirmUpdateTitle");
    public static string PkgConfirmUpdate(string name, string version) => L("PkgConfirmUpdate", ("name", name), ("version", version));
    public static string PkgConfirmRepairTitle => L("PkgConfirmRepairTitle");
    public static string PkgConfirmRepairWithUpdate(string name, string version) => L("PkgConfirmRepairWithUpdate", ("name", name), ("version", version));
    public static string PkgConfirmRepair(string name) => L("PkgConfirmRepair", ("name", name));
    public static string PkgConfirmManualTitle => L("PkgConfirmManualTitle");
    public static string PkgConfirmManual(string file) => L("PkgConfirmManual", ("file", file));
    public static string PkgConfirmInstallTitle => L("PkgConfirmInstallTitle");
    public static string PkgConfirmInstall(string name, string version) => L("PkgConfirmInstall", ("name", name), ("version", version));
    public static string PkgCommunityWarning(string maintainer) => L("PkgCommunityWarning", ("maintainer", maintainer));
    public static string PkgDependenciesIntro => L("PkgDependenciesIntro");

    // Installation plan: one line per step, built from the same values the requests are built from.
    public static string PkgPlanLabel => L("PkgPlanLabel");
    public static string PkgPlanName => NameOf(PkgPlanLabel);
    public static string PkgPlanNote => L("PkgPlanNote");
    public static string PkgCommunityStepsWarning => L("PkgCommunityStepsWarning");
    public static string PkgChannel(bool beta) => beta ? L("PkgChannel.1") : L("PkgChannel.2");
    public static string PkgSourceText(PackageOrigin origin, Uri address) =>
        (origin == PackageOrigin.Synology ? PkgOriginSynology : PkgOriginCommunity) + " (" + address.Host + ")";

    /// <summary>One plan step, ending with the signature policy its installation request carries (<c>check_codesign</c>).</summary>
    public static string PkgPlanLine(PackagePlanNode node) => PkgPlanLine(node, SignatureCheck.Requested);

    public static string PkgPlanLine(PackagePlanNode node, SignatureCheck signature) => PkgPlanStep(node) + "; " + PkgSignaturePart(signature);

    private static string PkgPlanStep(PackagePlanNode node)
    {
        var action = node.Action switch
        {
            CatalogOperation.Install when !node.IsTarget => L("PkgPlanStep.Install"),
            CatalogOperation.Install => L("PkgPlanStep.Install_2"),
            CatalogOperation.Upgrade => L("PkgPlanStep.Upgrade", ("installedVersion", node.InstalledVersion)),
            CatalogOperation.RepairWithNewerVersion => L("PkgPlanStep.RepairWithNewerVersion", ("installedVersion", node.InstalledVersion)),
            _ => L("PkgPlanStep.Other"),
        };
        var source = node.VersionSource switch
        {
            PlanVersionSource.NamedByDsm => L("PkgPlanStep.NamedByDsm"),
            PlanVersionSource.OnlyCatalogEntry => L("PkgPlanStep.OnlyCatalogEntry"),
            _ => string.Empty,
        };
        return L("PkgPlanStep.8", ("displayName", node.DisplayName), ("version", node.Version), ("action", action), ("channel", PkgChannel(node.IsBeta)), ("sourceText", PkgSourceText(node.Origin, node.DownloadUrl)), ("fileSize", Formatters.DecimalBytes(node.FileSize)), ("source", source));
    }

    private static string PlanSteps(IEnumerable<PackagePlanNode> nodes) => string.Join(", ", nodes.Select(n => $"{n.DisplayName} {n.Version}"));

    /// <summary>What a plan that stopped part-way left behind (installed, interrupted and how, not started). A one-step refusal keeps its plain reason.</summary>
    public static string PkgPlanStopped(PackagePlanException ex)
    {
        if (!ex.WasCancelled && ex.Completed.Count == 0 && ex.NotStarted.Count == 0 && ex.InterruptedState == PackageStepState.NotInstalled && ex.InnerException is { } only)
        {
            return PkgError(only);
        }

        var parts = new List<string>
        {
            ex.WasCancelled ? L("PkgPlanStopped.1") : L("PkgPlanStopped.2"),
            ex.Completed.Count > 0
                ? L("PkgPlanStopped.3", ("completed", PlanSteps(ex.Completed)))
                : L("PkgPlanStopped.4"),
            PkgStepStopped(ex.Interrupted, ex.InterruptedState, ex.WasCancelled ? null : ex.InnerException),
        };
        if (ex.NotStarted.Count > 0)
        {
            parts.Add(L("PkgPlanStopped.5", ("notStarted", PlanSteps(ex.NotStarted))));
        }

        if (ex.Completed.Count > 0)
        {
            parts.Add(L("PkgPlanStopped.6"));
        }

        return string.Join(" ", parts);
    }

    private static string PkgStepStopped(PackagePlanNode node, PackageStepState state, Exception? cause)
    {
        var name = $"{node.DisplayName} {node.Version}";
        var reason = cause is null ? string.Empty : " " + L("PkgStepStopped.1", ("cause", PkgError(cause)));
        return state switch
        {
            PackageStepState.NotStarted => L("PkgStepStopped.NotStarted", ("name", name)),
            PackageStepState.NotInstalled => L("PkgStepStopped.NotInstalled", ("name", name)) + reason,
            PackageStepState.OutcomeUnknown => L("PkgStepStopped.OutcomeUnknown", ("name", name)) + reason,
            PackageStepState.TrackingStopped => L("PkgStepStopped.TrackingStopped", ("name", name)) + reason,
            _ => L("PkgStepStopped.Other", ("name", name)),
        };
    }

    // Package authenticity policy. The texts say what DSM is asked to check; they never call a package authentic,
    // and MD5 is named only as a transfer check.
    public static string PkgSignaturePart(SignatureCheck signature) => signature == SignatureCheck.Waived
        ? L("PkgSignaturePart.1")
        : L("PkgSignaturePart.2");

    public static string PkgSignatureNote => L("PkgSignatureNote");

    public static string PkgWaiveButton => L("PkgWaiveButton");
    public static string PkgWaiveTitle => L("PkgWaiveTitle");
    public static string PkgWaiveListLabel => L("PkgWaiveListLabel");
    public static string PkgWaiveListName => NameOf(PkgWaiveListLabel);
    public static string PkgWaiveInstallStart => L("PkgWaiveInstallStart");
    public static string PkgWaiveInstallNoStart => L("PkgWaiveInstallNoStart");
    public static string PkgWaiveContinue => L("PkgWaiveContinue");
    public static string PkgWaiveManualInstall => L("PkgWaiveManualInstall");

    private static string PkgSkippedControl => L("PkgSkippedControl");

    private static string PkgWaiveClosing => L("PkgWaiveClosing");

    public static string PkgWaiveMessage(bool officialStepsRemain) => L("PkgWaiveMessage.1")
        + PkgSkippedControl + " "
        + L("PkgWaiveMessage.2")
        + (officialStepsRemain ? L("PkgWaiveMessage.3") : string.Empty)
        + PkgWaiveClosing;

    /// <summary>One package of the waiver, identified completely: name, version, id, channel, full download address, size, MD5 and the skipped control.</summary>
    public static string PkgWaiveLine(PackagePlanNode node) => L("PkgWaiveLine", ("displayName", node.DisplayName), ("version", node.Version), ("packageId", node.PackageId), ("channel", PkgChannel(node.IsBeta)), ("sourceText", PkgSourceText(node.Origin, node.DownloadUrl)), ("downloadUrl", node.DownloadUrl.AbsoluteUri), ("fileSize", Formatters.DecimalBytes(node.FileSize)), ("checksum", node.Checksum));

    public static string PkgWaiveManualMessage => L("PkgWaiveManualMessage.1")
        + PkgSkippedControl + " "
        + L("PkgWaiveManualMessage.2")
        + PkgWaiveClosing;

    public static string PkgWaiveManualLine(ManualPackagePlan plan) => plan.ReplacesInstalled
        ? L("PkgWaiveManualLine.1", ("displayName", plan.DisplayName), ("version", plan.Version), ("packageId", plan.PackageId), ("filePath", plan.FilePath), ("fileSize", Formatters.DecimalBytes(plan.FileSize)))
        : L("PkgWaiveManualLine.2", ("displayName", plan.DisplayName), ("version", plan.Version), ("packageId", plan.PackageId), ("filePath", plan.FilePath), ("fileSize", Formatters.DecimalBytes(plan.FileSize)));

    public static string PkgManualUploaded(ManualPackagePlan plan) => plan.Version is { } version
        ? L("PkgManualUploaded.1", ("fileName", plan.FileName), ("displayName", plan.DisplayName), ("version", version))
        : L("PkgManualUploaded.2", ("fileName", plan.FileName), ("displayName", plan.DisplayName));

    public static string PkgManualDiscarded(string file, bool removed) => removed
        ? L("PkgManualDiscarded.1", ("file", file))
        : L("PkgManualDiscarded.2", ("file", file));

    public static string PkgSignatureSkippedNote(IEnumerable<string> packages) => L("PkgSignatureSkippedNote", ("packages", string.Join(", ", packages)));

    /// <summary>
    /// Added to a refusal when the check was requested for a package whose check could have been waived. Which DSM codes mean "unsigned" is not
    /// measured, so the text says it is only one possible reason and that nothing was repeated.
    /// </summary>
    public static string PkgSignatureRefusalHint => L("PkgSignatureRefusalHint");

    // Update of several packages
    public static string PkgUpdateAllNote => L("PkgUpdateAllNote");
    public static string PkgUpdateAllListLabel => L("PkgUpdateAllListLabel");
    public static string PkgUpdateAllListName => NameOf(PkgUpdateAllListLabel);
    public static string PkgUpdateAllLine(string name, string? installed, PackageUpdate update) => L("PkgUpdateAllLine", ("name", name), ("installed", installed), ("version", update.Version), ("channel", PkgChannel(update.IsBeta)), ("sourceText", PkgSourceText(update.Origin, update.DownloadUrl)), ("fileSize", Formatters.DecimalBytes(update.FileSize)));

    /// <summary>The outcome of every package of an update of several packages; nothing is called updated that DSM did not confirm.</summary>
    public static string PkgBatchSummary(PackageBatchResult result)
    {
        static string Names(IEnumerable<PackageBatchItemResult> items) => string.Join(", ", items.Select(i => $"{i.Update.DisplayName} {i.Update.Version}"));
        var parts = new List<string> { PkgUpdateAllDone(result.UpdatedCount) };
        var failed = result.Items.Where(i => i.State == PackageBatchState.Failed).ToList();
        if (failed.Count > 0)
        {
            var details = string.Join("; ", failed.Select(f => $"{f.Update.DisplayName} {f.Update.Version}: {(f.Error is null ? string.Empty : PkgError(f.Error))}"));
            parts.Add(L("PkgBatchSummary.1", ("details", details)));
        }

        var review = result.Items.Where(i => i.State == PackageBatchState.NeedsReview).ToList();
        if (review.Count > 0)
        {
            parts.Add(L("PkgBatchSummary.2", ("review", Names(review))));
        }

        var cancelled = result.Items.Where(i => i.State == PackageBatchState.Cancelled).ToList();
        if (cancelled.Count > 0)
        {
            parts.Add(L("PkgBatchSummary.3", ("cancelled", Names(cancelled))));
        }

        var notStarted = result.Items.Where(i => i.State == PackageBatchState.NotStarted).ToList();
        if (notStarted.Count > 0)
        {
            parts.Add(L("PkgBatchSummary.4", ("notStarted", Names(notStarted))));
        }

        return string.Join(" ", parts);
    }

    public static string PkgInstallStart => L("PkgInstallStart");
    public static string PkgInstallNoStart => L("PkgInstallNoStart");
    public static string PkgMessageLabel => L("PkgMessageLabel");
    public static string PkgMessageName => NameOf(PkgMessageLabel);
    public static string PkgCancel => L("PkgCancel");
    public static string PkgCancelName => Plain(PkgCancel);
    public static string PkgUpdateButton => L("PkgUpdateButton");
    public static string PkgRepairButton => L("PkgRepairButton");
    public static string PkgUninstallButton => L("PkgUninstallButton");
    public static string PkgManualButton => L("PkgManualButton");

    public static string PkgSpkFilter => L("PkgSpkFilter");
    public static string PkgSpkTitle => L("PkgSpkTitle");
    public static string PkgSpkInvalid => L("PkgSpkInvalid");

    // Issues
    private static string PkgInstalledVersionUnknown => L("PkgInstalledVersionUnknown");
    private static string PkgNoVersionReported => L("PkgNoVersionReported");

    public static string PkgIssue(PackageCenterException ex) => ex.Issue switch
    {
        PackageIssue.ExtraOperationsRequired => L("PkgIssue.ExtraOperationsRequired"),
        PackageIssue.DependencyMissing => L("PkgIssue.DependencyMissing", ("subject", ex.Subject)),
        PackageIssue.DependencyRequiresDsm => L("PkgIssue.DependencyRequiresDsm", ("subject", ex.Subject)),
        PackageIssue.EulaRequired => L("PkgIssue.EulaRequired", ("subject", ex.Subject)),
        PackageIssue.DownloadFailed => L("PkgIssue.DownloadFailed"),
        PackageIssue.InstallTimeout => L("PkgIssue.InstallTimeout"),
        PackageIssue.InvalidSpk => L("PkgIssue.InvalidSpk"),
        PackageIssue.RequiresDsmWizard => L("PkgIssue.RequiresDsmWizard", ("subject", ex.Subject)),
        PackageIssue.WizardUnreadable => L("PkgIssue.WizardUnreadable"),
        PackageIssue.WizardCustomRender => L("PkgIssue.WizardCustomRender"),
        PackageIssue.WizardUnsupported => ex.Subject is null
            ? L("PkgIssue.WizardUnsupported")
            : L("PkgIssue.WizardUnsupported_2", ("subject", ex.Subject)),
        PackageIssue.WizardInconsistent => ex.Subject is null
            ? L("PkgIssue.WizardInconsistent")
            : L("PkgIssue.WizardInconsistent_2", ("subject", ex.Subject)),
        PackageIssue.WizardIncomplete => ex.Subject is null
            ? L("PkgIssue.WizardIncomplete")
            : L("PkgIssue.WizardIncomplete_2", ("subject", ex.Subject)),
        PackageIssue.InvalidSource => L("PkgIssue.InvalidSource"),

        // Installation plans bound to exact identities.
        PackageIssue.QueueUnreadable => ex.Subject is null
            ? L("PkgIssue.QueueUnreadable")
            : L("PkgIssue.QueueUnreadable_2", ("subject", ex.Subject)),
        PackageIssue.QueueUnsupportedOperation => L("PkgIssue.QueueUnsupportedOperation", ("found", ex.Found), ("subject", ex.Subject)),
        PackageIssue.QueueMismatch => ex.Found is not null
            ? L("PkgIssue.QueueMismatch", ("subject", ex.Subject), ("found", ex.Found), ("planned", ex.Planned))
            : L("PkgIssue.QueueMismatch_2", ("subject", ex.Subject), ("channel", PkgChannel(ex.PlannedBeta == true))),
        PackageIssue.DependencyCycle => L("PkgIssue.DependencyCycle", ("subject", ex.Subject)),
        PackageIssue.DependencyAmbiguous => L("PkgIssue.DependencyAmbiguous", ("subject", ex.Subject)),
        PackageIssue.DependencyVersionMissing => ex.Planned is not null
            ? ex.PlannedBeta is { } beta
                ? L("PkgIssue.DependencyVersionMissing", ("planned", ex.Planned), ("channel", PkgChannel(beta)), ("subject", ex.Subject))
                : L("PkgIssue.DependencyVersionMissing_2", ("planned", ex.Planned), ("subject", ex.Subject))
            : L("PkgIssue.DependencyVersionMissing_3", ("subject", ex.Subject), ("channel", PkgChannel(ex.PlannedBeta == true))),
        PackageIssue.DependencyInstalled => L("PkgIssue.DependencyInstalled", ("subject", ex.Subject), ("installedVersion", ex.Found ?? PkgInstalledVersionUnknown), ("planned", ex.Planned)),
        PackageIssue.Downgrade => L("PkgIssue.Downgrade", ("planned", ex.Planned), ("subject", ex.Subject), ("found", ex.Found)),
        PackageIssue.TargetStateChanged => ex.Found is null
            ? L("PkgIssue.TargetStateChanged", ("subject", ex.Subject))
            : L("PkgIssue.TargetStateChanged_2", ("subject", ex.Subject), ("found", ex.Found)),
        PackageIssue.SourceChanged => L("PkgIssue.SourceChanged", ("subject", ex.Subject), ("planned", ex.Planned)),
        PackageIssue.CatalogIncomplete => L("PkgIssue.CatalogIncomplete"),
        PackageIssue.DownloadMismatch => L("PkgIssue.DownloadMismatch", ("subject", ex.Subject), ("planned", ex.Planned), ("reportedVersion", ex.Found ?? PkgNoVersionReported)),
        PackageIssue.PackageBusy => L("PkgIssue.PackageBusy", ("subject", ex.Subject)),
        PackageIssue.DependenciesNeedReview => L("PkgIssue.DependenciesNeedReview", ("subject", ex.Subject)),

        // Explicit package authenticity policy.
        PackageIssue.SignatureWaiverUnidentified => L("PkgIssue.SignatureWaiverUnidentified", ("subject", ex.Subject)),
        _ => L("PkgIssue.Other"),
    };

    /// <summary>
    /// The failure of a manual SPK upload. After the NAS may have received the file (an answer lost or refused once data
    /// was sent) the text says so: the file may be on the NAS, nothing was repeated or installed, and the user should check DSM. Every other
    /// failure is described as by <see cref="PkgError"/>.
    /// </summary>
    public static string PkgUploadError(Exception ex) => ex is DsmException { OutcomeUnknown: true } dsm
        ? L("PkgUploadError.1")
            + PkgUploadUnconfirmedReason(dsm) + " "
            + L("PkgUploadError.2")
        : PkgError(ex);

    private static string PkgUploadUnconfirmedReason(DsmException ex) => ex switch
    {
        { Kind: DsmErrorKind.RedirectRefused, Detail: { Length: > 0 } target } =>
            L("PkgUploadUnconfirmedReason.target", ("target", target)),
        { Kind: DsmErrorKind.RedirectRefused } =>
            L("PkgUploadUnconfirmedReason.RedirectRefused"),
        { Kind: DsmErrorKind.Cancelled } => L("PkgUploadUnconfirmedReason.Cancelled"),
        { IsTimeout: true } => L("PkgUploadUnconfirmedReason.true"),
        { Kind: DsmErrorKind.Network } => L("PkgUploadUnconfirmedReason.Network"),
        _ => L("PkgUploadUnconfirmedReason.Other"),
    };

    public static string PkgError(Exception ex) => ex switch
    {
        PackageCenterException pkg => PkgIssue(pkg),
        PackagePlanException plan => PkgPlanStopped(plan),
        DsmException { Kind: DsmErrorKind.InvalidResponse } => L("PkgError"),
        _ => FileStationForm.ErrorText(ex),
    };

    // Details
    public static string PkgDetailsTitle(string name) => L("PkgDetailsTitle", ("name", name));
    public static string PkgDetailsLabel => L("PkgDetailsLabel");
    public static string PkgFieldName => L("PkgFieldName");
    public static string PkgFieldId => L("PkgFieldId");
    public static string PkgFieldInstalledVersion => L("PkgFieldInstalledVersion");
    public static string PkgFieldStatus => L("PkgFieldStatus");
    public static string PkgFieldPublisher => L("PkgFieldPublisher");
    public static string PkgFieldVolume => L("PkgFieldVolume");
    public static string PkgFieldUpdatedOn => L("PkgFieldUpdatedOn");
    public static string PkgFieldBeta => L("PkgFieldBeta");
    public static string PkgFieldInstallType => L("PkgFieldInstallType");
    public static string PkgFieldSummary => L("PkgFieldSummary");
    public static string PkgFieldWeb => L("PkgFieldWeb");
    public static string PkgFieldStartStop => L("PkgFieldStartStop");
    public static string PkgFieldDirectUninstall => L("PkgFieldDirectUninstall");
    public static string PkgFieldUninstallAsks => L("PkgFieldUninstallAsks");
    public static string PkgUninstallAsksText => L("PkgUninstallAsksText");
    public static string PkgFieldCatalogVersion => L("PkgFieldCatalogVersion");
    public static string PkgFieldSource => L("PkgFieldSource");
    public static string PkgFieldCategories => L("PkgFieldCategories");
    public static string PkgFieldSize => L("PkgFieldSize");
    public static string PkgFieldChangelog => L("PkgFieldChangelog");
    public static string PkgUnsupportedExplanation => L("PkgUnsupportedExplanation");
    public static string PkgYes => L("PkgYes");
    public static string PkgNo => L("PkgNo");
    public static string PkgNotInCatalog => L("PkgNotInCatalog");

    // Uninstall wizard
    public static string PkgWizardTitle(string name) => L("PkgWizardTitle", ("name", name));
    public static string PkgWizardIntro => L("PkgWizardIntro");
    public static string PkgWizardNoDefaultNote => L("PkgWizardNoDefaultNote");
    public static string PkgWizardAmbiguousDefaultNote => L("PkgWizardAmbiguousDefaultNote");
    public static string PkgWizardStatusLabel => L("PkgWizardStatusLabel");
    public static string PkgWizardStatusName => NameOf(PkgWizardStatusLabel);
    public static string PkgWizardStatusReady => L("PkgWizardStatusReady");
    public static string PkgWizardStatusPending(int open) => L("PkgWizardStatusPending", ("open", open));
    public static string PkgWizardStatusMissing(string questions) => L("PkgWizardStatusMissing", ("questions", questions));
    public static string PkgWizardConfirmTitle(string name) => L("PkgWizardConfirmTitle", ("name", name));
    public static string PkgWizardConfirmMessage(string name) => L("PkgWizardConfirmMessage", ("name", name));
    public static string PkgWizardConfirmListLabel => L("PkgWizardConfirmListLabel");
    public static string PkgWizardConfirmListName => NameOf(PkgWizardConfirmListLabel);
    public static string PkgWizardSummaryChoice(string question, string? label) =>
        label is null ? L("PkgWizardSummaryChoice.1", ("question", question)) : L("PkgWizardSummaryChoice.2", ("question", question), ("label", label));
    public static string PkgWizardSummaryCheck(string? question, string label, bool on) =>
        (question is null ? label : question + " – " + label) + (on ? L("PkgWizardSummaryCheck.1") : L("PkgWizardSummaryCheck.2"));
    public static string PkgWizardStepName(int index, int count, string? title) => title is null
        ? L("PkgWizardStepName.1", ("index", index), ("count", count))
        : L("PkgWizardStepName.2", ("index", index), ("count", count), ("title", title));
    public static string PkgWizardExplanationLabel => L("PkgWizardExplanationLabel");
    public static string PkgWizardChoice => L("PkgWizardChoice");
    public static string PkgWizardChoiceGroupName(string prompt) => L("PkgWizardChoiceGroupName", ("prompt", prompt));
    public static string PkgWizardUninstall => L("PkgWizardUninstall");
    public static string PkgWizardUninstallName => Plain(PkgWizardUninstall);
    public static string PkgWizardUndescribedOption(string key) => L("PkgWizardUndescribedOption", ("key", key));
    public static string PkgWizardLoading => L("PkgWizardLoading");

    // Sources
    public static string PkgSourcesTitle => L("PkgSourcesTitle");
    public static string PkgSourcesListLabel => L("PkgSourcesListLabel");
    public static string PkgSourcesListName => NameOf(PkgSourcesListLabel);
    public static string PkgSourcesColName => L("PkgSourcesColName");
    public static string PkgSourcesColAddress => L("PkgSourcesColAddress");
    public static string PkgSourceAdd => L("PkgSourceAdd");
    public static string PkgSourceAddName => NameOf(PkgSourceAdd);
    public static string PkgSourceEdit => L("PkgSourceEdit");
    public static string PkgSourceEditName => NameOf(PkgSourceEdit);
    public static string PkgSourceRemove => L("PkgSourceRemove");
    public static string PkgSourceRemoveName => NameOf(PkgSourceRemove);
    public static string PkgSourceAddTitle => L("PkgSourceAddTitle");
    public static string PkgSourceEditTitle => L("PkgSourceEditTitle");
    public static string PkgSourceNameLabel => L("PkgSourceNameLabel");
    public static string PkgSourceNameName => NameOf(PkgSourceNameLabel);
    public static string PkgSourceAddressLabel => L("PkgSourceAddressLabel");
    public static string PkgSourceAddressName => NameOf(PkgSourceAddressLabel);
    public static string PkgSourceNoteLabel => L("PkgSourceNoteLabel");
    public static string PkgSourceNoteName => NameOf(PkgSourceNoteLabel);
    public static string PkgSourceNote => L("PkgSourceNote");
    public static string PkgSourceSave => L("PkgSourceSave");
    public static string PkgSourceSaveName => Plain(PkgSourceSave);
    public static string PkgSourceRemoveConfirmTitle => L("PkgSourceRemoveConfirmTitle");
    public static string PkgSourceRemoveConfirm(string name) => L("PkgSourceRemoveConfirm", ("name", name));
    public static string PkgSourcesCount(int count) => L("PkgSourcesCount", ("count", count));
    public static string PkgSourcesEmpty => L("PkgSourcesEmpty");
    public static string PkgSourceAdded(string name) => L("PkgSourceAdded", ("name", name));
    public static string PkgSourceUpdated(string name) => L("PkgSourceUpdated", ("name", name));
    public static string PkgSourceRemoved(string name) => L("PkgSourceRemoved", ("name", name));
    public static string PkgSourceFailed(string reason) => L("PkgSourceFailed", ("reason", reason));
    public static string PkgSourcesLoading => L("PkgSourcesLoading");
}
