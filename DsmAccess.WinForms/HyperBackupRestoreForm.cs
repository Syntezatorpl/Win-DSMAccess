using DsmAccess.Core.FileStation;
using DsmAccess.Core.HyperBackup;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;

namespace DsmAccess.WinForms;

/// <summary>
/// Browser of one backup version: folders and files of the backup, "Restore to…", "Restore to original location…"
/// (with a confirmation whose safe choice is the default) and the download of a single file with "Anuluj transfer" / "Zamknij podgląd".
/// </summary>
internal sealed class HyperBackupRestoreForm : Form
{
    private enum SortMode
    {
        Name,
        Modified,
        Size,
    }

    private readonly AppSession _session;
    private readonly HyperBackupService _service;
    private readonly HyperBackupTask _task;
    private readonly HyperBackupVersion _version;
    private readonly FileListView _list;
    private readonly TextBox _location;
    private readonly TextBox _status;
    private readonly Button _open;
    private readonly Button _up;
    private readonly Button _top;
    private readonly Button _restoreTo;
    private readonly Button _restoreInPlace;
    private readonly Button _download;
    private readonly CancellationTokenSource _lifetime = new();
    private IReadOnlyList<HyperBackupDestination>? _destinations;
    private IReadOnlyList<HyperBackupEntry> _entries = [];
    private string _node = string.Empty;
    private SortMode _sort = SortMode.Name;
    private bool _ascending = true;
    private bool _loading;
    private bool _restoring;
    private bool _downloading;
    private int _generation;

    public HyperBackupRestoreForm(AppSession session, HyperBackupService service, HyperBackupTask task, HyperBackupVersion version)
    {
        _session = session;
        _service = service;
        _task = task;
        _version = version;
        DialogUi.Setup(this, Strings.HbRestoreTitle(task.Name, version.Completed), new Size(900, 640));

        var locationLabel = DialogUi.Caption(Strings.HbLocationLabel);
        _location = DialogUi.ReadOnlyText(Strings.HbLocationName, false);
        var listLabel = DialogUi.Caption(Strings.HbEntriesLabel);
        _list = new FileListView
        {
            View = View.Details,
            FullRowSelect = true,
            HideSelection = false,
            // One entry at a time: restoring several entries in one request is not a measured DSM contract.
            MultiSelect = false,
            TabStop = true,
            Dock = DockStyle.Fill,
            AccessibleName = Strings.HbEntriesName,
            AccessibleDescription = Strings.HbEntriesDescription,
        };
        _list.Columns.Add(Strings.HbColName, 300);
        _list.Columns.Add(Strings.HbColKind, 90);
        _list.Columns.Add(Strings.HbColSize, 110);
        _list.Columns.Add(Strings.HbColModified, 170);
        _list.Columns.Add(Strings.HbColState, 220);
        var statusLabel = DialogUi.Caption(Strings.CtStatusLabel);
        _status = DialogUi.ReadOnlyText(Strings.ToolsStatusName, false);

        _open = DialogUi.Action(Strings.HbOpen, Strings.HbOpenName);
        _up = DialogUi.Action(Strings.HbUp, Strings.HbUpName);
        _top = DialogUi.Action(Strings.HbTop, Strings.HbTopName);
        _restoreTo = DialogUi.Action(Strings.HbRestoreTo, Strings.HbRestoreToName, Strings.HbRestoreToDescription);
        _restoreInPlace = DialogUi.Action(Strings.HbRestoreInPlace, Strings.HbRestoreInPlaceName, Strings.HbRestoreInPlaceDescription);
        _download = DialogUi.Action(Strings.HbDownload, Strings.HbDownloadName, Strings.HbDownloadDescription);
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName);
        _open.Click += async (_, _) => await ActivateAsync(downloadFiles: false);
        _up.Click += async (_, _) => await GoUpAsync();
        _top.Click += async (_, _) => await NavigateAsync(string.Empty);
        _restoreTo.Click += async (_, _) => await RestoreToAsync();
        _restoreInPlace.Click += async (_, _) => await RestoreInPlaceAsync();
        _download.Click += async (_, _) => await DownloadAsync();
        close.Click += (_, _) => Close();

