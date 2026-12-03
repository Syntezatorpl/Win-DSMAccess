using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows.Forms.Automation;

namespace DsmAccess.WinForms;

/// <summary>
/// What a screen reader announcement reports. The category decides how the UIA notification is
/// raised (<see cref="Announcer.Map"/>), whether it can be coalesced, and whether it belongs in the session's event history.
/// </summary>
internal enum NoticeKind
{
    /// <summary>A transient state ("Wczytywanie…", a percentage): coalesced and deferred, may be dropped, never in the history.</summary>
    Progress,

    /// <summary>The outcome of something the user asked for in the window that shows it (also the acknowledgement of a command).</summary>
    Result,

    /// <summary>An operation that ended while the user may be doing something else (a transfer, a NAS task, a backup run, a DSM update).</summary>
    BackgroundCompletion,

    /// <summary>Needs attention although nothing certainly failed: an unknown or partial outcome, a refusal before anything was sent, a stop.</summary>
    Warning,

    /// <summary>Something failed.</summary>
    Failure,
}

/// <summary>What happened to an announcement. None of these proves that a screen reader spoke it (no reader is run by the tests).</summary>
internal enum NoticeDelivery
{
    /// <summary>The UIA notification was raised (the framework reported success).</summary>
    Raised,

    /// <summary>The framework did not raise it (for example: no UIA client listening); the text is still in a focusable box.</summary>
    NotDelivered,

    /// <summary>The notification API is not available on this system; the text is still in a focusable box.</summary>
    Unsupported,

    /// <summary>A progress text waits for its delay (it is dropped when a result for the same window comes first).</summary>
    Deferred,

    /// <summary>A progress text equal to the one already raised or waiting: nothing new to say.</summary>
    Coalesced,

    /// <summary>No window to raise it from (disposed, or its handle does not exist yet).</summary>
    NoTarget,
}

/// <summary>One entry of the session's event history: what happened, in which window or operation, and when.</summary>
internal sealed record Notice(long Sequence, NoticeKind Kind, string Text, string? Source, DateTimeOffset At);

/// <summary>Raises a UIA notification; replaced by tests (<see cref="Announcer.Sink"/>) to observe what would be raised.</summary>
internal interface INoticeSink
{
    /// <summary>True when the notification was raised.</summary>
    bool Raise(Control control, AutomationNotificationKind kind, AutomationNotificationProcessing processing, string text);
}

internal sealed class UiaNoticeSink : INoticeSink
{
    public static readonly UiaNoticeSink Instance = new();

    public bool Raise(Control control, AutomationNotificationKind kind, AutomationNotificationProcessing processing, string text) =>
        control.AccessibilityObject.RaiseAutomationNotification(kind, processing, text);
}

/// <summary>
/// The session's event history: every result, background completion, warning and failure that an owner recorded, oldest first,
/// bounded to <see cref="Capacity"/> entries (the oldest go first and their number is kept in <see cref="Removed"/>). Progress is never
/// recorded. An entry with a key that is already present is not recorded again, so an outcome shown by several windows is one entry. Read in
/// the operation list (Ctrl+Shift+T, a focusable read-only box); the hub's session box says how many entries are new. Memory only.
/// </summary>
internal sealed class NoticeHistory
{
    public const int Capacity = 500;

    private readonly object _gate = new();
    private readonly List<Notice> _entries = [];
    private readonly Dictionary<string, long> _keys = new(StringComparer.Ordinal);
    private readonly Dictionary<long, string> _keyOf = [];
    private long _next;
    private long _seenThrough;

    /// <summary>Raised on the recording thread (the UI thread) after an entry was added.</summary>
    public event EventHandler<Notice>? Added;

    public IReadOnlyList<Notice> Entries
    {
        get
        {
            lock (_gate)
            {
                return _entries.ToArray();
            }
        }
    }

    /// <summary>How many of the oldest entries were removed to respect <see cref="Capacity"/>.</summary>
    public int Removed
    {
        get
        {
            lock (_gate)
            {
                return _removed;
            }
        }
    }

    private int _removed;

    /// <summary>Entries recorded since the history was last shown (<see cref="MarkSeen"/>).</summary>
    public int Unseen
    {
        get
        {
            lock (_gate)
            {
                return _entries.Count(e => e.Sequence > _seenThrough);
            }
        }
    }

