using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Forms;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Security;
using DsmAccess.Core.Session;
using DsmAccess.Tests.TestSupport;
using DsmAccess.WinForms;

namespace DsmAccess.Tests;

/// <summary>
/// After the sign-in the certificate prompt belongs to the session, not to the sign-in window. No window is shown: the dialog
/// is replaced by a presenter that records what it was asked, and the UI thread by a <see cref="QueueContext"/> that the test pumps.
/// </summary>
[Collection(StringsLanguageCollection.Name)]
public sealed class SessionTrustPromptTests
{
    private const string Renewed = "BB:BB:BB:BB";
    private static readonly DsmEndpoint Endpoint = new(true, "nas.invalid", 5001);

    [Fact]
    public async Task A_certificate_change_after_the_sign_in_asks_the_session_prompt_with_the_data_of_that_handshake()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        var signInAsked = 0;
        var policy = store.CreateTrustPolicy(Endpoint, (_, _) =>
        {
            Interlocked.Increment(ref signInAsked);
            return Task.FromResult(false);
        });
        var rejection = Rejection(Renewed);
        var attempts = 0;
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, _) =>
        {
            await Task.Yield();
            return Interlocked.Increment(ref attempts) == 1 ? throw Handshake(rejection) : FakeNas.Json(InfoBody);
        }), policy);
        using var session = Session(store, transport);

        CertificateTrustRequest? asked = null;
        var askedOnUi = false;
        using var prompt = new SessionTrustPrompt(context, () => null, (request, _, _) =>
        {
            asked = request;
            askedOnUi = context.IsPumping;
            return true;
        });
        session.UseTrustPrompt(prompt);

        var work = Task.Run(() => transport.DiscoverAllAsync());
        Assert.True(context.RunUntil(() => work.IsCompleted, TimeSpan.FromSeconds(10)), "the request did not end");
        await work;

        Assert.Equal(0, signInAsked);
        Assert.NotNull(asked);
        Assert.Same(rejection, asked!.Certificate); // the verdict of the failed handshake itself, not a second probe
        Assert.Equal(Endpoint, asked.Endpoint);
        Assert.True(askedOnUi, "the dialog was not shown on the UI thread");
        Assert.Equal(2, attempts);
        Assert.Equal(Renewed, store.ReadPinnedFingerprint(Endpoint).Value);
    }

    [Fact]
    public void The_sign_in_window_is_not_reachable_from_the_session_after_it_closed()
    {
        NavigationRig.InLanguage("pl", () =>
        {
            var store = new CredentialStore(new InMemorySecretStore());
            var (window, session) = SignInAndClose(store);
            using (session)
            {
                Collect();

                // The transport, its policy and the session are alive, as they are for the whole session after the sign-in.
                Assert.NotNull(session.Transport.TrustPolicy);
                Assert.False(window.IsAlive, "the closed sign-in window is still reachable (through the certificate prompt of the session's transport)");
                GC.KeepAlive(session);
            }
        });
    }

    [Fact]
    public void After_the_handoff_the_session_prompt_replaces_the_sign_in_prompt_and_the_end_of_the_session_releases_it()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        using var transport = new DsmTransport(Endpoint, new FakeNas(), store.CreateTrustPolicy(Endpoint, (_, _) => Task.FromResult(false)));
        var session = Session(store, transport);
        var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) => true);

        session.UseTrustPrompt(prompt);

        Assert.Same(prompt, session.TrustPrompt);
        Assert.Same(prompt, transport.TrustPolicy!.Prompt!.Target);

        session.Dispose();
        Assert.True(prompt.IsEnded);
        Assert.Null(transport.TrustPolicy.Prompt);
    }

    [Fact]
    public void After_a_session_ended_the_next_sign_in_window_still_resumes_on_the_UI_thread_and_the_next_session_still_asks()
    {
        // Program used to dispose the session prompt's WindowsFormsSynchronizationContext when a session ended, which destroyed the UI
        // thread's one marshaling control. After "Zmień profil", "Wyloguj" or an expired session, the next sign-in window's first await then
        // ended the program, and the next session's prompt refused every certificate without asking. Real contexts, real handles and the
        // thread's message queue, as in Program; no window is shown.
        Sta.Run(() =>
        {
            var uiThread = Environment.CurrentManagedThreadId;
            for (var cycle = 1; cycle <= 3; cycle++)
            {
                // The sign-in window: its first control makes WinForms install the thread's own context, through which its awaits resume.
                using (NavigationRig.Created(new Form()))
                {
                    var context = Assert.IsType<WindowsFormsSynchronizationContext>(SynchronizationContext.Current);
                    var resumed = false;
                    var failure = Record.Exception(() => context.Post(_ => resumed = Environment.CurrentManagedThreadId == uiThread, null));
                    Assert.True(failure is null, $"session {cycle}: the sign-in window's context no longer works: {failure?.Message}");
                    Assert.True(PumpUntil(() => resumed, TimeSpan.FromSeconds(10)), $"session {cycle}: the sign-in window's awaits do not resume on the UI thread");
                }

                // The session as Program runs it: the handoff, a question from a networking thread, the end of the operations, the disposal.
                var store = new CredentialStore(new InMemorySecretStore());
                using var transport = new DsmTransport(Endpoint, new FakeNas(), store.CreateTrustPolicy(Endpoint));
                var askedOnUi = false;
                using (var session = Session(store, transport))
                {
                    session.UseTrustPrompt(SessionTrustPrompt.ForUiThread(() => null, (_, _, _) =>
                    {
                        askedOnUi = Environment.CurrentManagedThreadId == uiThread;
                        return true;
                    }));
                    var ask = transport.TrustPolicy!.Prompt!;
                    var answer = Task.Run(() => ask(Request(Renewed), CancellationToken.None));

                    Assert.True(PumpUntil(() => answer.IsCompleted, TimeSpan.FromSeconds(10)), $"session {cycle}: the question never reached the UI thread");
                    Assert.True(AnswerOf(answer), $"session {cycle}: the certificate was refused without asking");
                    Assert.True(askedOnUi, $"session {cycle}: the dialog was not shown on the UI thread");
                    session.EndOperations();
                }
            }
        });
    }

    /// <summary>The answer of a question that already completed; outside the test methods (xUnit1031).</summary>
    private static bool AnswerOf(Task<bool> completed) => completed.GetAwaiter().GetResult();

    // ---------------------------------------------------------------- one dialog per certificate

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Requests_that_meet_the_same_certificate_wait_for_one_dialog_and_all_get_its_answer(bool accept)
    {
        var context = new QueueContext();
        var shown = 0;
        using var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) =>
        {
            shown++;
            return accept;
        });

        var first = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        var second = prompt.AskAsync(Request("bb:bb:bb:bb"), CancellationToken.None); // the same fingerprint, spelled differently

        Assert.True(context.RunUntil(() => first.IsCompleted && second.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.Equal(1, shown);
        Assert.Equal(accept, await first);
        Assert.Equal(accept, await second);
    }

    [Fact]
    public async Task A_request_that_asks_just_after_the_dialog_was_accepted_gets_the_same_answer_but_an_older_certificate_is_asked_again()
    {
        var context = new QueueContext();
        var shown = new List<string>();
        using var prompt = new SessionTrustPrompt(context, () => null, (request, _, _) =>
        {
            shown.Add(request.Fingerprint);
            return true;
        });

        var first = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => first.IsCompleted, TimeSpan.FromSeconds(10)));

        // Its handshake was refused while the dialog was open; it asks after the dialog closed, before the approval was saved.
        var late = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(late.IsCompleted);
        Assert.True(await late);

        // Another certificate is accepted later; the first one is never approved again without a dialog.
        var other = prompt.AskAsync(Request("CC:CC:CC:CC"), CancellationToken.None);
        Assert.True(context.RunUntil(() => other.IsCompleted, TimeSpan.FromSeconds(10)));
        var back = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => back.IsCompleted, TimeSpan.FromSeconds(10)));

        Assert.Equal([Renewed, "CC:CC:CC:CC", Renewed], shown);
    }

    [Fact]
    public async Task Concurrent_requests_through_the_transport_show_one_dialog_and_both_go_on_after_it_was_accepted()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        var policy = store.CreateTrustPolicy(Endpoint);
        var rejection = Rejection(Renewed);
        var refused = 0;
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, _) =>
        {
            await Task.Yield();
            if (!policy.IsApproved(Renewed))
            {
                Interlocked.Increment(ref refused);
                throw Handshake(rejection);
            }

            return FakeNas.Json(InfoBody);
        }), policy);
        using var session = Session(store, transport);
        var shown = 0;
        using var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) =>
        {
            shown++;
            return true;
        });
        session.UseTrustPrompt(prompt);

        // Both handshakes fail before the dialog is answered: the UI thread does not run until both requests are refused. Plain requests
        // (not discovery, whose catalog merge is not meant to run twice at once).
        Task Read() => Task.Run(async () =>
        {
            using var envelope = await transport.SendRawAsync(
                "entry.cgi", new Dictionary<string, string> { ["api"] = "SYNO.Example" }, DsmHttpMethod.Get, DsmRequestPolicy.SingleAttempt, null, CancellationToken.None);
        });
        var first = Read();
        var second = Read();
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref refused) == 2, TimeSpan.FromSeconds(10)));
        Assert.True(context.RunUntil(() => first.IsCompleted && second.IsCompleted, TimeSpan.FromSeconds(10)), "the requests did not end");
        await first;
        await second;

        // One dialog: either the second request joined it, or it found the certificate approved and went on without asking.
        Assert.Equal(1, shown);
        Assert.Equal(Renewed, store.ReadPinnedFingerprint(Endpoint).Value);
    }

    [Fact]
    public async Task Dialogs_for_different_certificates_are_shown_one_after_another_never_on_top_of_each_other()
    {
        var context = new QueueContext();
        SessionTrustPrompt? self = null;
        var open = 0;
        var mostOpen = 0;
        var order = new List<string>();
        Task<bool>? askedWhileOpen = null;
        using var prompt = self = new SessionTrustPrompt(context, () => null, (request, _, _) =>
        {
            mostOpen = Math.Max(mostOpen, ++open);
            order.Add(request.Fingerprint);
            if (askedWhileOpen is null)
            {
                // Another certificate comes while this dialog is open, and the dialog's modal loop runs whatever is posted.
                askedWhileOpen = self!.AskAsync(Request("CC:CC:CC:CC"), CancellationToken.None);
                context.RunPending();
            }

            open--;
            return true;
        });

        var first = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => first.IsCompleted && askedWhileOpen?.IsCompleted == true, TimeSpan.FromSeconds(10)));

        Assert.Equal(1, mostOpen);
        Assert.Equal([Renewed, "CC:CC:CC:CC"], order);
        Assert.True(await first);
        Assert.True(await askedWhileOpen!);
    }

    [Fact]
    public async Task A_certificate_rejected_in_the_session_is_not_asked_about_again_but_another_certificate_is()
    {
        var context = new QueueContext();
        var shown = new List<string>();
        using var prompt = new SessionTrustPrompt(context, () => null, (request, _, _) =>
        {
            shown.Add(request.Fingerprint);
            return false; // "Odrzuć"
        });

        var first = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => first.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.False(await first);
        Assert.True(prompt.WasRejected(Rejection(Renewed)));

        // An auto-refreshing view meets the same certificate again: refused at once, nothing is posted to the UI thread.
        var again = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(again.IsCompleted);
        Assert.False(await again);
        Assert.Equal(0, context.Pending);

        // The same certificate on another port is another question (the exception is bound to host and port).
        Assert.False(prompt.WasRejected(Rejection(Renewed, port: 5002)));

        var other = prompt.AskAsync(Request("CC:CC:CC:CC"), CancellationToken.None);
        Assert.True(context.RunUntil(() => other.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.Equal([Renewed, "CC:CC:CC:CC"], shown);
    }

    [Fact]
    public async Task A_request_rejected_in_the_session_fails_with_the_certificate_error_without_a_dialog()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, _) =>
        {
            await Task.Yield();
            throw Handshake(Rejection(Renewed));
        }), store.CreateTrustPolicy(Endpoint));
        using var session = Session(store, transport);
        var shown = 0;
        using var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) =>
        {
            shown++;
            return false;
        });
        session.UseTrustPrompt(prompt);

        for (var i = 0; i < 3; i++)
        {
            var work = Task.Run(() => transport.DiscoverAllAsync());
            Assert.True(context.RunUntil(() => work.IsCompleted, TimeSpan.FromSeconds(10)));
            var ex = await Assert.ThrowsAsync<DsmException>(() => work);
            Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
            Assert.Equal(Renewed, ex.Certificate?.Fingerprint);
        }

        Assert.Equal(1, shown);
        Assert.True(store.ReadPinnedFingerprint(Endpoint).IsMissing);
    }

    // ---------------------------------------------------------------- the end of the session

    [Fact]
    public async Task The_end_of_the_session_closes_the_open_dialog_as_rejected_refuses_the_queued_ones_and_shows_nothing_later()
    {
        var context = new QueueContext();
        SessionTrustPrompt? self = null;
        var shown = 0;
        var closedByTheEnd = false;
        using var prompt = self = new SessionTrustPrompt(context, () => null, (_, _, token) =>
        {
            shown++;
            self!.End(); // the session expires while the dialog is open
            closedByTheEnd = token.IsCancellationRequested;
            return true; // and "Akceptuj" is pressed in the same instant
        });

        var open = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        var queued = prompt.AskAsync(Request("CC:CC:CC:CC"), CancellationToken.None);
        Assert.True(context.RunUntil(() => open.IsCompleted && queued.IsCompleted, TimeSpan.FromSeconds(10)));

        Assert.True(closedByTheEnd, "the dialog's token was not cancelled by the end of the session");
        Assert.False(await open);
        Assert.False(await queued);
        Assert.False(prompt.WasRejected(Rejection(Renewed))); // closed by the end, not rejected by the user

        var later = prompt.AskAsync(Request("DD:DD:DD:DD"), CancellationToken.None);
        Assert.True(later.IsCompleted);
        Assert.False(await later);
        context.RunPending();
        Assert.Equal(1, shown);
    }

    [Fact]
    public async Task After_the_session_ended_a_changed_certificate_is_refused_and_nothing_is_saved()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, _) =>
        {
            await Task.Yield();
            throw Handshake(Rejection(Renewed));
        }), store.CreateTrustPolicy(Endpoint));
        using var session = Session(store, transport);
        var shown = 0;
        session.UseTrustPrompt(new SessionTrustPrompt(context, () => null, (_, _, _) =>
        {
            shown++;
            return true;
        }));

        session.EndOperations(); // what Program does when the hub closed, before the logout

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DiscoverAllAsync());
        Assert.Equal(DsmErrorKind.UntrustedCertificate, ex.Kind);
        context.RunPending();
        Assert.Equal(0, shown);
        Assert.True(store.ReadPinnedFingerprint(Endpoint).IsMissing);
    }

    // ---------------------------------------------------------------- requests that stop waiting

    [Fact]
    public async Task A_request_that_stops_waiting_leaves_the_dialog_to_the_others_and_the_last_one_closes_it_without_a_rejection()
    {
        var context = new QueueContext();
        using var leaves = new CancellationTokenSource();
        using var alone = new CancellationTokenSource();
        var round = 0;
        var keptForTheOther = false;
        var closedWhenNobodyWaits = false;
        using var prompt = new SessionTrustPrompt(context, () => null, (_, _, token) =>
        {
            if (++round == 1)
            {
                leaves.Cancel(); // one of two waiting requests is cancelled (its window closed)
                keptForTheOther = !SpinWait.SpinUntil(() => token.IsCancellationRequested, TimeSpan.FromMilliseconds(300));
                return true;
            }

            alone.Cancel(); // the only waiting request is cancelled
            closedWhenNobodyWaits = SpinWait.SpinUntil(() => token.IsCancellationRequested, TimeSpan.FromSeconds(10));
            return true;
        });

        var cancelled = prompt.AskAsync(Request(Renewed), leaves.Token);
        var waiting = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => cancelled.IsCompleted && waiting.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.True(keptForTheOther, "the dialog closed although another request still waited for it");
        Assert.False(await cancelled);
        Assert.True(await waiting);

        var lonely = prompt.AskAsync(Request("CC:CC:CC:CC"), alone.Token);
        Assert.True(context.RunUntil(() => lonely.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.True(closedWhenNobodyWaits, "the dialog stayed open with nobody waiting for it");
        Assert.False(await lonely);
        Assert.False(prompt.WasRejected(Rejection("CC:CC:CC:CC")));
    }

    [Fact]
    public async Task A_transfer_cancelled_while_it_waits_for_the_decision_is_reported_as_cancelled_not_as_a_refused_certificate()
    {
        var context = new QueueContext();
        var store = new CredentialStore(new InMemorySecretStore());
        using var transport = new DsmTransport(Endpoint, new DelegateHandler(async (_, _) =>
        {
            await Task.Yield();
            throw Handshake(Rejection(Renewed));
        }), store.CreateTrustPolicy(Endpoint));
        using var session = Session(store, transport);
        using var cts = new CancellationTokenSource();
        Task? work = null;
        session.UseTrustPrompt(new SessionTrustPrompt(context, () => null, (_, _, _) =>
        {
            cts.Cancel(); // the user cancels the operation while the dialog is open
            SpinWait.SpinUntil(() => work!.IsCompleted, TimeSpan.FromSeconds(10));
            return false;
        }));

        work = Task.Run(() => transport.DiscoverAllAsync(cts.Token));
        Assert.True(context.RunUntil(() => work.IsCompleted, TimeSpan.FromSeconds(10)));

        var ex = await Assert.ThrowsAsync<DsmException>(() => work);
        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
    }

    [Fact]
    public async Task The_dialog_is_owned_by_the_window_the_owner_function_gives_on_the_UI_thread()
    {
        var context = new QueueContext();
        var window = new Owner();
        IWin32Window? given = null;
        var readOnUi = false;
        using var prompt = new SessionTrustPrompt(context, () =>
        {
            readOnUi = context.IsPumping;
            return window;
        }, (_, owner, _) =>
        {
            given = owner;
            return true;
        });

        var asked = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => asked.IsCompleted, TimeSpan.FromSeconds(10)));
        Assert.True(await asked);
        Assert.Same(window, given);
        Assert.True(readOnUi);
    }

    [Fact]
    public void The_dialog_belongs_to_the_active_session_window_and_never_to_the_sign_in_window_or_another_certificate_dialog()
    {
        // The rule of ActiveSessionWindow. The windows have handles but are never shown: the test says which are on screen.
        NavigationRig.InLanguage("pl", () =>
        {
            var store = new CredentialStore(new InMemorySecretStore());
            using var hub = NavigationRig.Created(new Form());
            using var module = NavigationRig.Created(new Form());
            using var signIn = NavigationRig.Created(new LoginForm(store));
            using var otherDialog = NavigationRig.Created(new CertificatePromptForm(Request("CC:CC:CC:CC")));
            using var hidden = NavigationRig.Created(new Form());
            var onScreen = new HashSet<Form> { hub, module, signIn, otherDialog };
            bool IsShown(Form form) => onScreen.Contains(form);
            IReadOnlyList<Form> open = [hub, module, signIn, otherDialog, hidden]; // in the order they opened

            // The program's active window owns the dialog: a module window, or the hub.
            Assert.Same(module, SessionTrustPrompt.ChooseOwner(module, open, IsShown));
            Assert.Same(hub, SessionTrustPrompt.ChooseOwner(hub, open, IsShown));

            // Another certificate dialog or the sign-in window is active: the session window opened last owns it, never they.
            Assert.Same(module, SessionTrustPrompt.ChooseOwner(otherDialog, open, IsShown));
            Assert.Same(module, SessionTrustPrompt.ChooseOwner(signIn, open, IsShown));

            // Another program is active: the session window opened last (the top of its modal windows); a hidden window is skipped.
            Assert.Same(module, SessionTrustPrompt.ChooseOwner(null, open, IsShown));

            // A closed window never owns it.
            module.Dispose();
            Assert.Same(hub, SessionTrustPrompt.ChooseOwner(module, open, IsShown));

            // No session window is on screen: no owner.
            Assert.Null(SessionTrustPrompt.ChooseOwner(null, [signIn, otherDialog, hidden], IsShown));
        });
    }

    [Fact]
    public async Task A_dialog_that_cannot_be_shown_refuses_the_certificate_without_remembering_a_rejection()
    {
        var context = new QueueContext();
        using var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) => throw new InvalidOperationException("no window"));

        var asked = prompt.AskAsync(Request(Renewed), CancellationToken.None);
        Assert.True(context.RunUntil(() => asked.IsCompleted, TimeSpan.FromSeconds(10)));

        Assert.False(await asked);
        Assert.False(prompt.WasRejected(Rejection(Renewed)));
    }

    // ---------------------------------------------------------------- the container terminal

    [Fact]
    public void A_refused_terminal_certificate_is_carried_in_the_snapshot_with_its_verdict()
    {
        using var transport = new DsmTransport(Endpoint, new FakeNas());
        transport.AdoptSession("sid", null);
        var sockets = new List<ScriptedTerminalSocket>();
        using var terminal = new DsmAccess.Core.Containers.ContainerTerminalSession(
            transport, "web", new DsmAccess.Core.Containers.TerminalTexts(l => l, "T", "C"),
            new DsmAccess.Core.Containers.TerminalTimings { Opening = TimeSpan.FromMinutes(5) },
            (role, _, emit) =>
            {
                var socket = new ScriptedTerminalSocket(role, emit);
                sockets.Add(socket);
                return socket;
            });
        var rejection = Rejection(Renewed);

        _ = terminal.OpenAsync();
        sockets[0].Emit(new DsmAccess.Core.Containers.TerminalCertificateRejected(rejection));

        var snapshot = terminal.Snapshot;
        Assert.Equal(DsmAccess.Core.Containers.TerminalError.CertificateRejected, snapshot.Error);
        Assert.Same(rejection, snapshot.RejectedCertificate);
    }

    [Theory]
    [InlineData("pl", true, false, "zamknij okno terminala i odśwież listę kontenerów (F5)")]
    [InlineData("en", true, false, "close the terminal window and refresh the container list (F5)")]
    [InlineData("pl", true, true, "odrzucono w tej sesji, więc program nie zapyta o niego ponownie. Aby go zweryfikować, zaloguj się ponownie.")]
    [InlineData("en", true, true, "was rejected in this session, so the program does not ask about it again. To verify it, sign in again.")]
    public void The_terminal_says_where_a_certificate_that_may_be_approved_is_accepted(string language, bool canBeApproved, bool rejectedInSession, string expected)
    {
        try
        {
            Strings.SetLanguage(language);
            var text = Strings.CtTermError(TerminalFailure(canBeApproved), "web", rejectedInSession);
            Assert.Contains(expected, text, StringComparison.Ordinal);
            Assert.StartsWith(language == "pl" ? "Certyfikat serwera nas.invalid:5001 został odrzucony." : "The certificate of nas.invalid:5001 was rejected.", text,
                StringComparison.Ordinal);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    [Theory]
    [InlineData(false, "zamknij okno terminala i odśwież listę kontenerów (F5)", "odrzucono w tej sesji")]
    [InlineData(true, "odrzucono w tej sesji, więc program nie zapyta o niego ponownie. Aby go zweryfikować, zaloguj się ponownie.", "(F5)")]
    public void The_terminal_window_tells_from_the_session_prompt_whether_its_certificate_was_rejected_in_this_session(
        bool rejectedInSession, string expected, string absent)
    {
        // The window asks the session's prompt; it has a handle but is never shown.
        NavigationRig.InLanguage("pl", () =>
        {
            var context = new QueueContext();
            var store = new CredentialStore(new InMemorySecretStore());
            using var transport = new DsmTransport(Endpoint, new FakeNas());
            transport.AdoptSession("sid", null);
            using var session = Session(store, transport);
            var prompt = new SessionTrustPrompt(context, () => null, (_, _, _) => false); // "Odrzuć"
            session.UseTrustPrompt(prompt);
            if (rejectedInSession)
            {
                var asked = prompt.AskAsync(Request(Renewed), CancellationToken.None);
                Assert.True(context.RunUntil(() => asked.IsCompleted, TimeSpan.FromSeconds(10)));
            }

            var sockets = new List<ScriptedTerminalSocket>();
            using var terminal = new DsmAccess.Core.Containers.ContainerTerminalSession(
                transport, "web", new DsmAccess.Core.Containers.TerminalTexts(l => l, "T", "C"),
                new DsmAccess.Core.Containers.TerminalTimings { Opening = TimeSpan.FromMinutes(5) },
                (role, _, emit) =>
                {
                    var socket = new ScriptedTerminalSocket(role, emit);
                    sockets.Add(socket);
                    return socket;
                });
            using var form = NavigationRig.Created(new ContainerTerminalForm(session, "web", terminal));
            SynchronizationContext.SetSynchronizationContext(null); // nobody pumps this thread; the test applies the window's updates

            _ = terminal.OpenAsync();
            sockets[0].Emit(new DsmAccess.Core.Containers.TerminalCertificateRejected(Rejection(Renewed)));
            form.ApplyLatestForTests();

            Assert.Equal(DsmAccess.Core.Containers.TerminalPhase.Ended, terminal.Snapshot.Phase);
            Assert.Contains(expected, form.StateBox.Text, StringComparison.Ordinal);
            Assert.DoesNotContain(absent, form.StateBox.Text, StringComparison.Ordinal);
        });
    }

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public void A_terminal_certificate_that_cannot_be_approved_gets_no_hint(string language)
    {
        try
        {
            Strings.SetLanguage(language);
            var text = Strings.CtTermError(TerminalFailure(canBeApproved: false), "web", certificateRejectedInSession: false);
            Assert.DoesNotContain("F5", text, StringComparison.Ordinal);
            Assert.EndsWith(language == "pl" ? "Identyfikator sesji nie został wysłany." : "The session ID was not sent.", text, StringComparison.Ordinal);
        }
        finally
        {
            Strings.SetLanguage(null);
        }
    }

    // ---------------------------------------------------------------- helpers

    private static CertificateTrustRequest Request(string fingerprint) => new(Endpoint, Rejection(fingerprint));

    private static DsmAccess.Core.Containers.TerminalSnapshot TerminalFailure(bool canBeApproved) =>
        new(DsmAccess.Core.Containers.TerminalPhase.Ended, false, DsmAccess.Core.Containers.TerminalError.CertificateRejected, "nas.invalid:5001",
            DsmAccess.Core.Containers.TerminalEnd.Failed, false)
        {
            CertificateProblems = CertificateProblems.UntrustedIssuer,
            RejectedCertificate = Rejection(Renewed) with { CanBeApproved = canBeApproved },
        };

    private sealed class Owner : IWin32Window
    {
        public IntPtr Handle => IntPtr.Zero;
    }

    internal const string InfoBody = "{\"success\":true,\"data\":{\"SYNO.API.Auth\":{\"path\":\"entry.cgi\",\"minVersion\":1,\"maxVersion\":7}}}";

    internal static CertificateRejection Rejection(string fingerprint, string host = "nas.invalid", int port = 5001) =>
        new(host, port, CertificateProblems.UntrustedIssuer,
            new CertificateDetails(fingerprint, "CN=nas", "CN=nas", DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)),
            CanBeApproved: true);

    /// <summary>A refused handshake as the TLS stack surfaces it: the verdict travels inside the exception of that attempt.</summary>
    internal static HttpRequestException Handshake(CertificateRejection rejection) =>
        new("The SSL connection could not be established, see inner exception.", new CertificateRejectedException(rejection));

    internal static AppSession Session(CredentialStore store, DsmTransport transport) =>
        new(store, transport, new DsmAuthenticationService(transport), NasConnectionTarget.Direct(transport.Endpoint), "alex", false);

    /// <summary>
    /// The real sign-in window builds the transport of a successful sign-in (its own <c>ConnectAsync</c>, no network: an https address needs no
    /// consent and nothing is sent), completes and closes, and is disposed as <c>Program</c> disposes it. Only a weak reference is kept.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static (WeakReference Window, AppSession Session) SignInAndClose(CredentialStore store)
    {
        var form = NavigationRig.Created(new LoginForm(store));
        var target = NasConnectionTarget.Direct(Endpoint);
        var connect = (Task)typeof(LoginForm).GetMethod("ConnectAsync", BindingFlags.NonPublic | BindingFlags.Instance)!
            .Invoke(form, [target, false, CancellationToken.None])!;
        Assert.True(PumpUntil(() => connect.IsCompleted, TimeSpan.FromSeconds(10)), "ConnectAsync did not end");
        var connection = connect.GetType().GetProperty("Result")!.GetValue(connect)!;
        var transport = (DsmTransport)connection.GetType().GetProperty("Transport")!.GetValue(connection)!;
        Assert.NotNull(transport.TrustPolicy?.Prompt); // the sign-in window asks while it signs in

        var session = Session(store, transport);
        typeof(LoginForm).GetMethod("Complete", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(form, [session]);
        Assert.Same(session, form.Session);
        form.Dispose();
        return (new WeakReference(form), session);
    }

    internal static bool PumpUntil(Func<bool> condition, TimeSpan limit)
    {
        var stop = Environment.TickCount64 + (long)limit.TotalMilliseconds;
        while (!condition())
        {
            if (Environment.TickCount64 > stop)
            {
                return false;
            }

            Application.DoEvents();
            Thread.Sleep(10);
        }

        return true;
    }

    private static void Collect()
    {
        for (var i = 0; i < 3; i++)
        {
            GC.Collect();
            GC.WaitForPendingFinalizers();
        }

        GC.Collect();
    }
}

/// <summary>A UI thread stand-in: <see cref="Post"/> queues, and the test runs the queue on its own thread with <see cref="RunUntil"/>.</summary>
internal sealed class QueueContext : SynchronizationContext
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

    [ThreadStatic]
    private static QueueContext? _pumping;

    /// <summary>True on the thread that currently runs this context's queue.</summary>
    public bool IsPumping => ReferenceEquals(_pumping, this);

    public int Pending => _queue.Count;

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException("The session prompt never blocks on the UI thread.");

    /// <summary>Runs queued callbacks until <paramref name="done"/> holds; false when <paramref name="limit"/> passed first.</summary>
    public bool RunUntil(Func<bool> done, TimeSpan limit)
    {
        var previous = Current;
        var outer = _pumping;
        SetSynchronizationContext(this);
        _pumping = this;
        try
        {
            var stop = Environment.TickCount64 + (long)limit.TotalMilliseconds;
            while (!done())
            {
                if (Environment.TickCount64 > stop)
                {
                    return false;
                }

                if (_queue.TryTake(out var item, 10))
                {
                    item.Callback(item.State);
                }
            }

            return true;
        }
        finally
        {
            _pumping = outer;
            SetSynchronizationContext(previous);
        }
    }

    /// <summary>Runs whatever is queued now (and what those callbacks queue), without waiting for more.</summary>
    public void RunPending()
    {
        var previous = Current;
        var outer = _pumping;
        SetSynchronizationContext(this);
        _pumping = this;
        try
        {
            while (_queue.TryTake(out var item))
            {
                item.Callback(item.State);
            }
        }
        finally
        {
            _pumping = outer;
            SetSynchronizationContext(previous);
        }
    }
}
