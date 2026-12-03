using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// The operations of the session: every download, upload and NAS task started in this session, including those
/// whose window was closed. For the selected operation: show its preview, read its details (target, state, task id, last measured
/// progress, per-item results), request cancellation, or check an unknown outcome again without repeating the request. The list is
/// refreshed every second unless "Wstrzymaj odświeżanie widoku" is on; rows are updated in place so the selection stays.
/// <para>
/// The window also holds the session's event history (every recorded result, background completion, warning and failure of the
/// session, from every window), a focusable read-only box to which new entries are only appended, so the caret and the selection stay. Pausing
/// the view stops the rows and the details from changing; an operation that ends meanwhile is still announced and its outcome is in the history.
/// The command messages are in a focusable read-only box, not in a label.
/// </para>
/// </summary>
internal sealed class OperationsForm : Form
{
    private readonly OperationRegistry _registry;
    private readonly NoticeHistory? _history;
    private readonly ListView _list = new AccessibleListView();
    private readonly TextBox _details = new ReadOnlyTextBox();
    private readonly TextBox _events;
    private readonly TextBox _message;
    private readonly Button _preview = new();
    private readonly Button _cancel = new();
    private readonly Button _reconcile = new();
    private readonly Button _pause = new();
    private readonly Button _close = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 1000 };

    private bool _paused;
    private (int Id, OperationState State, bool Checking)? _detailsOf;

    /// <summary>Operations seen active at the last check: when one of them has ended, its outcome is announced.</summary>
    private readonly HashSet<int> _active = [];
    private bool _checkedOnce;

    public OperationsForm(OperationRegistry registry, NoticeHistory? history = null)
    {
        _registry = registry;
        _history = history;
        Text = Strings.OpsTitle;
        StartPosition = FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(820, 640), new Size(560, 480));
        MinimizeBox = false;
        ShowInTaskbar = false;

        var listLabel = new Label { Text = Strings.OpsListLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _list.View = View.Details;
        _list.FullRowSelect = true;
        _list.HideSelection = false;
        _list.MultiSelect = false;
        _list.TabStop = true;
        _list.Dock = DockStyle.Fill;
        _list.AccessibleName = Strings.OpsListName;
        _list.AccessibleDescription = Strings.OpsListDescription;
        _list.Columns.Add(Strings.OpsColOperation, 130);
        _list.Columns.Add(Strings.OpsColTarget, 360);
        _list.Columns.Add(Strings.OpsColState, 170);
        _list.Columns.Add(Strings.OpsColProgress, 120);
        _list.SelectedIndexChanged += (_, _) => ShowSelected(force: true);

        var detailsLabel = new Label { Text = Strings.OpsDetailsLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _details.Multiline = true;
        _details.ReadOnly = true;
        _details.TabStop = true;
        _details.ScrollBars = ScrollBars.Vertical;
        _details.Dock = DockStyle.Fill;
        _details.AccessibleName = Strings.OpsDetailsName;

        var eventsLabel = new Label { Text = Strings.HistoryLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _events = DialogUi.ReadOnlyText(Strings.HistoryName, true, 120);
        _events.AccessibleDescription = Strings.HistoryDescription;
        _events.MaxLength = 0; // appended with EM_REPLACESEL, which obeys the limit (the default 32,767 would cut a long history)
        _events.Text = HistoryText();
        _events.Select(0, 0); // the first focus does not select (and announce) the whole history

        var messageLabel = new Label { Text = Strings.OpsMessageLabel, UseMnemonic = true, AutoSize = true, TabStop = false };
        _message = DialogUi.ReadOnlyText(Strings.OpsMessageName, false);

        _preview.Text = Strings.OpsShowPreview;
        _preview.AccessibleName = Strings.OpsShowPreviewName;
        _cancel.Text = Strings.OpsCancel;
        _cancel.AccessibleName = Strings.OpsCancelName;
        _reconcile.Text = Strings.OpsReconcile;
        _reconcile.AccessibleName = Strings.OpsReconcileName;
        _reconcile.AccessibleDescription = Strings.OpsReconcileDescription;
        _pause.Text = Strings.ViewPause;
        _pause.AccessibleName = Strings.ViewPauseName;
        _pause.AccessibleDescription = Strings.ViewPauseDescription;
        _close.Text = Strings.Close;
        _close.AccessibleName = Strings.CloseName;
        foreach (var button in new[] { _preview, _cancel, _reconcile, _pause, _close })
        {
            button.AutoSize = true;
            button.UseMnemonic = true;
            button.TabStop = true;
        }

        _preview.Click += (_, _) => RequestPreview();
        _cancel.Click += (_, _) => CancelSelected();
        _reconcile.Click += (_, _) => ReconcileSelected();
        _pause.Click += (_, _) => TogglePause();
        _close.Click += (_, _) => Close();

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.LeftToRight, AutoSize = true, Dock = DockStyle.Fill, TabStop = false };
        buttons.Controls.AddRange([_preview, _cancel, _reconcile, _pause, _close]);

        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 9, Dock = DockStyle.Fill, Padding = new Padding(8) };
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 28));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 30));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        Control[] ordered = [listLabel, _list, detailsLabel, _details, eventsLabel, _events, messageLabel, _message, buttons];
        for (var i = 0; i < ordered.Length; i++)
        {
            ordered[i].TabIndex = i;
            layout.Controls.Add(ordered[i], 0, i);
        }

        _preview.TabIndex = 0;
        _cancel.TabIndex = 1;
        _reconcile.TabIndex = 2;
        _pause.TabIndex = 3;
        _close.TabIndex = 4;
        Controls.Add(layout);

        AcceptButton = _preview;
        CancelButton = _close;

        _timer.Tick += (_, _) => RefreshRows();
        if (_history is not null)
        {
            _history.Added += OnNoticeAdded;
        }

        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            if (_history is not null)
            {
                _history.Added -= OnNoticeAdded;
                _history.MarkSeen();
            }
        };
        Shown += (_, _) =>
        {
            _history?.MarkSeen();
            RefreshRows();
            if (_list.Items.Count > 0)
            {
                var last = _list.Items[^1];
                last.Selected = true;
                last.Focused = true;
                last.EnsureVisible();
            }

            // The initial focus of a view the user opened (not an automatic result).
            UiFocus.Move(_list, FocusCause.UserOpenedView);
            _timer.Start();
        };
    }

    /// <summary>The operation whose preview the user asked for (shown by the caller once this dialog is closed).</summary>
    public TrackedOperation? PreviewRequested { get; private set; }

    /// <summary>The history box, the message box and the view pause (tests).</summary>
    internal TextBox EventsBox => _events;

    internal TextBox MessageText => _message;

    internal Button PauseButton => _pause;

    internal bool Paused => _paused;

    private TrackedOperation? Selected => _list.SelectedItems.Count > 0 ? _list.SelectedItems[0].Tag as TrackedOperation : null;

    private string HistoryText()
    {
        if (_history is null)
        {
            return Strings.HistoryEmpty;
        }

        var entries = _history.Entries;
        var lines = new List<string>();
        if (_history.Removed > 0)
        {
            lines.Add(Strings.HistoryTrimmed(_history.Removed));
        }

        lines.AddRange(entries.Select(Strings.NoticeLine));
        return lines.Count == 0 ? Strings.HistoryEmpty : string.Join(Environment.NewLine, lines);
    }

    /// <summary>A new history entry: appended at the end; the reader's caret, selection and first visible line stay (no automatic following).</summary>
    private void OnNoticeAdded(object? sender, Notice notice)
    {
        if (IsDisposed)
        {
            return;
        }

        if (InvokeRequired)
        {
            try
            {
                BeginInvoke(() => OnNoticeAdded(sender, notice));
            }
            catch (InvalidOperationException)
            {
                // The window is closing.
            }

            return;
        }

        if (_events.Text == Strings.HistoryEmpty)
        {
            _events.Text = Strings.NoticeLine(notice);
            _events.Select(0, 0);
        }
        else
        {
            DialogUi.AppendLine(_events, Strings.NoticeLine(notice));
        }
    }

    /// <summary>
    /// One timer step (tests call it directly): operations that ended since the last step are announced, one notification each in its category,
    /// also while the view is paused; the rows and the details change only while it is not paused.
    /// </summary>
    internal void RefreshRows()
    {
        if (IsDisposed)
        {
            return;
        }

        var operations = _registry.Operations;
        var ended = new List<OperationSnapshot>();
        foreach (var operation in operations)
        {
            var s = operation.Snapshot;
            if (s.IsActive)
            {
                _active.Add(operation.Id);
            }
            else if (_active.Remove(operation.Id) && _checkedOnce)
            {
                ended.Add(s);
            }
        }

        _checkedOnce = true;
        if (!_paused)
        {
            UpdateRows(operations);
        }

        // The window that started an operation does not show its own message while this list is open: the list says it. Each outcome is its own
        // announcement in its category (important announcements never replace each other); the history holds them all.
        foreach (var s in ended)
        {
            DialogUi.Announce(_list, Strings.OpOutcome(s), OperationsUi.KindOf(s));
        }
    }

    private void UpdateRows(IReadOnlyList<TrackedOperation> operations)
    {
        _list.BeginUpdate();
        var rows = _list.Items.Cast<ListViewItem>().Where(r => r.Tag is TrackedOperation).ToDictionary(r => ((TrackedOperation)r.Tag!).Id);
        if (operations.Count > 0 && _list.Items.Count == 1 && _list.Items[0].Tag is null)
        {
            _list.Items.Clear();
        }

        foreach (var operation in operations)
        {
            var s = operation.Snapshot;

            // Screen readers read the first column of a row: it names the operation, its item and its state (NVDA check).
            string[] cells = [Strings.OpListItem(s), Strings.OpTargetCell(s.Target), Strings.OpState(s), ProgressCell(s)];
            if (rows.TryGetValue(operation.Id, out var row))
            {
                for (var c = 0; c < cells.Length; c++)
                {
                    if (row.SubItems[c].Text != cells[c])
                    {
                        row.SubItems[c].Text = cells[c];
                    }
                }
            }
            else
            {
                row = new ListViewItem(cells[0]) { Tag = operation };
                row.SubItems.Add(cells[1]);
                row.SubItems.Add(cells[2]);
                row.SubItems.Add(cells[3]);
                _list.Items.Add(row);
            }
        }

        if (operations.Count == 0 && _list.Items.Count == 0)
        {
            var empty = new ListViewItem(Strings.OpsEmpty);
            empty.SubItems.Add(string.Empty);
            empty.SubItems.Add(string.Empty);
            empty.SubItems.Add(string.Empty);
            _list.Items.Add(empty);
        }

        _list.EndUpdate();
        ShowSelected(force: false);
    }

    private static string ProgressCell(OperationSnapshot s) =>
        s.Progress?.Fraction is { } fraction ? string.Create(System.Globalization.CultureInfo.CurrentCulture, $"{Math.Round(fraction * 100):0}%") : string.Empty;

    /// <summary>
    /// Shows the details of the selected operation. While the details box has the focus it is rewritten only when the state changes,
    /// not for every progress step, so the reading position is kept.
    /// </summary>
    private void ShowSelected(bool force)
    {
        var operation = Selected;
        _preview.Enabled = operation is not null;
        _cancel.Enabled = operation?.CanCancel == true;
        _reconcile.Enabled = operation?.CanReconcile == true;
        if (operation is null)
        {
            if (force)
            {
                DialogUi.ReplaceText(_details, _registry.Operations.Count == 0 ? Strings.OpsEmpty : Strings.OpsNothingSelected);
                _detailsOf = null;
            }

            return;
        }

        var s = operation.Snapshot;
        var key = (s.Id, s.State, s.Checking);
        if (!force && _details.Focused && _detailsOf == key)
        {
            return;
        }

        DialogUi.ReplaceText(_details, Strings.OpDetails(s));
        _detailsOf = key;
    }

    private void RequestPreview()
    {
        if (Selected is not { } operation)
        {
            Say(Strings.OpsNothingSelected, NoticeKind.Warning);
            return;
        }

        PreviewRequested = operation;
        DialogResult = DialogResult.OK;
        Close();
    }

    private void CancelSelected()
    {
        if (Selected is not { } operation)
        {
            Say(Strings.OpsNothingSelected, NoticeKind.Warning);
            return;
        }

        var sent = operation.RequestCancel();
        Say(sent ? Strings.OpsCancelSent : Strings.OpsCannotCancel, sent ? NoticeKind.Result : NoticeKind.Warning);
        RefreshRows();
    }

    private void ReconcileSelected()
    {
        if (Selected is not { } operation)
        {
            Say(Strings.OpsNothingSelected, NoticeKind.Warning);
            return;
        }

        var started = operation.Reconcile();
        Say(started ? Strings.OpsReconcileStarted : Strings.OpsCannotReconcile, started ? NoticeKind.Result : NoticeKind.Warning);
        RefreshRows();
    }

    /// <summary>Pauses the presentation only (the list and the details); operations, their following and the history go on.</summary>
    internal void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.ViewResume : Strings.ViewPause;
        _pause.AccessibleName = _paused ? Strings.ViewResumeName : Strings.ViewPauseName;
        if (!_paused)
        {
            RefreshRows();
        }
    }

    /// <summary>The answer to a command of this window: in the focusable message box, and announced.</summary>
    private void Say(string text, NoticeKind kind)
    {
        DialogUi.ReplaceText(_message, text);
        CompletionSound.Play(kind);
        DialogUi.Announce(_list, text, kind);
    }
}
