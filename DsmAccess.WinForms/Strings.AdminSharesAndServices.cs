using DsmAccess.Core.Administration;

namespace DsmAccess.WinForms;

/// <summary>Strings of shared folders, file services, logs, IP blocking and DSM update.</summary>
internal static partial class Strings
{
    // Shared folders
    public static string SharesListLabel => L("SharesListLabel");
    public static string SharesListName => NameOf(SharesListLabel);
    public static string SharesListDescription => L("SharesListDescription");
    public static string SharesColVolume => L("SharesColVolume");
    public static string SharesColRecycle => L("SharesColRecycle");
    public static string SharesColEncryption => L("SharesColEncryption");
    public static string SharesColQuota => L("SharesColQuota");
    public static string SharesEncrypted => L("SharesEncrypted");
    public static string SharesEncryptedLocked => L("SharesEncryptedLocked");
    public static string SharesCount(int n) => L("SharesCount", ("n", n));
    public static string SharesNew => L("SharesNew");
    public static string SharesNewName => NameOf(SharesNew);
    public static string SharesEdit => L("SharesEdit");
    public static string SharesEditName => NameOf(SharesEdit);
    public static string SharesDelete => L("SharesDelete");
    public static string SharesDeleteName => NameOf(SharesDelete);
    public static string SharesPermissions => L("SharesPermissions");
    public static string SharesPermissionsName => NameOf(SharesPermissions);
    public static string SharesCreateTitle => L("SharesCreateTitle");
    public static string SharesEditTitle(string name) => L("SharesEditTitle", ("name", name));
    public static string SharesFieldName => L("SharesFieldName");
    public static string SharesFieldNameName => NameOf(SharesFieldName);
    public static string SharesFieldVolume => L("SharesFieldVolume");
    public static string SharesFieldVolumeName => NameOf(SharesFieldVolume);
    public static string SharesFieldRecycle => L("SharesFieldRecycle");
    public static string SharesFieldRecycleName => Plain(SharesFieldRecycle);
    public static string SharesFieldRecycleAdmin => L("SharesFieldRecycleAdmin");
    public static string SharesFieldRecycleAdminName => Plain(SharesFieldRecycleAdmin);
    public static string SharesFieldHidden => L("SharesFieldHidden");
    public static string SharesFieldHiddenName => Plain(SharesFieldHidden);
    public static string SharesFieldHideUnreadable => L("SharesFieldHideUnreadable");
    public static string SharesFieldHideUnreadableName => Plain(SharesFieldHideUnreadable);
    public static string SharesFieldCompression => L("SharesFieldCompression");
    public static string SharesFieldCompressionName => Plain(SharesFieldCompression);
    public static string SharesFieldChecksum => L("SharesFieldChecksum");
    public static string SharesFieldChecksumName => Plain(SharesFieldChecksum);
    public static string SharesChecksumHint => L("SharesChecksumHint");
    public static string SharesFieldDisableList => L("SharesFieldDisableList");
    public static string SharesFieldDisableListName => Plain(SharesFieldDisableList);
    public static string SharesFieldDisableModify => L("SharesFieldDisableModify");
    public static string SharesFieldDisableModifyName => Plain(SharesFieldDisableModify);
    public static string SharesFieldDisableDownload => L("SharesFieldDisableDownload");
    public static string SharesFieldDisableDownloadName => Plain(SharesFieldDisableDownload);
    public static string SharesFieldKey => L("SharesFieldKey");
    public static string SharesFieldKeyName => NameOf(SharesFieldKey);
    public static string SharesKeyHint => L("SharesKeyHint");
    public static string SharesFieldKeyConfirm => L("SharesFieldKeyConfirm");
    public static string SharesFieldKeyConfirmName => NameOf(SharesFieldKeyConfirm);
    public static string SharesNeedName => L("SharesNeedName");
    public static string SharesKeyTooShort(int n) => L("SharesKeyTooShort", ("n", n));
    public static string SharesKeyMismatch => L("SharesKeyMismatch");
    public static string SharesCreated(string name) => L("SharesCreated", ("name", name));
    public static string SharesUpdated(string name) => L("SharesUpdated", ("name", name));
    public static string SharesDeleteTitle => L("SharesDeleteTitle");
    public static string SharesDeleteWarning(string name) => L("SharesDeleteWarning", ("name", name));
    public static string SharesWasDeleted(string name) => L("SharesWasDeleted", ("name", name));

