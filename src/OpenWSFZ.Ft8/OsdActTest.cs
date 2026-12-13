namespace OpenWSFZ.Ft8;

/// <summary>
/// OSD-ACT (FR-179): the live test that decides whether an ordered-statistics row, already past the OSD-SEEN gate and the plausibility filter, is actionable.
/// Two tests, each applied only where it can be: <b>pair</b> (a message with exactly two readable call fields: the two calls, unordered, appeared together in one row of
/// an earlier cycle at most <see cref="PairWindow"/> before) and <b>grid</b> (a message with a sending call and a grid: that call sent that same grid in an earlier cycle).
/// A row is actionable when at least one test applies and every applicable test passes. The store is in memory, starts empty, and is fed only from published rows that
/// are neither ordered-statistics rows nor cross-cycle rows (the caller's rule), after the cycle's own rows have been judged.
/// </summary>
/// <remarks>
/// A port of the counted desk rule (<c>qa/rr-study/bit-metrics/osd_act.py</c>, <c>sender_grid</c> in <c>qa/decoder-rebuild/call_check_grid.py</c>).
/// Message text stays inside the process (NFR-021 / HK-037): nothing here logs it.
/// </remarks>
internal sealed class OsdActTest
{
    /// <summary>How long a pair of calls seen together passes the pair test.</summary>
    internal static readonly TimeSpan PairWindow = TimeSpan.FromMinutes(60);

    /// <summary>Entries older than this are dropped from the store.</summary>
    internal static readonly TimeSpan Retention = TimeSpan.FromHours(24);

    private readonly Dictionary<(string, string), DateTime> _pairs = new();
    private readonly Dictionary<(string Call, string Grid), DateTime> _grids = new();
    private readonly object _lock = new();

    /// <summary>Whether <paramref name="message"/>, decoded in the cycle starting at <paramref name="cycleStart"/>, is actionable.</summary>
    internal bool IsActionable(string message, DateTime cycleStart)
    {
        var pair = Pair(message);
        var grid = SenderGrid(message);
        if (pair is null && grid is null) return false;
        lock (_lock)
        {
            if (pair is { } p && !(_pairs.TryGetValue(p, out DateTime seen) && seen < cycleStart && cycleStart - seen <= PairWindow)) return false;
            if (grid is { } g && !(_grids.TryGetValue(g, out DateTime sent) && sent < cycleStart)) return false;
        }
        return true;
    }

    /// <summary>Records the pairs and grids of published messages of the cycle starting at <paramref name="cycleStart"/>.</summary>
    internal void Record(IReadOnlyCollection<string> messages, DateTime cycleStart)
    {
        if (messages.Count == 0) return;
        lock (_lock)
        {
            foreach (string message in messages)
            {
                if (Pair(message) is { } p) _pairs[p] = cycleStart;
                if (SenderGrid(message) is { } g) _grids[g] = cycleStart;
            }
            foreach (var key in _pairs.Where(e => cycleStart - e.Value > Retention).Select(e => e.Key).ToList()) _pairs.Remove(key);
            foreach (var key in _grids.Where(e => cycleStart - e.Value > Retention).Select(e => e.Key).ToList()) _grids.Remove(key);
        }
    }

    /// <summary>The unordered pair of a message with exactly two call fields, both readable, or <c>null</c>.</summary>
    internal static (string, string)? Pair(string message)
    {
        var (calls, hashed) = OsdSeenGate.Fields(message);
        if (hashed || calls.Count != 2) return null;
        return string.CompareOrdinal(calls[0], calls[1]) <= 0 ? (calls[0], calls[1]) : (calls[1], calls[0]);
    }

    /// <summary>
    /// The sending call and the grid a message carries, or <c>null</c>: the last token is a grid (<c>RR73</c> is not); after <c>CQ</c>, <c>QRZ</c> or <c>DE</c> the sender is
    /// the first readable call, otherwise the second of two call fields when it is readable.
    /// </summary>
    internal static (string Call, string Grid)? SenderGrid(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var tokens = message.Split(' ', StringSplitOptions.RemoveEmptyEntries).AsSpan();
        if (tokens.Length > 0 && tokens[0] == "TU;") tokens = tokens[1..];
        if (tokens.Length < 3) return null;
        string grid = tokens[^1];
        if (!IsGrid(grid) || grid == "RR73") return null;

        var (calls, hashed) = OsdSeenGate.Fields(message);
        if (calls.Count == 0) return null;
        if (tokens[0] is "CQ" or "QRZ" or "DE") return (calls[0], grid);
        // The number of call fields counts an unresolved one: calls holds the readable ones only.
        int fields = calls.Count + (hashed ? 1 : 0);
        return fields == 2 && tokens[1] != "<...>" ? (tokens[1].Trim('<', '>').ToUpperInvariant(), grid) : null;
    }

    private static bool IsGrid(string token)
        => token.Length == 4 && token[0] is >= 'A' and <= 'R' && token[1] is >= 'A' and <= 'R' && char.IsAsciiDigit(token[2]) && char.IsAsciiDigit(token[3]);
}
