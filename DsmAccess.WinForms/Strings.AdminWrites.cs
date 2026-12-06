using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>Polish/English texts of administration write results, drafts, quotas and SMB warnings.</summary>
internal static partial class Strings
{
    /// <summary>A reason fragment as a sentence (the DSM texts end with a period, the short admin reasons do not).</summary>
    private static string Sentence(string reason) => reason.TrimEnd() is var r && (r.EndsWith('.') || r.EndsWith('!') || r.EndsWith('?')) ? r : r + ".";

    /// <summary>The end of a "could not ..." sentence: ": reason." when there is a reason, a bare period otherwise.</summary>
    private static string Because(string reason) => reason.Trim().Length == 0 ? "." : ": " + Sentence(reason);

    // ---------------------------------------------------------------- results of multi-step writes

    public static string AdmResultListLabel => L("AdmResultListLabel");
    public static string AdmResultListName => NameOf(AdmResultListLabel);
    public static string AdmResultClose => L("AdmResultClose");
    public static string AdmRetryRemaining => L("AdmRetryRemaining");
    public static string AdmReviewRemaining => L("AdmReviewRemaining");

    public static string AdmStepAction(AdminWriteStep step) => step.Kind switch
    {
        AdminStepKind.CreateUser => L("AdmStepAction.CreateUser", ("target", step.Target)),
        AdminStepKind.JoinGroup => L("AdmStepAction.JoinGroup", ("objects", Objects(step)), ("target", step.Target)),
        AdminStepKind.LeaveGroup => L("AdmStepAction.LeaveGroup", ("objects", Objects(step)), ("target", step.Target)),
        AdminStepKind.FolderPermissions => L("AdmStepAction.FolderPermissions", ("target", step.Target), ("objects", Objects(step))),
        AdminStepKind.HolderPermissions => L("AdmStepAction.HolderPermissions", ("target", step.Target), ("objects", Objects(step))),
        AdminStepKind.SmbBasic => L("AdmStepAction.SmbBasic"),
        AdminStepKind.SmbAdvanced => L("AdmStepAction.SmbAdvanced"),
        _ => step.Target,
    };

    private static string Objects(AdminWriteStep step) => step.Objects.Count == 0 ? step.Target : string.Join(", ", step.Objects);

    public static string AdmStepState(AdminWriteStep step) => step.State switch
    {
        AdminStepState.Applied => L("AdmStepState.Applied"),
        AdminStepState.Rejected => step.Error is { } rejected
            ? L("AdmStepState.Rejected", ("rejected", AdminText.Reason(rejected)))
            : L("AdmStepState.Rejected_2"),
        AdminStepState.NotAttempted => L("AdmStepState.NotAttempted"),
        AdminStepState.Unknown => step.Error is { } lost
            ? L("AdmStepState.Unknown", ("lost", AdminText.Reason(lost)))
            : L("AdmStepState.Unknown_2"),
        AdminStepState.SessionEnded => L("AdmStepState.SessionEnded"),
        _ => step.State.ToString(),
    };

    public static string AdmStepLine(AdminWriteStep step) => $"{AdmStepAction(step)}: {AdmStepState(step)}";

    public static string AdmConflictLine(IReadOnlyList<string> objects) =>
        L("AdmConflictLine", ("objects", string.Join(", ", objects)));

    /// <summary>One sentence about the whole result; never says "saved" for a step that is not applied.</summary>
    public static string AdmResultSummary(AdminWriteResult result)
    {
        var applied = result.InState(AdminStepState.Applied).Count;
        var parts = new List<string>
        {
            result.IsComplete ? L("AdmResultSummary.1")
            : applied == 0 ? L("AdmResultSummary.2")
            : L("AdmResultSummary.3", ("applied", applied), ("stepsCount", result.Steps.Count)),
        };
        if (result.AnyUnknown)
        {
            parts.Add(L("AdmResultSummary.4"));
        }

        if (result.Conflicts.Count > 0)
        {
            parts.Add(L("AdmResultSummary.5"));
        }

        return string.Join(" ", parts);
    }

    public static string AdmStateReread => L("AdmStateReread");

    public static string AdmStateNotReread(string reason) => L("AdmStateNotReread", ("reason", Because(reason)));

    // ---------------------------------------------------------------- account creation

    public static string UsersCreateNotCreated(string name, string reason) =>
        L("UsersCreateNotCreated", ("name", name), ("reason", Because(reason)));

    public static string UsersCreateLostButAbsent(string name) =>
        L("UsersCreateLostButAbsent", ("name", name));

    public static string UsersCreateUnknown(string name) =>
        L("UsersCreateUnknown", ("name", name));

    public static string UsersCreatedMissingGroups(string name, string groups) =>
        L("UsersCreatedMissingGroups", ("name", name), ("groups", groups));

    public static string UsersExistsUnconfirmed(string name, string groups)
    {
        var text = L("UsersExistsUnconfirmed.1", ("name", name));
        return groups.Length == 0 ? text : text + " " + L("UsersExistsUnconfirmed.2", ("groups", groups));
    }

    public static string UsersJoinMissingGroups => L("UsersJoinMissingGroups");

    // ---------------------------------------------------------------- group members

    public static string GroupsMembersPartial(string group) =>
        L("GroupsMembersPartial", ("group", group));

    // ---------------------------------------------------------------- permissions