    // File services
    public static string FsvListLabel => L("FsvListLabel");
    public static string FsvListName => NameOf(FsvListLabel);
    public static string FsvListDescription => L("FsvListDescription");
    public static string FsvColService => L("FsvColService");
    public static string FsvOn => L("FsvOn");
    public static string FsvOff => L("FsvOff");
    public static string FsvUnknown => L("FsvUnknown");
    public static string FsvName(FileService service) => service switch
    {
        FileService.Smb => L("FsvName.Smb"),
        FileService.Nfs => L("FsvName.Nfs"),
        FileService.Ftp => "FTP",
        _ => L("FsvName.Other"),
    };

    public static string FsvEnable => L("FsvEnable");
    public static string FsvDisable => L("FsvDisable");
    public static string FsvSettings => L("FsvSettings");
    public static string FsvSettingsName => NameOf(FsvSettings);
    public static string FsvSummary(int on, int count) => L("FsvSummary", ("on", on), ("count", count));
    public static string FsvDisableTitle => L("FsvDisableTitle");
    public static string FsvDisableSmbWarning => L("FsvDisableSmbWarning");
    public static string FsvDisableWarning => L("FsvDisableWarning");
    public static string FsvWasEnabled(string name) => L("FsvWasEnabled", ("name", name));
    public static string FsvWasDisabled(string name) => L("FsvWasDisabled", ("name", name));
    public static string FsvFailedFor(string name, string reason) => L("FsvFailedFor", ("name", name), ("reason", reason));

    // SMB
    public static string SmbTitle => L("SmbTitle");
    public static string SmbLoadFailed(string reason) => L("SmbLoadFailed", ("reason", reason));
    public static string SmbEnable => L("SmbEnable");
    public static string SmbEnableName => Plain(SmbEnable);
    public static string SmbEnableHint => L("SmbEnableHint");
    public static string SmbWorkgroupLabel => L("SmbWorkgroupLabel");
    public static string SmbWorkgroupName => NameOf(SmbWorkgroupLabel);
    public static string SmbWorkgroupEmpty => L("SmbWorkgroupEmpty");
    public static string SmbDenyPrevious => L("SmbDenyPrevious");
    public static string SmbDenyPreviousName => Plain(SmbDenyPrevious);
    public static string SmbDenyPreviousHint => L("SmbDenyPreviousHint");
    public static string SmbHideUnauthorized => L("SmbHideUnauthorized");
    public static string SmbHideUnauthorizedName => Plain(SmbHideUnauthorized);
    public static string SmbLogTransfers => L("SmbLogTransfers");
    public static string SmbLogTransfersName => Plain(SmbLogTransfers);
    public static string SmbAdvanced => L("SmbAdvanced");
    public static string SmbAdvancedName => NameOf(SmbAdvanced);
    public static string SmbAdvancedHint => L("SmbAdvancedHint");
    public static string SmbApply => L("SmbApply");
    public static string SmbApplyName => Plain(SmbApply);
    public static string SmbNoChange => L("SmbNoChange");
    public static string SmbApplied => L("SmbApplied");
    public static string SmbAdvancedTitle => L("SmbAdvancedTitle");
    public static string SmbAdvancedSave => L("SmbAdvancedSave");
    public static string SmbAdvancedSaveName => Plain(SmbAdvancedSave);
    public static string SmbMinLabel => L("SmbMinLabel");
    public static string SmbMinName => NameOf(SmbMinLabel);
    public static string SmbMaxLabel => L("SmbMaxLabel");
    public static string SmbMaxName => NameOf(SmbMaxLabel);
    public static string SmbProto1 => "SMB1";
    public static string SmbProto2 => "SMB2";
    public static string SmbProto2Mtu => L("SmbProto2Mtu");
    public static string SmbProto3 => "SMB3";
    public static string SmbEncLabel => L("SmbEncLabel");
    public static string SmbEncName => NameOf(SmbEncLabel);
    public static string SmbEncDisabled => L("SmbEncDisabled");
    public static string SmbEncClient => L("SmbEncClient");
    public static string SmbEncForced => L("SmbEncForced");
    public static string SmbSignLabel => L("SmbSignLabel");
    public static string SmbSignName => NameOf(SmbSignLabel);
    public static string SmbSignSmb1 => L("SmbSignSmb1");
    public static string SmbSignClient => L("SmbSignClient");
    public static string SmbSignForced => L("SmbSignForced");
    public static string SmbWinsLabel => L("SmbWinsLabel");
    public static string SmbWinsName => NameOf(SmbWinsLabel);
    public static string SmbForceEncMessage => L("SmbForceEncMessage");

