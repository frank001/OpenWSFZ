namespace OpenWSFZ.Daemon;

/// <summary>
/// decodes-before-slot-end (FR-132, design C2): the one timer of a QSO service's queued row reply. It is created through the service's
/// <see cref="TimeProvider"/>, is due at the START of the target slot and names that slot to its callback: the slot is never recomputed from the clock
/// when it fires. A timer that fires while the clock is still before the target re-arms for the rest of the wait. Arming replaces (cancels) the
/// previous timer; <see cref="Cancel"/> drops it.
/// </summary>
internal sealed class QueuedReplyTimer(TimeProvider time)
{
    private readonly object _gate = new();
    private ITimer? _timer;
    private long    _generation;
    private bool    _closed;

    /// <summary>Calls <paramref name="fire"/> once, with <paramref name="targetSlot"/>, when the clock reaches it.</summary>
    public void Arm(DateTimeOffset targetSlot, Action<DateTimeOffset> fire)
    {
        lock (_gate)
        {
            CancelLocked();
            if (_closed) return;   // the service has stopped (#338)
            long generation = _generation;
            // Created stopped, then started: the callback needs the field set, and a due time of zero fires at once.
            _timer = time.CreateTimer(_ => OnTimer(generation, targetSlot, fire), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(Remaining(targetSlot), Timeout.InfiniteTimeSpan);
        }
    }

    /// <summary>Drops the armed timer, if any. A callback already running for it does nothing.</summary>
    public void Cancel()
    {
        lock (_gate) CancelLocked();
    }

    /// <summary>The service is stopping: drops the armed timer and refuses any later <see cref="Arm"/>.</summary>
    public void Close()
    {
        lock (_gate)
        {
            _closed = true;
            CancelLocked();
        }
    }

    private void CancelLocked()
    {
        _generation++;
        _timer?.Dispose();
        _timer = null;
    }

    private TimeSpan Remaining(DateTimeOffset targetSlot)
    {
        var wait = targetSlot - time.GetUtcNow();
        return wait > TimeSpan.Zero ? wait : TimeSpan.Zero;
    }

    private void OnTimer(long generation, DateTimeOffset targetSlot, Action<DateTimeOffset> fire)
    {
        lock (_gate)
        {
            if (generation != _generation) return;   // replaced or cancelled
            if (time.GetUtcNow() < targetSlot)
            {
                _timer?.Change(Remaining(targetSlot), Timeout.InfiniteTimeSpan);   // early: wait out the rest
                return;
            }
            CancelLocked();
        }
        fire(targetSlot);
    }
}
