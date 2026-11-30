using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Dsp;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// XC-BUILD (FR-105): the prior store (R2, R3), the stage runner (R6, R8) and the decoder wiring (R1, R4, R7, R9 to R13), with the native decode calls faked and the template stage run for real on synthetic
/// cycle audio (QA's xorshift32 noise plus a phase-continuous 8-FSK message at a known position), so "found inside the window, missed outside it" is an assertion on a real detection. Every test must be able
/// to fail (QA mutates). TESTING_STRATEGY section 11: no fixed sleeps (the budget is a manual clock or a counting predicate), no wall-clock assertion, no randomness (every buffer is derived from a fixed seed).
///
/// <para>🔒 NFR-021 / HK-037: synthetic Q-prefix messages only; assertions on counts, positions and the published rows of a fake.</para>
/// </summary>
public sealed class CrossCyclePriorTests
{
    private static readonly DateTime T0 = new(2026, 11, 13, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int seconds) => T0.AddSeconds(seconds);

    private const string M = "Q1ABC Q1XYZ JO33";            // the message that repeats
    private const string Other = "Q1GHI Q1JKL FN20";         // a decoy decoded by pass 0 so a residual buffer exists
    private const string Other2 = "Q1MNO Q1PQR IO91";
    private const int MFreq = 1500;
    private const float MDt = 0.30f;
    private const double TestThreshold = 4.0;               // between noise (S_E* about 1.2) and a clean signal (about 7.5)