    public static string PermColEffectiveObserved => L("PermColEffectiveObserved");
    public static string PermEffectiveBeforeChange => L("PermEffectiveBeforeChange");
    public static string PermListDescriptionObserved => L("PermListDescriptionObserved");
    public static string PermSaveNothingSent(string reason) => L("PermSaveNothingSent", ("reason", Because(reason)));
    public static string PermStillSaving => L("PermStillSaving");
    public static string PermAlreadyOnNas(int n) => L("PermAlreadyOnNas", ("n", n));

    // ---------------------------------------------------------------- shared folder size limit

    public static string SharesFieldQuotaMode => L("SharesFieldQuotaMode");
    public static string SharesFieldQuotaModeName => NameOf(SharesFieldQuotaMode);
    public static string SharesQuotaNone => L("SharesQuotaNone");
    public static string SharesQuotaLimited => L("SharesQuotaLimited");
    public static string SharesQuotaKeepUnknown => L("SharesQuotaKeepUnknown");
    public static string SharesQuotaModeHint => L("SharesQuotaModeHint");
    public static string SharesFieldQuotaAmount => L("SharesFieldQuotaAmount");
    public static string SharesFieldQuotaAmountName => NameOf(SharesFieldQuotaAmount);
    public static string SharesFieldQuotaUnit => L("SharesFieldQuotaUnit");
    public static string SharesFieldQuotaUnitName => NameOf(SharesFieldQuotaUnit);
    public static string SharesQuotaUnitHint => L("SharesQuotaUnitHint");
    public static string SharesQuotaUnits(QuotaUnit unit) => unit switch
    {
        QuotaUnit.Megabytes => L("SharesQuotaUnits.Megabytes"),
        QuotaUnit.Gigabytes => L("SharesQuotaUnits.Gigabytes"),
        _ => L("SharesQuotaUnits.Other"),
    };

    public static string SharesQuotaNeedsAmount => L("SharesQuotaNeedsAmount");

    public static string SharesQuotaTooLarge => L("SharesQuotaTooLarge");
    public static string SharesQuotaUnknown => L("SharesQuotaUnknown");
    public static string SharesQuotaCurrent(string text) => L("SharesQuotaCurrent", ("text", text));
    public static string SharesQuotaNoneShown => L("SharesQuotaNoneShown");
    public static string SharesUnreadableLabel => L("SharesUnreadableLabel");
    public static string SharesUnreadableName => NameOf(SharesUnreadableLabel);
    /// <summary>The fields DSM did not report clearly (<see cref="SharedFolder.UnreadableFields"/>), named by their labels in the edit window.</summary>
    public static string SharesUnreadableFieldNames(IEnumerable<string> keys) =>
        string.Join(", ", keys.Select(key => L("SharesUnreadableFieldNames", ("key", SharesFlagName(key)))));

    private static string SharesFlagName(string key) => key switch
    {
        "enable_recycle_bin" => SharesFieldRecycleName,
        "recycle_bin_admin_only" => SharesFieldRecycleAdminName,
        "hidden" => SharesFieldHiddenName,
        "hide_unreadable" => SharesFieldHideUnreadableName,
        "enable_share_compress" => SharesFieldCompressionName,
        _ => key,
    };

    public static string SharesUnreadableNote(string fields) =>
        L("SharesUnreadableNote", ("fields", fields));
    public static string SharesSaveFailedKept(string reason) => L("SharesSaveFailedKept", ("reason", Because(reason)));

    // ---------------------------------------------------------------- SMB

    public static string SmbWeakerTitle => L("SmbWeakerTitle");
    public static string SmbWeakerMessage => L("SmbWeakerMessage");
    public static string SmbWeakerListLabel => L("SmbWeakerListLabel");
    public static string SmbWeakerListName => NameOf(SmbWeakerListLabel);
    public static string SmbWeakerApply => L("SmbWeakerApply");

    public static string SmbWeakeningText(SmbWeakening weakening) => weakening switch
    {
        Core.Administration.SmbWeakening.MinimumProtocolLowered => L("SmbWeakeningText.MinimumProtocolLowered"),
        Core.Administration.SmbWeakening.MaximumProtocolLowered => L("SmbWeakeningText.MaximumProtocolLowered"),
        Core.Administration.SmbWeakening.TransportEncryptionLowered => L("SmbWeakeningText.TransportEncryptionLowered"),
        Core.Administration.SmbWeakening.ServerSigningLowered => L("SmbWeakeningText.ServerSigningLowered"),
        Core.Administration.SmbWeakening.NtlmV1Allowed => L("SmbWeakeningText.NtlmV1Allowed"),
        Core.Administration.SmbWeakening.WideLinksAllowed => L("SmbWeakeningText.WideLinksAllowed"),
        Core.Administration.SmbWeakening.LocalMasterBrowserEnabled => L("SmbWeakeningText.LocalMasterBrowserEnabled"),
        Core.Administration.SmbWeakening.TransferLoggingDisabled => L("SmbWeakeningText.TransferLoggingDisabled"),
        Core.Administration.SmbWeakening.UnauthorizedSharesShown => L("SmbWeakeningText.UnauthorizedSharesShown"),
        _ => weakening.ToString(),
    };

    public static string SmbNasValue(string label) => L("SmbNasValue", ("label", label));
    public static string SmbApplyNothingSent(string reason) => L("SmbApplyNothingSent", ("reason", reason));
}
