using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// QSO-AP (FR-108), the managed side in <c>DecodeLeanAsync</c>, against a scripted lean interop: the constraints the QSO services set (<c>IApConstraintSink</c>) reach the lean call and
/// the XC round of the SAME cycle, read ONCE per cycle (a change during the cycle does not reach its XC round); <c>null</c> (and a callsign that did not pack) clears them; the QSO tier
/// maps to <see cref="ApKind.Qso"/> at both mapping sites (the cycle's rows and the XC round's rows) and the CQ tier still maps to <see cref="ApKind.Cq"/>; the <c>lean:</c> line carries the
/// QSO-AP counts only on an armed cycle (the cycle's and the XC round's together) and never a callsign. Synthetic Q-prefix content only (NFR-021). No delay anywhere (TESTING_STRATEGY section 11).
/// </summary>
public sealed class LeanEngineQsoApManagedTests
{
    private static readonly DateTime T0 = new(2026, 11, 28, 12, 0, 0, DateTimeKind.Utc);
    private static DateTime At(int seconds) => T0.AddSeconds(seconds);

    private const string MyCall = "Q1ABC", HisCall = "Q2XYZ";
    private const string M = "Q1GHI Q1JKL JO33";            // repeats: the cross-cycle detection
    private const string Other = "Q1MNO Q1PQR FN20";
    private const string Reply = "Q1ABC Q2XYZ -15";           // what QSO-AP finds
    private const string Fresh = "Q1AAA Q1BBB RR73";          // what the XC round finds
    private const string CqRow = "CQ Q1DEF JO22";
    private const int MFreq = 1500;
    private const float MDt = 0.30f;
    private const double TestThreshold = 4.0;

