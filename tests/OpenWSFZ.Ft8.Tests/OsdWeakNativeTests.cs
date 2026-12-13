using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-WEAK (FR-176, FR-178), against the REAL native library. Synthetic Q-prefix content only (NFR-021; the junk words the step can invent are only ever counted or
/// refused, never written out); seeded noise; no delay anywhere (TESTING_STRATEGY section 11).
/// <para>
/// The constructed cycle (test 3.7): one intact FT8 frame of <c>CQ Q1ABC JO22</c> at 1500 Hz, -22 dB in 2500 Hz, noise seed 56, level-normalised. Found by a search over
/// SNR -20..-23 dB and seeds 1..60 on the search grid the decoder uses (thinned, 4 x 4): at this level no tier decodes it (the cycle with rounds publishes nothing) while tier B's V3 likelihoods still carry the
/// word to an order-2 OSD. Other seeds at -21..-23 dB do the same.
/// </para>
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class OsdWeakNativeTests : IDisposable
{
    private const string Message = "CQ Q1ABC JO22";
    private const float  Amplitude = 0.1f;
    private const int    StartSample = 6_000;
    private const double WeakSnrDb = -22.0;
    private const int    WeakSeed = 56;
    private const double StrongSnrDb = -12.0;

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

    private static float[] Cycle(double snrDb, int seed, string message = Message)
    {
        float[] pcm = TestFt8Encoder.SymbolsToPcm(Symbols(message), 1500.0, StartSample, Amplitude);
        double sigma = Math.Sqrt((Amplitude * Amplitude / 2.0) / Math.Pow(10.0, snrDb / 10.0) * (6000.0 / 2500.0));
        var rng = new Random(seed);
        for (int i = 0; i < pcm.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, 0.20f);
    }

    internal static float[] WeakCycle() => Cycle(WeakSnrDb, WeakSeed);

    internal static float[] StrongCycle() => Cycle(StrongSnrDb, 1);

    private static LeanCycleOutcome Lean(float[] pcm, bool weak, bool rescue = false, int threads = 2, bool noTierB = false, int? budgetMs = null)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, BudgetMs: budgetMs, Rounds: true, NoTierB: noTierB, Thin: Ft8Decoder.LeanThin,
            TimeOsr: Ft8Decoder.LeanTimeOsr, FreqOsr: Ft8Decoder.LeanFreqOsr, SkipFits: true, OsdRescue: rescue, OsdWeak: weak));

    private static IEnumerable<(Ft8NativeResult R, byte Tier, byte Round)> Rows(LeanCycleOutcome o)
        => o.Results.Select((r, i) => (r, o.Tiers[i], o.Rounds[i]));

    private static string Line((Ft8NativeResult R, byte Tier, byte Round) x)
        => $"{x.R.FreqHz}|{BitConverter.SingleToInt32Bits(x.R.Dt):X8}|{x.R.Snr}|{x.R.Message}|{x.Tier}|{x.Round}";

    private static byte[] Payload77(byte[] payload10)
        => Enumerable.Range(0, 77).Select(i => (byte)((payload10[i / 8] >> (7 - i % 8)) & 1)).ToArray();

    // ── 3.1 The likelihoods are fed the right way round ──────────────────────

    [Fact(DisplayName = "FR-176: V3's held likelihoods of a clean signal give V3's own word to the OSD; with their signs flipped they do not")]
    public void V3Likelihoods_GiveV3sOwnWord()
    {
        (float[] llr, byte[] v3) = Ft8LibInterop.LeanV3Llr(StrongCycle(), 1500.0f, StartSample / 12000.0f)
                                   ?? throw new InvalidOperationException("V3 must decode the clean signal");
        byte[] expected = SubfeasPayload.ExtractPayload77(Symbols(Message).Select(s => (byte)s).ToArray()).Select(b => (byte)(b ? 1 : 0)).ToArray();
        Payload77(v3).Should().Equal(expected);

        byte[]? got = Ft8LibInterop.LeanOsdWeak(llr);

        got.Should().NotBeNull();
        got!.Should().Equal(v3);
        byte[]? flipped = Ft8LibInterop.LeanOsdWeak(llr.Select(v => -v).ToArray());
        if (flipped is not null) flipped.Should().NotEqual(v3);
    }

    // ── 3.2 Refused words ────────────────────────────────────────────────────

    private static byte[] Codeword(byte[] info91) => TestFt8Encoder.LdpcEncode(info91).Select(b => (byte)b).ToArray();

    [Fact(DisplayName = "FR-176: a codeword whose CRC fails and the all-zero word are refused; a good codeword is taken")]
    public void BadCrcAndAllZero_AreRefused()
    {
        byte[] payload = Enumerable.Range(0, 77).Select(i => (byte)((i * 7 + 3) % 5 == 0 ? 1 : 0)).ToArray();
        byte[] good = TestFt8Encoder.AppendCrc14(payload);
        byte[] badCrc = (byte[])good.Clone();
        badCrc[80] ^= 1;

        Payload77(Ft8LibInterop.LeanPayloadFromCodeword(Codeword(good))!).Should().Equal(payload);
        Ft8LibInterop.LeanPayloadFromCodeword(Codeword(badCrc)).Should().BeNull();
        Ft8LibInterop.LeanPayloadFromCodeword(new byte[174]).Should().BeNull("the all-zero word passes the CRC and says nothing");
        Ft8LibInterop.LeanOsdWeak(new float[174]).Should().BeNull();
        Ft8LibInterop.LeanOsdWeak(Enumerable.Repeat(-4.0f, 174).ToArray()).Should().BeNull("the word the vector points at is all zero");
    }

    // ── 3.3 Eligibility ──────────────────────────────────────────────────────

    [Theory(DisplayName = "FR-176: the eligibility rule: flag, round 0, nothing decoded, V3 ran without a CRC-valid word, score below 14")]
    [InlineData(true,  0, false, true,  13, true)]
    [InlineData(true,  0, false, true,  0,  true)]
    [InlineData(true,  0, false, true,  14, false)]
    [InlineData(true,  0, false, true,  30, false)]
    [InlineData(true,  0, true,  true,  13, false)]
    [InlineData(true,  0, false, false, 13, false)]
    [InlineData(true,  1, false, true,  13, false)]
    [InlineData(false, 0, false, true,  13, false)]
    public void Eligibility(bool flag, int round, bool decoded, bool v3NoCrc, int score, bool eligible)
        => Ft8LibInterop.LeanOsdWeakEligible(flag, round, decoded, v3NoCrc, score).Should().Be(eligible);

    [Fact(DisplayName = "FR-176: no attempt is counted with the flag off, without tier B (effort fast) or with a spent budget")]
    public void NoAttempt()
    {
        float[] pcm = WeakCycle();

        Lean(pcm, weak: false).Stats.OsdWeakAttempts.Should().Be(0);
        Lean(pcm, weak: true, noTierB: true).Stats.OsdWeakAttempts.Should().Be(0);
        var spent = Lean(pcm, weak: true, budgetMs: 0);
        spent.Stats.OsdWeakAttempts.Should().Be(0);
        spent.Results.Should().BeEmpty();
    }

    // ── 3.4, 3.5 Off changes nothing; on only adds ───────────────────────────

    [Theory(DisplayName = "FR-176, FR-178: with the setting off the rows are those of the setting on less the step's own; on, every row is kept with the same tier")]
    [InlineData(false)]
    [InlineData(true)]
    public void OnKeepsEveryRow(bool rescue)
    {
        float[][] cycles = [StrongCycle(), WeakCycle(), Cycle(-20.0, 5), Cycle(-21.0, 12), Cycle(StrongSnrDb, 2, "CQ Q2DEF JO22")];
        foreach (float[] pcm in cycles)
        {
            var off = Lean(pcm, weak: false, rescue: rescue);
            var on = Lean(pcm, weak: true, rescue: rescue);
            on.Stats.Error.Should().Be(LeanCycleStats.Ok);

            var offLines = Rows(off).Select(Line).ToList();
            var onLines = Rows(on).Select(Line).ToList();
            offLines.Except(onLines).Should().BeEmpty();
            Rows(on).Where(x => x.Tier != LeanTier.Osd).Select(Line).Should().Equal(Rows(off).Where(x => x.Tier != LeanTier.Osd).Select(Line));
            onLines.Except(offLines).Should().OnlyContain(l => l.EndsWith($"|{LeanTier.Osd}|0"));
        }
    }

    // ── 3.7 Positive ─────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-178: a weak signal no tier decodes is returned by the step, as tier OSD in round 0, with the rescue off; off returns nothing of it")]
    public void WeakSignal_IsFoundOnlyWithTheStep()
    {
        float[] pcm = WeakCycle();
        var off = Lean(pcm, weak: false);
        off.Stats.Error.Should().Be(LeanCycleStats.Ok);
        off.Results.Should().BeEmpty();

        var on = Lean(pcm, weak: true);

        on.Stats.Error.Should().Be(LeanCycleStats.Ok);
        on.Stats.OsdWeakAttempts.Should().BeGreaterThan(0);
        on.Stats.OsdWeakCrcValid.Should().BeGreaterThan(0);
        on.Stats.OsdAttempts.Should().Be(0, "the rescue is off");
        Rows(on).Where(x => x.R.Message.TrimEnd() == Message).Should().ContainSingle()
            .Which.Should().Match<(Ft8NativeResult R, byte Tier, byte Round)>(x => x.Tier == LeanTier.Osd && x.Round == 0 && Math.Abs(x.R.FreqHz - 1500) <= 4);
        on.Results.Should().HaveCount(on.Stats.OsdRows);
        foreach (int threads in new[] { 1, 4 })
            Rows(Lean(pcm, weak: true, threads: threads)).Select(Line).Should().Equal(Rows(on).Select(Line));
    }

    [Fact(DisplayName = "FR-176: the step writes nothing: the callsign table state is that of the setting off, and the rows are not subtracted")]
    public void Step_LeavesTheStateAlone()
    {
        float[] pcm = WeakCycle();
        var saved = new byte[Ft8LibInterop.HashStateSize()];
        var afterOff = new byte[saved.Length];
        var afterOn = new byte[saved.Length];
        Lean(StrongCycle(), weak: false);
        Ft8LibInterop.HashStateSave(saved);

        var off = Lean(pcm, weak: false);
        Ft8LibInterop.HashStateSave(afterOff);
        Ft8LibInterop.HashStateRestore(saved);
        var on = Lean(pcm, weak: true);
        Ft8LibInterop.HashStateSave(afterOn);

        on.Stats.OsdRows.Should().BeGreaterThan(0);
        afterOn.Should().Equal(afterOff);
        on.Stats.Rounds.Select(r => (r.Fits, r.Subtracted, r.Found, r.Kept, r.Results))
          .Should().Equal(off.Stats.Rounds.Select(r => (r.Fits, r.Subtracted, r.Found, r.Kept, r.Results)));
    }

    // ── The whole path: the decoder, the gate and the real library ───────────

    private sealed class Lines : ILogger<Ft8Decoder>
    {
        public List<string> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => All.Add(formatter(state, exception));
    }

    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    private static (Ft8Decoder Decoder, Lines Log) Decoder(bool weak)
    {
        var log = new Lines();
        var d = new Ft8Decoder(new FakeClock(T0), log);
        d.SetOsdRescue(false);
        d.SetOsdWeak(weak);
        return (d, log);
    }

    [Fact(DisplayName = "FR-177, FR-178: with its call heard earlier, the weak signal is published with the setting on and not with it off")]
    public async Task RecentlyHeard_IsPublishedOnlyWithTheSetting()
    {
        foreach (bool weak in new[] { false, true })
        {
            var (d, log) = Decoder(weak);
            (await d.DecodeAsync(StrongCycle(), T0, null)).Should().ContainSingle(r => r.Message == Message && !r.OsdRescued);

            var rows = await d.DecodeAsync(WeakCycle(), T0.AddSeconds(15), null);

            var line = log.All.Last(l => l.Contains("lean:"));
            if (weak)
            {
                rows.Should().ContainSingle().Which.Should().Match<DecodeResult>(r => r.Message == Message && r.OsdRescued);
                line.Should().Contain("published=1 osd_gated_out=").And.Contain(" osdw attempts=").And.Contain(" osdw=");
            }
            else
            {
                rows.Should().BeEmpty();
                line.Should().NotContain("osd", "with both settings off the line is unchanged");
            }
        }
    }

    [Fact(DisplayName = "FR-177: with its call never heard, the same weak word is refused and counted as gated out")]
    public async Task NeverHeard_IsRefused()
    {
        var (d, log) = Decoder(weak: true);

        var rows = await d.DecodeAsync(WeakCycle(), T0, null);

        rows.Should().BeEmpty();
        var line = log.All.Last(l => l.Contains("lean:"));
        line.Should().Contain(" published=0 osd_gated_out=").And.NotContain(" osd_gated_out=0 ");
    }
}
