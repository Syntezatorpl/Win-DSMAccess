using DsmAccess.Core.Common;
using DsmAccess.Core.DownloadStation;
using DsmAccess.Core.Surveillance;
using DsmAccess.Core.VirtualMachines;

namespace DsmAccess.WinForms;

/// <summary>Strings shared by the application modules plus Download Station, Virtual Machine Manager and Surveillance Station.</summary>
internal static partial class Strings
{
    // ---- shared
    public static string ApAutoOn => L("ApAutoOn");
    public static string ApAutoOff => L("ApAutoOff");
    public static string ApNothingSelected => L("ApNothingSelected");
    /// <summary>The search box filters the list already read from the NAS, nothing else (the filter scope is named).</summary>
    public static string ApSearchLabel(string what) => L("ApSearchLabel", ("what", what));
    public static string ApUnknown => L("ApUnknown");

    /// <summary>A refresh failed while earlier data is still shown: the data is labelled with its read time, never presented as current.</summary>
    public static string ApStaleData(DateTimeOffset readAt, string reason) => L("ApStaleData", ("reason", reason), ("readAt", Formatters.Date(readAt.LocalDateTime)));

    public static string ApPausedSince(DateTimeOffset readAt) => L("ApPausedSince", ("readAt", Formatters.Date(readAt.LocalDateTime)));

    /// <summary>What the list does not show (empty when the NAS confirmed the whole list).</summary>
    public static string ApCompleteness(ListCompleteness completeness, int shown, long? total, int cap) => completeness switch
    {
        ListCompleteness.Incomplete when total is { } t && t > shown => L("ApCompleteness.Incomplete", ("shown", shown), ("total", t)),
        ListCompleteness.Incomplete => L("ApCompleteness.Incomplete_2", ("shown", shown), ("cap", cap)),
        ListCompleteness.Unconfirmed => L("ApCompleteness.Unconfirmed"),
        _ => string.Empty,
    };

    /// <summary>The filter's effect, named only while a filter is typed.</summary>
    public static string ApFilterScope(string query, int shown, int loaded) => query.Length == 0
        ? string.Empty
        : L("ApFilterScope", ("query", query), ("shown", shown), ("loaded", loaded));
    public static string ApUnnamed => L("ApUnnamed");
    public static string ApYes => L("ApYes");
    public static string ApNo => L("ApNo");
    public static string ApCancelButton => L("ApCancelButton");
    public static string ApCancelButtonName => Plain(ApCancelButton);
    public static string ApClosePreview => L("ApClosePreview");
    public static string ApClosePreviewName => Plain(ApClosePreview);
    public static string ApSave => L("ApSave");
    public static string ApSaveName => Plain(ApSave);
    public static string ApCreate => L("ApCreate");
    public static string ApCreateName => Plain(ApCreate);

    // ---- Download Station
    public static string DsTitle => "Download Station";
    public static string DsLoading => L("DsLoading");
    public static string DsSearchName => L("DsSearchName");
    public static string DsSearchWhat => L("DsSearchWhat");
    public static string DsListLabel => L("DsListLabel");
    public static string DsListName => NameOf(DsListLabel);
    public static string DsListDescription => L("DsListDescription");
    public static string DsColName => L("DsColName");
    public static string DsColState => L("DsColState");
    public static string DsColProgress => L("DsColProgress");
    public static string DsColSize => L("DsColSize");
    public static string DsColDownRate => L("DsColDownRate");
    public static string DsColUpRate => L("DsColUpRate");
    public static string DsColDestination => L("DsColDestination");
    public static string DsAdd => L("DsAdd");
    public static string DsAddName => NameOf(DsAdd);
    public static string DsAddTorrent => L("DsAddTorrent");
    public static string DsAddTorrentName => NameOf(DsAddTorrent);
    public static string DsPause => L("DsPause");
    public static string DsPauseName => Plain(DsPause);
    public static string DsResume => L("DsResume");
    public static string DsResumeName => Plain(DsResume);
    public static string DsDelete => L("DsDelete");
    public static string DsDeleteName => NameOf(DsDelete);
    public static string DsAddTitle => L("DsAddTitle");
    public static string DsAddressLabel => L("DsAddressLabel");
    public static string DsAddressName => NameOf(DsAddressLabel);
    public static string DsAddressHint => L("DsAddressHint");
    public static string DsDestinationLabel => L("DsDestinationLabel");
    public static string DsDestinationName => NameOf(DsDestinationLabel);
    public static string DsDestinationHint => L("DsDestinationHint");
    public static string DsNeedAddress => L("DsNeedAddress");
    public static string DsAddOk => L("DsAddOk");
    public static string DsAddOkName => Plain(DsAddOk);
    public static string DsTorrentTitle => L("DsTorrentTitle");
    public static string DsTorrentFilter => L("DsTorrentFilter");
    public static string DsAdded => L("DsAdded");
    public static string DsTorrentAdded(string file) => L("DsTorrentAdded", ("file", file));
    public static string DsPaused(int n) => L("DsPaused", ("n", n));
    public static string DsResumed(int n) => L("DsResumed", ("n", n));
    public static string DsRemoved(int n) => L("DsRemoved", ("n", n));
    public static string DsDeleteTitle => L("DsDeleteTitle");
    public static string DsDeleteMessage(int n) => L("DsDeleteMessage", ("n", n));
    public static string DsDeleteAction => L("DsDeleteAction");
    public static string DsDeleteForceAction => L("DsDeleteForceAction"); // U is "Usuń", C is "Cancel"
    public static string DsSummary(int total, int active) => L("DsSummary", ("total", total), ("active", active));
    public static string DsNoDownloads => L("DsNoDownloads");
    public static string DsSpeeds(string down, string up) => L("DsSpeeds", ("down", down), ("up", up));

