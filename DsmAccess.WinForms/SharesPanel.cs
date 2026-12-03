using DsmAccess.Core.Administration;
using DsmAccess.Core.Common;
using DsmAccess.Core.Networking;
using DsmAccess.Core.SystemStorage;

namespace DsmAccess.WinForms;

/// <summary>"Udziały współdzielone i uprawnienia": list, create, edit, delete and permissions of shared folders.</summary>
internal sealed class SharesPanel : AdminPanel
{
    private readonly ListView _list;
    private readonly Button _new;
    private readonly Button _edit;
    private readonly Button _delete;
    private readonly Button _permissions;

    public SharesPanel(AppSession session)
        : base(session)
    {
        var label = DialogUi.Caption(Strings.SharesListLabel);
        _list = Table(
            Strings.SharesListName, Strings.SharesListDescription, false,
            (Strings.UsersColName, 140), (Strings.SharesColVolume, 90), (Strings.UsersColDescription, 200), (Strings.SharesColRecycle, 100), (Strings.SharesColEncryption, 130), (Strings.SharesColQuota, 100));
        // The quota column holds text such as "2 GB"; it sorts by the exact limit (unlimited last of the known, unknown at the end)
        ColumnSorter.SetNumeric(_list, 5, i => i.Tag is SharedFolder { QuotaKnown: true } share ? (share.QuotaMegabytes > 0 ? share.QuotaMegabytes : double.MaxValue / 2) : null);
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _new = DialogUi.Action(Strings.SharesNew, Strings.SharesNewName);
        _edit = DialogUi.Action(Strings.SharesEdit, Strings.SharesEditName);
        _delete = DialogUi.Action(Strings.SharesDelete, Strings.SharesDeleteName);
        _permissions = DialogUi.Action(Strings.SharesPermissions, Strings.SharesPermissionsName);

        _new.Click += (_, _) => _ = CreateAsync();
        _edit.Click += (_, _) => _ = EditAsync();
        _delete.Click += (_, _) => _ = DeleteAsync();
        _permissions.Click += (_, _) => OpenPermissions();
        _list.ItemActivate += (_, _) => _ = EditAsync();
        ListSync.FollowSelection(_list, UpdateButtons);
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Delete && _delete.Enabled)
            {
                e.Handled = e.SuppressKeyPress = true;
                _ = DeleteAsync();
            }
        };
        UpdateButtons();
        Arrange(_list, label, _list, statusLabel, StatusBox, DialogUi.ButtonRow(_new, _edit, _delete, _permissions));
    }

    public override string Title => Strings.AdminSecShares;

    private SharedFolder? Current => _list.SelectedItems.Count == 0 ? null : (SharedFolder)_list.SelectedItems[0].Tag!;

    public override void FocusMain() => _list.Select();

    public override async Task LoadAsync()
    {
        var shares = await TryLoadAsync(t => Service.ListSharesAsync(t));
        if (shares is null)
        {
            return;
        }

        var key = Current?.Name;
        var rows = shares.Select(s => new GridRow(
            s.Name,
            [s.Name, s.VolumePath is { } v && v.StartsWith("/volume", StringComparison.Ordinal) && int.TryParse(v[7..], out var n) ? Strings.SysVolumeName(n) : Formatters.OrDash(s.VolumePath),
                Formatters.OrDash(s.Description), s.RecycleBin ? Strings.Yes : Strings.No,
                s.Encryption switch { 1 => Strings.SharesEncryptedLocked, 2 => Strings.SharesEncrypted, _ => Strings.No },
                !s.QuotaKnown ? Strings.SharesQuotaUnknown : s.QuotaMegabytes > 0 ? QuotaText(s.QuotaMegabytes) : Formatters.Dash],
            s)).ToList();
        ListSync.Apply(_list, rows, reorder: true);
        ListSync.Reselect(_list, key);

        SetStatus(Strings.SharesCount(shares.Count));
        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var share = Current;
        _edit.Enabled = share is { VolumePath: not null };
        _delete.Enabled = share is not null;
        _permissions.Enabled = share is not null;
    }

    private async Task<(List<string> Labels, List<string> Paths)> LoadVolumesAsync()
    {
        var labels = new List<string>();
        var paths = new List<string>();
        try
        {
            var storage = await new SystemService(Session.Transport).LoadStorageAsync(Token);
            foreach (var n in storage.Volumes.Where(v => v.Number is not null).Select(v => v.Number!.Value).Order())
            {
                paths.Add("/volume" + n);
                labels.Add(Strings.SysVolumeName(n));
            }
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            // A volume that was not read is not made up: the form opens with an empty "Wolumen" list that refuses to save and
            // says why, and the status box names the reason. The old default "/volume1" put a share on a volume nobody had seen.
            SetStatus(Strings.SharesVolumesUnreadable(AdminText.Reason(ex)));
        }
        catch (Exception)
        {
            // Cancelled: the window is closing.
        }

        return (labels, paths);
    }

    /// <summary>Exact text of a limit in its largest exact unit (500 MB, 1536 MB, 2 GB), never rounded.</summary>
    internal static string QuotaText(long megabytes)
    {
        var (amount, unit) = ShareQuota.Exact(megabytes);
        return amount.ToString("N0", System.Globalization.CultureInfo.CurrentCulture) + " " + unit switch
        {
            QuotaUnit.Megabytes => "MB",
            QuotaUnit.Gigabytes => "GB",
            _ => "TB",
        };
    }

    /// <summary>Creates a folder; a refused creation reopens the form with the values typed. A lost answer reads the list first.</summary>
    private async Task CreateAsync()
    {
        var (labels, paths) = await LoadVolumesAsync();
        ShareDraft? previous = null;
        while (ShowDialog(null, labels, paths, previous) is { } draft)
        {
            Exception? failure = null;
            if (await RunAsync(() => Service.CreateShareAsync(draft, Token), ex =>
                {
                    failure = ex;
                    return Strings.SharesSaveFailedKept(AdminText.Reason(ex));
                }))
            {
                await LoadAsync();
                ListSync.Focus(_list, draft.Name);
                _list.Select();
                ReportResult(Strings.SharesCreated(draft.Name));
                return;
            }

            if (IsDisposed || SessionUi.Ended || failure is null)
            {
                return;
            }

            if (!DsmException.ProvesNotApplied(failure))
            {
                // The answer was lost: the folder may exist now. It is never created a second time on its own; the list shows what the NAS holds.
                await LoadAsync();
                if (Find(draft.Name) is not null)
                {
                    ListSync.Focus(_list, draft.Name);
                    _list.Select();
                    return;
                }
            }

            previous = draft;
        }
    }

    private SharedFolder? Find(string name) =>
        _list.Items.Cast<ListViewItem>().Select(i => i.Tag).OfType<SharedFolder>().FirstOrDefault(s => s.Name.Equals(name, StringComparison.Ordinal));

    /// <summary>
    /// Edits a folder. The service refuses a field another administrator changed since the list was read; after any failure the list
    /// is read again and the form reopens with the user's edits on top of what the NAS holds now (<see cref="ShareDraft.Rebase"/>).
    /// </summary>
    private async Task EditAsync()
    {
        if (Current is not { VolumePath: not null } share)
        {
            return;
        }

        var original = share;
        ShareDraft? previous = null;
        while (ShowDialog(original, [], [], previous) is { } draft)
        {
            var sent = false;
            Exception? failure = null;
            try
            {
                sent = await Service.UpdateShareAsync(original, draft, Token);
            }
            catch (Exception ex) when (DsmException.IsCancellation(ex))
            {
                return;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                failure = ex;
            }

            await LoadAsync();
            ListSync.Focus(_list, original.Name);
            if (failure is null)
            {
                _list.Select();
                ReportResult(sent ? Strings.SharesUpdated(original.Name) : Strings.UsersNoChanges);
                return;
            }

            if (IsDisposed || SessionUi.Ended)
            {
                return;
            }

            var message = Strings.SharesSaveFailedKept(AdminText.Reason(failure));
            SetStatus(message);
            DialogUi.ShowError(FindForm(), Title, message);
            if (Find(original.Name) is not { VolumePath: not null } fresh)
            {
                return;
            }

            previous = draft.Rebase(original, fresh);
            original = fresh;
        }
    }

    /// <summary>
    /// The fields of the create window (<paramref name="original"/> null) or the edit window. The three advanced permissions ("Zabroń…")
    /// are offered only when editing: the creation request carries no field for them, so a box in the create window would change nothing.
    /// </summary>
    internal static List<DialogField> DialogFields(SharedFolder? original, List<string> volumeLabels, List<string> volumePaths, ShareDraft? previous,
        QuotaFields quota)
    {
        var creating = original is null;
        var o = original;
        var fields = new List<DialogField>();
        if (creating)
        {
            fields.Add(new TextField("name", Strings.SharesFieldName, Strings.SharesFieldNameName, previous?.Name ?? string.Empty));
            fields.Add(new ChoiceField("volume", Strings.SharesFieldVolume, Strings.SharesFieldVolumeName, [.. volumeLabels],
                previous is null ? 0 : Math.Max(0, volumePaths.IndexOf(previous.VolumePath))));
        }

        fields.Add(new TextField("description", Strings.UsersFieldDescription, Strings.UsersFieldDescriptionName, previous?.Description ?? o?.Description ?? string.Empty));
        fields.Add(new CheckField("recycle", Strings.SharesFieldRecycle, Strings.SharesFieldRecycleName, previous?.RecycleBin ?? o?.RecycleBin ?? true));
        fields.Add(new CheckField("recycleAdmin", Strings.SharesFieldRecycleAdmin, Strings.SharesFieldRecycleAdminName, previous?.RecycleBinAdminOnly ?? o?.RecycleBinAdminOnly ?? true));
        fields.Add(new CheckField("hidden", Strings.SharesFieldHidden, Strings.SharesFieldHiddenName, previous?.Hidden ?? o?.Hidden ?? false));
        fields.Add(new CheckField("hideUnreadable", Strings.SharesFieldHideUnreadable, Strings.SharesFieldHideUnreadableName, previous?.HideUnreadable ?? o?.HideUnreadable ?? false));
        fields.Add(new CheckField("compression", Strings.SharesFieldCompression, Strings.SharesFieldCompressionName, previous?.Compression ?? o?.Compression ?? false));
        if (creating)
        {
            fields.Add(new CheckField("checksum", Strings.SharesFieldChecksum, Strings.SharesFieldChecksumName, previous?.Checksum ?? false, Strings.SharesChecksumHint));
        }

        fields.AddRange(quota.Fields);
        if (!creating)
        {
            fields.Add(new CheckField("denyList", Strings.SharesFieldDisableList, Strings.SharesFieldDisableListName, previous?.DisableList ?? o!.DisableList));
            fields.Add(new CheckField("denyModify", Strings.SharesFieldDisableModify, Strings.SharesFieldDisableModifyName, previous?.DisableModify ?? o!.DisableModify));
            fields.Add(new CheckField("denyDownload", Strings.SharesFieldDisableDownload, Strings.SharesFieldDisableDownloadName,
                previous?.DisableDownload ?? o!.DisableDownload));
        }

        if (o is { UnreadableFields.Count: > 0 })
        {
            fields.Add(new NoteField("unreadable", Strings.SharesUnreadableLabel, Strings.SharesUnreadableName, Strings.SharesUnreadableNote(Strings.SharesUnreadableFieldNames(o.UnreadableFields))));
        }

        if (creating)
        {
            fields.Add(new TextField("key", Strings.SharesFieldKey, Strings.SharesFieldKeyName, previous?.EncryptionKey ?? string.Empty, true, Strings.SharesKeyHint));
            fields.Add(new TextField("keyConfirm", Strings.SharesFieldKeyConfirm, Strings.SharesFieldKeyConfirmName, previous?.EncryptionKey ?? string.Empty, true));
        }

        return fields;
    }

    private ShareDraft? ShowDialog(SharedFolder? original, List<string> volumeLabels, List<string> volumePaths, ShareDraft? previous = null)
    {
        var creating = original is null;
        var o = original;

        // Size limit: an explicit "no limit" state, a whole amount and a unit; the value is shown exactly in its largest exact unit.
        var quota = QuotaFields.For(o, previous);
        var fields = DialogFields(o, volumeLabels, volumePaths, previous, quota);

        using var dialog = new FieldsDialog(
            creating ? Strings.SharesCreateTitle : Strings.SharesEditTitle(o!.Name),
            fields,
            creating ? Strings.UsersCreate : Strings.UsersSave,
            creating ? Strings.UsersCreateName : Strings.UsersSaveName,
            v =>
            {
                var check = new FieldCheck();
                if (creating)
                {
                    var typed = ((string)v["name"]).Trim();
                    if (typed.Length == 0)
                    {
                        check.Add("name", Strings.SharesNeedName);
                    }
                    else if (RemoteNames.Check(typed, RemoteNameKind.ShareName) is { } badName)
                    {
                        check.Add("name", Strings.Input(badName));
                    }

                    // The encryption key is compared and measured exactly as typed (no trimming of a secret).
                    var key = (string)v["key"];
                    if (key.Length > 0 && key.Length < ShareDraft.MinimumKeyLength)
                    {
                        check.Add("key", Strings.SharesKeyTooShort(ShareDraft.MinimumKeyLength));
                    }

                    if (key.Length > 0 && !string.Equals(key, (string)v["keyConfirm"], StringComparison.Ordinal))
                    {
                        check.Add("keyConfirm", Strings.SharesKeyMismatch, "key");
                    }
                }

                if (quota.Problem(v) is { } quotaProblem)
                {
                    check.Add("quotaAmount", quotaProblem, "quotaMode", "quotaUnit");
                }

                return check;
            },
            unsavedAtStart: previous is not null);
        if (dialog.ShowDialog(FindForm()) != DialogResult.OK)
        {
            return null;
        }

        var x = dialog.Values;
        var (quotaMb, keepQuota) = quota.Read(x);
        var key = creating ? (string)x["key"] : null;
        return new ShareDraft(
            creating ? ((string)x["name"]).Trim() : o!.Name,
            creating ? volumePaths[(int)x["volume"]] : o!.VolumePath!,
            (string)x["description"],
            (bool)x["recycle"], (bool)x["recycleAdmin"], (bool)x["hidden"], (bool)x["hideUnreadable"], (bool)x["compression"],
            creating && (bool)x["checksum"], quotaMb, !creating && (bool)x["denyList"], !creating && (bool)x["denyModify"], !creating && (bool)x["denyDownload"],
            string.IsNullOrEmpty(key) ? null : key)
        {
            KeepQuota = keepQuota,
        };
    }

    private async Task DeleteAsync()
    {
        if (Current is not { } share || !ConfirmByTyping(Strings.SharesDeleteTitle, Strings.SharesDeleteWarning(share.Name), share.Name))
        {
            return;
        }

        if (await RunAsync(() => Service.DeleteShareAsync(share.Name, Token)))
        {
            await LoadAsync();
            _list.Select();
            ReportResult(Strings.SharesWasDeleted(share.Name));
        }
    }

    private void OpenPermissions()
    {
        if (Current is { } share)
        {
            using var form = SharePermissionsForm.ForFolder(Session, share.Name);
            form.ShowDialog(FindForm());
        }
    }
}

