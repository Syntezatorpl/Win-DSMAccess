using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.UsbCopy;

public static class UsbCopyTypes
{
    public const string ImportGeneral = "import_general";
    public const string ExportGeneral = "export_general";
    public const string ImportPhoto = "import_photo";

    public static readonly string[] All = [ImportGeneral, ExportGeneral, ImportPhoto];

    /// <summary>True for every type except export_general.</summary>
    public static bool IsImport(string type) => type != ExportGeneral;
}

public static class UsbCopyStrategies
{
    public const string Versioning = "versioning";
    public const string Mirror = "mirror";
    public const string Incremental = "incremental";

    public static readonly string[] All = [Versioning, Mirror, Incremental];
}

public static class UsbCopyStatuses
{
    public static readonly string[] Known =
        ["initial", "successful", "failed", "waiting", "copying", "disabled", "unmounted", "shareUnavailable", "shareDeleted", "canceling", "na"];
}

/// <summary>One USB Copy task. Optional fields are nullable and read leniently.</summary>
public sealed record UsbCopyTask(
    long Id,
    string Name,
    string Type,
    string SourcePath,
    string DestinationPath,
    string CopyStrategy,
    string Status,
    string? ConflictPolicy,
    long? ScheduleId,
    bool? RemoveSourceFile,
    bool? EjectWhenTaskDone,
    bool? RunWhenPlugIn,
    bool? NotKeepDirectoryStructure,
    int? MaxVersionCount,
    bool? EnableRotation,
    string? RotationPolicy,
    bool? SmartCreateDateDirectory,
    bool? RenamePhotoVideo,
    bool? IsUsbMounted,
    bool? IsDsMounted,
    bool? IsTaskRunnable,
    bool? IsDefaultTask,
    long? ErrorCode,
    DateTimeOffset? LatestFinishTime,
    string? NextRunTime,
    IReadOnlyList<string>? UnsupportedFields = null)
{
    /// <summary>Rotation policies the task editor knows (it writes one of them back).</summary>
    public static readonly string[] KnownRotationPolicies = ["oldest_version", "smart_recycle"];

    /// <summary>Conflict policies the task editor knows (it writes one of them back).</summary>
    public static readonly string[] KnownConflictPolicies = ["rename", "overwrite"];

    /// <summary>
    /// Fields that the settings editor or the trigger would write back (<c>set_setting</c>, <c>set_trigger_time</c>) but that DSM sent in a
    /// form this program cannot represent: present and not a readable boolean, a version count outside 1..65535, a policy word it does not
    /// know. An absent field is not listed; it keeps the documented default.
    /// </summary>
    public IReadOnlyList<string> Unsupported => UnsupportedFields ?? [];

    /// <summary>
    /// The first reason why the settings editor must not write this task back, or null: an unknown direction (<c>type</c>) or copy mode
    /// (<c>copy_strategy</c>), or any <see cref="Unsupported"/> field. Writing such a task back would turn an unknown direction
    /// into an export, an unknown mode into versioning and unknown policies into the first choice.
    /// </summary>
    public string? EditBlocker =>
        !UsbCopyTypes.All.Contains(Type) ? "type"
        : !UsbCopyStrategies.All.Contains(CopyStrategy) ? "copy_strategy"
        : Unsupported.Count > 0 ? Unsupported[0]
        : null;

    /// <summary>Throws a decoding error naming <see cref="EditBlocker"/> when the task cannot be edited without changing what DSM reported.</summary>
    public void RequireEditable()
    {
        if (EditBlocker is { } field)
        {
            throw new DsmException(DsmErrorKind.Decoding, $"The USB Copy task field \"{field}\" has a value this program cannot write back.") { Detail = field };
        }
    }

    public bool IsActive => Status is "waiting" or "copying" or "canceling";

    public bool CanCancel => Status is "waiting" or "copying";

    public bool CanRun => Status is "initial" or "successful" || Status == "failed" && IsTaskRunnable == true;

    public bool CanEnable => Status == "disabled";

    /// <summary>Only the built-in default task can be disabled, and only while its status is known and not disabled / cancelling / na.</summary>
    public bool CanDisable => IsDefaultTask == true && UsbCopyStatuses.Known.Contains(Status) && Status is not ("disabled" or "canceling" or "na");


    /// <summary>Only non-default tasks can be deleted.</summary>
    public bool CanDelete => IsDefaultTask == false && Status is not ("canceling" or "na");

    /// <summary>
    /// Mirror and delete-source tasks remove files, so running them needs a confirmation. A copy mode this program does not know, or a
    /// delete-source flag DSM sent unreadably, may remove files too: unknown is not "safe".
    /// </summary>
    public bool RunIsHighImpact => CopyStrategy == UsbCopyStrategies.Mirror || !UsbCopyStrategies.All.Contains(CopyStrategy)
        || RemoveSourceFile == true || Unsupported.Contains("remove_src_file");

    internal static UsbCopyTask? Parse(JsonElement e)
    {
        if (Flex.Long(e, "id") is not { } id || Flex.String(e, "name") is not { } name || Flex.String(e, "type") is not { } type
            || Flex.String(e, "source_path") is not { } source || Flex.String(e, "destination_path") is not { } destination
            || Flex.String(e, "copy_strategy") is not { } strategy || Flex.String(e, "status") is not { } status)
        {
            return null;
        }

        return new UsbCopyTask(
            id, name, type, source, destination, strategy, status,
            Flex.String(e, "conflict_policy"), Flex.Long(e, "schedule_id"), Flex.Bool(e, "remove_src_file"), Flex.Bool(e, "eject_when_task_done"),
            Flex.Bool(e, "run_when_plug_in"), Flex.Bool(e, "not_keep_dir_structure"), Flex.NonNegativeInt(e, "max_version_count"),
            Flex.Bool(e, "enable_rotation"), Flex.String(e, "rotation_policy"), Flex.Bool(e, "smart_create_date_dir"), Flex.Bool(e, "rename_photo_video"),
            Flex.Bool(e, "is_usb_mounted"), Flex.Bool(e, "is_ds_mounted"), Flex.Bool(e, "is_task_runnable"), Flex.Bool(e, "is_default_task"),
            Flex.Long(e, "error_code"), Flex.UnixSeconds(e, "latest_finish_time"), Flex.String(e, "next_run_time"), UnsupportedOf(e));
    }

    /// <summary>Booleans that <c>set_setting</c> or <c>set_trigger_time</c> write back.</summary>
    private static readonly string[] WrittenFlags =
        ["remove_src_file", "eject_when_task_done", "run_when_plug_in", "not_keep_dir_structure", "enable_rotation", "smart_create_date_dir", "rename_photo_video"];

    private static List<string>? UnsupportedOf(JsonElement e)
    {
        bool Present(string name) => e.TryGetProperty(name, out var value) && value.ValueKind != JsonValueKind.Null;
        var result = WrittenFlags.Where(name => Present(name) && Flex.Bool(e, name) is null).ToList();
        // The editor shows the count (1..65535) only for versioning; for other modes it writes the reported value back unchanged.
        if ((Present("max_version_count") && Flex.NonNegativeInt(e, "max_version_count") is null)
            || (Flex.String(e, "copy_strategy") == UsbCopyStrategies.Versioning && Flex.NonNegativeInt(e, "max_version_count") is (< 1 or > 65535)))
        {
            result.Add("max_version_count");
        }

        if (Present("rotation_policy") && !KnownRotationPolicies.Contains(Flex.String(e, "rotation_policy")))
        {
            result.Add("rotation_policy");
        }

        if (Present("conflict_policy") && !KnownConflictPolicies.Contains(Flex.String(e, "conflict_policy")))
        {
            result.Add("conflict_policy");
        }

        return result.Count == 0 ? null : result;
    }
}