    public static string DsStatus(string raw) => raw switch
    {
        "waiting" => L("DsStatus.waiting"),
        "downloading" => L("DsStatus.downloading"),
        "paused" => L("DsStatus.paused"),
        "finishing" => L("DsStatus.finishing"),
        "finished" => L("DsStatus.finished"),
        "hash_checking" => L("DsStatus.hash_checking"),
        "seeding" => L("DsStatus.seeding"),
        "filehosting_waiting" => L("DsStatus.filehosting_waiting"),
        "extracting" => L("DsStatus.extracting"),
        "error" => L("DsStatus.error"),
        _ => L("DsStatus.Other"),
    };

    /// <summary>"downloaded of size"; an amount DSM did not report is "unknown", never 0.</summary>
    public static string DsSize(DownloadTask t)
    {
        var done = t.Downloaded is { } d ? FormatSize(d) : ApUnknown;
        return t.Size is > 0 and var size ? L("DsSize", ("done", done), ("size", FormatSize(size))) : done;
    }

    /// <summary>A transfer rate: "unknown" when DSM did not report it, a dash for 0 (the macOS display), else the rate.</summary>
    public static string DsRate(long? bytesPerSecond) => bytesPerSecond switch
    {
        null => L("DsRate"), // "szybkość" is feminine in Polish
        0 => Formatters.Dash,
        var rate => Formatters.BinaryRate(rate),
    };

    // ---- Virtual Machine Manager
    public static string VmTitle => L("VmTitle");
    public static string VmLoading => L("VmLoading");
    public static string VmSearchName => L("VmSearchName");
    public static string VmSearchWhat => L("VmSearchWhat");
    public static string VmListLabel => L("VmListLabel");
    public static string VmListName => NameOf(VmListLabel);
    public static string VmListDescription => L("VmListDescription");
    public static string VmColName => L("VmColName");
    public static string VmColState => L("VmColState");
    public static string VmColCpu => L("VmColCpu");
    public static string VmColMemory => L("VmColMemory");
    public static string VmColIp => L("VmColIp");
    public static string VmColStorage => L("VmColStorage");
    public static string VmColAutoStart => L("VmColAutoStart");
    public static string VmColDescription => L("VmColDescription");
    public static string VmStart => L("VmStart");
    public static string VmStartName => Plain(VmStart);
    public static string VmShutdown => L("VmShutdown");
    public static string VmShutdownName => Plain(VmShutdown);
    public static string VmForceOff => L("VmForceOff");
    public static string VmForceOffName => NameOf(VmForceOff);
    public static string VmRestart => L("VmRestart");
    public static string VmRestartName => Plain(VmRestart);
    public static string VmRestartDescription => L("VmRestartDescription");
    public static string VmInfo => L("VmInfo");
    public static string VmInfoName => NameOf(VmInfo);
    public static string VmForceTitle => L("VmForceTitle");
    public static string VmForceMessage(string name) => L("VmForceMessage", ("name", name));
    public static string VmForceAction(string name) => L("VmForceAction", ("name", name));
    public static string VmStartRequested(string n) => L("VmStartRequested", ("n", n));
    public static string VmShutdownRequested(string n) => L("VmShutdownRequested", ("n", n));
    public static string VmForceRequested(string n) => L("VmForceRequested", ("n", n));
    public static string VmRestarted(string n) => L("VmRestarted", ("n", n));
    public static string VmRestartTimeout(string n) => L("VmRestartTimeout", ("n", n));
    public static string VmSummary(int total, int running) => L("VmSummary", ("total", total), ("running", running));
    public static string VmListRefused => L("VmListRefused");
    public static string VmNoMachines => L("VmNoMachines");
    public static string VmInfoTitle(string name) => L("VmInfoTitle", ("name", name));
    public static string VmInfoLabel => L("VmInfoLabel");