/// <summary>
/// The size-limit part of the shared-folder form: a mode ("Bez limitu", "Ograniczony", and "Bez zmian" when the NAS did not
/// report a readable limit), a whole amount and a unit. The initial values show the current limit exactly (<see cref="ShareQuota.Exact"/>), and
/// when the mode, amount and unit are left as shown the limit is returned exactly as it was (the earlier "keep the megabytes" fix), so an
/// untouched 500 MB is neither rounded nor removed; "Bez limitu" removes any limit, including one below 1 GB.
/// </summary>
internal sealed class QuotaFields
{
    public const int ModeNone = 0;
    public const int ModeLimited = 1;
    public const int ModeKeep = 2;

    private static readonly QuotaUnit[] Units = [QuotaUnit.Megabytes, QuotaUnit.Gigabytes, QuotaUnit.Terabytes];

    private readonly int[] _modes;
    private readonly int _initialMode;
    private readonly int _initialAmount;
    private readonly int _initialUnit;
    private readonly long _initialMegabytes;

    private QuotaFields(int[] modes, int initialMode, int initialAmount, int initialUnit, long initialMegabytes, List<DialogField> fields)
    {
        _modes = modes;
        _initialMode = initialMode;
        _initialAmount = initialAmount;
        _initialUnit = initialUnit;
        _initialMegabytes = initialMegabytes;
        Fields = fields;
    }

