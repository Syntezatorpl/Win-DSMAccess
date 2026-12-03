using System.Text;
using DsmAccess.Core.Transfer;
using DsmAccess.Tests.TestSupport;

namespace DsmAccess.Tests;

/// <summary>
/// What happens on the local disk. Unusual names, a destination that is busy, disk and permission
/// errors, the recognisable temporary file and the removal of abandoned ones. The invariants of the atomic writer itself
/// (<see cref="AtomicDownloadTests"/>) are not repeated here.
/// </summary>
public sealed class DestinationHandlingTests : IDisposable
{
    private readonly DownloadHarness _h = new();

    public void Dispose() => _h.Dispose();

    private static MemoryStream Bytes(string text) => new(Encoding.UTF8.GetBytes(text));

    private string Names() => string.Join("|", Directory.GetFileSystemEntries(_h.Directory).Select(Path.GetFileName).OrderBy(n => n, StringComparer.Ordinal));

    // ---------------------------------------------------------------- Unicode and reserved names as explicit targets

    [Theory]
    [InlineData("zażółć gęślą jaźń.txt")]
    [InlineData("日本語のファイル.bin")]
    [InlineData("emoji 😀 file.txt")]
    [InlineData("Réport.txt")] // decomposed: a typed name is never normalised
    [InlineData("Mixed CASE.TxT")]
    [InlineData(".hidden")]
    [InlineData("COM10.txt")]
    public async Task A_file_is_saved_under_exactly_the_name_the_user_typed(string name)
    {
        var target = Path.Combine(_h.Directory, name);

        await AtomicFileDownloader.DownloadAsync(Bytes("content"), target);

        Assert.Equal(name, Names()); // ordinal comparison: not normalised, not re-cased
        Assert.Equal("content", await File.ReadAllTextAsync(target));
    }

    [Theory]
    [InlineData("CON")]
    [InlineData("nul.txt")]
    [InlineData("COM1.log")]
    [InlineData("report.txt.")]
    [InlineData("report.txt ")]
    [InlineData("a:b.txt")]
    [InlineData("what?.txt")]
    public async Task A_name_windows_would_change_is_refused_before_anything_is_read_or_created(string name)
    {
        await using var source = new CountingStream(Bytes("content"));

        var ex = await Assert.ThrowsAsync<InvalidDestinationException>(
            () => AtomicFileDownloader.DownloadAsync(source, Path.Combine(_h.Directory, name)));

        Assert.False(string.IsNullOrEmpty(ex.Message));
        Assert.Equal(0, source.BytesRead);
        Assert.Equal(string.Empty, Names());
    }

    [Fact]
    public async Task A_refused_name_through_the_transport_sends_no_request()
    {
        using var transport = _h.Answering("application/octet-stream", "data");

        await Assert.ThrowsAsync<InvalidDestinationException>(() => transport.DownloadToFileAsync(
            DownloadHarness.DownloadApi, "download", null, Path.Combine(_h.Directory, "NUL.txt")));

        Assert.Equal(0, _h.DownloadRequests);
        Assert.Equal(string.Empty, Names());
    }

    [Fact]
    public async Task A_name_at_the_ntfs_component_limit_is_saved_and_leaves_no_temporary_file()
    {
        var name = new string('a', 251) + ".bin"; // 255 characters: the temporary name must not need more than that
        var target = Path.Combine(_h.Directory, name);

        await AtomicFileDownloader.DownloadAsync(Bytes("long"), target);

        Assert.Equal(name, Names());
        Assert.Equal("long", await File.ReadAllTextAsync(target));
    }

    // ---------------------------------------------------------------- disk and permission errors

    private sealed class FailingTarget(Stream inner, int failAfterBytes, Exception error, bool failOnFlush = false) : Stream
    {
        private int _written;

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_written + buffer.Length > failAfterBytes)
            {
                throw error;
            }

