namespace OpenWSFZ.Abstractions;

/// <summary>
/// In-memory register of recently completed and recently logged QSOs (issues #313 and #314, FR-123).
/// One entry per (partner call, band, mode FT8). A completion and a save are recorded independently and
/// in either order (the caller publishes the log dialog BEFORE it sends RR73, so the save can arrive
/// first): either event creates the entry and neither overwrites the other's time. The 10-minute
/// duplicate window runs from the logged time, the 2-minute re-send linger from the completion time.
/// Nothing is persisted: a daemon restart forgets it. Time is read from an injectable clock.
/// </summary>
public sealed class RecentQsoRegister
{
    /// <summary>How long a logged record makes the same QSO a duplicate.</summary>
    public static readonly TimeSpan DuplicateWindow = TimeSpan.FromMinutes(10);

    /// <summary>How long after a completion a repeated report is answered or a re-send is allowed.</summary>
    public static readonly TimeSpan ResendLinger = TimeSpan.FromMinutes(2);

    /// <summary>Automatic re-sends allowed per completion (a stuck partner cannot keep us transmitting).</summary>
    public const int MaxAutoResends = 3;

    /// <summary>The only mode of this program (part of the register key).</summary>
    public const string Mode = "FT8";

    private static readonly string[] CallSuffixes = { "/QRP", "/MM", "/AM", "/P", "/M" };

    private readonly Func<double, string?> _deriveBand;
    private readonly TimeProvider          _time;
    private readonly object                _gate = new();
    private readonly Dictionary<(string Call, string Band), Entry> _entries = new();

    /// <summary>Creates the register; <paramref name="deriveBand"/> maps a dial frequency (MHz) to its band name.</summary>
    public RecentQsoRegister(Func<double, string?> deriveBand, TimeProvider? time = null)
    {
        _deriveBand = deriveBand;
        _time       = time ?? TimeProvider.System;
    }

    /// <summary>One QSO as the register knows it.</summary>
    /// <param name="Call">The register key call (see <see cref="KeyCall"/>).</param>
    /// <param name="Band">The band name.</param>
    /// <param name="CompletedAt">When we completed the QSO (our last message), or null if only a save is known.</param>
    /// <param name="LastText">The full last message we sent (<c>PARTNER OURS RR73</c> or <c>... 73</c>).</param>
    /// <param name="TxFreqHz">Our TX audio frequency of that message.</param>
    /// <param name="LoggedAt">When a record of it was saved, or null.</param>
    /// <param name="AutoResends">Automatic re-sends sent for this completion.</param>
    public sealed record Entry(
        string          Call,
        string          Band,
        DateTimeOffset? CompletedAt,
        string?         LastText,
        int             TxFreqHz,
        DateTimeOffset? LoggedAt,
        int             AutoResends)
    {
        /// <summary><c>true</c> when the last message we sent was RR73 (a repeated report is then answered).</summary>
        public bool LastWasRr73 => LastText is not null && LastText.EndsWith(" RR73", StringComparison.Ordinal);
    }

    /// <summary>
    /// The register key of a call: the call as exchanged, upper-cased, with only a TRAILING
    /// <c>/P</c>, <c>/M</c>, <c>/MM</c>, <c>/AM</c> or <c>/QRP</c> removed. A prefix form
    /// (<c>DL/QAB1</c>) stays whole, so two stations with one prefix are never one station.
    /// </summary>
    public static string KeyCall(string call)
    {
        var c = (call ?? string.Empty).Trim().ToUpperInvariant();
        foreach (var suffix in CallSuffixes)
            if (c.Length > suffix.Length && c.EndsWith(suffix, StringComparison.Ordinal))
                return c[..^suffix.Length];
        return c;
    }

    /// <summary>The band name of a dial frequency, or <c>unknown</c>.</summary>
    public string BandOf(double dialFrequencyMHz) => _deriveBand(dialFrequencyMHz) ?? "unknown";

