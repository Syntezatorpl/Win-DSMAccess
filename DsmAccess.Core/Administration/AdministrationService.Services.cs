using System.Text.Json;
using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;
using DsmAccess.Core.Transfer;

namespace DsmAccess.Core.Administration;

/// <summary>File services, logs, auto block and DSM update.</summary>
public sealed partial class AdministrationService
{
    public static readonly DsmApi SmbApi = new("SYNO.Core.FileServ.SMB", 3);
    public static readonly DsmApi NfsApi = new("SYNO.Core.FileServ.NFS", 1);
    public static readonly DsmApi FtpApi = new("SYNO.Core.FileServ.FTP", 1);
    public static readonly DsmApi RsyncApi = new("SYNO.Backup.Service.NetworkBackup", 1);
    public static readonly DsmApi LogApi = new("SYNO.Core.SyslogClient.Log", 1);
    public static readonly DsmApi FileTransferApi = new("SYNO.Core.SyslogClient.FileTransfer", 1);
    public static readonly DsmApi AutoBlockRulesApi = new("SYNO.Core.Security.AutoBlock.Rules", 1);
    public static readonly DsmApi PatchApi = new("SYNO.Core.Upgrade.Patch", 1);
    public static readonly DsmApi PreCheckApi = new("SYNO.Core.Upgrade.PreCheck", 1);
    public static readonly DsmApi UpgradeApi = new("SYNO.Core.Upgrade", 1);
    public static readonly DsmApi UpgradeServerApi = new("SYNO.Core.Upgrade.Server", 1);
    public static readonly DsmApi UpgradeDownloadApi = new("SYNO.Core.Upgrade.Server.Download", 1);

    public const int LogPageSize = 1000;
    public const int BlockListLimit = 500;

    /// <summary>Transfer-log kinds, offered only while the protocol's logging is on.</summary>
    public static readonly string[] TransferLogKinds = ["afp", "cifs", "filestation", "ftp", "tftp", "webdav"];

    // ---------------------------------------------------------------- file services

    private static (DsmApi Api, string EnableKey) Describe(FileService service) => service switch
    {
        FileService.Smb => (SmbApi, "enable_samba"),
        FileService.Nfs => (NfsApi, "enable_nfs"),
        FileService.Ftp => (FtpApi, "enable_ftp"),
        FileService.Rsync => (RsyncApi, "enable"),
        _ => throw new ArgumentOutOfRangeException(nameof(service)),
    };

