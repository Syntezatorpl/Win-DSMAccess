using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Packages;

/// <summary>
/// What DSM is asked about a package's code signature in the installation step of the compound request (<c>check_codesign</c>).
/// <see cref="Requested"/> is the default for every package, official, community or manual; only a separate consent for
/// one operation (<see cref="PackageSignatureWaiver"/>, <see cref="ManualSignatureWaiver"/>) gives <see cref="Waived"/>.
/// </summary>
public enum SignatureCheck
{
    /// <summary><c>check_codesign=true</c>: DSM is asked to check the code signature. What DSM then accepts is DSM's decision; the program never calls a package authentic.</summary>
    Requested,

    /// <summary><c>check_codesign=false</c>: the user agreed, in a confirmation of its own for this one operation and these exact packages, that DSM skips the check.</summary>
    Waived,
}

/// <summary>
/// The flags of the installation step that are fixed by the measured request shapes, not by a choice. <c>force</c> is sent exactly as
/// measured for each source path (catalog download: true, DSM 7.4-90075 pipeline; uploaded SPK: false) and never depends on the signature
/// policy: what <c>force</c> skips is not measured, so it is neither added nor removed to make an installation pass, and no refused installation
/// is repeated with it.
/// </summary>
internal static class InstallFlags
{
    /// <summary>Catalog installation (<c>path</c> source): measured value.</summary>
    public const bool CatalogForce = true;

    /// <summary>Manual SPK (<c>task_id</c> source): measured value.</summary>
    public const bool ManualForce = false;

    public static bool CheckCodesign(SignatureCheck check) => check != SignatureCheck.Waived;
}

/// <summary>
/// The separate consent that DSM installs the community steps of exactly one <see cref="PackageInstallPlan"/> without its code-signature
/// check. It names each step (id, version, channel, download address, size, MD5) and is created only by <see cref="PackageInstallPlan.WaiveSignatureCheck"/>.
/// A Synology step is never covered. It belongs to one plan and authorizes one run: it is never stored, never carried to another plan, and a
/// second run with it is refused before anything is sent.
/// </summary>
public sealed class PackageSignatureWaiver
{
    private int _used;

    internal PackageSignatureWaiver(PackageInstallPlan plan, IReadOnlyList<PackagePlanNode> steps)
    {
        Plan = plan;
        Steps = steps;
    }

    public PackageInstallPlan Plan { get; }

    /// <summary>The steps installed without the check (all community steps of the plan, in plan order).</summary>
    public IReadOnlyList<PackagePlanNode> Steps { get; }

    public bool Covers(PackagePlanNode node) => Steps.Any(s => ReferenceEquals(s, node));

    /// <summary>True the first time only: one consent, one run.</summary>
    internal bool TryUse() => Interlocked.Exchange(ref _used, 1) == 0;
}

/// <summary>
/// A manual SPK that was uploaded and read by DSM, not yet installed: the local file and what DSM read from it (id, name, version, whether
/// it replaces an installed package). Created by <see cref="PackageService.UploadManualAsync"/>. It is either installed once through a
/// <see cref="ManualInstallApproval"/> or discarded (<see cref="PackageService.DiscardUploadAsync"/>), which removes the uploaded file.
/// </summary>
public sealed class ManualPackagePlan
{
    private int _closed;

    internal ManualPackagePlan(DsmEndpoint endpoint, string filePath, long fileSize, PackageService.Metadata metadata)
    {
        Endpoint = endpoint;
        FilePath = filePath;
        FileSize = fileSize;
        Metadata = metadata;
    }

    /// <summary>The NAS the file was uploaded to; the plan runs there only.</summary>
    public DsmEndpoint Endpoint { get; }

    /// <summary>Full local path of the file that was sent.</summary>
    public string FilePath { get; }

    public string FileName => Path.GetFileName(FilePath);

    /// <summary>Size of the local file when it was sent, in bytes.</summary>
    public long FileSize { get; }

    /// <summary>The package id DSM read from the file.</summary>
    public string PackageId => Metadata.Id;

