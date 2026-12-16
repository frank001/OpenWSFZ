namespace OpenWSFZ.Abstractions;

/// <summary>
/// NOISE-HUM (FR-187, FR-188): the level and mains-hum numbers of one full decode window, the state of the hum alert after it, and whether we transmitted in it.
/// One type serves the <c>noise</c> WebSocket event, the in-memory history behind <see cref="INoiseHistory"/> and the row of <c>noise-levels.csv</c>.
/// Numbers, the cycle stamp and flags only: no message text, callsign or grid, and nothing derived from them.
/// </summary>
/// <param name="Utc">The cycle stamp exactly as ALL.TXT writes it (<c>yyMMdd_HHmmss</c>).</param>
/// <param name="DialMhz">The dial frequency of the window; <c>null</c> when it was unknown.</param>
/// <param name="LevelDbfs">Capture level in dBFS over the raw samples, DC included (<c>-999.0</c> for silence).</param>
/// <param name="FloorDb">Mean power in 5000 to 5900 Hz, in the night report's units.</param>
/// <param name="Ft8BandDb">Mean power in 200 to 2900 Hz, in the night report's units.</param>
/// <param name="Hum50Db">Mean power in 45 to 65 Hz minus <paramref name="FloorDb"/>.</param>
/// <param name="Hum100Db">Mean power in 95 to 125 Hz minus <paramref name="FloorDb"/>.</param>
/// <param name="Tx">The transmitter was keyed at any point in the window.</param>
/// <param name="Alert">The hum alert is on, the state after this row.</param>
/// <param name="Baseline">The median hum the alert compares against, when 124 non-TX cycles are known; otherwise <c>null</c>.</param>
public sealed record NoiseLevelRow(
    string  Utc,
    double? DialMhz,
    double  LevelDbfs,
    double  FloorDb,
    double  Ft8BandDb,
    double  Hum50Db,
    double  Hum100Db,
    bool    Tx,
    bool    Alert,
    double? Baseline)
{
    /// <summary>What the screen shows as the hum: the larger of the two.</summary>
    public double HumDb => Math.Max(Hum50Db, Hum100Db);
}

/// <summary>The last measured windows, kept in memory so a page that connects or reloads shows its trend at once (FR-187).</summary>
public interface INoiseHistory
{
    /// <summary>The most recent rows, oldest first, at most <see cref="NoiseHistory.Capacity"/>.</summary>
    IReadOnlyList<NoiseLevelRow> Snapshot();
}

/// <summary>Constants of the in-memory history.</summary>
public static class NoiseHistory
{
    /// <summary>240 cycles: 60 minutes of 15 s windows.</summary>
    public const int Capacity = 240;
}
