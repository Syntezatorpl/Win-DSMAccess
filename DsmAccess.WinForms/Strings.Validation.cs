using System.Globalization;
using DsmAccess.Core.Common;

namespace DsmAccess.WinForms;

/// <summary>
/// Polish/English texts of field-targeted validation, the error summary, saving with a retained draft, leaving a changed form and the sizing
/// of dialogs. None of them takes a password or any other secret as an argument.
/// </summary>
internal static partial class Strings
{
    // ---------------------------------------------------------------- the error summary of a form

    public static string FormSummaryLabel => L("FormSummaryLabel");
    public static string FormSummaryName => NameOf(FormSummaryLabel);
    public static string FormProblemsHeading(int count) => L("FormProblemsHeading", ("count", count));
    public static string FieldProblemLine(string field, string message) => $"{field}: {message}";
    public static string FieldErrorDescription(string message) => L("FieldErrorDescription", ("message", message));
    public static string FieldNoChoicesItem => L("FieldNoChoicesItem");
    public static string FieldNoChoices(string field) => L("FieldNoChoices", ("field", field));

    // ---------------------------------------------------------------- saving from an open form

    public static string FormSaving => L("FormSaving");
    public static string SaveCancelledUnknown => L("SaveCancelledUnknown");
    public static string SaveOutcomeUnknownNote => L("SaveOutcomeUnknownNote");
    public static string SaveNotAppliedNote => L("SaveNotAppliedNote");

    // ---------------------------------------------------------------- leaving a changed form

    public static string DiscardQuestion => L("DiscardQuestion");
    public static string DiscardQuestionUnknown => L("DiscardQuestionUnknown");

    // ---------------------------------------------------------------- image references and other single-field rules

    public static string ImageReferenceNoSpaces(string field) => L("ImageReferenceNoSpaces", ("field", field));
    public static string ImageTagNoSpaces => L("ImageTagNoSpaces");

    public static string SharesVolumesUnreadable(string reason) => L("SharesVolumesUnreadable", ("reason", Sentence(reason)));

    public static string SmbForceEncAgain => L("SmbForceEncAgain", ("SmbForceEncMessage", SmbForceEncMessage));

    public static string ShareExpireHint => L("ShareExpireHint");
    public static string CtCreateNeedName => L("CtCreateNeedName");
    public static string CtCreateNeedImage => L("CtCreateNeedImage");

    // ---------------------------------------------------------------- Core input findings

    /// <summary>The row number of a key such as "port.2.host" (0 when the key has none).</summary>
    private static int RowOf(string? key)
    {
        var parts = key?.Split('.');
        return parts is { Length: >= 2 } && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var row) ? row : 0;
    }

    /// <summary>The sentence for a finding of a local input check. The numbers are rows and ports, never secret values.</summary>
    public static string Input(InputProblem p)
    {
        var row = RowOf(p.Key);
        var first = RowOf(p.RelatedKey);
        return p.Issue switch
        {
            InputIssue.NameMissing => L("Input.NameMissing"),
            InputIssue.NameHasSeparator => L("Input.NameHasSeparator"),
            InputIssue.NameHasControlCharacter => L("Input.NameHasControlCharacter"),
            InputIssue.NameIsDotEntry => L("Input.NameIsDotEntry"),
            InputIssue.ImageMissing => L("Input.ImageMissing"),
            InputIssue.ContainerPortOutOfRange => L("Input.ContainerPortOutOfRange", ("row", row), ("number", p.Number)),
            InputIssue.HostPortOutOfRange => L("Input.HostPortOutOfRange", ("row", row)),
            InputIssue.HostPortRepeated => L("Input.HostPortRepeated", ("number", p.Number), ("first", first), ("row", row)),
            InputIssue.HostFolderMissing => L("Input.HostFolderMissing", ("row", row)),
            InputIssue.MountPointNotAbsolute => L("Input.MountPointNotAbsolute", ("row", row)),
            InputIssue.MountPointRepeated => L("Input.MountPointRepeated", ("row", row), ("first", first)),
            InputIssue.EnvironmentKeyMissing => L("Input.EnvironmentKeyMissing", ("row", row)),
            InputIssue.EnvironmentKeyPadded => L("Input.EnvironmentKeyPadded", ("row", row)),
            InputIssue.EnvironmentKeyHasEquals => L("Input.EnvironmentKeyHasEquals", ("row", row)),
            InputIssue.EnvironmentKeyRepeated => L("Input.EnvironmentKeyRepeated", ("row", row), ("first", first)),
            InputIssue.AddressesIncomplete => L("Input.AddressesIncomplete"),
            InputIssue.SubnetInvalid => L("Input.SubnetInvalid"),
            InputIssue.RangeInvalid => L("Input.RangeInvalid"),
            InputIssue.GatewayInvalid => L("Input.GatewayInvalid"),
            InputIssue.RangeOutsideSubnet => L("Input.RangeOutsideSubnet"),
            InputIssue.GatewayOutsideSubnet => L("Input.GatewayOutsideSubnet"),
            InputIssue.ProtocolRangeInverted => L("Input.ProtocolRangeInverted"),
            InputIssue.ExpiryNotInFuture => L("Input.ExpiryNotInFuture"),
            InputIssue.ScheduleNoWeekday => UsNoWeekday,
            InputIssue.ScheduleDateInvalid => UsBadDate,
            _ => L("Input.Other"),
        };
    }

    /// <summary>All findings of a refused request as one text (a caller that bypassed the form's own checks).</summary>
    public static string InputSummary(IReadOnlyList<InputProblem> problems) =>
        string.Join(" ", problems.Select(Input)) + " " + L("InputSummary");
}
