using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>"Usługi plików": SMB, NFS, FTP and rsync. SMB has a full settings form, the others an on/off switch.</summary>
internal sealed class FileServicesPanel : AdminPanel
{
    private sealed record ServiceState(FileService Service, bool? Enabled, string? Error);

    private static readonly FileService[] All = [FileService.Smb, FileService.Nfs, FileService.Ftp, FileService.Rsync];

    private readonly ListView _list;
    private readonly Button _toggle;
    private readonly Button _settings;
    private readonly Dictionary<FileService, ServiceState> _states = [];

    public FileServicesPanel(AppSession session)
        : base(session)
    {
        var label = DialogUi.Caption(Strings.FsvListLabel);
        _list = Table(Strings.FsvListName, Strings.FsvListDescription, false, (Strings.FsvColService, 320), (Strings.UsersColStatus, 260));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _toggle = DialogUi.Action(Strings.FsvEnable, Strings.Plain(Strings.FsvEnable));
        _settings = DialogUi.Action(Strings.FsvSettings, Strings.FsvSettingsName);
        _toggle.Click += (_, _) => _ = ToggleAsync();
        _settings.Click += (_, _) => _ = OpenSettingsAsync();
        _list.ItemActivate += (_, _) => _ = OpenSettingsAsync();
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        UpdateButtons();
        Arrange(_list, label, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_toggle, _settings));
    }

    public override string Title => Strings.AdminSecFileServices;

    private FileService? Current => _list.SelectedItems.Count == 0 ? null : (FileService)_list.SelectedItems[0].Tag!;

    public override void FocusMain() => _list.Select();

    public override async Task LoadAsync()
    {
        foreach (var service in All)
        {
            await LoadStateAsync(service);
        }

        Render(true);
        var on = _states.Values.Count(s => s.Enabled == true);
        SetStatus(Strings.FsvSummary(on, All.Length));
    }

    /// <summary>Each service is read independently: one failure does not block the others.</summary>
    private async Task LoadStateAsync(FileService service)
    {
        try
        {
            _states[service] = new ServiceState(service, await Service.GetServiceEnabledAsync(service, Token), null);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _states[service] = new ServiceState(service, null, AdminText.Reason(ex));
        }
    }

    private void Render(bool reorder)
    {
        var key = Current;
        var rows = All.Where(_states.ContainsKey).Select(s =>
        {
            var st = _states[s];
            var text = st.Error ?? (st.Enabled switch { true => Strings.FsvOn, false => Strings.FsvOff, _ => Strings.FsvUnknown });
            return new GridRow(s.ToString(), [Strings.FsvName(s), text], s);
        }).ToList();
        ListSync.Apply(_list, rows, reorder);
        if (_list.SelectedItems.Count == 0)
        {
            ListSync.Focus(_list, key?.ToString());
        }

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var current = Current;
        var state = current is { } c && _states.TryGetValue(c, out var st) ? st : null;
        _toggle.Enabled = state?.Enabled is not null;
        _toggle.Text = state?.Enabled == true ? Strings.FsvDisable : Strings.FsvEnable;
        _toggle.AccessibleName = Strings.Plain(_toggle.Text);
        _settings.Visible = current == FileService.Smb;
    }

    private async Task ToggleAsync()
    {
        if (Current is not { } service || !_states.TryGetValue(service, out var state) || state.Enabled is not { } enabled)
        {
            return;
        }

        if (enabled && !Confirm(service == FileService.Smb ? Strings.FsvDisableSmbWarning : Strings.FsvDisableWarning, Strings.FsvDisableTitle))
        {
            return;
        }

        var ok = await RunAsync(() => Service.SetServiceEnabledAsync(service, !enabled, Token), ex => Strings.FsvFailedFor(Strings.FsvName(service), AdminText.Reason(ex)));
        await LoadStateAsync(service);
        Render(false);
        _list.Select();
        if (ok)
        {
            ReportResult(enabled ? Strings.FsvWasDisabled(Strings.FsvName(service)) : Strings.FsvWasEnabled(Strings.FsvName(service)));
        }
    }

    // ---------------------------------------------------------------- SMB

    /// <summary>
    /// SMB settings. The edit is based on one strict read of both settings (a failed or incomplete read opens nothing). Before an
    /// apply that weakens a protection the user is asked (default: nothing sent, the form opens again with the edits). The service reads the
    /// settings again and refuses another administrator's change instead of overwriting it; then the two groups are sent separately (DSM
    /// restarts Samba on every write) and the result names each. After any result the settings are read again; edits not on the NAS stay
    /// available ("Popraw i ponów…" opens the form with them on top of the current settings). Nothing is undone.
    /// </summary>
    private async Task OpenSettingsAsync()
    {
        if (Current != FileService.Smb)
        {
            return;
        }

        var (read, readError) = await TryReadSmbAsync();
        if (read is not { } baseline)
        {
            if (readError is not null)
            {
                var message = Strings.SmbLoadFailed(AdminText.Reason(readError));
                SetStatus(message);
                DialogUi.ShowError(FindForm(), Title, message);
            }

            return;
        }

        SmbSettings? pending = null;
        var pendingLog = false;
        while (true)
        {
            if (AskSmb(pending ?? baseline.Settings, pending is null ? baseline.LogsTransfers : pendingLog, unsaved: pending is not null) is not { } edit)
            {
                return;
            }

            var (draft, draftLog) = edit;
            if (draft.BasicEquals(baseline.Settings) && draft.AdvancedEquals(baseline.Settings) && draftLog == baseline.LogsTransfers)
            {
                ReportResult(Strings.SmbNoChange);
                return;
            }

            if (SmbSettings.Weakenings(baseline, draft, draftLog) is { Count: > 0 } weaker && !ConfirmWeaker(weaker))
            {
                (pending, pendingLog) = (draft, draftLog);
                continue;
            }

            AdminWriteResult result;
            try
            {
                result = await Service.ApplySmbChangesAsync(baseline, draft, draftLog, Token);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                // Nothing was sent: the read before the apply failed, or found another administrator's change.
                var nothing = Strings.SmbApplyNothingSent(AdminText.Reason(ex));
                SetStatus(nothing);
                DialogUi.ShowError(FindForm(), Title, nothing);
                if (IsDisposed || SessionUi.Ended || await TryReadSmbAsync() is not ({ } fresh, _))
                {
                    return;
                }

                (pending, pendingLog) = SmbSettings.ReconcileDraft(baseline, draft, draftLog, fresh);
                baseline = fresh;
                continue;
            }

            if (IsDisposed || result.Stop == AdminWriteStop.SessionEnded)
            {
                return;
            }

            // Always reread: the NAS may adjust values, and the next edit must start from what it kept.
            await LoadStateAsync(FileService.Smb);
            Render(false);
            var (current, currentError) = await TryReadSmbAsync();
            if (result.IsComplete)
            {
                _list.Select();
                ReportResult(Strings.SmbApplied);
                return;
            }

            var summary = Strings.AdmResultSummary(result) + " "
                + (current is null ? Strings.AdmStateNotReread(currentError is null ? string.Empty : AdminText.Reason(currentError)) : Strings.AdmStateReread);
            SetStatus(summary);
            if (current is null)
            {
                AdminWriteUi.ShowResult(FindForm(), Title, summary, result);
                return;
            }

            var (remaining, remainingLog) = SmbSettings.ReconcileDraft(baseline, draft, draftLog, current);
            var hasRemaining = !(remaining.BasicEquals(current.Settings) && remaining.AdvancedEquals(current.Settings) && remainingLog == current.LogsTransfers);
            if (!AdminWriteUi.ShowResult(FindForm(), Title, summary, result, hasRemaining ? Strings.AdmReviewRemaining : null))
            {
                _list.Select();
                return;
            }

            (baseline, pending, pendingLog) = (current, remaining, remainingLog);
        }
    }

    private async Task<(SmbState? State, Exception? Error)> TryReadSmbAsync()
    {
        try
        {
            return (await Service.GetSmbStateAsync(Token), null);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            return (null, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return (null, ex);
        }
    }

    /// <summary>The SMB form filled from <paramref name="shown"/> (the read settings or the user's kept edits); null when cancelled.</summary>
    private (SmbSettings Draft, bool LogsTransfers)? AskSmb(SmbSettings shown, bool shownLog, bool unsaved)
    {
        var advanced = shown.Clone();
        using var dialog = new FieldsDialog(
            Strings.SmbTitle,
            [
                new CheckField("enabled", Strings.SmbEnable, Strings.SmbEnableName, shown.Enabled, Strings.SmbEnableHint),
                new TextField("workgroup", Strings.SmbWorkgroupLabel, Strings.SmbWorkgroupName, shown.Workgroup),
                new CheckField("previous", Strings.SmbDenyPrevious, Strings.SmbDenyPreviousName, shown.DeniesPreviousVersions, Strings.SmbDenyPreviousHint),
                new CheckField("hide", Strings.SmbHideUnauthorized, Strings.SmbHideUnauthorizedName, shown.HidesUnauthorizedShares),
                new CheckField("log", Strings.SmbLogTransfers, Strings.SmbLogTransfersName, shownLog),
            ],
            Strings.SmbApply,
            Strings.SmbApplyName,
            v => FieldCheck.When(((string)v["workgroup"]).Trim().Length == 0 ? Strings.SmbWorkgroupEmpty : null, "workgroup"),
            unsavedAtStart: unsaved,
            extraButtons: [new ExtraButton(Strings.SmbAdvanced, Strings.SmbAdvancedName, d => { if (EditAdvanced(d, advanced)) { d.NoteExternalEdit(); } }, Strings.SmbAdvancedHint)]);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return null;
        }

        var v = dialog.Values;
        var draft = advanced.Clone();
        draft.Enabled = (bool)v["enabled"];
        draft.Workgroup = ((string)v["workgroup"]).Trim();
        draft.DeniesPreviousVersions = (bool)v["previous"];
        draft.HidesUnauthorizedShares = (bool)v["hide"];
        return (draft, (bool)v["log"]);
    }

    /// <summary>Lists what an apply would weaken; Enter and Esc (and the first focus) are Cancel, which sends nothing.</summary>
    private bool ConfirmWeaker(IReadOnlyList<SmbWeakening> weaker) =>
        FindForm() is { } owner && ConfirmDialog.Ask(owner, Strings.SmbWeakerTitle, Strings.SmbWeakerMessage, [Strings.SmbWeakerApply], destructive: true,
            listLabel: Strings.SmbWeakerListLabel, listName: Strings.SmbWeakerListName, listItems: weaker.Select(Strings.SmbWeakeningText).ToList()) == 0;

    /// <summary>
    /// The protocol choices of the advanced form: the usual values plus, when the NAS holds another valid value (minimum SMB3,
    /// maximum SMB1), that value marked as set on the NAS, so that saving the form unchanged keeps it instead of clamping it to a neighbour.
    /// </summary>
    internal static (string[] Labels, int[] Values) ProtocolChoices(bool minimum, int current)
    {
        var values = minimum ? new List<int> { 0, 1, 2 } : new List<int> { 1, 2, 3 };
        var usual = values.ToList();
        if (!values.Contains(current))
        {
            values.Insert(minimum ? values.Count : 0, current);
        }

        static string Label(int v) => v switch { 0 => Strings.SmbProto1, 1 => Strings.SmbProto2, 2 => Strings.SmbProto2Mtu, _ => Strings.SmbProto3 };
        return (values.Select(v => usual.Contains(v) ? Label(v) : Strings.SmbNasValue(Label(v))).ToArray(), values.ToArray());
    }

    private static readonly string[] ShownFlags =
    [
        "enable_op_lock", "enable_smb2_leases", "enable_smb3_directory_leasing", "enable_durable_handles", "enable_syno_catia", "enable_fruit_locking",
        "enable_local_master_browser", "enable_synotify", "enable_dirsort", "syno_wildcard_search", "enable_symlink", "enable_widelink", "enable_mask",
        "enable_aio_read", "enable_multichannel", "disable_strict_allocate", "enable_strict_sync", "enable_perf_chart", "enable_ntlmv1_auth",
        "enable_reset_on_zero_vc", "enable_enhance_log",
    ];

    /// <summary>Advanced SMB settings edit a copy; the NAS is written only by Apply on the main dialog.</summary>
    private static bool EditAdvanced(IWin32Window owner, SmbSettings settings)
    {
        var (minLabels, minValues) = ProtocolChoices(true, settings.Enums["smb_min_protocol"]);
        var (maxLabels, maxValues) = ProtocolChoices(false, settings.Enums["smb_max_protocol"]);
        var fields = new List<DialogField>
        {
            new ChoiceField("min", Strings.SmbMinLabel, Strings.SmbMinName, minLabels, Array.IndexOf(minValues, settings.Enums["smb_min_protocol"])),
            new ChoiceField("max", Strings.SmbMaxLabel, Strings.SmbMaxName, maxLabels, Array.IndexOf(maxValues, settings.Enums["smb_max_protocol"])),
            new ChoiceField("enc", Strings.SmbEncLabel, Strings.SmbEncName, [Strings.SmbEncDisabled, Strings.SmbEncClient, Strings.SmbEncForced], settings.Enums["smb_encrypt_transport"]),
            new ChoiceField("sign", Strings.SmbSignLabel, Strings.SmbSignName, [Strings.SmbSignSmb1, Strings.SmbSignClient, Strings.SmbSignForced], settings.Enums["enable_server_signing"]),
            new TextField("wins", Strings.SmbWinsLabel, Strings.SmbWinsName, settings.Wins),
        };
        foreach (var flag in ShownFlags)
        {
            fields.Add(new CheckField(flag, Strings.SmbFlagLabel(flag), Strings.Plain(Strings.SmbFlagLabel(flag)), settings.Flags[flag], Strings.SmbFlagHint(flag)));
        }

        // Forcing encryption while opportunistic locking is on makes DSM turn the locking off: that is explained once inside the form, so
        // that an answer of "no" does not close the form and throw every edit away. The second press of "Save" is the confirmation.
        var lockingExplained = false;
        var before = settings.Clone();
        using var dialog = new FieldsDialog(
            Strings.SmbAdvancedTitle,
            fields,
            Strings.SmbAdvancedSave,
            Strings.SmbAdvancedSaveName,
            v =>
            {
                var check = new FieldCheck();
                // The two protocol fields relate to each other: the error names both (the minimum is where the focus goes).
                if (minValues[(int)v["min"]] > maxValues[(int)v["max"]])
                {
                    check.Add("min", Strings.Input(new InputProblem("min", InputIssue.ProtocolRangeInverted, "max")), "max");
                }

                var forcesLockOff = (int)v["enc"] == 2 && (bool)v["enable_op_lock"];
                if (!forcesLockOff)
                {
                    lockingExplained = false;
                }
                else if (check.IsValid && !lockingExplained)
                {
                    lockingExplained = true;
                    check.Add("enc", Strings.SmbForceEncAgain, "enable_op_lock");
                }

                return check;
            });
        if (dialog.ShowDialog(owner) != DialogResult.OK)
        {
            return false;
        }

        var v = dialog.Values;
        var encryption = (int)v["enc"];
        var opLock = (bool)v["enable_op_lock"];
        if (encryption == 2 && opLock)
        {
            // DSM itself turns opportunistic locking off when encryption is forced (confirmed above).
            opLock = false;
        }

        settings.Enums["smb_min_protocol"] = minValues[(int)v["min"]];
        settings.Enums["smb_max_protocol"] = maxValues[(int)v["max"]];
        settings.Enums["smb_encrypt_transport"] = encryption;
        settings.Enums["enable_server_signing"] = (int)v["sign"];
        settings.Wins = ((string)v["wins"]).Trim();
        foreach (var flag in ShownFlags)
        {
            settings.Flags[flag] = (bool)v[flag];
        }

        settings.Flags["enable_op_lock"] = opLock;
        return !settings.AdvancedEquals(before);
    }
}
