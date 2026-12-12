namespace OpenWSFZ.Ft8;

/// <summary>
/// The OSD-SEEN gate (FR-172): an ordered-statistics word is published only if every callsign field of its text was heard in an earlier cycle within the last
/// <see cref="Window"/>. There is no pair test. The store is in memory, starts empty, and is fed only from published rows that are neither ordered-statistics
/// rows nor cross-cycle rows (the caller's rule), so that an ordered-statistics word can never vouch for itself.
/// </summary>
/// <remarks>Message text stays inside the process (NFR-021 / HK-037): nothing here logs it.</remarks>
internal sealed class OsdSeenGate
{
    /// <summary>How long a callsign stays heard.</summary>
    internal static readonly TimeSpan Window = TimeSpan.FromMinutes(60);

    private const string HashedField = "<...>";
    private const string DxpeditionSeparator = "RR73;";

    private readonly Dictionary<string, DateTime> _lastHeard = new(StringComparer.Ordinal);
    private readonly object _lock = new();

    /// <summary>
    /// The callsign fields of a message, as the desk study measured them (<c>qa/decoder-rebuild/call_check.py</c>, <c>fields</c>): after <c>CQ</c>, <c>QRZ</c> or <c>DE</c>
    /// the one call (a modifier skipped); a DXpedition text its three calls; otherwise the first two tokens (a leading <c>TU;</c> skipped); <c>&lt;CALL&gt;</c> counts as CALL.
    /// <c>Hashed</c> is true when a field is the unresolved <c>&lt;...&gt;</c>.
    /// </summary>
    internal static (IReadOnlyList<string> Calls, bool Hashed) Fields(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        var tokens = message.Split(' ', StringSplitOptions.RemoveEmptyEntries).AsSpan();
        if (tokens.Length > 0 && tokens[0] == "TU;") tokens = tokens[1..];
        if (tokens.Length == 0) return ([], false);

        var raw = new List<string>(3);
        if (tokens[0] is "CQ" or "QRZ" or "DE")
        {
            var rest = tokens[1..];
            if (rest.Length >= 2 && IsModifier(rest[0])) rest = rest[1..];
            if (rest.Length > 0) raw.Add(rest[0]);
        }
        else if (tokens.Length >= 4 && tokens[1] == DxpeditionSeparator)
        {
            raw.Add(tokens[0]);
            raw.Add(tokens[2]);
            raw.Add(tokens[3]);
        }
        else
        {
            for (int i = 0; i < tokens.Length && i < 2; i++) raw.Add(tokens[i]);
        }

        var calls = new List<string>(raw.Count);
        bool hashed = false;
        foreach (string field in raw)
        {
            if (field == HashedField) hashed = true;
            else calls.Add(field.Trim('<', '>').ToUpperInvariant());
        }
        return (calls, hashed);
    }

    private static bool IsModifier(string token)
        => token.All(char.IsAsciiDigit) || (token.Length <= 4 && token.All(char.IsAsciiLetter));

    /// <summary>
    /// Whether <paramref name="message"/> may be published for the cycle starting at <paramref name="cycleStart"/>: it has a callsign field, none is hashed, and each
    /// was last heard before this cycle and at most <see cref="Window"/> before it.
    /// </summary>
    internal bool Passes(string message, DateTime cycleStart)
    {
        var (calls, hashed) = Fields(message);
        if (hashed || calls.Count == 0) return false;
        lock (_lock)
        {
            foreach (string call in calls)
            {
                if (!_lastHeard.TryGetValue(call, out DateTime heard)) return false;
                if (heard >= cycleStart || cycleStart - heard > Window) return false;
            }
        }
        return true;
    }

    /// <summary>Records the callsign fields of published messages of the cycle starting at <paramref name="cycleStart"/>, and drops entries older than the window.</summary>
    internal void Record(IReadOnlyCollection<string> messages, DateTime cycleStart)
    {
        if (messages.Count == 0) return;
        lock (_lock)
        {
            foreach (string message in messages)
                foreach (string call in Fields(message).Calls)
                    if (!_lastHeard.TryGetValue(call, out DateTime heard) || heard < cycleStart)
                        _lastHeard[call] = cycleStart;

            var stale = _lastHeard.Where(e => cycleStart - e.Value > Window).Select(e => e.Key).ToList();
            foreach (string call in stale) _lastHeard.Remove(call);
        }
    }
}