    public static string VmStatus(string raw) => raw switch
    {
        "running" => L("VmStatus.running"),
        "shutdown" => L("VmStatus.shutdown"),
        "booting" => L("VmStatus.booting"),
        "shutting_down" => L("VmStatus.shutting_down"),
        "inaccessible" => L("VmStatus.inaccessible"),
        "moving" => L("VmStatus.moving"),
        "stor_migrating" => L("VmStatus.stor_migrating"),
        "creating" => L("VmStatus.creating"),
        "importing" => L("VmStatus.importing"),
        "preparing" => L("VmStatus.preparing"),
        "ha_standby" => L("VmStatus.ha_standby"),
        "crashed" => L("VmStatus.crashed"),
        _ => L("VmStatus.Other"),
    };

    public static string VmDetails(VirtualMachine v)
    {
        var lines = new List<string>
        {
            L("VmDetails.1", ("name", v.Name)),
            L("VmDetails.2", ("status", VmStatus(v.Status))),
        };
        if (!string.IsNullOrWhiteSpace(v.Description))
        {
            lines.Add(L("VmDetails.3", ("description", v.Description)));
        }

        lines.Add(L("VmDetails.4", ("autoStart", (v.AutoRun ? ApYes : ApNo))));
        lines.Add(L("VmDetails.5", ("processors", Formatters.OrDash(v.VCpuCount > 0 ? v.VCpuCount.ToString() : null))));
        lines.Add(L("VmDetails.6", ("memory", Formatters.BinaryBytes(v.MemoryBytes))));
        lines.Add(L("VmDetails.7", ("ipAddress", Formatters.OrDash(v.IpAddress))));
        lines.Add(L("VmDetails.8", ("storageName", Formatters.OrDash(v.StorageName))));
        lines.Add(L("VmDetails.9", ("disksCount", v.Disks.Count)));
        lines.Add(L("VmDetails.10", ("interfacesCount", v.Interfaces.Count)));
        for (var i = 0; i < v.Disks.Count; i++)
        {
            var d = v.Disks[i];
            var size = d.SizeBytes is { } b ? FormatSize(b) : L("VmDetails.11");
            var diskName = d.Name ?? L("VmDetails.12", ("number", i + 1));
            lines.Add(L("VmDetails.13", ("diskName", diskName), ("size", size)));
        }

        for (var i = 0; i < v.Interfaces.Count; i++)
        {
            var n = v.Interfaces[i];
            var interfaceName = n.NetworkName ?? L("VmDetails.14", ("number", i + 1));
            var mac = n.Mac ?? L("VmDetails.15");
            lines.Add(L("VmDetails.16", ("interfaceName", interfaceName), ("mac", mac)));
        }

        return string.Join("\r\n", lines);
    }

