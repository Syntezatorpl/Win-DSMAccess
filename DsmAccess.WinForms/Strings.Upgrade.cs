using System.Globalization;
using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Texts of the DSM update: the validated pre-check, the plan, the start and the tracking states. A NAS that answers again is never
/// called a successful update; only <see cref="DsmUpgradeState.Verified"/> says the update is confirmed.
/// </summary>
internal static partial class Strings
{
    public static string UpgTitle => L("UpgTitle");

    // ---------------------------------------------------------------- buttons

    public static string UpgStop => L("UpgStop");
    public static string UpgStopName => Plain(UpgStop);
    public static string UpgStopDescription => L("UpgStopDescription");

    public static string UpgCheckResult => L("UpgCheckResult");
    public static string UpgCheckResultName => Plain(UpgCheckResult);
    public static string UpgCheckResultDescription => L("UpgCheckResultDescription");

    public static string UpgRecheck => L("UpgRecheck");
    public static string UpgRecheckName => Plain(UpgRecheck);
    public static string UpgRecheckDescription => L("UpgRecheckDescription");

    public static string UpgPauseDescription => L("UpgPauseDescription");

    // ---------------------------------------------------------------- pre-check and plan

    public static string UpgPreCheckClean => L("UpgPreCheckClean");

    public static string UpgPreCheckPackages(IReadOnlyList<string> packages) => L("UpgPreCheckPackages", ("packages", string.Join(", ", packages)));

    public static string UpgPreCheckProblem(PreCheckProblem problem, string? field)
    {
        var name = field ?? string.Empty;
        return problem switch
        {
            PreCheckProblem.NotAnObject => L("UpgPreCheckProblem.NotAnObject"),
            PreCheckProblem.DuplicateField => L("UpgPreCheckProblem.DuplicateField", ("name", name)),
            PreCheckProblem.UnknownField => L("UpgPreCheckProblem.UnknownField", ("name", name)),
            PreCheckProblem.NoKnownList => L("UpgPreCheckProblem.NoKnownList"),
            PreCheckProblem.ListNotArray => L("UpgPreCheckProblem.ListNotArray", ("name", name)),
            PreCheckProblem.EntryUnreadable => L("UpgPreCheckProblem.EntryUnreadable", ("name", name)),
            PreCheckProblem.EntryUnknownField => L("UpgPreCheckProblem.EntryUnknownField", ("name", name)),
            _ => L("UpgPreCheckProblem.Other"),
        };
    }

    public static string UpgPreCheckRefused(UpgradePreCheck? preCheck) => L("UpgPreCheckRefused", ("preCheckProblem", UpgPreCheckProblem(preCheck?.Problem ?? PreCheckProblem.None, preCheck?.ProblemField)));

    public static string UpgSource(UpgradeSource source) => source.Kind == UpgradeSourceKind.File
        ? L("UpgSource.1", ("fileName", source.FileName), ("fileSize", Formatters.DecimalBytes(source.FileSize)))
        : L("UpgSource.2", ("offeredVersion", Formatters.OrDash(source.OfferedVersion)));

    public static string UpgNas(NasUpgradeIdentity nas) => L("UpgNas", ("model", nas.Model), ("serial", nas.Serial));

    public static string UpgExpectation(string? expected) => expected is null
        ? L("UpgExpectation.1")
        : L("UpgExpectation.2", ("expected", expected));

    public static string UpgPlanSummary(DsmUpgradePlan plan) => L("UpgPlanSummary", ("source", UpgSource(plan.Source)), ("nas", Capital(UpgNas(plan.Before))), ("version", plan.Before.Version), ("expectation", UpgExpectation(plan.ExpectedVersion)));

    public static string UpgConsequences(DsmUpgradePlan plan)
    {
        var packages = plan.PreCheck.AffectedPackages.Count == 0 ? UpgPreCheckClean : UpgPreCheckPackages(plan.PreCheck.AffectedPackages);
        // One consequence per line: the text is read with the arrow keys in a read-only box.
        return L("UpgConsequences", ("nas", Capital(UpgNas(plan.Before))), ("version", plan.Before.Version), ("source", UpgSource(plan.Source)), ("packages", packages), ("expectation", UpgExpectation(plan.ExpectedVersion)));
    }

    private static string UpgAlreadyAttempted => L("UpgAlreadyAttempted");

