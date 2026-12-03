using DsmAccess.Core.Administration;
using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Read/write/deny rights, either of one folder for all accounts or of one account for all folders.
/// Edits are drafts; Save sends only the changed rows, echoing <c>is_custom</c> back unchanged.
/// </summary>
internal sealed class SharePermissionsForm : Form
{
    private readonly AdministrationService _service;
    private readonly string? _share;
    private readonly string? _holder;
    private readonly string _holderType = SharePermission.UserType;
    private readonly ListView _list;
    private readonly TextBox _status;
    private readonly Button _save;
    private readonly Button[] _levelButtons;
    private readonly Dictionary<string, SharePermission> _baseline = [];
    private readonly Dictionary<string, SharePermission> _draft = [];
    private readonly CancellationTokenSource _lifetime = new();
    private bool _saving;

    private SharePermissionsForm(AppSession session, string? share, string? holder, string holderType)
    {
        _service = new AdministrationService(session.Transport);
        _share = share;
        _holder = holder;
        _holderType = holderType;
        var byFolder = share is not null;
        DialogUi.Setup(this, byFolder ? Strings.PermTitleFolder(share!) : Strings.PermTitleHolder(holder!), new Size(760, 520));

        var label = DialogUi.Caption(byFolder ? Strings.PermListLabelFolder : Strings.PermListLabelHolder);
        // The effective column is the last server-observed result, labelled as such, never a forecast of pending edits.
        _list = byFolder
            ? DialogUi.Table(Strings.PermListNameFolder, Strings.PermListDescriptionObserved, true, (Strings.PermColAccount, 200), (Strings.PermColKind, 90), (Strings.PermColOwn, 140), (Strings.PermColInherited, 140), (Strings.PermColEffectiveObserved, 220))
            : DialogUi.Table(Strings.PermListNameHolder, Strings.PermListDescriptionObserved, true, (Strings.PermColFolder, 240), (Strings.PermColOwn, 150), (Strings.PermColInherited, 150), (Strings.PermColEffectiveObserved, 220));
        var statusLabel = DialogUi.Caption(Strings.ToolsStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);

        var deny = DialogUi.Action(Strings.PermDeny, Strings.PermDenyName);
        var readWrite = DialogUi.Action(Strings.PermReadWrite, Strings.PermReadWriteName);
        var readOnly = DialogUi.Action(Strings.PermReadOnly, Strings.PermReadOnlyName);
        var none = DialogUi.Action(Strings.PermDefault, Strings.PermDefaultName, Strings.PermDefaultDescription);
        _levelButtons = [deny, readWrite, readOnly, none];
        _save = DialogUi.Action(Strings.PermSave, Strings.PermSaveName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        foreach (var b in _levelButtons)
        {
            b.Enabled = false;
        }

        _save.Enabled = false;

        deny.Click += (_, _) => SetLevel(PermissionLevel.NoAccess);
        readWrite.Click += (_, _) => SetLevel(PermissionLevel.ReadWrite);
        readOnly.Click += (_, _) => SetLevel(PermissionLevel.ReadOnly);
        none.Click += (_, _) => SetLevel(null);
        _save.Click += (_, _) => _ = SaveAsync();
        close.Click += (_, _) => Close();
        _list.SelectedIndexChanged += (_, _) =>
        {
            foreach (var b in _levelButtons)
            {
                b.Enabled = _list.SelectedItems.Count > 0 && !_saving;
            }
        };

        DialogUi.Stack(this, _list, label, _list, statusLabel, _status, DialogUi.ButtonRow(deny, readWrite, readOnly, none, _save, close));
        AcceptButton = _save;
        CancelButton = close;
        ActiveControl = _list;
        Shown += async (_, _) => await LoadAsync();
        FormClosing += (_, e) =>
        {
            if (_saving && e.CloseReason == CloseReason.UserClosing)
            {
                // Closing would cancel the save in flight and leave its outcome unknown: wait for the result.
                e.Cancel = true;
                _status.Text = Strings.PermStillSaving;
                return;
            }

            if (HasChanges && !_saving && !ConfirmDialog.YesNo(this, Text, Strings.PermDiscardConfirm))
            {
                e.Cancel = true;
                return;
            }

            _lifetime.Cancel();
        };
        FormClosed += (_, _) => _lifetime.Dispose();
    }

    public static SharePermissionsForm ForFolder(AppSession session, string share) => new(session, share, null, SharePermission.UserType);

    public static SharePermissionsForm ForHolder(AppSession session, string holder, bool isGroup) =>
        new(session, null, holder, isGroup ? SharePermission.GroupType : SharePermission.UserType);

    private static string Key(SharePermission p) => p.HolderType + ":" + p.Name;

    private bool HasChanges => _draft.Any(p => _baseline.TryGetValue(p.Key, out var b) && b.Granted != p.Value.Granted);

    private Task<IReadOnlyList<SharePermission>> ReadRowsAsync() => _share is not null
        ? _service.ListFolderPermissionsAsync(_share, _lifetime.Token)
        : _service.ListHolderPermissionsAsync(_holder!, _holderType, _lifetime.Token);

    private async Task LoadAsync()
    {
        try
        {
            var rows = await ReadRowsAsync();
            _baseline.Clear();
            _draft.Clear();
            foreach (var row in rows)
            {
                _baseline[Key(row)] = row;
                _draft[Key(row)] = row;
            }

            Render(rows.Select(Key).ToList());
            ListSync.Focus(_list);
            _status.Text = rows.Count == 0 ? Strings.PermEmpty : Strings.PermCount(rows.Count);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex))
        {
            _status.Text = Strings.AdminLoadFailed(AdminText.Reason(ex));
        }
        catch (Exception)
        {
            // Closed while loading.
        }
    }