    public void MarkSeen()
    {
        lock (_gate)
        {
            _seenThrough = _next;
        }
    }

    /// <summary>
    /// Records an outcome. Returns null (nothing recorded) for <see cref="NoticeKind.Progress"/>, a blank text, or a <paramref name="key"/> that was
    /// already recorded.
    /// </summary>
    public Notice? Record(NoticeKind kind, string text, string? source = null, string? key = null, DateTimeOffset? at = null)
    {
        if (kind == NoticeKind.Progress || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        Notice notice;
        lock (_gate)
        {
            if (key is not null && _keys.ContainsKey(key))
            {
                return null;
            }

            notice = new Notice(++_next, kind, text, source, at ?? DateTimeOffset.Now);
            _entries.Add(notice);
            if (key is not null)
            {
                _keys[key] = notice.Sequence;
                _keyOf[notice.Sequence] = key;
            }

            while (_entries.Count > Capacity)
            {
                var oldest = _entries[0];
                _entries.RemoveAt(0);
                _removed++;
                if (_keyOf.Remove(oldest.Sequence, out var oldKey))
                {
                    _keys.Remove(oldKey);
                }
            }
        }

        Added?.Invoke(this, notice);
        return notice;
    }
}

/// <summary>
/// The one way the program asks screen readers to speak. It never moves the focus and never decides on its own what is shown:
/// every caller also puts the text into a focusable read-only box (status, details or history), which is the real fallback when a reader ignores
/// notifications. Nothing here asks whether a screen reader runs: names, statuses and history are the same with or without one.
/// <para>
/// Results, background completions, warnings and failures are raised at once with <see cref="AutomationNotificationProcessing.ImportantAll"/>
/// (an important notification never replaces an earlier one; the WinForms API raises every notification with the same empty activity id, so a
/// "most recent" processing would let a later announcement of any window cancel an earlier outcome). Progress uses
/// <see cref="AutomationNotificationProcessing.CurrentThenMostRecent"/> and is paced per window: deferred by <see cref="ProgressDelay"/> (dropped
/// when a result of the same window comes first, so a short "Wczytywanie…" is not spoken), never repeated with an unchanged text, at most one per
/// <see cref="ProgressInterval"/>, and not within <see cref="ImportantShield"/> after an important notice of that window.
/// </para>
/// </summary>
internal static class Announcer
{
    public static readonly TimeSpan ProgressDelay = TimeSpan.FromMilliseconds(800);
    public static readonly TimeSpan ProgressInterval = TimeSpan.FromSeconds(3);
    public static readonly TimeSpan ImportantShield = TimeSpan.FromSeconds(3);

    [ThreadStatic]
    private static INoticeSink? t_sink;

    [ThreadStatic]
    private static TimeProvider? t_time;

    private static readonly ConditionalWeakTable<Control, Pace> Paces = [];

    /// <summary>Where notifications go; a test replaces it for its own (STA) thread only.</summary>
    internal static INoticeSink Sink
    {
        get => t_sink ?? UiaNoticeSink.Instance;
        set => t_sink = value;
    }

    /// <summary>The clock of the progress pacing; a test replaces it for its own thread only.</summary>
    internal static TimeProvider Time
    {
        get => t_time ?? TimeProvider.System;
        set => t_time = value;
    }

    /// <summary>The UIA notification kind and processing of each category.</summary>
    public static (AutomationNotificationKind Kind, AutomationNotificationProcessing Processing) Map(NoticeKind kind) => kind switch
    {
        NoticeKind.Progress => (AutomationNotificationKind.Other, AutomationNotificationProcessing.CurrentThenMostRecent),
        NoticeKind.Result => (AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantAll),
        NoticeKind.BackgroundCompletion => (AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantAll),
        NoticeKind.Warning => (AutomationNotificationKind.Other, AutomationNotificationProcessing.ImportantAll),
        _ => (AutomationNotificationKind.ActionAborted, AutomationNotificationProcessing.ImportantAll),
    };

