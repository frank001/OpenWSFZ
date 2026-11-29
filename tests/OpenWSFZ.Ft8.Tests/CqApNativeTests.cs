using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// CQ-AP (shim 20260072): the native CQ a-priori attempt, against the real DLL. Q-prefix calls only (NFR-021). The native flag, counters and
/// ap-kind getter are thread-local, so every test sets the flag and reads the results on one thread with nothing awaited in between, and restores
/// the flag in a <c>finally</c>.
/// <para>
/// TESTING_STRATEGY section 11: no delay anywhere; the synthetic audio is seeded and every statistical assertion is a margin over a seeded sample
/// (ON must beat OFF, never an exact count), because a marginal decode can flip on another platform.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class CqApNativeTests
{
    private const string CqMessage    = "CQ Q1ABC JO22";
    private const string NonCqMessage = "Q1ABC Q2DEF JO22";

    private const int    CycleSamples = 180_000;
    private const int    CodewordBits = 174;
    private const int    PayloadBits  = 77;
    private const int    ForcedBits   = 32;                 // payload bits 0-28 and 74-76
    private const double BaseHz       = 1500.0;
    private const int    StartSample  = 6_000;               // 0.5 s into the cycle: inside the candidate search window, far from the DT clamp's edge
    private const float  SignalAmp    = 0.1f;
    private const float  PcmTargetRms = 0.20f;                // the decoder's own D-002 normalisation level

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The encoder's own tones, payload bits (0/1 per element) and 174-bit codeword for a message.</summary>
    private static (byte[] Tones, byte[] Payload, byte[] Codeword) Encode(string message)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        bool[] bits77 = SubfeasPayload.ExtractPayload77(tones);
        var payload = bits77.Select(b => (byte)(b ? 1 : 0)).ToArray();
        var codeword = TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(payload));
        // The independent encoder and the native one must agree on the whole frame, or the codeword below is not this message's.
        TestFt8Encoder.BitsToSymbols(codeword).Select(s => (byte)s).Should().Equal(tones, "the test's own LDPC encoder reproduces the native frame");
        return (tones, payload, codeword);
    }

    /// <summary>One 15 s cycle: the message at <paramref name="snrDb"/> (2500 Hz noise bandwidth) in seeded white noise, RMS-normalised like the decoder does.</summary>
    private static float[] Synthesise(string? message, double snrDb, int seed, params double[] baseHz)
    {
        var pcm = new float[CycleSamples];
        if (message is not null)
        {
            var tones = new byte[Ft8LibInterop.EncodedToneCount];
            Ft8LibInterop.EncodeMessage(message, tones);
            foreach (double hz in baseHz)
            {
                var frame = TestFt8Encoder.SymbolsToPcm(tones.Select(t => (int)t).ToArray(), hz, StartSample, SignalAmp);
                for (int i = 0; i < CycleSamples; i++) pcm[i] += frame[i];
            }
        }
        double sigma = Math.Sqrt((SignalAmp * SignalAmp / 2.0) / Math.Pow(10.0, snrDb / 10.0) * (6000.0 / 2500.0));
        var rng = new Random(seed);
        for (int i = 0; i < CycleSamples; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = 1.0 - rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, PcmTargetRms);
    }

    // ── D1: the bits ─────────────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-103: CQ-AP D1: the forcing pattern overrides exactly 32 positions, each equal to the encoder's bit for 'CQ Q1ABC JO22' (bits 0-28 and 74-76)")]
    public void Pattern_ForcesExactly32Positions_EqualToTheEncodedBits()
    {
        var (_, payload, _) = Encode(CqMessage);
        byte[] force = Ft8LibInterop.CqApPattern();

        force.Should().HaveCount(CodewordBits);
        int forced = force.Count(f => f != 0);
        forced.Should().Be(ForcedBits, "bits 0-28 (29 positions) and 74-76 (3 positions), no others");

        for (int i = 0; i < CodewordBits; i++)
        {
            bool shouldForce = i < 29 || (i >= 74 && i < PayloadBits);
            if (shouldForce)
                force[i].Should().Be((byte)(payload[i] == 1 ? 2 : 1), $"position {i} must be forced to the encoded bit {payload[i]} (2 = bit 1, positive LLR; 1 = bit 0, negative)");
            else
                force[i].Should().Be(0, $"position {i} is outside bits 0-28 and 74-76 and must not be forced");
        }
    }

    [Fact(DisplayName = "FR-103: CQ-AP D1: the forced fields are c28('CQ') << 1 | ipa 0 and i3 = 1 (so the pattern is the CQ token, not some other call)")]
    public void Pattern_FieldValues_AreTheCqTokenAndI3EqualsOne()
    {
        var (_, payload, _) = Encode(CqMessage);
        ulong n29a = 0;
        for (int i = 0; i < 29; i++) n29a = (n29a << 1) | payload[i];
        ulong i3 = 0;
        for (int i = 74; i < PayloadBits; i++) i3 = (i3 << 1) | payload[i];

        n29a.Should().Be((2UL << 1) | 0UL, "ft8_lib's c28 of the token CQ is 2, shifted left once for the ipa flag (0)");
        i3.Should().Be(1UL, "a standard message");

        byte[] force = Ft8LibInterop.CqApPattern();
        ulong forcedN29a = 0;
        for (int i = 0; i < 29; i++) forcedN29a = (forcedN29a << 1) | (force[i] == 2 ? 1UL : 0UL);
        forcedN29a.Should().Be(n29a);
    }

    [Fact(DisplayName = "FR-103: CQ-AP D1: the forced LLRs are written AFTER normalisation, at 1.01 x the largest |LLR| of the normalised non-forced entries, with the right sign")]
    public void ForcedLlrs_AreAfterNormalisation_At1p01TimesTheMaxNonForced()
    {
        byte[] force = Ft8LibInterop.CqApPattern();

        // Raw LLRs with a known spread; the forced positions carry a huge raw value so that injecting BEFORE normalisation (inflating the variance
        // and shrinking every other entry) is a different, detectable array.
        var rng = new Random(20261110);
        var raw = new float[CodewordBits];
        for (int i = 0; i < CodewordBits; i++)
            raw[i] = force[i] != 0 ? (rng.Next(2) == 0 ? -40f : 40f) : (float)((rng.NextDouble() * 2.0 - 1.0) * 6.0);

        double sum = 0, sum2 = 0;
        foreach (float x in raw) { sum += x; sum2 += (double)x * x; }
        double mean = sum / CodewordBits;
        double variance = sum2 / CodewordBits - mean * mean;
        double norm = Math.Sqrt(24.0 / variance);                                  // ftx_normalize_logl's own constant and form

        var (_, finalLlr, _, _) = Ft8LibInterop.CqApProbeLlrs(raw, maxIters: 1, allowOsd: false, flipSign: false);

        double maxNonForced = 0;
        for (int i = 0; i < CodewordBits; i++)
            if (force[i] == 0) maxNonForced = Math.Max(maxNonForced, Math.Abs(raw[i] * norm));

        for (int i = 0; i < CodewordBits; i++)
        {
            if (force[i] == 0)
                finalLlr[i].Should().BeApproximately((float)(raw[i] * norm), 1e-3f, $"non-forced position {i} is the raw value scaled by the variance of ALL raw entries (normalised before any forcing)");
            else
            {
                Math.Abs(finalLlr[i]).Should().BeApproximately((float)(1.01 * maxNonForced), 1e-3f, $"forced position {i} has magnitude 1.01 x the largest normalised non-forced |LLR|");
                (finalLlr[i] > 0).Should().Be(force[i] == 2, $"forced position {i}: bit 1 is a positive LLR, bit 0 negative");
            }
        }
    }

    [Fact(DisplayName = "FR-103: CQ-AP D1b: on a clean encoded 'CQ Q1ABC JO22' the right-sign override decodes it and the opposite-sign override does not")]
    public void Sign_RightDecodes_OppositeDoesNot()
    {
        var (_, payload, codeword) = Encode(CqMessage);
        var raw = codeword.Select(b => b == 1 ? 4f : -4f).ToArray();               // noise-free, bit 1 = positive (bp_decode's convention)

        var right = Ft8LibInterop.CqApProbeLlrs(raw, maxIters: 40, allowOsd: false, flipSign: false);
        right.Decoded.Should().BeTrue("the correct-sign CQ bits agree with the clean channel");
        right.LdpcErrors.Should().Be(0);
        for (int i = 0; i < PayloadBits; i++)
            ((right.A91[i / 8] >> (7 - i % 8)) & 1).Should().Be(payload[i], $"decoded payload bit {i}");

        var opposite = Ft8LibInterop.CqApProbeLlrs(raw, maxIters: 40, allowOsd: false, flipSign: true);
        opposite.Decoded.Should().BeFalse("32 positions forced to the WRONG sign, stronger than every channel LLR, must not yield this codeword");
    }

    // ── D4: BP only, with a counter that can count ───────────────────────────────────────────────────────────────

    // ── D3: extra, never instead; placement ──────────────────────────────────────────────────────────────────────

    // ── D2: OFF is today's decoder ───────────────────────────────────────────────────────────────────────────────

    // ── D10: synthetic audio ─────────────────────────────────────────────────────────────────────────────────────

}
