using System.Text;
using DsmAccess.Core.Networking;
using DsmAccess.Core.Transfer;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

public sealed class AtomicDownloadTests : IDisposable
{
    private readonly string _directory = TestPaths.NewTempDirectory();

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private string Destination => Path.Combine(_directory, "report.bin");

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private string[] LeftoverFiles() => Directory.GetFiles(_directory).Where(f => f != Destination).ToArray();

    /// <summary>A stream that delivers some data, then fails or waits for cancellation.</summary>
    private sealed class FailingStream(byte[] firstChunk, Func<CancellationToken, Task<int>> onSecondRead) : Stream
    {
        private bool _delivered;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_delivered)
            {
                return await onSecondRead(cancellationToken);
            }

            _delivered = true;
            firstChunk.CopyTo(buffer);
            return firstChunk.Length;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Creates_a_new_destination_and_leaves_no_temporary_files()
    {
        var written = await AtomicFileDownloader.DownloadAsync(Bytes("hello"), Destination);

        Assert.Equal(5, written);
        Assert.Equal("hello", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task Replaces_an_existing_file_only_after_a_complete_transfer()
    {
        await File.WriteAllTextAsync(Destination, "old");

        await AtomicFileDownloader.DownloadAsync(Bytes("new content"), Destination, expectedLength: 11);

        Assert.Equal("new content", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task Creates_missing_parent_directories()
    {
        var nested = Path.Combine(_directory, "a", "b", "file.bin");

        await AtomicFileDownloader.DownloadAsync(Bytes("x"), nested);

        Assert.Equal("x", await File.ReadAllTextAsync(nested));
    }

    [Fact]
    public async Task A_stream_error_keeps_the_previous_file_and_removes_the_temporary_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        await using var source = new FailingStream("partial"u8.ToArray(), _ => throw new IOException("connection reset"));

        await Assert.ThrowsAsync<IOException>(() => AtomicFileDownloader.DownloadAsync(source, Destination));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_stream_error_does_not_create_the_destination_when_there_was_none()
    {
        await using var source = new FailingStream("partial"u8.ToArray(), _ => throw new IOException("connection reset"));

        await Assert.ThrowsAsync<IOException>(() => AtomicFileDownloader.DownloadAsync(source, Destination));

        Assert.False(File.Exists(Destination));
        Assert.Empty(Directory.GetFiles(_directory));
    }

    [Fact]
    public async Task Cancellation_during_the_transfer_keeps_the_previous_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        using var cts = new CancellationTokenSource();
        await using var source = new FailingStream("partial"u8.ToArray(), async token =>
        {
            await cts.CancelAsync();
            token.ThrowIfCancellationRequested();
            return 0;
        });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AtomicFileDownloader.DownloadAsync(source, Destination, cancellationToken: cts.Token));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task Cancellation_triggered_from_a_progress_callback_prevents_the_replacement()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        using var cts = new CancellationTokenSource();
        var progress = new SynchronousProgress<TransferProgress>(_ => cts.Cancel());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AtomicFileDownloader.DownloadAsync(Bytes("replacement"), Destination, progress: progress, cancellationToken: cts.Token));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_pre_cancelled_token_does_nothing()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => AtomicFileDownloader.DownloadAsync(Bytes("x"), Destination, cancellationToken: cts.Token));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Theory]
    [InlineData(100)]
    [InlineData(3)]
    public async Task A_size_mismatch_is_rejected_and_the_previous_file_is_kept(long expected)
    {
        await File.WriteAllTextAsync(Destination, "precious");

        await Assert.ThrowsAsync<TransferIntegrityException>(
            () => AtomicFileDownloader.DownloadAsync(Bytes("short"), Destination, expectedLength: expected));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_failing_verification_keeps_the_previous_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        string? verifiedPath = null;

        await Assert.ThrowsAsync<TransferIntegrityException>(() => AtomicFileDownloader.DownloadAsync(
            Bytes("corrupt"),
            Destination,
            verify: (path, _) =>
            {
                verifiedPath = path;
                Assert.Equal("corrupt", File.ReadAllText(path));
                throw new TransferIntegrityException("hash mismatch");
            }));

        Assert.NotEqual(Destination, verifiedPath);
        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_passing_verification_allows_the_replacement()
    {
        await AtomicFileDownloader.DownloadAsync(Bytes("good"), Destination, verify: (_, _) => Task.CompletedTask);

        Assert.Equal("good", await File.ReadAllTextAsync(Destination));
    }

    [Fact]
    public async Task Failing_to_open_the_source_never_touches_the_destination()
    {
        await File.WriteAllTextAsync(Destination, "precious");

        await Assert.ThrowsAsync<HttpRequestException>(() =>
            AtomicFileDownloader.DownloadAsync(_ => throw new HttpRequestException("503"), Destination));

        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task The_temporary_file_lives_next_to_the_destination_while_downloading()
    {
        string? observedTemp = null;
        await using var source = new FailingStream("abc"u8.ToArray(), _ =>
        {
            observedTemp = LeftoverFiles().SingleOrDefault();
            return Task.FromResult(0);
        });

        await AtomicFileDownloader.DownloadAsync(source, Destination);

        Assert.NotNull(observedTemp);
        Assert.StartsWith(Destination + ".part-", observedTemp);
    }

    [Fact]
    public async Task Progress_is_reported_and_ends_complete()
    {
        var reports = new List<TransferProgress>();
        var payload = new byte[200_000];

        await AtomicFileDownloader.DownloadAsync(
            new MemoryStream(payload), Destination, expectedLength: payload.Length, progress: new SynchronousProgress<TransferProgress>(reports.Add));

        Assert.True(reports.Count >= 2);
        Assert.Equal(new TransferProgress(payload.Length, payload.Length), reports[^1]);
        Assert.Equal(1.0, reports[^1].Fraction);
        Assert.Equal(reports.OrderBy(r => r.CompletedBytes), reports);
    }

    [Fact]
    public void Transfer_progress_fraction_is_clamped_and_unknown_without_a_total()
    {
        Assert.Null(new TransferProgress(10, null).Fraction);
        Assert.Null(new TransferProgress(10, 0).Fraction);
        Assert.Equal(0.5, new TransferProgress(5, 10).Fraction);
        Assert.Equal(1.0, new TransferProgress(15, 10).Fraction);
    }

    // ------------------------------------------------------------ through the transport

    private DsmTransport DownloadTransport(FakeNas nas)
    {
        var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return transport;
    }

    private static FakeNas FileNas(Func<RecordedRequest, HttpResponseMessage> responder)
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.FileStation.Download"] = new FakeApi("entry.cgi", 1, 2);
        return nas.OnFunc("SYNO.FileStation.Download", "download", responder);
    }

    private static readonly DsmApi DownloadApi = new("SYNO.FileStation.Download", 2);

    [Fact]
    public async Task Download_writes_the_file_and_sends_session_parameters()
    {
        var nas = FileNas(_ => new HttpResponseMessage { Content = new ByteArrayContent("file body"u8.ToArray()) });
        using var transport = DownloadTransport(nas);
        var parameters = new Dictionary<string, DsmParameter> { ["path"] = DsmParameter.FromJson(new[] { "/docs/a.txt" }), ["mode"] = "download" };

        var written = await transport.DownloadToFileAsync(DownloadApi, "download", parameters, Destination);

        Assert.Equal(9, written);
        Assert.Equal("file body", await File.ReadAllTextAsync(Destination));
        var call = nas.For("SYNO.FileStation.Download", "download").Single();
        Assert.Equal("SID", call.Params["_sid"]);
        Assert.Equal("TOK", call.Params["SynoToken"]);
        Assert.Equal("""["/docs/a.txt"]""", call.Params["path"]);
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_json_error_answer_never_touches_the_existing_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        var nas = FileNas(_ => FakeNas.Json("""{"success":false,"error":{"code":408}}"""));
        using var transport = DownloadTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination));