    // ---- Surveillance Station
    public static string SvTitle => "Surveillance Station";
    public static string SvLoading => L("SvLoading");
    public static string SvSearchName => L("SvSearchName");
    public static string SvSearchWhat => L("SvSearchWhat");
    public static string SvListLabel => L("SvListLabel");
    public static string SvListName => NameOf(SvListLabel);
    public static string SvListDescription => L("SvListDescription");
    public static string SvColName => L("SvColName");
    public static string SvColState => L("SvColState");
    public static string SvColRecording => L("SvColRecording");
    public static string SvColEnabled => L("SvColEnabled");
    public static string SvColAddress => L("SvColAddress");
    public static string SvColVendor => L("SvColVendor");
    public static string SvColModel => L("SvColModel");
    public static string SvColResolution => L("SvColResolution");
    public static string SvColCodec => L("SvColCodec");
    public static string SvEnable => L("SvEnable");
    public static string SvEnableName => Plain(SvEnable);
    public static string SvDisable => L("SvDisable");
    public static string SvDisableName => NameOf(SvDisable);
    public static string SvStartRec => L("SvStartRec");
    public static string SvStartRecName => Plain(SvStartRec);
    public static string SvStopRec => L("SvStopRec");
    public static string SvStopRecName => Plain(SvStopRec);
    public static string SvSnapshot => L("SvSnapshot");
    public static string SvSnapshotName => NameOf(SvSnapshot);
    public static string SvDisableTitle => L("SvDisableTitle");
    public static string SvDisableMessage(int n) => L("SvDisableMessage", ("n", n));
    public static string SvDisableAction => L("SvDisableAction");
    public static string SvEnabledOk(int n) => L("SvEnabledOk", ("n", n));
    public static string SvDisabledOk(int n) => L("SvDisabledOk", ("n", n));
    public static string SvRecStarted(string n) => L("SvRecStarted", ("n", n));
    public static string SvRecStopped(string n) => L("SvRecStopped", ("n", n));
    public static string SvSummary(int total, int available) => L("SvSummary", ("total", total), ("available", available));
    public static string SvNoCameras => L("SvNoCameras");
    public static string SvRecordingUnknown => L("SvRecordingUnknown");
    public static string SvRecordingOn => L("SvRecordingOn");
    public static string SvRecordingOff => L("SvRecordingOff");

    public static string SvStatus(int code) => code switch
    {
        1 => L("SvStatus.1"),
        2 => L("SvStatus.2"),
        3 => L("SvStatus.3"),
        4 => L("SvStatus.4"),
        5 => L("SvStatus.5"),
        6 => L("SvStatus.6"),
        7 => L("SvStatus.7"),
        8 => L("SvStatus.8"),
        9 => L("SvStatus.9"),
        10 => L("SvStatus.10"),
        11 => L("SvStatus.11"),
        13 => L("SvStatus.13"),
        14 => L("SvStatus.14"),
        15 => L("SvStatus.15"),
        16 => L("SvStatus.16"),
        17 => L("SvStatus.17"),
        18 => L("SvStatus.18"),
        _ => L("SvStatus.Other"),
    };

    public static string SvSnapshotTitle(string name) => L("SvSnapshotTitle", ("name", name));
    public static string SvSnapshotImageName(string name) => L("SvSnapshotImageName", ("name", name));
    public static string SvSnapshotInfoLabel => L("SvSnapshotInfoLabel");
    public static string SvSnapshotInfoName => NameOf(SvSnapshotInfoLabel);
    public static string SvSnapshotLoading => L("SvSnapshotLoading");
    public static string SvSnapshotLoaded(string n) => L("SvSnapshotLoaded", ("n", n));
    public static string SvSnapshotFailed(string r) => L("SvSnapshotFailed", ("reason", r));
    public static string SvSnapshotNone => L("SvSnapshotNone");
    public static string SvSnapshotRefresh => L("SvSnapshotRefresh");
    public static string SvSnapshotRefreshName => Plain(SvSnapshotRefresh);
    public static string SvSnapshotSave => L("SvSnapshotSave");
    public static string SvSnapshotSaveName => NameOf(SvSnapshotSave);
    public static string SvSaveFilter => L("SvSaveFilter");
    public static string SvSaved(string path) => L("SvSaved", ("path", path));

    public static string SvDetails(SurveillanceCamera c)
    {
        var lines = new List<string>
        {
            L("SvDetails.1", ("name", c.Name)),
            L("SvDetails.2", ("status", SvStatus(c.Status))),
            L("SvDetails.3", ("enabled", (c.Enabled ? ApYes : ApNo))),
            L("SvDetails.4", ("recording", Recording(c))),
        };
        if (c.AddressWithPort is { } a)
        {
            lines.Add(L("SvDetails.5", ("address", a)));
        }

        if (c.Vendor is { } v)
        {
            lines.Add(L("SvDetails.6", ("vendor", v)));
        }

        if (c.Model is { } m)
        {
            lines.Add(L("SvDetails.Model", ("model", m)));
        }

        if (c.Resolution is { } r)
        {
            lines.Add(L("SvDetails.7", ("resolution", r)));
        }

        if (c.FramesPerSecond is { } f)
        {
            lines.Add(L("SvDetails.8", ("fps", f)));
        }

        if (SurveillanceCamera.CodecName(c.VideoCodec) is { } codec)
        {
            lines.Add(L("SvDetails.9", ("codec", codec)));
        }

        return string.Join("\r\n", lines);
    }

    public static string Recording(SurveillanceCamera c) => c.Recording is { } r ? r ? SvRecordingOn : SvRecordingOff : SvRecordingUnknown;
}