    /// <summary>Asks screen readers to speak <paramref name="text"/> from <paramref name="control"/> in the given category, without moving the focus.</summary>
    public static NoticeDelivery Say(Control control, NoticeKind kind, string text)
    {
        if (string.IsNullOrWhiteSpace(text) || control.IsDisposed)
        {
            return NoticeDelivery.NoTarget;
        }

        var pace = Paces.GetValue(PaceOwner(control), _ => new Pace());
        var now = Time.GetUtcNow();
        if (kind == NoticeKind.Progress)
        {
            return pace.Submit(control, text, now);
        }

        pace.Important(now);
        return Raise(control, kind, text);
    }

    /// <summary>
    /// Drops the progress text of <paramref name="control"/>'s window that is still waiting, as a result would, without announcing anything: the
    /// outcome is already in the window's text (<see cref="ModuleFormBase"/>'s first load).
    /// </summary>
    public static void Quiet(Control control)
    {
        if (!control.IsDisposed)
        {
            Paces.GetValue(PaceOwner(control), _ => new Pace()).Important(Time.GetUtcNow());
        }
    }

    /// <summary>One pacing state per window (the form, or the top control of a control without a form).</summary>
    private static Control PaceOwner(Control control) => control.FindForm() ?? control.TopLevelControl ?? control;

    private static NoticeDelivery Raise(Control control, NoticeKind kind, string text)
    {
        if (control.IsDisposed || !control.IsHandleCreated)
        {
            return NoticeDelivery.NoTarget;
        }

        var (notificationKind, processing) = Map(kind);
        try
        {
            return Sink.Raise(control, notificationKind, processing, text) ? NoticeDelivery.Raised : NoticeDelivery.NotDelivered;
        }
        catch (Exception ex) when (ex is NotSupportedException or EntryPointNotFoundException or COMException)
        {
            // Older accessibility stacks cannot raise notifications; the focusable box still holds the text.
            return NoticeDelivery.Unsupported;
        }
    }

    private sealed class Pace
    {
        private readonly object _gate = new();
        private string? _lastRaised;
        private DateTimeOffset _lastRaisedAt = DateTimeOffset.MinValue;
        private DateTimeOffset _importantAt = DateTimeOffset.MinValue;
        private string? _pending;
        private Control? _pendingControl;
        private ITimer? _timer;

        public void Important(DateTimeOffset now)
        {
            lock (_gate)
            {
                _importantAt = now;
                _pending = null;
                _pendingControl = null;
                _lastRaised = null;
                _timer?.Dispose();
                _timer = null;
            }
        }

        public NoticeDelivery Submit(Control control, string text, DateTimeOffset now)
        {
            lock (_gate)
            {
                if (string.Equals(text, _lastRaised, StringComparison.Ordinal))
                {
                    // The state is back to what was said last: nothing waits any more.
                    _pending = null;
                    _pendingControl = null;
                    return NoticeDelivery.Coalesced;
                }

                if (string.Equals(text, _pending, StringComparison.Ordinal))
                {
                    return NoticeDelivery.Coalesced;
                }

                var waiting = _pending is not null && _timer is not null;
                _pending = text;
                _pendingControl = control;
                if (waiting)
                {
                    // The latest text replaces the waiting one, but the due time stays: a debounce that restarts at every update would never
                    // speak in a steady stream of updates.
                    return NoticeDelivery.Deferred;
                }

                var due = Max(now + ProgressDelay, Max(_lastRaisedAt + ProgressInterval, _importantAt + ImportantShield));
                _timer?.Dispose();
                var time = Time;
                _timer = time.CreateTimer(_ => Fire(time), null, due - now, Timeout.InfiniteTimeSpan);
                return NoticeDelivery.Deferred;
            }
        }

        private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) =>
            a == DateTimeOffset.MinValue ? b : b == DateTimeOffset.MinValue ? a : a > b ? a : b;

        /// <summary>The timer's thread: the delivery runs on the window's thread.</summary>
        private void Fire(TimeProvider time)
        {
            Control? control;
            lock (_gate)
            {
                control = _pendingControl;
            }

            if (control is null || control.IsDisposed)
            {
                return;
            }

            if (!control.InvokeRequired)
            {
                Deliver(time);
                return;
            }

            try
            {
                control.BeginInvoke(() => Deliver(time));
            }
            catch (InvalidOperationException)
            {
                // The window is closing.
            }
        }

