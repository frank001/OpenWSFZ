using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// START-CUT (FR-167, FR-169, #347), against the REAL native library: round 0 retries a strong candidate that failed tier A with the LLRs of its first 4 to 20 data symbols
/// set to zero. Synthetic Q-prefix content only (NFR-021); seeded noise; no delay anywhere (TESTING_STRATEGY section 11).
/// <para>
/// The whole-cycle signal is one FT8 frame whose first 12 data symbols (on-air symbols 7 to 18) are replaced by the background noise, at -17 dB in 2500 Hz. The level has a
/// margin: with seed 1 the outcome of all three assertions (intact decodes, cut fails without the retry, cut decodes with it) was the same at -16, -16.5, -17 and -17.5 dB.
/// Tier B is switched off (<c>decoder.effort = fast</c>) because the coherent fallback decodes this signal by itself: the test is of tier A and its retry.
/// </para>
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class StartCutRetryTests : IDisposable
{
    private const string Message = "CQ Q1ABC JO22";
    private const double SnrDb = -17.0;
    private const double BaseHz = 1500.0;
    private const int    Seed = 1;
    private const float  Amplitude = 0.1f;
    private const int    StartSample = 6_000;
    private const int    SamplesPerSymbol = 1_920;
    private const int    FirstDataSymbol = 7;      // on air, just after the first Costas block
    private const int    CutSymbols = 12;

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    private static byte[] Tones()
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(Message, tones);
        return tones;
    }

    internal static float[] Cycle(bool cutStart, double snrDb, params double[] baseHz)
    {
        int[] symbols = Tones().Select(t => (int)t).ToArray();
        var pcm = new float[180_000];
        foreach (double hz in baseHz.Length == 0 ? [BaseHz] : baseHz)
        {
            float[] frame = TestFt8Encoder.SymbolsToPcm(symbols, hz, StartSample, Amplitude);
            if (cutStart) Array.Clear(frame, StartSample + FirstDataSymbol * SamplesPerSymbol, CutSymbols * SamplesPerSymbol);
            for (int i = 0; i < pcm.Length; i++) pcm[i] += frame[i];
        }

        double sigma = Math.Sqrt((Amplitude * Amplitude / 2.0) / Math.Pow(10.0, snrDb / 10.0) * (6000.0 / 2500.0));
        var rng = new Random(Seed);
        for (int i = 0; i < pcm.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, 0.20f);
    }

    private static LeanCycleOutcome Lean(float[] pcm, bool retry, int threads = 2, bool probe = false)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, NoTierB: true, Probe: probe, StartRetry: retry));

    private static string Serialise(LeanCycleOutcome o)
        => string.Join("\n", o.Results.Select((r, i) => $"{r.FreqHz}|{BitConverter.SingleToInt32Bits(r.Dt):X8}|{r.Snr}|{r.Message}|{o.Tiers[i]}|{o.Rounds[i]}"));

    private static IEnumerable<string> Messages(LeanCycleOutcome o) => o.Results.Select(r => r.Message.TrimEnd());

    [Fact(DisplayName = "FR-167: a signal whose first 12 data symbols are noise fails tier A with the flag off and is decoded once with it on, counted in n_start_retry (FR-169), at any thread count")]
    public void CutStart_IsDecodedOnlyWithTheRetry()
    {
        Messages(Lean(Cycle(cutStart: false, SnrDb), retry: false)).Should().Equal(Message);   // the intact signal is a plain tier-A decode: the cut is what breaks it

        float[] pcm = Cycle(cutStart: true, SnrDb);
        var off = Lean(pcm, retry: false);
        off.Stats.Error.Should().Be(LeanCycleStats.Ok);
        off.Results.Should().BeEmpty("tier A alone fails on the cut signal");
        off.Stats.StartRetryDecodes.Should().Be(0);

        var on = Lean(pcm, retry: true);
        on.Stats.Error.Should().Be(LeanCycleStats.Ok);
        Messages(on).Should().Equal(Message);
        on.Tiers.Should().Equal(LeanTier.A);
        on.Stats.StartRetryDecodes.Should().Be(1);

        foreach (int threads in new[] { 1, 4 })
        {
            var again = Lean(pcm, retry: true, threads);
            Serialise(again).Should().Be(Serialise(on));
            again.Stats.StartRetryDecodes.Should().Be(1);
        }
    }

    [Fact(DisplayName = "FR-169: the same retried message found at two frequencies is published and counted once (a word removed by de-duplication is not counted)")]
    public void TwoRetriedCopies_AreCountedOnce()
    {
        float[] pcm = Cycle(cutStart: true, SnrDb, 1000.0, 2000.0);
        var on = Lean(pcm, retry: true, probe: true);

        var decodedAt = on.ProbeRows.Where(p => p.Kind == LeanProbe.Cand && p.ACode == 1).Select(p => p.FreqHz).ToArray();
        decodedAt.Should().Contain(f => f < 1500).And.Contain(f => f > 1500, "the retry decodes both copies, so de-duplication has something to remove");
        Messages(on).Should().Equal(Message);
        on.Stats.StartRetryDecodes.Should().Be(1);
    }

    [Fact(DisplayName = "FR-167: a signal tier A decodes anyway is unchanged by the flag: same rows, no duplicate, n_start_retry 0")]
    public void IntactSignal_IsUnchanged()
    {
        float[] pcm = Cycle(cutStart: false, snrDb: -10.0);
        var off = Lean(pcm, retry: false);
        var on  = Lean(pcm, retry: true);

        Messages(on).Should().Equal(Message);
        Serialise(on).Should().Be(Serialise(off));
        on.Stats.StartRetryDecodes.Should().Be(0);
    }

    [Theory(DisplayName = "FR-167: only a round-0 candidate with sync score 14 or above is retried, and only with the flag")]
    [InlineData(true,  0, 13, false)]
    [InlineData(true,  0, 14, true)]
    [InlineData(true,  0, 80, true)]
    [InlineData(false, 0, 80, false)]
    [InlineData(true,  1, 80, false)]
    [InlineData(true,  3, 80, false)]
    public void Eligibility(bool flagOn, int round, int score, bool expected)
        => Ft8LibInterop.LeanStartRetryEligible(flagOn, round, score).Should().Be(expected);

    private static float[] Llrs(byte[] bits) => bits.Select(b => b == 1 ? 4.0f : -4.0f).ToArray();   // positive = bit 1, as ft8_extract_likelihood writes it

    [Fact(DisplayName = "FR-167: the retry blanks the start of the likelihoods and returns the true payload for a codeword whose first 12 data symbols are wrong")]
    public void Retry_RecoversACodewordWithAWrongStart()
    {
        bool[] bits77 = SubfeasPayload.ExtractPayload77(Tones());
        byte[] payload = bits77.Select(b => (byte)(b ? 1 : 0)).ToArray();
        byte[] codeword = TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(payload)).Select(b => (byte)b).ToArray();
        float[] llr = Llrs(codeword);
        for (int i = 0; i < 3 * CutSymbols; i++) llr[i] = -llr[i];

        var (n, got) = Ft8LibInterop.LeanStartRetry(llr);

        n.Should().BeInRange(4, CutSymbols);
        Enumerable.Range(0, 77).Select(i => (byte)((got[i / 8] >> (7 - i % 8)) & 1)).Should().Equal(payload);
    }

    [Fact(DisplayName = "FR-167: the all-zero word passes CRC-14 but is not a result: a likelihood vector that says all zeros gives no result at any n")]
    public void Retry_RefusesTheAllZeroWord()
    {
        float[] allZeroCodeword = Llrs(new byte[174]);   // every bit a confident 0, so the word the vector points at is the zero codeword, whose CRC is 0; bp_decode refuses it (ldpc.c) and the retry checks again

        Ft8LibInterop.LeanStartRetry(allZeroCodeword).N.Should().Be(0);
    }
}