        _list.ItemActivate += async (_, _) => await ActivateAsync(downloadFiles: true);
        _list.SelectedIndexChanged += (_, _) => UpdateButtons();
        _list.ColumnClick += (_, e) => ChangeSort(e.Column);
        _list.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Back)
            {
                e.Handled = true;
                await GoUpAsync();
            }
            else if (e is { Control: true, Shift: true, KeyCode: Keys.D })
            {
                e.Handled = true;
                await DownloadAsync();
            }
        };
        _list.ContextMenuStrip = new ListContextMenu();
        foreach (var (text, button) in new[]
        {
            (Strings.HbOpen, _open), (Strings.HbRestoreTo, _restoreTo), (Strings.HbRestoreInPlace, _restoreInPlace), (Strings.HbDownload, _download),
            (Strings.HbUp, _up), (Strings.HbTop, _top),
        })
        {
            var item = new ToolStripMenuItem(text) { AccessibleName = Strings.Plain(text) };
            var target = button;
            item.Click += (_, _) => target.PerformClick();
            _list.ContextMenuStrip.Items.Add(item);
        }

        _list.ContextMenuStrip.Opening += (_, _) =>
        {
            var buttons = new[] { _open, _restoreTo, _restoreInPlace, _download, _up, _top };
            for (var i = 0; i < buttons.Length; i++)
            {
                _list.ContextMenuStrip.Items[i].Enabled = buttons[i].Enabled;
            }
        };

        DialogUi.Stack(
            this, _list, locationLabel, _location, listLabel, _list, statusLabel, _status,
            DialogUi.ButtonRow(_open, _up, _top, _restoreTo, _restoreInPlace, _download, close));
        AcceptButton = _open;
        CancelButton = close;
        ActiveControl = _list;
        UpdateButtons();

        Shown += async (_, _) => await NavigateAsync(string.Empty);
        FormClosed += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
        };
    }

    private IReadOnlyList<HyperBackupEntry> Selected() =>
        _list.SelectedItems.Cast<ListViewItem>().Select(i => i.Tag).OfType<HyperBackupEntry>().ToList();

    private void UpdateButtons()
    {
        var selected = Selected();
        var idle = !_loading && !_restoring;
        _open.Enabled = idle && selected is [{ IsFolder: true }];
        _up.Enabled = idle && _node.Length > 0;
        _top.Enabled = idle && _node.Length > 0;
        _restoreTo.Enabled = idle && selected.Count == 1;
        _restoreInPlace.Enabled = idle && selected.Count == 1;
        _download.Enabled = !_downloading && !_loading && selected is [{ IsFolder: false, IsDamaged: false }];
    }

    private string LocationText => _node.Length == 0 ? Strings.HbRoot : _node.Replace("/", " › ", StringComparison.Ordinal);

    private async Task NavigateAsync(string node)
    {
        if (_loading)
        {
            return;
        }

        var generation = ++_generation;
        _loading = true;
        UpdateButtons();
        SetStatus(Strings.HbRestoreLoading);
        try
        {
            var entries = node.Length == 0
                ? await _service.GetRootAsync(_task.TaskId, _version.VersionId, _lifetime.Token)
                : await _service.ListEntriesAsync(_task.TaskId, _version.VersionId, node, _lifetime.Token);
            if (generation != _generation || IsDisposed)
            {
                return;
            }

            _node = node;
            _entries = entries;
            _location.Text = LocationText;
            Populate(reorder: true);
            _list.SelectedItems.Clear();
            if (_list.Items.Count > 0)
            {
                ListSync.Focus(_list);
            }

            UiFocus.Move(_list, FocusCause.UserCommand); // a navigation the user asked for (or the first one of the opened window)
            var folders = entries.Count(e => e.IsFolder);
            SetStatus(entries.Count == 0 ? Strings.HbEmptyFolder : Strings.HbBrowseSummary(folders, entries.Count - folders, LocationText));
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            _entries = [];
            Populate(reorder: true);
            SetStatus(Strings.CtLoadFailed(FileStationForm.ErrorText(ex)));
            DialogUi.ShowError(this, Text, _status.Text);
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _loading = false;
                UpdateButtons();
            }
        }
    }

    private async Task GoUpAsync()
    {
        if (_node.Length > 0 && !_loading)
        {
            await NavigateAsync(HyperBackupPaths.Parent(_node));
        }
    }

    private async Task ActivateAsync(bool downloadFiles)
    {
        if (Selected() is not [{ } entry])
        {
            return;
        }

        if (entry.IsFolder)
        {
            await NavigateAsync(entry.Path);
        }
        else if (downloadFiles && !entry.IsDamaged && !_downloading)
        {
            await DownloadAsync();
        }
    }

    // ---------------------------------------------------------------- sorting

    private void ChangeSort(int column)
    {
        var mode = column switch
        {
            0 => SortMode.Name,
            2 => SortMode.Size,
            3 => SortMode.Modified,
            _ => (SortMode?)null,
        };
        if (mode is null)
        {
            return;
        }

        _ascending = mode != _sort || !_ascending;
        _sort = mode.Value;
        foreach (ColumnHeader header in _list.Columns)
        {
            var text = header.Tag as string ?? header.Text;
            header.Tag = text;
            header.Text = header.Index == column ? text + (_ascending ? Strings.HbSortAscending : Strings.HbSortDescending) : text;
        }

        Populate(reorder: true);
    }

    private IEnumerable<HyperBackupEntry> Sorted()
    {
        // Folders always come first; a missing value compares as -1.
        var folders = _entries.Where(e => e.IsFolder);
        var files = _entries.Where(e => !e.IsFolder);
        IEnumerable<HyperBackupEntry> Order(IEnumerable<HyperBackupEntry> items) => (_sort, _ascending) switch
        {
            (SortMode.Name, true) => items.OrderBy(e => e.Name, Core.Common.NaturalComparer.Instance),
            (SortMode.Name, false) => items.OrderByDescending(e => e.Name, Core.Common.NaturalComparer.Instance),
            (SortMode.Modified, true) => items.OrderBy(e => e.Modified?.ToUnixTimeSeconds() ?? -1),
            (SortMode.Modified, false) => items.OrderByDescending(e => e.Modified?.ToUnixTimeSeconds() ?? -1),
            (SortMode.Size, true) => items.OrderBy(e => e.Size ?? -1),
            _ => items.OrderByDescending(e => e.Size ?? -1),
        };
        return Order(folders).Concat(Order(files));
    }

    private void Populate(bool reorder)
    {
        var rows = Sorted().Select(e => new GridRow(
            e.Path,
            [
                e.Name,
                e.IsFolder ? Strings.HbKindFolder : Strings.HbKindFile,
                e.IsFolder || e.Size is null ? Formatters.Dash : Formatters.DecimalBytes(e.Size),
                e.Modified is { } m ? Formatters.DateShort(m.LocalDateTime) : Formatters.Dash,
                Strings.HbCondition(e),
            ],
            e)).ToList();
        ListSync.Apply(_list, rows, reorder);
        UpdateButtons();
    }

    // ---------------------------------------------------------------- restore

    private async Task RestoreToAsync()
    {
        var selection = Selected();
        if (selection.Count != 1)
        {
            SetStatus(Strings.HbNoSelection);
            return;
        }

        try
        {
            _destinations ??= await _service.ListDestinationsAsync(_lifetime.Token);
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            ShowError(Strings.HbRestoreFailed(Strings.HbOptionsTitle, FileStationForm.ErrorText(ex)));
            return;
        }
        catch (Exception)
        {
            return;
        }

        if (_destinations.Count == 0)
        {
            ShowError(Strings.HbNoDestination);
            return;
        }

        using var picker = new NasFolderPickerForm(_session, string.Empty, allowCreate: true);
        if (picker.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var sharePath = picker.SelectedPath;
        var physical = HyperBackupPaths.PhysicalPath(sharePath, _destinations);
        if (physical is null)
        {
            ShowError(Strings.HbNotInShare(sharePath));
            return;
        }

        using var options = new FieldsDialog(
            Strings.HbOptionsTitle,
            [
                new NoteField("statement", Strings.HbOptionsNoteLabel, Strings.HbOptionsNoteName, Strings.HbOptionsStatement(Strings.HbItems(selection), sharePath) + "\r\n\r\n" + Strings.HbOptionsNote(sharePath)),
                new CheckField("overwrite", Strings.HbOverwriteLabel, Strings.HbOverwriteName, false),
            ],
            Strings.HbRestoreButton,
            Strings.HbRestoreButtonName);
        if (options.ShowDialog(this) != DialogResult.OK)
        {
            return;
        }

        var overwrite = (bool)options.Values["overwrite"];
        var sources = selection.Select(e => e.Path).ToList();
        _restoring = true;
        UpdateButtons();
        SetStatus(Strings.HbRestoreBusy);
        try
        {
            await _service.CopyAsync(_task.TaskId, _version.VersionId, _node, sources, physical, overwrite, _lifetime.Token);
            Outcome(NoticeKind.Result, Strings.HbRestored(selection, sharePath));
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            Failed(ex is DsmException { Code: 4462 } ? Strings.HbRestoreExists(sharePath) : Strings.HbRestoreFailed(sharePath, FileStationForm.ErrorText(ex)));
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _restoring = false;
                UpdateButtons();
            }
        }
    }

    private async Task RestoreInPlaceAsync()
    {
        var selection = Selected();
        if (selection.Count != 1)
        {
            SetStatus(Strings.HbNoSelection);
            return;
        }

        // Destructive: the safe choice (Cancel) is the default and Esc button.
        if (!ConfirmDialog.Confirm(this, Strings.HbInPlaceTitle, Strings.HbInPlaceMessage(selection, _node), Strings.HbInPlaceAction(selection), destructive: true))
        {
            return;
        }

        _restoring = true;
        UpdateButtons();
        SetStatus(Strings.HbRestoringInPlace(Strings.HbItems(selection)));
        try
        {
            await _service.RestoreInPlaceAsync(_task.TaskId, _version.VersionId, _node, selection[0].Path, _lifetime.Token);
            Outcome(NoticeKind.Result, Strings.HbRestoredInPlace(selection));
        }
        catch (Exception ex) when (!DsmException.IsCancellation(ex) && !IsDisposed)
        {
            Failed(Strings.HbInPlaceFailed(FileStationForm.ErrorText(ex)));
        }
        catch (Exception)
        {
            return;
        }
        finally
        {
            if (!IsDisposed)
            {
                _restoring = false;
                UpdateButtons();
            }
        }
    }

    // ---------------------------------------------------------------- download

    private async Task DownloadAsync()
    {
        if (Selected() is not [{ IsFolder: false, IsDamaged: false } entry] || _downloading)
        {
            return;
        }

        // entry.Name stays the NAS name for the request; only the proposal in the dialog is made Windows-safe.
        using var dialog = new SaveFileDialog { Title = Strings.HbSaveTitle, FileName = SaveTargets.Suggest(entry.Name), OverwritePrompt = true, CheckPathExists = true };
        if (dialog.ShowDialog(this) != DialogResult.OK || !SaveTargets.Accept(this, dialog.FileName))
        {
            return;
        }

        var destination = dialog.FileName;
        _downloading = true;
        UpdateButtons();
        SetStatus(Strings.HbDownloading(entry.Name));
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        var progressForm = new TransferProgressForm(Strings.HbDownloadTitle(entry.Name), cts);
        progressForm.Show(this);
        progressForm.FormClosed += (_, _) => progressForm.Dispose();
        var progress = new Progress<TransferProgress>(p =>
            progressForm.Report(new FileTransferStatus(entry.Name, p.CompletedBytes, p.TotalBytes, p.CompletedBytes, p.TotalBytes ?? 0, 1, 1)));
        string message;
        var success = false;
        var cancelled = false;
        try
        {
            await _service.DownloadAsync(_task.TaskId, _version.VersionId, _node, entry.Path, entry.Name, destination, progress, cts.Token);
            message = Strings.HbDownloaded(entry.Name);
            success = true;
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            // "Anuluj transfer" (or the window closing): the temporary file is gone and an existing destination is untouched.
            message = Strings.HbDownloadCancelled(entry.Name);
            cancelled = true;
        }
        catch (Exception ex)
        {
            message = Strings.HbDownloadFailed(entry.Name, FileStationForm.ErrorText(ex));
        }

        _downloading = false;
        var kind = success ? NoticeKind.Result : cancelled ? NoticeKind.Warning : NoticeKind.Failure;
        _session.Notices.Record(kind, message, Strings.HbTitle); // kept even when this window or the preview closed first
        if (IsDisposed)
        {
            progressForm.Dispose();
            return;
        }

        UpdateButtons();
        SetStatus(message);
        PresentDownload(progressForm, message, kind);
    }

    /// <summary>
    /// The end of a download: stored in the preview (when it is still open) and in this window's status box, and announced in its category
    /// from where the user can read it. No modal message opens unless the failure is in the preview the user is looking at; a preview closed
    /// before the outcome does not lead to a message box over this window.
    /// </summary>
    internal DownloadOutcomeShown PresentDownload(TransferProgressForm progressForm, string message, NoticeKind kind)
    {
        if (!progressForm.IsDisposed)
        {
            var attending = progressForm.Visible && progressForm.ContainsFocus;
            progressForm.Complete(message, kind == NoticeKind.Result);
            if (kind == NoticeKind.Failure && attending)
            {
                DialogUi.ShowError(progressForm, Text, message);
                return DownloadOutcomeShown.Message;
            }

            if (progressForm.Visible)
            {
                DialogUi.Announce(progressForm.StatusBox, message, kind);
                CompletionSound.Play(kind);
                return DownloadOutcomeShown.InPreview;
            }

            progressForm.Dispose();
        }

        DialogUi.Announce(_status, message, kind);
        CompletionSound.Play(kind);
        return DownloadOutcomeShown.InWindow;
    }

    /// <summary>The status box (tests).</summary>
    internal TextBox StatusBox => _status;

    /// <summary>Rewrites the status box keeping the caret's line while the user reads it.</summary>
    private void SetStatus(string text) => DialogUi.ReplaceText(_status, text);

    /// <summary>The result of a restore the user asked for: status box, announcement, sound and an entry of the session's history.</summary>
    private void Outcome(NoticeKind kind, string text)
    {
        SetStatus(text);
        _session.Notices.Record(kind, text, Strings.HbTitle);
        CompletionSound.Play(kind);
        DialogUi.Announce(_status, text, kind);
    }

    /// <summary>A failed restore the user waits for (the buttons are disabled): status, history entry and the modal message.</summary>
    private void Failed(string text)
    {
        SetStatus(text);
        _session.Notices.Record(NoticeKind.Failure, text, Strings.HbTitle);
        ShowError(text);
    }

    private void ShowError(string message) => DialogUi.ShowError(this, Text, message);
}

/// <summary>Where <see cref="HyperBackupRestoreForm.PresentDownload"/> showed a download's end (tests).</summary>
internal enum DownloadOutcomeShown
{
    /// <summary>A modal message over the focused preview (a failure only).</summary>
    Message,

    /// <summary>In the visible preview, announced from it.</summary>
    InPreview,

    /// <summary>The preview was closed: in this window's status box, announced from it; no modal message.</summary>
    InWindow,
}
