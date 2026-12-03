using DsmAccess.Core.Security;

namespace DsmAccess.WinForms;

/// <summary>
/// The certificate prompt of a signed-in session. After the sign-in, <see cref="AppSession.UseTrustPrompt"/> points the
/// transport's <see cref="ServerTrustPolicy.Prompt"/> here, so a certificate that changes during the session (a renewed self-signed
/// certificate, a new one after a DSM update) is shown to the user with the data of the handshake that was refused, instead of being refused
/// silently through the closed sign-in window, which the transport would also have kept reachable.
/// <list type="bullet">
/// <item>The dialog is the sign-in's <see cref="CertificatePromptForm"/> ("Odrzuć" is the default), shown on the UI thread through its
/// <see cref="SynchronizationContext"/> (posted, never awaited there), owned by the session window that is active.</item>
/// <item>Requests that meet the same certificate (fingerprint, host and port) while its dialog is open or queued wait for that one dialog
/// and all get its answer; one that asks just after it was accepted gets the same answer (the last accepted certificate per host and
/// port). Dialogs for different certificates are shown one after another, never on top of each other.</item>
/// <item>Rejected certificates: a certificate the user rejected is not asked about again in this session (memory only, until the session
/// ends); later requests meeting it fail at once with the usual certificate error. The next sign-in asks again.</item>
/// <item>The end of the session (<see cref="End"/>) closes an open dialog as "Odrzuć", refuses the queued questions and every later one
/// (the logout of an ending session included: the session ID is not sent over an unverified certificate). An "Akceptuj" in the same
/// instant saves nothing.</item>
/// </list>
/// The trust rules (which problems may be excused, only on the endpoint's host and port, one verdict per handshake, the pin per host and
/// port) stay in <see cref="ServerTrustPolicy"/> and are unchanged. Thread-safe: <see cref="AskAsync"/> is called by the networking core on
/// any thread.
/// </summary>
internal sealed class SessionTrustPrompt : IDisposable
{
    private readonly object _lock = new();

    /// <summary>The UI thread's context. Never disposed here (see <see cref="ForUiThread"/>).</summary>
    private readonly SynchronizationContext _ui;
    private readonly Func<IWin32Window?> _owner;
    private readonly Func<CertificateTrustRequest, IWin32Window?, CancellationToken, bool> _present;

    /// <summary>Cancelled at the end of the session; never disposed (a source without a timer holds nothing to release).</summary>
    private readonly CancellationTokenSource _end = new();

    /// <summary>Questions waiting for the user, in the order they came; the first one is shown.</summary>
    private readonly List<Question> _undecided = [];

    /// <summary>Certificates the user rejected in this session (<see cref="KeyOf"/>).</summary>
    private readonly HashSet<string> _rejected = new(StringComparer.Ordinal);

    /// <summary>
    /// The certificate the user accepted last in this session, per host and port. A request whose handshake was refused while the dialog
    /// was open but that asks only after it closed (before the approval was saved) gets the same answer instead of a second dialog. Only the
    /// latest one per host and port: accepting another certificate replaces it, so an older certificate is never approved again silently.
    /// </summary>
    private readonly Dictionary<string, string> _accepted = new(StringComparer.Ordinal);

    private Question? _shown;
    private bool _scheduled;
    private bool _ended;

    /// <param name="ui">The UI thread's context; dialogs are posted to it.</param>
    /// <param name="owner">The window that owns the dialog, read on the UI thread when it is shown; default <see cref="ActiveSessionWindow"/>.</param>
    /// <param name="present">Shows the dialog modally on the UI thread and returns true only for "Akceptuj"; default <see cref="ShowDialog"/>.
    /// It must close the dialog as "Odrzuć" when its token is cancelled.</param>
    public SessionTrustPrompt(
        SynchronizationContext ui,
        Func<IWin32Window?>? owner = null,
        Func<CertificateTrustRequest, IWin32Window?, CancellationToken, bool>? present = null)
    {
        _ui = ui ?? throw new ArgumentNullException(nameof(ui));
        _owner = owner ?? ActiveSessionWindow;
        _present = present ?? ShowDialog;
    }

    /// <summary>
    /// The prompt of a new session, posting to the calling thread, which must be the UI thread (<c>Program</c> calls it after every sign-in).
    /// <para>
    /// Its context is a new <see cref="WindowsFormsSynchronizationContext"/> that is never disposed. Every such context of a thread posts
    /// through the thread's one marshaling control, and disposing any of them destroys that control for all of them, including the context
    /// WinForms installed itself: after "Zmień profil", "Wyloguj" or an expired session, the next sign-in window's first <c>await</c> would
    /// fail and end the program, and the next session's prompt would refuse every certificate without asking. The context
    /// holds nothing that needs releasing. <see cref="SynchronizationContext.Current"/> is not used either: between two modal windows it is
    /// the base context, which runs callbacks on the thread pool.
    /// </para>
    /// </summary>
    /// <param name="owner">As in the constructor; tests replace it.</param>
    /// <param name="present">As in the constructor; tests replace it so that no window is shown.</param>
    internal static SessionTrustPrompt ForUiThread(
        Func<IWin32Window?>? owner = null,
        Func<CertificateTrustRequest, IWin32Window?, CancellationToken, bool>? present = null) =>
        new(new WindowsFormsSynchronizationContext(), owner, present);

