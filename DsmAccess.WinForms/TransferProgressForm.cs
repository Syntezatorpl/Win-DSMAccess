using DsmAccess.Core.FileStation;

namespace DsmAccess.WinForms;

/// <summary>
/// Modeless transfer progress dialog. Updates are throttled (500 ms, latest value wins) and the view can be paused ("Wstrzymaj odświeżanie
/// widoku": the presentation only, the transfer goes on) so screen readers keep their place; "Anuluj transfer" aborts the network transfer,
/// "Zamknij podgląd" only hides this window (four different commands).
/// </summary>
internal sealed class TransferProgressForm : Form
{
    private readonly CancellationTokenSource _cts;
    private readonly TextBox _status = new ReadOnlyTextBox();
    private readonly ProgressBar _bar = new();
    private readonly Button _pause = new();
    private readonly Button _cancel = new();
    private readonly Button _close = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly object _gate = new();

    private FileTransferStatus? _latest;
    private bool _dirty;
    private bool _paused;
    private bool _finished;
    private bool _timerStarted;

    public TransferProgressForm(string title, CancellationTokenSource cts)
    {
        _cts = cts;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(520, 260));
        Padding = new Padding(12);

        var label = new Label { Text = Strings.TransferStatusLabel, UseMnemonic = true, AutoSize = true, TabStop = false, Dock = DockStyle.Top };

        _status.Multiline = true;
        _status.ReadOnly = true;
        _status.TabStop = true;
        _status.ScrollBars = ScrollBars.Vertical;
        _status.AccessibleName = Strings.TransferStatusName;
        _status.Dock = DockStyle.Fill;
        _status.Text = Strings.TransferPreparing;

        _bar.Minimum = 0;
        _bar.Maximum = 1000;
        _bar.Dock = DockStyle.Bottom;
        _bar.TabStop = false;
        _bar.AccessibleName = Strings.TransferProgressName;

        _pause.Text = Strings.ViewPause;
        _pause.AccessibleName = Strings.ViewPauseName;
        _pause.AccessibleDescription = Strings.ViewPauseDescription;
        _cancel.Text = Strings.TransferCancel;
        _cancel.AccessibleName = Strings.TransferCancelName;
        _close.Text = Strings.TransferClose;
        _close.AccessibleName = Strings.TransferCloseName;
        foreach (var button in new[] { _pause, _cancel, _close })
        {
            button.AutoSize = true;
            button.UseMnemonic = true;
            button.TabStop = true;
        }

        _pause.Click += (_, _) => TogglePause();
        _cancel.Click += (_, _) => CancelTransfer();
        _close.Click += (_, _) => Close();

        var buttons = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            FlowDirection = FlowDirection.LeftToRight,
            AutoSize = true,
            TabStop = false,
            Padding = new Padding(0, 8, 0, 0),
        };
        buttons.Controls.AddRange([_pause, _cancel, _close]);

        label.TabIndex = 0;
        _status.TabIndex = 1;
        buttons.TabIndex = 2;
        _pause.TabIndex = 0;
        _cancel.TabIndex = 1;
        _close.TabIndex = 2;

        Controls.Add(_status);
        Controls.Add(buttons);
        Controls.Add(_bar);
        Controls.Add(label);

        AcceptButton = _close;
        CancelButton = _close;
        ActiveControl = _status;

        _timer.Tick += (_, _) => ApplyLatest(); // started with the window's first handle (OnHandleCreated)
        FormClosed += (_, _) => _timer.Dispose();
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
            if (!_finished)
            {
                _timer.Start();
            }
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

    public bool IsFinished => _finished;

    /// <summary>Thread-safe; the text is applied on the next timer tick unless updates are paused.</summary>
    public void Report(FileTransferStatus status)
    {
        lock (_gate)
        {
            _latest = status;
            _dirty = true;
        }
    }

    /// <summary>
    /// Stores the final outcome immediately (even when paused) and disables "Anuluj transfer". The focus is not taken (only a cancel or
    /// pause button that had it hands it to the status box); while the user reads the box or the view is paused the outcome is added as the last
    /// line and the reading position stays, otherwise it replaces the progress text. The caller announces it and records it in the history.
    /// </summary>
    public void Complete(string message, bool success)
    {
        if (IsDisposed)
        {
            return;
        }

        _finished = true;
        _timer.Stop();
        UiFocus.BeforeDisabling(_status, _cancel, _pause);
        _cancel.Enabled = false;
        _pause.Enabled = false;
        if (success)
        {
            _bar.Value = _bar.Maximum;
        }

        DialogUi.ShowOutcome(_status, message, keepReadingPosition: _paused);
    }

    /// <summary>The status box (tests, and the caller's announcement).</summary>
    internal TextBox StatusBox => _status;

    internal Button PauseButton => _pause;

    internal Button CancelButtonControl => _cancel;

    /// <summary>Pauses the presentation only; the transfer goes on (tests call it directly).</summary>
    internal void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.ViewResume : Strings.ViewPause;
        _pause.AccessibleName = _paused ? Strings.ViewResumeName : Strings.ViewPauseName;
        if (_paused)
        {
            DialogUi.ReplaceText(_status, Strings.ViewPaused + Environment.NewLine + _status.Text);
        }
        else
        {
            ApplyLatest(force: true);
        }
    }

    private void CancelTransfer()
    {
        if (_finished)
        {
            return;
        }

        _cancel.Enabled = false;
        _cts.Cancel();
        _paused = false;
        _timer.Stop();
        DialogUi.ReplaceText(_status, Strings.TransferCancelling);
    }

    private void ApplyLatest(bool force = false)
    {
        if (_finished || (_paused && !force))
        {
            return;
        }

        FileTransferStatus status;
        lock (_gate)
        {
            if (!_dirty && !force)
            {
                return;
            }

            if (_latest is not { } latest)
            {
                return;
            }

            status = latest;
            _dirty = false;
        }

        var lines = new List<string>();
        if (!string.IsNullOrEmpty(status.CurrentName))
        {
            lines.Add(Strings.TransferCurrent(status.CurrentName, status.FileIndex, status.FileCount));
        }

        var total = status.OverallTotal > 0 ? status.OverallTotal : status.FileTotal;
        var done = status.OverallTotal > 0 ? status.OverallBytes : status.FileBytes;
        lines.Add(Strings.TransferBytes(done, total, status.OverallTotal > 0 ? status.OverallFraction : null));
        var text = string.Join(Environment.NewLine, lines);
        DialogUi.ReplaceText(_status, text); // keeps the caret's line while the user reads the box

        if (status.OverallFraction is { } fraction)
        {
            _bar.Value = (int)(fraction * _bar.Maximum);
        }
    }
}
