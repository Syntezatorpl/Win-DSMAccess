namespace DsmAccess.Core.Packages;

/// <summary>
/// What an uninstall needs before DSM may be asked to do it: the questions the package asks, all read and
/// validated, or the knowledge that it asks none. A plan exists only from <see cref="PackageService.PrepareUninstallAsync"/>; an
/// unreadable or unsupported wizard never becomes a plan (the preparation throws). A plan turns into the one thing
/// <see cref="PackageService.UninstallAsync(UninstallApproval, CancellationToken)"/> accepts, an <see cref="UninstallApproval"/>, only
/// through <see cref="ApproveWithoutQuestions"/> (when DSM asks nothing) or <see cref="Approve"/> (answers that fit the questions exactly).
/// </summary>
public sealed class UninstallPlan
{
    internal UninstallPlan(string packageId, string dsmApps, PackageUninstallWizard? wizard)
    {
        PackageId = packageId;
        DsmApps = dsmApps;
        Wizard = wizard;
    }

    public string PackageId { get; }

    /// <summary>The package's <c>dsm_apps</c> exactly as DSM listed it; passed back verbatim.</summary>
    public string DsmApps { get; }

    /// <summary>The questions to put to the user; null when the package genuinely asks nothing (the plain confirmation applies).</summary>
    public PackageUninstallWizard? Wizard { get; }

    /// <summary>Approval of an uninstall that has no questions. Refused when the package asks any.</summary>
    public UninstallApproval ApproveWithoutQuestions() =>
        Wizard is null ? new UninstallApproval(PackageId, DsmApps, null) : throw new PackageCenterException(PackageIssue.WizardIncomplete);

    /// <summary>
    /// Approval with the user's answers: exactly one boolean per option of the wizard (no more, no fewer) and exactly one chosen option
    /// in every single-choice group. Anything else is refused with <see cref="PackageIssue.WizardIncomplete"/> or
    /// <see cref="PackageIssue.WizardInconsistent"/> and nothing is guessed or repaired.
    /// </summary>
    public UninstallApproval Approve(IReadOnlyDictionary<string, bool> answers)
    {
        ArgumentNullException.ThrowIfNull(answers);
        if (Wizard is null)
        {
            throw new PackageCenterException(PackageIssue.WizardInconsistent);
        }

        return new UninstallApproval(PackageId, DsmApps, Wizard.OrderedAnswers(answers));
    }
}

/// <summary>The only argument of <see cref="PackageService.UninstallAsync(UninstallApproval, CancellationToken)"/>; created by <see cref="UninstallPlan"/> alone.</summary>
public sealed class UninstallApproval
{
    internal UninstallApproval(string packageId, string dsmApps, IReadOnlyDictionary<string, bool>? extraValues)
    {
        PackageId = packageId;
        DsmApps = dsmApps;
        ExtraValues = extraValues;
    }

    public string PackageId { get; }

    public string DsmApps { get; }

    /// <summary>Option key to boolean for every option of the wizard, in wizard order; null when the package asks nothing (no <c>extra_values</c> is sent).</summary>
    public IReadOnlyDictionary<string, bool>? ExtraValues { get; }
}