    /// <summary>True once the session ended: no dialog is shown any more.</summary>
    public bool IsEnded
    {
        get
        {
            lock (_lock)
            {
                return _ended;
            }
        }
    }

    /// <summary>
    /// The <see cref="TrustPromptCallback"/> of the session. True only for "Akceptuj". False for "Odrzuć", for a certificate rejected
    /// earlier in this session, after the end of the session, and when <paramref name="cancellationToken"/> (the request's) is cancelled
    /// while it waits; the dialog then stays open for the other requests waiting for it, and closes when none is left.
    /// </summary>
    public Task<bool> AskAsync(CertificateTrustRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (KeyOf(request.Certificate) is not { } key)
        {
            return Task.FromResult(false); // no fingerprint: nothing could be approved anyway
        }

        Question question;
        var schedule = false;
        lock (_lock)
        {
            if (_ended || cancellationToken.IsCancellationRequested || _rejected.Contains(key))
            {
                return Task.FromResult(false);
            }

            if (_accepted.TryGetValue(PeerOf(key), out var accepted) && accepted == key)
            {
                return Task.FromResult(true);
            }

            // A dialog that is closing because nobody waited any more does not take new requests: they get a dialog of their own.
            question = _undecided.Find(q => q.Key == key && !q.Abandoned.IsCancellationRequested) ?? Add(new Question(key, request));
            question.Waiters++;
            if (_shown is null && !_scheduled)
            {
                _scheduled = schedule = true;
            }
        }

        if (schedule)
        {
            Schedule();
        }

        return WaitAsync(question, cancellationToken);
    }

    /// <summary>True when the user rejected this certificate (fingerprint, host and port) in this session, so it is not asked about again.</summary>
    public bool WasRejected(CertificateRejection rejection)
    {
        ArgumentNullException.ThrowIfNull(rejection);
        lock (_lock)
        {
            return KeyOf(rejection) is { } key && _rejected.Contains(key);
        }
    }

    /// <summary>
    /// The end of the session: an open dialog closes as "Odrzuć", queued and later questions are refused. Called on the UI
    /// thread by <see cref="AppSession"/>; idempotent.
    /// </summary>
    public void End()
    {
        List<Question> refused;
        lock (_lock)
        {
            if (_ended)
            {
                return;
            }

            _ended = true;
            refused = _undecided.Where(q => !ReferenceEquals(q, _shown)).ToList();
            _undecided.RemoveAll(q => !ReferenceEquals(q, _shown));
        }

        _end.Cancel(); // the open dialog closes; its own completion answers its requests
        foreach (var question in refused)
        {
            question.Decision.TrySetResult(false);
        }
    }

    public void Dispose() => End();

    /// <summary>
    /// The window the dialog belongs to: the active window of the program (a module window, a dialog of it, the hub), or, while another
    /// program is active, the window opened last (the top of the session's modal windows). Never the sign-in window or another certificate
    /// dialog.
    /// </summary>
    internal static IWin32Window? ActiveSessionWindow() =>
        ChooseOwner(Form.ActiveForm, Application.OpenForms.Cast<Form>().ToList(), static form => form.Visible);

    /// <summary>
    /// The rule of <see cref="ActiveSessionWindow"/>: <paramref name="active"/> when it may own the dialog, otherwise the last of
    /// <paramref name="openForms"/> (in the order they opened) that may; null when none may. A window may own it when it is not disposed,
    /// <paramref name="isShown"/> holds for it, and it is neither the sign-in window nor another certificate dialog.
    /// </summary>
    /// <param name="isShown">Whether a window is on screen (<see cref="Control.Visible"/>; tests decide it, as their windows are never shown).</param>
    internal static Form? ChooseOwner(Form? active, IReadOnlyList<Form> openForms, Func<Form, bool> isShown)
    {
        ArgumentNullException.ThrowIfNull(openForms);
        ArgumentNullException.ThrowIfNull(isShown);
        bool Usable(Form form) => !form.IsDisposed && isShown(form) && form is not (LoginForm or CertificatePromptForm);

        if (active is not null && Usable(active))
        {
            return active;
        }

        return openForms.LastOrDefault(Usable);
    }

