using System.Text;
using DsmAccess.Core.Common;
using DsmAccess.Core.Containers;
using DsmAccess.Core.Networking;
using DsmAccess.Tests.TestSupport;
using Xunit.Abstractions;

namespace DsmAccess.Tests;

/// <summary>
/// Bounded terminal memory and UI work. Every test asserts an explicit size or work bound (lengths, counts of queued callbacks,
/// allocated bytes on the test thread) instead of relying on the garbage collector.
/// </summary>
public sealed class TerminalBoundsTests(ITestOutputHelper output)
{
    private static readonly TerminalOutputLimits Default = TerminalOutputLimits.Default;

    private static long MaximumDocument(TerminalOutputLimits limits, string marker) =>
        limits.MaximumCharacters + limits.MaximumLineLength + marker.Length + TerminalOutputBuffer.DocumentNewline.Length;

    // ------------------------------------------------------------ the buffer

    [Fact]
    public void Millions_of_characters_without_a_newline_stay_within_the_line_and_history_bounds()
    {
        var buffer = new TerminalOutputBuffer(maximumLines: 2) { TrimMarker = "[trimmed]" };
        var chunk = new string('x', 65_536);
        for (var i = 0; i < 80; i++) // 5,242,880 characters, no line end
        {
            buffer.Append(chunk);
        }

        Assert.True(buffer.CurrentLine.Length <= Default.MaximumLineLength);
        Assert.True(buffer.Lines.Count <= 2);
        Assert.True(buffer.DocumentLength <= MaximumDocument(Default, buffer.TrimMarker), $"document {buffer.DocumentLength}");
        Assert.True(buffer.Trimmed);
        Assert.StartsWith("[trimmed]\n", buffer.Text, StringComparison.Ordinal);
        output.WriteLine($"5,242,880 chars without newline: document {buffer.DocumentLength} chars, current line {buffer.CurrentLine.Length}");
    }

    [Fact]
    public void One_huge_chunk_is_bounded_too_and_the_character_budget_removes_old_lines()
    {
        var limits = Default with { MaximumCharacters = 10_000, MaximumLineLength = 1_000 };
        var buffer = new TerminalOutputBuffer(limits);

        buffer.Append(string.Concat(Enumerable.Repeat(new string('y', 999) + "\n", 3_000)));

        Assert.True(buffer.DocumentLength <= MaximumDocument(limits, buffer.TrimMarker));
        Assert.All(buffer.Lines, line => Assert.True(line.Length <= limits.MaximumLineLength));
        Assert.True(buffer.Lines.Count <= limits.MaximumCharacters / 1_001 + 1);
    }

    [Fact]
    public void A_long_line_wraps_without_losing_text_or_splitting_a_surrogate_pair()
    {
        var limits = Default with { MaximumLineLength = 10 };
        var buffer = new TerminalOutputBuffer(limits);

        buffer.Append(new string('a', 9) + "😀" + "tail");

        Assert.Equal(new string('a', 9), Assert.Single(buffer.Lines)); // the pair moved to the next line together
        Assert.Equal("😀tail", buffer.CurrentLine);
        Assert.Equal(new string('a', 9) + "\n😀tail", buffer.Text);
    }

    [Theory]
    [InlineData(new[] { "a😀\b" }, "a")]
    [InlineData(new[] { "a😀", "\b" }, "a")] // backspace in the next chunk
    [InlineData(new[] { "😀\b\b\b" }, "")]
    [InlineData(new[] { "é\b" }, "e")] // one scalar: the combining mark, as a shell erases it
    [InlineData(new[] { "👍🏽\b" }, "👍")] // emoji + skin tone are two scalars
    public void Backspace_erases_one_unicode_scalar_never_half_a_surrogate_pair(string[] chunks, string expected)
    {
        var buffer = new TerminalOutputBuffer();
        foreach (var chunk in chunks)
        {
            buffer.Append(chunk);
        }

        Assert.Equal(expected, buffer.CurrentLine);
        Assert.False(buffer.CurrentLine.Length > 0 && char.IsHighSurrogate(buffer.CurrentLine[^1]));
    }

    [Fact]
    public void Backspace_after_a_lone_low_surrogate_removes_only_that_unit()
    {
        // Built at run time: a lone surrogate does not survive attribute metadata (it is stored as UTF-8).
        var buffer = new TerminalOutputBuffer();
        buffer.Append("x" + (char)0xDC00 + "");
        Assert.Equal("x", buffer.CurrentLine);
    }