    public string DisplayName => Metadata.DisplayName;

    /// <summary>The version DSM read from the file (null when DSM gave none: the signature check cannot then be waived).</summary>
    public string? Version => string.IsNullOrWhiteSpace(Metadata.Version) ? null : Metadata.Version.Trim();

    /// <summary>DSM reports the package as installed: the installation step is an upgrade.</summary>
    public bool ReplacesInstalled => Metadata.IsAlreadyInstalled;

    /// <summary>Only a file DSM identified with an id and a version can be installed without the signature check.</summary>
    public bool CanWaiveSignatureCheck => Version is not null;

    internal PackageService.Metadata Metadata { get; }

    internal string TaskId => Metadata.TaskId;

    /// <summary>Set by the service when DSM answered the installation step itself with an error code (not the feasibility check).</summary>
    internal bool RefusedByInstallation { get; set; }

    /// <summary>
    /// The separate consent that DSM installs exactly this file (this id and version) without its code-signature check. Refused with
    /// <see cref="PackageIssue.SignatureWaiverUnidentified"/> when DSM did not report a version: the consent could not name what it covers.
    /// </summary>
    public ManualSignatureWaiver WaiveSignatureCheck() =>
        CanWaiveSignatureCheck ? new ManualSignatureWaiver(this) : throw new PackageCenterException(PackageIssue.SignatureWaiverUnidentified, DisplayName);

    /// <summary>Approval to install this file: with the signature check (no waiver, the default) or without it (a waiver of this plan).</summary>
    public ManualInstallApproval Approve(ManualSignatureWaiver? waiver = null)
    {
        if (waiver is not null && !ReferenceEquals(waiver.Plan, this))
        {
            throw new ArgumentException("The waiver was given for another uploaded file.", nameof(waiver));
        }

        return new ManualInstallApproval(this, waiver is null ? SignatureCheck.Requested : SignatureCheck.Waived);
    }

    /// <summary>True the first time only: an uploaded file is installed or discarded once.</summary>
    internal bool TryClose() => Interlocked.Exchange(ref _closed, 1) == 0;
}

/// <summary>The separate consent that DSM installs one uploaded SPK, exactly as identified in its <see cref="ManualPackagePlan"/>, without the code-signature check.</summary>
public sealed class ManualSignatureWaiver
{
    internal ManualSignatureWaiver(ManualPackagePlan plan) => Plan = plan;

    public ManualPackagePlan Plan { get; }
}

/// <summary>The only argument of <see cref="PackageService.InstallUploadedAsync"/>; created by <see cref="ManualPackagePlan.Approve"/> alone.</summary>
public sealed class ManualInstallApproval
{
    internal ManualInstallApproval(ManualPackagePlan plan, SignatureCheck signature)
    {
        Plan = plan;
        Signature = signature;
    }

    public ManualPackagePlan Plan { get; }

    public SignatureCheck Signature { get; }
}

/// <summary>
/// Reading a failed installation with respect to the signature policy. Which DSM error codes mean "not signed" is not measured, so a
/// refusal is never interpreted as one and nothing is retried; the UI may only say that a missing signature is one possible reason, when the check
/// was requested for a package whose check could have been waived (a community step or an uploaded file).
/// </summary>
public static class SignatureOutcome
{
    public static bool MayBeSignatureRefusal(PackageInstallApproval approval, Exception error)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return error is PackagePlanException { RefusedByInstallation: true, InterruptedState: PackageStepState.NotInstalled } stopped
            && stopped.Interrupted.Origin == PackageOrigin.Community
            && approval.SignatureCheckFor(stopped.Interrupted) == SignatureCheck.Requested;
    }

    public static bool MayBeSignatureRefusal(ManualInstallApproval approval, Exception error)
    {
        ArgumentNullException.ThrowIfNull(approval);
        return approval.Signature == SignatureCheck.Requested && approval.Plan.RefusedByInstallation
            && error is DsmException { Code: not null, OutcomeUnknown: false };
    }
}
