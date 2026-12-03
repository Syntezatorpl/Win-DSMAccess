namespace DsmAccess.Core.Transfer;

public readonly record struct TransferProgress(long CompletedBytes, long? TotalBytes)
{
    public double? Fraction => TotalBytes is > 0 ? Math.Clamp((double)CompletedBytes / TotalBytes.Value, 0, 1) : null;
}

/// <summary>Raised when the received data does not match the announced size or fails verification.</summary>
public sealed class TransferIntegrityException : IOException
{
    public TransferIntegrityException(string message)
        : base(message)
    {
    }

    public TransferIntegrityException(string message, long expectedBytes, long receivedBytes)
        : base(message)
    {
        ExpectedBytes = expectedBytes;
        ReceivedBytes = receivedBytes;
    }

    /// <summary>The length the NAS announced (Content-Length), when the failure is a length mismatch.</summary>
    public long? ExpectedBytes { get; }

    /// <summary>The number of bytes that actually arrived, when the failure is a length mismatch.</summary>
    public long? ReceivedBytes { get; }
}

/// <summary>
/// Writes a download to a temporary file in the destination directory and replaces the destination
/// only after the transfer completed and was verified. On any failure or cancellation the previous
/// destination file is left untouched and the temporary file is deleted.
/// <para>
/// Around that core (CreateNew temporary file, length check, cancellation before the commit, flush, replace or
/// move, cleanup in <c>finally</c>): the destination is validated as typed and never adjusted (<see cref="DestinationPath"/>); one
/// destination is written by one transfer at a time (<see cref="DestinationRegistry"/>); the temporary file has a recognisable name
/// and abandoned ones of this program are removed (<see cref="TemporaryDownloadFiles"/>).
/// </para>
/// <para>
/// What "verified" means: the length check applies only when the length is known (<c>expectedLength</c>, from Content-Length). Without
/// it the transfer is complete when the server ended the stream, which proves nothing about the content: a connection cut at the end
/// of a chunk looks the same. This class never describes that as an integrity check; only <c>verify</c> (a hash from a trustworthy
/// source) can add one.
/// </para>
/// </summary>
public static class AtomicFileDownloader
{
    private const int BufferSize = 81920;


    /// <param name="source">Data to save. Not disposed by this method.</param>
    /// <param name="destinationPath">Final file path, exactly as the user chose it. Refused with <see cref="InvalidDestinationException"/> if Windows would change it.</param>
    /// <param name="expectedLength">When known, the transfer is rejected if the byte count differs. Null means "length unknown": no check.</param>
    /// <param name="progress">Optional progress sink.</param>
    /// <param name="verify">Optional extra verification (e.g. a hash check) run on the complete temporary file.</param>
    /// <param name="reservation">
    /// The caller's reservation of the destination (<see cref="DestinationRegistry.Reserve"/>), when it reserved it before starting a
    /// request. Null: the destination is reserved here for the duration of the call.
    /// </param>
    /// <returns>Number of bytes written.</returns>
    /// <exception cref="InvalidDestinationException">The destination cannot be used as typed; nothing was created.</exception>
    /// <exception cref="DestinationBusyException">Another transfer of this program is writing the same destination.</exception>
    public static Task<long> DownloadAsync(
        Stream source,
        string destinationPath,
        long? expectedLength = null,
        IProgress<TransferProgress>? progress = null,
        Func<string, CancellationToken, Task>? verify = null,
        CancellationToken cancellationToken = default,
        DestinationReservation? reservation = null) =>
        DownloadCoreAsync(source, destinationPath, expectedLength, progress, verify, cancellationToken, reservation, null);

    /// <summary>
    /// The download itself. <paramref name="openTemporary"/> lets a test replace the stream that receives the bytes (to simulate a full
    /// disk or a failing device); production code always uses the default, a <c>CreateNew</c> file stream.
    /// </summary>
    internal static async Task<long> DownloadCoreAsync(
        Stream source,
        string destinationPath,
        long? expectedLength,
        IProgress<TransferProgress>? progress,
        Func<string, CancellationToken, Task>? verify,
        CancellationToken cancellationToken,
        DestinationReservation? reservation,
        Func<string, Stream>? openTemporary)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        var fullDestination = DestinationPath.Require(destinationPath);
        using var ownReservation = reservation is null ? DestinationRegistry.Reserve(fullDestination) : null;
        if (reservation is not null && !reservation.Covers(fullDestination))
        {
            throw new ArgumentException("The reservation belongs to another destination.", nameof(reservation));
        }

        var directory = Path.GetDirectoryName(fullDestination)!;
        Directory.CreateDirectory(directory);
        TemporaryDownloadFiles.RemoveStaleOnce(directory);

        var temporaryPath = TemporaryDownloadFiles.CreatePath(fullDestination);
        var committed = false;
        try
        {
            long total = 0;
            await using (var target = openTemporary is null
                ? new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, BufferSize, FileOptions.Asynchronous)
                : openTemporary(temporaryPath))
            {
                var buffer = new byte[BufferSize];
                int read;
                while ((read = await source.ReadAsync(buffer.AsMemory(), cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    total += read;
                    progress?.Report(new TransferProgress(total, expectedLength));
                }

                await target.FlushAsync(cancellationToken).ConfigureAwait(false);
                if (target is FileStream file)
                {
                    file.Flush(flushToDisk: true);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (expectedLength is { } expected && expected != total)
            {
                throw new TransferIntegrityException($"Incomplete transfer: expected {expected} bytes, received {total}.", expected, total);
            }

            if (verify is not null)
            {
                await verify(temporaryPath, cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (File.Exists(fullDestination))
            {
                File.Replace(temporaryPath, fullDestination, destinationBackupFileName: null, ignoreMetadataErrors: true);
            }
            else
            {
                File.Move(temporaryPath, fullDestination);
            }

            committed = true;
            progress?.Report(new TransferProgress(total, total));
            return total;
        }
        finally
        {
            if (!committed)
            {
                TryDelete(temporaryPath);
            }
        }
    }

    /// <summary>Opens the source lazily, so a failure to connect never touches the destination either.</summary>
    public static async Task<long> DownloadAsync(
        Func<CancellationToken, Task<Stream>> openSource,
        string destinationPath,
        long? expectedLength = null,
        IProgress<TransferProgress>? progress = null,
        Func<string, CancellationToken, Task>? verify = null,
        CancellationToken cancellationToken = default)
    {
        // An unusable or busy destination is refused before the source is opened (before any request is sent), and stays reserved
        // while the source is opened.
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        using var reservation = DestinationRegistry.Reserve(DestinationPath.Require(destinationPath));
        await using var source = await openSource(cancellationToken).ConfigureAwait(false);
        return await DownloadAsync(source, destinationPath, expectedLength, progress, verify, cancellationToken, reservation).ConfigureAwait(false);
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
