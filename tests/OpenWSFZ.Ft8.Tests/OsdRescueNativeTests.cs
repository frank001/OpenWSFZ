using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-RESCUE (FR-170..FR-172, #347), against the REAL native library. Synthetic Q-prefix content only (NFR-021; the junk words the rescue can invent are only ever
/// counted or refused, never written out); seeded noise; no delay anywhere (TESTING_STRATEGY section 11).
/// <para>
/// The constructed cycle: one FT8 frame of <c>CQ Q1ABC JO22</c> whose data symbols 6, 8, 10, ... (20 of them, none at the start, so START-CUT cannot help) are silent, at
/// -12 dB in 2500 Hz. Tier A, the retry and (with tier B) the whole cycle fail on it; the rescue finds the message and, at another candidate, one junk word. The outcome was
/// the same for the true message at -8 to -14 dB and for 18 to 24 silent symbols. Tier B is off (<c>effort = fast</c>) as in the START-CUT tests.
/// </para>
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class OsdRescueNativeTests : IDisposable
{
    private const string Message = "CQ Q1ABC JO22";
    private const float  Amplitude = 0.1f;
    private const int    StartSample = 6_000;
    private const int    SamplesPerSymbol = 1_920;
    private const double SnrDb = -12.0;
    private const int    SilentSymbols = 20;

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    private static int[] Symbols(string message)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones.Select(t => (int)t).ToArray();
    }

    /// <summary>A frame at <paramref name="hz"/>; with <paramref name="damaged"/> some data symbols are silent.</summary>
    private static float[] Frame(double hz, bool damaged, string message = Message)
    {
        float[] frame = TestFt8Encoder.SymbolsToPcm(Symbols(message), hz, StartSample, Amplitude);
        if (damaged)
        {
            int[] data = Enumerable.Range(7, 29).Concat(Enumerable.Range(43, 29)).ToArray();
            foreach (int s in data.Skip(6).Where((_, i) => i % 2 == 0).Take(SilentSymbols))
                Array.Clear(frame, StartSample + s * SamplesPerSymbol, SamplesPerSymbol);
        }
        return frame;
    }

    private static float[] Noisy(double snrDb, params float[][] frames)
    {
        var pcm = new float[180_000];
        foreach (float[] frame in frames)
            for (int i = 0; i < pcm.Length; i++) pcm[i] += frame[i];
        double sigma = Math.Sqrt((Amplitude * Amplitude / 2.0) / Math.Pow(10.0, snrDb / 10.0) * (6000.0 / 2500.0));
        var rng = new Random(1);
        for (int i = 0; i < pcm.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, 0.20f);
    }

    internal static float[] DamagedCycle() => Noisy(SnrDb, Frame(1500.0, damaged: true));

    internal static float[] IntactCycle() => Noisy(SnrDb, Frame(1500.0, damaged: false));

    private static LeanCycleOutcome Lean(float[] pcm, bool osd, int threads = 2, int? budgetMs = null)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, BudgetMs: budgetMs, NoTierB: true, StartRetry: true, OsdRescue: osd));

    private static IEnumerable<(Ft8NativeResult R, byte Tier, byte Round)> Rows(LeanCycleOutcome o)
        => o.Results.Select((r, i) => (r, o.Tiers[i], o.Rounds[i]));

    private static string Serialise(IEnumerable<(Ft8NativeResult R, byte Tier, byte Round)> rows)
        => string.Join("\n", rows.Select(x => $"{x.R.FreqHz}|{BitConverter.SingleToInt32Bits(x.R.Dt):X8}|{x.R.Snr}|{x.R.Message}|{x.Tier}|{x.Round}"));

    private static IEnumerable<string> Messages(LeanCycleOutcome o, byte tier)
        => Rows(o).Where(x => x.Tier == tier).Select(x => x.R.Message.TrimEnd());

    [Fact(DisplayName = "FR-170: a signal that no tier decodes is found by the rescue with the flag on, as tier OSD, at any thread count; the flag off publishes nothing")]
    public void DamagedSignal_IsFoundOnlyWithTheRescue()
    {
        float[] pcm = DamagedCycle();
        var off = Lean(pcm, osd: false);
        off.Stats.Error.Should().Be(LeanCycleStats.Ok);
        off.Results.Should().BeEmpty();
        off.Stats.OsdAttempts.Should().Be(0);

        var on = Lean(pcm, osd: true);
        on.Stats.Error.Should().Be(LeanCycleStats.Ok);
        Messages(on, LeanTier.Osd).Should().Contain(Message);
        on.Results.Should().HaveCount(on.Stats.OsdRows);
        on.Rounds.Should().OnlyContain(r => r == 0);
        on.Stats.OsdCrcValid.Should().BeGreaterThanOrEqualTo(on.Stats.OsdRows);
        on.Stats.OsdAttempts.Should().BeGreaterThanOrEqualTo(on.Stats.OsdCrcValid);

        foreach (int threads in new[] { 1, 4 })
            Serialise(Rows(Lean(pcm, osd: true, threads))).Should().Be(Serialise(Rows(on)));
    }

    [Fact(DisplayName = "FR-170: flag off leaves the published rows as they are with the flag on less the rescue rows (intact, damaged and both together)")]
    public void FlagOn_AddsOnlyRescueRows()
    {
        float[][] cycles = [IntactCycle(), DamagedCycle(), Noisy(SnrDb, Frame(1000.0, damaged: false, "CQ Q2DEF JO22"), Frame(2000.0, damaged: true))];
        foreach (float[] pcm in cycles)
        {
            var off = Lean(pcm, osd: false);
            var on = Lean(pcm, osd: true);
            Serialise(Rows(on).Where(x => x.Tier != LeanTier.Osd)).Should().Be(Serialise(Rows(off)));
        }
    }

    [Fact(DisplayName = "FR-171: an OSD word whose payload another tier decoded in the cycle is dropped")]
    public void SamePayloadAsAnotherTier_IsDropped()
    {
        float[] pcm = Noisy(SnrDb, Frame(1000.0, damaged: false), Frame(2000.0, damaged: true));
        var on = Lean(pcm, osd: true);

        Messages(on, LeanTier.A).Should().Equal(Message);
        Messages(on, LeanTier.Osd).Should().NotContain(Message);
        on.Stats.OsdCrcValid.Should().BeGreaterThan(0, "otherwise the damaged copy proves nothing");
    }

    [Fact(DisplayName = "FR-171: the rescue writes nothing: the callsign table state after a cycle is byte for byte the state the flag-off cycle leaves")]
    public void Rescue_LeavesTheHashStateAlone()
    {
        float[] pcm = DamagedCycle();
        var saved = new byte[Ft8LibInterop.HashStateSize()];
        var afterOff = new byte[saved.Length];
        var afterOn = new byte[saved.Length];
        Lean(IntactCycle(), osd: false);   // an initialised table with something in it
        Ft8LibInterop.HashStateSave(saved);

        Lean(pcm, osd: false);
        Ft8LibInterop.HashStateSave(afterOff);
        Ft8LibInterop.HashStateRestore(saved);
        var on = Lean(pcm, osd: true);
        Ft8LibInterop.HashStateSave(afterOn);

        on.Stats.OsdRows.Should().BeGreaterThan(1, "the true word and the junk one both carry callsigns an ordinary decode would have saved");
        afterOn.Should().Equal(afterOff);
    }

    [Fact(DisplayName = "FR-171: the rescue rows are not subtracted and not fitted: with rounds on, the residual and every round's counts are as with the flag off")]
    public void Rescue_IsNotSubtracted()
    {
        float[] pcm = Noisy(SnrDb, Frame(1000.0, damaged: false, "CQ Q2DEF JO22"), Frame(2000.0, damaged: true));
        LeanCycleOutcome Run(bool osd) => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, NoTierB: true, Rounds: true, WantResidual: true, OsdRescue: osd));
        var off = Run(false);
        var on = Run(true);

        off.Residual.Should().NotBeNull("the intact signal is subtracted");
        on.Residual.Should().Equal(off.Residual);
        on.Stats.OsdRows.Should().BeGreaterThan(0);
        on.Stats.Rounds.Select(r => (r.Fits, r.Subtracted, r.Found, r.Kept, r.Results))
          .Should().Equal(off.Stats.Rounds.Select(r => (r.Fits, r.Subtracted, r.Found, r.Kept, r.Results)));
        on.Stats.RoundsRun.Should().Be(off.Stats.RoundsRun);
        Messages(on, LeanTier.Osd).Should().Contain(Message);
        Serialise(Rows(on).Where(x => x.Tier != LeanTier.Osd)).Should().Be(Serialise(Rows(off)));
        on.Rounds.Should().BeInAscendingOrder("round 0's rescue rows sit inside round 0");
    }

    [Fact(DisplayName = "FR-171: a spent budget leaves the rescue out without marking the cycle abandoned")]
    public void SpentBudget_SkipsTheRescueQuietly()
    {
        var on = Lean(DamagedCycle(), osd: true, budgetMs: 0);

        on.Stats.OsdAttempts.Should().Be(0);
        on.Stats.Abandoned.Should().BeFalse();
        on.Results.Should().BeEmpty();
    }

    // ── The OSD on caller-built likelihoods ──────────────────────────────────

    private static byte[] Codeword(byte[] payload77)
        => TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(payload77)).Select(b => (byte)b).ToArray();

    [Theory(DisplayName = "FR-170: the OSD solves a codeword with K weak wrong bits and every other bit confident and right")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(10)]
    public void Osd_SolvesWeakWrongBits(int weakWrong)
    {
        var rng = new Random(100 + weakWrong);
        for (int trial = 0; trial < 5; trial++)
        {
            byte[] codeword = Codeword(Enumerable.Range(0, 77).Select(_ => (byte)rng.Next(2)).ToArray());
            float[] llr = codeword.Select(b => (b == 1 ? 1f : -1f) * (float)(3.0 + rng.NextDouble() * 2.0)).ToArray();
            foreach (int i in Enumerable.Range(0, 174).OrderBy(_ => rng.Next()).Take(weakWrong))
                llr[i] = -Math.Sign(llr[i]) * (float)(0.1 + rng.NextDouble() * 0.4);

            Ft8LibInterop.LeanOsd(llr).Should().Equal(codeword);
        }
    }

    /// <summary>The same vectors as the script that produced the expected words from <c>qa/decoder-rebuild/osd_desk.py</c>: an LCG codeword and noise in sixteenths.</summary>
    private static float[] ParityVector(int seed, int amplitude)
    {
        long x = seed;
        int Next() { x = (x * 1103515245 + 12345) % 2147483648L; return (int)(x >> 16); }
        byte[] codeword = Codeword(Enumerable.Range(0, 77).Select(_ => (byte)(Next() & 1)).ToArray());
        return codeword.Select(b => ((b == 1 ? 16 : -16) + (Next() % (2 * amplitude + 1)) - amplitude) / 16.0f).ToArray();
    }

    [Theory(DisplayName = "FR-170: the OSD gives the words the desk version gives (order 2 or less), including none")]
    [InlineData(8, 24, "16eb765c066eb8ee8f16c9f58fc8d58dd2722bb4c978")]
    [InlineData(37, 32, "9506ba50e7952e7a6f690569ba9d08f3d6218f5f2044")]
    [InlineData(33, 32, "76045668e4d1dbc1ac1384e55ebb0d554976bfb7fc4c")]
    [InlineData(24, 48, "bc319ed1e94f58f7d086fbc9adf63f3e4142f7d19bac")]
    [InlineData(15, 32, "")]
    [InlineData(13, 40, "")]
    public void Osd_MatchesTheDeskVersion(int seed, int amplitude, string expected)
    {
        byte[]? got = Ft8LibInterop.LeanOsd(ParityVector(seed, amplitude));

        string hex = got is null ? "" : string.Concat(Enumerable.Range(0, 44).Select(n =>
            Enumerable.Range(0, 4).Aggregate(0, (v, k) => (v << 1) | (4 * n + k < 174 ? got[4 * n + k] : 0)).ToString("x")));
        hex.Should().Be(expected);
    }

    [Fact(DisplayName = "FR-170: the rescue accepts likelihoods on the amplitude scale however small (the degenerate-input guard does not refuse them)")]
    public void Rescue_AcceptsTinyAmplitudeLikelihoods()
    {
        byte[] payload = SubfeasPayload.ExtractPayload77(Symbols(Message).Select(s => (byte)s).ToArray()).Select(b => (byte)(b ? 1 : 0)).ToArray();
        float[] llr = Codeword(payload).Select(b => b == 1 ? 2e-6f : -2e-6f).ToArray();

        var (start, got) = Ft8LibInterop.LeanOsdRescue(llr);

        start.Should().Be(0);
        Enumerable.Range(0, 77).Select(i => (byte)((got[i / 8] >> (7 - i % 8)) & 1)).Should().Equal(payload);
    }

    [Fact(DisplayName = "FR-170: a vector with nothing in it, and the all-zero word, give no result")]
    public void Rescue_RefusesEmptyAndAllZero()
    {
        Ft8LibInterop.LeanOsdRescue(new float[174]).Start.Should().Be(-1);
        Ft8LibInterop.LeanOsdRescue(Enumerable.Repeat(-4.0f, 174).ToArray()).Start.Should().Be(-1, "the word the vector points at is all zero");
    }

    // ── The whole path: the decoder, the gate and the real native library ─────

    private sealed class Lines : ILogger<Ft8Decoder>
    {
        public List<string> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => All.Add(formatter(state, exception));
    }

    private static readonly DateTime T0 = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);

    private static (Ft8Decoder Decoder, Lines Log) Decoder()
    {
        var log = new Lines();
        var d = new Ft8Decoder(new FakeClock(T0), log);
        d.SetEffort(DecoderEffort.Fast);
        d.SetStartCutRetry(true);
        d.SetOsdRescue(true);
        return (d, log);
    }

    [Fact(DisplayName = "FR-172: the damaged signal is published as an OSD row once its call was heard in an earlier cycle")]
    public async Task RecentlyHeard_IsPublished()
    {
        var (d, log) = Decoder();
        (await d.DecodeAsync(IntactCycle(), T0, null)).Should().ContainSingle(r => r.Message == Message && !r.OsdRescued);

        var rows = await d.DecodeAsync(DamagedCycle(), T0.AddSeconds(15), null);

        rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.Message == Message && r.OsdRescued && r.ApKind == ApKind.None);
        var line = log.All.Last(l => l.Contains("lean:"));
        line.Should().Contain(" published=1 osd_gated_out=");   // the refusals are covered against the fake: the decoder thins candidates, so this cycle has no junk one
        line.Should().Contain(" osd=");
    }

    [Fact(DisplayName = "FR-175: through the whole decoder on the real library, the setting-on run's batches are the setting-off run's, plus a last batch of OSD rows")]
    public async Task WholeCycles_OrdinaryRowsAreTheSameOnAndOff()
    {
        float[][] cycles = [IntactCycle(), Noisy(SnrDb, Frame(1000.0, damaged: false, "CQ Q2DEF JO22"), Frame(2000.0, damaged: true))];
        var saved = new byte[Ft8LibInterop.HashStateSize()];
        Lean(IntactCycle(), osd: false);
        Ft8LibInterop.HashStateSave(saved);

        async Task<List<(int Number, DecodeResult[] Rows)>> Run(bool osd)
        {
            Ft8LibInterop.HashStateRestore(saved);
            var (d, _) = Decoder();
            d.SetOsdRescue(osd);
            var batches = new List<(int, DecodeResult[])>();
            for (int i = 0; i < cycles.Length; i++)
                await d.DecodeStagedAsync(cycles[i], T0.AddSeconds(15 * i), null, (n, b) => { batches.Add((n, b.ToArray())); return Task.CompletedTask; });
            return batches;
        }

        var off = await Run(osd: false);
        var on = await Run(osd: true);

        var ordinary = on.Where(b => b.Number != Ft8Decoder.LeanBatchOsd).ToList();
        ordinary.Select(b => b.Number).Should().Equal(off.Select(b => b.Number));
        for (int i = 0; i < off.Count; i++) ordinary[i].Rows.Should().Equal(off[i].Rows);
        var osdRows = on.Where(b => b.Number == Ft8Decoder.LeanBatchOsd).SelectMany(b => b.Rows).ToList();
        osdRows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.Message == Message && r.OsdRescued);
        on[^1].Number.Should().Be(Ft8Decoder.LeanBatchOsd);
    }

    [Fact(DisplayName = "FR-172: with nothing heard, the same damaged signal publishes nothing")]
    public async Task NothingHeard_PublishesNothing()
    {
        var (d, log) = Decoder();

        var rows = await d.DecodeAsync(DamagedCycle(), T0, null);

        rows.Should().BeEmpty();
        log.All.Last(l => l.Contains("lean:")).Should().Contain(" published=0 ");
    }
}
