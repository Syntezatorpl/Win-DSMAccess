using DsmAccess.Core.Networking;
using DsmAccess.Core.UsbCopy;

namespace DsmAccess.WinForms;

/// <summary>Strings of USB Copy.</summary>
internal static partial class Strings
{
    public static string UsTitle => "USB Copy";
    public static string UsLoading => L("UsLoading");
    public static string UsSearchName => L("UsSearchName");
    public static string UsSearchWhat => L("UsSearchWhat");
    public static string UsListLabel => L("UsListLabel");
    public static string UsListName => NameOf(UsListLabel);
    public static string UsListDescription => L("UsListDescription");
    public static string UsColName => L("UsColName");
    public static string UsColKind => L("UsColKind");
    public static string UsColState => L("UsColState");
    public static string UsColSource => L("UsColSource");
    public static string UsColDestination => L("UsColDestination");
    public static string UsColStrategy => L("UsColStrategy");
    public static string UsColLastRun => L("UsColLastRun");
    public static string UsCreate => L("UsCreate");
    public static string UsCreateName => NameOf(UsCreate);
    public static string UsRun => L("UsRun");
    public static string UsRunName => Plain(UsRun);
    public static string UsStop => L("UsStop");
    public static string UsStopName => Plain(UsStop);
    public static string UsSettings => L("UsSettings");
    public static string UsSettingsName => NameOf(UsSettings);
    public static string UsTrigger => L("UsTrigger");
    public static string UsTriggerName => NameOf(UsTrigger);
    public static string UsFilter => L("UsFilter");
    public static string UsFilterName => NameOf(UsFilter);
    public static string UsEditBlocked => L("UsEditBlocked");
    public static string UsEnable => L("UsEnable");
    public static string UsEnableName => Plain(UsEnable);
    public static string UsDisable => L("UsDisable");
    public static string UsDisableName => Plain(UsDisable);
    public static string UsDelete => L("UsDelete");
    public static string UsDeleteName => NameOf(UsDelete);
    public static string UsLogButton => L("UsLogButton");
    public static string UsLogButtonName => NameOf(UsLogButton);
    public static string UsGlobal => L("UsGlobal");
    public static string UsGlobalName => NameOf(UsGlobal);
    public static string UsSummary(int total, int active) => L("UsSummary", ("total", total), ("active", active));
    public static string UsNoTasks => L("UsNoTasks");

    public static string UsType(string raw) => raw switch
    {
        "import_general" => L("UsType.import_general"),
        "export_general" => L("UsType.export_general"),
        "import_photo" => L("UsType.import_photo"),
        _ => raw,
    };

    public static string UsStrategy(string raw) => raw switch
    {
        "versioning" => L("UsStrategy.versioning"),
        "mirror" => L("UsStrategy.mirror"),
        "incremental" => L("UsStrategy.incremental"),
        _ => raw,
    };

    public static string UsConflict(string raw) => raw switch
    {
        "rename" => L("UsConflict.rename"),
        "overwrite" => L("UsConflict.overwrite"),
        _ => raw,
    };

    public static string UsRotation(string raw) => raw switch
    {
        "oldest_version" => L("UsRotation.oldest_version"),
        "smart_recycle" => L("UsRotation.smart_recycle"),
        _ => raw,
    };

    public static string UsStatus(string raw) => raw switch
    {
        "initial" => L("UsStatus.initial"),
        "successful" => L("UsStatus.successful"),
        "failed" => L("UsStatus.failed"),
        "waiting" => L("UsStatus.waiting"),
        "copying" => L("UsStatus.copying"),
        "disabled" => L("UsStatus.disabled"),
        "unmounted" => L("UsStatus.unmounted"),
        "shareUnavailable" => L("UsStatus.shareUnavailable"),
        "shareDeleted" => L("UsStatus.shareDeleted"),
        "canceling" => L("UsStatus.canceling"),
        "na" => L("UsStatus.na"),
        _ => raw,
    };

