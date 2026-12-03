using System.Text.Json;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.Core.UsbCopy;

/// <summary>
/// USB Copy. The private SYNO.USBCopy API advertises requestFormat JSON; the create call is a single attempt
/// that is never replayed. The scheduler is read with version 2.
/// </summary>
public sealed class UsbCopyService
{
    public static readonly DsmApi UsbApi = new("SYNO.USBCopy", 1);
    public static readonly DsmApi SchedulerApi = new("SYNO.Core.TaskScheduler", 2);
    public static readonly DsmApi ShareApi = new("SYNO.Core.Share", 1);
    public static readonly DsmApi VolumeApi = new("SYNO.Core.Storage.Volume", 1);

    public const int LogPageSize = 200;

    private readonly DsmTransport _transport;

    public UsbCopyService(DsmTransport transport)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
    }

    // ---------------------------------------------------------------- tasks

    public async Task<IReadOnlyList<UsbCopyTask>> ListAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UsbApi, "list", cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "tasks").Select(UsbCopyTask.Parse).OfType<UsbCopyTask>()
            .OrderBy(t => t.Name, NaturalComparer.Instance).ToList();
    }

    public async Task<UsbCopyTask> GetAsync(long id, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UsbApi, "get", IdParams(id), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Object(envelope.RequireData(), "task") is { } t && UsbCopyTask.Parse(t) is { } task
            ? task
            : throw new DsmException(DsmErrorKind.Decoding, "Missing USB Copy task.");
    }

    /// <summary>Creates a task and returns its id. Single attempt: a timeout is never retried.</summary>
    public async Task<long> CreateAsync(UsbCopyTaskCreation creation, CancellationToken cancellationToken = default)
    {
        if (creation.NormalizedForApi() is { ScheduleEnabled: true } scheduled)
        {
            InvalidInputException.ThrowIfAny(scheduled.Schedule.Problems());
        }

        var parameters = new Dictionary<string, DsmParameter> { ["task"] = DsmParameter.RawJson(Jx.ToJson(creation.ToJson())) };
        using var envelope = await _transport.SendAsync(UsbApi, "create", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        envelope.RequireSuccess();
        return Flex.Long(envelope.RequireData(), "task_id") ?? throw new DsmException(DsmErrorKind.Decoding, "Missing task_id.");
    }

    public Task SaveSettingsAsync(UsbCopyTaskSettings settings, CancellationToken cancellationToken = default)
    {
        var parameters = IdParams(settings.Id);
        parameters["task_setting"] = DsmParameter.RawJson(Jx.ToJson(settings.ToJson()));
        return _transport.PerformAsync(UsbApi, "set_setting", parameters, cancellationToken: cancellationToken);
    }

    public async Task<UsbCopyFilter> GetFilterAsync(long id, CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UsbApi, "get_filter", IdParams(id), cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Object(envelope.RequireData(), "task_filter") is { } f ? UsbCopyFilter.Parse(f) : throw new DsmException(DsmErrorKind.Decoding, "Missing task_filter.") { Detail = "task_filter" };
    }

    public Task SaveFilterAsync(long id, UsbCopyFilter filter, CancellationToken cancellationToken = default)
    {
        var parameters = IdParams(id);
        parameters["task_filter"] = DsmParameter.RawJson(Jx.ToJson(filter.ToJson()));
        return _transport.PerformAsync(UsbApi, "set_filter", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>
    /// Reads the trigger. Without a schedule (null or -1) nothing is asked of the scheduler: the trigger is built from the task
    /// (run on plug-in defaults to false, eject to true, schedule off).
    /// </summary>
    /// <remarks>
    /// The trigger is written back whole (<c>set_trigger_time</c>), so nothing unknown is turned into a default: a run-on-plug-in or
    /// eject flag the task reports in an unreadable form, a scheduler answer without its <c>schedule</c> object (the macOS model requires it)
    /// and an <c>enable</c> flag that is present but unreadable are decoding errors naming the field. An absent <c>enable</c> stays "off", as
    /// the macOS client reads it.
    /// </remarks>
    public async Task<UsbCopyTrigger> GetTriggerAsync(UsbCopyTask task, CancellationToken cancellationToken = default)
    {
        foreach (var field in new[] { "run_when_plug_in", "eject_when_task_done" })
        {
            if (task.Unsupported.Contains(field))
            {
                throw new DsmException(DsmErrorKind.Decoding, $"Unreadable USB Copy task field \"{field}\".") { Detail = field };
            }
        }

        if (task.ScheduleId is null or -1)
        {
            return new UsbCopyTrigger(task.RunWhenPlugIn ?? false, task.EjectWhenTaskDone ?? true, false, UsbCopySchedule.Default());
        }

        var parameters = new Dictionary<string, DsmParameter> { ["id"] = DsmParameter.Integer(task.ScheduleId.Value) };
        using var envelope = await _transport.ReadAsync(SchedulerApi, "get", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var schedule = Jx.Object(data, "schedule") is { } s
            ? UsbCopySchedule.Parse(s)
            : throw new DsmException(DsmErrorKind.Decoding, "The scheduler answer has no \"schedule\".") { Detail = "schedule" };
        var enableValue = Jx.Prop(data, "enable");
        var enabled = enableValue is null || enableValue.Value.ValueKind == JsonValueKind.Null
            ? false
            : Flex.Bool(data, "enable") ?? throw new DsmException(DsmErrorKind.Decoding, "Unreadable \"enable\" of the schedule.") { Detail = "enable" };
        return new UsbCopyTrigger(task.RunWhenPlugIn ?? false, task.EjectWhenTaskDone ?? true, enabled, schedule);
    }

    public Task SaveTriggerAsync(long id, UsbCopyTrigger trigger, CancellationToken cancellationToken = default)
    {
        InvalidInputException.ThrowIfAny(trigger.Problems());
        var parameters = IdParams(id);
        parameters["trigger_time"] = DsmParameter.RawJson(Jx.ToJson(trigger.ToJson()));
        return _transport.PerformAsync(UsbApi, "set_trigger_time", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>Loads the task, then its filter and trigger in parallel (used by every editor).</summary>
    public async Task<UsbCopyDetails> GetDetailsAsync(long id, CancellationToken cancellationToken = default)
    {
        var task = await GetAsync(id, cancellationToken).ConfigureAwait(false);
        var filter = GetFilterAsync(id, cancellationToken);
        var trigger = GetTriggerAsync(task, cancellationToken);
        await Task.WhenAll(filter, trigger).ConfigureAwait(false);
        return new UsbCopyDetails(task, filter.Result, trigger.Result);
    }

    public Task RunAsync(long id, CancellationToken cancellationToken = default) => Simple("run", id, cancellationToken);

    public Task CancelAsync(long id, CancellationToken cancellationToken = default) => Simple("cancel", id, cancellationToken);

    public Task EnableAsync(long id, CancellationToken cancellationToken = default) => Simple("enable", id, cancellationToken);

    public Task DisableAsync(long id, CancellationToken cancellationToken = default) => Simple("disable", id, cancellationToken);

    public Task DeleteAsync(long id, CancellationToken cancellationToken = default) => Simple("delete", id, cancellationToken);

    private Task Simple(string method, long id, CancellationToken cancellationToken) =>
        _transport.PerformAsync(UsbApi, method, IdParams(id), cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- global settings and log

    public async Task<UsbCopyGlobalSettings> GetGlobalSettingsAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UsbApi, "get_global_setting", cancellationToken: cancellationToken).ConfigureAwait(false);
        return UsbCopyGlobalSettings.Parse(envelope.RequireData());
    }

    public Task SaveGlobalSettingsAsync(UsbCopyGlobalSettings settings, CancellationToken cancellationToken = default)
    {
        if (settings.LogRotateCount is < UsbCopyGlobalSettings.MinLogEntries or > UsbCopyGlobalSettings.MaxLogEntries)
        {
            throw new ArgumentOutOfRangeException(nameof(settings), "The number of log entries must be between 5 and 100000.");
        }

        var parameters = new Dictionary<string, DsmParameter>
        {
            ["repo_volume_path"] = settings.RepoVolumePath,
            ["log_rotate_count"] = DsmParameter.Integer(settings.LogRotateCount),
            ["beep_on_task_start_end"] = DsmParameter.Boolean(settings.BeepOnTaskStartEnd),
        };
        return _transport.PerformAsync(UsbApi, "set_global_setting", parameters, cancellationToken: cancellationToken);
    }

    public async Task<UsbCopyLogPage> GetLogAsync(UsbCopyLogFilter filter, int offset, int limit = LogPageSize, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["offset"] = DsmParameter.Integer(offset),
            ["limit"] = DsmParameter.Integer(limit),
            ["log_filter"] = DsmParameter.RawJson(Jx.ToJson(filter.ToJson())),
        };
        using var envelope = await _transport.ReadAsync(UsbApi, "get_log_list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var entries = Jx.Array(data, "log_list").Select(UsbCopyLogEntry.Parse).OfType<UsbCopyLogEntry>().ToList();
        return new UsbCopyLogPage(Flex.NonNegativeInt(data, "count") ?? entries.Count, entries);
    }

    // ---------------------------------------------------------------- shares and volumes

    /// <summary>Shared folders of every kind the task editor needs (<c>shareType</c> is a raw JSON array).</summary>
    public async Task<IReadOnlyList<UsbCopyShare>> ListSharesAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["shareType"] = DsmParameter.RawJson("[\"local\",\"usb\",\"dec\",\"c2\"]") };
        using var envelope = await _transport.ReadAsync(ShareApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "shares")
            .Select(s => Flex.String(s, "name") is { Length: > 0 } name ? new UsbCopyShare(name, Flex.String(s, "external_dev_type") ?? string.Empty) : null)
            .OfType<UsbCopyShare>().OrderBy(s => s.Name, NaturalComparer.Instance).ToList();
    }

    /// <summary>Internal volumes with a total size above zero (<c>size_total_byte</c> may be a string).</summary>
    public async Task<IReadOnlyList<string>> ListVolumesAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["limit"] = DsmParameter.Integer(-1),
            ["offset"] = DsmParameter.Integer(0),
            ["location"] = "internal",
        };
        using var envelope = await _transport.ReadAsync(VolumeApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return Jx.Array(envelope.RequireData(), "volumes")
            .Where(v => Flex.Long(v, "size_total_byte") is > 0)
            .Select(v => Flex.String(v, "volume_path")).OfType<string>().ToList();
    }

    private static Dictionary<string, DsmParameter> IdParams(long id) => new() { ["id"] = DsmParameter.Integer(id) };
}
