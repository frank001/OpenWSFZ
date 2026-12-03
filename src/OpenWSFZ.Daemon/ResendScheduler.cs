using Microsoft.Extensions.Logging;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Arms a one-shot "Resend last" for the START of the operator's next own-phase slot (issue #314,
/// FR-125), shared by <see cref="QsoAnswererService"/> and <see cref="QsoCallerService"/>. It is on
/// time or it waits: armed 0.5 s or more into an own slot it waits for the next own slot, so no part
/// of the clip is ever skipped. The wait goes through an injectable delay and the time through an
/// injectable clock, so a test needs neither a real slot nor a sleep. An armed resend that has not
/// fired yet, or has fired in a slot, "occupies" that slot: the automatic retry of that slot is
/// skipped (one transmission per slot, QA amendment C4).
/// </summary>
internal sealed class ResendScheduler
{
    /// <summary>Armed this far into an own slot or later, the resend waits for the next own slot.</summary>
    internal static readonly TimeSpan OnTimeLimit = TimeSpan.FromSeconds(0.5);

    private static readonly TimeSpan Slot = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly object _gate = new();
    private CancellationTokenSource? _cts;
    private DateTimeOffset? _armedSlot;
    private DateTimeOffset? _firedSlot;

    public ResendScheduler(TimeProvider time, Func<TimeSpan, CancellationToken, Task> delay)
    {
        _time  = time;
        _delay = delay;
    }

    /// <summary>The own slot start an armed, not yet fired resend will go out in, or null.</summary>
    public DateTimeOffset? ArmedSlot { get { lock (_gate) return _armedSlot; } }

    /// <summary>The start of the slot containing <paramref name="t"/>.</summary>
    public static DateTimeOffset SlotStart(DateTimeOffset t)
        => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second / 15 * 15, 0, TimeSpan.Zero);

    private static bool IsAPhase(DateTimeOffset slotStart) => slotStart.Second % 30 == 0;

    /// <summary>The own slot start a resend armed at <paramref name="now"/> goes out in.</summary>
    public static DateTimeOffset TargetSlot(DateTimeOffset now, bool ownPhaseIsA)
    {
        var slot = SlotStart(now);
        if (IsAPhase(slot) == ownPhaseIsA && now - slot < OnTimeLimit) return slot;
        var next = slot + Slot;
        return IsAPhase(next) == ownPhaseIsA ? next : next + Slot;
    }

    /// <summary>
    /// Arms <paramref name="fire"/> for the next own slot and returns that slot's start. A previous
    /// armed resend is replaced.
    /// </summary>
    public DateTimeOffset Arm(bool ownPhaseIsA, Func<CancellationToken, Task> fire, ILogger logger)
    {
        var now    = _time.GetUtcNow();
        var target = TargetSlot(now, ownPhaseIsA);
        CancellationTokenSource cts;
        lock (_gate)
        {
            _cts?.Cancel();
            cts = _cts = new CancellationTokenSource();
            _armedSlot = target;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                var wait = target - _time.GetUtcNow();
                if (wait > TimeSpan.Zero) await _delay(wait, cts.Token).ConfigureAwait(false);
                cts.Token.ThrowIfCancellationRequested();
                lock (_gate)
                {
                    if (!ReferenceEquals(_cts, cts)) return;
                    _firedSlot = target;
                    _armedSlot = null;
                }
                await fire(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { /* cancelled by an abort or replaced */ }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Resend last failed.");
            }
        });
        return target;
    }

    /// <summary>Cancels an armed resend (an operator abort).</summary>
    public void Cancel()
    {
        lock (_gate)
        {
            _cts?.Cancel();
            _armedSlot = null;
        }
    }

    /// <summary>
    /// Cancels a resend that is armed and has not fired (a row click replaces it, FR-128). One already going out is left alone: cancelling it would cut a
    /// transmission off.
    /// </summary>
    public void CancelArmed()
    {
        lock (_gate)
        {
            if (_armedSlot is null) return;
            _cts?.Cancel();
            _cts       = null;   // the waiting task's reference check then refuses to fire, even if it is already past the cancellation check
            _armedSlot = null;
        }
    }

    /// <summary>
    /// <c>true</c> when a resend is armed for, or has gone out in, the slot starting at
    /// <paramref name="slotStart"/>: the automatic retry of that slot must then be skipped.
    /// </summary>
    public bool OccupiesSlot(DateTimeOffset slotStart)
    {
        lock (_gate) return (_armedSlot == slotStart || _firedSlot == slotStart);
    }
}
