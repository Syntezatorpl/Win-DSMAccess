using DsmAccess.Core.Operations;

namespace DsmAccess.WinForms;

/// <summary>
/// Modeless preview of one session operation. It only shows the operation: "Zamknij podgląd" hides the window and the operation
/// continues; "Anuluj transfer" / "Anuluj zadanie" requests cancellation, which is shown as requested until the work confirms it. The
/// status is a focusable read-only box read every 500 ms from the operation's snapshot; "Wstrzymaj odświeżanie widoku" freezes it so a screen
/// reader keeps its place (it pauses the presentation only). The final outcome is always shown, even while paused.
/// <para>
/// The end is announced in its category and never moves the focus: while the user reads the box or the view is paused the outcome is
/// added as the last line (the reading position stays); otherwise it replaces the progress text. Only when a control that is about to be
/// disabled had the focus (cancel, pause) does the focus go to the status box. The history entry is written once by <see cref="OperationsUi"/>.
/// </para>
/// </summary>
internal sealed class OperationPreviewForm : Form
{
    private readonly TrackedOperation _operation;
    private readonly TextBox _status = new ReadOnlyTextBox();
    private readonly ProgressBar _bar = new();
    private readonly Button _pause = new();
    private readonly Button _cancel = new();
    private readonly Button _reconcile = new();
    private readonly Button _close = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };

    private bool _paused;
    private bool _wasActive = true;
    private bool _timerStarted;

    /// <summary>
    /// Last key pressed in the status box. A refresh that replaces the text right after an arrow key makes NVDA read an empty line
    /// (measured 2026-11-21), so progress is not rewritten while the user is moving through the box.
    /// </summary>
    private long _lastKeyInStatus = long.MinValue / 2;
    private const long ReadingPauseMs = 1500;

    public OperationPreviewForm(TrackedOperation operation)
    {
        _operation = operation;
        var snapshot = operation.Snapshot;
        var transfer = snapshot.Target.Kind is OperationKind.Download or OperationKind.Upload or OperationKind.Save;
        Text = Strings.OpTitle(snapshot);
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(560, 280));
        Padding = new Padding(12);

        var label = new Label { Text = Strings.OpStatusLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Dock = DockStyle.Top };

        _status.Multiline = true;
        _status.ReadOnly = true;
        _status.TabStop = true;
        _status.ScrollBars = ScrollBars.Vertical;
        _status.AccessibleName = Strings.OpStatusName;
        _status.Dock = DockStyle.Fill;
        _status.Text = ActiveText(snapshot);
        _status.Select(0, 0); // a set selection: the first focus does not select and announce the whole text
        _status.KeyDown += (_, _) => _lastKeyInStatus = Environment.TickCount64;

        _bar.Minimum = 0;
        _bar.Maximum = 1000;
        _bar.Dock = DockStyle.Bottom;
        _bar.TabStop = false;
        _bar.AccessibleName = Strings.OpProgressName;

        _pause.Text = Strings.ViewPause;
        _pause.AccessibleName = Strings.ViewPauseName;
        _pause.AccessibleDescription = Strings.ViewPauseDescription;
        _cancel.Text = transfer ? Strings.TransferCancel : Strings.OpCancelTask;
        _cancel.AccessibleName = transfer ? Strings.TransferCancelName : Strings.OpCancelTaskName;
        _reconcile.Text = Strings.OpsReconcile;
        _reconcile.AccessibleName = Strings.OpsReconcileName;
        _reconcile.AccessibleDescription = Strings.OpsReconcileDescription;
        _close.Text = Strings.TransferClose;
        _close.AccessibleName = Strings.TransferCloseName;
        foreach (var button in new[] { _pause, _cancel, _reconcile, _close })
        {
            button.AutoSize = true;
            button.UseMnemonic = true;
            button.TabStop = true;
        }

        _pause.Click += (_, _) => TogglePause();
        _cancel.Click += (_, _) => RequestCancel();
        _reconcile.Click += (_, _) => Reconcile();
        _close.Click += (_, _) => Close();

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            TabStop = false,
            Padding = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.AddRange([_pause, _cancel, _reconcile, _close]);

        label.TabIndex = 0;
        _status.TabIndex = 1;
        buttons.TabIndex = 2;
        _pause.TabIndex = 0;
        _cancel.TabIndex = 1;
        _reconcile.TabIndex = 2;
        _close.TabIndex = 3;

        Controls.Add(_status);
        Controls.Add(buttons);
        Controls.Add(_bar);
        Controls.Add(label);

        AcceptButton = _close;
        CancelButton = _close;
        ActiveControl = _status;

        UpdateButtons(snapshot);
        _timer.Tick += (_, _) => Tick(); // started with the window's first handle (OnHandleCreated)
        FormClosed += (_, _) => _timer.Dispose();
        Shown += (_, _) => Tick();
    }

    /// <summary>
    /// The refresh timer starts once, with the window's first handle, not in the constructor: a window whose Show failed before it got a handle
    /// (for example with a disposed owner) never runs a timer, which would keep it alive although nothing disposes it.
    /// </summary>
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (!_timerStarted)
        {
            _timerStarted = true;
            _timer.Start();
        }
    }

    /// <summary>Also a window disposed without being closed stops its timer (closing already does).</summary>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _timer.Dispose();
        }

        base.Dispose(disposing);
    }

    public TrackedOperation Operation => _operation;

    /// <summary>The changing line (progress, or the cancellation request) first, the fixed target after it.</summary>
    private static string ActiveText(OperationSnapshot s) => Strings.OpProgress(s) + Environment.NewLine + Strings.OpPhrase(s.Target);

    /// <summary>One refresh step (the 500 ms timer; tests call it directly).</summary>
    internal void Tick()
    {
        if (IsDisposed)
        {
            return;
        }

        var snapshot = _operation.Snapshot;
        if (!snapshot.IsActive && _wasActive)
        {
            // The outcome is stored at once, even while paused, and announced (a reader does not read a text change of a box on its own). The
            // focus stays where the user has it; a cancel or pause button about to be disabled hands it to the status box.
            _wasActive = false;
            var outcome = Strings.OpOutcome(snapshot);
            UiFocus.BeforeDisabling(_status, _cancel, _pause);
            UpdateButtons(snapshot);
            Text = Strings.OpTitle(snapshot);
            DialogUi.ShowOutcome(_status, outcome, keepReadingPosition: _paused);
            if (snapshot.State == OperationState.Succeeded)
            {
                _bar.Value = _bar.Maximum;
            }

            if (!ContainsFocus)
            {
                ActiveControl = _status; // where the keyboard lands when the user comes back to this window; the focus is not taken
            }

            DialogUi.Announce(_status, outcome, OperationsUi.KindOf(snapshot));
            return;
        }

        UpdateButtons(snapshot);

        _wasActive |= snapshot.IsActive; // a reconciliation can make an ended operation active again
        if (_paused || (_status.Focused && Environment.TickCount64 - _lastKeyInStatus < ReadingPauseMs))
        {
            return;
        }

        Text = Strings.OpTitle(snapshot);
        SetText(snapshot.IsActive ? ActiveText(snapshot) : Strings.OpOutcome(snapshot));
        if (snapshot.Progress?.Fraction is { } fraction)
        {
            _bar.Value = (int)(Math.Clamp(fraction, 0, 1) * _bar.Maximum);
        }
    }

    /// <summary>Refreshes the status without moving the reading position (the caret keeps its line while the box has the focus).</summary>
    private void SetText(string text) => DialogUi.ReplaceText(_status, text);

    private void UpdateButtons(OperationSnapshot snapshot)
    {
        _cancel.Enabled = _operation.CanCancel;
        _reconcile.Enabled = _operation.CanReconcile;
        _reconcile.Visible = snapshot.TaskId is not null;
        _pause.Enabled = snapshot.IsActive;
    }

    /// <summary>Pauses the presentation only; the operation and its following go on and the outcome is still shown (tests call it directly).</summary>
    internal void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.ViewResume : Strings.ViewPause;
        _pause.AccessibleName = _paused ? Strings.ViewResumeName : Strings.ViewPauseName;
        if (_paused)
        {
            SetText(Strings.ViewPaused + Environment.NewLine + _status.Text);
        }
        else
        {
            Tick();
        }
    }

    internal bool Paused => _paused;

    internal TextBox StatusBox => _status;

    private void RequestCancel()
    {
        if (_operation.RequestCancel())
        {
            _paused = false;
            _pause.Text = Strings.ViewPause;
            _pause.AccessibleName = Strings.ViewPauseName;
        }

        Tick();
        UiFocus.Move(_status, FocusCause.UserCommand); // the user's command: the box says what happened to it
    }

    private void Reconcile()
    {
        if (_operation.Reconcile())
        {
            _wasActive = true;
            SetText(Strings.OpsReconcileStarted);
        }

        UpdateButtons(_operation.Snapshot);
        UiFocus.Move(_status, FocusCause.UserCommand);
    }
}