    /// <summary>
    /// After a save (complete or not), reads the rights again and reconciles: the baseline becomes what the NAS holds now; edits the NAS
    /// does not hold yet stay in the draft (shown as changed), so Save sends only the remaining edits. Returns null when the read worked,
    /// otherwise its error (the old baseline and draft stay; the next save reads again before sending).
    /// </summary>
    private async Task<Exception?> ReconcileAsync(IReadOnlyCollection<SharePermission> baseline, IReadOnlyCollection<SharePermission> draft)
    {
        IReadOnlyList<SharePermission> rows;
        try
        {
            rows = await ReadRowsAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return ex;
        }

        var reconciled = PermissionDrafts.Reconcile(baseline, draft, rows);
        _baseline.Clear();
        _draft.Clear();
        foreach (var row in rows)
        {
            _baseline[Key(row)] = row;
            _draft[Key(row)] = reconciled[Key(row)];
        }

        Render(rows.Select(Key).ToList());
        return null;
    }

    private void Render(IReadOnlyList<string> order)
    {
        var rows = order.Select(key => new GridRow(key, Cells(_baseline[key], _draft[key], _share is not null), _draft[key])).ToList();
        ListSync.Apply(_list, rows, reorder: false);
        _save.Enabled = HasChanges && !_saving;
    }

    /// <summary>
    /// The cells of one row: explicit right from the draft (marked when changed), inherited right and the effective right of the last read
    /// (<paramref name="observed"/>), marked as read before the change while an edit is pending; it is never computed from the draft.
    /// </summary>
    internal static string[] Cells(SharePermission observed, SharePermission draft, bool byFolder)
    {
        var changed = observed.Granted != draft.Granted;
        // A pending edit says that it is not saved and what the NAS held at the last read ("Tylko odczyt; ostatni odczyt z NAS-a: brak
        // jawnego prawa (niezapisana zmiana)"); before, "(zmieniono)" could be read as a change already made on the NAS.
        var own = changed
            ? (draft.Granted is null ? Strings.PermNoOwnRight : LevelText(draft.Granted.Value))
              + Strings.PermLastReadOwn(observed.Granted is null ? Strings.PermNoOwnRight : LevelText(observed.Granted.Value)) + Strings.PermChangedSuffix
            : draft.Granted is null ? Formatters.Dash : LevelText(draft.Granted.Value);
        var inherited = observed.Inherited is null ? Formatters.Dash : LevelText(observed.Inherited.Value);
        var effective = LevelText(observed.Effective) + (changed ? Strings.PermEffectiveBeforeChange : string.Empty);
        return byFolder
            ? [draft.Name, draft.HolderType == SharePermission.GroupType ? Strings.PermKindGroup : Strings.PermKindUser, own, inherited, effective]
            : [draft.Name, own, inherited, effective];
    }