            _written += buffer.Length;
            await inner.WriteAsync(buffer, cancellationToken);
        }

        public override Task FlushAsync(CancellationToken cancellationToken) => failOnFlush ? throw error : inner.FlushAsync(cancellationToken);

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                inner.Dispose();
            }

            base.Dispose(disposing);
        }

        public override ValueTask DisposeAsync() => inner.DisposeAsync();
    }

    private static IOException DiskFull() => new("There is not enough space on the disk.", unchecked((int)0x80070070));

    private static FileStream CreateTemp(string path) => new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 4096, FileOptions.Asynchronous);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_full_disk_while_writing_or_flushing_keeps_the_target_and_removes_the_temporary_file(bool failOnFlush)
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        var payload = new byte[5000];
        await using var source = new MemoryStream(payload);

        var ex = await Assert.ThrowsAsync<IOException>(() => AtomicFileDownloader.DownloadCoreAsync(
            source, _h.Destination, payload.Length, null, null, CancellationToken.None, null,
            path => new FailingTarget(CreateTemp(path), failOnFlush ? int.MaxValue : 1000, DiskFull(), failOnFlush)));

        Assert.Equal(LocalSaveProblem.DiskFull, LocalSaveErrors.Classify(ex));
        Assert.Equal("precious", await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
    }

    [Fact]
    public async Task An_io_error_in_the_middle_of_a_transport_download_keeps_the_target_too()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        using var transport = _h.Transport(_ => new HttpResponseMessage { Content = new FailingReadContent(DiskFull()) });

        var ex = await Assert.ThrowsAsync<IOException>(() => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));

        Assert.Equal(LocalSaveProblem.DiskFull, LocalSaveErrors.Classify(ex));
        Assert.Equal("precious", await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
    }

    private sealed class FailingReadContent(Exception error) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => Task.CompletedTask;
        protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new FailAfterFirstChunk(error));

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }

        private sealed class FailAfterFirstChunk(Exception error) : Stream
        {
            private bool _first = true;

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

            public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                if (_first)
                {
                    _first = false;
                    "some data first"u8.CopyTo(buffer.Span);
                    return ValueTask.FromResult(15);
                }

                throw error;
            }

            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override void Flush()
            {
            }

            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        }
    }

    [Fact]
    public async Task A_read_only_target_is_reported_as_access_denied_and_stays_as_it_was()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        File.SetAttributes(_h.Destination, FileAttributes.ReadOnly);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AtomicFileDownloader.DownloadAsync(Bytes("replacement"), _h.Destination));

        Assert.True(ex is UnauthorizedAccessException or IOException, ex.ToString());
        Assert.Equal(LocalSaveProblem.AccessDenied, LocalSaveErrors.Classify(ex));
        File.SetAttributes(_h.Destination, FileAttributes.Normal);
        Assert.Equal("precious", await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
    }

    [Fact]
    public async Task A_target_held_open_by_another_program_stays_as_it_was()
    {
        await File.WriteAllTextAsync(_h.Destination, "precious");
        await using var holder = new FileStream(_h.Destination, FileMode.Open, FileAccess.Read, FileShare.None);

        var ex = await Assert.ThrowsAnyAsync<Exception>(() => AtomicFileDownloader.DownloadAsync(Bytes("replacement"), _h.Destination));

        Assert.True(LocalSaveErrors.Classify(ex) is LocalSaveProblem.FileInUse or LocalSaveProblem.AccessDenied, ex.ToString());
        holder.Dispose();
        Assert.Equal("precious", await File.ReadAllTextAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
    }

    [Theory]
    [InlineData(0x80070070, LocalSaveProblem.DiskFull)]
    [InlineData(0x80070027, LocalSaveProblem.DiskFull)]
    [InlineData(0x80070020, LocalSaveProblem.FileInUse)]
    [InlineData(0x80070021, LocalSaveProblem.FileInUse)]
    [InlineData(0x80070005, LocalSaveProblem.AccessDenied)]
    [InlineData(0x800700CE, LocalSaveProblem.PathTooLong)]
    [InlineData(0x80004005, LocalSaveProblem.Other)]
    [InlineData(0x00000070, LocalSaveProblem.Other)] // 0x70 without the Win32 facility is not "disk full"
    public void Disk_errors_are_recognised_by_their_win32_code(uint hresult, LocalSaveProblem expected)
    {
        Assert.Equal(expected, LocalSaveErrors.Classify(new IOException("x", unchecked((int)hresult))));
    }

    [Fact]
    public void Other_exceptions_have_their_own_classes()
    {
        Assert.Equal(LocalSaveProblem.AccessDenied, LocalSaveErrors.Classify(new UnauthorizedAccessException()));
        Assert.Equal(LocalSaveProblem.PathTooLong, LocalSaveErrors.Classify(new PathTooLongException()));
        Assert.Equal(LocalSaveProblem.Other, LocalSaveErrors.Classify(new InvalidOperationException()));
        Assert.Equal(LocalSaveProblem.Other, LocalSaveErrors.Classify(new TransferIntegrityException("short", 10, 4)));
    }

    // ---------------------------------------------------------------- two transfers, one destination

    private sealed class GatedStream(Task gate, byte[] payload) : Stream
    {
        private bool _delivered;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await gate.WaitAsync(cancellationToken);
            if (_delivered)
            {
                return 0;
            }

            _delivered = true;
            payload.CopyTo(buffer);
            return payload.Length;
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
    public async Task A_second_download_to_the_same_target_is_refused_before_it_sends_a_request()
    {
        var release = new TaskCompletionSource();
        var started = new TaskCompletionSource();
        using var transport = _h.TransportAsync(async (_, token) =>
        {
            started.TrySetResult();
            await release.Task.WaitAsync(token);
            return DownloadHarness.Typed("application/octet-stream", "first result");
        });

        var first = transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination);
        await started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // The same file spelled differently (upper case, forward slashes): Windows file names ignore case.
        var respelled = _h.Destination.ToUpperInvariant().Replace('\\', '/');
        var busy = await Assert.ThrowsAsync<DestinationBusyException>(
            () => transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, respelled));

        Assert.Equal(1, _h.DownloadRequests);
        Assert.Contains("already writing", busy.Message);
        Assert.True(DestinationRegistry.IsReserved(_h.Destination));
        release.SetResult();
        Assert.Equal(12, await first);
        Assert.Equal("first result", await File.ReadAllTextAsync(_h.Destination));

        // Once the first has ended the destination is free again.
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
        Assert.Equal(12, await transport.DownloadToFileAsync(DownloadHarness.DownloadApi, "download", null, _h.Destination));
        Assert.Empty(_h.LeftoverFiles());
    }

    [Fact]
    public async Task Many_simultaneous_downloads_to_one_target_let_exactly_one_through()
    {
        const int Count = 12;
        var gate = new TaskCompletionSource();
        var payloads = Enumerable.Range(0, Count).Select(i => Encoding.UTF8.GetBytes($"payload number {i}")).ToArray();
        var tasks = payloads.Select(p => Task.Run(() => AtomicFileDownloader.DownloadAsync(new GatedStream(gate.Task, p), _h.Destination))).ToArray();

        var deadline = DateTime.UtcNow.AddSeconds(15);
        while (tasks.Count(t => t.IsFaulted) < Count - 1 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        Assert.Equal(Count - 1, tasks.Count(t => t.IsFaulted));
        gate.SetResult();
        var outcomes = await Task.WhenAll(tasks.Select(t => Record.ExceptionAsync(() => t)));

        Assert.Single(outcomes, e => e is null);
        Assert.Equal(Count - 1, outcomes.Count(e => e is DestinationBusyException));
        var winner = Array.FindIndex(outcomes, e => e is null);
        Assert.Equal(payloads[winner], await File.ReadAllBytesAsync(_h.Destination));
        Assert.Empty(_h.LeftoverFiles());
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));
    }

    [Fact]
    public async Task Different_targets_are_written_at_the_same_time()
    {
        var gate = new TaskCompletionSource();
        var a = Path.Combine(_h.Directory, "a.bin");
        var b = Path.Combine(_h.Directory, "b.bin");
        var first = AtomicFileDownloader.DownloadAsync(new GatedStream(gate.Task, "A"u8.ToArray()), a);
        var second = AtomicFileDownloader.DownloadAsync(new GatedStream(gate.Task, "B"u8.ToArray()), b);
        await Task.Delay(100);

        Assert.True(DestinationRegistry.IsReserved(a) && DestinationRegistry.IsReserved(b));
        gate.SetResult();
        await Task.WhenAll(first, second);

        Assert.Equal("A", await File.ReadAllTextAsync(a));
        Assert.Equal("B", await File.ReadAllTextAsync(b));
    }

    [Fact]
    public async Task A_failed_or_cancelled_transfer_frees_its_destination()
    {
        await Assert.ThrowsAsync<IOException>(() => AtomicFileDownloader.DownloadAsync(
            new GatedStream(Task.FromException(new IOException("connection reset")), []), _h.Destination));
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));

        using var cts = new CancellationTokenSource();
        var pending = AtomicFileDownloader.DownloadAsync(new GatedStream(new TaskCompletionSource().Task, []), _h.Destination, cancellationToken: cts.Token);
        Assert.True(DestinationRegistry.IsReserved(_h.Destination));
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(DestinationRegistry.IsReserved(_h.Destination));

        await AtomicFileDownloader.DownloadAsync(Bytes("now it works"), _h.Destination);
        Assert.Equal("now it works", await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task A_reservation_made_by_the_caller_is_used_and_must_match_the_destination()
    {
        using var reservation = DestinationRegistry.Reserve(_h.Destination);

        await AtomicFileDownloader.DownloadAsync(Bytes("reserved"), _h.Destination, reservation: reservation);
        Assert.True(DestinationRegistry.IsReserved(_h.Destination)); // still the caller's until it disposes it
        await Assert.ThrowsAsync<DestinationBusyException>(() => AtomicFileDownloader.DownloadAsync(Bytes("x"), _h.Destination));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            AtomicFileDownloader.DownloadAsync(Bytes("x"), Path.Combine(_h.Directory, "other.bin"), reservation: reservation));
        Assert.Equal("reserved", await File.ReadAllTextAsync(_h.Destination));
    }

    // ---------------------------------------------------------------- the temporary file and its recovery

    [Fact]
    public void The_temporary_name_is_recognisable_as_ours_and_nothing_else_is()
    {
        var temporary = Path.GetFileName(TemporaryDownloadFiles.CreatePath(_h.Destination));

        Assert.StartsWith("report.bin.part-", temporary);
        Assert.Equal("report.bin.part-".Length + 32, temporary.Length);
        Assert.True(TemporaryDownloadFiles.IsOwnedName(temporary));
        Assert.NotEqual(temporary, Path.GetFileName(TemporaryDownloadFiles.CreatePath(_h.Destination)));

        var token = temporary[^32..];
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part-" + new string('a', 32)));
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part-" + token.ToUpperInvariant()));
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part-" + token[..31]));
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part-" + token + "0"));
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part_" + token));
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x" + token));
        Assert.False(TemporaryDownloadFiles.IsOwnedName(token));
        var flipped = token[..^1] + (token[^1] == '0' ? '1' : '0');
        Assert.False(TemporaryDownloadFiles.IsOwnedName("x.part-" + flipped)); // the check digits do not fit
    }

    [Fact]
    public void A_very_long_destination_name_is_shortened_inside_the_temporary_name_only()
    {
        var name = new string('n', 251) + ".bin";

        var temporary = Path.GetFileName(TemporaryDownloadFiles.CreatePath(Path.Combine(_h.Directory, name)));

        Assert.True(temporary.Length <= WindowsFileNames.MaxComponentLength);
        Assert.True(TemporaryDownloadFiles.IsOwnedName(temporary));
    }

    private string StaleOwned(TimeSpan age, string destinationName = "report.bin")
    {
        var path = TemporaryDownloadFiles.CreatePath(Path.Combine(_h.Directory, destinationName));
        File.WriteAllText(path, "partial");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow - age);
        return path;
    }

    [Fact]
    public void Only_abandoned_files_of_this_program_are_removed()
    {
        var stale = StaleOwned(TimeSpan.FromDays(2));
        var staleOther = StaleOwned(TimeSpan.FromDays(3), "other name.bin");
        var fresh = StaleOwned(TimeSpan.FromMinutes(5));
        var justUnder = StaleOwned(TimeSpan.FromHours(23));
        var held = StaleOwned(TimeSpan.FromDays(2));
        var lookAlike = Path.Combine(_h.Directory, "x.part-" + new string('a', 32));
        var other = Path.Combine(_h.Directory, "movie.mkv.part");
        var unrelated = Path.Combine(_h.Directory, "notes.txt");
        foreach (var path in new[] { lookAlike, other, unrelated })
        {
            File.WriteAllText(path, "not ours");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow - TimeSpan.FromDays(30));
        }

        var folderLikeOurs = TemporaryDownloadFiles.CreatePath(Path.Combine(_h.Directory, "dir.bin"));
        Directory.CreateDirectory(folderLikeOurs);
        Directory.SetLastWriteTimeUtc(folderLikeOurs, DateTime.UtcNow - TimeSpan.FromDays(30));

        int removed;
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None)) // a download that is still writing holds its file
        {
            removed = TemporaryDownloadFiles.RemoveStale(_h.Directory, TemporaryDownloadFiles.DefaultStaleAfter);
        }

        Assert.Equal(2, removed);
        Assert.False(File.Exists(stale));
        Assert.False(File.Exists(staleOther));
        Assert.All(new[] { fresh, justUnder, held, lookAlike, other, unrelated }, p => Assert.True(File.Exists(p), p));
        Assert.True(Directory.Exists(folderLikeOurs));
    }

    [Fact]
    public void The_age_rule_follows_the_given_age_and_clock()
    {
        var path = StaleOwned(TimeSpan.FromHours(2));

        Assert.Equal(0, TemporaryDownloadFiles.RemoveStale(_h.Directory, TimeSpan.FromHours(3)));
        Assert.Equal(0, TemporaryDownloadFiles.RemoveStale(_h.Directory, TimeSpan.FromHours(3), DateTimeOffset.UtcNow.AddMinutes(30)));
        Assert.Equal(1, TemporaryDownloadFiles.RemoveStale(_h.Directory, TimeSpan.FromHours(3), DateTimeOffset.UtcNow.AddHours(2)));
        Assert.False(File.Exists(path));
    }

    [Fact]
    public void Recovery_looks_at_one_folder_only_and_tolerates_a_missing_one()
    {
        var nested = Path.Combine(_h.Directory, "nested");
        Directory.CreateDirectory(nested);
        var inNested = TemporaryDownloadFiles.CreatePath(Path.Combine(nested, "report.bin"));
        File.WriteAllText(inNested, "x");
        File.SetLastWriteTimeUtc(inNested, DateTime.UtcNow - TimeSpan.FromDays(9));

        Assert.Equal(0, TemporaryDownloadFiles.RemoveStale(_h.Directory, TimeSpan.FromHours(1)));
        Assert.True(File.Exists(inNested));
        Assert.Equal(0, TemporaryDownloadFiles.RemoveStale(Path.Combine(_h.Directory, "does-not-exist"), TimeSpan.FromHours(1)));
    }

    [Fact]
    public async Task A_download_clears_the_abandoned_files_of_its_folder_but_never_a_fresh_one()
    {
        var stale = StaleOwned(TimeSpan.FromDays(4));
        var fresh = StaleOwned(TimeSpan.FromMinutes(1), "someone-else-downloading.bin");

        await AtomicFileDownloader.DownloadAsync(Bytes("new"), _h.Destination);

        Assert.False(File.Exists(stale));
        Assert.True(File.Exists(fresh));
        Assert.Equal("new", await File.ReadAllTextAsync(_h.Destination));
    }

    [Fact]
    public async Task The_temporary_file_is_held_exclusively_while_the_download_runs()
    {
        var gate = new TaskCompletionSource();
        var running = AtomicFileDownloader.DownloadAsync(new GatedStream(gate.Task, "data"u8.ToArray()), _h.Destination);
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (_h.LeftoverFiles().Length == 0 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(10);
        }

        var temporary = Assert.Single(_h.LeftoverFiles());
        Assert.Throws<IOException>(() => new FileStream(temporary, FileMode.Open, FileAccess.Read, FileShare.None));
        Assert.Equal(0, TemporaryDownloadFiles.RemoveStale(_h.Directory, TimeSpan.Zero, DateTimeOffset.UtcNow.AddDays(1)));
        gate.SetResult();
        await running;

        Assert.Equal("data", await File.ReadAllTextAsync(_h.Destination));
    }
}
