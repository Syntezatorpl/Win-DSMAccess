using DsmAccess.Core.Networking;

namespace DsmAccess.WinForms;

/// <summary>
/// Modeless progress window for long NAS operations (package installation, image download). The status text is a focusable read-only box
/// that is updated at most every 500 ms (latest value wins) and can be frozen with "Wstrzymaj odświeżanie widoku" (the presentation only) so a
/// screen reader keeps its place; "Zatrzymaj w programie" ends a file upload from this computer or the following in this program (an operation
/// the NAS accepted may go on, so it is not called a cancellation of a transfer), "Zamknij podgląd" only hides this window (four different commands).
/// </summary>
internal sealed class LiveOperationForm : Form
{
    private readonly CancellationTokenSource _cts;
    private readonly TextBox _status = new ReadOnlyTextBox();
    private readonly ProgressBar _bar = new();
    private readonly Button _pause = new();
    private readonly Button _cancel = new();
    private readonly Button _close = new();
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 500 };
    private readonly object _gate = new();

    private string? _latest;
    private double? _fraction;
    private bool _dirty;
    private bool _paused;
    private bool _finished;
    private bool _timerStarted;

    public LiveOperationForm(string title, CancellationTokenSource cts)
    {
        _cts = cts;
        Text = title;
        StartPosition = FormStartPosition.CenterParent;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ShowInTaskbar = false;
        AutoScaleMode = AutoScaleMode.Dpi;
        DialogSizing.Initialize(this, new Size(520, 240));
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
        _cancel.Text = Strings.LiveStop;
        _cancel.AccessibleName = Strings.LiveStopName;
        _cancel.AccessibleDescription = Strings.LiveStopDescription;
        _close.Text = Strings.TransferClose;
        _close.AccessibleName = Strings.TransferCloseName;
        foreach (var button in new[] { _pause, _cancel, _close })
        {
            button.AutoSize = true;
            button.UseMnemonic = true;
            button.TabStop = true;
        }

        _pause.Click += (_, _) => TogglePause();
        _cancel.Click += (_, _) => CancelOperation();
        _close.Click += (_, _) => Close();

        var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.LeftToRight, AutoSize = true, TabStop = false, Padding = new Padding(0, 8, 0, 0) };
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

        _timer.Tick += (_, _) => Apply(); // started with the window's first handle (OnHandleCreated)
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

    /// <summary>Thread-safe; applied on the next timer tick unless the display is paused.</summary>
    public void Report(string text, double? fraction = null)
    {
        lock (_gate)
        {
            _latest = text;
            _fraction = fraction;
            _dirty = true;
        }
    }

    /// <summary>
    /// Stores the outcome at once (even when paused) and disables "Zatrzymaj w programie". The focus is not taken (a stop or pause button
    /// that had it hands it to the status box); while the user reads the box or the view is paused, the outcome is added as the last line.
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

    internal TextBox StatusBox => _status;

    internal Button PauseButton => _pause;

    internal Button StopButton => _cancel;

    /// <summary>Pauses the presentation only; the operation goes on (tests call it directly).</summary>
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
            Apply(force: true);
        }
    }

    private void CancelOperation()
    {
        if (_finished)
        {
            return;
        }

        _cancel.Enabled = false;
        _cts.Cancel();
        _paused = false;
        _timer.Stop();
        DialogUi.ReplaceText(_status, Strings.LiveStopping);
    }

    private void Apply(bool force = false)
    {
        if (_finished || (_paused && !force))
        {
            return;
        }

        string text;
        double? fraction;
        lock (_gate)
        {
            if ((!_dirty && !force) || _latest is null)
            {
                return;
            }

            text = _latest;
            fraction = _fraction;
            _dirty = false;
        }

        DialogUi.ReplaceText(_status, text); // keeps the caret's line while the user reads the box

        if (fraction is { } f)
        {
            _bar.Value = (int)(Math.Clamp(f, 0, 1) * _bar.Maximum);
        }
    }

    /// <summary>
    /// Runs <paramref name="work"/> with a progress window. Returns the outcome so the caller can reload its lists and show it in its status box.
    /// How the outcome is presented: <see cref="Present"/>.
    /// </summary>
    public static async Task<OperationOutcome> RunAsync(
        Form owner,
        string title,
        Func<LiveOperationForm, CancellationToken, Task<string>> work,
        Func<Exception, string> failureText)
    {
        using var cts = new CancellationTokenSource();
        var progress = new LiveOperationForm(title, cts);
        progress.Show(owner);
        string message;
        OperationOutcome outcome;
        try
        {
            message = await work(progress, cts.Token);
            outcome = new OperationOutcome(true, message, false);
        }
        catch (Exception ex) when (DsmException.IsCancellation(ex))
        {
            message = Strings.PkgOpCancelled;
            outcome = new OperationOutcome(false, message, true);
        }
        catch (Exception ex)
        {
            message = failureText(ex);
            outcome = new OperationOutcome(false, message, false);
        }

        Present(progress, owner, title, outcome);
        return outcome;
    }

    /// <summary>
    /// The outcome is stored in the progress window (when it still exists) and recorded in the session's history. A failure opens a
    /// modal message only when the progress window has the focus (the user is watching it, so nothing is taken from elsewhere); otherwise, and
    /// when the preview was closed before the outcome, it is announced in its category from the progress window or the owner, never as a modal
    /// message over what the user is doing.
    /// </summary>
    internal static LiveOutcomeShown Present(LiveOperationForm? progress, Form owner, string title, OperationOutcome outcome)
    {
        var open = progress is { IsDisposed: false };
        var kind = outcome.Cancelled ? NoticeKind.Warning
            : !outcome.Success ? NoticeKind.Failure
            : open && progress!.Visible ? NoticeKind.Result
            : NoticeKind.BackgroundCompletion;
        SessionWindows.NoticesOf(owner)?.Record(kind, outcome.Message, title);
        if (open)
        {
            var attending = progress!.Visible && progress.ContainsFocus;
            progress.Complete(outcome.Message, outcome.Success);
            if (kind == NoticeKind.Failure && attending)
            {
                DialogUi.ShowError(progress, title, outcome.Message);
                return LiveOutcomeShown.Message;
            }

            if (progress.Visible)
            {
                DialogUi.Announce(progress.StatusBox, outcome.Message, kind);
                return LiveOutcomeShown.Announced;
            }
        }

        if (owner.IsDisposed)
        {
            return LiveOutcomeShown.Recorded;
        }

        DialogUi.Announce(owner, outcome.Message, kind);
        return LiveOutcomeShown.Announced;
    }
}

/// <summary>How <see cref="LiveOperationForm.Present"/> showed an outcome (tests).</summary>
internal enum LiveOutcomeShown
{
    /// <summary>A modal message over the focused progress window.</summary>
    Message,

    /// <summary>Announced (progress window or owner) and stored; no modal message.</summary>
    Announced,

    /// <summary>Only recorded: the owner is gone too.</summary>
    Recorded,
}

/// <summary>Result of a long operation: success, the message to show, and whether the user cancelled tracking.</summary>
internal readonly record struct OperationOutcome(bool Success, string Message, bool Cancelled);
