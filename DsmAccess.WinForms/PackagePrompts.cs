using DsmAccess.Core.Packages;

namespace DsmAccess.WinForms;

/// <summary>What a <see cref="ConfirmDialog"/> shows: title, message, actions (index 0 first), whether Enter and the first focus are on Cancel, and an optional list.</summary>
internal sealed record ConfirmSpec(
    string Title,
    string Message,
    string[] Actions,
    bool CancelIsDefault,
    string? ListLabel = null,
    string? ListName = null,
    IReadOnlyList<string>? ListItems = null);

/// <summary>
/// The Package Center confirmations that decide how a package is installed (the plan and the signature policy),
/// built from the plan's own values so that what is shown is what is sent and tests can read it. The button that skips the signature check is
/// never the first action, never the default and appears only where a waiver is possible; the waiver itself is a dialog of its own whose
/// Enter and Esc are Cancel.
/// </summary>
internal static class PackagePrompts
{
    /// <summary>The plan confirmation. <paramref name="waiverChoice"/> is the index of "Skip the signature check…", or -1 when the plan has only Synology packages.</summary>
    public static ConfirmSpec ForPlan(PackageInstallPlan plan, string displayName, out int waiverChoice)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var target = plan.Target;
        var (title, message, actions) = target.Action switch
        {
            CatalogOperation.Install => (Strings.PkgConfirmInstallTitle, Strings.PkgConfirmInstall(target.DisplayName, target.Version), new List<string> { Strings.PkgInstallStart, Strings.PkgInstallNoStart }),
            CatalogOperation.Upgrade => (Strings.PkgConfirmUpdateTitle, Strings.PkgConfirmUpdate(displayName, target.Version), new List<string> { Strings.PkgUpdateButton }),
            CatalogOperation.RepairWithNewerVersion => (Strings.PkgConfirmRepairTitle, Strings.PkgConfirmRepairWithUpdate(displayName, target.Version), new List<string> { Strings.PkgRepairButton }),
            _ => (Strings.PkgConfirmRepairTitle, Strings.PkgConfirmRepair(displayName), new List<string> { Strings.PkgRepairButton }),
        };
        if (target.Origin == PackageOrigin.Community)
        {
            message += " " + Strings.PkgCommunityWarning(target.Entry.Maintainer ?? Strings.PkgOriginCommunity);
        }
        else if (plan.Dependencies.Any(d => d.Origin == PackageOrigin.Community))
        {
            message += " " + Strings.PkgCommunityStepsWarning;
        }

        if (plan.HasDependencies)
        {
            message += " " + Strings.PkgDependenciesIntro;
        }

        waiverChoice = -1;
        if (plan.CanWaiveSignatureCheck)
        {
            message += " " + Strings.PkgSignatureNote;
            waiverChoice = actions.Count;
            actions.Add(Strings.PkgWaiveButton);
        }

        message += " " + Strings.PkgPlanNote;
        return new ConfirmSpec(
            title, message, [.. actions], CancelIsDefault: false, Strings.PkgPlanLabel, Strings.PkgPlanName,
            plan.Steps.Select(s => Strings.PkgPlanLine(s, SignatureCheck.Requested)).ToList());
    }

    /// <summary>The separate consent for the community steps of one plan; Enter and Esc are Cancel.</summary>
    public static ConfirmSpec ForCatalogWaiver(PackageSignatureWaiver waiver)
    {
        ArgumentNullException.ThrowIfNull(waiver);
        var plan = waiver.Plan;
        string[] actions = plan.Target.Action == CatalogOperation.Install
            ? [Strings.PkgWaiveInstallStart, Strings.PkgWaiveInstallNoStart]
            : [Strings.PkgWaiveContinue];
        return new ConfirmSpec(
            Strings.PkgWaiveTitle, Strings.PkgWaiveMessage(plan.Steps.Any(s => !waiver.Covers(s))), actions, CancelIsDefault: true,
            Strings.PkgWaiveListLabel, Strings.PkgWaiveListName, waiver.Steps.Select(Strings.PkgWaiveLine).ToList());
    }

    /// <summary>
    /// The approval of a plan from the index chosen in the plan confirmation or in the waiver dialog (index 0 starts the package; for an
    /// update or repair every action starts it). Without a waiver every step is installed with the signature check requested.
    /// </summary>
    public static PackageInstallApproval ApprovalFor(PackageInstallPlan plan, int choice, PackageSignatureWaiver? waiver)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Approve(runsAfterInstall: plan.Target.Action != CatalogOperation.Install || choice == 0, waiver);
    }

    /// <summary>The confirmation before an SPK file is uploaded. <paramref name="waiverChoice"/> is the index of "Skip the signature check…".</summary>
    public static ConfirmSpec ForManual(string file, out int waiverChoice)
    {
        waiverChoice = 1;
        return new ConfirmSpec(Strings.PkgConfirmManualTitle, Strings.PkgConfirmManual(file), [Strings.PkgManualButton, Strings.PkgWaiveButton], CancelIsDefault: false);
    }

    /// <summary>The separate consent for one uploaded file, after DSM read its id and version; Enter and Esc are Cancel.</summary>
    public static ConfirmSpec ForManualWaiver(ManualSignatureWaiver waiver)
    {
        ArgumentNullException.ThrowIfNull(waiver);
        return new ConfirmSpec(
            Strings.PkgWaiveTitle, Strings.PkgWaiveManualMessage, [Strings.PkgWaiveManualInstall], CancelIsDefault: true,
            Strings.PkgWaiveListLabel, Strings.PkgWaiveListName, [Strings.PkgWaiveManualLine(waiver.Plan)]);
    }
}
