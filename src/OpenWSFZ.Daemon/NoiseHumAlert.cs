namespace OpenWSFZ.Daemon;

/// <summary>
/// NOISE-HUM (FR-187): the hum alert, a pure function of the series of hum values fed to it. The browser draws what this says; it computes no alert.
///
/// <para>
/// <b>Rule.</b> The alert is on while each of the last <see cref="AlertCycles"/> non-TX cycles has a hum at least <see cref="AlertRiseDb"/> dB above the
/// median of the <see cref="BaselineCycles"/> non-TX cycles before them. It is off otherwise, so it clears by itself once one of the last four fails the test.
/// None is possible until <see cref="ArmCycles"/> non-TX cycles are known since the start or the last dial change.
/// </para>
///
/// <para>
/// <b>Where the numbers come from (HK-038), a design choice and not a tuned value.</b>
/// 10.0 dB: on file, ordinary nights ran hum 5 to 23 dB over the floor; the hum night of 2026-12-13 ran 17 to 33 dB, with a jump of about +13 to +20 dB near
/// 04:20Z, so 10 dB catches that jump and sits above ordinary drift within a night. No night on file has been replayed through this rule; the first live night reads it.
/// 4 cycles (1 minute): a single loud cycle cannot trigger it.
/// 120 cycles (30 minutes): long enough for the median to ignore a few minutes of change, short enough to follow an evening's slow drift.
/// </para>
///
/// <para>
/// Cycles in which we transmitted are skipped: not counted, not in the baseline, and they leave the alert as it was (our own signal changes the capture).
/// A change of dial frequency (against the previous measured window's) clears the series and the alert: another band has another noise.
/// Not thread-safe; one caller at a time (the monitor runs one measurement at a time).
/// </para>
/// </summary>
internal sealed class NoiseHumAlert
{
    /// <summary>How far above the baseline each of the last <see cref="AlertCycles"/> cycles must be, in dB (spec section 3).</summary>
    internal const double AlertRiseDb = 10.0;

    /// <summary>How many of the latest non-TX cycles must all be at or above the threshold (1 minute).</summary>
    internal const int AlertCycles = 4;

    /// <summary>How many non-TX cycles before those make the baseline (30 minutes).</summary>
    internal const int BaselineCycles = 120;

    /// <summary>Non-TX cycles needed before an alert is possible: the baseline plus the cycles tested.</summary>
    internal const int ArmCycles = BaselineCycles + AlertCycles;

    private readonly Queue<double> _series = new(ArmCycles + 1);
    private double? _dial;
    private bool    _anyMeasured;
    private bool    _alert;
    private double? _baseline;

    /// <summary>
    /// Feeds one measured window. Returns the alert state after it and the baseline the test used (<c>null</c> until armed).
    /// </summary>
    /// <param name="humDb">The larger of the two hum values.</param>
    /// <param name="tx">The transmitter was keyed in the window: the row is skipped.</param>
    /// <param name="dialMhz">The window's dial frequency; a change from the previous measured window resets.</param>
    public (bool Alert, double? Baseline) Add(double humDb, bool tx, double? dialMhz)
    {
        if (_anyMeasured && _dial != dialMhz)
            Reset();
        _anyMeasured = true;
        _dial = dialMhz;

        if (tx)
            return (_alert, _baseline);

        _series.Enqueue(humDb);
        while (_series.Count > ArmCycles) _series.Dequeue();

        if (_series.Count < ArmCycles)
        {
            _alert = false;
            _baseline = null;
            return (false, null);
        }

        var values   = _series.ToArray();                        // oldest first; exactly ArmCycles
        var baseline = Median(values.AsSpan(0, BaselineCycles));
        bool on = true;
        for (int i = BaselineCycles; i < ArmCycles; i++)
            if (!(values[i] >= baseline + AlertRiseDb)) { on = false; break; }

        _alert    = on;
        _baseline = baseline;
        return (on, baseline);
    }

    private void Reset()
    {
        _series.Clear();
        _alert = false;
        _baseline = null;
    }

    /// <summary>The median, as numpy's: the mean of the two middle values for an even count.</summary>
    private static double Median(ReadOnlySpan<double> values)
    {
        var sorted = values.ToArray();
        Array.Sort(sorted);
        int mid = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[mid] : (sorted[mid - 1] + sorted[mid]) / 2.0;
    }
}
