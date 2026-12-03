using System.Net.Http.Headers;
using System.Text;
using DsmAccess.Core.Networking;

namespace DsmAccess.Tests.TestSupport;

/// <summary>
/// Fixtures of the download tests: a fake File Station download endpoint answering with chosen bytes, headers and shapes, a
/// private temporary folder, and a few unusual HTTP bodies (declared length longer than the data, unknown length, blocked reads).
/// </summary>
public sealed class DownloadHarness : IDisposable
{
    public static readonly DsmApi DownloadApi = new("SYNO.FileStation.Download", 2);

    public DownloadHarness()
    {
        Directory = TestPaths.NewTempDirectory();
    }

    public string Directory { get; }

    /// <summary>The fake NAS behind the most recently created transport.</summary>
    public FakeNas Nas { get; private set; } = new();

    public string Destination => Path.Combine(Directory, "report.bin");

    /// <summary>The download requests the latest fake NAS has received.</summary>
    public int DownloadRequests => Nas.For("SYNO.FileStation.Download", "download").Count();

    public string[] LeftoverFiles(string? keep = null) =>
        System.IO.Directory.GetFiles(Directory).Where(f => !string.Equals(f, keep ?? Destination, StringComparison.OrdinalIgnoreCase)).ToArray();

    public DsmTransport Transport(Func<RecordedRequest, HttpResponseMessage> responder) =>
        TransportAsync((request, _) => Task.FromResult(responder(request)));

    public DsmTransport TransportAsync(Func<RecordedRequest, CancellationToken, Task<HttpResponseMessage>> responder)
    {
        var nas = new FakeNas();
        nas.Apis["SYNO.FileStation.Download"] = new FakeApi("entry.cgi", 1, 2);
        nas.OnAsync("SYNO.FileStation.Download", "download", responder);
        Nas = nas;
        var transport = new DsmTransport(new DsmEndpoint(true, "nas.local", 5001), nas) { RetryDelay = TimeSpan.Zero };
        transport.AdoptSession("SID", "TOK");
        return transport;
    }

    public DsmTransport Answering(string? mediaType, string body, bool attachment = false) =>
        Transport(_ => Typed(mediaType, Encoding.UTF8.GetBytes(body), attachment));

    public DsmTransport Answering(string? mediaType, byte[] body, bool attachment = false) =>
        Transport(_ => Typed(mediaType, body, attachment));

    public static HttpResponseMessage Typed(string? mediaType, byte[] body, bool attachment = false)
    {
        var content = new ByteArrayContent(body);
        if (mediaType is not null)
        {
            content.Headers.ContentType = MediaTypeHeaderValue.Parse(mediaType);
        }

        if (attachment)
        {
            content.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "\"file.bin\"" };
        }

        return new HttpResponseMessage { Content = content };
    }

    public static HttpResponseMessage Typed(string? mediaType, string body, bool attachment = false) =>
        Typed(mediaType, Encoding.UTF8.GetBytes(body), attachment);

    public void Dispose()
    {
        try
        {
            foreach (var file in System.IO.Directory.GetFiles(Directory))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            System.IO.Directory.Delete(Directory, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>Announces a length that the data does not reach (a connection that ended early) or no length at all.</summary>
public sealed class ShapedContent(byte[] data, long? announcedLength) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => stream.WriteAsync(data, 0, data.Length);

    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new MemoryStream(data));

    protected override bool TryComputeLength(out long length)
    {
        length = announcedLength ?? 0;
        return announcedLength is not null;
    }
}

/// <summary>Delivers a prefix and then waits until the read is cancelled (a stalled connection); counts the bytes served.</summary>
public sealed class StallingContent(byte[] prefix) : HttpContent
{
    protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) => Task.CompletedTask;

    protected override Task<Stream> CreateContentReadStreamAsync() => Task.FromResult<Stream>(new StallingStream(prefix));

    protected override bool TryComputeLength(out long length)
    {
        length = 0;
        return false;
    }

    private sealed class StallingStream(byte[] prefix) : Stream
    {
        private int _served;

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_served < prefix.Length)
            {
                var count = Math.Min(buffer.Length, prefix.Length - _served);
                prefix.AsMemory(_served, count).CopyTo(buffer);
                _served += count;
                return count;
            }

            await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
            return 0;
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

/// <summary>A source that counts the bytes read from it, to show how much a decision looked at.</summary>
public sealed class CountingStream(Stream inner) : Stream
{
    public long BytesRead { get; private set; }

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
        BytesRead += read;
        return read;
    }

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = inner.Read(buffer, offset, count);
        BytesRead += read;
        return read;
    }

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