    public static string UsErrorCode(int code) => code switch
    {
        401 => L("UsErrorCode.401"),
        402 => L("UsErrorCode.402"),
        403 => L("UsErrorCode.403"),
        404 => L("UsErrorCode.404"),
        405 => L("UsErrorCode.405"),
        406 => L("UsErrorCode.406"),
        407 => L("UsErrorCode.407"),
        408 => L("UsErrorCode.408"),
        409 => L("UsErrorCode.409"),
        410 => L("UsErrorCode.410"),
        411 => L("UsErrorCode.411"),
        413 => L("UsErrorCode.413"),
        414 => L("UsErrorCode.414"),
        415 => L("UsErrorCode.415"),
        416 => L("UsErrorCode.416"),
        417 => L("UsErrorCode.417"),
        418 => L("UsErrorCode.418"),
        419 => L("UsErrorCode.419"),
        420 => L("UsErrorCode.420"),
        _ => string.Empty,
    };

    /// <summary>USB Copy error codes become readable messages; anything else uses the generic text.</summary>
    public static string UsError(Exception ex) => ex is DsmException { Kind: DsmErrorKind.ApiError, Code: { } code } && UsErrorCode(code) is { Length: > 0 } text ? text : FileStationForm.ErrorText(ex);

    /// <summary>"Could not {action}: {reason}"; the actions below are written to follow "Nie udało się" / "Could not".</summary>
    public static string UsFailedWhile(string action, string reason) => L("UsFailedWhile", ("action", action), ("reason", reason));
    public static string UsActionRun => L("UsActionRun");
    public static string UsActionCancel => L("UsActionCancel");
    public static string UsActionEnable => L("UsActionEnable");
    public static string UsActionDisable => L("UsActionDisable");
    public static string UsActionDelete => L("UsActionDelete");
    public static string UsActionSave => L("UsActionSave");
    public static string UsActionCreate => L("UsActionCreate");
    public static string UsActionTrigger => L("UsActionTrigger");
    public static string UsActionFilter => L("UsActionFilter");
    public static string UsActionLoad => L("UsActionLoad");
    public static string UsStarted(string n) => L("UsStarted", ("n", n));
    public static string UsCancelRequested(string n) => L("UsCancelRequested", ("n", n));
    public static string UsEnabled(string n) => L("UsEnabled", ("n", n));
    public static string UsDisabled(string n) => L("UsDisabled", ("n", n));
    public static string UsDeleted(string n) => L("UsDeleted", ("n", n));
    public static string UsCreated(string n) => L("UsCreated", ("n", n));
    public static string UsUpdated(string n) => L("UsUpdated", ("n", n));
    public static string UsTriggerUpdated(string n) => L("UsTriggerUpdated", ("n", n));
    public static string UsFilterUpdated(string n) => L("UsFilterUpdated", ("n", n));
    public static string UsSavedAndEnabled(string n) => L("UsSavedAndEnabled", ("n", n));
    public static string UsSavedNotEnabled(string reason) => L("UsSavedNotEnabled", ("reason", reason));

    public static string UsRunTitle => L("UsRunTitle");
    public static string UsRunAction => L("UsRunAction");
    public static string UsRunMirrorMessage(string n) => L("UsRunMirrorMessage", ("n", n));
    public static string UsRunMoveMessage(string n) => L("UsRunMoveMessage", ("n", n));

    // A copy mode or a delete-source setting the program cannot read is not taken for a safe one.
    public static string UsRunUnknownMessage(string n) => L("UsRunUnknownMessage", ("n", n));

    // The settings editor writes every field back, so a value it cannot represent would be replaced by a default.
    public static string UsEditUnsupported(string n, string field) => L("UsEditUnsupported", ("n", n), ("field", field));
    public static string UsDeleteTitle => L("UsDeleteTitle");
    public static string UsDeleteAction => L("UsDeleteAction");
    public static string UsDeleteMessage(string n) => L("UsDeleteMessage", ("n", n));