    private static byte[] Tones(string message)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones;
    }

    private static Ft8NativeResult Msg(string message, int freqHz = MFreq, float dt = MDt)
        => new() { FreqHz = freqHz, Dt = dt, Snr = -12, Message = message };

    /// <summary>One cycle's audio: seeded noise plus any number of known messages at known positions (the true position, in the published dt convention).</summary>
    private static float[] Audio(uint seed, params (string Text, double FreqHz, double Dt)[] messages)
    {
        var x = XcSynth.Noise(seed, 1.0);
        // m.Dt is in the PUBLISHED convention; the recipe (and the detector) are in WSJT-X's: published = WSJT-X + 0.6 s.
        foreach (var m in messages) XcSynth.AddMessage(x, Tones(m.Text), m.FreqHz, m.Dt - CrossCycleTemplateStage.PublishedMinusWsjtxDtS, 0.5);
        return XcSynth.ToFloat(x);
    }

    private sealed class ManualTimeProvider : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    private sealed class LineLog : ILogger<Ft8Decoder>
    {
        private readonly ConcurrentQueue<string> _q = new();
        public List<string> Lines => _q.ToList();
        public List<string> XcLines => Lines.Where(l => l.StartsWith("Cross-cycle prior:")).ToList();
        public string LastXc => XcLines.Last();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => _q.Enqueue(formatter(state, exception));

        public static int Field(string line, string name)
        {
            var m = Regex.Match(line, name + @"=(-?\d+)");
            m.Success.Should().BeTrue($"the line has {name}=: {line}");
            return int.Parse(m.Groups[1].Value);
        }
    }

    private sealed class RecordingProbe : ICrossCyclePriorProbe
    {
        public ConcurrentQueue<CrossCycleTestRecord> Seen { get; } = new();
        public List<CrossCycleTestRecord> Records => Seen.ToList();
        public bool Throw { get; init; }
        public void Clear() { while (Seen.TryDequeue(out _)) { } }
        public void OnTemplateTested(in CrossCycleTestRecord record)
        {
            Seen.Enqueue(record);
            if (Throw) throw new InvalidOperationException("the sink threw (test double)");
        }
    }


    // ── R1: the settings ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-105: XC-BUILD R1/R6: both flags default to false (config record and bare decoder), the setters and read-backs round-trip, and replay can set T_E")]
    public void Settings_Default_RoundTrip_AndThreshold()
    {
        new DecoderConfig().CrossCyclePrior.Should().BeFalse();
        new DecoderConfig().CrossCyclePriorShadow.Should().BeFalse();
        new DecoderConfig { CrossCyclePrior = true, CrossCyclePriorShadow = true }.CrossCyclePriorShadow.Should().BeTrue();

        var bare = new Ft8Decoder(new FakeClock(T0));
        bare.CrossCyclePrior.Should().BeFalse("the decoder object starts false");
        bare.CrossCyclePriorShadow.Should().BeFalse();
        bare.CrossCyclePriorThreshold.Should().Be(Ft8Decoder.CrossCyclePriorThresholdDefault, "the read-back of an object nobody has set is the shipped T_E (pinned by its own test)");
        bare.CrossCyclePriorProbe.Should().BeNull("the shipped build has no subscriber");

        bare.SetCrossCyclePrior(true); bare.SetCrossCyclePriorShadow(true); bare.SetCrossCyclePriorThreshold(3.25);
        bare.CrossCyclePrior.Should().BeTrue();
        bare.CrossCyclePriorShadow.Should().BeTrue();
        bare.CrossCyclePriorThreshold.Should().Be(3.25);
        bare.SetCrossCyclePrior(false);
        bare.CrossCyclePrior.Should().BeFalse();
    }

    // ── R11: OFF is unchanged ──────────────────────────────────────────────────────────────────────────────────────

    // ── R4, R5, R7: found inside the window, published as batch 6 ──────────────────────────────────────────────────────

    // ── R2: the store ──────────────────────────────────────────────────────────────────────────────────────────────

    // ── R9, R13: the shadow null and the sink ──────────────────────────────────────────────────────────────────────

    // ── R8: the budget ─────────────────────────────────────────────────────────────────────────────────────────────

    // ── the store, alone ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-105: XC-BUILD R2/R3: the store keeps 6 cycles back, offers distinct texts nearest first with the NEAREST position, and a cycle start with millisecond jitter lands on the same slot")]
    public void Store_Ages_Order_NearestPosition_AndSlotJitter()
    {
        var store = new CrossCyclePriorStore();
        void Publish(int seconds, params CrossCyclePriorStore.Prior[] priors)
        {
            store.BeginCycle(At(seconds), null);
            foreach (var p in priors) store.Record(p);
        }
        static CrossCyclePriorStore.Prior P(string text, double freq, double dt, int batch) => new(text, freq, dt, batch);
        Publish(0, P("A", 1000, 0.1, 1), P("C", 1300, 0.1, 1));              // age 6 from t0 + 90
        Publish(15, P("S", 1900, 0.9, 1));                                    // age 5
        Publish(30, P("B", 1100, 0.2, 2));                                    // age 4
        Publish(60, P("A", 1002, 0.3, 4), P("B", 1101, 0.4, 4));              // age 2: A and B again, at other positions
        store.BeginCycle(At(90).AddMilliseconds(180), null);                  // framing jitter: still the 90 s slot

        var live = store.Candidates(shadow: false);
        live.Select(c => (c.Prior.Text, c.AgeCycles)).Should().Equal(("A", 2), ("B", 2), ("C", 6));
        live.Single(c => c.Prior.Text == "A").Prior.FreqHz.Should().Be(1002, "where a text has several priors the most recent one's position is used");
        live.Single(c => c.Prior.Text == "B").Prior.Dt.Should().Be(0.4);
        store.Candidates(shadow: true).Select(c => (c.Prior.Text, c.AgeCycles)).Should().Equal(("S", 5));

        store.BeginCycle(At(105), null);                                      // t0 and t0 + 15 are now 7 and 6 cycles back (a 6-cycle store drops the 7th)
        store.CountAt(7).Should().Be(0, "older than 90 s is dropped");
        store.Candidates(shadow: false).Select(c => c.Prior.Text).Should().NotContain("C", "C was published 105 s ago");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R2: the store drops a cycle that is decoded again (replaced, not doubled), ignores a record made outside an open cycle, and a clock that jumps back drops the future")]
    public void Store_Replace_AndClockJump()
    {
        var store = new CrossCyclePriorStore();
        store.Record(new("X", 1, 0, 1));
        store.TotalCount.Should().Be(0, "no cycle is open");
        store.BeginCycle(At(0), null);
        store.Record(new("A", 1000, 0, 1));
        store.BeginCycle(At(0), null);
        store.Record(new("B", 1100, 0, 1));
        store.CountAt(0).Should().Be(1, "the second pass over the same cycle replaced the first");

        store.BeginCycle(At(60), null);
        store.BeginCycle(At(-3000), null);                                    // the clock jumped back: the entries from the future are dropped
        store.TotalCount.Should().Be(0);
    }

    // ── the stage runner, alone ────────────────────────────────────────────────────────────────────────────────────

    private static CrossCycleTemplateStage.Template Tpl(string text, double freq, double dt, int age, byte[]? tones = null) => new(text, tones ?? Tones(M), freq, dt, age);

    [Fact(DisplayName = "FR-105: XC-BUILD R8: templates are tried nearest-prior-first: when the budget runs out after k starts, exactly the k nearest were tested and the older ones are the abandoned (one worker, a counting predicate, no clock)")]
    public void Run_ShortBudget_DropsTheOldest()
    {
        var pcm = Audio(7);
        var templates = new[] { Tpl("n2", 1000, 0.3, 2), Tpl("n4", 1100, 0.3, 4), Tpl("n6", 1200, 0.3, 6), Tpl("n6b", 1300, 0.3, 6) };
        int polls = 0;

        var r = CrossCycleTemplateStage.Run(templates, pcm, double.PositiveInfinity, workers: 1, () => ++polls > 2, CancellationToken.None);

        r.Tested.Should().Be(2);
        r.Abandoned.Should().Be(2);
        r.Outcomes.Select(o => o.Tested).Should().Equal(new[] { true, true, false, false }, "the nearest two ran; the oldest priors were dropped");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R8: the parallel run gives exactly the single-worker run's outcomes (templates are independent: no shared state between workers)")]
    public void Run_Parallel_EqualsSingleWorker()
    {
        var pcm = Audio(8, (M, 1500, 0.3));
        var templates = Enumerable.Range(0, 12).Select(i => Tpl("t" + i, 1480 + i * 3, 0.28 + 0.01 * (i % 4), 2 + 2 * (i % 3))).ToList();

        var one = CrossCycleTemplateStage.Run(templates, pcm, 4.0, 1, () => false, CancellationToken.None);
        var four = CrossCycleTemplateStage.Run(templates, pcm, 4.0, 4, () => false, CancellationToken.None);

        four.Outcomes.Should().Equal(one.Outcomes);
        one.Tested.Should().Be(12);
        one.Detected.Should().BeGreaterThan(0, "control: some of these are within the window of the message at 1500 Hz");
        one.Detected.Should().BeLessThan(12, "control: and some are not");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R6: detected means S_E* >= T_E exactly: T_E equal to the score detects, a hair above does not, +infinity detects nothing")]
    public void Run_Threshold_IsInclusive_AndInfinityDetectsNothing()
    {
        var pcm = Audio(9, (M, 1500, 0.3));
        var tpl = new[] { Tpl("t", 1500, 0.3, 2) };
        double s = CrossCycleTemplateStage.Run(tpl, pcm, double.PositiveInfinity, 1, () => false, CancellationToken.None).Outcomes[0].SStar;

        CrossCycleTemplateStage.Run(tpl, pcm, s, 1, () => false, CancellationToken.None).Detected.Should().Be(1);
        CrossCycleTemplateStage.Run(tpl, pcm, Math.BitIncrement(s), 1, () => false, CancellationToken.None).Detected.Should().Be(0);
        CrossCycleTemplateStage.Run(tpl, pcm, double.PositiveInfinity, 1, () => false, CancellationToken.None).Detected.Should().Be(0);
        s.Should().BeGreaterThan(7.0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R3: BuildTemplates excludes and counts separately: already decoded, hashed, and refused by the encoder (a throw, or a wrong tone count); order is kept")]
    public void BuildTemplates_Exclusions_AreCounted_OrderKept()
    {
        var candidates = new[]
        {
            "Q1AAA Q1BBB JO33", "Q1CCC Q1DDD JO33", "<Q1EEE> Q1FFF RR73", "BAD ONE", "SHORT", "Q1GGG Q1HHH JO33",
        }.Select((t, i) => new CrossCyclePriorStore.Candidate(new CrossCyclePriorStore.Prior(t, 1000 + i, 0.1 * i, 1), 2)).ToList();
        byte[] Encode(string t) => t switch
        {
            "BAD ONE" => throw new InvalidOperationException("refused"),
            "SHORT" => new byte[10],
            _ => new byte[79],
        };

        var built = CrossCycleTemplateStage.BuildTemplates(candidates, new HashSet<string> { "Q1CCC Q1DDD JO33" }, Encode, out var ex);

        built.Select(t => t.Text).Should().Equal("Q1AAA Q1BBB JO33", "Q1GGG Q1HHH JO33");
        ex.AlreadyDecoded.Should().Be(1);
        ex.Hashed.Should().Be(1);
        ex.Refused.Should().Be(2);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R5/R7 (QA B1): the prior's PUBLISHED dt is converted to WSJT-X's (minus 0.6 s): a signal whose symbol 0 starts at dt_published - 0.12 s is found at its published dt, and one placed at dt_published + 0.48 s (the unconverted reading) is missed")]
    public void PublishedDt_IsConvertedToWsjtxConvention()
    {
        const double publishedDt = 0.50;
        var tones = Tones(M);
        float[] Place(double startSeconds)
        {
            var x = XcSynth.Noise(11, 1.0);
            XcSynth.AddMessage(x, tones, 1500, startSeconds - CrossCycleTemplateDetector.CalibrationStartMinusDtS, 0.5);   // AddMessage starts at (dt + 0.48)
            return XcSynth.ToFloat(x);
        }
        var tpl = new[] { Tpl("t", 1500, publishedDt, 2) };

        var right = CrossCycleTemplateStage.Run(tpl, Place(publishedDt - 0.12), 4.0, 1, () => false, CancellationToken.None);
        right.Outcomes[0].SStar.Should().BeGreaterThan(7.0);
        right.Outcomes[0].Detected.Should().BeTrue();
        right.Outcomes[0].Dt.Should().BeApproximately(publishedDt, 1e-9, "the argmax is reported back in the published convention");

        var wrong = CrossCycleTemplateStage.Run(tpl, Place(publishedDt + 0.48), 4.0, 1, () => false, CancellationToken.None);
        wrong.Outcomes[0].Detected.Should().BeFalse("a signal at published dt + 0.48 s is 0.6 s from where a published-dt prior puts it");
        wrong.Outcomes[0].SStar.Should().BeLessThan(2.0);
    }

    // ── HK-039 review of b5da578c (QA, 11 surviving mutants): the gaps ──────────────────────────────────────────────────

    [Fact(DisplayName = "FR-105: XC-BUILD R2 (QA M01): the slot is the cycle start rounded to the NEAREST 15 s: millisecond framing jitter either way, and up to half a cycle, lands on the exact stamp's slot")]
    public void Slot_IsNearest_NotFloor()
    {
        foreach (double jitterMs in new[] { -7400.0, -180.0, 0.0, 180.0, 7400.0 })
        {
            var store = new CrossCyclePriorStore();
            store.BeginCycle(At(60).AddMilliseconds(jitterMs), null);              // the prior cycle, jittered
            store.Record(new("A", 1000, 0.1, 1));
            store.BeginCycle(At(90).AddMilliseconds(-jitterMs), null);             // the current cycle, jittered the other way

            store.Candidates(shadow: false).Select(c => (c.Prior.Text, c.AgeCycles)).Should().Equal([("A", 2)], $"jitter {jitterMs} ms");
        }
    }

    // ── Amendment 6 (the remedy build): R14 co-location veto, R15 parity-block gate, the sink and the log line ──────────────────────

    private const string NextRr73 = "Q1ABC Q1XYZ RR73";       // the same station's next, different message: the stale-template case
    private const string OtherStation = "Q1AAA Q1BBB RR73";   // a different message, from a different pair of stations
    private const double SaneTp = 1.9;                         // a T_P of the size QA's desk figure suggests; NOT a shipped value (the shipped placeholder is 0.0)
    private const double StaleTestThreshold = 3.0;             // S_E* of the stale template is about 4 to 5 here, noise about 1.2: it clears this, so only S_P can stop it

    private static CrossCyclePriorStore.Prior Dec(string text, double freq, double dt, int batch = 1) => new(text, freq, dt, batch);

    [Theory(DisplayName = "FR-105: XC-BUILD R14 (boundary, in our own dt): a decode at 0.19 s / 3.0 Hz from the argmax vetoes, at 0.21 s / 3.2 Hz it does not; a decode at the argmax's WSJT-X-convention dt (0.6 s earlier) does not (a convention slip would be silent)")]
    [InlineData(0.00, 0.19, true)]
    [InlineData(0.00, 0.21, false)]
    [InlineData(0.00, -0.19, true)]
    [InlineData(0.00, -0.21, false)]
    [InlineData(3.0, 0.00, true)]
    [InlineData(3.2, 0.00, false)]
    [InlineData(-3.0, 0.00, true)]
    [InlineData(-3.2, 0.00, false)]
    [InlineData(3.0, 0.19, true)]
    [InlineData(3.2, 0.19, false)]
    [InlineData(0.00, -0.60, false)]
    [InlineData(0.00, 0.00, true)]
    [InlineData(0.00, 0.20, true)]
    [InlineData(0.00, -0.20, true)]
    [InlineData(3.125, 0.00, true)]
    [InlineData(-3.125, 0.00, true)]
    public void Veto_Boundary_InOurOwnDt(double dFreq, double dDt, bool expectVeto)
    {
        var tpl = new[] { Tpl(M, MFreq, MDt, 2) };
        var decodes = new[] { Dec(OtherStation, MFreq + dFreq, MDt + dDt) };

        var r = CrossCycleTemplateStage.Run(tpl, Audio(7, (M, MFreq, MDt)), TestThreshold, 1, () => false, CancellationToken.None, 0.0, decodes, applyVeto: true);

        var o = r.Outcomes[0];
        o.SStar.Should().BeGreaterThan(7.0, "the signal is at the prior's position");
        o.FreqHz.Should().BeApproximately(MFreq, 1e-9);
        o.Dt.Should().BeApproximately(MDt, 1e-9, "the argmax is back in OUR dt before the comparison");
        o.Vetoed.Should().Be(expectVeto);
        o.VetoRejected.Should().Be(expectVeto);
        o.Detected.Should().Be(!expectVeto);
        r.VetoRejected.Should().Be(expectVeto ? 1 : 0);
        r.Detected.Should().Be(expectVeto ? 0 : 1);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14: the same text at the argmax never vetoes; a different one does; no decode list (null) vetoes nothing; the veto off sets the flag but removes nothing")]
    public void Veto_TextRule_AndTheFlag()
    {
        var tpl = new[] { Tpl(M, MFreq, MDt, 2) };
        var audio = Audio(7, (M, MFreq, MDt));
        CrossCycleTemplateStage.Run(tpl, audio, TestThreshold, 1, () => false, CancellationToken.None, 0.0, [Dec(M, MFreq, MDt)], true).Outcomes[0].Vetoed.Should().BeFalse("same text");
        CrossCycleTemplateStage.Run(tpl, audio, TestThreshold, 1, () => false, CancellationToken.None, 0.0, [Dec(OtherStation, MFreq, MDt)], true).Outcomes[0].Vetoed.Should().BeTrue();
        CrossCycleTemplateStage.Run(tpl, audio, TestThreshold, 1, () => false, CancellationToken.None, 0.0, null, true).Outcomes[0].Vetoed.Should().BeFalse("no decode list");
        var off = CrossCycleTemplateStage.Run(tpl, audio, TestThreshold, 1, () => false, CancellationToken.None, 0.0, [Dec(OtherStation, MFreq, MDt)], false);
        off.Outcomes[0].Vetoed.Should().BeTrue("the verdict is computed either way");
        off.Outcomes[0].Detected.Should().BeTrue("and not applied");
        off.VetoRejected.Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14/R15: the outcomes partition the templates that clear T_E: detected, parity-rejected and veto-rejected are exclusive, parity first; a template below T_E is none of them")]
    public void Outcomes_Partition()
    {
        var audio = Audio(7, (M, MFreq, MDt), (NextRr73, 2000, MDt));
        var tpl = new[] { Tpl(M, MFreq, MDt, 2), Tpl(M, 2000, MDt, 2), Tpl(Other, 2500, MDt, 2) };      // true repeat; stale (RR73 at 2000); absent
        var decodes = new[] { Dec(OtherStation, MFreq, MDt), Dec(OtherStation, 2000, MDt) };            // both clear signals have a different text beside them

        var r = CrossCycleTemplateStage.Run(tpl, audio, StaleTestThreshold, 1, () => false, CancellationToken.None, SaneTp, decodes, applyVeto: true);

        r.Outcomes[0].Should().Match<CrossCycleTemplateStage.Outcome>(o => o.VetoRejected && !o.Detected && !o.ParityRejected, "clears E and P, vetoed");
        r.Outcomes[1].Should().Match<CrossCycleTemplateStage.Outcome>(o => o.ParityRejected && !o.Detected && !o.VetoRejected && o.Vetoed, "clears E, fails P first (it is also co-located)");
        r.Outcomes[2].Should().Match<CrossCycleTemplateStage.Outcome>(o => !o.Detected && !o.ParityRejected && !o.VetoRejected, "below T_E");
        (r.Detected, r.ParityRejected, r.VetoRejected, r.Tested).Should().Be((0, 1, 1, 3));
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14/R15: defaults: the veto is ON, T_P is the shipped frozen value, the setters and read-backs round-trip (0.0 included), and neither is a config key")]
    public void Defaults_Veto_On_Tp_Shipped()
    {
        var bare = new Ft8Decoder(new FakeClock(T0));
        bare.CrossCyclePriorColocationVeto.Should().BeTrue("the veto is on in the product");
        Ft8Decoder.CrossCyclePriorColocationVetoDefault.Should().BeTrue();
        bare.CrossCyclePriorParityThreshold.Should().Be(Ft8Decoder.CrossCyclePriorParityThresholdDefault, "an unset object reads the shipped T_P");

        bare.SetCrossCyclePriorColocationVeto(false); bare.SetCrossCyclePriorParityThreshold(1.899);
        bare.CrossCyclePriorColocationVeto.Should().BeFalse();
        bare.CrossCyclePriorParityThreshold.Should().Be(1.899);
        bare.SetCrossCyclePriorColocationVeto(true);
        bare.CrossCyclePriorColocationVeto.Should().BeTrue();
        bare.SetCrossCyclePriorParityThreshold(0.0);
        bare.CrossCyclePriorParityThreshold.Should().Be(0.0, "replay can turn the gate off (the TR-style arms do)");

        typeof(DecoderConfig).GetProperties().Select(p => p.Name).Should().NotContain(n => n.Contains("Veto") || n.Contains("Parity"), "replay settings only: no config key, no Settings page");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14 (QA R05): a decode exactly ON the window edge (0.20 s, 3.125 Hz) is co-located, even where the double difference is a few ulps over 0.2 (0.1 + 0.2 - 0.1), which only the edge tolerance admits; a hair beyond the tolerance is not")]
    public void Colocation_ExactEdge_IsInside()
    {
        double dtOver = (0.1 + 0.2) - 0.1;
        dtOver.Should().BeGreaterThan(0.2, "the arithmetic puts the difference an ulp over 0.2: the edge tolerance is what lets it in");
        CrossCycleTemplateStage.IsColocated(1500, 0.1, 1500, 0.1 + 0.2).Should().BeTrue();
        CrossCycleTemplateStage.IsColocated(1500, 0.1, 1500 + 3.125, 0.1).Should().BeTrue();
        CrossCycleTemplateStage.IsColocated(1500, 0.1, 1500 - 3.125, 0.1).Should().BeTrue();
        CrossCycleTemplateStage.IsColocated(1500, 0.1, 1500, 0.1 + 0.2 + 1e-6).Should().BeFalse("beyond the tolerance");
        CrossCycleTemplateStage.IsColocated(1500, 0.1, 1500 + 3.125 + 1e-6, 0.1).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-105: XC-BUILD D2: the decoder's PathTemplate equals the Abstractions constant the daemon's PSK Reporter filter uses (3)")]
    public void PathTemplate_MirrorsAbstractions()
    {
        Ft8Decoder.PathTemplate.Should().Be(OpenWSFZ.Abstractions.DecodeResult.PathTemplate).And.Be(3);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R6/R15: the shipped T_E is 2.1532 (XC-TE, the te70 replay value) and T_P is the value QA's TR2 froze on the TRAIN night (2.2220253019230114): a later edit cannot move them unnoticed")]
    public void ShippedThresholds_AreTheRatifiedValues()
    {
        // T_P: qa/xc-build/results/xc_te_v2_full_2026-11-14.json (QA's TR2: the 10th percentile of the corroborated detections' S_P), frozen on TRAIN before any acceptance arm. Spec R6 and Amendment 6 A6.3.
        // T_E: 2.1532, ratified by the Captain on 2026-11-30 ("ship x0.7"; docs/decoder-rebuild/spec-xc-te.md section 2, the te70 replay in qa/rr-study/results/2026-11-29-ap-playback/ap-playback.md section 8);
        // it replaced TR2's 3.076041980658299 (shadow null at FA* = 0.021 / K, K = 36). Do not re-point either to make a check pass; a new value needs a new measurement and a ruling.
        Ft8Decoder.CrossCyclePriorThresholdDefault.Should().Be(2.1532);
        Ft8Decoder.CrossCyclePriorParityThresholdDefault.Should().Be(2.2220253019230114);
        var bare = new Ft8Decoder(new FakeClock(T0));
        bare.CrossCyclePriorThreshold.Should().Be(2.1532, "the product read-back (xcte)");
        bare.CrossCyclePriorParityThreshold.Should().Be(2.2220253019230114, "the product read-back (xctp)");
    }
}