    /// <summary>Records a completion; keeps a logged time already there and restarts the re-send count.</summary>
    public void RecordCompletion(string partnerCall, string band, string lastText, int txFreqHz)
    {
        var key = (KeyCall(partnerCall), band);
        lock (_gate)
        {
            Prune();
            _entries.TryGetValue(key, out var old);
            _entries[key] = new Entry(key.Item1, band, _time.GetUtcNow(), lastText, txFreqHz, old?.LoggedAt, 0);
        }
    }

    /// <summary>Records a saved record; creates the entry when the completion has not arrived yet.</summary>
    public void RecordLogged(string partnerCall, string band)
    {
        var key = (KeyCall(partnerCall), band);
        lock (_gate)
        {
            Prune();
            _entries.TryGetValue(key, out var old);
            _entries[key] = (old ?? new Entry(key.Item1, band, null, null, 0, null, 0)) with { LoggedAt = _time.GetUtcNow() };
        }
    }

    /// <summary>The entry of a QSO, or null when there is none (or it has expired).</summary>
    public Entry? Find(string partnerCall, string band)
    {
        lock (_gate)
        {
            Prune();
            return _entries.TryGetValue((KeyCall(partnerCall), band), out var e) ? e : null;
        }
    }

    /// <summary>The logged time when the QSO was logged within <see cref="DuplicateWindow"/>, else null.</summary>
    public DateTimeOffset? RecentlyLoggedAt(string partnerCall, string band)
        => Find(partnerCall, band) is { LoggedAt: { } at } && _time.GetUtcNow() - at <= DuplicateWindow ? at : null;

    /// <summary>The latest completion on <paramref name="band"/> within <see cref="ResendLinger"/>, or null.</summary>
    public Entry? LatestRecentCompletion(string band)
    {
        lock (_gate)
        {
            Prune();
            var now = _time.GetUtcNow();
            return _entries.Values
                .Where(e => e.Band == band && e.CompletedAt is { } c && now - c <= ResendLinger && e.LastText is not null)
                .OrderByDescending(e => e.CompletedAt)
                .FirstOrDefault();
        }
    }

    /// <summary>
    /// Counts one automatic re-send for the QSO and returns the new count, or <c>null</c> when the
    /// QSO is not eligible (no completion, last message not RR73, older than the linger, or already at
    /// <see cref="MaxAutoResends"/>). The count and the eligibility are one atomic step.
    /// </summary>
    public (Entry Entry, int Count)? TryTakeAutoResend(string partnerCall, string band)
    {
        var key = (KeyCall(partnerCall), band);
        lock (_gate)
        {
            Prune();
            if (!_entries.TryGetValue(key, out var e)) return null;
            if (e.CompletedAt is not { } c || !e.LastWasRr73) return null;
            if (_time.GetUtcNow() - c > ResendLinger || e.AutoResends >= MaxAutoResends) return null;
            var updated = e with { AutoResends = e.AutoResends + 1 };
            _entries[key] = updated;
            return (updated, updated.AutoResends);
        }
    }

    // An entry is dropped when its logged time and its completion time are both older than 10 minutes.
    private void Prune()
    {
        var now = _time.GetUtcNow();
        foreach (var k in _entries.Where(p => !IsLive(p.Value, now)).Select(p => p.Key).ToList())
            _entries.Remove(k);
    }

    private static bool IsLive(Entry e, DateTimeOffset now)
        => (e.LoggedAt is { } l && now - l <= DuplicateWindow) || (e.CompletedAt is { } c && now - c <= DuplicateWindow);
}

/// <summary>Outcome of <c>POST /api/v1/tx/resend-last</c> (FR-125).</summary>
/// <param name="Accepted">The message was armed.</param>
/// <param name="Reason">When refused: <c>tx-disabled</c>, <c>transmitting</c> or <c>nothing-to-resend</c>.</param>
/// <param name="Message">The message armed.</param>
/// <param name="ArmedForUtc">The start of the own slot it will go out in.</param>
public sealed record QsoResendResult(bool Accepted, string? Reason = null, string? Message = null, DateTimeOffset? ArmedForUtc = null);