    // ---- task editor
    public static string UsEditorCreateTitle => L("UsEditorCreateTitle");
    public static string UsEditorEditTitle => L("UsEditorEditTitle");
    public static string UsDirectionLabel => L("UsDirectionLabel");
    public static string UsDirectionName => NameOf(UsDirectionLabel);
    public static string UsNameLabel => L("UsNameLabel");
    public static string UsNameName => NameOf(UsNameLabel);
    public static string UsSourceLabel => L("UsSourceLabel");
    public static string UsSourceName => NameOf(UsSourceLabel);
    public static string UsChooseSource => L("UsChooseSource");
    public static string UsChooseSourceName => NameOf(UsChooseSource);
    public static string UsDestinationLabel => L("UsDestinationLabel");
    public static string UsDestinationName => NameOf(UsDestinationLabel);
    public static string UsChooseDestination => L("UsChooseDestination");
    public static string UsChooseDestinationName => NameOf(UsChooseDestination);
    public static string UsModeLabel => L("UsModeLabel");
    public static string UsModeName => NameOf(UsModeLabel);
    public static string UsRotationCheck => L("UsRotationCheck");
    public static string UsRotationName => Plain(UsRotationCheck);
    public static string UsRotationPolicyLabel => L("UsRotationPolicyLabel");
    public static string UsRotationPolicyName => NameOf(UsRotationPolicyLabel);
    public static string UsMaxVersionsLabel => L("UsMaxVersionsLabel");
    public static string UsMaxVersionsName => NameOf(UsMaxVersionsLabel);
    public static string UsRemoveSourceCheck => L("UsRemoveSourceCheck");
    public static string UsRemoveSourceName => Plain(UsRemoveSourceCheck);
    public static string UsFlatCheck => L("UsFlatCheck");
    public static string UsFlatName => Plain(UsFlatCheck);
    public static string UsOrganizationLabel => L("UsOrganizationLabel");
    public static string UsOrganizationName => NameOf(UsOrganizationLabel);
    public static string UsOrgFolders => L("UsOrgFolders");
    public static string UsOrgRename => L("UsOrgRename");
    public static string UsOrgBoth => L("UsOrgBoth");
    public static string UsConflictLabel => L("UsConflictLabel");
    public static string UsConflictName => NameOf(UsConflictLabel);
    public static string UsEditTrigger => L("UsEditTrigger");
    public static string UsEditFilterButton => L("UsEditFilterButton");
    public static string UsEditorNoShares => L("UsEditorNoShares");
    public static string UsEditorDeviceMissing => L("UsEditorDeviceMissing");
    public static string UsSaveAndEnable => L("UsSaveAndEnable");
    public static string UsSaveAndEnableHint => L("UsSaveAndEnableHint");
    public static string UsNeedName => L("UsNeedName");
    public static string UsNeedFolders => L("UsNeedFolders");
    public static string UsNoWeekday => L("UsNoWeekday");
    public static string UsBadDate => L("UsBadDate");
    public static string UsBadVersions => L("UsBadVersions");
    public static string UsFolderOutsideShares => L("UsFolderOutsideShares");
    public static string UsMirrorTitle => L("UsMirrorTitle");
    public static string UsMirrorAction => L("UsMirrorAction");
    public static string UsMirrorMessage => L("UsMirrorMessage");
    public static string UsLoadingTask => L("UsLoadingTask");

    // ---- trigger
    public static string UsTriggerTitle(string n) => L("UsTriggerTitle", ("n", n));
    public static string UsRunOnPlugLabel => L("UsRunOnPlugLabel");
    public static string UsRunOnPlugName => Plain(UsRunOnPlugLabel);
    public static string UsEjectLabel => L("UsEjectLabel");
    public static string UsEjectName => Plain(UsEjectLabel);
    public static string UsScheduleLabel => L("UsScheduleLabel");
    public static string UsScheduleName => Plain(UsScheduleLabel);
    public static string UsDaysLabel => L("UsDaysLabel");
    public static string UsDaysName => NameOf(UsDaysLabel);
    public static string UsDateLabel => L("UsDateLabel");
    public static string UsDateName => NameOf(UsDateLabel);
    public static string UsHourLabel => L("UsHourLabel");
    public static string UsHourName => NameOf(UsHourLabel);
    public static string UsMinuteLabel => L("UsMinuteLabel");
    public static string UsMinuteName => NameOf(UsMinuteLabel);
    public static string UsRepeatDaysLabel => L("UsRepeatDaysLabel");
    public static string UsRepeatDaysName => NameOf(UsRepeatDaysLabel);
    public static string UsRepeatHoursLabel => L("UsRepeatHoursLabel");
    public static string UsRepeatHoursName => NameOf(UsRepeatHoursLabel);
    public static string UsLastHourLabel => L("UsLastHourLabel");
    public static string UsLastHourName => NameOf(UsLastHourLabel);
    public static string[] UsWeekdays => L("UsWeekdays").Split('|');

