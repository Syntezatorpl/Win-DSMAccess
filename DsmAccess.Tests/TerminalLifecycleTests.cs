using System.Net.WebSockets;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// Terminal session ownership, the single send queue and the bounded, ordered shutdown. Deterministic: fake sockets, a fake
/// WebSocket and a manual clock; no NAS.
/// </summary>
public sealed class TerminalLifecycleTests
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(750);
    private static readonly TerminalSessionInfo Main = new("web", "web");

    // ------------------------------------------------------------ harness

    private sealed class Harness : IAsyncDisposable
    {
        public Harness(string name = "A", TerminalTimings? timings = null)
        {
            Name = name;
            Transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), new FakeNas());
            Transport.AdoptSession("sid", null);
            Session = new ContainerTerminalSession(
                Transport, "web", new TerminalTexts(l => "You: " + l, "Terminal:", "Control-C"),
                timings ?? new TerminalTimings { CorrelationSettle = Settle },
                (role, _, emit) =>
                {
                    var socket = new ScriptedTerminalSocket(role, emit);
                    lock (Sockets)
                    {
                        Sockets.Add(socket);
                    }

                    return socket;
                },
                Time);
            Session.Changed += s =>
            {
                lock (Snapshots)
                {
                    Snapshots.Add(s);
                }
            };
        }

        public string Name { get; }
        public ManualTimeProvider Time { get; } = new();
        public DsmTransport Transport { get; }
        public ContainerTerminalSession Session { get; }
        public List<ScriptedTerminalSocket> Sockets { get; } = [];
        public List<TerminalSnapshot> Snapshots { get; } = [];

        public ScriptedTerminalSocket[] Monitors
        {
            get
            {
                lock (Sockets)
                {
                    return [.. Sockets.Where(s => s.Role == TerminalRole.Monitor)];
                }
            }
        }

        public ScriptedTerminalSocket[] Terminals
        {
            get
            {
                lock (Sockets)
                {
                    return [.. Sockets.Where(s => s.Role == TerminalRole.Terminal)];
                }
            }
        }

        public ScriptedTerminalSocket Monitor => Monitors[^1];

        public ScriptedTerminalSocket Terminal => Terminals[^1];

        public IEnumerable<string> AllSent
        {
            get
            {
                lock (Sockets)
                {
                    return Sockets.SelectMany(s => s.Sent).ToList();
                }
            }
        }

        /// <summary>Open, baseline list, create acknowledged, own list, settle: the terminal socket exists.</summary>
        public void OpenAndIdentify(string id)
        {
            Session.OpenAsync().GetAwaiter().GetResult();
            Monitor.Emit(new TerminalSessions([Main]));
            Monitor.Emit(new TerminalCreated(true));
            Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo(id, "sh")]));
            Time.Advance(Settle);
        }

        public void Attach()
        {
            Terminal.Emit(new TerminalEntered(true));
            Terminal.Emit(new TerminalAttached(TerminalCodes.AttachSucceeded));
        }

        public void Prepare() => Terminal.Emit(new TerminalOutput("echo\r\n" + Session.CurrentReadyMarker + "\r\n"));

        public void OpenToRunning(string id)
        {
            OpenAndIdentify(id);
            Attach();
            Prepare();
            Assert.Equal(TerminalPhase.Running, Session.Snapshot.Phase);
        }

        /// <summary>Ends the session; the clock is advanced so a delete nobody acknowledges times out instead of hanging the test.</summary>
        public async ValueTask DisposeAsync()
        {
            var disposing = Session.DisposeAsync().AsTask();
            await AdvanceUntilAsync(Time, disposing, TimeSpan.FromSeconds(5));
            Transport.Dispose();
        }

        /// <summary>Closes and acknowledges the delete as the NAS does: a list without the session, after the delete was sent.</summary>
        public async Task<TerminalCleanup> CloseWithAcknowledgementAsync()
        {
            var closing = Session.CloseAsync();
            await WaitUntilAsync(() => Contains(Monitor.Sent, "\"delete\""));
            Monitor.Emit(new TerminalSessions([Main]));
            return await closing.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private static bool Contains(IEnumerable<string> frames, string fragment) => frames.Any(f => f.Contains(fragment, StringComparison.Ordinal));

    // ------------------------------------------------------------ correlation

    [Fact]
    public async Task The_full_flow_identifies_attaches_prepares_runs_and_deletes_with_acknowledgement()
    {
        await using var h = new Harness();

        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        Assert.Contains("""["create","/bin/sh"]""", h.Monitor.Sent);
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("abc123", "sh")]));
        h.Monitor.Emit(new TerminalCreated(true));
        Assert.Empty(h.Terminals); // not before the settle window
        h.Time.Advance(Settle);
        Assert.Single(h.Terminals);

        h.Attach();
        Assert.Contains("""["attach","abc123",false]""", h.Terminal.Sent);
        Assert.Contains("""["resize",24,80]""", h.Terminal.Sent);
        var marker = h.Session.CurrentReadyMarker!;
        Assert.StartsWith(ContainerTerminalSession.ReadyMarkerPrefix, marker, StringComparison.Ordinal);
        Assert.DoesNotContain(h.Terminal.Sent, f => f.Contains(marker, StringComparison.Ordinal)); // its own echo cannot end preparation

        h.Prepare();
        var running = h.Session.Snapshot;
        Assert.Equal(TerminalPhase.Running, running.Phase);
        Assert.True(running.PreparationConfirmed);
        Assert.True(running.CanSend);
        Assert.True(h.Session.SendLine("ls"));
        Assert.Contains("[\"data\",\"ls\\r\"]", h.Terminal.Sent);

        var closing = h.Session.CloseAsync();
        await WaitUntilAsync(() => Contains(h.Monitor.Sent, "\"delete\""));
        Assert.Equal(TerminalEnd.UserClosed, h.Session.Snapshot.End);
        h.Monitor.Emit(new TerminalSessions([Main]));
        var cleanup = await closing.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(new TerminalCleanup(TerminalCleanupOutcome.Deleted, "abc123"), cleanup);
        Assert.Equal(1, h.Monitor.CloseCalls);
        Assert.Equal(1, h.Terminal.CloseCalls);
        Assert.Equal(cleanup, h.Session.Snapshot.Cleanup);
        Assert.False(h.Session.SendLine("ls"));
    }

    [Fact]
    public async Task Two_simultaneous_creators_never_attach_or_delete_the_other_ones_session()
    {
        // Both monitors get every list; the NAS handles A's create, then B's (answer, then the new list), all inside the settle window.
        await using var a = new Harness("A");
        await using var b = new Harness("B");
        await a.Session.OpenAsync();
        await b.Session.OpenAsync();
        TerminalSessionInfo sA = new("sA", "sh"), sB = new("sB", "sh");

        foreach (var h in new[] { a, b })
        {
            h.Monitor.Emit(new TerminalSessions([Main]));
        }

        a.Monitor.Emit(new TerminalCreated(true));
        a.Monitor.Emit(new TerminalSessions([Main, sA]));
        b.Monitor.Emit(new TerminalSessions([Main, sA]));
        b.Monitor.Emit(new TerminalCreated(true));
        a.Monitor.Emit(new TerminalSessions([Main, sA, sB]));
        b.Monitor.Emit(new TerminalSessions([Main, sA, sB]));
        a.Time.Advance(Settle);
        b.Time.Advance(Settle);

        foreach (var h in new[] { a, b })
        {
            var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));
            Assert.Equal(TerminalError.AmbiguousSession, h.Session.Snapshot.Error);
            Assert.Empty(h.Terminals); // nothing attached
            Assert.False(Contains(h.AllSent, "\"delete\"")); // nothing deleted
            Assert.Equal(TerminalCleanupOutcome.NotIdentified, cleanup.Outcome);
        }
    }

    [Fact]
    public async Task A_late_foreign_session_while_opening_stops_the_attempt_and_deletes_nothing()
    {
        // The other client's session shows up after ours was taken but before it runs: what we attached may not be ours.
        await using var h = new Harness();
        h.OpenAndIdentify("sB");
        h.Attach();
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("sB", "sh"), new TerminalSessionInfo("sA", "sh")]));

        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalError.AmbiguousSession, h.Session.Snapshot.Error);
        Assert.Equal(TerminalCleanupOutcome.NotIdentified, cleanup.Outcome);
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task Several_new_candidates_in_one_list_are_ambiguous()
    {
        await using var h = new Harness();
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Monitor.Emit(new TerminalCreated(true));
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("x1", "sh"), new TerminalSessionInfo("x2", "sh")]));
        h.Time.Advance(Settle);

        Assert.Equal(TerminalError.AmbiguousSession, h.Session.Snapshot.Error);
        Assert.Empty(h.Terminals);
        Assert.Equal(TerminalCleanupOutcome.NotIdentified, (await h.Session.CloseAsync()).Outcome);
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task A_session_that_appeared_between_the_baseline_and_ours_counts_as_a_second_candidate()
    {
        await using var h = new Harness();
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("foreign", "sh")])); // before our answer
        h.Monitor.Emit(new TerminalCreated(true));
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("foreign", "sh"), new TerminalSessionInfo("ours", "sh")]));
        h.Time.Advance(Settle);

        Assert.Equal(TerminalError.AmbiguousSession, h.Session.Snapshot.Error);
        Assert.Empty(h.Terminals);
    }

    [Fact]
    public async Task Without_the_create_answer_nothing_is_attached()
    {
        await using var h = new Harness(timings: new TerminalTimings { CorrelationSettle = Settle, Opening = TimeSpan.FromSeconds(20) });
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("someone", "sh")]));
        h.Time.Advance(TimeSpan.FromSeconds(10));
        Assert.Empty(h.Terminals);

        h.Time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(TerminalError.OpenTimeout, h.Session.Snapshot.Error);
        Assert.Equal(TerminalCleanupOutcome.NotIdentified, (await h.Session.CloseAsync()).Outcome);
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task Out_of_order_events_answer_before_list_and_a_stray_answer_before_create()
    {
        await using var h = new Harness();
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalCreated(true)); // before our create was sent: ignored
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Monitor.Emit(new TerminalCreated(true)); // our answer, before the list that shows the session
        h.Time.Advance(Settle);
        Assert.Empty(h.Terminals);

        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("mine", "sh")]));
        h.Time.Advance(Settle);

        Assert.Single(h.Terminals);
    }

    [Fact]
    public async Task A_candidate_that_vanishes_before_it_is_used_fails_without_delete()
    {
        await using var h = new Harness();
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Monitor.Emit(new TerminalCreated(true));
        h.Monitor.Emit(new TerminalSessions([Main, new TerminalSessionInfo("x", "sh")]));
        h.Monitor.Emit(new TerminalSessions([Main]));
        h.Time.Advance(Settle);

        Assert.Equal(TerminalError.CreateFailed, h.Session.Snapshot.Error);
        Assert.Empty(h.Terminals);
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task A_session_held_by_another_client_is_never_deleted()
    {
        await using var h = new Harness();
        h.OpenAndIdentify("x1");
        h.Terminal.Emit(new TerminalEntered(true));
        h.Terminal.Emit(new TerminalAttached(TerminalCodes.AttachedElsewhere));

        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalError.AnotherClientHoldsSession, h.Session.Snapshot.Error);
        Assert.Equal(new TerminalCleanup(TerminalCleanupOutcome.HeldByAnotherClient, "x1"), cleanup);
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task An_identified_session_that_refused_attach_is_deleted_so_it_does_not_linger()
    {
        await using var h = new Harness();
        h.OpenAndIdentify("x1");
        h.Terminal.Emit(new TerminalEntered(true));
        h.Terminal.Emit(new TerminalAttached(TerminalCodes.AttachFailed));
        await WaitUntilAsync(() => Contains(h.Monitor.Sent, "\"delete\""));
        h.Monitor.Emit(new TerminalSessions([Main]));

        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalError.AttachRefused, h.Session.Snapshot.Error);
        Assert.Equal(new TerminalCleanup(TerminalCleanupOutcome.Deleted, "x1"), cleanup);
    }

    // ------------------------------------------------------------ identity across reopen

    [Fact]
    public async Task Late_failures_timers_and_events_of_a_closed_attempt_do_not_touch_the_reopened_one()
    {
        await using var h = new Harness();
        h.OpenToRunning("old");
        var oldMonitor = h.Monitor;
        var oldTerminal = h.Terminal;
        var held = new TaskCompletionSource<TerminalSendResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        oldTerminal.OnSend = frame => frame.Contains("late", StringComparison.Ordinal) ? held.Task : Task.FromResult(TerminalSendResult.Done);
        Assert.True(h.Session.SendLine("late"));

        var closing = h.Session.CloseAsync();
        await WaitUntilAsync(() => Contains(oldMonitor.Sent, "\"delete\""));
        oldMonitor.Emit(new TerminalSessions([Main]));
        held.SetResult(new TerminalSendResult(TerminalSendStatus.Failed, "boom")); // completes during the cleanup
        await closing.WaitAsync(TimeSpan.FromSeconds(5));

        h.OpenToRunning("new");
        oldTerminal.Emit(new TerminalDisconnected("old socket"));
        oldTerminal.Emit(new TerminalClosed(TerminalCodes.ExecEnded));
        oldMonitor.Emit(new TerminalSessions([Main]));
        h.Time.Advance(TimeSpan.FromMinutes(1)); // any timer of the old attempt
        await Task.Delay(50); // let a stray send continuation run, if any were left

        var snapshot = h.Session.Snapshot;
        Assert.Equal(TerminalPhase.Running, snapshot.Phase);
        Assert.Equal(TerminalError.None, snapshot.Error);
        Assert.True(snapshot.CanSend);
    }

    [Fact]
    public async Task Reopening_after_an_exit_first_closes_the_sockets_of_the_ended_attempt()
    {
        await using var h = new Harness();
        h.OpenToRunning("x1");
        var (oldMonitor, oldTerminal) = (h.Monitor, h.Terminal);
        h.Terminal.Emit(new TerminalClosed(TerminalCodes.ExecEnded));
        await WaitUntilAsync(() => Contains(oldMonitor.Sent, "\"delete\""));
        oldMonitor.Emit(new TerminalSessions([Main]));

        await h.Session.OpenAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(1, oldMonitor.CloseCalls);
        Assert.Equal(1, oldTerminal.CloseCalls);
        Assert.Equal(2, h.Monitors.Length);
        Assert.Equal(TerminalPhase.Opening, h.Session.Snapshot.Phase);
    }

    [Fact]
    public async Task Each_open_has_its_own_preparation_marker_and_an_old_marker_does_not_finish_a_new_preparation()
    {
        await using var h = new Harness();
        h.OpenToRunning("one");
        var first = h.Session.CurrentReadyMarker;
        Assert.Equal(TerminalCleanupOutcome.Deleted, (await h.CloseWithAcknowledgementAsync()).Outcome);

        h.OpenAndIdentify("two");
        h.Attach();
        var second = h.Session.CurrentReadyMarker;
        h.Terminal.Emit(new TerminalOutput(first + "\r\n"));

        Assert.NotEqual(first, second);
        Assert.Equal(TerminalPhase.Opening, h.Session.Snapshot.Phase);
    }

    [Fact]
    public async Task A_preparation_without_its_marker_runs_but_is_reported_as_unconfirmed()
    {
        await using var h = new Harness();
        h.OpenAndIdentify("x");
        h.Attach();
        h.Terminal.Emit(new TerminalOutput("no marker here\r\n"));

        h.Time.Advance(TimeSpan.FromSeconds(3));

        var snapshot = h.Session.Snapshot;
        Assert.Equal(TerminalPhase.Running, snapshot.Phase);
        Assert.False(snapshot.PreparationConfirmed);
    }

    // ------------------------------------------------------------ ending

    [Fact]
    public async Task Close_is_idempotent_and_deletes_once()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");

        var first = h.Session.CloseAsync();
        var second = h.Session.CloseAsync();
        await WaitUntilAsync(() => Contains(h.Monitor.Sent, "\"delete\""));
        var third = h.Session.CloseAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));
        await first.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(first, second);
        Assert.Same(first, third);
        Assert.Single(h.Monitor.Sent, f => f.Contains("\"delete\"", StringComparison.Ordinal));
        Assert.Equal(1, h.Monitor.CloseCalls);
        Assert.Equal(1, h.Terminal.CloseCalls);
    }

    [Fact]
    public async Task An_unacknowledged_delete_is_reported_as_unknown_after_its_time_limit()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");

        var closing = h.Session.CloseAsync();
        await WaitUntilAsync(() => Contains(h.Monitor.Sent, "\"delete\""));
        Assert.False(closing.IsCompleted);
        await AdvanceUntilAsync(h.Time, closing, TimeSpan.FromSeconds(3));

        var cleanup = await closing;
        Assert.Equal(new TerminalCleanup(TerminalCleanupOutcome.DeleteUnconfirmed, "x"), cleanup);
        Assert.True(cleanup.NeedsAttention);
        Assert.Equal(1, h.Monitor.CloseCalls);
    }

    [Fact]
    public async Task A_delete_the_monitor_cannot_send_is_reported_and_the_sockets_still_close()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");
        h.Monitor.OnSend = _ => Task.FromResult(TerminalSendResult.Closed);

        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalCleanupOutcome.DeleteNotSent, cleanup.Outcome);
        Assert.Equal(1, h.Monitor.CloseCalls);
        Assert.Equal(1, h.Terminal.CloseCalls);
    }

    [Fact]
    public async Task The_command_exiting_ends_the_session_as_exited_and_cleans_up_once()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");

        h.Terminal.Emit(new TerminalClosed(TerminalCodes.ExecEnded));
        Assert.Equal(TerminalEnd.Exited, h.Session.Snapshot.End);
        await WaitUntilAsync(() => Contains(h.Monitor.Sent, "\"delete\""));
        h.Monitor.Emit(new TerminalSessions([Main]));
        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalCleanupOutcome.Deleted, cleanup.Outcome);
        Assert.Equal(TerminalError.None, h.Session.Snapshot.Error);
    }

    [Fact]
    public async Task A_session_that_left_the_list_ended_remotely_and_is_not_deleted_again()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");

        h.Monitor.Emit(new TerminalSessions([Main])); // the container stopped it, or another client closed it
        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalEnd.EndedRemotely, h.Session.Snapshot.End);
        Assert.Equal(new TerminalCleanup(TerminalCleanupOutcome.AlreadyGone, "x"), cleanup);
        Assert.False(Contains(h.Monitor.Sent, "\"delete\""));
    }

    [Fact]
    public async Task A_lost_terminal_connection_is_a_transport_failure_not_an_exit_or_a_user_close()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");

        h.Terminal.Emit(new TerminalDisconnected("reset by peer"));

        var snapshot = h.Session.Snapshot;
        Assert.Equal(TerminalEnd.Failed, snapshot.End);
        Assert.Equal(TerminalError.ConnectionLost, snapshot.Error);
        Assert.Equal("reset by peer", snapshot.ErrorDetail);
    }

    [Fact]
    public async Task Closing_while_opening_is_a_user_close_and_never_deletes_an_unidentified_session()
    {
        await using var h = new Harness();
        await h.Session.OpenAsync();
        h.Monitor.Emit(new TerminalSessions([Main]));

        var cleanup = await h.Session.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalEnd.UserClosed, h.Session.Snapshot.End);
        Assert.Equal(TerminalCleanupOutcome.NotIdentified, cleanup.Outcome); // create was sent: a session may exist
        Assert.False(Contains(h.AllSent, "\"delete\""));
    }

    [Fact]
    public async Task A_full_send_queue_is_reported_as_such_for_the_running_attempt()
    {
        await using var h = new Harness();
        h.OpenToRunning("x");
        h.Terminal.OnSend = _ => Task.FromResult(TerminalSendResult.Full);

        Assert.True(h.Session.SendLine("yes"));
        await WaitUntilAsync(() => h.Session.Snapshot.Error == TerminalError.SendQueueFull);

        Assert.Equal(TerminalPhase.Running, h.Session.Snapshot.Phase);
    }

    // ------------------------------------------------------------ the single send queue (TerminalFrameChannel)

    private static readonly TerminalChannelLimits FastLimits = new()
    {
        QueueCapacity = 256,
        SendTimeout = TimeSpan.FromSeconds(5),
        DrainTimeout = TimeSpan.FromMilliseconds(200),
        CloseTimeout = TimeSpan.FromMilliseconds(200),
    };

    [Fact]
    public async Task Concurrent_data_interrupt_and_resize_are_written_one_at_a_time_in_queue_order()
    {
        var socket = new FakeWebSocket { SendDelay = TimeSpan.FromMilliseconds(1) };
        await using var channel = new TerminalFrameChannel(socket, _ => { }, ex => ex.Message, FastLimits);

        var producers = Enumerable.Range(0, 3).Select(kind => Task.Run(async () =>
        {
            var results = new List<TerminalSendResult>();
            for (var i = 0; i < 40; i++)
            {
                var frame = kind switch
                {
                    0 => TerminalProtocol.Frame("data", $"line {i}\r"),
                    1 => TerminalProtocol.Frame("data", "\u0003"),
                    _ => TerminalProtocol.Frame("resize", 24, 12),
                };
                results.Add(await channel.SendAsync(frame));
            }

            return results;
        })).ToArray();
        var all = (await Task.WhenAll(producers)).SelectMany(r => r).ToList();

        Assert.All(all, r => Assert.Equal(TerminalSendStatus.Sent, r.Status));
        Assert.Equal(120, socket.SentFrames.Count);
        Assert.Equal(1, socket.MaxConcurrentSends);
        var lines = socket.SentFrames.Where(f => f.Contains("line ", StringComparison.Ordinal)).ToList();
        Assert.Equal(Enumerable.Range(0, 40).Select(i => TerminalProtocol.Frame("data", $"line {i}\r")), lines);
    }

    [Fact]
    public async Task A_full_queue_refuses_the_frame_immediately_instead_of_blocking()
    {
        var socket = new FakeWebSocket { SendGate = new TaskCompletionSource() };
        await using var channel = new TerminalFrameChannel(socket, _ => { }, ex => ex.Message, FastLimits with { QueueCapacity = 2 });

        var inFlight = channel.SendAsync("[\"data\",\"1\"]");
        await WaitUntilAsync(() => socket.MaxConcurrentSends == 1);
        var queued1 = channel.SendAsync("[\"data\",\"2\"]");
        var queued2 = channel.SendAsync("[\"data\",\"3\"]");
        var refused = channel.SendAsync("[\"data\",\"4\"]");

        Assert.Equal(TerminalSendStatus.QueueFull, (await refused).Status);
        socket.SendGate.SetResult();
        Assert.Equal(TerminalSendStatus.Sent, (await inFlight).Status);
        Assert.Equal(TerminalSendStatus.Sent, (await queued1).Status);
        Assert.Equal(TerminalSendStatus.Sent, (await queued2).Status);
    }

    [Fact]
    public async Task Closing_during_a_stuck_send_and_a_pending_receive_is_bounded_and_releases_everything()
    {
        var socket = new FakeWebSocket { SendGate = new TaskCompletionSource(), IgnoreSendCancellation = true };
        var events = new List<TerminalEvent>();
        var channel = new TerminalFrameChannel(socket, e => events.Add(e), ex => ex.Message, FastLimits);
        channel.StartReceiving();
        await WaitUntilAsync(() => socket.ReceivesInFlight == 1);
        var stuck = channel.SendAsync("[\"data\",\"x\"]");
        var dropped = channel.SendAsync("[\"data\",\"y\"]");
        await WaitUntilAsync(() => socket.MaxConcurrentSends == 1);

        var started = DateTime.UtcNow;
        var close = channel.CloseAsync();
        await close.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(3));
        Assert.Same(close, channel.CloseAsync());
        Assert.NotEqual(TerminalSendStatus.Sent, (await stuck).Status);
        Assert.Equal(TerminalSendStatus.NotOpen, (await dropped).Status);
        Assert.Equal(TerminalSendStatus.NotOpen, (await channel.SendAsync("[\"data\",\"z\"]")).Status);
        Assert.True(socket.Aborted);
        Assert.True(socket.Disposed);
        Assert.True(channel.ShutdownComplete);
        Assert.Empty(events); // our own close is not reported as a failure
    }

    [Fact]
    public async Task A_clean_close_sends_queued_frames_first_then_going_away()
    {
        var socket = new FakeWebSocket();
        var channel = new TerminalFrameChannel(socket, _ => { }, ex => ex.Message, FastLimits);
        channel.StartReceiving();
        var delete = channel.SendAsync("[\"delete\",\"x\"]");

        await channel.CloseAsync().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal(TerminalSendStatus.Sent, (await delete).Status);
        Assert.Equal(["[\"delete\",\"x\"]"], socket.SentFrames);
        Assert.Equal(WebSocketCloseStatus.EndpointUnavailable, socket.SentCloseStatus); // 1001
        Assert.True(channel.ShutdownComplete);
    }

    [Fact]
    public async Task A_close_frame_from_the_nas_is_reported_as_a_disconnect_and_a_protocol_close_as_an_exit()
    {
        var socket = new FakeWebSocket();
        var events = new List<TerminalEvent>();
        await using var channel = new TerminalFrameChannel(socket, e => { lock (events) { events.Add(e); } }, ex => ex.Message, FastLimits);
        channel.StartReceiving();

        socket.Deliver("""["data","hi"]""");
        socket.DeliverClose();
        await WaitUntilAsync(() => { lock (events) { return events.Count == 2; } });

        Assert.Equal(new TerminalOutput("hi"), events[0]);
        Assert.IsType<TerminalDisconnected>(events[1]);

        var second = new FakeWebSocket();
        var later = new List<TerminalEvent>();
        await using var exited = new TerminalFrameChannel(second, e => { lock (later) { later.Add(e); } }, ex => ex.Message, FastLimits);
        exited.StartReceiving();
        second.Deliver("""["close",1501]""");
        await WaitUntilAsync(() => { lock (later) { return later.Count == 1; } });
        Assert.Equal(new TerminalClosed(TerminalCodes.ExecEnded), later.Single());
    }

    [Fact]
    public async Task A_send_that_times_out_fails_the_socket_for_later_frames()
    {
        var socket = new FakeWebSocket { SendGate = new TaskCompletionSource() };
        await using var channel = new TerminalFrameChannel(socket, _ => { }, ex => ex.Message, FastLimits with { SendTimeout = TimeSpan.FromMilliseconds(100) });

        var first = await channel.SendAsync("[\"data\",\"1\"]");
        var second = await channel.SendAsync("[\"data\",\"2\"]");

        Assert.Equal(TerminalSendStatus.TimedOut, first.Status);
        Assert.Equal(TerminalSendStatus.Failed, second.Status);
    }

    // ------------------------------------------------------------ the real socket's start/close

    [Fact]
    public async Task Closing_a_real_socket_during_its_connect_is_bounded_reports_nothing_and_releases_everything()
    {
        using var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), new FakeNas());
        transport.AdoptSession("sid", null);
        var events = new List<TerminalEvent>();
        var connecting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var socket = new ContainerTerminalSocket(transport, "web", TerminalRole.Monitor, null, events.Add)
        {
            ConnectOverride = async (_, token) =>
            {
                connecting.TrySetResult();
                await Task.Delay(Timeout.Infinite, token); // a peer that never answers
                throw new InvalidOperationException("unreachable");
            },
        };

        var start = socket.StartAsync();
        Assert.Same(start, socket.StartAsync());
        await connecting.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var close = socket.CloseAsync();
        await close.WaitAsync(TimeSpan.FromSeconds(5));
        await start.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(close, socket.CloseAsync());
        Assert.Empty(events);
        Assert.True(socket.StopComplete);
        Assert.Equal(TerminalSendStatus.NotOpen, (await socket.SendAsync("data", "x")).Status);
    }

    // ------------------------------------------------------------ helpers

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "condition not reached");
    }

    /// <summary>Advances the manual clock in small steps until <paramref name="task"/> ends (its delay may be registered a bit later).</summary>
    private static async Task AdvanceUntilAsync(ManualTimeProvider time, Task task, TimeSpan total)
    {
        for (var i = 0; i < 500 && !task.IsCompleted; i++)
        {
            time.Advance(total);
            await Task.Delay(10);
        }

        Assert.True(task.IsCompleted, "the task did not finish");
    }
}
