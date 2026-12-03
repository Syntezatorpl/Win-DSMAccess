using System.Runtime.InteropServices;
using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;

namespace DsmAccess.WinForms;

/// <summary>
/// Accessible container terminal. No VT100 canvas: the history is a read-only multi-line TextBox that a screen
/// reader walks line by line, the command goes into a separate single-line "Polecenie" box and Enter runs it in the container.
/// ANSI sequences are stripped by <see cref="TerminalOutputBuffer"/>. Enter is the default action only while the command box has
/// focus. Esc (or any close) first ends the session: the window stays open, says "Kończenie sesji na NAS-ie…" until the bounded
/// cleanup reports what happened to the NAS session, warns when a session may remain, and only then closes. Closing never
/// claims to stop processes the user started in the background.
/// <para>
/// The session raises a change per output chunk, but at most one UI update is queued (<see cref="LatestValueCoalescer{T}"/>, at
/// most every 100 ms) and it applies only the edits since the last one (<see cref="ContainerTerminalSession.ReadOutput"/>): lines removed
/// at the top, lines added and the rewritten current line at the end. The caret, the selection and the first visible line stay where the
/// reader left them; only a caret at the very end follows new output. While refresh is paused nothing is read or queued.
/// </para>
/// </summary>
internal sealed class ContainerTerminalForm : Form
{
    private readonly ContainerTerminalSession _session;
    private readonly AppSession _appSession;
    private readonly string _containerName;
    private readonly TextBox _history;
    private readonly TextBox _input;
    private readonly TextBox _state;
    private readonly Button _send;
    private readonly Button _interrupt;
    private readonly Button _clear;
    private readonly Button _copy;
    private readonly Button _reopen;
    private readonly Button _pause;

    private readonly LatestValueCoalescer<TerminalSnapshot> _updates;

    private TerminalSnapshot _latest;
    private bool _paused;

    /// <summary>Where the history box is in the session's document; null after a placeholder or before the first output.</summary>
    private TerminalOutputCursor? _cursor;

    /// <summary>The unfinished line shown at the very end of the box (it may still be rewritten).</summary>
    private string _shownCurrent = string.Empty;

    private bool _markerShown;
    private bool _placeholderShown = true;
    private TerminalPhase _lastPhase = TerminalPhase.Idle;
    private bool _closingStarted;
    private bool _closingDone;

    public ContainerTerminalForm(AppSession session, string containerName)
        : this(session, containerName, new ContainerTerminalSession(session.Transport, containerName,
            new TerminalTexts(Strings.CtTermSent, Strings.CtTermReceived, Strings.CtTermInterruptBlock)
            {
                HistoryTrimmed = Strings.CtTermHistoryTrimmed,
                FrameDropped = Strings.CtTermFrameDropped,
            }))
    {
    }