/// <summary>Schedule of a trigger (week days are 0 = Sunday, comma separated; the date is yyyy/MM/dd).</summary>
public sealed record UsbCopySchedule(int DateType, string WeekDay, string Date, int RepeatDate, int Hour, int Minute, int RepeatHour, int LastWorkHour)
{
    /// <summary>All week days, today's date and zero for the rest.</summary>
    public static UsbCopySchedule Default(DateTime? today = null) =>
        new(0, "0,1,2,3,4,5,6", (today ?? DateTime.Today).ToString("yyyy/MM/dd", CultureInfo.InvariantCulture), 0, 0, 0, 0, 0);

    public IReadOnlySet<int> Weekdays =>
        WeekDay.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(s => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? (int?)n : null)
            .OfType<int>().ToHashSet();

    public bool HasSelectedWeekday => Weekdays.Count > 0;

    /// <summary>Strict yyyy/MM/dd: 2026/02/31 is invalid.</summary>
    public bool HasValidReferenceDate =>
        DateTime.TryParseExact(Date, "yyyy/MM/dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>
    /// What is wrong with a schedule that is switched on: no weekday ("days") and a reference date that is not a real yyyy/MM/dd date
    /// ("date"). Hours and minutes are bounded by their controls and by <see cref="Parse"/>; no relation between the repeat fields is
    /// asserted because DSM's meaning of them is not measured.
    /// </summary>
    public IReadOnlyList<InputProblem> Problems()
    {
        var problems = new List<InputProblem>();
        if (!HasSelectedWeekday)
        {
            problems.Add(new InputProblem("days", InputIssue.ScheduleNoWeekday));
        }

        if (!HasValidReferenceDate)
        {
            problems.Add(new InputProblem("date", InputIssue.ScheduleDateInvalid));
        }

        return problems;
    }

    public UsbCopySchedule WithWeekdays(IEnumerable<int> days) => this with { WeekDay = string.Join(',', days.Distinct().OrderBy(d => d)) };

    public JsonObject ToJson() => new()
    {
        ["date_type"] = DateType,
        ["week_day"] = WeekDay,
        ["date"] = Date,
        ["repeat_date"] = RepeatDate,
        ["hour"] = Hour,
        ["minute"] = Minute,
        ["repeat_hour"] = RepeatHour,
        ["last_work_hour"] = LastWorkHour,
    };

    /// <summary>
    /// An absent field takes the documented default; a field that is present but not an exact integer in its range is a decoding error,
    /// because the schedule is written back whole on save and must not be wrapped or zeroed into a different time.
    /// </summary>
    internal static UsbCopySchedule Parse(JsonElement e)
    {
        int Field(string name, int fallback, int max)
        {
            if (!e.TryGetProperty(name, out var value) || value.ValueKind == JsonValueKind.Null)
            {
                return fallback;
            }

            return Flex.Int(e, name) is { } n && n >= 0 && n <= max
                ? n
                : throw new DsmException(DsmErrorKind.Decoding, $"Unreadable schedule value \"{name}\".") { Detail = name };
        }

        var d = Default();
        return new UsbCopySchedule(
            Field("date_type", d.DateType, int.MaxValue), Flex.String(e, "week_day") ?? d.WeekDay, Flex.String(e, "date") ?? d.Date,
            Field("repeat_date", 0, int.MaxValue), Field("hour", 0, 23), Field("minute", 0, 59),
            Field("repeat_hour", 0, int.MaxValue), Field("last_work_hour", 0, 23));
    }
}

public sealed record UsbCopyTrigger(bool RunWhenPlugIn, bool EjectWhenTaskDone, bool ScheduleEnabled, UsbCopySchedule Schedule)
{
    /// <summary>The findings of the schedule when it is switched on; a schedule that is off is not judged.</summary>
    public IReadOnlyList<InputProblem> Problems() => ScheduleEnabled ? Schedule.Problems() : [];