    private static byte[] Tones(string message)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones;
    }

    private static Ft8NativeResult Msg(string message, int freqHz = MFreq, float dt = MDt)
        => new() { FreqHz = freqHz, Dt = dt, Snr = -12, Message = message };

    private static float[] Audio(uint seed, params (string Text, double FreqHz, double Dt)[] messages)
    {
        var x = XcSynth.Noise(seed, 1.0);
        foreach (var m in messages) XcSynth.AddMessage(x, Tones(m.Text), m.FreqHz, m.Dt - CrossCycleTemplateStage.PublishedMinusWsjtxDtS, 0.5);
        return XcSynth.ToFloat(x);
    }

    private static Ft8ApConstraints Armed() => new(Ft8CallsignPacker.Pack28(MyCall), Ft8CallsignPacker.Pack28(HisCall));

    private sealed record XcCall(LeanCycleParams Request);

    /// <summary>A scripted lean interop: per cycle the results (with tiers) and stats; per XC round the results (with tiers) and stats. Every classic member throws.</summary>
    private sealed class ScriptedLean : IFt8NativeInterop
    {
        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request) => throw new NotSupportedException("Not modelled by this fake.");
        public void LeanShutdown() { }
        private readonly Queue<(Ft8NativeResult[] Round0, byte[] Tiers, LeanCycleStats Stats)> _cycles = new();
        public List<LeanCycleParams> Requests { get; } = [];
        public List<XcCall> XcCalls { get; } = [];
        public Ft8NativeResult[] XcResults { get; set; } = [];
        public byte[] XcTiers { get; set; } = [];
        public LeanCycleStats XcStats { get; set; } = LeanCycleStats.None();
        /// <summary>Runs inside the native call of every cycle (what the QSO services could do while a cycle decodes).</summary>
        public Action<int>? DuringCycle { get; set; }
        public void Enqueue(Ft8NativeResult[] round0, byte[]? tiers = null, LeanCycleStats? stats = null)
            => _cycles.Enqueue((round0, tiers ?? round0.Select(_ => LeanTier.A).ToArray(), stats ?? LeanCycleStats.None()));

        public LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
        {
            Requests.Add(request);
            DuringCycle?.Invoke(Requests.Count);
            var s = _cycles.Dequeue();
            onRound0?.Invoke(new LeanRound0(s.Round0, s.Tiers));
            return new LeanCycleOutcome(s.Round0, s.Stats) { Tiers = s.Tiers, Rounds = s.Round0.Select(_ => (byte)0).ToArray(), Residual = request.WantResidual ? (float[])pcm.Clone() : null };
        }

        public LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
        {
            XcCalls.Add(new XcCall(request));
            return new LeanCycleOutcome(XcResults, XcStats)
            {
                Tiers = XcTiers.Length == XcResults.Length ? XcTiers : XcResults.Select(_ => LeanTier.A).ToArray(),
                Rounds = XcResults.Select(_ => (byte)LeanProbe.XcRound).ToArray(),
            };
        }

        private static T Classic<T>() => throw new InvalidOperationException("the classic path was entered");
        public int MaxDecodePasses => Classic<int>();
        public Ft8NativeResult[] DecodeAll(float[] pcm) => Classic<Ft8NativeResult[]>();
        public int[] GetLastPassCounts(int maxPasses) => Classic<int[]>();
        public int[] GetLastCandidateCounts(int maxPasses) => Classic<int[]>();
        public float GetLastNoiseFloorDb() => Classic<float>();
        public int GetHashTableRejectCount() => Classic<int>();
        public int GetH12DisplayingCount() => Classic<int>();
        public int GetH12AmbiguousCount() => Classic<int>();
        public int GetH12DivergentCount() => Classic<int>();
        public int GetH12SuppressedCount() => Classic<int>();
        public (float[] MeanAbs, float[] PrenormVariance, int[] FailCount) GetLastLlrStats(int maxPasses) => Classic<(float[], float[], int[])>();
        public void SetApBits(byte[] mycallBits, byte[] hiscallBits) => Classic<int>();
        public void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax) { }
        public (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(float[] pcm, int coarseFreqHz, float coarseTimeOffsetS) => Classic<(float, float, float, int, int)>();
        public float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS) => Classic<float[]>();
        public (float[] SignalDb, float[] LocalNoiseDb) GetLastSnrTerms(int maxDecoded) => Classic<(float[], float[])>();
        public byte[] EncodeMessage(string message) => Tones(message);   // the template stage's only native call
        public (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm) => Classic<(float[], float[])>();
        public (int ReturnCode, float[] Shat) SubfeasFitSignal(float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag) => Classic<(int, float[])>();
    }

    private sealed class LineLog : ILogger<Ft8Decoder>
    {
        private readonly ConcurrentQueue<string> _q = new();
        public List<string> Lines => _q.ToList();
        public string LastLean => Lines.Last(l => l.Contains("lean:"));
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) => _q.Enqueue(formatter(state, exception));
    }

    private sealed record Published(int Batch, string Message, ApKind Kind);

    private static Ft8Decoder Build(ScriptedLean io, ILogger<Ft8Decoder>? log = null)
    {
        var d = new Ft8Decoder(new FakeClock(T0), log, interop: io);
        d.SetEngine(DecoderEngine.Lean);
        d.SetCrossCyclePrior(true);
        d.SetCrossCyclePriorThreshold(TestThreshold);
        return d;
    }

    private static async Task<List<Published>> Cycle(Ft8Decoder d, DateTime start, float[] audio)
    {
        var got = new List<Published>();
        await d.DecodeStagedAsync(audio, start, null, (n, b) =>
        {
            got.AddRange(b.Select(r => new Published(n, r.Message, r.ApKind)));
            return Task.CompletedTask;
        });
        return got;
    }

    /// <summary>Cycle 1 publishes M (a prior); cycle 2, 30 s later, has M's signal, so the stage detects it and the XC round runs. Returns cycle 2's rows.</summary>
    private static async Task<List<Published>> TwoCycles(ScriptedLean io, Ft8Decoder d, Ft8NativeResult[]? cycle2 = null, byte[]? cycle2Tiers = null, LeanCycleStats? cycle2Stats = null)
    {
        io.Enqueue([Msg(M), Msg(Other, 1800)]);
        await Cycle(d, At(0), Audio(1));
        io.Enqueue(cycle2 ?? [Msg(Other, 1800)], cycle2Tiers, cycle2Stats);
        return await Cycle(d, At(30), Audio(2, (M, MFreq, MDt)));
    }

    // ── test (f): the constraints reach the lean call and the XC round ───────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (f): constraints set on the decoder reach the lean call and the XC round of the cycle (Pack28's four bytes each); null clears them, an empty pair is off")]
    public async Task Constraints_ReachTheLeanCallAndTheXcRound_AndNullClearsThem()
    {
        byte[] my = Ft8CallsignPacker.Pack28(MyCall), his = Ft8CallsignPacker.Pack28(HisCall);

        var io = new ScriptedLean { XcResults = [Msg(Fresh, 1900)] };
        var d = Build(io);
        d.SetApConstraints(new Ft8ApConstraints(my, his));
        await TwoCycles(io, d);
        io.XcCalls.Should().ContainSingle("control: the stage detected M, so the round was issued");
        io.Requests.Should().HaveCount(2);
        foreach (var request in io.Requests.Append(io.XcCalls[0].Request))
        {
            request.QsoAp.Should().BeTrue();
            request.QsoApMycall.Should().Equal(my);
            request.QsoApHiscall.Should().Equal(his);
        }

        // Cleared: the next two cycles (and their rounds) carry nothing.
        d.SetApConstraints(null);
        io.Requests.Clear(); io.XcCalls.Clear();
        io.Enqueue([Msg(M)]);
        await Cycle(d, At(60), Audio(3));
        io.Enqueue([Msg(Other, 1800)]);
        await Cycle(d, At(90), Audio(4, (M, MFreq, MDt)));
        io.Requests.Should().HaveCount(2);
        io.XcCalls.Should().ContainSingle();
        foreach (var request in io.Requests.Append(io.XcCalls[0].Request))
        {
            request.QsoAp.Should().BeFalse();
            request.QsoApMycall.Should().BeNull();
            request.QsoApHiscall.Should().BeNull();
        }

        // A pair whose callsign did not pack (the services leave AP off then; an empty array is the same thing here) is off too.
        io.Requests.Clear();
        d.SetApConstraints(new Ft8ApConstraints(my, []));
        io.Enqueue([]);
        await Cycle(d, At(120), Audio(5));
        io.Requests.Single().QsoAp.Should().BeFalse();
    }

    [Fact(DisplayName = "QSO-AP test (f): the constraints are read ONCE per cycle: a change while the cycle decodes does not reach that cycle's XC round, and is seen by the next cycle")]
    public async Task Constraints_AreReadOncePerCycle()
    {
        byte[] my = Ft8CallsignPacker.Pack28(MyCall), his = Ft8CallsignPacker.Pack28(HisCall);
        var io = new ScriptedLean { XcResults = [Msg(Fresh, 1900)] };
        var d = Build(io);
        d.SetApConstraints(new Ft8ApConstraints(my, his));
        io.DuringCycle = n => { if (n == 2) d.SetApConstraints(null); };   // the QSO service returns to Idle while cycle 2 decodes

        await TwoCycles(io, d);
        io.XcCalls.Should().ContainSingle();
        io.Requests[1].QsoAp.Should().BeTrue("cycle 2 read the constraints before the change");
        io.XcCalls[0].Request.QsoAp.Should().BeTrue("the XC round of cycle 2 uses the SAME snapshot, not a second read");
        io.XcCalls[0].Request.QsoApMycall.Should().Equal(my);

        io.DuringCycle = null;
        io.Enqueue([]);
        await Cycle(d, At(60), Audio(3));
        io.Requests[2].QsoAp.Should().BeFalse("the next cycle sees the cleared constraints");
    }

    // ── test (f): the tier and the tag ───────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (f): LeanTier.Qso maps to ApKind.Qso (and CqAp to Cq, the others to None), in the cycle's rows and in the XC round's rows")]
    public async Task QsoTier_MapsToApKindQso_AtBothSites()
    {
        LeanTier.ToApKind(LeanTier.Qso).Should().Be(ApKind.Qso);
        LeanTier.ToApKind(LeanTier.CqAp).Should().Be(ApKind.Cq);
        LeanTier.ToApKind(LeanTier.A).Should().Be(ApKind.None);
        LeanTier.ToApKind(LeanTier.B).Should().Be(ApKind.None);
        ((int)ApKind.None, (int)ApKind.Cq, (int)ApKind.Qso).Should().Be((0, 1, 2), "the numbers are the native <-> managed contract: None and Cq are unchanged");
        (LeanTier.A, LeanTier.B, LeanTier.CqAp, LeanTier.Qso).Should().Be(((byte)0, (byte)1, (byte)2, (byte)3));

        var io = new ScriptedLean { XcResults = [Msg(Fresh, 1900)], XcTiers = [LeanTier.Qso] };
        var d = Build(io);
        d.SetApConstraints(Armed());
        var rows = await TwoCycles(io, d, cycle2: [Msg(Reply, 1200), Msg(CqRow, 1700), Msg(Other, 1800)], cycle2Tiers: [LeanTier.Qso, LeanTier.CqAp, LeanTier.A]);

        rows.Single(r => r.Message == Reply).Kind.Should().Be(ApKind.Qso, "the cycle's QSO-AP row");
        rows.Single(r => r.Message == CqRow).Kind.Should().Be(ApKind.Cq, "a CQ-AP row is still tagged Cq");
        rows.Single(r => r.Message == Other).Kind.Should().Be(ApKind.None);
        rows.Single(r => r.Message == Fresh).Kind.Should().Be(ApKind.Qso, "the XC round's QSO-AP row is tagged at the second mapping site");
    }

    // ── the log line ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP: the lean line carries 'qso-ap attempts=N decodes=M mismatch=K' (the cycle's and the XC round's counts together) on an armed cycle only, and never a callsign")]
    public async Task LeanLine_CarriesQsoApCounts_OnlyWhenArmed_AndNoCallsign()
    {
        var cycleStats = LeanCycleStats.None() with { QsoApAttempts = 5, QsoApDecodes = 1, QsoApMismatch = 1 };
        var xcStats    = LeanCycleStats.None() with { QsoApAttempts = 2, QsoApDecodes = 1, QsoApMismatch = 0 };

        var armedLog = new LineLog();
        var io = new ScriptedLean { XcResults = [Msg(Fresh, 1900)], XcTiers = [LeanTier.Qso], XcStats = xcStats };
        var d = Build(io, armedLog);
        d.SetApConstraints(Armed());
        await TwoCycles(io, d, cycle2: [Msg(Reply, 1200)], cycle2Tiers: [LeanTier.Qso], cycle2Stats: cycleStats);
        armedLog.LastLean.Should().Contain(" qso-ap attempts=7 decodes=2 mismatch=1");
        foreach (string line in armedLog.Lines)
            line.Should().NotContain(MyCall).And.NotContain(HisCall, "counts only, never a callsign (HK-037 / NFR-021)");

        var plainLog = new LineLog();
        var io2 = new ScriptedLean { XcResults = [Msg(Fresh, 1900)], XcStats = xcStats };
        var d2 = Build(io2, plainLog);
        await TwoCycles(io2, d2, cycle2: [Msg(Other, 1800)], cycle2Stats: cycleStats);
        plainLog.LastLean.Should().NotContain("qso-ap", "an unarmed cycle's line is unchanged");
    }
}