    public static string SmbFlagLabel(string key) => key switch
    {
        "enable_op_lock" => L("SmbFlagLabel.enable_op_lock"),
        "enable_smb2_leases" => L("SmbFlagLabel.enable_smb2_leases"),
        "enable_smb3_directory_leasing" => L("SmbFlagLabel.enable_smb3_directory_leasing"),
        "enable_durable_handles" => L("SmbFlagLabel.enable_durable_handles"),
        "enable_syno_catia" => L("SmbFlagLabel.enable_syno_catia"),
        "enable_fruit_locking" => L("SmbFlagLabel.enable_fruit_locking"),
        "enable_local_master_browser" => L("SmbFlagLabel.enable_local_master_browser"),
        "enable_synotify" => L("SmbFlagLabel.enable_synotify"),
        "enable_dirsort" => L("SmbFlagLabel.enable_dirsort"),
        "syno_wildcard_search" => L("SmbFlagLabel.syno_wildcard_search"),
        "enable_symlink" => L("SmbFlagLabel.enable_symlink"),
        "enable_widelink" => L("SmbFlagLabel.enable_widelink"),
        "enable_mask" => L("SmbFlagLabel.enable_mask"),
        "enable_aio_read" => L("SmbFlagLabel.enable_aio_read"),
        "enable_multichannel" => L("SmbFlagLabel.enable_multichannel"),
        "disable_strict_allocate" => L("SmbFlagLabel.disable_strict_allocate"),
        "enable_strict_sync" => L("SmbFlagLabel.enable_strict_sync"),
        "enable_perf_chart" => L("SmbFlagLabel.enable_perf_chart"),
        "enable_ntlmv1_auth" => L("SmbFlagLabel.enable_ntlmv1_auth"),
        "enable_reset_on_zero_vc" => L("SmbFlagLabel.enable_reset_on_zero_vc"),
        _ => L("SmbFlagLabel.Other"),
    };

    public static string SmbFlagHint(string key) => key switch
    {
        "enable_op_lock" => L("SmbFlagHint.enable_op_lock"),
        "enable_widelink" => L("SmbFlagHint.enable_widelink"),
        "enable_local_master_browser" => L("SmbFlagHint.enable_local_master_browser"),
        "enable_ntlmv1_auth" => L("SmbFlagHint.enable_ntlmv1_auth"),
        "enable_mask" => L("SmbFlagHint.enable_mask"),
        "enable_fruit_locking" => L("SmbFlagHint.enable_fruit_locking"),
        _ => string.Empty,
    };

    // Logs
    public static string LogsKindLabel => L("LogsKindLabel");
    public static string LogsKindName => NameOf(LogsKindLabel);
    public static string LogsKindTitle(string kind) => kind switch
    {
        "system" => L("LogsKindTitle.system"),
        "connection" => L("LogsKindTitle.connection"),
        "afp" => "AFP",
        "cifs" => "SMB",
        "filestation" => "File Station",
        "ftp" => "FTP",
        "tftp" => "TFTP",
        "webdav" => "WebDAV",
        _ => kind,
    };

