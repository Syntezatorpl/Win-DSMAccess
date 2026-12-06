using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>
/// Looks at the copies of the session's opened files every <see cref="Interval"/> on the UI thread while there are any, so their changes are
/// saved wherever the user works; stops with the session.
/// </summary>
internal sealed class OpenedFilesUi : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(2);

    private readonly System.Windows.Forms.Timer _timer = new() { Interval = (int)Interval.TotalMilliseconds };
    private bool _disposed;

    public OpenedFilesUi(OpenedFileTracker tracker)
    {
        Tracker = tracker;
        _timer.Tick += (_, _) => Tracker.Poll();
        tracker.Changed += OnChanged;
    }

    public OpenedFileTracker Tracker { get; }

    /// <summary>Raised on the UI thread, which is where the tracker runs.</summary>
    private void OnChanged(object? sender, EventArgs e)
    {
        if (!_disposed)
        {
            _timer.Enabled = Tracker.Files.Count > 0;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Tracker.Changed -= OnChanged;
        _timer.Dispose();
    }
}

/// <summary>
/// The NAS files opened in programs of this computer during the session: the state of each copy, and the user's decisions about it (save now,
/// or replace the NAS file after a conflict; open again; remove the copy). The list follows the session's tracker in place, without moving the
/// focus or the selection; outcomes of saves are announced by the operations of the session, like every other transfer.
/// </summary>
internal sealed class OpenedFilesForm : Form
{
    private readonly AppSession _session;
    private readonly OpenedFileTracker _tracker;
    private readonly ListView _list;
    private readonly TextBox _details;
    private readonly Button _save;
    private readonly Button _openAgain;
    private readonly Button _remove;

    public OpenedFilesForm(AppSession session)
    {
        _session = session;
        _tracker = session.OpenedFiles;
        DialogUi.Setup(this, Strings.OpenedTitle, new Size(760, 460));

        var label = DialogUi.Caption(Strings.OpenedListLabel);
        _list = DialogUi.Table(Strings.OpenedListName, Strings.OpenedListDescription, false,
            (Strings.OpenedColFile, 300), (Strings.OpenedColNasPath, 220), (Strings.OpenedColCopy, 300));
        var detailsLabel = DialogUi.Caption(Strings.OpenedDetailsLabel);
        _details = DialogUi.ReadOnlyText(Strings.OpenedDetailsName, true, LogicalToDeviceUnits(120));
        _save = DialogUi.Action(Strings.OpenedSave, Strings.OpenedSaveName);
        _openAgain = DialogUi.Action(Strings.OpenedOpenAgain, Strings.OpenedOpenAgainName);
        _remove = DialogUi.Action(Strings.OpenedRemove, Strings.OpenedRemoveName);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);

        _save.Click += (_, _) => _ = SaveSelectedAsync();
        _openAgain.Click += (_, _) => OpenSelected();
        _remove.Click += (_, _) => RemoveSelected();
        close.Click += (_, _) => Close();
        _list.ItemActivate += (_, _) => OpenSelected();
        _list.KeyDown += (_, e) =>
        {
            if (e.KeyData == Keys.Delete)
            {
                e.Handled = e.SuppressKeyPress = true;
                RemoveSelected();
            }
        };
        ListSync.FollowSelection(_list, ShowSelection);

        DialogUi.Stack(this, _list, label, _list, detailsLabel, _details, DialogUi.ButtonRow(_save, _openAgain, _remove, close));
        AcceptButton = _openAgain;
        CancelButton = close;
        ActiveControl = _list;