    [Fact]
    public void Escape_sequences_split_over_many_chunks_are_still_removed()
    {
        var buffer = new TerminalOutputBuffer();
        foreach (var part in new[] { "a\u001b", "[", "1;3", "4", "m", "b\u001b]0;ti", "tle\u001b", "\\c" })
        {
            buffer.Append(part);
        }

        Assert.Equal("abc", buffer.Text);
    }

    [Fact]
    public void An_unterminated_osc_or_csi_cannot_hide_the_rest_of_the_output()
    {
        var osc = new TerminalOutputBuffer(Default with { MaximumEscapeLength = 100 });
        osc.Append("before\u001b]0;" + new string('z', 1_000) + "visible");
        Assert.EndsWith("visible", osc.Text, StringComparison.Ordinal);

        var csi = new TerminalOutputBuffer(Default with { MaximumEscapeLength = 100 });
        csi.Append("before\u001b[" + new string('1', 1_000) + "visible");
        Assert.EndsWith("visible", csi.Text, StringComparison.Ordinal);

        var normal = new TerminalOutputBuffer(Default with { MaximumEscapeLength = 100 });
        normal.Append("\u001b]0;" + new string('t', 50) + "\a" + "shown");
        Assert.Equal("shown", normal.Text); // a sequence within the limit is still dropped whole
    }

    // ------------------------------------------------------------ incremental readers

    /// <summary>Applies changes the way ContainerTerminalForm.UpdateHistory does, on a plain string.</summary>
    private sealed class Reader
    {
        private readonly StringBuilder _document = new();
        private string _current = string.Empty;
        private bool _markerShown;

        public TerminalOutputCursor? Cursor { get; private set; }

        public string Document => _document.ToString();

        public int LargestChange { get; private set; }

        public void Apply(TerminalOutputChanges changes)
        {
            LargestChange = Math.Max(LargestChange, changes.Appended.Length + changes.Current.Length);
            if (changes.Empty)
            {
                _document.Clear();
                _current = string.Empty;
                _markerShown = false;
            }
            else if (changes.Reset)
            {
                _document.Clear().Append(changes.Appended).Append(changes.Current);
            }
            else
            {
                var markerLength = changes.Marker.Length + 2;
                if (changes.RemovedCharacters > 0)
                {
                    _document.Remove(_markerShown ? markerLength : 0, changes.RemovedCharacters);
                }

                if (changes.MarkerAdded && !_markerShown)
                {
                    _document.Insert(0, changes.Marker + "\r\n");
                }

                var tailStart = _document.Length - _current.Length;
                _document.Remove(tailStart, _current.Length).Append(changes.Appended).Append(changes.Current);
            }

            _current = changes.Current;
            _markerShown = changes.Cursor.Trimmed;
            Cursor = changes.Empty ? null : changes.Cursor;
        }
    }

    private static string Full(TerminalOutputBuffer buffer)
    {
        var all = buffer.GetChanges(null);
        return all.Empty ? string.Empty : all.Appended + all.Current;
    }

    [Fact]
    public void Incremental_changes_always_rebuild_exactly_the_full_document()
    {
        var limits = new TerminalOutputLimits { MaximumLines = 20, MaximumCharacters = 400, MaximumLineLength = 30, MaximumEscapeLength = 16 };
        var buffer = new TerminalOutputBuffer(limits) { TrimMarker = "[trim]" };
        var reader = new Reader();
        var random = new Random(20261120);
        string[] pieces = ["abc", "\n", "\r\n", "\r", "\b", "😀", "é", "\u001b[31m", "\u001b]0;t\a", "\u001b[", "m", "longer text ", "\t"];

        for (var step = 0; step < 5_000; step++)
        {
            switch (random.Next(100))
            {
                case < 80:
                    buffer.Append(string.Concat(Enumerable.Range(0, random.Next(1, 6)).Select(_ => pieces[random.Next(pieces.Length)])));
                    break;
                case < 90:
                    buffer.AppendOwnLine("You: " + new string('q', random.Next(0, 70)));
                    break;
                case < 97:
                    buffer.StartNewBlock();
                    break;
                default:
                    buffer.RemoveAll();
                    break;
            }

            if (random.Next(4) == 0)
            {
                reader.Apply(buffer.GetChanges(reader.Cursor));
                Assert.Equal(Full(buffer), reader.Document);
            }
        }

        reader.Apply(buffer.GetChanges(reader.Cursor));
        Assert.Equal(Full(buffer), reader.Document);
        Assert.True(reader.LargestChange <= MaximumDocument(limits, buffer.TrimMarker));
    }