    public static string LogsKeywordLabel => L("LogsKeywordLabel");
    public static string LogsKeywordName => NameOf(LogsKeywordLabel);
    public static string LogsKeywordDescription => L("LogsKeywordDescription");
    public static string LogsLevelLabel => L("LogsLevelLabel");
    public static string LogsLevelName => NameOf(LogsLevelLabel);
    public static string LogsLevelAll => L("LogsLevelAll");
    public static string LogsLevelError => L("LogsLevelError");
    public static string LogsLevelWarning => L("LogsLevelWarning");
    public static string LogsLevelInfo => L("LogsLevelInfo");
    public static string LogsLevelErrorText => L("LogsLevelErrorText");
    public static string LogsLevelWarningText => L("LogsLevelWarningText");
    public static string LogsLevelUnknown => L("LogsLevelUnknown");
    public static string LogsListLabel => L("LogsListLabel");
    public static string LogsListName => NameOf(LogsListLabel);
    public static string LogsListDescription => L("LogsListDescription");
    public static string LogsColTime => L("LogsColTime");
    public static string LogsColLevel => L("LogsColLevel");
    public static string LogsColCategory => L("LogsColCategory");
    public static string LogsColEvent => L("LogsColEvent");
    public static string LogsColOperation => L("LogsColOperation");
    public static string LogsColSize => L("LogsColSize");
    public static string LogsFolder => L("LogsFolder");
    public static string LogsCatSystem => L("LogsCatSystem");
    public static string LogsCatConnection => L("LogsCatConnection");
    public static string LogsCatTransfer => L("LogsCatTransfer");
    public static string LogsOpRead => L("LogsOpRead");
    public static string LogsOpWrite => L("LogsOpWrite");
    public static string LogsOpDelete => L("LogsOpDelete");
    public static string LogsOpRename => L("LogsOpRename");
    public static string LogsOpMove => L("LogsOpMove");
    public static string LogsOpCopy => L("LogsOpCopy");
    public static string LogsOpCreate => L("LogsOpCreate");
    public static string LogsOpMkdir => L("LogsOpMkdir");
    public static string LogsSearch => L("LogsSearch");
    public static string LogsSearchName => Plain(LogsSearch);
    public static string LogsMore => L("LogsMore");
    public static string LogsMoreName => Plain(LogsMore);
    public static string LogsMoreDescription => L("LogsMoreDescription");
    public static string LogsExport => L("LogsExport");
    public static string LogsExportName => NameOf(LogsExport);
    public static string LogsExportDescription => L("LogsExportDescription");
    public static string LogsExportTitle => L("LogsExportTitle");
    public static string LogsExportFilter => L("LogsExportFilter");
    public static string LogsExporting => L("LogsExporting");
    public static string LogsExported(string file) => L("LogsExported", ("file", file));
    public static string LogsExportFailed(string reason) => L("LogsExportFailed", ("reason", reason));
    public static string LogsLoading(string kind) => L("LogsLoading", ("kind", kind));
    public static string LogsSummary(int n, int errors, int warnings) => L("LogsSummary", ("n", n), ("errors", errors), ("warnings", warnings));
    public static string LogsSummaryTruncated(int n, int total, int errors, int warnings) => L("LogsSummaryTruncated", ("n", n), ("total", total), ("errors", errors), ("warnings", warnings));
    public static string LogsSummaryTransfer(int n) => L("LogsSummaryTransfer", ("n", n));
    public static string LogsSummaryTransferTruncated(int n, int total) => L("LogsSummaryTransferTruncated", ("n", n), ("total", total));

    // IP blocking
    public static string BlockListLabel => L("BlockListLabel");
    public static string BlockListName => NameOf(BlockListLabel);
    public static string BlockListDescription => L("BlockListDescription");
    public static string BlockColAddress => L("BlockColAddress");
    public static string BlockColBlockedOn => L("BlockColBlockedOn");
    public static string BlockColExpiration => L("BlockColExpiration");
    public static string BlockPermanent => L("BlockPermanent");
    public static string BlockUnknownLocation => L("BlockUnknownLocation");
    public static string BlockEmpty => L("BlockEmpty");
    public static string BlockCount(int n) => L("BlockCount", ("n", n));
    public static string BlockAdd => L("BlockAdd");
    public static string BlockAddName => NameOf(BlockAdd);
    public static string BlockRemove => L("BlockRemove");
    public static string BlockRemoveName => Plain(BlockRemove);
    public static string BlockAddTitle => L("BlockAddTitle");
    public static string BlockFieldAddress => L("BlockFieldAddress");
    public static string BlockFieldAddressName => NameOf(BlockFieldAddress);
    public static string BlockFieldDays => L("BlockFieldDays");
    public static string BlockFieldDaysName => NameOf(BlockFieldDays);
    public static string BlockAddConfirm => L("BlockAddConfirm");
    public static string BlockAddConfirmName => Plain(BlockAddConfirm);
    public static string BlockInvalidAddress => L("BlockInvalidAddress");
    public static string BlockAdded(string address) => L("BlockAdded", ("address", address));
    public static string BlockRemoveTitle(string what, int n) => n == 1 ? L("BlockRemoveTitle.1", ("what", what)) : L("BlockRemoveTitle.2", ("n", n));
    public static string BlockRemoveConfirm => L("BlockRemoveConfirm");
    public static string BlockRemoved(int n) => L("BlockRemoved", ("n", n));
    public static string BlockRemoveFailed(string reason) => L("BlockRemoveFailed", ("reason", reason));