        private void Deliver(TimeProvider time)
        {
            string text;
            Control control;
            lock (_gate)
            {
                if (_pending is not { } pending || _pendingControl is not { } target)
                {
                    return;
                }

                text = pending;
                control = target;
                _pending = null;
                _pendingControl = null;
                _lastRaised = text;
                _lastRaisedAt = time.GetUtcNow();
            }

            Raise(control, NoticeKind.Progress, text);
        }
    }
}

/// <summary>
/// The sound that marks an outcome nobody shows in a window: never the only channel, the text is announced and kept in the
/// history. Tests mute it for their thread so the desktop stays silent.
/// </summary>
internal static class CompletionSound
{
    [ThreadStatic]
    private static bool t_muted;

    internal static bool Muted
    {
        get => t_muted;
        set => t_muted = value;
    }

    public static void Play(NoticeKind kind)
    {
        if (t_muted)
        {
            return;
        }

        (kind is NoticeKind.Failure or NoticeKind.Warning ? System.Media.SystemSounds.Exclamation : System.Media.SystemSounds.Asterisk).Play();
    }
}

/// <summary>Why the program moves the keyboard focus. There is no cause for an automatic result: a background completion never moves it.</summary>
internal enum FocusCause
{
    /// <summary>The first focus of a view the user just opened (only if the user has not moved it meanwhile).</summary>
    UserOpenedView,

    /// <summary>A command the user gave in this window (for example: after "Anuluj" the focus goes to the status that answers it).</summary>
    UserCommand,

    /// <summary>Back to where the user was after a dialog they opened closed.</summary>
    ReturnAfterDialog,

    /// <summary>The focused control is about to be disabled or hidden; the focus goes to the box that says why instead of wherever Windows sends it.</summary>
    FocusedControlDisabled,
}

/// <summary>Every programmatic focus move of the windows goes through here, with its cause; tests record the requests per thread.</summary>
internal static class UiFocus
{
    [ThreadStatic]
    private static List<(Control Target, FocusCause Cause)>? t_requests;

    /// <summary>Set by a test to record focus requests made on its thread.</summary>
    internal static List<(Control Target, FocusCause Cause)>? Requests
    {
        get => t_requests;
        set => t_requests = value;
    }

    public static bool Move(Control target, FocusCause cause)
    {
        t_requests?.Add((target, cause));
        return !target.IsDisposed && target.CanFocus && target.Focus();
    }

    /// <summary>
    /// True when the user moved the focus since the view placed it: the window's active control is neither the control the view put the focus on
    /// (<paramref name="placedAt"/>) nor the intended <paramref name="target"/>. Nothing active yet counts as not moved.
    /// </summary>
    public static bool UserMoved(Control? active, Control? placedAt, Control target) =>
        active is not null && !ReferenceEquals(active, placedAt) && !ReferenceEquals(active, target)
        && !(placedAt is not null && placedAt.Contains(active)) && !target.Contains(active);

    /// <summary>The initial focus of a user-opened view after its first load, unless the user already moved the focus elsewhere in the window.</summary>
    public static bool Initial(Form form, Control target, Control? placedAt) =>
        !UserMoved(form.ActiveControl, placedAt, target) && Move(target, FocusCause.UserOpenedView);

    /// <summary>
    /// Before an automatic change disables <paramref name="disabled"/>: when one of them has the focus, it goes to <paramref name="fallback"/> (the
    /// box that says what happened), so the keyboard does not land on an arbitrary next control. Otherwise nothing moves. WinForms otherwise moves
    /// the focus to the next enabled control as soon as the focused one is disabled, and on again when that one is disabled too; NVDA read
    /// "niedostępne" and every control on the way ("niedostępne / Odinstaluj przycisk niedostępne / Szczegóły przycisk" before the package question).
    /// </summary>
    public static void BeforeDisabling(Control fallback, params Control[] disabled)
    {
        if (disabled.Any(c => !c.IsDisposed && c.ContainsFocus))
        {
            Move(fallback, FocusCause.FocusedControlDisabled);
        }
    }

    /// <summary>
    /// The same, for a window that sets the state of many controls at once: <paramref name="next"/> holds the state each control is about to get,
    /// and the controls about to be disabled are checked.
    /// </summary>
    public static void BeforeDisabling(Control fallback, params (Control Control, bool Enabled)[] next) =>
        BeforeDisabling(fallback, [.. next.Where(item => !item.Enabled).Select(item => item.Control)]);
}
