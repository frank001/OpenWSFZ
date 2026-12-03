using System.Globalization;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon;

/// <summary>
/// decodes-before-slot-end (FR-127): the per-cycle record of the partial pass. It holds the texts the pass published, so the full-window batches do not
/// publish them again, and the counts of the one <c>partial:</c> line each cycle logs. Keyed by the cycle's start.
/// </summary>
internal sealed class PartialPassLedger
{
    internal const string Ran = "ran", SkippedBusy = "skipped-busy", SkippedBudget = "skipped-budget", SkippedDial = "skipped-dial",
        SkippedOff = "skipped-off", Error = "error";

    /// <summary>A record whose full window never came (a device restart) is dropped once a cycle this much newer appears.</summary>
    private static readonly TimeSpan StaleAfter = TimeSpan.FromSeconds(60);

    private sealed class Cycle
    {
        public string Outcome = SkippedOff;   // no partial window reached the pass
        public double CutSeconds;
        public double WallMs;
        public double CpuMs;
        public readonly HashSet<string> Early = new(StringComparer.Ordinal);
        public readonly HashSet<string> Full = new(StringComparer.Ordinal);
        public int FullRows;
        public int AlreadyShown;
    }

    private readonly object _gate = new();
    private readonly Dictionary<DateTime, Cycle> _cycles = [];

    private Cycle Get(DateTime cycleStart)
    {
        if (!_cycles.TryGetValue(cycleStart, out var cycle))
        {
            foreach (var stale in _cycles.Keys.Where(k => cycleStart - k > StaleAfter).ToList())
                _cycles.Remove(stale);
            _cycles[cycleStart] = cycle = new Cycle();
        }
        return cycle;
    }

    /// <summary>Records what the pass did for a cycle (called while the decode gate is held, or for a skip).</summary>
    public void RecordPass(DateTime cycleStart, string outcome, double cutSeconds, double wallMs = 0, double cpuMs = 0,
        IEnumerable<DecodeResult>? published = null)
    {
        lock (_gate)
        {
            var c = Get(cycleStart);
            c.Outcome    = outcome;
            c.CutSeconds = cutSeconds;
            c.WallMs     = wallMs;
            c.CpuMs      = cpuMs;
            foreach (var r in published ?? [])
                c.Early.Add(r.Message);
        }
    }

    /// <summary>
    /// A full-window batch of the cycle: counts it, and returns the texts the pass already published for the cycle (<c>null</c> when none).
    /// </summary>
    public IReadOnlySet<string>? NoteFullBatch(DateTime cycleStart, IReadOnlyList<DecodeResult> results)
    {
        lock (_gate)
        {
            var c = Get(cycleStart);
            foreach (var r in results)
            {
                c.FullRows++;
                if (c.Early.Contains(r.Message)) c.AlreadyShown++;
                c.Full.Add(r.Message);
            }
            return c.Early.Count == 0 ? null : new HashSet<string>(c.Early, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The cycle's last batch is done (or the cycle was discarded or failed): writes its one line (counts and milliseconds only, HK-037) and drops the
    /// record.
    /// </summary>
    public void Finish(DateTime cycleStart, double gateWaitMs, double configuredCutSeconds, ILogger logger)
    {
        Cycle c;
        lock (_gate)
        {
            c = Get(cycleStart);
            _cycles.Remove(cycleStart);
        }

        logger.LogInformation("{Line}", string.Create(CultureInfo.InvariantCulture,
            $"partial: cut_s={(c.CutSeconds > 0 ? c.CutSeconds : configuredCutSeconds):F1} outcome={c.Outcome} rows={c.Early.Count} " +
            $"wall_ms={c.WallMs:F1} cpu_ms={c.CpuMs:F1} fullRows={c.FullRows} alreadyShown={c.AlreadyShown} " +
            $"partialOnly={c.Early.Count(t => !c.Full.Contains(t))} gateWait_ms={gateWaitMs:F1}"));
    }
}