    public static string UpgIssue(DsmUpgradeException ex) => ex.Issue switch
    {
        DsmUpgradeIssue.PreCheckNotUnderstood => UpgPreCheckRefused(ex.PreCheck),
        DsmUpgradeIssue.IdentityUnreadable => L("UpgIssue.IdentityUnreadable"),
        DsmUpgradeIssue.AlreadyInstalled => L("UpgIssue.AlreadyInstalled"),
        DsmUpgradeIssue.NasChanged => L("UpgIssue.NasChanged", ("found", Describe(ex.Found)), ("expected", Describe(ex.Expected))),
        DsmUpgradeIssue.PreCheckChanged => L("UpgIssue.PreCheckChanged"),
        DsmUpgradeIssue.PreflightUnreadable => L("UpgIssue.PreflightUnreadable", ("reason", Because(ReasonOf(ex.InnerException)))),
        DsmUpgradeIssue.StartAlreadyAttempted => UpgAlreadyAttempted,
        DsmUpgradeIssue.WrongNas => L("UpgIssue.WrongNas"),
        DsmUpgradeIssue.DownloadFailed => L("UpgIssue.DownloadFailed"),
        DsmUpgradeIssue.DownloadStalled => L("UpgIssue.DownloadStalled"),
        DsmUpgradeIssue.DownloadDeadline => L("UpgIssue.DownloadDeadline"),
        _ => L("UpgIssue.Other"),
    };

    // ---------------------------------------------------------------- start

    public static string UpgStartRefusal(DsmUpgradeStartRefusal refusal) => refusal switch
    {
        DsmUpgradeStartRefusal.Busy => L("UpgStartRefusal.Busy"),
        DsmUpgradeStartRefusal.AlreadyAttempted => UpgAlreadyAttempted,
        DsmUpgradeStartRefusal.WrongNas => L("UpgStartRefusal.WrongNas"),
        DsmUpgradeStartRefusal.SessionEnding => L("UpgStartRefusal.SessionEnding"),
        _ => L("UpgStartRefusal.Other"),
    };

    public static string UpgPreviousUncertainQuestion(DsmUpgradeSnapshot previous) => L("UpgPreviousUncertainQuestion", ("previous", UpgState(previous)));

    public static string UpgStartRequested => L("UpgStartRequested");

    // ---------------------------------------------------------------- states

    /// <summary>The single text of a tracking state, for the status box, the information box, announcements and messages.</summary>
    public static string UpgState(DsmUpgradeSnapshot s)
    {
        var text = s.State switch
        {
            DsmUpgradeState.Starting => L("UpgState.Starting"),
            DsmUpgradeState.Installing => Installing(s),
            DsmUpgradeState.Disconnected => s.Reason == DsmUpgradeReason.ConnectionLost
                ? L("UpgState.Disconnected")
                : L("UpgState.Disconnected_2"),
            DsmUpgradeState.Reachable => L("UpgState.Reachable"),
            DsmUpgradeState.VerificationRequired => Verification(s),
            DsmUpgradeState.Verified => L("UpgState.Verified", ("nas", UpgNas(s.Before)), ("found", Found(s)), ("version", s.Before.Version)),
            DsmUpgradeState.Failed => Failure(s),
            _ => Unknown(s),
        };

        // A lost start answer stays visible in every later state (nothing was resent), except where the text already says it.
        if (s.StartAnswerLost && s.State is not (DsmUpgradeState.Verified or DsmUpgradeState.Failed)
            && !(s.State == DsmUpgradeState.Installing && s.Reason == DsmUpgradeReason.StartUnconfirmed))
        {
            text += " " + UpgStartAnswerLost;
        }

        // A new check (button or after a sign-in) keeps the last result until it has read something new.
        return s.Running && s.State is DsmUpgradeState.VerificationRequired or DsmUpgradeState.Verified or DsmUpgradeState.Failed or DsmUpgradeState.OutcomeUnknown
            ? L("UpgState.6", ("text", text))
            : text;
    }

    public static string UpgStartAnswerLost => L("UpgStartAnswerLost");

    private static string Installing(DsmUpgradeSnapshot s)
    {
        var percent = s.Percent is { } p ? L("Installing.1", ("percent", p)) : string.Empty;
        var status = s.DsmStatus is { } st ? L("Installing.2", ("status", st)) : string.Empty;
        return s.Reason switch
        {
            DsmUpgradeReason.StartUnconfirmed => UpgStartAnswerLost + L("Installing.StartUnconfirmed", ("percent", percent), ("status", status)),
            DsmUpgradeReason.WaitingForRestart => L("Installing.WaitingForRestart", ("status", status)),
            DsmUpgradeReason.ProgressUnavailable => L("Installing.ProgressUnavailable"),
            _ => L("Installing.Other", ("percent", percent), ("status", status)),
        };
    }