    /// <summary>The certificate dialog, modal over <paramref name="owner"/>; closed as "Odrzuć" when <paramref name="cancellationToken"/> is cancelled.</summary>
    internal static bool ShowDialog(CertificateTrustRequest request, IWin32Window? owner, CancellationToken cancellationToken)
    {
        using var dialog = new CertificatePromptForm(request);
        using var registration = cancellationToken.Register(() => CloseLater(dialog));
        dialog.Shown += (_, _) =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                dialog.Close();
            }
        };
        return dialog.ShowDialog(owner) == DialogResult.OK && !cancellationToken.IsCancellationRequested;
    }

    private static void CloseLater(Form dialog)
    {
        try
        {
            if (dialog.IsHandleCreated && !dialog.IsDisposed)
            {
                dialog.BeginInvoke(() =>
                {
                    if (!dialog.IsDisposed)
                    {
                        dialog.Close();
                    }
                });
            }
        }
        catch (InvalidOperationException)
        {
            // The handle was destroyed meanwhile: the dialog has closed.
        }
    }

    /// <summary>One certificate per host and port: the same certificate met by several requests is one question.</summary>
    private static string? KeyOf(CertificateRejection rejection) =>
        rejection.Fingerprint is { } fingerprint && CertificateFingerprint.Normalize(fingerprint) is { Length: > 0 } normalized
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{rejection.Host.ToLowerInvariant()}|{rejection.Port}|{normalized}")
            : null;

    /// <summary>The host and port part of a <see cref="KeyOf"/> key.</summary>
    private static string PeerOf(string key) => key[..key.LastIndexOf('|')];

    private Question Add(Question question)
    {
        _undecided.Add(question);
        return question;
    }

    private async Task<bool> WaitAsync(Question question, CancellationToken cancellationToken)
    {
        try
        {
            return await question.Decision.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            Leave(question);
            return false;
        }
    }

    /// <summary>A request stopped waiting. The last one to leave takes the question away: a queued one is dropped, an open dialog closes.</summary>
    private void Leave(Question question)
    {
        var drop = false;
        var close = false;
        lock (_lock)
        {
            if (question.Decision.Task.IsCompleted || --question.Waiters > 0)
            {
                return;
            }

            if (ReferenceEquals(_shown, question))
            {
                close = true;
            }
            else
            {
                drop = _undecided.Remove(question);
            }
        }

        if (close)
        {
            question.Abandoned.Cancel();
        }
        else if (drop)
        {
            question.Decision.TrySetResult(false);
        }
    }

    private void Schedule()
    {
        try
        {
            _ui.Post(static state => ((SessionTrustPrompt)state!).ShowNext(), this);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
        {
            // The UI thread no longer takes work (the program is closing): nothing can be shown, so everything waiting is refused.
            List<Question> refused;
            lock (_lock)
            {
                _scheduled = false;
                refused = _undecided.Where(q => !ReferenceEquals(q, _shown)).ToList();
                _undecided.RemoveAll(q => !ReferenceEquals(q, _shown));
            }

            foreach (var question in refused)
            {
                question.Decision.TrySetResult(false);
            }
        }
    }

    /// <summary>On the UI thread: shows the oldest undecided question, unless a dialog is open (one at a time, even inside its modal loop).</summary>
    private void ShowNext()
    {
        Question? next;
        lock (_lock)
        {
            _scheduled = false;
            if (_ended || _shown is not null || _undecided.Count == 0)
            {
                return;
            }

            next = _shown = _undecided[0];
        }

        var accepted = false;
        var answered = false;
        try
        {
            using var closing = CancellationTokenSource.CreateLinkedTokenSource(_end.Token, next.Abandoned.Token);
            if (!closing.IsCancellationRequested)
            {
                accepted = _present(next.Request, _owner(), closing.Token);
                answered = !closing.IsCancellationRequested;
                accepted &= answered;
            }
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            // The dialog could not be shown: the certificate is refused (fail closed), but this is not the user's rejection.
            accepted = false;
            answered = false;
        }
        finally
        {
            Finish(next, accepted, answered);
        }
    }

    private void Finish(Question question, bool accepted, bool answered)
    {
        var schedule = false;
        lock (_lock)
        {
            _shown = null;
            _undecided.Remove(question);

            // Only the user's own "Odrzuć" is remembered: not a dialog closed by the end of the session or because no request waited any more.
            if (answered && !accepted)
            {
                _rejected.Add(question.Key);
            }
            else if (accepted)
            {
                _accepted[PeerOf(question.Key)] = question.Key;
            }

            if (!_ended && _undecided.Count > 0 && !_scheduled)
            {
                _scheduled = schedule = true;
            }
        }

        question.Decision.TrySetResult(accepted);
        if (schedule)
        {
            Schedule();
        }
    }

    /// <summary>One certificate the user is (or will be) asked about, and the requests waiting for the answer.</summary>
    private sealed class Question(string key, CertificateTrustRequest request)
    {
        public string Key { get; } = key;

        /// <summary>The request that asked first: its handshake's certificate and reasons are what the dialog shows.</summary>
        public CertificateTrustRequest Request { get; } = request;

        public TaskCompletionSource<bool> Decision { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Cancelled when no request waits any more while the dialog is open; never disposed (no timer).</summary>
        public CancellationTokenSource Abandoned { get; } = new();

        /// <summary>Requests waiting; changed under the prompt's lock.</summary>
        public int Waiters { get; set; }
    }
}