    // ---- filter
    public static string UsFilterTitle(string n) => L("UsFilterTitle", ("n", n));
    public static string UsOtherFiles => L("UsOtherFiles");
    public static string UsOtherFilesName => Plain(UsOtherFiles);
    public static string UsOtherFilesHint => L("UsOtherFilesHint");
    public static string UsCategoryLabel(string id) => id switch
    {
        "audio" => L("UsCategoryLabel.audio"),
        "video" => L("UsCategoryLabel.video"),
        "image" => L("UsCategoryLabel.image"),
        _ => L("UsCategoryLabel.Other"),
    };

    public static string UsCategoryName(string id) => id switch
    {
        "audio" => L("UsCategoryName.audio"),
        "video" => L("UsCategoryName.video"),
        "image" => L("UsCategoryName.image"),
        _ => L("UsCategoryName.Other"),
    };

    public static string UsCategoryAll(string id) => id switch
    {
        "audio" => L("UsCategoryAll.audio"),
        "video" => L("UsCategoryAll.video"),
        "image" => L("UsCategoryAll.image"),
        _ => L("UsCategoryAll.Other"),
    };

    public static string UsCustomLabel => L("UsCustomLabel");
    public static string UsCustomName => NameOf(UsCustomLabel);
    public static string UsCustomHint => L("UsCustomHint");
    public static string UsRuleLabel => L("UsRuleLabel");
    public static string UsRuleName => NameOf(UsRuleLabel);
    public static string UsRuleAdd => L("UsRuleAdd");
    public static string UsRuleAddName => Plain(UsRuleAdd);
    public static string UsRuleRemove => L("UsRuleRemove");
    public static string UsRuleRemoveName => Plain(UsRuleRemove);
    public static string UsRuleListLabel => L("UsRuleListLabel");
    public static string UsRuleListName => NameOf(UsRuleListLabel);
    public static string UsRuleColumn => L("UsRuleColumn");
    public static string UsRuleProblem(string code) => code switch
    {
        "character" => L("UsRuleProblem.character"),
        "extension" => L("UsRuleProblem.extension"),
        _ => L("UsRuleProblem.Other"),
    };

    // ---- global settings
    public static string UsGlobalTitle => L("UsGlobalTitle");
    public static string UsGlobalLoading => L("UsGlobalLoading");
    public static string UsVolumeLabel => L("UsVolumeLabel");
    public static string UsVolumeName => NameOf(UsVolumeLabel);
    public static string UsVolumeHint => L("UsVolumeHint");
    public static string UsLogCountLabel => L("UsLogCountLabel");
    public static string UsLogCountName => NameOf(UsLogCountLabel);
    public static string UsBeepLabel => L("UsBeepLabel");
    public static string UsBeepName => Plain(UsBeepLabel);
    public static string UsLogCountRange => L("UsLogCountRange");
    public static string UsMoveTitle => L("UsMoveTitle");
    public static string UsMoveAction => L("UsMoveAction");
    public static string UsMoveMessage(string from, string to) => L("UsMoveMessage", ("from", from), ("to", to));
    public static string UsGlobalSaved => L("UsGlobalSaved");
    public static string UsVolumeText(string path) => UsbCopyGlobalSettings.VolumeNumber(path) is { } n ? L("UsVolumeText", ("n", n)) : path;