    public JsonObject ToJson() => new()
    {
        ["run_when_plug_in"] = RunWhenPlugIn,
        ["eject_when_task_done"] = EjectWhenTaskDone,
        ["schedule_enabled"] = ScheduleEnabled,
        ["schedule_content"] = Schedule.ToJson(),
    };
}

/// <summary>The editable task settings sent as <c>task_setting</c>. All fields are always present.</summary>
public sealed record UsbCopyTaskSettings(
    long Id,
    string Type,
    string Name,
    string SourcePath,
    string DestinationPath,
    string CopyStrategy,
    bool EnableRotation,
    string RotationPolicy,
    int MaxVersionCount,
    bool RemoveSourceFile,
    bool NotKeepDirectoryStructure,
    bool SmartCreateDateDirectory,
    bool RenamePhotoVideo,
    string ConflictPolicy)
{
    /// <summary>A photo import is forced to incremental, no rotation, flat structure, date folders, renamed files and "rename" on conflict.</summary>
    public UsbCopyTaskSettings NormalizedForApi() => Type != UsbCopyTypes.ImportPhoto
        ? this
        : this with
        {
            CopyStrategy = UsbCopyStrategies.Incremental,
            EnableRotation = false,
            NotKeepDirectoryStructure = true,
            SmartCreateDateDirectory = true,
            RenamePhotoVideo = true,
            ConflictPolicy = "rename",
        };

    public JsonObject ToJson()
    {
        var n = NormalizedForApi();
        return new JsonObject
        {
            ["id"] = n.Id,
            ["type"] = n.Type,
            ["name"] = n.Name,
            ["source_path"] = n.SourcePath,
            ["destination_path"] = n.DestinationPath,
            ["copy_strategy"] = n.CopyStrategy,
            ["enable_rotation"] = n.EnableRotation,
            ["rotation_policy"] = n.RotationPolicy,
            ["max_version_count"] = n.MaxVersionCount,
            ["remove_src_file"] = n.RemoveSourceFile,
            ["not_keep_dir_structure"] = n.NotKeepDirectoryStructure,
            ["smart_create_date_dir"] = n.SmartCreateDateDirectory,
            ["rename_photo_video"] = n.RenamePhotoVideo,
            ["conflict_policy"] = n.ConflictPolicy,
        };
    }
}

/// <summary>A new task sent as <c>task</c>. Null optionals are omitted from the JSON.</summary>
public sealed record UsbCopyTaskCreation(
    string Type,
    string Name,
    string SourcePath,
    string DestinationPath,
    string CopyStrategy,
    bool? EnableRotation,
    string? RotationPolicy,
    int? MaxVersionCount,
    bool? RemoveSourceFile,
    bool? NotKeepDirectoryStructure,
    bool? SmartCreateDateDirectory,
    bool? RenamePhotoVideo,
    string? ConflictPolicy,
    bool RunWhenPlugIn,
    bool EjectWhenTaskDone,
    bool ScheduleEnabled,
    UsbCopySchedule Schedule,
    UsbCopyFilter Filter)
{
    public UsbCopyTaskCreation NormalizedForApi() => Type != UsbCopyTypes.ImportPhoto
        ? this
        : this with
        {
            CopyStrategy = UsbCopyStrategies.Incremental,
            EnableRotation = null,
            RotationPolicy = null,
            MaxVersionCount = null,
            NotKeepDirectoryStructure = true,
            SmartCreateDateDirectory = true,
            RenamePhotoVideo = true,
            ConflictPolicy = "rename",
            ScheduleEnabled = false,
        };

    public JsonObject ToJson()
    {
        var n = NormalizedForApi();
        var json = new JsonObject
        {
            ["type"] = n.Type,
            ["name"] = n.Name,
            ["source_path"] = n.SourcePath,
            ["destination_path"] = n.DestinationPath,
            ["copy_strategy"] = n.CopyStrategy,
        };
        void Optional(string key, JsonNode? value)
        {
            if (value is not null)
            {
                json[key] = value;
            }
        }

        Optional("enable_rotation", n.EnableRotation is { } a ? JsonValue.Create(a) : null);
        Optional("rotation_policy", n.RotationPolicy is { } b ? JsonValue.Create(b) : null);
        Optional("max_version_count", n.MaxVersionCount is { } c ? JsonValue.Create(c) : null);
        Optional("remove_src_file", n.RemoveSourceFile is { } d ? JsonValue.Create(d) : null);
        Optional("not_keep_dir_structure", n.NotKeepDirectoryStructure is { } e ? JsonValue.Create(e) : null);
        Optional("smart_create_date_dir", n.SmartCreateDateDirectory is { } f ? JsonValue.Create(f) : null);
        Optional("rename_photo_video", n.RenamePhotoVideo is { } g ? JsonValue.Create(g) : null);
        Optional("conflict_policy", n.ConflictPolicy is { } h ? JsonValue.Create(h) : null);
        json["run_when_plug_in"] = n.RunWhenPlugIn;
        json["eject_when_task_done"] = n.EjectWhenTaskDone;
        json["schedule_enabled"] = n.ScheduleEnabled;
        json["schedule_content"] = n.Schedule.ToJson();
        json["filter"] = n.Filter.ToJson();
        return json;
    }
}

public sealed record UsbCopyGlobalSettings(string RepoVolumePath, int LogRotateCount, bool BeepOnTaskStartEnd)
{
    public const int MinLogEntries = 5;
    public const int MaxLogEntries = 100_000;