        _tracker.Changed += OnTrackerChanged;
        FormClosed += (_, _) => _tracker.Changed -= OnTrackerChanged;
        Render();
        ListSync.FocusInitial(_list);
        ShowSelection();
    }

    private OpenedFile? Selected => _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<OpenedFile>().FirstOrDefault();

    /// <summary>Raised on the UI thread by the session's tracker: rows are rewritten in place.</summary>
    private void OnTrackerChanged(object? sender, EventArgs e)
    {
        if (!IsDisposed)
        {
            Render();
            ShowSelection();
        }
    }

    private void Render() =>
        ListSync.Apply(
            _list,
            _tracker.Files.Select(f => new GridRow(f.LocalPath, [Strings.OpenedRow(f), f.NasPath, f.LocalPath], f)).ToList(),
            reorder: false);

    /// <summary>The details of the selected copy and the commands it allows; with no files, how to open one.</summary>
    private void ShowSelection()
    {
        var file = Selected;
        DialogUi.ReplaceText(_details, file is not null ? Strings.OpenedDetails(file) : _tracker.Files.Count == 0 ? Strings.OpenedEmpty : Strings.OpenedNothingSelected);
        _save.Enabled = file is { State: not OpenedFileState.Missing, InSave: false };
        _openAgain.Enabled = file is not null && file.State != OpenedFileState.Missing;
        _remove.Enabled = file is not null;
    }

    private void Notify(string text, NoticeKind kind = NoticeKind.Warning)
    {
        DialogUi.ReplaceText(_details, text);
        CompletionSound.Play(kind);
        DialogUi.Announce(_details, text, kind);
    }

    private async Task SaveSelectedAsync()
    {
        if (Selected is not { } file)
        {
            Notify(Strings.OpenedNothingSelected);
            return;
        }

        // A copy the program does not save by itself replaces whatever the NAS holds now: the user confirms it, No is the default.
        var replace = file.State is OpenedFileState.Conflict or OpenedFileState.Uncertain;
        if (replace && !ConfirmDialog.Confirm(this, Strings.OpenedReplaceTitle, Strings.OpenedReplaceQuestion(file), Strings.OpenedReplaceAction, destructive: true))
        {
            return;
        }

        var result = await _tracker.SaveNowAsync(file, replace);
        if (IsDisposed)
        {
            return;
        }

        switch (result.Outcome)
        {
            case SaveRequestOutcome.Ran:
                ShowSelection(); // the operations of the session announce the outcome and keep it in the history
                break;
            case SaveRequestOutcome.NothingToSave:
                Notify(Strings.OpenedNothingToSave(file.Name), NoticeKind.Result);
                break;
            case SaveRequestOutcome.Busy:
                Notify(Strings.FsOperationBusy(_session.FileGate.Current));
                break;
            case SaveRequestOutcome.Conflict:
                Notify(result.Other is { Snapshot.IsActive: true } other ? Strings.OpConflictActive(other.Snapshot)
                    : result.Other is null ? Strings.OpShuttingDown
                    : Strings.OpenedEarlierUncertain);
                break;
            case SaveRequestOutcome.LocalProblem:
                Notify(Strings.OpenedCopyUnreadable(file.Name, FileStationForm.ErrorText(result.Error!)), NoticeKind.Failure);
                break;
            default:
                Notify(Strings.OpenedSaveNotNow);
                break;
        }
    }

    private void OpenSelected()
    {
        if (Selected is not { } file)
        {
            Notify(Strings.OpenedNothingSelected);
            return;
        }

        if (FileLauncher.Open(file.LocalPath) is { } error)
        {
            Notify(Strings.FsLaunchFailed(file.Name, FileStationForm.ErrorText(error), file.LocalPath), NoticeKind.Failure);
        }
    }

    private void RemoveSelected()
    {
        if (Selected is not { } file)
        {
            Notify(Strings.OpenedNothingSelected);
            return;
        }

        if (file.InSave)
        {
            Notify(Strings.OpenedRemoveBusy);
            return;
        }

        var unsaved = _tracker.Unsaved().Contains(file);
        if (unsaved && !ConfirmDialog.Confirm(this, Strings.OpenedRemoveTitle, Strings.OpenedRemoveQuestion(file), Strings.OpenedRemoveAction, destructive: true))
        {
            return;
        }

        if (!_tracker.Remove(file, deleteCopy: false))
        {
            Notify(Strings.OpenedRemoveBusy);
            return;
        }

        var deleted = _tracker.Store.Delete(file.LocalPath);
        ListSync.Reselect(_list, null); // the neighbour of the removed row
        Notify(deleted ? Strings.OpenedRemoved(file.Name) : Strings.OpenedRemovedKept(file.Name, file.LocalPath), NoticeKind.Result);
        _list.Select();
    }
}
