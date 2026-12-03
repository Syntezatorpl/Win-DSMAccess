using System.Diagnostics;
using System.Net;
using DsmAccess.Core.FileStation;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Operations;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// File Station transfers have a response limit and an idle limit restarted by every byte, no short total limit. The fake NAS
/// controls when bytes move; limits are a few hundred milliseconds so the tests stay fast. Nothing is installed or sent anywhere.
/// </summary>
public sealed class TransferTimeoutTests : IDisposable
{
    private static readonly DsmEndpoint Endpoint = new(true, "nas.local", 5001);
    private const string DownloadApi = "SYNO.FileStation.Download";
    private const string UploadApi = "SYNO.FileStation.Upload";

    private readonly string _folder = TestPaths.NewTempDirectory();
    private readonly FakeNas _nas = new();
    private readonly DsmTransport _transport;
    private readonly FileStationService _service;

    public TransferTimeoutTests()
    {
        _nas.Apis[DownloadApi] = new FakeApi("entry.cgi", 1, 2);
        _nas.Apis[UploadApi] = new FakeApi("entry.cgi", 1, 3);
        _transport = new DsmTransport(Endpoint, _nas) { RetryDelay = TimeSpan.Zero };
        _transport.AdoptSession("SID", "TOK");
        _service = new FileStationService(_transport)
        {
            TransferTimeouts = new TransferTimeouts { Response = TimeSpan.FromSeconds(5), Idle = TimeSpan.FromMilliseconds(300) },
        };
    }

    public void Dispose()
    {
        _transport.Dispose();
        Directory.Delete(_folder, recursive: true);
    }

