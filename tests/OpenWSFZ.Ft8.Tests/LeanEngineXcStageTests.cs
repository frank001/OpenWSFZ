using System.Collections.Concurrent;
using System.Reflection;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Ft8.Dsp;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// REMOVE-CLASSIC: the cross-cycle template stage (<c>Ft8Decoder.RunCrossCycleStageSharedAsync</c>) through the LEAN entry. These are the tests of the stage's decoder
/// wiring that <c>CrossCyclePriorTests</c> used to drive through the classic staged decode (29 deleted there), ported with the same expected values; the only
/// numbers that change are the ones the engine itself defines: the stage's batch is 3 (was 6), only batches 1 and 2 enter the prior store (were 1 to 5) and there is
/// no late round. The native call is scripted (every outcome exact); the template stage runs for real on synthetic cycle audio (QA's xorshift noise plus a
/// phase-continuous 8-FSK message at a known position). TESTING_STRATEGY section 11: no sleeps (the budget is a manual clock), no randomness (fixed seeds).
///
/// <para>NFR-021 / HK-037: synthetic Q-prefix messages only; assertions on counts, positions and the published rows of a fake.</para>
/// </summary>
public sealed class LeanEngineXcStageTests
{
    private static readonly DateTime T0 = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int seconds) => T0.AddSeconds(seconds);

    private const string M = "Q1ABC Q1XYZ JO33";            // the message that repeats
    private const string Other = "Q1GHI Q1JKL FN20";         // a decoy decoded in round 0 so a residual buffer exists
    private const string Other2 = "Q1MNO Q1PQR IO91";
    private const string NextRr73 = "Q1ABC Q1XYZ RR73";       // the same station's next, different message: the stale-template case
    private const string OtherStation = "Q1AAA Q1BBB RR73";   // a different message, from a different pair of stations
    private const int MFreq = 1500;
    private const float MDt = 0.30f;
    private const double TestThreshold = 4.0;               // between noise (S_E* about 1.2) and a clean signal (about 7.5)
    private const double SaneTp = 1.9;
    private const double StaleTestThreshold = 3.0;
    private const int XcBatch = Ft8Decoder.LeanBatchXc;      // 3: the stage's own batch under the lean engine (6 under the removed classic one)

    private static byte[] Tones(string message)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones;
    }

    private static Ft8NativeResult Msg(string message, int freqHz = MFreq, float dt = MDt)
        => new() { FreqHz = freqHz, Dt = dt, Snr = -12, Message = message };

    /// <summary>One cycle's audio: seeded noise plus known messages at known positions (the true position, in the published dt convention).</summary>
    private static float[] Audio(uint seed, params (string Text, double FreqHz, double Dt)[] messages)
    {
        var x = XcSynth.Noise(seed, 1.0);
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
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => _q.Enqueue(formatter(state, exception));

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

    /// <summary>One scripted lean cycle: round-0 results, the later rounds' results, whether the native call returns a residual, and what the call "spends" of the budget.</summary>
    private sealed record Script(Ft8NativeResult[] Round0, Ft8NativeResult[] Later, bool Residual = true, TimeSpan Spend = default);

    /// <summary>A lean interop that replays <see cref="Script"/>s. The encoder is the real one, except for the texts in <see cref="BadTones"/> (out-of-range tones: the stage fails).</summary>
    private sealed class ScriptedLean : NonLeanInteropBase, IFt8NativeInterop
    {
        private readonly Queue<Script> _scripts = new();
        public ManualTimeProvider? Clock { get; init; }
        public HashSet<string> BadTones { get; init; } = [];
        public void Enqueue(Script s) => _scripts.Enqueue(s);

        public new LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request) => DecodeLeanCycle(pcm, request, null);

        public new LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
        {
            var s = _scripts.Dequeue();
            var results = s.Round0.Concat(s.Later).ToArray();
            var rounds = s.Round0.Select(_ => (byte)0).Concat(s.Later.Select(_ => (byte)1)).ToArray();
            var tiers = results.Select(_ => LeanTier.A).ToArray();
            onRound0?.Invoke(new LeanRound0(s.Round0, s.Round0.Select(_ => LeanTier.A).ToArray()));
            if (s.Spend > TimeSpan.Zero) Clock!.Advance(s.Spend);   // a stand-in for a slow cycle
            return new LeanCycleOutcome(results, LeanCycleStats.None()) { Tiers = tiers, Rounds = rounds, Residual = s.Residual && request.WantResidual ? (float[])pcm.Clone() : null };
        }

        public new LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
            => new([], LeanCycleStats.None());   // the extra round finds nothing: the stage's own batch is what is under test

        public int GetHashTableRejectCount() => 0;
        public int GetH12DisplayingCount() => 0;
        public int GetH12AmbiguousCount() => 0;
        public int GetH12DivergentCount() => 0;
        public int GetH12SuppressedCount() => 0;
        public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax) { }
        public (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(float[] pcm, int coarseFreqHz, float coarseTimeOffsetS) => (0f, 0f, 0f, 0, 0);
        public float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS) => new float[174];
        public (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm) => (new float[pcm.Length], new float[pcm.Length]);
        public (int ReturnCode, float[] Shat) SubfeasFitSignal(float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag) => (0, new float[180_000]);

        public byte[] EncodeMessage(string message)
        {
            if (BadTones.Contains(message)) { var bad = new byte[79]; Array.Fill(bad, (byte)9); return bad; }
            return Tones(message);
        }
    }

    private sealed record Published(int Batch, string Message, int FreqHz, int Snr, double Dt, int Path, OpenWSFZ.Abstractions.DecodePath DecodedBy = default, int? DecodeRound = null);

    private static Ft8Decoder Build(ScriptedLean io, bool xc, bool shadow = false, double threshold = TestThreshold, ILogger<Ft8Decoder>? log = null,
                                    TimeProvider? time = null, ICrossCyclePriorProbe? probe = null)
    {
        var d = new Ft8Decoder(new FakeClock(T0), log, interop: io, timeProvider: time ?? io.Clock ?? new ManualTimeProvider());
        d.SetCrossCyclePrior(xc);
        d.SetCrossCyclePriorShadow(shadow);
        d.SetCrossCyclePriorThreshold(threshold);
        d.CrossCyclePriorProbe = probe;
        return d;
    }

    private static async Task<List<Published>> Cycle(Ft8Decoder d, ScriptedLean io, DateTime start, float[] audio, string? band, Script script)
    {
        io.Enqueue(script);
        var got = new List<Published>();
        await d.DecodeStagedAsync(audio, start, band, (n, b) =>
        {
            got.AddRange(b.Select(r => new Published(n, r.Message, r.FreqHz, r.Snr, r.Dt, r.Path, r.DecodedBy, r.DecodeRound)));
            return Task.CompletedTask;
        });
        return got;
    }

    private static Script Round0(params Ft8NativeResult[] decodes) => new(decodes, []);

    private static int StoreCycleCount(Ft8Decoder d)
    {
        var store = typeof(Ft8Decoder).GetField("_crossCycleStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(d)!;
        return ((CrossCyclePriorStore)store).CycleCount;
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R11 (lean): OFF writes nothing (no store write, no log line, no stage batch) and every published row equals the ON run with T_E = +infinity")]
    public async Task Off_WritesNothing_AndRowsEqualOnWithInfiniteThreshold()
    {
        async Task<(List<Published> Rows, LineLog Log, Ft8Decoder D)> Run(bool xc)
        {
            var log = new LineLog();
            var io = new ScriptedLean();
            var d = Build(io, xc, shadow: xc, threshold: double.PositiveInfinity, log: log);
            var rows = new List<Published>();
            rows.AddRange(await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800))));
            rows.AddRange(await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100))));
            return (rows, log, d);
        }

        var off = await Run(false);
        var on = await Run(true);

        off.D.CrossCyclePriorStoreCount.Should().Be(0, "OFF: not one store write");
        off.Log.XcLines.Should().BeEmpty("OFF: no log line");
        off.Rows.Should().NotContain(p => p.Batch >= XcBatch, "OFF: no stage batch");
        off.Rows.Should().NotBeEmpty();
        on.D.CrossCyclePriorStoreCount.Should().BeGreaterThan(0, "ON writes the store (a control: the OFF assertion above can fail)");
        on.Log.XcLines.Should().HaveCount(2, "one line per staged cycle while ON");
        on.Rows.Should().Equal(off.Rows, "ON with T_E = +infinity publishes the rows OFF publishes: the stage adds nothing and changes no existing batch");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R1/R11 (lean): with the stage ON, a call without the staged callbacks (DecodeAsync) writes nothing: no store write, no line")]
    public async Task NonStagedEntry_NeverTouchesTheStore()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log);

        io.Enqueue(Round0(Msg(M)));
        await d.DecodeAsync(Audio(3), At(0), currentBand: null);

        d.CrossCyclePriorStoreCount.Should().Be(0, "the single-batch path never reads or writes the store");
        log.XcLines.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R5/R7 (lean): a message published 30 s earlier is found at its place on the residual and published as the stage's batch (3) with PathTemplate, its own position and a coherent SNR; batches 1 and 2 are untouched")]
    public async Task KnownMessage_FoundInsideWindow_PublishedAsTheStageBatch()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));

        var audio = Audio(2, (M, MFreq, MDt));
        var rows = await Cycle(d, io, At(30), audio, null, Round0(Msg(Other2, 2100)));

        var stage = rows.Where(p => p.Batch == XcBatch).ToList();
        stage.Should().ContainSingle();
        stage[0].Message.Should().Be(M);
        stage[0].Path.Should().Be(Ft8Decoder.PathTemplate).And.Be(3);
        stage[0].DecodedBy.Should().Be(OpenWSFZ.Abstractions.DecodePath.Template);   // PATH-LOG (FR-183): TEMPLATE, with no lean round
        stage[0].DecodeRound.Should().BeNull();
        stage[0].FreqHz.Should().Be(MFreq, "the argmax frequency, rounded to the published integer Hz");
        stage[0].Dt.Should().BeApproximately(MDt, 0.051, "the argmax dt, rounded to 0.1 s as every batch is");
        int expectedSnr = CrossCycleTemplateDetector.CoherentSnrDb(audio, MFreq, MDt - CrossCycleTemplateStage.PublishedMinusWsjtxDtS, Tones(M));
        stage[0].Snr.Should().BeInRange(expectedSnr - 1, expectedSnr + 1, "the managed cf_snr_db at the argmax (scale-free, so the cycle's RMS normalisation does not change it)");
        rows.Where(p => p.Batch < XcBatch).Select(p => p.Message).Should().Equal(new[] { Other2 }, "batches 1 and 2 hold what the native call decoded and nothing else");

        var line = log.LastXc;
        line.Should().Contain("outcome=ran");
        LineLog.Field(line, "priorsLive").Should().Be(2, "M and the decoy were published 30 s earlier");
        LineLog.Field(line, "testedLive").Should().Be(2);
        LineLog.Field(line, "detected").Should().Be(1);
        LineLog.Field(line, "published").Should().Be(1);
        line.Should().Contain("batch=3");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R5 (lean): the same prior is MISSED when its position is outside the window (12 Hz, or 0.4 s, away from where the message really is)")]
    public async Task KnownMessage_MissedOutsideWindow()
    {
        foreach (var (priorFreq, priorDt) in new[] { (MFreq + 12, MDt), (MFreq, MDt + 0.40f) })
        {
            var log = new LineLog();
            var io = new ScriptedLean();
            var d = Build(io, xc: true, log: log);
            await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M, priorFreq, priorDt), Msg(Other, 1800)));   // the prior was published at a different position than the true one

            var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

            rows.Should().NotContain(p => p.Batch == XcBatch, $"prior at {priorFreq} Hz / {priorDt} s: the message is outside the +-3 Hz x +-0.12 s window");
            LineLog.Field(log.LastXc, "detected").Should().Be(0);
            LineLog.Field(log.LastXc, "testedLive").Should().Be(2, "it was tested, and missed");
        }
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R4 (lean): a cycle whose native call returns no residual skips the stage, counted: outcome=skipped-no-residual, nothing tested or published")]
    public async Task NoResidual_SkipsAndCounts()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M)));

        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, new Script([], [], Residual: false));

        rows.Should().BeEmpty();
        var line = log.LastXc;
        line.Should().Contain("outcome=skipped-no-residual");
        LineLog.Field(line, "priorsLive").Should().Be(1);
        LineLog.Field(line, "testedLive").Should().Be(0);
        LineLog.Field(line, "published").Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R7/R8 (lean): the stage's batch is the last ordinary batch of the cycle (after batches 1 and 2), and only when non-empty (there is no late round under lean)")]
    public async Task StageBatch_IsLastOrdinaryBatch()
    {
        var io = new ScriptedLean();
        var d = Build(io, xc: true);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));

        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, new Script([Msg(Other2, 2100)], [Msg(OtherStation, 2400)]));

        rows.Select(p => p.Batch).Should().Equal(1, 2, XcBatch);
        rows.Last().Message.Should().Be(M);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R2 (lean): a stage-batch publish never enters the store (no chaining): the store holds exactly what batches 1 and 2 published")]
    public async Task StageBatch_NeverEntersTheStore()
    {
        var log = new LineLog();
        var probe = new RecordingProbe();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        d.CrossCyclePriorStoreCount.Should().Be(2);

        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        rows.Should().Contain(p => p.Batch == XcBatch && p.Message == M, "control: the stage DID publish M");
        d.CrossCyclePriorStoreCount.Should().Be(3, "2 from t0 and 1 (the decoy) from t0 + 30 s; the stage's M is not stored");

        // At t0 + 60, age 2 is the t0 + 30 cycle, which published only Other2 in batch 1; M is a prior only through t0's batch 1 (age 4). Were the stage's M stored, M would be at age 2.
        probe.Clear();
        await Cycle(d, io, At(60), Audio(3, (M, MFreq, MDt)), null, Round0(Msg(Other, 1800)));
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(3, "Other2 (age 2), and M and Other (age 4)");
        probe.Records.Select(r => r.AgeCycles).Should().Equal(new[] { 2, 4 }, "tested: Other2 (age 2) and M (age 4, from t0), never M at age 2; Other is excluded, this cycle decodes it itself");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R2/R3 (lean): priors count only at exactly -30, -60 and -90 s; a prior 45 s back, or beyond 90 s, is not live (the gap rule), and the ages the probe reports are 2, 4 and 6")]
    public async Task GapRule_OnlyExactAges_AndProbeAges()
    {
        var log = new LineLog();
        var probe = new RecordingProbe();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, threshold: double.PositiveInfinity, log: log, probe: probe);

        // t0, t0 + 30 and t0 + 60 each publish one distinct message, at three different places; t0 + 15 and t0 + 45 are missing (a gap of one cycle between each).
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg("Q1AAA Q1BBB JO33", 1000)));
        await Cycle(d, io, At(30), Audio(2), null, Round0(Msg("Q1CCC Q1DDD JO33", 1100)));
        await Cycle(d, io, At(60), Audio(3), null, Round0(Msg("Q1EEE Q1FFF JO33", 1200)));
        probe.Clear();

        await Cycle(d, io, At(90), Audio(4), null, Round0(Msg(Other, 1800)));
        probe.Records.Where(r => r.Kind == CrossCycleKind.Live).Select(r => r.AgeCycles).Should().Equal(2, 4, 6);
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(3);

        await Cycle(d, io, At(105), Audio(5), null, Round0(Msg(Other, 1800)));
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(0, "no cycle exists at exactly -30, -60 or -90 s of t0 + 105");

        probe.Clear();
        await Cycle(d, io, At(150), Audio(6), null, Round0(Msg(Other2, 2100)));
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(2, "t0 + 90 (its decoy) is exactly -60 s and t0 + 60 is exactly -90 s; t0 + 30 is 120 s back and has aged out of the 90 s the store keeps");
        probe.Records.Where(r => r.Kind == CrossCycleKind.Live).Select(r => r.AgeCycles).Should().Equal(4, 6);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R2 (lean): a band change clears the store; the same band, and null on both cycles, keep it")]
    public async Task BandChange_ClearsTheStore()
    {
        foreach (var (first, second, expectedPriors) in new (string?, string?, int)[] { ("20m", "20m", 1), (null, null, 1), ("20m", "40m", 0), ("20m", null, 0), (null, "20m", 0) })
        {
            var log = new LineLog();
            var io = new ScriptedLean();
            var d = Build(io, xc: true, threshold: double.PositiveInfinity, log: log);
            await Cycle(d, io, At(0), Audio(1), first, Round0(Msg(M)));

            await Cycle(d, io, At(30), Audio(2), second, Round0(Msg(Other, 1800)));

            LineLog.Field(log.LastXc, "priorsLive").Should().Be(expectedPriors, $"bands '{first}' then '{second}'");
        }
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R3 (lean): texts already published in batches 1 and 2 of the cycle, and hashed texts, are excluded and counted separately and never tested")]
    public async Task Exclusions_AlreadyDecoded_AndHashed_AreCounted()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log);
        const string Hashed = "<Q1AAA> Q1BBB RR73";
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800), Msg(Hashed, 2000)));
        d.CrossCyclePriorStoreCount.Should().Be(3, "control: the hashed text passed the plausibility filter and was stored");

        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(M), Msg(Other2, 2100)));   // round 0 decodes M itself this cycle

        var line = log.LastXc;
        LineLog.Field(line, "priorsLive").Should().Be(3);
        LineLog.Field(line, "excludedDecoded").Should().Be(1, "M is already published in batch 1 of this cycle");
        LineLog.Field(line, "excludedHashed").Should().Be(1);
        LineLog.Field(line, "testedLive").Should().Be(1, "only the decoy remains");
        rows.Should().NotContain(p => p.Batch == XcBatch);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R9 (lean): the shadow tests the opposite-parity priors (15, 45, 75 s) against this cycle's buffer, counts and logs its detections, and publishes nothing and stores nothing")]
    public async Task Shadow_CountsDetections_PublishesNothing_StoresNothing()
    {
        var log = new LineLog();
        var probe = new RecordingProbe();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, shadow: true, log: log, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M)));
        int storeBefore = d.CrossCyclePriorStoreCount;

        var rows = await Cycle(d, io, At(15), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        rows.Should().NotContain(p => p.Batch == XcBatch, "a shadow detection is never published");
        var line = log.LastXc;
        LineLog.Field(line, "priorsLive").Should().Be(0, "nothing is 30, 60 or 90 s back");
        LineLog.Field(line, "priorsShadow").Should().Be(1);
        LineLog.Field(line, "testedShadow").Should().Be(1);
        LineLog.Field(line, "shadowDetected").Should().Be(1);
        LineLog.Field(line, "detected").Should().Be(0);
        d.CrossCyclePriorStoreCount.Should().Be(storeBefore + 1, "only the decoy this cycle published in batch 1; the shadow detection is not stored");
        var rec = probe.Records.Should().ContainSingle(r => r.Kind == CrossCycleKind.Shadow).Subject;
        rec.AgeCycles.Should().Be(1);
        rec.SStar.Should().BeGreaterThan(TestThreshold);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R9 (lean): with the shadow flag OFF the shadow priors are not even counted; the shadow flag does nothing while the main flag is OFF")]
    public async Task ShadowOff_AndMainOff()
    {
        var log = new LineLog();
        var probe = new RecordingProbe();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, shadow: false, log: log, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M)));
        await Cycle(d, io, At(15), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));
        LineLog.Field(log.LastXc, "priorsShadow").Should().Be(0);
        LineLog.Field(log.LastXc, "testedShadow").Should().Be(0);
        probe.Records.Should().NotContain(r => r.Kind == CrossCycleKind.Shadow);

        var io2 = new ScriptedLean();
        var log2 = new LineLog();
        var d2 = Build(io2, xc: false, shadow: true, log: log2);
        await Cycle(d2, io2, At(0), Audio(1), null, Round0(Msg(M)));
        await Cycle(d2, io2, At(15), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));
        d2.CrossCyclePriorStoreCount.Should().Be(0);
        log2.XcLines.Should().BeEmpty("the shadow flag has no effect without the main flag");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R13 (lean): the sink gets one numbers-only record per tested template (kind, S_E*, age, offsets, stamp), a throwing sink loses no decode, and the record type holds no text")]
    public async Task Probe_NumbersOnly_OnePerTest_AndASinkThatThrowsCostsNothing()
    {
        var probe = new RecordingProbe { Throw = true };
        var io = new ScriptedLean();
        var d = Build(io, xc: true, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));

        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        rows.Should().Contain(p => p.Batch == XcBatch, "the sink threw on every call and the batch still went out");
        var records = probe.Records;
        records.Should().HaveCount(2, "one per tested template");
        records.Should().OnlyContain(r => r.Kind == CrossCycleKind.Live && r.AgeCycles == 2 && r.CycleStart == At(30));
        var hit = records.Single(r => r.SStar > TestThreshold);
        hit.OffsetHz.Should().BeApproximately(0.0, 1e-9);
        hit.OffsetS.Should().BeApproximately(0.0, 1e-9);
        records.Single(r => r.SStar <= TestThreshold).SStar.Should().BeGreaterThan(0.9, "the decoy is not in the audio: noise-level S_E*");

        typeof(CrossCycleTestRecord).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Select(p => p.PropertyType).Should().OnlyContain(t => t == typeof(double) || t == typeof(int) || t == typeof(DateTime) || t == typeof(CrossCycleKind) || t == typeof(bool),
                "numbers and flags only: no string, no array, no payload (HK-037, NFR-021)");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R10 (lean): the log line carries counts and numbers only: no message text, no callsign")]
    public async Task LogLine_HasNoTextOrCallsign()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, shadow: true, log: log);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        foreach (var line in log.XcLines)
        {
            line.Should().NotContain("Q1").And.NotContain("JO33").And.NotContain("FN20").And.NotContain("<");
            foreach (var name in new[] { "priorsLive", "priorsShadow", "excludedDecoded", "excludedHashed", "testedLive", "testedShadow", "detected", "shadowDetected", "abandoned", "published" })
                LineLog.Field(line, name);
            line.Should().MatchRegex(@"stageMs=\d+").And.MatchRegex(@"batch6PublishMs=-?\d+");
        }
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R8 (lean): templates stop STARTING at the cycle budget less the publish reserve: with the budget gone no template starts, all are counted abandoned and nothing is published")]
    public async Task Budget_Spent_NothingStarts_AllAbandoned()
    {
        var clock = new ManualTimeProvider();
        var log = new LineLog();
        var io = new ScriptedLean { Clock = clock };
        var d = Build(io, xc: true, log: log, time: clock);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)) with { Spend = TimeSpan.FromSeconds(13) });   // the native call "takes" the whole 13 s budget
        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)) with { Spend = TimeSpan.FromSeconds(13) });

        rows.Should().NotContain(p => p.Batch == XcBatch);
        var line = log.LastXc;
        LineLog.Field(line, "testedLive").Should().Be(0);
        LineLog.Field(line, "abandoned").Should().Be(2, "both templates were dropped, counted");
        LineLog.Field(line, "detected").Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R2 (lean): a message published in EACH ordinary batch (1 and 2) becomes a prior: the store holds both, and the next cycle sees two live priors")]
    public async Task EveryOrdinaryBatch_EntersTheStore()
    {
        const string A = "Q1AAA Q1BBB JO33", B = "Q1CCC Q1DDD JO33";
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, threshold: double.PositiveInfinity, log: log);

        var rows = await Cycle(d, io, At(0), Audio(1), null, new Script([Msg(A, 1000)], [Msg(B, 1300)]));

        rows.Select(b => b.Batch).Should().Equal(new[] { 1, 2 }, "control: both ordinary batches published, so each has something to store");
        d.CrossCyclePriorStoreCount.Should().Be(2, "one message from each of batches 1 and 2; the stage's batch is never stored");

        await Cycle(d, io, At(30), Audio(2), null, Round0());
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(2, "the two published 30 s earlier are the live priors");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R7 (lean): the published frequency is the argmax ROUNDED (1501.5 Hz is published as 1502, banker's rounding as the other rows), not truncated")]
    public async Task PublishedFrequency_IsRoundedArgmax()
    {
        var probe = new RecordingProbe();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M, MFreq), Msg(Other, 1800)));

        var rows = await Cycle(d, io, At(30), Audio(2, (M, 1501.5, MDt)), null, Round0(Msg(Other2, 2100)));

        probe.Records.Should().Contain(r => r.SStar > TestThreshold && Math.Abs(r.OffsetHz - 1.5) < 1e-9, "control: the argmax is at 1501.5 Hz, the half-Hz grid point of the signal");
        var stage = rows.Where(p => p.Batch == XcBatch).ToList();
        stage.Should().ContainSingle();
        stage[0].FreqHz.Should().Be(1502, "Math.Round(1501.5) is 1502 (to even); a cast truncates it to 1501");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R7 (lean): nothing detected means no stage callback at all (not an empty batch), whether or not templates were tested")]
    public async Task NothingDetected_NoStageCallback()
    {
        var log = new LineLog();
        var io = new ScriptedLean();
        var d = Build(io, xc: true, threshold: double.PositiveInfinity, log: log);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));

        var withPriors = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));
        LineLog.Field(log.LastXc, "testedLive").Should().BeGreaterThan(0, "control: templates were tested and (T_E = +infinity) none detected");
        withPriors.Select(b => b.Batch).Should().Equal(1);

        var noPriors = await Cycle(d, io, At(300), Audio(3), null, Round0(Msg(Other2, 2100)));
        LineLog.Field(log.LastXc, "priorsLive").Should().Be(0, "control: no prior at all");
        noPriors.Select(b => b.Batch).Should().Equal(1);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R8 (lean): templates stop STARTING at the 13 s budget less the 250 ms publish reserve (12.9 s spent: none starts; 12.7 s: both do), and the sink gets a record only for a template that was tested")]
    public async Task Budget_StopsAtBudgetLessReserve_AndProbeSeesOnlyTested()
    {
        foreach (var (spentSeconds, expectedTested) in new[] { (12.9, 0), (12.7, 2) })
        {
            var clock = new ManualTimeProvider();
            var log = new LineLog();
            var probe = new RecordingProbe();
            var io = new ScriptedLean { Clock = clock };
            var d = Build(io, xc: true, log: log, time: clock, probe: probe);
            await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
            probe.Clear();

            await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)) with { Spend = TimeSpan.FromSeconds(spentSeconds) });

            var line = log.LastXc;
            LineLog.Field(line, "testedLive").Should().Be(expectedTested, $"{spentSeconds} s spent of the 13 s budget");
            LineLog.Field(line, "abandoned").Should().Be(2 - expectedTested);
            probe.Records.Should().HaveCount(expectedTested, "one record per TESTED template; an abandoned one has no S_E* to report");
        }
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R9 (lean): when the live stage fails the shadow does not run: no shadow tests, no shadow counts, no shadow records")]
    public async Task LiveStageFailed_ShadowDoesNotRun()
    {
        const string Bad = "Q1BAD Q1TON JO33";
        var log = new LineLog();
        var probe = new RecordingProbe();
        var io = new ScriptedLean { BadTones = [Bad] };
        var d = Build(io, xc: true, shadow: true, log: log, probe: probe);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(Bad, 1000)));
        await Cycle(d, io, At(15), Audio(2), null, Round0(Msg(M, MFreq)));

        await Cycle(d, io, At(30), Audio(3, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        var line = log.LastXc;
        line.Should().Contain("outcome=failed", "control: the live template (out-of-range tones) made the stage fail");
        LineLog.Field(line, "priorsShadow").Should().Be(1, "control: a shadow prior was there to be tested");
        LineLog.Field(line, "testedShadow").Should().Be(0);
        LineLog.Field(line, "shadowDetected").Should().Be(0);
        probe.Records.Should().NotContain(r => r.Kind == CrossCycleKind.Shadow);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R11 (lean): with the setting OFF the store holds no cycle entry at all (CycleCount 0, not only TotalCount 0), and with it ON the same run opens one")]
    public async Task Off_OpensNoCycleEntry()
    {
        foreach (var (xc, expectedCycles) in new[] { (false, 0), (true, 2) })
        {
            var io = new ScriptedLean();
            var d = Build(io, xc);
            await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M)));
            await Cycle(d, io, At(30), Audio(2), null, Round0(Msg(Other2, 2100)));

            StoreCycleCount(d).Should().Be(expectedCycles, xc ? "ON: one entry per staged cycle" : "OFF: BeginCycle is never called");
        }
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R15 (lean): a station whose NEXT message differs sits at the prior's exact position: the old template clears T_E but is NOT published with T_P at 1.9, and IS published with T_P at 0.0")]
    public async Task Stale_NextMessage_IsGatedByTp_AndPassesWithoutIt()
    {
        async Task<(List<Published> Rows, LineLog Log, RecordingProbe Probe)> Go(double tp)
        {
            var log = new LineLog(); var probe = new RecordingProbe(); var io = new ScriptedLean();
            var d = Build(io, xc: true, threshold: StaleTestThreshold, log: log, probe: probe);
            d.SetCrossCyclePriorParityThreshold(tp);
            await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
            var rows = await Cycle(d, io, At(30), Audio(2, (NextRr73, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));
            return (rows, log, probe);
        }

        var gated = await Go(SaneTp);
        gated.Rows.Should().NotContain(p => p.Batch == XcBatch, "the stale template fails the parity gate");
        LineLog.Field(gated.Log.LastXc, "parityRejected").Should().Be(1);
        LineLog.Field(gated.Log.LastXc, "detected").Should().Be(0);
        LineLog.Field(gated.Log.LastXc, "vetoedColocated").Should().Be(0);
        var rec = gated.Probe.Records.Single(r => r.SStar > StaleTestThreshold);
        rec.SP.Should().BeLessThan(SaneTp, "S_P of the stale template is low; S_E* is high");

        var open = await Go(0.0);
        open.Rows.Should().Contain(p => p.Batch == XcBatch && p.Message == M, "with T_P = 0.0 nothing is gated: the stale template is published (the control that lets the test above fail)");
        LineLog.Field(open.Log.LastXc, "parityRejected").Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R15 (lean): the SAME message repeated at the prior's position is published at T_P 1.9, with S_P near S_E*")]
    public async Task Repeat_PassesTp()
    {
        var probe = new RecordingProbe(); var io = new ScriptedLean(); var log = new LineLog();
        var d = Build(io, xc: true, threshold: StaleTestThreshold, log: log, probe: probe);
        d.SetCrossCyclePriorParityThreshold(SaneTp);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        rows.Should().Contain(p => p.Batch == XcBatch && p.Message == M);
        LineLog.Field(log.LastXc, "parityRejected").Should().Be(0);
        var rec = probe.Records.Single(r => r.SStar > StaleTestThreshold);
        rec.SP.Should().BeGreaterThan(SaneTp).And.BeApproximately(rec.SStar, 0.5);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14 (lean): a batch 1 or 2 decode of cycle t with a DIFFERENT text next to the detection vetoes it (counted vetoed-colocated, live); with the veto off the template is published and the sink still says it would have been vetoed")]
    public async Task DifferentTextDecode_InTheWindow_Vetoes()
    {
        async Task<(List<Published> Rows, LineLog Log, RecordingProbe Probe)> Go(bool veto)
        {
            var log = new LineLog(); var probe = new RecordingProbe(); var io = new ScriptedLean();
            var d = Build(io, xc: true, log: log, probe: probe);
            d.SetCrossCyclePriorColocationVeto(veto);
            await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
            // Cycle t: M's signal is at its place, and round 0 decodes ANOTHER message 1 Hz and 0.05 s away from it.
            var rows = await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(OtherStation, MFreq + 1, MDt + 0.05f)));
            return (rows, log, probe);
        }

        var vetoed = await Go(true);
        vetoed.Rows.Should().NotContain(p => p.Batch == XcBatch);
        LineLog.Field(vetoed.Log.LastXc, "vetoedColocated").Should().Be(1);
        LineLog.Field(vetoed.Log.LastXc, "shadowVetoedColocated").Should().Be(0, "no shadow in this run: counted separately");
        LineLog.Field(vetoed.Log.LastXc, "detected").Should().Be(0);
        LineLog.Field(vetoed.Log.LastXc, "published").Should().Be(0);
        vetoed.Probe.Records.Single(r => r.SStar > TestThreshold).Vetoed.Should().BeTrue();

        var off = await Go(false);
        off.Rows.Should().Contain(p => p.Batch == XcBatch && p.Message == M, "veto OFF: counted in the sink, not applied");
        LineLog.Field(off.Log.LastXc, "vetoedColocated").Should().Be(0, "the log counts APPLIED vetoes");
        off.Log.LastXc.Should().Contain("veto=False");
        off.Probe.Records.Single(r => r.SStar > TestThreshold).Vetoed.Should().BeTrue("the flag is R14's verdict whether or not it is applied");
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14 (lean): a decode with the SAME text is not a veto (the 'already decoded' exclusion applies first: the template is not even tested), and a decode far from the argmax is not a veto")]
    public async Task SameTextOrFarDecode_DoesNotVeto()
    {
        var log = new LineLog(); var io = new ScriptedLean();
        var d = Build(io, xc: true, log: log);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(M)));
        LineLog.Field(log.LastXc, "excludedDecoded").Should().Be(1);
        LineLog.Field(log.LastXc, "testedLive").Should().Be(1, "only the decoy is tested");
        LineLog.Field(log.LastXc, "vetoedColocated").Should().Be(0);

        var io2 = new ScriptedLean(); var log2 = new LineLog();
        var d2 = Build(io2, xc: true, log: log2);
        await Cycle(d2, io2, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        var rows = await Cycle(d2, io2, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(OtherStation, MFreq + 40, MDt)));
        rows.Should().Contain(p => p.Batch == XcBatch, "a different text 40 Hz away does not veto");
        LineLog.Field(log2.LastXc, "vetoedColocated").Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R14/R15 (lean, shadow): the shadow is parity-gated and vetoed like the live stage, and its counts are separate from the live ones")]
    public async Task Shadow_IsGatedAndVetoedLikeLive_WithSeparateCounts()
    {
        var logP = new LineLog(); var ioP = new ScriptedLean();
        var dP = Build(ioP, xc: true, shadow: true, threshold: StaleTestThreshold, log: logP);
        dP.SetCrossCyclePriorParityThreshold(SaneTp);
        await Cycle(dP, ioP, At(0), Audio(1), null, Round0(Msg(M)));
        await Cycle(dP, ioP, At(15), Audio(2, (NextRr73, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));
        LineLog.Field(logP.LastXc, "shadowParityRejected").Should().Be(1);
        LineLog.Field(logP.LastXc, "shadowDetected").Should().Be(0);
        LineLog.Field(logP.LastXc, "parityRejected").Should().Be(0, "no live prior this cycle: the counts are separate");

        var logV = new LineLog(); var ioV = new ScriptedLean();
        var dV = Build(ioV, xc: true, shadow: true, log: logV);
        await Cycle(dV, ioV, At(0), Audio(1), null, Round0(Msg(M)));
        await Cycle(dV, ioV, At(15), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(OtherStation, MFreq, MDt)));
        LineLog.Field(logV.LastXc, "shadowVetoedColocated").Should().Be(1);
        LineLog.Field(logV.LastXc, "shadowDetected").Should().Be(0);
        LineLog.Field(logV.LastXc, "vetoedColocated").Should().Be(0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R13 (lean): the sink record carries S_P, the prior's own position (Hz, dt in our convention) and batch, and a vetoed flag; one per tested template; numbers and flags only, no text")]
    public async Task Probe_CarriesSP_PriorPosition_Batch_AndVetoed()
    {
        var probe = new RecordingProbe(); var io = new ScriptedLean();
        var d = Build(io, xc: true, probe: probe);
        // M is published in batch 1 of cycle 0 (position 1500 / 0.30); Other by the later rounds, batch 2 (1800 / 0.30).
        await Cycle(d, io, At(0), Audio(1), null, new Script([Msg(M)], [Msg(Other, 1800)]));
        probe.Clear();
        await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(OtherStation, MFreq + 1, MDt)));

        var recs = probe.Records;
        recs.Should().HaveCount(2);
        var hit = recs.Single(r => r.SStar > TestThreshold);
        hit.PriorFreqHz.Should().Be(MFreq);
        hit.PriorDt.Should().BeApproximately(MDt, 1e-6, "the prior's dt in OUR convention (as published), not WSJT-X's");
        hit.PriorBatch.Should().Be(1);
        hit.SP.Should().BeGreaterThan(5.0);
        hit.Vetoed.Should().BeTrue();
        var miss = recs.Single(r => r.SStar <= TestThreshold);
        miss.PriorFreqHz.Should().Be(1800);
        miss.PriorBatch.Should().Be(2, "the decoy was published by the later rounds, batch 2");
        miss.Vetoed.Should().BeFalse("nothing decoded near 1800 Hz");
        miss.SP.Should().BeGreaterThan(0.0);
    }

    [Fact(DisplayName = "FR-105: XC-BUILD R10 (lean): the log line carries the veto and parity counts (live and shadow), the veto state and T_P, still counts and numbers only")]
    public async Task LogLine_HasTheVetoAndParityCounts_AndNoText()
    {
        var log = new LineLog(); var io = new ScriptedLean();
        var d = Build(io, xc: true, shadow: true, log: log);
        d.SetCrossCyclePriorParityThreshold(1.25);
        await Cycle(d, io, At(0), Audio(1), null, Round0(Msg(M), Msg(Other, 1800)));
        await Cycle(d, io, At(30), Audio(2, (M, MFreq, MDt)), null, Round0(Msg(Other2, 2100)));

        foreach (var line in log.XcLines)
        {
            foreach (var name in new[] { "vetoedColocated", "shadowVetoedColocated", "parityRejected", "shadowParityRejected" })
                LineLog.Field(line, name);
            line.Should().Contain("veto=True").And.Contain("parityThreshold=1.25");
            line.Should().NotContain("Q1").And.NotContain("JO33").And.NotContain("<");
        }
    }
}