    // ---- log
    public static string UsLogTitle => L("UsLogTitle");
    public static string UsLogLoading => L("UsLogLoading");
    public static string UsKeywordLabel => L("UsKeywordLabel");
    public static string UsKeywordName => NameOf(UsKeywordLabel);
    public static string UsEventTypeLabel => L("UsEventTypeLabel");
    public static string UsEventTypeName => NameOf(UsEventTypeLabel);
    public static string UsLogTypeInfo => L("UsLogTypeInfo");
    public static string UsLogTypeErrors => L("UsLogTypeErrors");
    public static string UsLogTypeWarnings => L("UsLogTypeWarnings");
    public static string UsLogTypeAll => L("UsLogTypeAll");
    public static string UsRangeCheck => L("UsRangeCheck");
    public static string UsRangeName => Plain(UsRangeCheck);
    public static string UsFromLabel => L("UsFromLabel");
    public static string UsFromName => NameOf(UsFromLabel);
    public static string UsToLabel => L("UsToLabel");
    public static string UsToName => NameOf(UsToLabel);
    public static string UsApplyFilter => L("UsApplyFilter");
    public static string UsApplyFilterName => Plain(UsApplyFilter);
    public static string UsLoadMore => L("UsLoadMore");
    public static string UsLoadMoreName => Plain(UsLoadMore);
    public static string UsLogListLabel => L("UsLogListLabel");
    public static string UsLogListName => NameOf(UsLogListLabel);
    public static string UsColDate => L("UsColDate");
    public static string UsColTask => L("UsColTask");
    public static string UsColEvent => L("UsColEvent");
    public static string UsColMessage => L("UsColMessage");
    public static string UsNoLog => L("UsNoLog");
    public static string UsLogShown(int shown, int total) => L("UsLogShown", ("shown", shown), ("total", total));
    public static string UsLogLoaded(int n) => L("UsLogLoaded", ("n", n));
    public static string UsBadRange => L("UsBadRange");
    public static string UsLogType(int type) => type switch
    {
        1 => UsLogTypeInfo,
        2 => UsLogTypeErrors,
        4 => UsLogTypeWarnings,
        7 => UsLogTypeAll,
        _ => type.ToString(),
    };

    public static string UsTaskCell(UsbCopyLogEntry e) => e.TaskId is { } id ? L("UsTaskCell", ("id", id)) : Formatters.Dash;

    public static string UsEvent(UsbCopyLogEntry e)
    {
        var items = e.ParameterItems;
        var parameter = items.Count == 0
            ? L("UsEvent.1")
            : items.Count == 1 ? items[0] : string.Join(", ", items.Take(items.Count - 1)) + L("UsEvent.2") + items[^1];
        return e.DescriptionId switch
        {
            0 => L("UsEvent.0", ("parameter", parameter)),
            1 => L("UsEvent.1_2", ("parameter", parameter)),
            2 => L("UsEvent.2_2", ("parameter", parameter)),
            3 => L("UsEvent.3", ("parameter", parameter)),
            10 => L("UsEvent.10", ("parameter", parameter)),
            11 => L("UsEvent.11", ("parameter", parameter)),
            100 => L("UsEvent.100", ("parameter", parameter)),
            101 => L("UsEvent.101", ("parameter", parameter)),
            102 => L("UsEvent.102", ("parameter", parameter)),
            103 => L("UsEvent.103", ("parameter", parameter)),
            104 => L("UsEvent.104", ("parameter", parameter)),
            105 => L("UsEvent.105", ("parameter", parameter)),
            1000 => L("UsEvent.1000", ("parameter", parameter)),
            var other => L("UsEvent.other", ("other", other), ("parameter", parameter)),
        };
    }

    public static string UsMessageCell(UsbCopyLogEntry e)
    {
        if (!e.HasError)
        {
            return Formatters.Dash;
        }

        return e.ErrorCode is not { } code
            ? e.Error!
            : code switch
            {
                -1 => L("UsMessageCell.1"),
                -4 => L("UsMessageCell.4"),
                -9 => L("UsMessageCell.9"),
                -10 => L("UsMessageCell.10"),
                -11 => L("UsMessageCell.11"),
                -12 => L("UsMessageCell.12"),
                -13 => L("UsMessageCell.13"),
                -14 => L("UsMessageCell.14"),
                -15 => L("UsMessageCell.15"),
                -16 => L("UsMessageCell.16"),
                -17 => L("UsMessageCell.17"),
                -18 => L("UsMessageCell.18"),
                -19 => L("UsMessageCell.19"),
                -20 => L("UsMessageCell.20"),
                -21 => L("UsMessageCell.21"),
                -22 => L("UsMessageCell.22"),
                -24 => L("UsMessageCell.24"),
                _ => L("UsMessageCell.Other", ("code", code)),
            };
    }
}
