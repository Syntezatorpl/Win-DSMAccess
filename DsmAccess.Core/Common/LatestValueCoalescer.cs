namespace DsmAccess.Core.Common;

/// <summary>
/// Hands only the latest of many values to a consumer on another thread. <see cref="Post"/> stores the
/// value and schedules the consumer at most once until it ran: 10,000 posts while the UI thread is busy cost one queued callback, not
/// 10,000. With a minimum interval the consumer runs at most that often; a value posted meanwhile waits on a single timer and is
/// delivered when it fires (the latest one wins). After <see cref="Stop"/> nothing is scheduled or delivered.
/// </summary>
public sealed class LatestValueCoalescer<T> where T : class
{
    private readonly Func<Action, bool> _schedule;
    private readonly Action<T> _consume;
    private readonly TimeProvider _time;
    private readonly TimeSpan _minimumInterval;
    private readonly object _gate = new();
    private T? _latest;
    private bool _pending;
    private bool _stopped;
    private long _lastRun = long.MinValue;
    private ITimer? _timer;

    /// <param name="schedule">Queues the callback on the consumer's thread (for WinForms: BeginInvoke); false when it could not.</param>
    /// <param name="consume">Receives the latest value on the consumer's thread.</param>
    public LatestValueCoalescer(Func<Action, bool> schedule, Action<T> consume, TimeProvider? time = null, TimeSpan minimumInterval = default)
    {
        _schedule = schedule ?? throw new ArgumentNullException(nameof(schedule));
        _consume = consume ?? throw new ArgumentNullException(nameof(consume));
        _time = time ?? TimeProvider.System;
        _minimumInterval = minimumInterval;
    }

    /// <summary>How many callbacks were queued in total (measurement of the queued work).</summary>
    public int ScheduledCallbacks { get; private set; }

    /// <summary>How many values the consumer received.</summary>
    public int Deliveries { get; private set; }

    /// <summary>Stores <paramref name="value"/> as the latest; schedules the consumer unless a callback or timer is already waiting.</summary>
    public void Post(T value)
    {
        lock (_gate)
        {
            if (_stopped)
            {
                return;
            }

            _latest = value;
            if (_pending)
            {
                return;
            }

            _pending = true;
        }

        ScheduleRun();
    }

    private void ScheduleRun()
    {
        bool queued;
        try
        {
            queued = _schedule(Run);
        }
        catch (InvalidOperationException)
        {
            queued = false;
        }

        lock (_gate)
        {
            if (queued)
            {
                ScheduledCallbacks++;
            }
            else
            {
                _pending = false; // a later post tries again
            }
        }
    }

    /// <summary>Runs on the consumer's thread.</summary>
    private void Run()
    {
        T? value;
        lock (_gate)
        {
            if (_stopped)
            {
                _pending = false;
                return;
            }

            var now = _time.GetTimestamp();
            if (_minimumInterval > TimeSpan.Zero && _lastRun != long.MinValue)
            {
                var elapsed = _time.GetElapsedTime(_lastRun, now);
                if (elapsed < _minimumInterval)
                {
                    // Too soon: keep the slot taken and come back once, when the interval is over.
                    _timer?.Dispose();
                    _timer = _time.CreateTimer(_ => ScheduleRun(), null, _minimumInterval - elapsed, Timeout.InfiniteTimeSpan);
                    return;
                }
            }

            _lastRun = now;
            _pending = false;
            value = _latest;
            _latest = null;
            if (value is not null)
            {
                Deliveries++;
            }
        }

        if (value is not null)
        {
            _consume(value);
        }
    }

    /// <summary>Drops the pending value and the timer; later posts are ignored.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            _stopped = true;
            _latest = null;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