    public IReadOnlyList<DialogField> Fields { get; }

    /// <summary>Fields for a new folder (<paramref name="original"/> null) or an edit; <paramref name="previous"/> refills the user's earlier values.</summary>
    public static QuotaFields For(SharedFolder? original, ShareDraft? previous)
    {
        var unknown = original is { QuotaKnown: false };
        var keep = previous?.KeepQuota ?? unknown;
        var megabytes = previous?.QuotaMegabytes ?? original?.QuotaMegabytes ?? 0;
        var mode = keep && unknown ? ModeKeep : megabytes > 0 ? ModeLimited : ModeNone;
        var (amount, unit) = megabytes > 0 ? ShareQuota.Exact(megabytes) : (0, QuotaUnit.Gigabytes);
        var shownAmount = (int)Math.Min(amount, ShareQuota.MaxAmount);

        int[] modes = unknown ? [ModeKeep, ModeNone, ModeLimited] : [ModeNone, ModeLimited];
        var labels = modes.Select(m => m switch { ModeKeep => Strings.SharesQuotaKeepUnknown, ModeNone => Strings.SharesQuotaNone, _ => Strings.SharesQuotaLimited }).ToArray();
        var fields = new List<DialogField>
        {
            new ChoiceField("quotaMode", Strings.SharesFieldQuotaMode, Strings.SharesFieldQuotaModeName, labels, Array.IndexOf(modes, mode), Strings.SharesQuotaModeHint),
            new NumberField("quotaAmount", Strings.SharesFieldQuotaAmount, Strings.SharesFieldQuotaAmountName, 0, int.MaxValue, shownAmount),
            new ChoiceField("quotaUnit", Strings.SharesFieldQuotaUnit, Strings.SharesFieldQuotaUnitName, Units.Select(Strings.SharesQuotaUnits).ToArray(),
                Array.IndexOf(Units, unit), Strings.SharesQuotaUnitHint),
        };
        if (original is not null)
        {
            var current = !original.QuotaKnown ? Strings.SharesQuotaUnknown
                : original.QuotaMegabytes > 0 ? SharesPanel.QuotaText(original.QuotaMegabytes) : Strings.SharesQuotaNoneShown;
            fields.Add(new NoteField("quotaCurrent", Strings.SharesColQuota, Strings.SharesColQuota, Strings.SharesQuotaCurrent(current)));
        }

        return new QuotaFields(modes, mode, shownAmount, Array.IndexOf(Units, unit), megabytes, fields);
    }

