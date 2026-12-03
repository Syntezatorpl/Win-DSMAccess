using DsmAccess.Core.Networking;

namespace DsmAccess.Core.Common;

/// <summary>The result of one per-object read: the value, or why it could not be read (never both).</summary>
public sealed record ObjectRead<T>(T? Value, Exception? Failure)
{
    public bool Succeeded => Failure is null;
}

/// <summary>
/// Per-object ("N+1") reads with a bounded number of requests in flight. Contract:
/// a <see cref="DsmErrorKind.SessionExpired"/> answer to any read stops the reads that have not started, cancels the ones in flight and is
/// rethrown (the transport has already ended the session once); it is never turned into a per-object failure. The caller's cancellation
/// is rethrown as a cancellation. Every other failure belongs to its object only and is returned in input order.
/// </summary>
public static class BoundedReads
{
    /// <summary>Requests in flight at most, chosen (not a DSM contract): small enough not to load a NAS, enough to hide latency.</summary>
    public const int DefaultConcurrency = 4;

    public static async Task<IReadOnlyList<ObjectRead<TResult>>> ReadEachAsync<TItem, TResult>(
        IReadOnlyList<TItem> items,
        Func<TItem, CancellationToken, Task<TResult>> read,
        int maxConcurrency = DefaultConcurrency,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxConcurrency, 1);
        cancellationToken.ThrowIfCancellationRequested();

        var results = new ObjectRead<TResult>?[items.Count];
        if (items.Count == 0)
        {
            return [];
        }

        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        DsmException? sessionEnd = null;
        var next = -1;

        async Task WorkerAsync()
        {
            while (!stop.IsCancellationRequested)
            {
                var index = Interlocked.Increment(ref next);
                if (index >= items.Count)
                {
                    return;
                }

                try
                {
                    var value = await read(items[index], stop.Token).ConfigureAwait(false);
                    results[index] = new ObjectRead<TResult>(value, null);
                }
                catch (DsmException ex) when (ex.Kind == DsmErrorKind.SessionExpired)
                {
                    Interlocked.CompareExchange(ref sessionEnd, ex, null);
                    stop.Cancel();
                    return;
                }
                catch (Exception ex) when (stop.IsCancellationRequested && DsmException.IsCancellation(ex))
                {
                    return; // the caller cancelled, or another read found the session ended
                }
                catch (Exception ex) when (ex is not OutOfMemoryException)
                {
                    results[index] = new ObjectRead<TResult>(default, ex);
                }
            }
        }

        var workers = new Task[Math.Min(maxConcurrency, items.Count)];
        for (var i = 0; i < workers.Length; i++)
        {
            workers[i] = WorkerAsync();
        }

        await Task.WhenAll(workers).ConfigureAwait(false);
        if (sessionEnd is not null)
        {
            throw sessionEnd;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return results.Select(r => r!).ToList();
    }
}

/// <summary>Whether a list read shows everything the NAS holds. Only <see cref="Complete"/> may be presented as the whole list.</summary>
public enum ListCompleteness
{
    /// <summary>The NAS reported a total and every item of it was received.</summary>
    Complete,

    /// <summary>Fewer items than the NAS reported, or this program stopped reading at its bound (see the reason).</summary>
    Incomplete,

    /// <summary>The NAS did not report a total, so nothing confirms that the list is whole (the request asked for everything).</summary>
    Unconfirmed,
}

/// <summary>A list as read at one moment, with what is known about its completeness.</summary>
public sealed record ListReading<T>(IReadOnlyList<T> Items, ListCompleteness Completeness, long? ReportedTotal, DateTimeOffset ReadAt)
{
    /// <summary>
    /// The completeness of an answer to an "everything" request (offset 0, limit -1; the measured shape of Download Station and Surveillance):
    /// a readable total equal to the received count is complete, a larger one (or a cut at <paramref name="cap"/>) incomplete, none unconfirmed.
    /// A total smaller than the count is not a total of this list and is treated as unreadable (unconfirmed).
    /// </summary>
    public static ListReading<T> FromAll(IReadOnlyList<T> received, long? reportedTotal, int cap, DateTimeOffset readAt)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(cap, 1);
        var items = received.Count > cap ? received.Take(cap).ToList() : received;
        var completeness = received.Count > cap ? ListCompleteness.Incomplete
            : reportedTotal is not { } total || total < received.Count ? ListCompleteness.Unconfirmed
            : total == received.Count ? ListCompleteness.Complete
            : ListCompleteness.Incomplete;
        return new ListReading<T>(items, completeness, reportedTotal is { } t && t >= received.Count ? t : null, readAt);
    }
}
