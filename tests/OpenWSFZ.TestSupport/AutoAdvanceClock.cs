namespace OpenWSFZ.TestSupport;

/// <summary>
/// A clock for code that waits through a <see cref="TimeProvider"/> (for example
/// <c>Task.Delay(delay, clock)</c>): a one-shot timer moves the clock forward by its due time and
/// fires at once, so a timed sequence runs with no real delay and exact elapsed times.
/// </summary>
public sealed class AutoAdvanceClock : TimeProvider
{
    private long _ticks;

    /// <summary>How far the clock has moved.</summary>
    public TimeSpan Elapsed => TimeSpan.FromTicks(Interlocked.Read(ref _ticks));

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;

    public override long GetTimestamp() => Interlocked.Read(ref _ticks);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (dueTime != Timeout.InfiniteTimeSpan)
        {
            Interlocked.Add(ref _ticks, dueTime.Ticks);
            ThreadPool.QueueUserWorkItem(_ => callback(state));
        }
        return new FiredTimer();
    }

    private sealed class FiredTimer : ITimer
    {
        public bool Change(TimeSpan dueTime, TimeSpan period) => true;
        public void Dispose() { }
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