    /// <summary>The validation message for the size limit, or null.</summary>
    public string? Problem(IReadOnlyDictionary<string, object> values)
    {
        if (_modes[(int)values["quotaMode"]] != ModeLimited || Untouched(values))
        {
            return null;
        }

        var amount = (int)values["quotaAmount"];
        if (amount <= 0)
        {
            return Strings.SharesQuotaNeedsAmount;
        }

        try
        {
            _ = ShareQuota.ToMegabytes(amount, Units[(int)values["quotaUnit"]]);
            return null;
        }
        catch (OverflowException)
        {
            return Strings.SharesQuotaTooLarge;
        }
    }

    /// <summary>The limit in megabytes and whether it is to be left unchanged; untouched fields give back the initial limit exactly.</summary>
    public (long Megabytes, bool Keep) Read(IReadOnlyDictionary<string, object> values)
    {
        var mode = _modes[(int)values["quotaMode"]];
        return mode switch
        {
            ModeKeep => (_initialMegabytes, true),
            ModeNone => (0, false),
            _ when Untouched(values) => (_initialMegabytes, false),
            _ => (ShareQuota.ToMegabytes((int)values["quotaAmount"], Units[(int)values["quotaUnit"]]), false),
        };
    }

    private bool Untouched(IReadOnlyDictionary<string, object> values) =>
        _modes[(int)values["quotaMode"]] == _initialMode && (int)values["quotaAmount"] == _initialAmount && (int)values["quotaUnit"] == _initialUnit && _initialMegabytes > 0;
}