    [Fact]
    public void A_reader_that_stops_reading_gets_one_bounded_change_later()
    {
        var buffer = new TerminalOutputBuffer() { TrimMarker = "[trimmed]" };
        var reader = new Reader();
        reader.Apply(buffer.GetChanges(reader.Cursor));
        buffer.Append("first\n");
        reader.Apply(buffer.GetChanges(reader.Cursor));

        for (var i = 0; i < 10_000; i++) // "paused": nothing is read
        {
            buffer.Append($"line {i} {new string('o', 120)}\n");
        }

        var changes = buffer.GetChanges(reader.Cursor);
        reader.Apply(changes);

        Assert.True(changes.Reset); // the lines it showed are gone: one full replacement, not 10,000 updates
        Assert.True(changes.Appended.Length + changes.Current.Length <= MaximumDocument(Default, buffer.TrimMarker));
        Assert.Equal(Full(buffer), reader.Document);
    }

    // ------------------------------------------------------------ the WebSocket message limit

    [Fact]
    public async Task A_giant_fragmented_message_is_discarded_without_being_buffered_and_reported()
    {
        var socket = new FakeWebSocket();
        var events = new List<TerminalEvent>();
        var limits = new TerminalChannelLimits { MaxMessageBytes = 64 * 1024, DrainTimeout = TimeSpan.FromMilliseconds(100), CloseTimeout = TimeSpan.FromMilliseconds(100) };
        await using var channel = new TerminalFrameChannel(socket, e => { lock (events) { events.Add(e); } }, ex => ex.Message, limits);
        channel.StartReceiving();

        var giant = Encoding.UTF8.GetBytes(TerminalProtocol.Frame("data", new string('g', 1_000_000)));
        socket.DeliverFragmented(giant, 4_096);
        socket.Deliver("""["data","after"]""");
        await WaitUntilAsync(() => { lock (events) { return events.Count == 2; } });

        Assert.Equal(new TerminalFrameDropped(giant.Length), events[0]);
        Assert.Equal(new TerminalOutput("after"), events[1]);
        Assert.True(channel.LargestBufferedMessage <= limits.MaxMessageBytes, $"buffered {channel.LargestBufferedMessage}");
        output.WriteLine($"giant message {giant.Length} bytes: at most {channel.LargestBufferedMessage} bytes held");
    }

    [Fact]
    public async Task A_message_just_within_the_limit_is_parsed()
    {
        var socket = new FakeWebSocket();
        var events = new List<TerminalEvent>();
        var text = new string('k', 60_000);
        var frame = Encoding.UTF8.GetBytes(TerminalProtocol.Frame("data", text));
        await using var channel = new TerminalFrameChannel(socket, e => { lock (events) { events.Add(e); } }, ex => ex.Message,
            new TerminalChannelLimits { MaxMessageBytes = frame.Length });
        channel.StartReceiving();

        socket.DeliverFragmented(frame, 4_096);
        await WaitUntilAsync(() => { lock (events) { return events.Count == 1; } });

        Assert.Equal(new TerminalOutput(text), events.Single());
    }

    // ------------------------------------------------------------ the session

