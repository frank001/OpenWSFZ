using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon.Cat;

/// <summary>
/// Thread-safe holder of the latest rig reading and capabilities (issue #252, FR-113).
/// Written only by <c>CatPollingService</c>; read by the web layer, the interlock and the ADIF
/// fallback. Each reference is replaced atomically, so a reader never sees a torn reading.
/// </summary>
public sealed class RigState : IRigState
{
    private readonly TimeProvider _time;

    private volatile RigReading?      _reading;
    private volatile RigCapabilities? _capabilities;
    private volatile bool             _canReport;

    /// <summary>Creates the holder; <paramref name="time"/> defaults to the system clock.</summary>
    public RigState(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <inheritdoc/>
    public RigReading? Reading => _reading;

    /// <inheritdoc/>
    public RigCapabilities? Capabilities => _capabilities;

    /// <inheritdoc/>
    public bool CanReport => _canReport;

    /// <inheritdoc/>
    public long? AgeMs
    {
        get
        {
            var r = _reading;
            return r is null ? null : (long)Math.Max(0, (_time.GetUtcNow() - r.AtUtc).TotalMilliseconds);
        }
    }

    /// <summary>The clock this state stamps readings with.</summary>
    internal DateTimeOffset UtcNow => _time.GetUtcNow();

    /// <summary>The time source, also used for the monotonic lease of the Radio window.</summary>
    internal TimeProvider Clock => _time;

    internal void SetConnected(bool canReport, RigCapabilities? capabilities)
    {
        _canReport    = canReport;
        _capabilities = capabilities;
    }

    internal void SetReading(RigReading? reading) => _reading = reading;

    /// <summary>Forgets everything (link lost, CAT disabled).</summary>
    internal void Clear()
    {
        _reading      = null;
        _capabilities = null;
        _canReport    = false;
    }
}

/// <summary>
/// Shared keyed flag written by the PTT decorator (<c>RigPttGuard</c>) and read by
/// <c>CatPollingService</c> (decision D1: no mode set while keyed). A separate singleton so the
/// two never reference each other (no dependency cycle through the PTT controller).
/// </summary>
public sealed class PttKeyTracker : IPttKeyState
{
    /// <summary>
    /// A keyed flag older than this is treated as released: the 20 s <c>PttWatchdog</c> failsafe
    /// inside the PTT controllers releases the line without telling the decorator, so the flag
    /// must not outlive it.
    /// </summary>
    internal static readonly TimeSpan MaxKeyedAge = TimeSpan.FromSeconds(30);

    private long _keyedSinceTicks;   // 0 = not keyed; otherwise Environment.TickCount64 (never 0 when keyed)

    // NOISE-HUM (FR-187, design D4): the instants of the last key-down and the last key-up, so "keyed at any point in a window" can be answered after the key is up.
    private readonly Func<DateTime> _utcNow;
    private long _lastDownUtcTicks;      // 0 = never keyed
    private long _lastUpUtcTicks;        // 0 = no key-up since

    /// <summary>The tracker on the system clock.</summary>
    public PttKeyTracker() : this(() => DateTime.UtcNow) { }

    /// <summary>A tracker on the given clock (tests).</summary>
    internal PttKeyTracker(Func<DateTime> utcNow) => _utcNow = utcNow;

    /// <inheritdoc/>
    public bool IsKeyed
    {
        get
        {
            var since = Interlocked.Read(ref _keyedSinceTicks);
            return since != 0 && Environment.TickCount64 - since < (long)MaxKeyedAge.TotalMilliseconds;
        }
    }

    internal void Set(bool keyed)
    {
        Interlocked.Exchange(ref _keyedSinceTicks, keyed ? Math.Max(1, Environment.TickCount64) : 0);
        var now = _utcNow().Ticks;
        if (keyed) Interlocked.Exchange(ref _lastDownUtcTicks, now);
        else       Interlocked.Exchange(ref _lastUpUtcTicks, now);
    }

    /// <summary>
    /// NOISE-HUM: was the transmitter keyed at any instant in <c>[fromUtc, toUtc]</c>? Answers from the last key-down and key-up, so a transmission that ended
    /// inside the window still counts. A key-down with no key-up is keyed while <see cref="IsKeyed"/> says so, and for <see cref="MaxKeyedAge"/> after the
    /// key-down otherwise (the watchdog's release is not reported). Only the latest transmission is remembered: enough, because the question is asked as the
    /// window closes.
    /// </summary>
    public bool WasKeyedBetween(DateTime fromUtc, DateTime toUtc)
    {
        long down = Interlocked.Read(ref _lastDownUtcTicks);
        if (down == 0) return false;
        long up = Interlocked.Read(ref _lastUpUtcTicks);
        long end = up >= down ? up : IsKeyed ? long.MaxValue : down + MaxKeyedAge.Ticks;
        return down <= toUtc.Ticks && end >= fromUtc.Ticks;
    }
}