    // DSM update
    public static string UpdWarning => L("UpdWarning");
    public static string UpdInfoLabel => L("UpdInfoLabel");
    public static string UpdInfoName => NameOf(UpdInfoLabel);
    public static string UpdModelVersion(string model, string version) => L("UpdModelVersion", ("model", model), ("version", version));
    public static string UpdOnlineAvailable(string version) => L("UpdOnlineAvailable", ("version", version));
    public static string UpdOnlineNone => L("UpdOnlineNone");
    public static string UpdOnlineUnsupported => L("UpdOnlineUnsupported");
    public static string UpdOnlineFailed(string reason) => L("UpdOnlineFailed", ("reason", reason));
    public static string UpdOnlineUnreachable(string reason) => L("UpdOnlineUnreachable", ("reason", reason));
    public static string UpdOnlineDownloadUnavailable => L("UpdOnlineDownloadUnavailable");
    public static string UpdOnlineStagedNote => L("UpdOnlineStagedNote");
    public static string UpdFileLabel => L("UpdFileLabel");
    public static string UpdFileName => NameOf(UpdFileLabel);
    public static string UpdNoFile => L("UpdNoFile");
    public static string UpdProgressLabel => L("UpdProgressLabel");
    public static string UpdProgressName => NameOf(UpdProgressLabel);
    public static string UpdCheck => L("UpdCheck");
    public static string UpdCheckName => Plain(UpdCheck);
    public static string UpdDownload => L("UpdDownload");
    public static string UpdDownloadName => Plain(UpdDownload);
    public static string UpdDownloadDescription => L("UpdDownloadDescription");
    public static string UpdChoose => L("UpdChoose");
    public static string UpdChooseName => NameOf(UpdChoose);
    public static string UpdChooseTitle => L("UpdChooseTitle");
    public static string UpdChooseFilter => L("UpdChooseFilter");
    public static string UpdNotPat => L("UpdNotPat");
    public static string UpdUpload => L("UpdUpload");
    public static string UpdUploadName => Plain(UpdUpload);
    public static string UpdUploadFailed(string reason) => L("UpdUploadFailed", ("reason", reason));
    public static string UpdInstall => L("UpdInstall");
    public static string UpdInstallName => NameOf(UpdInstall);
    public static string UpdInstallDescription => L("UpdInstallDescription");
    public static string UpdCancel => L("UpdCancel");
    public static string UpdCancelName => Plain(UpdCancel);
    public static string UpdStageNoFile => L("UpdStageNoFile");
    public static string UpdStageOnlineReady => L("UpdStageOnlineReady");
    public static string UpdStageFileReady(string file) => L("UpdStageFileReady", ("file", file));
    public static string UpdStageChecking => L("UpdStageChecking");
    public static string UpdStageDownloading => L("UpdStageDownloading");
    public static string UpdStageDownloadingPercent(int p) => L("UpdStageDownloadingPercent", ("percent", p));
    public static string UpdStageUploading => L("UpdStageUploading");
    public static string UpdStageUploadingPercent(int p) => L("UpdStageUploadingPercent", ("percent", p));
    public static string UpdStagePreChecking => L("UpdStagePreChecking");
    public static string UpdStageAccepted => L("UpdStageAccepted");
    public static string UpdConfirmTitle => L("UpdConfirmTitle");
    public static string UpdConfirmLabel => L("UpdConfirmLabel");
    public static string UpdConfirmName => NameOf(UpdConfirmLabel);
    public static string UpdConfirmCheck => L("UpdConfirmCheck");
    public static string UpdConfirmCheckName => Plain(UpdConfirmCheck);
    public static string UpdConfirmNeedCheck => L("UpdConfirmNeedCheck");
    public static string UpdConfirmInstall => L("UpdConfirmInstall");
    public static string UpdConfirmInstallName => Plain(UpdConfirmInstall);
}