    /// <summary>True/false, or null when DSM does not report the flag.</summary>
    public async Task<bool?> GetServiceEnabledAsync(FileService service, CancellationToken cancellationToken = default)
    {
        var (api, key) = Describe(service);
        using var envelope = await _transport.ReadAsync(api, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return Flex.Bool(envelope.RequireData(), key);
    }

    /// <summary>Only the enable key is sent; rsync lives in <c>SYNO.Backup.Service.NetworkBackup</c>, not in FileServ.</summary>
    public Task SetServiceEnabledAsync(FileService service, bool enabled, CancellationToken cancellationToken = default)
    {
        var (api, key) = Describe(service);
        return _transport.PerformAsync(api, "set", new Dictionary<string, DsmParameter> { [key] = DsmParameter.Boolean(enabled) }, cancellationToken: cancellationToken);
    }

    public async Task<SmbSettings> GetSmbSettingsAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(SmbApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return SmbSettings.Parse(envelope.RequireData());
    }

    /// <summary>
    /// The SMB transfer log flag is not part of SMB <c>get</c>; it is read from the transfer-log API (<c>cifs</c>). The SMB basic apply
    /// writes it back, so it is read strictly: missing or unreadable is a decoding error, not "off".
    /// </summary>
    public async Task<bool> GetSmbTransferLogAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(FileTransferApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return Flex.RequiredBool(envelope.RequireData(), "cifs");
    }

    /// <summary>Basic group: exactly five fields, never mixed with the advanced group (Samba restarts on every write).</summary>
    public Task ApplySmbBasicAsync(SmbSettings settings, bool logsTransfers, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            SmbApi,
            "set",
            new Dictionary<string, DsmParameter>
            {
                ["enable_samba"] = DsmParameter.Boolean(settings.Enabled),
                ["workgroup"] = settings.Workgroup,
                ["disable_shadow_copy"] = DsmParameter.Boolean(settings.DeniesPreviousVersions),
                ["enable_access_based_share_enum"] = DsmParameter.Boolean(settings.HidesUnauthorizedShares),
                ["smb_transfer_log_enable"] = DsmParameter.Boolean(logsTransfers),
            },
            cancellationToken: cancellationToken);

    /// <summary>Advanced group: all 29 fields together, including the veto flags the UI does not show.</summary>
    public Task ApplySmbAdvancedAsync(SmbSettings settings, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter> { ["enable_samba"] = DsmParameter.Boolean(settings.Enabled) };
        foreach (var field in SmbSettings.EnumFields)
        {
            parameters[field] = DsmParameter.Integer(settings.Enums[field]);
        }

        parameters["wins"] = settings.Wins;
        foreach (var field in SmbSettings.BoolFields)
        {
            parameters[field] = DsmParameter.Boolean(settings.Flags[field]);
        }

        return _transport.PerformAsync(SmbApi, "set", parameters, cancellationToken: cancellationToken);
    }

    /// <summary>The SMB settings and the SMB transfer-log flag, both read strictly (a missing or unreadable field fails the read).</summary>
    public async Task<SmbState> GetSmbStateAsync(CancellationToken cancellationToken = default)
    {
        var settings = await GetSmbSettingsAsync(cancellationToken).ConfigureAwait(false);
        return new SmbState(settings, await GetSmbTransferLogAsync(cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Applies an SMB edit made on <paramref name="baseline"/>. Sends nothing when nothing changed. Otherwise reads both settings again
    /// (strictly; a failed or incomplete read sends nothing) and refuses with <see cref="DsmErrorKind.ConcurrentChange"/> when a field one of the
    /// changed groups would send no longer has its baseline value (another administrator changed it): each group is sent whole, so it would be
    /// overwritten. Then the basic group (5 fields) and the advanced group (29 fields, <c>enable_samba</c> from the draft) are sent, each once;
    /// the advanced group is not attempted when the basic group did not apply. Nothing is undone; read again after any result.
    /// </summary>
    public async Task<AdminWriteResult> ApplySmbChangesAsync(SmbState baseline, SmbSettings draft, bool draftLogsTransfers, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(draft);
        var basic = !draft.BasicEquals(baseline.Settings) || draftLogsTransfers != baseline.LogsTransfers;
        var advanced = !draft.AdvancedEquals(baseline.Settings);
        if (!basic && !advanced)
        {
            return AdminWriteResult.Nothing;
        }

        // An inverted protocol range is refused before anything is read or sent; an unchanged range is the NAS's own and is not judged.
        var protocolEdited = new[] { "smb_min_protocol", "smb_max_protocol" }
            .Any(field => draft.Enums.GetValueOrDefault(field, -1) != baseline.Settings.Enums.GetValueOrDefault(field, -1));
        if (advanced && protocolEdited && draft.ProtocolRangeProblem() is { } inverted)
        {
            throw new Common.InvalidInputException([inverted]);
        }

        var current = await GetSmbStateAsync(cancellationToken).ConfigureAwait(false);
        var sent = (basic ? SmbSettings.BasicFields : []).Concat(advanced ? SmbSettings.AdvancedFields : []).ToHashSet(StringComparer.Ordinal);
        if (SmbSettings.Differences(baseline, current).Where(sent.Contains).ToList() is { Count: > 0 } changed)
        {
            throw new DsmException(DsmErrorKind.ConcurrentChange, "The SMB settings changed on the NAS since they were read.") { Detail = string.Join(", ", changed) };
        }

        var plan = new List<AdminPlannedStep>();
        if (basic)
        {
            plan.Add(new AdminPlannedStep(AdminStepKind.SmbBasic, "SMB", [], t => ApplySmbBasicAsync(draft, draftLogsTransfers, t), Required: true));
        }

        if (advanced)
        {
            var group = draft.Clone();
            plan.Add(new AdminPlannedStep(AdminStepKind.SmbAdvanced, "SMB", [], t => ApplySmbAdvancedAsync(group, t), Required: true));
        }

        return await AdminWriteRunner.RunAsync(plan, continueAfterRejection: false, cancellationToken).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- logs

    /// <summary>
    /// The set of protocols whose transfer log is reported as on (keys of <see cref="TransferLogKinds"/>). Display only (which log kinds to
    /// offer): an unreported kind is simply not offered. Never use this set to write settings back; see <see cref="GetSmbTransferLogAsync"/>.
    /// </summary>
    public async Task<IReadOnlySet<string>> GetTransferLoggingAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(FileTransferApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        return TransferLogKinds.Where(k => Flex.Bool(data, k) == true).ToHashSet();
    }

    /// <summary>
    /// <c>logtype</c> is essential: without it only the system log comes back. <c>keyword</c> is filtered server-side and sent only when non-empty;
    /// severity filtering is client-side because DSM 7.4 ignores <c>level</c>.
    /// </summary>
    public async Task<SystemLogPage> ListLogAsync(string logType, int offset, int limit, string? keyword, CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["logtype"] = logType,
            ["offset"] = DsmParameter.Integer(offset),
            ["limit"] = DsmParameter.Integer(limit),
            ["sort_by"] = "time",
            ["sort_direction"] = "DESC",
        };
        if (!string.IsNullOrWhiteSpace(keyword))
        {
            parameters["keyword"] = keyword.Trim();
        }

        using var envelope = await _transport.ReadAsync(LogApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        var data = envelope.RequireData();
        var entries = JsonList.Items(data, "items").Select(SystemLogEntry.Parse).ToList();
        return new SystemLogPage(entries, Flex.NonNegativeInt(data, "total") ?? entries.Count);
    }

    /// <summary>Exports the whole log (not only the loaded page). The format travels in <c>format</c>, not <c>type</c>; the file replaces the target atomically.</summary>
    public Task<long> ExportLogAsync(string logType, string format, string destinationPath, CancellationToken cancellationToken = default) =>
        _transport.DownloadToFileAsync(
            LogApi,
            "export",
            new Dictionary<string, DsmParameter> { ["logtype"] = logType, ["format"] = format },
            destinationPath,
            null,
            cancellationToken,
            expectation: DownloadExpectation.ForExport(format));

    // ---------------------------------------------------------------- auto block

    public async Task<IReadOnlyList<BlockedAddress>> ListBlockedAsync(CancellationToken cancellationToken = default)
    {
        // AutoBlock itself has no list; AutoBlock.Rules requires both action and type (error 5100 otherwise).
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["action"] = "load",
            ["offset"] = DsmParameter.Integer(0),
            ["limit"] = DsmParameter.Integer(BlockListLimit),
            ["type"] = "deny",
        };
        using var envelope = await _transport.ReadAsync(AutoBlockRulesApi, "list", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return JsonList.Items(envelope.RequireData(), "ip_info").Select(BlockedAddress.Parse).OfType<BlockedAddress>()
            .OrderByDescending(a => a.BlockedAt).ToList();
    }

    public Task UnblockAsync(IEnumerable<string> addresses, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            AutoBlockRulesApi,
            "delete",
            new Dictionary<string, DsmParameter> { ["type"] = "deny", ["ip"] = DsmParameter.FromJson(addresses.ToList()) },
            cancellationToken: cancellationToken);

    /// <summary>
    /// Adds an address to the deny list; <paramref name="expireDays"/> of 0 means permanent. Extension over the macOS app (which can only
    /// remove addresses): the parameter names mirror <c>delete</c> and have not been measured on a NAS.
    /// </summary>
    public Task BlockAsync(string address, int expireDays, CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(
            AutoBlockRulesApi,
            "add",
            new Dictionary<string, DsmParameter>
            {
                ["type"] = "deny",
                ["ip"] = DsmParameter.FromJson(new[] { address }),
                ["expire_day"] = DsmParameter.Integer(expireDays),
            },
            cancellationToken: cancellationToken);

    // ---------------------------------------------------------------- DSM update

    /// <summary>Rejects anything but a readable, non-empty .pat file before any request is made.</summary>
    public static void ValidatePatchFile(string path)
    {
        if (!string.Equals(Path.GetExtension(path), ".pat", StringComparison.OrdinalIgnoreCase))
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "The update file must have the .pat extension.");
        }

        FileInfo info;
        try
        {
            info = new FileInfo(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "This update file cannot be read.", ex);
        }

        if (!info.Exists || info.Length == 0)
        {
            throw new DsmException(DsmErrorKind.InvalidResponse, "This update file is empty or unreadable.");
        }
    }

    /// <summary>Multipart POST with api, method, version and session in the query; the body holds only <c>target=active</c> and the file.</summary>
    public async Task UploadPatchAsync(string path, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ValidatePatchFile(path);
        await _transport.UploadFileAsync(
            PatchApi, new Dictionary<string, string> { ["target"] = "active" }, path, Path.GetFileName(path), progress, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// DSM's pre-check of the staged update, read strictly (<see cref="UpgradePreCheck"/>): an answer outside the known schema is returned as not
    /// understood, never as "no consequence". Reading it changes nothing; only <see cref="UploadAndPrepareAsync"/>,
    /// <see cref="DownloadOnlineAndPrepareAsync"/> and <see cref="RecheckAsync"/> turn it into a plan that can be installed.
    /// </summary>
    public async Task<UpgradePreCheck> PreCheckAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(PreCheckApi, "get", cancellationToken: cancellationToken).ConfigureAwait(false);
        return UpgradePreCheck.Parse(envelope.RequireData());
    }

    /// <summary>Model, serial number, installed version and uptime of the NAS (authenticated <c>SYNO.DSM.Info getinfo</c>).</summary>
    public async Task<NasUpgradeIdentity> GetUpgradeIdentityAsync(CancellationToken cancellationToken = default) =>
        NasUpgradeIdentity.From(await new SystemService(_transport).GetInfoAsync(cancellationToken).ConfigureAwait(false));

    /// <summary>
    /// Uploads the .pat file, then reads DSM's pre-check and the NAS identity. Returns a plan only when the pre-check was fully understood;
    /// otherwise throws <see cref="DsmUpgradeException"/> (<see cref="DsmUpgradeIssue.PreCheckNotUnderstood"/>: the update stays staged on
    /// the NAS and must be installed in DSM). Nothing is installed here.
    /// </summary>
    public async Task<DsmUpgradePlan> UploadAndPrepareAsync(string path, IProgress<TransferProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        ValidatePatchFile(path);
        var fullPath = Path.GetFullPath(path);
        var size = new FileInfo(fullPath).Length;
        await UploadPatchAsync(fullPath, progress, cancellationToken).ConfigureAwait(false);
        return await PrepareAsync(UpgradeSource.ForFile(_transport.Endpoint, fullPath, size), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Makes the NAS download the offered update (bounded, <see cref="DsmUpgradeDownloadPolicy"/>), then reads the pre-check and the identity
    /// as <see cref="UploadAndPrepareAsync"/> does. The offered version becomes the version expected after the restart.
    /// </summary>
    public async Task<DsmUpgradePlan> DownloadOnlineAndPrepareAsync(
        OnlineUpdate offer, IProgress<int?>? progress = null, DsmUpgradeDownloadPolicy? policy = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(offer);
        await DownloadOnlineUpdateAsync(progress, policy ?? DsmUpgradeDownloadPolicy.Default, cancellationToken).ConfigureAwait(false);
        return await PrepareAsync(UpgradeSource.ForOnline(_transport.Endpoint, offer.Version), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads the pre-check and the identity again for an update this program staged earlier through this connection (after a refusal, or when
    /// the checks before the start found a change). Returns a new plan; nothing is sent to the NAS but reads.
    /// </summary>
    public Task<DsmUpgradePlan> RecheckAsync(UpgradeSource staged, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(staged);
        RequireSameNas(staged.Endpoint);
        return PrepareAsync(staged, cancellationToken);
    }

    private async Task<DsmUpgradePlan> PrepareAsync(UpgradeSource source, CancellationToken cancellationToken)
    {
        var preCheck = await PreCheckAsync(cancellationToken).ConfigureAwait(false);
        if (!preCheck.IsUnderstood)
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.PreCheckNotUnderstood, $"The pre-check answer is not understood ({preCheck.Problem}).")
            {
                PreCheck = preCheck,
                Staged = source,
            };
        }

        NasUpgradeIdentity identity;
        try
        {
            identity = await GetUpgradeIdentityAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DsmUpgradeException ex)
        {
            throw new DsmUpgradeException(ex.Issue, ex.Message, ex) { Staged = source };
        }

        if (source.OfferedVersion is { } offered && identity.HasVersion(offered))
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.AlreadyInstalled, "The offered version is the installed version.") { Found = identity, Staged = source };
        }

        return new DsmUpgradePlan(_transport.Endpoint, identity, source, preCheck);
    }

    private void RequireSameNas(DsmEndpoint endpoint)
    {
        if (endpoint != _transport.Endpoint)
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.WrongNas, "The checked update belongs to another NAS connection.");
        }
    }

    /// <summary>
    /// The only installation request: validates the approval, then reads the NAS identity and DSM's pre-check once more and requires both to
    /// be what the user confirmed, and only then sends <c>SYNO.Core.Upgrade start</c>, once (single attempt; a plan is never started twice, also
    /// not after a timeout). Throws <see cref="DsmUpgradeException"/> when nothing was sent (refusal, change, unreadable check); a
    /// <see cref="DsmException"/> from the start request itself (an error code proves it was refused, a timeout proves nothing).
    /// </summary>
    public async Task StartUpgradeAsync(DsmUpgradeApproval approval, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(approval);
        var plan = approval.Plan;
        RequireSameNas(plan.Endpoint);
        if (!plan.TryBeginStart())
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.StartAlreadyAttempted, "This checked update was already used for a start attempt.");
        }

        NasUpgradeIdentity identity;
        UpgradePreCheck preCheck;
        try
        {
            identity = await GetUpgradeIdentityAsync(cancellationToken).ConfigureAwait(false);
            preCheck = await PreCheckAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (DsmUpgradeException)
        {
            throw;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.PreflightUnreadable, "The checks before the start could not be read.", ex);
        }

        if (!identity.IsSameNas(plan.Before) || !identity.HasVersion(plan.Before.Version))
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.NasChanged, "The NAS changed since the update was checked.") { Expected = plan.Before, Found = identity };
        }

        if (!preCheck.IsUnderstood)
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.PreCheckNotUnderstood, $"The pre-check answer is not understood ({preCheck.Problem}).") { PreCheck = preCheck };
        }

        if (!preCheck.AffectedPackages.SequenceEqual(plan.PreCheck.AffectedPackages, StringComparer.Ordinal))
        {
            throw new DsmUpgradeException(DsmUpgradeIssue.PreCheckChanged, "The pre-check changed since it was confirmed.") { PreCheck = preCheck };
        }

        await StartUpgradeAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The wire request alone: single attempt, a timeout must never restart a system update. Callers use the approval overload.</summary>
    internal Task StartUpgradeAsync(CancellationToken cancellationToken = default) =>
        _transport.PerformAsync(UpgradeApi, "start", cancellationToken: cancellationToken);

    public async Task<UpgradeProgress> GetUpgradeProgressAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UpgradeApi, "progress", cancellationToken: cancellationToken).ConfigureAwait(false);
        return UpgradeProgress.Parse(envelope.RequireData());
    }

    /// <summary>
    /// Booted only when /webman/pingpong.cgi answers 2xx with <c>boot_done == true</c>. That turns true minutes before DSM accepts logins:
    /// only a successful new sign-in proves the update. A certificate that was not accepted is its own outcome, never "not booted":
    /// DSM may come back from an update with a new certificate.
    /// </summary>
    public async Task<BootProbe> ProbeBootAsync(CancellationToken cancellationToken = default)
    {
        var answer = await _transport.TryGetPlainAsync("/webman/pingpong.cgi", TimeSpan.FromSeconds(10), cancellationToken).ConfigureAwait(false);
        if (answer.Kind == PlainAnswerKind.CertificateRejected)
        {
            return BootProbe.CertificateRejected(answer.Error!);
        }

        if (answer.Body is not { } body)
        {
            return BootProbe.NotBooted;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return Flex.Bool(document.RootElement, "boot_done") == true ? BootProbe.Booted : BootProbe.NotBooted;
        }
        catch (JsonException)
        {
            return BootProbe.NotBooted;
        }
    }

    /// <summary>
    /// Asks Synology (through the NAS) whether a newer DSM exists, so the user does not have to download a .pat by hand.
    /// Experimental: the parameters follow DSM's own web client and have not been measured against a NAS with an update waiting.
    /// </summary>
    public async Task<OnlineUpdate> CheckOnlineUpdateAsync(CancellationToken cancellationToken = default)
    {
        var parameters = new Dictionary<string, DsmParameter>
        {
            ["user_reading"] = DsmParameter.Boolean(true),
            ["need_auto_smallupdate"] = DsmParameter.Boolean(true),
            ["need_promotion"] = DsmParameter.Boolean(true),
        };
        using var envelope = await _transport.ReadAsync(UpgradeServerApi, "check", parameters, cancellationToken: cancellationToken).ConfigureAwait(false);
        return OnlineUpdate.Parse(envelope.RequireData());
    }

    /// <summary>
    /// Whether DSM already holds a downloaded update (<c>SYNO.Core.Upgrade status</c> v1, the read DSM's own client makes before "Update now";
    /// measured on DSM 7.4.1-90080, see <see cref="DsmStagedUpdate"/>). Read only. The request that installs such an update was not measured,
    /// so the program reports this state and leaves the installation to DSM.
    /// </summary>
    public async Task<DsmStagedUpdate> ReadStagedUpdateAsync(CancellationToken cancellationToken = default)
    {
        using var envelope = await _transport.ReadAsync(UpgradeApi, "status", cancellationToken: cancellationToken).ConfigureAwait(false);
        return DsmStagedUpdate.Parse(envelope.RequireData());
    }

    /// <summary>
    /// Makes the NAS download the update itself and waits until it has been staged; progress is reported in percent. The staged update is then
    /// handled exactly like an uploaded file (pre-check, start). Throws <see cref="DsmErrorKind.UnsupportedApi"/> when the NAS has no such API.
    /// </summary>
    public Task DownloadOnlineUpdateAsync(IProgress<int?>? progress, TimeSpan pollInterval, CancellationToken cancellationToken = default) =>
        DownloadOnlineUpdateAsync(progress, DsmUpgradeDownloadPolicy.Default with { PollInterval = pollInterval }, cancellationToken);

    /// <summary>Clock of the bounded download following (tests inject a manual one).</summary>
    public TimeProvider Time { get; set; } = TimeProvider.System;

    /// <summary>
    /// The download start is sent once; its following is bounded: it stops with <see cref="DsmUpgradeException"/> when the NAS
    /// reports a failure status (<see cref="DsmUpgradeIssue.DownloadFailed"/>; the status words are not measured), when the percentage did not
    /// change for <see cref="DsmUpgradeDownloadPolicy.NoProgressLimit"/> or after <see cref="DsmUpgradeDownloadPolicy.Deadline"/>; a network failure
    /// of the status read is tolerated <see cref="DsmUpgradeDownloadPolicy.TolerableStatusFailures"/> times in a row. Stopping to follow does not
    /// stop the NAS's download (no measured request does).
    /// </summary>
    public async Task DownloadOnlineUpdateAsync(IProgress<int?>? progress, DsmUpgradeDownloadPolicy policy, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(policy);
        await _transport.PerformAsync(UpgradeDownloadApi, "start", cancellationToken: cancellationToken).ConfigureAwait(false);
        var startedAt = Time.GetTimestamp();
        var changedAt = startedAt;
        int? lastPercent = null;
        var failures = 0;
        while (true)
        {
            UpgradeProgress state;
            string? status;
            try
            {
                using var envelope = await _transport.ReadAsync(UpgradeDownloadApi, "status", cancellationToken: cancellationToken).ConfigureAwait(false);
                var data = envelope.RequireData();
                state = UpgradeProgress.Parse(data);
                status = Flex.String(data, "status")?.ToLowerInvariant();
                failures = 0;
            }
            catch (DsmException ex) when (ex.Kind == DsmErrorKind.Network && ++failures <= policy.TolerableStatusFailures)
            {
                state = new UpgradeProgress(null, false);
                status = null;
            }

            if (failures == 0)
            {
                progress?.Report(state.Percentage);
                if (state.IsFinished || state.Percentage == 100)
                {
                    return;
                }

                if (status is "error" or "failed" or "fail")
                {
                    throw new DsmUpgradeException(DsmUpgradeIssue.DownloadFailed, "The NAS could not download the update.");
                }

                if (state.Percentage is { } percent && percent != lastPercent)
                {
                    lastPercent = percent;
                    changedAt = Time.GetTimestamp();
                }
            }

            if (Time.GetElapsedTime(startedAt) >= policy.Deadline)
            {
                throw new DsmUpgradeException(DsmUpgradeIssue.DownloadDeadline, "Following the online download stopped at its time limit.");
            }

            if (lastPercent is not null && Time.GetElapsedTime(changedAt) >= policy.NoProgressLimit)
            {
                throw new DsmUpgradeException(DsmUpgradeIssue.DownloadStalled, "The online download reported no progress.");
            }

            await Task.Delay(policy.PollInterval, Time, cancellationToken).ConfigureAwait(false);
        }
    }
}