    private string Existing(string name, string content)
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private void Serve(Stream body, long? length = null) =>
        _nas.OnAsync(DownloadApi, "download", (_, _) =>
        {
            var content = new StreamContent(body);
            content.Headers.ContentLength = length;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content });
        });

    private static async Task<OperationSnapshot> RunAsync(OperationRequest request, Action<TrackedOperation>? whileRunning = null)
    {
        using var registry = new OperationRegistry();
        var operation = registry.TryStart(request).Operation!;
        whileRunning?.Invoke(operation);
        return await operation.WhenSettledAsync().WaitAsync(TimeSpan.FromSeconds(20));
    }

    [Fact]
    public async Task A_download_that_stops_sending_fails_after_the_idle_limit_and_keeps_the_existing_file()
    {
        var destination = Existing("report.pdf", "previous version");
        Serve(new StallingStream("%PDF-1.7 partial"u8.ToArray()), length: 1000);
        var clock = Stopwatch.StartNew();

        var final = await RunAsync(_service.DownloadOperation(["/docs/report.pdf"], destination));

        Assert.Equal(OperationState.Failed, final.State);
        var error = Assert.IsType<DsmException>(final.Error);
        Assert.True(error.IsTimeout);
        Assert.Equal(nameof(TransferStall.Idle), error.Detail);
        Assert.InRange(clock.Elapsed, TimeSpan.FromMilliseconds(250), TimeSpan.FromSeconds(5));
        Assert.Equal("previous version", File.ReadAllText(destination));
        Assert.Equal(["report.pdf"], Directory.GetFiles(_folder).Select(Path.GetFileName)); // no temporary file left
    }

    [Fact]
    public async Task A_slow_download_that_keeps_sending_bytes_is_not_timed_out()
    {
        var destination = Path.Combine(_folder, "slow.bin");
        var data = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
        Serve(new TricklingStream(data, TimeSpan.FromMilliseconds(100)), length: data.Length); // 1.6 s in total, idle limit 300 ms

        var final = await RunAsync(_service.DownloadOperation(["/docs/slow.bin"], destination));

        Assert.Equal(OperationState.Succeeded, final.State);
        Assert.Equal(data, File.ReadAllBytes(destination));
    }

    [Fact]
    public async Task A_download_without_an_answer_fails_after_the_response_limit()
    {
        _service.TransferTimeouts = new TransferTimeouts { Response = TimeSpan.FromMilliseconds(300), Idle = TimeSpan.FromSeconds(5) };
        _nas.OnAsync(DownloadApi, "download", async (_, token) =>
        {
            await Task.Delay(Timeout.Infinite, token);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });

        var error = await Assert.ThrowsAsync<DsmException>(() => _service.DownloadAsync(["/docs/a.txt"], Path.Combine(_folder, "a.txt")).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.True(error.IsTimeout);
        Assert.Equal(nameof(TransferStall.Response), error.Detail);
        Assert.False(File.Exists(Path.Combine(_folder, "a.txt")));
    }

    [Fact]
    public async Task Cancelling_a_download_reaches_the_transport_and_keeps_the_existing_file()
    {
        _service.TransferTimeouts = new TransferTimeouts { Response = TimeSpan.FromMinutes(5), Idle = TimeSpan.FromMinutes(5) };
        var destination = Existing("notes.txt", "kept");
        var body = new StallingStream("new"u8.ToArray());
        Serve(body);
        TrackedOperation? running = null;

        var cancelled = RunAsync(_service.DownloadOperation(["/docs/notes.txt"], destination), operation => running = operation);
        while (running!.Snapshot.Progress is null)
        {
            await Task.Delay(5);
        }

        Assert.True(running.RequestCancel());
        var final = await cancelled;

        Assert.Equal((OperationState.CancelledConfirmed, OperationReason.CancelledByUser), (final.State, final.Reason));
        Assert.True(body.SawCancellation); // the pending read itself was cancelled
        Assert.Equal("kept", File.ReadAllText(destination));
    }

    [Fact]
    public async Task An_upload_the_NAS_stops_reading_fails_after_the_idle_limit_and_is_not_repeated()
    {
        var file = Path.Combine(_folder, "big.bin");
        File.WriteAllBytes(file, new byte[2 * 1024 * 1024]);
        var attempts = 0;
        _nas.Intercept = async (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("method=upload", StringComparison.Ordinal))
            {
                return null;
            }

            Interlocked.Increment(ref attempts);
            await request.Content!.CopyToAsync(new StallingSink(64 * 1024), token); // reads 64 KiB, then nothing more
            return FakeNas.Json("""{"success":true,"data":{}}""");
        };

        var final = await RunAsync(_service.UploadOperation([file], "/dest", FileConflictPolicy.Skip));

        Assert.Equal(OperationState.Failed, final.State);
        var item = Assert.Single(final.Items);
        Assert.Equal(OperationItemOutcome.Interrupted, item.Outcome); // the NAS never received the whole file
        var error = Assert.IsType<DsmException>(item.Error);
        Assert.Equal((true, nameof(TransferStall.Idle), false), (error.IsTimeout, error.Detail, error.OutcomeUnknown));
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task An_upload_without_an_answer_after_its_whole_body_has_an_unknown_outcome()
    {
        _service.TransferTimeouts = new TransferTimeouts { Response = TimeSpan.FromMilliseconds(300), Idle = TimeSpan.FromSeconds(5) };
        var file = Path.Combine(_folder, "a.txt");
        File.WriteAllText(file, "payload");
        var attempts = 0;
        _nas.Intercept = async (request, token) =>
        {
            if (!request.RequestUri!.Query.Contains("method=upload", StringComparison.Ordinal))
            {
                return null;
            }

            Interlocked.Increment(ref attempts);
            await request.Content!.CopyToAsync(Stream.Null, token);
            await Task.Delay(Timeout.Infinite, token); // stored, perhaps; never answered
            return null;
        };

        var final = await RunAsync(_service.UploadOperation([file], "/dest", FileConflictPolicy.Skip));

        Assert.Equal((OperationState.OutcomeUnknown, OperationReason.RequestUnconfirmed), (final.State, final.Reason));
        var item = Assert.Single(final.Items);
        Assert.Equal(OperationItemOutcome.Unknown, item.Outcome);
        var error = Assert.IsType<DsmException>(item.Error);
        Assert.Equal((true, nameof(TransferStall.Response), true), (error.IsTimeout, error.Detail, error.OutcomeUnknown));
        Assert.Equal(1, attempts);
    }

    // ---------------------------------------------------------------- the time spent in a certificate prompt

    private static readonly TransferTimeouts Short = new() { Response = TimeSpan.FromMilliseconds(300), Idle = TimeSpan.FromMilliseconds(300) };

    /// <summary>
    /// A transport whose first request to <paramref name="api"/> fails its handshake with a certificate the user may approve; the prompt takes
    /// <paramref name="reading"/> (longer than every limit) and trusts it. Records whether the prompt's token was cancelled while it was shown.
    /// </summary>
    private (DsmTransport Transport, Func<bool> PromptSawCancellation) WithSlowPrompt(string api, TimeSpan reading)
    {
        var cancelledWhileShown = false;
        var policy = new DsmAccess.Core.Security.ServerTrustPolicy(Endpoint, prompt: async (_, token) =>
        {
            await Task.Delay(reading, CancellationToken.None);
            cancelledWhileShown = token.IsCancellationRequested;
            return true;
        });
        var refused = 0;
        _nas.Intercept = (request, _) =>
        {
            if (request.RequestUri!.Query.Contains("api=" + api, StringComparison.Ordinal) && Interlocked.Exchange(ref refused, 1) == 0)
            {
                throw new HttpRequestException("The SSL connection could not be established, see inner exception.",
                    new DsmAccess.Core.Security.CertificateRejectedException(new DsmAccess.Core.Security.CertificateRejection(
                        "nas.local", 5001, DsmAccess.Core.Security.CertificateProblems.UntrustedIssuer,
                        new DsmAccess.Core.Security.CertificateDetails("AA:BB", "CN=nas", "CN=nas", DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30)),
                        CanBeApproved: true)));
            }

            return Task.FromResult<HttpResponseMessage?>(null);
        };
        var transport = new DsmTransport(Endpoint, _nas, policy) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return (transport, () => cancelledWhileShown);
    }

    [Fact]
    public async Task A_certificate_prompt_longer_than_the_limits_does_not_end_the_download_it_interrupted()
    {
        // The user reads the dialog longer than the response and idle limits, then trusts the certificate.
        Serve(new MemoryStream("file content"u8.ToArray()), length: 12);
        var (transport, promptSawCancellation) = WithSlowPrompt(DownloadApi, TimeSpan.FromMilliseconds(800));
        using (transport)
        {
            var written = await transport.DownloadToFileAsync(new DsmApi(DownloadApi, 2), "download", null, Path.Combine(_folder, "out.bin"), timeouts: Short)
                .WaitAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(12, written);
            Assert.False(promptSawCancellation(), "the transfer limits ran while the dialog was shown");
        }
    }

    [Fact]
    public async Task A_certificate_prompt_longer_than_the_limits_does_not_end_the_upload_it_interrupted()
    {
        var file = Path.Combine(_folder, "a.txt");
        File.WriteAllText(file, "payload");
        _nas.OnFunc(UploadApi, "upload", _ => FakeNas.Json("""{"success":true}"""));
        var (transport, promptSawCancellation) = WithSlowPrompt(UploadApi, TimeSpan.FromMilliseconds(800));
        using (transport)
        {
            await transport.UploadFileAsync(new DsmApi(UploadApi, 3), new Dictionary<string, string> { ["path"] = "/dest" }, file, "a.txt",
                transferTimeouts: Short).WaitAsync(TimeSpan.FromSeconds(10));

            Assert.False(promptSawCancellation(), "the transfer limits ran while the dialog was shown");
            Assert.Single(_nas.For(UploadApi, "upload"));
        }
    }

    [Fact]
    public async Task The_limit_that_expired_is_reported_even_when_the_phase_changed_afterwards()
    {
        using var watchdog = new TransferWatchdog(new TransferTimeouts { Response = TimeSpan.FromMilliseconds(50), Idle = TimeSpan.FromSeconds(30) },
            TransferStall.Response, CancellationToken.None);
        await Task.Delay(Timeout.Infinite, watchdog.Token).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

        watchdog.Enter(TransferStall.Idle); // the headers arrived just too late

        Assert.Equal(TransferStall.Response, watchdog.Expired);
        Assert.Equal(nameof(TransferStall.Response), watchdog.StallError(watchdog.Expired!.Value, new OperationCanceledException(), "download").Detail);
    }

    [Fact]
    public async Task The_overall_limit_is_reported_when_it_expires_first()
    {
        using var watchdog = new TransferWatchdog(
            new TransferTimeouts { Response = TimeSpan.FromSeconds(30), Idle = TimeSpan.FromSeconds(30), Overall = TimeSpan.FromMilliseconds(50) },
            TransferStall.Response, CancellationToken.None);
        await Task.Delay(Timeout.Infinite, watchdog.Token).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TransferStall.Overall, watchdog.Expired);
    }

    [Fact]
    public async Task After_the_prompt_the_limits_apply_again_to_the_retried_transfer()
    {
        // The user trusts the certificate after longer than the limits; the retried download then stalls: the idle limit still ends it.
        Serve(new StallingStream("%PDF-1.7 partial"u8.ToArray()), length: 1000);
        var destination = Existing("report.pdf", "previous version");
        var (transport, _) = WithSlowPrompt(DownloadApi, TimeSpan.FromMilliseconds(600));
        using (transport)
        {
            var error = await Assert.ThrowsAsync<DsmException>(() =>
                transport.DownloadToFileAsync(new DsmApi(DownloadApi, 2), "download", null, destination, timeouts: Short).WaitAsync(TimeSpan.FromSeconds(10)));

            Assert.True(error.IsTimeout);
            Assert.Equal(nameof(TransferStall.Idle), error.Detail);
            Assert.Equal("previous version", File.ReadAllText(destination));
        }
    }

    [Fact]
    public async Task A_paused_watchdog_runs_no_limit_and_the_phase_starts_again_in_full_when_it_resumes()
    {
        using var watchdog = new TransferWatchdog(new TransferTimeouts { Response = TimeSpan.FromMilliseconds(100), Idle = TimeSpan.FromSeconds(30) },
            TransferStall.Response, CancellationToken.None);

        var pause = watchdog.Pause();
        await Task.Delay(400);
        Assert.False(watchdog.Token.IsCancellationRequested, "a limit ran while paused");
        Assert.Null(watchdog.Expired);

        var resumed = Stopwatch.StartNew();
        pause.Dispose();
        pause.Dispose(); // a second Dispose resumes nothing more
        await Task.Delay(Timeout.Infinite, watchdog.Token).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TransferStall.Response, watchdog.Expired);
        Assert.InRange(resumed.Elapsed, TimeSpan.FromMilliseconds(80), TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task The_overall_limit_goes_on_after_a_pause_with_what_was_left()
    {
        // The bounds do not depend on how late this test's own delays run: the watchdog never ends a limit before its
        // deadline, so what was left is at least the limit minus the time measured (from before the watchdog existed) until the pause, and a
        // limit that started again in full could not end sooner than the whole limit after the resumption.
        var overall = TimeSpan.FromMilliseconds(2000);
        var sinceStart = Stopwatch.StartNew();
        using var watchdog = new TransferWatchdog(
            new TransferTimeouts { Response = TimeSpan.FromSeconds(30), Idle = TimeSpan.FromSeconds(30), Overall = overall },
            TransferStall.Response, CancellationToken.None);
        await Task.Delay(1000);

        TimeSpan untilPause;
        Stopwatch resumed;
        using (watchdog.Pause())
        {
            untilPause = sinceStart.Elapsed;
            await Task.Delay(1500); // longer than what was left of the overall limit
            Assert.False(watchdog.Token.IsCancellationRequested, "the overall limit ran while paused");
            resumed = Stopwatch.StartNew(); // started before the resumption: never shorter than the time the limit runs after it
        }

        await Task.Delay(Timeout.Infinite, watchdog.Token).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(TransferStall.Overall, watchdog.Expired);
        Assert.True(resumed.Elapsed >= overall - untilPause, $"ended {resumed.Elapsed} after the pause, sooner than the {overall - untilPause} left");
        Assert.True(resumed.Elapsed < overall, $"ended {resumed.Elapsed} after the pause: the limit started again in full");
    }

    [Fact]
    public async Task Nested_pauses_end_with_the_last_one_and_an_expired_limit_stays_expired()
    {
        using var watchdog = new TransferWatchdog(new TransferTimeouts { Response = TimeSpan.FromMilliseconds(100), Idle = TimeSpan.FromSeconds(30) },
            TransferStall.Response, CancellationToken.None);
        var outer = watchdog.Pause();
        using (watchdog.Pause())
        {
        }

        await Task.Delay(300);
        Assert.False(watchdog.Token.IsCancellationRequested, "the inner pause resumed the limits");
        outer.Dispose();
        await Task.Delay(Timeout.Infinite, watchdog.Token).ContinueWith(_ => { }, TaskScheduler.Default).WaitAsync(TimeSpan.FromSeconds(10));

        using (watchdog.Pause())
        {
            Assert.Equal(TransferStall.Response, watchdog.Expired);
        }

        Assert.Equal(TransferStall.Response, watchdog.Expired);
    }

    [Fact]
    public void The_caller_cancelling_is_not_a_limit()
    {
        using var caller = new CancellationTokenSource();
        using var watchdog = new TransferWatchdog(Short, TransferStall.Response, caller.Token);

        caller.Cancel();

        Assert.True(watchdog.Token.IsCancellationRequested);
        Assert.Null(watchdog.Expired);
    }

    /// <summary>A body that yields one byte per <paramref name="interval"/>.</summary>
    private sealed class TricklingStream(byte[] data, TimeSpan interval) : Stream
    {
        private int _position;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_position >= data.Length)
            {
                return 0;
            }

            await Task.Delay(interval, cancellationToken);
            buffer.Span[0] = data[_position++];
            return 1;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A destination that accepts <paramref name="capacity"/> bytes and then blocks every write until cancelled.</summary>
    private sealed class StallingSink(int capacity) : Stream
    {
        private long _written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => _written;
        public override long Position { get => _written; set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_written + buffer.Length > capacity)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            _written += buffer.Length;
        }

        public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush()
        {
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