    private static string Verification(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.SessionEnded => L("Verification.SessionEnded"),
        DsmUpgradeReason.PermissionDenied => L("Verification.PermissionDenied"),
        DsmUpgradeReason.ExpectedVersionUnknown => L("Verification.ExpectedVersionUnknown", ("found", Found(s)), ("version", s.Before.Version), ("fileName", s.Source.FileName)),
        DsmUpgradeReason.VersionNotConfirmed => L("Verification.VersionNotConfirmed", ("found", Found(s)), ("version", s.Before.Version), ("expectedVersion", s.ExpectedVersion)),
        DsmUpgradeReason.RestartNotObserved => L("Verification.RestartNotObserved", ("found", Found(s)), ("version", s.Before.Version)),
        DsmUpgradeReason.CertificateChanged => UpgCertificateChanged(s),
        _ => L("Verification.Other"),
    };

    /// <summary>
    /// The NAS answers with a certificate that was not accepted. Not "the NAS does not answer": the reasons and the
    /// fingerprint of that handshake, and what to do (verify it and sign in again; the version is then checked by itself).
    /// </summary>
    private static string UpgCertificateChanged(DsmUpgradeSnapshot s)
    {
        var rejection = (s.Error as DsmException)?.Certificate;
        var reasons = rejection is null ? string.Empty : " " + string.Join(" ", CertProblemLines(rejection.Problems, rejection.Certificate, rejection.Host));
        var fingerprint = rejection?.Fingerprint is { Length: > 0 } value
            ? L("UpgCertificateChanged.1", ("value", value))
            : string.Empty;
        var action = rejection is { CanBeApproved: false }
            ? L("UpgCertificateChanged.2")
            : L("UpgCertificateChanged.3");
        return L("UpgCertificateChanged.4", ("reasons", reasons), ("fingerprint", fingerprint), ("action", action));
    }

    private static string Failure(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.VersionUnchanged => L("Failure.VersionUnchanged", ("version", s.Before.Version)),
        _ => s.Error is DsmUpgradeException refused
            ? L("Failure.Other", ("refused", UpgIssue(refused)))
            : L("Failure.Other_2", ("reason", Because(ReasonOf(s.Error)))),
    };

    private static string Unknown(DsmUpgradeSnapshot s) => s.Reason switch
    {
        DsmUpgradeReason.Unreachable => L("UpgradeUnknown.Unreachable"),
        DsmUpgradeReason.InstallationNotFinished => L("UpgradeUnknown.InstallationNotFinished"),
        DsmUpgradeReason.NoRestartObserved => L("UpgradeUnknown.NoRestartObserved", ("found", Found(s, s.Before.Version))),
        DsmUpgradeReason.VersionNotReadable => L("UpgradeUnknown.VersionNotReadable"),
        DsmUpgradeReason.OtherNas => L("UpgradeUnknown.OtherNas", ("found", Describe(s.Found)), ("before", Describe(s.Before))),
        DsmUpgradeReason.TrackingStopped => L("UpgradeUnknown.TrackingStopped"),
        DsmUpgradeReason.InternalError => L("UpgradeUnknown.InternalError"),
        _ => L("UpgradeUnknown.Other"),
    };

    // ---------------------------------------------------------------- session and windows

    public static string UpgExitQuestion => L("UpgExitQuestion");

    public static string UpgWindowClosedNotice => L("UpgWindowClosedNotice", ("AdminTitle", AdminTitle), ("AdminSecUpdate", AdminSecUpdate));

    public static string UpgCheckAfterSignInNotice => L("UpgCheckAfterSignInNotice");

    public static string UpgNotCheckedOnExitNotice => L("UpgNotCheckedOnExitNotice");

    // ---------------------------------------------------------------- helpers

    private static string Found(DsmUpgradeSnapshot s, string? fallback = null) => s.Found?.Version ?? fallback ?? Formatters.OrDash(null);

    private static string Describe(NasUpgradeIdentity? nas) => nas is null
        ? Formatters.OrDash(null)
        : L("Describe", ("model", nas.Model), ("serial", nas.Serial), ("version", nas.Version));

    private static string ReasonOf(Exception? ex) => ex is null ? L("ReasonOf") : AdminText.Reason(ex);

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], CultureInfo.CurrentCulture) + text[1..];
}