        Assert.Equal(DsmErrorKind.ApiError, ex.Kind);
        Assert.Equal(408, ex.Code);
        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_json_success_answer_is_not_a_file()
    {
        var nas = FileNas(_ => FakeNas.Json("""{"success":true,"data":{}}"""));
        using var transport = DownloadTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination));

        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
        Assert.False(File.Exists(Destination));
    }

    [Fact]
    public async Task An_http_error_never_touches_the_existing_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        var nas = FileNas(_ => new HttpResponseMessage(System.Net.HttpStatusCode.BadGateway));
        using var transport = DownloadTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination));

        Assert.Equal(DsmErrorKind.InvalidResponse, ex.Kind);
        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
    }

    [Fact]
    public async Task A_network_failure_never_touches_the_existing_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        var nas = FileNas(_ => throw new HttpRequestException("reset"));
        using var transport = DownloadTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination));

        Assert.Equal(DsmErrorKind.Network, ex.Kind);
        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task Cancelling_a_download_reports_cancelled_and_keeps_the_existing_file()
    {
        await File.WriteAllTextAsync(Destination, "precious");
        using var cts = new CancellationTokenSource();
        var nas = FileNas(_ =>
        {
            cts.Cancel();
            return new HttpResponseMessage { Content = new ByteArrayContent("replacement"u8.ToArray()) };
        });
        using var transport = DownloadTransport(nas);

        var ex = await Assert.ThrowsAsync<DsmException>(
            () => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination, cancellationToken: cts.Token));

        Assert.Equal(DsmErrorKind.Cancelled, ex.Kind);
        Assert.Equal("precious", await File.ReadAllTextAsync(Destination));
        Assert.Empty(LeftoverFiles());
    }

    [Fact]
    public async Task A_download_without_a_session_fails_before_any_request()
    {
        var nas = FileNas(_ => new HttpResponseMessage { Content = new ByteArrayContent([1]) });
        using var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas);

        var ex = await Assert.ThrowsAsync<DsmException>(() => transport.DownloadToFileAsync(DownloadApi, "download", null, Destination));

        Assert.Equal(DsmErrorKind.SessionExpired, ex.Kind);
        Assert.Empty(nas.For("SYNO.FileStation.Download", "download"));
    }

    private sealed class SynchronousProgress<T>(Action<T> handler) : IProgress<T>
    {
        public void Report(T value) => handler(value);
    }
}