    private sealed class Rig : IAsyncDisposable
    {
        public Rig(TerminalOutputLimits? limits = null)
        {
            Transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), new FakeNas());
            Transport.AdoptSession("sid", null);
            Session = new ContainerTerminalSession(Transport, "web",
                new TerminalTexts(l => "You: " + l, "Terminal:", "Control-C") { HistoryTrimmed = "[trimmed]", FrameDropped = b => $"[dropped {b}]" },
                new TerminalTimings { CorrelationSettle = TimeSpan.Zero },
                (role, _, emit) =>
                {
                    var socket = new ScriptedTerminalSocket(role, emit);
                    (role == TerminalRole.Monitor ? Monitors : Terminals).Add(socket);
                    return socket;
                },
                Time,
                limits);
        }

        public ManualTimeProvider Time { get; } = new();
        public DsmTransport Transport { get; }
        public ContainerTerminalSession Session { get; }
        public List<ScriptedTerminalSocket> Monitors { get; } = [];
        public List<ScriptedTerminalSocket> Terminals { get; } = [];

        public void ToPreparing(string id = "x1")
        {
            Session.OpenAsync().GetAwaiter().GetResult();
            Monitors[^1].Emit(new TerminalSessions([new TerminalSessionInfo("web", "web")]));
            Monitors[^1].Emit(new TerminalCreated(true));
            Monitors[^1].Emit(new TerminalSessions([new TerminalSessionInfo("web", "web"), new TerminalSessionInfo(id, "sh")]));
            Terminals[^1].Emit(new TerminalEntered(true));
            Terminals[^1].Emit(new TerminalAttached(TerminalCodes.AttachSucceeded));
        }

        public void ToRunning(string id = "x1")
        {
            ToPreparing(id);
            Terminals[^1].Emit(new TerminalOutput(Session.CurrentReadyMarker + "\r\n"));
            Assert.Equal(TerminalPhase.Running, Session.Snapshot.Phase);
        }

        /// <summary>
        /// Ends the session; the manual clock is advanced so the bounded cleanup can finish. A cleanup that still does not finish fails
        /// the test (it would otherwise hide a hang), like the harness of TerminalLifecycleTests.
        /// </summary>
        public async ValueTask DisposeAsync()
        {
            var disposing = Session.DisposeAsync().AsTask();
            for (var i = 0; i < 500 && !disposing.IsCompleted; i++)
            {
                Time.Advance(TimeSpan.FromSeconds(5));
                await Task.Delay(10);
            }

            Transport.Dispose();
            Assert.True(disposing.IsCompleted, "the session cleanup did not finish although the clock was advanced");
            await disposing; // surfaces an exception of the cleanup, if any
        }
    }

    [Fact]
    public async Task Endless_output_before_the_marker_keeps_only_a_tail_and_a_split_marker_is_still_found()
    {
        await using var rig = new Rig();
        rig.ToPreparing();
        var marker = rig.Session.CurrentReadyMarker!;
        var noise = new string('n', 1_000);
        for (var i = 0; i < 10_000; i++) // 10 million characters without the marker
        {
            rig.Terminals[^1].Emit(new TerminalOutput(noise));
            Assert.True(rig.Session.PreparationTailLength <= marker.Length - 1);
        }

        Assert.Equal(TerminalPhase.Opening, rig.Session.Snapshot.Phase);
        rig.Terminals[^1].Emit(new TerminalOutput("junk " + marker[..5]));
        rig.Terminals[^1].Emit(new TerminalOutput(marker[5..9]));
        rig.Terminals[^1].Emit(new TerminalOutput(marker[9..] + "\r\n"));

        var snapshot = rig.Session.Snapshot;
        Assert.Equal(TerminalPhase.Running, snapshot.Phase);
        Assert.True(snapshot.PreparationConfirmed);
        Assert.False(snapshot.HasOutput); // preparation output is never shown
    }

    [Fact]
    public async Task Ten_thousand_chunks_while_paused_queue_one_ui_callback_and_bounded_work()
    {
        await using var rig = new Rig();
        rig.ToRunning();
        var uiQueue = new List<Action>();
        var delivered = new List<TerminalSnapshot>();
        var updates = new LatestValueCoalescer<TerminalSnapshot>(run => { uiQueue.Add(run); return true; }, delivered.Add);
        rig.Session.Changed += updates.Post;
        var line = new string('p', 180) + "\r\n";

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) // the UI thread is "paused": nothing runs the queued callback
        {
            rig.Terminals[^1].Emit(new TerminalOutput(line));
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"10,000 chunks ({10_000 * line.Length:N0} chars): {allocated:N0} bytes allocated on the test thread, history {rig.Session.OutputLength:N0} chars, {uiQueue.Count} queued UI callback(s)");

        Assert.Single(uiQueue);
        Assert.Equal(1, updates.ScheduledCallbacks);
        Assert.True(rig.Session.OutputLength <= MaximumDocument(Default, "[trimmed]"));
        // Building the joined history for every chunk (the old snapshot) would allocate gigabytes here; the bound leaves room for the
        // test's own frames and the per-line strings.
        Assert.True(allocated < 64L * 1024 * 1024, $"allocated {allocated:N0} bytes");

        uiQueue[0]();
        var latest = Assert.Single(delivered);
        Assert.True(latest.HasOutput);
        var changes = rig.Session.ReadOutput(null);
        Assert.True(changes.Appended.Length + changes.Current.Length <= MaximumDocument(Default, "[trimmed]"));
    }

    [Fact]
    public async Task A_cursor_from_before_a_reopen_gets_a_reset_and_reading_during_dispose_is_safe()
    {
        await using var rig = new Rig();
        rig.ToRunning("one");
        rig.Terminals[^1].Emit(new TerminalOutput("old output\r\n"));
        var oldCursor = rig.Session.ReadOutput(null).Cursor;

        var closing = rig.Session.CloseAsync();
        for (var i = 0; i < 500 && !rig.Monitors[^1].Sent.Any(f => f.Contains("\"delete\"", StringComparison.Ordinal)); i++)
        {
            await Task.Delay(10);
        }

        rig.Monitors[^1].Emit(new TerminalSessions([new TerminalSessionInfo("web", "web")]));
        await closing.WaitAsync(TimeSpan.FromSeconds(5));
        rig.ToRunning("two");
        rig.Terminals[^1].Emit(new TerminalOutput("new output\r\n"));

        var changes = rig.Session.ReadOutput(oldCursor);
        Assert.True(changes.Reset);
        Assert.Equal("new output\r\n", changes.Appended + changes.Current);

        var disposing = rig.Session.DisposeAsync().AsTask();
        var during = rig.Session.ReadOutput(changes.Cursor); // the box may still be updating while the window closes
        Assert.False(during.Reset);
        Assert.Empty(during.Appended);
        for (var i = 0; i < 500 && !disposing.IsCompleted; i++)
        {
            rig.Time.Advance(TimeSpan.FromSeconds(5));
            await Task.Delay(10);
        }

        Assert.True(disposing.IsCompleted);
    }

    [Fact]
    public async Task A_dropped_oversized_frame_is_marked_in_the_history_while_running()
    {
        await using var rig = new Rig();
        rig.ToRunning();

        rig.Terminals[^1].Emit(new TerminalFrameDropped(5_000_000));

        Assert.Contains("[dropped 5000000]", rig.Session.OutputText, StringComparison.Ordinal);
        Assert.Equal(TerminalPhase.Running, rig.Session.Snapshot.Phase);
    }

    // ------------------------------------------------------------ the UI coalescer

    [Fact]
    public void The_coalescer_delivers_only_the_latest_value_and_never_queues_more_than_one_callback()
    {
        var time = new ManualTimeProvider();
        var queue = new List<Action>();
        var delivered = new List<string>();
        var coalescer = new LatestValueCoalescer<string>(run => { queue.Add(run); return true; }, delivered.Add, time, TimeSpan.FromMilliseconds(100));

        for (var i = 0; i < 10_000; i++)
        {
            coalescer.Post("v" + i);
        }

        Assert.Single(queue);
        Run(queue);
        Assert.Equal(["v9999"], delivered);

        coalescer.Post("soon");
        Run(queue); // within 100 ms of the last delivery: deferred to one timer
        Assert.Equal(["v9999"], delivered);
        coalescer.Post("sooner");
        Assert.Empty(queue);
        Assert.Equal(1, time.PendingTimers);

        time.Advance(TimeSpan.FromMilliseconds(100));
        Run(queue);
        Assert.Equal(["v9999", "sooner"], delivered);
        Assert.True(coalescer.ScheduledCallbacks <= 3);
    }

    [Fact]
    public void After_stop_nothing_is_delivered_even_from_a_callback_already_queued()
    {
        var queue = new List<Action>();
        var delivered = new List<string>();
        var coalescer = new LatestValueCoalescer<string>(run => { queue.Add(run); return true; }, delivered.Add);
        coalescer.Post("before");

        coalescer.Stop();
        Run(queue);
        coalescer.Post("after");

        Assert.Empty(delivered);
        Assert.Empty(queue);
    }

    [Fact]
    public void A_callback_that_could_not_be_queued_frees_the_slot_for_the_next_post()
    {
        var accept = false;
        var queue = new List<Action>();
        var coalescer = new LatestValueCoalescer<string>(run => { if (accept) { queue.Add(run); } return accept; }, _ => { });

        coalescer.Post("window not ready");
        accept = true;
        coalescer.Post("ready");

        Assert.Single(queue);
    }

    private static void Run(List<Action> queue)
    {
        var pending = queue.ToList();
        queue.Clear();
        foreach (var run in pending)
        {
            run();
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var i = 0; i < 500 && !condition(); i++)
        {
            await Task.Delay(10);
        }

        Assert.True(condition(), "condition not reached");
    }
}