    internal static UsbCopyGlobalSettings Parse(JsonElement e) =>
        Flex.String(e, "repo_volume_path") is { } path && Flex.NonNegativeInt(e, "log_rotate_count") is { } count && Flex.Bool(e, "beep_on_task_start_end") is { } beep
            ? new UsbCopyGlobalSettings(path, count, beep)
            : throw new DsmException(DsmErrorKind.Decoding, "Incomplete USB Copy global settings.");

    /// <summary>"/volumeN" is shown as "Volume N" by the UI; anything else is shown raw.</summary>
    public static int? VolumeNumber(string path) =>
        path.StartsWith("/volume", StringComparison.Ordinal) && int.TryParse(path.AsSpan(7), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : null;
}

public sealed record UsbCopyShare(string Name, string ExternalDeviceType)
{
    public bool IsExternal => ExternalDeviceType.Equals("USB", StringComparison.OrdinalIgnoreCase) || ExternalDeviceType.Equals("SDCARD", StringComparison.OrdinalIgnoreCase);
}

public sealed record UsbCopyDetails(UsbCopyTask Task, UsbCopyFilter Filter, UsbCopyTrigger Trigger);

/// <summary>Log filter; nulls are omitted. <see cref="All"/> uses the 13 known description ids and type 7.</summary>
public sealed record UsbCopyLogFilter(IReadOnlyList<int> DescriptionIds, string? KeyWord, long? FromTimestamp, long? ToTimestamp, int? LogType)
{
    public static readonly int[] AllDescriptionIds = [0, 1, 2, 3, 10, 11, 100, 101, 102, 103, 104, 105, 1000];