    private static string LevelText(PermissionLevel level) => level switch
    {
        PermissionLevel.NoAccess => Strings.PermLevelNone,
        PermissionLevel.ReadWrite => Strings.PermLevelReadWrite,
        _ => Strings.PermLevelReadOnly,
    };

    private void SetLevel(PermissionLevel? level)
    {
        var keys = _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Name).ToList();
        foreach (var key in keys)
        {
            _draft[key] = _draft[key] with { Granted = level };
        }

        // A live edit (reorder: false): the edited rows stay where they are, also when the list is sorted by the edited column.
        Render(ListSync.DataItems(_list).Select(i => i.Name).ToList());
        _status.Text = (level is null ? Strings.PermSetDefault(keys.Count) : Strings.PermSetLevel(keys.Count, LevelText(level.Value)))
            + " " + Strings.PermPendingCount(PermissionDrafts.Changed(_baseline.Values.ToList(), _draft.Values.ToList()).Count);
    }

    /// <summary>
    /// Sends the edits: the service reads the rights again first and sends only rows still as they were read (others are conflicts),
    /// one request per holder type. Then the rights are read again and reconciled; a partial result names every step, and the edits not yet on
    /// the NAS stay in the draft for a retry. Nothing is undone.
    /// </summary>
    private async Task SaveAsync()
    {
        var baseline = _baseline.Values.ToList();
        var draft = _draft.Values.ToList();
        var changed = PermissionDrafts.Changed(baseline, draft).Count;
        if (changed == 0)
        {
            _status.Text = Strings.PermNoChanges;
            return;
        }

        _saving = true;
        _save.Enabled = false;
        foreach (var b in _levelButtons)
        {
            b.Enabled = false;
        }

        AdminWriteResult? result = null;
        Exception? failure = null;
        try
        {
            result = _share is not null
                ? await _service.SaveFolderPermissionsAsync(_share, baseline, draft, _lifetime.Token)
                : await _service.SaveHolderPermissionsAsync(_holder!, _holderType, baseline, draft, _lifetime.Token);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            return;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            failure = ex; // the read before sending failed: nothing was sent
        }
        finally
        {
            _saving = false;
        }

        if (IsDisposed || result is { Stop: AdminWriteStop.SessionEnded })
        {
            return;
        }

        if (failure is not null)
        {
            var nothing = Strings.PermSaveNothingSent(AdminText.Reason(failure));
            _status.Text = nothing;
            DialogUi.ShowError(this, Text, nothing);
            _save.Enabled = HasChanges;
            UpdateLevelButtons();
            return;
        }

        var readError = await ReconcileAsync(baseline, draft);
        if (IsDisposed)
        {
            return;
        }

        UpdateLevelButtons();
        if (result!.IsComplete)
        {
            _status.Text = result.Steps.Count == 0 ? Strings.PermAlreadyOnNas(changed) : Strings.PermSaved(changed);
            _list.Select();
            return;
        }

        var message = Strings.AdmResultSummary(result) + " " + (readError is null ? Strings.AdmStateReread : Strings.AdmStateNotReread(AdminText.Reason(readError)));
        _status.Text = message;
        AdminWriteUi.ShowResult(this, Text, message, result);
        _list.Select();
    }

    private void UpdateLevelButtons()
    {
        foreach (var b in _levelButtons)
        {
            b.Enabled = _list.SelectedItems.Count > 0 && !_saving;
        }
    }
}
