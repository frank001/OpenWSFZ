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
        => Interlocked.Exchange(ref _keyedSinceTicks, keyed ? Math.Max(1, Environment.TickCount64) : 0);
}