    /// <summary>With a given terminal session (tests drive it with scripted sockets; the window is never shown there).</summary>
    internal ContainerTerminalForm(AppSession session, string containerName, ContainerTerminalSession terminal)
    {
        _containerName = containerName;
        _appSession = session;
        DialogUi.Setup(this, Strings.CtTerminalTitle(containerName), new Size(820, 600));

        _session = terminal;
        _updates = new LatestValueCoalescer<TerminalSnapshot>(ScheduleOnUi, snapshot => ApplySnapshot(snapshot, force: false), minimumInterval: TimeSpan.FromMilliseconds(100));
        _latest = _session.Snapshot;

        var historyLabel = DialogUi.Caption(Strings.CtTermHistoryLabel);
        _history = DialogUi.ReadOnlyText(Strings.CtTermHistoryName, true, 280);
        _history.Font = new Font(FontFamily.GenericMonospace, 10f);
        _history.WordWrap = false;
        _history.ScrollBars = ScrollBars.Both;
        _history.MaxLength = 0; // the default 32767 would silently cut every append beyond it; the session bounds the history
        _history.AccessibleDescription = Strings.CtTermHistoryDescription; // the follow rule, stated
        _history.Text = Strings.CtTermEmpty;

        var inputLabel = DialogUi.Caption(Strings.CtTermInputLabel);
        _input = DialogUi.Input(Strings.CtTermInputName);
        _input.AccessibleDescription = Strings.CtTermInputDescription;
        _input.Font = _history.Font;
        _input.Enabled = false;

        var stateLabel = DialogUi.Caption(Strings.CtTermStateLabel);
        _state = DialogUi.ReadOnlyText(Strings.CtTermStateName, false);
        _state.Text = Strings.CtTermStateOpening;

        _send = DialogUi.Action(Strings.CtTermSend, Strings.CtTermSendName);
        _interrupt = DialogUi.Action(Strings.CtTermInterrupt, Strings.CtTermInterruptName);
        _clear = DialogUi.Action(Strings.CtTermClear, Strings.CtTermClearName);
        _copy = DialogUi.Action(Strings.CtTermCopy, Strings.CtTermCopyName);
        _reopen = DialogUi.Action(Strings.CtTermReopen, Strings.CtTermReopenName);
        _pause = DialogUi.Action(Strings.ViewPause, Strings.ViewPauseName, Strings.CtTermPauseDescription); // the presentation only
        var close = DialogUi.Action(Strings.ToolsClose, Strings.ToolsCloseName, Strings.CtTermCloseDescription);

        _send.Click += (_, _) => SendInput();
        _interrupt.Click += (_, _) => _session.Interrupt();
        _clear.Click += (_, _) =>
        {
            _session.ClearHistory();
            _state.Text = Strings.CtTermCleared;
        };
        _copy.Click += (_, _) => CopyOutput();
        _reopen.Click += async (_, _) => await OpenSessionAsync(userOpened: true);
        _pause.Click += (_, _) => TogglePause();
        close.Click += (_, _) => Close();
        _input.KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.Enter && !e.Control && !e.Alt)
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                SendInput();
            }
            else if (e.KeyCode == Keys.Cancel)
            {
                // Ctrl+Break interrupts; Ctrl+C stays "copy".
                e.Handled = true;
                _session.Interrupt();
            }
        };
        _session.Changed += OnSessionChanged;

        DialogUi.Stack(this, _history, historyLabel, _history, inputLabel, _input, stateLabel, _state, DialogUi.ButtonRow(_send, _interrupt, _clear, _copy, _pause, _reopen, close));
        // Enter runs the command only while the "Polecenie" box has focus (AcceptButton = Wykonaj); anywhere else Enter must not send
        // an empty line, so the default button is cleared on leaving the box.
        _input.Enter += (_, _) => AcceptButton = _send;
        _input.Leave += (_, _) => AcceptButton = null;
        CancelButton = close;
        ActiveControl = _history;
        UpdateButtons();

        Shown += async (_, _) => await OpenSessionAsync(userOpened: true);
        FormClosing += OnFormClosing;
        FormClosed += (_, _) =>
        {
            _updates.Stop();
            _session.Dispose(); // the cleanup already ran in OnFormClosing; this only stops late events
        };
    }

    /// <summary>
    /// Opens a session. <paramref name="userOpened"/>: the user opened the window or pressed "Otwórz sesję ponownie", so when the session runs the
    /// command box gets the initial focus, unless the user moved the focus meanwhile (the only automatic focus move of this window).
    /// </summary>
    private async Task OpenSessionAsync(bool userOpened)
    {
        ShowPlaceholder(Strings.CtTermEmpty);
        _state.Text = Strings.CtTermStateOpening;
        if (userOpened && _reopen.ContainsFocus)
        {
            UiFocus.Move(_state, FocusCause.FocusedControlDisabled); // "Otwórz sesję ponownie" is disabled while the session opens
        }

        _focusWhenRunning = userOpened ? ActiveControl ?? _history : null;
        await _session.OpenAsync();
    }

    /// <summary>Where the focus was when the user opened the session; the command box takes it over once when the session runs.</summary>
    private Control? _focusWhenRunning;

    /// <summary>
    /// The first close request ends the session and waits (bounded by the session's time limits) for its cleanup; the window closes when
    /// it is done. A cleanup that could not confirm the deletion is reported once. Further close requests meanwhile are ignored.
    /// </summary>
    private async void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_closingDone)
        {
            _session.Changed -= OnSessionChanged;
            return;
        }

        e.Cancel = true;
        if (_closingStarted)
        {
            return;
        }

        _closingStarted = true;
        foreach (var button in new[] { _send, _interrupt, _reopen })
        {
            button.Enabled = false;
        }

        _input.Enabled = false;
        _state.Text = Strings.CtTermClosing;
        DialogUi.Announce(_state, Strings.CtTermClosing);

        TerminalCleanup cleanup;
        try
        {
            cleanup = await _session.CloseAsync();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            cleanup = new TerminalCleanup(TerminalCleanupOutcome.DeleteNotSent);
        }

        if (IsDisposed)
        {
            return;
        }

        if (cleanup.NeedsAttention)
        {
            MessageBox.Show(this, Strings.CtTermCleanupWarning(cleanup), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        _closingDone = true;
        Close();
    }

    private void SendInput()
    {
        if (!_latest.CanSend)
        {
            return;
        }

        var line = _input.Text;
        _input.Clear();
        _session.SendLine(line);
    }

    private void CopyOutput()
    {
        var text = _session.OutputText;
        if (text.Length == 0)
        {
            _state.Text = Strings.CtTermNothingToCopy;
            return;
        }

        _state.Text = CopyOutcomeText(CopyText(text.ReplaceLineEndings("\r\n")));
    }

    /// <summary>Puts text on the clipboard (tests replace it so that the real clipboard is never touched).</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal Func<string, SecretCopyResult> CopyText { get; set; } = PlainClipboard.Copy;

    /// <summary>
    /// What the state box says after "Copy output". A clipboard held by another program is reported as such, not as
    /// "There is nothing to copy.".
    /// </summary>
    internal static string CopyOutcomeText(SecretCopyResult result) => result switch
    {
        SecretCopyResult.Copied => Strings.CtTermCopied,
        SecretCopyResult.Busy => Strings.ClipboardBusy,
        _ => Strings.ClipboardFailed,
    };

    internal void TogglePause()
    {
        _paused = !_paused;
        _pause.Text = _paused ? Strings.ViewResume : Strings.ViewPause;
        _pause.AccessibleName = _paused ? Strings.ViewResumeName : Strings.ViewPauseName;
        if (_paused)
        {
            _state.Text = Strings.CtTermPausedNote;
        }
        else
        {
            ApplySnapshot(_latest, force: true);
        }
    }

    /// <summary>Raised on a background thread for every change; only the latest snapshot waits for the UI.</summary>
    private void OnSessionChanged(TerminalSnapshot snapshot) => _updates.Post(snapshot);

    private bool ScheduleOnUi(Action run)
    {
        if (IsDisposed || !IsHandleCreated)
        {
            return false;
        }

        try
        {
            BeginInvoke(run);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // the window is closing
        }
    }

    private void ApplySnapshot(TerminalSnapshot snapshot, bool force)
    {
        if (IsDisposed)
        {
            return;
        }

        _latest = snapshot;
        if (_closingStarted)
        {
            return; // the closing text stays until the window closes
        }

        var phaseChanged = snapshot.Phase != _lastPhase;
        if (phaseChanged && snapshot.Phase == TerminalPhase.Ended)
        {
            // The command box and its buttons are disabled now; when one of them had the focus it goes to the state box that says why.
            UiFocus.BeforeDisabling(_state, _input, _send, _interrupt);
        }

        UpdateButtons();
        if (phaseChanged)
        {
            _lastPhase = snapshot.Phase;
            OnPhaseChanged(snapshot);
        }

        if (_paused && !force)
        {
            return; // the history (and the running state text) waits; a change of phase was stored and announced above
        }

        UpdateState(snapshot);
        UpdateHistory(snapshot);
    }

    /// <summary>
    /// A session that runs after the user opened it gives the command box its initial focus (unless the user moved the focus
    /// meanwhile); a session that ends never moves the focus (moving it to "Otwórz sesję ponownie" would interrupt a user reading
    /// the history). The end is stored in the state box also while the view is paused, announced in its category and recorded in the session's
    /// history; output itself is never announced, so a flood of output raises no notification.
    /// </summary>
    private void OnPhaseChanged(TerminalSnapshot snapshot)
    {
        if (snapshot.Phase == TerminalPhase.Running)
        {
            if (_focusWhenRunning is { } placedAt)
            {
                _focusWhenRunning = null;
                UiFocus.Initial(this, _input, placedAt);
            }

            return;
        }

        if (snapshot.Phase != TerminalPhase.Ended)
        {
            return;
        }

        _focusWhenRunning = null;
        UpdateState(snapshot);
        var kind = snapshot.Error != TerminalError.None ? NoticeKind.Failure
            : snapshot.End == TerminalEnd.EndedRemotely ? NoticeKind.Warning
            : NoticeKind.Result;
        if (snapshot.End == TerminalEnd.UserClosed && snapshot.Error == TerminalError.None)
        {
            return; // the user's own close: the window says it is ending the session
        }

        DialogUi.Announce(_state, _state.Text, kind);
        _appSession.Notices.Record(kind, _state.Text, Strings.CtTerminalTitle(_containerName));
    }

    /// <summary>The state box, the history box, the command box and the view pause (tests).</summary>
    internal TextBox StateBox => _state;

    internal TextBox HistoryBox => _history;


    internal Button PauseButton => _pause;

    /// <summary>Applies the latest snapshot now (tests; the window's queued UI update does the same).</summary>
    internal void ApplyLatestForTests() => ApplySnapshot(_session.Snapshot, force: false);

    private void UpdateState(TerminalSnapshot snapshot)
    {
        var text = snapshot.Phase switch
        {
            TerminalPhase.Opening => Strings.CtTermStateOpening,
            TerminalPhase.Running => snapshot.Error is TerminalError.SendFailed or TerminalError.SendQueueFull
                ? Strings.CtTermError(snapshot, _containerName)
                : snapshot.PreparationConfirmed ? Strings.CtTermStateRunning : Strings.CtTermStateRunningUnconfirmed,
            TerminalPhase.Ended => WithCleanup(snapshot, snapshot.Error != TerminalError.None
                ? Strings.CtTermStateFailed(Strings.CtTermError(snapshot, _containerName, RejectedInSession(snapshot)))
                : snapshot.End switch
                {
                    TerminalEnd.Exited => Strings.CtTermStateExited,
                    TerminalEnd.EndedRemotely => Strings.CtTermStateEndedRemotely,
                    _ => Strings.CtTermStateClosed,
                }),
            _ => Strings.CtTermStateIdle,
        };
        if (_state.Text != text)
        {
            _state.Text = text;
        }
    }

    /// <summary>True when the terminal's refused certificate is one the user rejected in this session: the hint then says to sign in again.</summary>
    private bool RejectedInSession(TerminalSnapshot snapshot) =>
        snapshot.RejectedCertificate is { } rejection && _appSession.TrustPrompt?.WasRejected(rejection) == true;

    /// <summary>The end reason, followed by what happened to the session on the NAS once the cleanup is known.</summary>
    private static string WithCleanup(TerminalSnapshot snapshot, string reason) =>
        snapshot.Cleanup is { } cleanup && Strings.CtTermCleanup(cleanup) is { Length: > 0 } outcome ? reason + " " + outcome : reason;

    /// <summary>
    /// Brings the history box up to date with the edits since the last update, without disturbing the reader: the caret, the
    /// selection and the first visible line stay on the same text unless the caret was at the very end (then new output is followed).
    /// </summary>
    private void UpdateHistory(TerminalSnapshot snapshot)
    {
        var changes = _session.ReadOutput(_placeholderShown ? null : _cursor);
        if (changes.Empty)
        {
            ShowPlaceholder(snapshot.Phase == TerminalPhase.Running ? Strings.CtTermStateRunning : Strings.CtTermEmpty);
            _cursor = changes.Cursor;
            return;
        }

        if (changes.Reset || _placeholderShown)
        {
            ReplaceAll(changes);
        }
        else if (changes.RemovedCharacters > 0 || changes.MarkerAdded || changes.Appended.Length > 0
            || !string.Equals(changes.Current, _shownCurrent, StringComparison.Ordinal))
        {
            ApplyEdits(changes);
        }

        _cursor = changes.Cursor;
        _shownCurrent = changes.Current;
        _markerShown = changes.Cursor.Trimmed;
        _placeholderShown = false;
    }

    private void ShowPlaceholder(string text)
    {
        if (_history.Text != text)
        {
            _history.Text = text;
        }

        _cursor = null;
        _shownCurrent = string.Empty;
        _markerShown = false;
        _placeholderShown = true;
    }

    /// <summary>Whole document (after a clear, a reopen, or when the box missed lines that are gone again).</summary>
    private void ReplaceAll(TerminalOutputChanges changes)
    {
        var start = _history.SelectionStart;
        var followed = _placeholderShown || start >= _history.TextLength;
        _history.Text = changes.Appended + changes.Current;
        if (followed)
        {
            _history.Select(_history.TextLength, 0);
            _history.ScrollToCaret();
        }
        else
        {
            _history.Select(Math.Min(start, _history.TextLength), 0);
        }
    }

    /// <summary>Removes trimmed lines below the marker, adds the marker once, then replaces the old current line with the new tail.</summary>
    private void ApplyEdits(TerminalOutputChanges changes)
    {
        var start = _history.SelectionStart;
        var end = start + _history.SelectionLength;
        var followed = _history.SelectionLength == 0 && start >= _history.TextLength;
        var firstVisible = followed ? 0 : FirstVisibleLine();
        var markerLength = changes.Marker.Length + TerminalOutputBuffer.DocumentNewline.Length;

        if (changes.RemovedCharacters > 0)
        {
            var at = _markerShown ? markerLength : 0;
            Replace(at, Math.Min(changes.RemovedCharacters, _history.TextLength - at), string.Empty);
            start = Shift(start, at, changes.RemovedCharacters);
            end = Shift(end, at, changes.RemovedCharacters);
        }

        if (changes.MarkerAdded && !_markerShown)
        {
            Replace(0, 0, changes.Marker + TerminalOutputBuffer.DocumentNewline);
            start += markerLength;
            end += markerLength;
        }

        var tailStart = Math.Max(0, _history.TextLength - _shownCurrent.Length);
        Replace(tailStart, _history.TextLength - tailStart, changes.Appended + changes.Current);

        if (followed)
        {
            _history.Select(_history.TextLength, 0);
            _history.ScrollToCaret();
            return;
        }

        // The reader's position: text before the old current line is unchanged; inside it, the caret moves to where the tail starts.
        start = Math.Min(start, tailStart);
        end = Math.Min(end, tailStart);
        _history.Select(start, Math.Max(0, end - start));
        var wanted = Math.Max(0, firstVisible - changes.RemovedLines + (changes.MarkerAdded && !_markerShown ? 1 : 0));
        var delta = wanted - FirstVisibleLine();
        if (delta != 0)
        {
            NativeMethods.SendMessage(_history.Handle, NativeMethods.EmLineScroll, IntPtr.Zero, delta);
        }
    }

    /// <summary>A position after removing <paramref name="removed"/> characters at <paramref name="at"/>.</summary>
    private static int Shift(int position, int at, int removed) =>
        position >= at + removed ? position - removed : position > at ? at : position;

    private void Replace(int at, int length, string text)
    {
        _history.Select(at, length);
        _history.SelectedText = text;
    }

    private int FirstVisibleLine() => (int)NativeMethods.SendMessage(_history.Handle, NativeMethods.EmGetFirstVisibleLine, IntPtr.Zero, 0);

    private static class NativeMethods
    {
        public const int EmGetFirstVisibleLine = 0x00CE;
        public const int EmLineScroll = 0x00B6;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, int lParam);
    }

    private void UpdateButtons()
    {
        var snapshot = _latest;
        _input.Enabled = snapshot.CanSend;
        _send.Enabled = snapshot.CanSend;
        _interrupt.Enabled = snapshot.CanSend;
        _reopen.Enabled = (snapshot.Phase is TerminalPhase.Ended or TerminalPhase.Idle) && !snapshot.CleanupPending;
        _copy.Enabled = snapshot.HasOutput;
        _clear.Enabled = snapshot.HasOutput;
    }
}