    public static UsbCopyLogFilter All { get; } = new(AllDescriptionIds, null, null, null, 7);

    public JsonObject ToJson()
    {
        var json = new JsonObject { ["log_desc_id_list"] = new JsonArray(DescriptionIds.Select(i => (JsonNode)JsonValue.Create(i)).ToArray()) };
        if (!string.IsNullOrWhiteSpace(KeyWord))
        {
            json["key_word"] = KeyWord.Trim();
        }

        if (FromTimestamp is { } from)
        {
            json["from_timestamp"] = from;
        }

        if (ToTimestamp is { } to)
        {
            json["to_timestamp"] = to;
        }

        if (LogType is { } type)
        {
            json["log_type"] = type;
        }

        return json;
    }

    /// <summary>Start of the From day and the last second of the To day, in local time.</summary>
    public static (long From, long To) DayRange(DateTime from, DateTime to) =>
        (new DateTimeOffset(from.Date).ToUnixTimeSeconds(), new DateTimeOffset(to.Date.AddDays(1)).ToUnixTimeSeconds() - 1);
}

public sealed record UsbCopyLogEntry(int DescriptionId, int LogType, DateTimeOffset Time, string? Parameter, string? Error, long? TaskId)
{
    /// <summary>Row identity.</summary>
    public string Key => $"{Time.ToUnixTimeSeconds()}-{TaskId ?? -1}-{DescriptionId}-{Parameter}";

    /// <summary>The parameter decoded as JSON: a string gives one item, an array gives its items; otherwise the raw text. Empty when there are no details.</summary>
    public IReadOnlyList<string> ParameterItems
    {
        get
        {
            if (string.IsNullOrWhiteSpace(Parameter))
            {
                return [];
            }

            try
            {
                using var doc = JsonDocument.Parse(Parameter);
                var root = doc.RootElement;
                if (root.ValueKind == JsonValueKind.String)
                {
                    return root.GetString() is { Length: > 0 } s ? [s] : [];
                }

                if (root.ValueKind == JsonValueKind.Array)
                {
                    return root.EnumerateArray().Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? string.Empty : x.GetRawText()).ToList();
                }
            }
            catch (JsonException)
            {
                // Not JSON: the raw text is the parameter.
            }

            return [Parameter];
        }
    }

    /// <summary>The numeric error code, or null when the error is empty, "0" or not numeric (then <see cref="Error"/> is shown raw).</summary>
    public int? ErrorCode => int.TryParse(Error, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n != 0 ? n : null;

    public bool HasError => !string.IsNullOrWhiteSpace(Error) && Error != "0";

    internal static UsbCopyLogEntry? Parse(JsonElement e)
    {
        if (Flex.Int(e, "description_id") is not { } id || Flex.Int(e, "log_type") is not { } type
            || Flex.Long(e, "timestamp") is not ({ } ts and >= 0 and <= Flex.MaxUnixSeconds))
        {
            return null;
        }

        return new UsbCopyLogEntry(id, type, DateTimeOffset.FromUnixTimeSeconds(ts), Flex.String(e, "description_parameter"), Flex.String(e, "error"), Flex.Long(e, "task_id"));
    }
}

public sealed record UsbCopyLogPage(int Count, IReadOnlyList<UsbCopyLogEntry> Entries);
