using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// COH-MULTISET Stage 1 (shim 20260071), the B2 tests of the native core: the four further coherent bit-metric sets C1, J2, J3, N1 and the
/// diagnostic export <c>ft8_coherent_fallback_sets_at</c> that returns each set's 174 raw values and BP-only outcome. Written before the
/// code, each able to fail: the grouping of J2 and J3, the codeword signs on a noiseless synthetic signal, and the identity-Gray mutation
/// (the same signal with the Gray map replaced by the identity must make J2 and J3 fail). Port fidelity against QA's Python reference is
/// QA's B1, not this file. Synthetic content only (NFR-021): the message is <c>CQ Q1ABC FN20</c>.
/// </summary>
public sealed class CoherentMultisetNativeTests
{
    private const int PcmSamples = 180_000;
    private const int SamplesPerSymbol = 1920;
    private const double ToneSpacingHz = 6.25;
    private const double SymbolPeriodS = 0.16;
    private const int DataSymbols = 58;
    private const int HalfSymbols = 29;
    private const int RawVectorLength = 174;
    private static readonly int[] GrayMap = { 0, 1, 3, 2, 5, 6, 4, 7 };      // the public FT8 protocol constant

    private const int SetC1 = 1, SetJ2 = 2, SetJ3 = 3, SetN1 = 4;             // index into CohSetsResult.Raw (0 is V3)

    /// <summary>The raw symbol (0..78) of data symbol k (0..57): the halves sit after the first and second Costas blocks.</summary>
    private static int RawSymbol(int k) => k + (k < HalfSymbols ? 7 : 14);

    private static float[] Synthesise(byte[] tones, double freqHz, double startS, double noiseSigma, int seed)
    {
        var pcm = new float[PcmSamples];
        double phase = 0.0;
        long n0 = (long)Math.Round(startS * 12000.0);
        for (int s = 0; s < tones.Length; s++)
        {
            double f = freqHz + ToneSpacingHz * tones[s];
            for (int i = 0; i < SamplesPerSymbol; i++)
            {
                long idx = n0 + (long)s * SamplesPerSymbol + i;
                if (idx >= 0 && idx < PcmSamples) pcm[idx] += (float)(0.3 * Math.Sin(phase));
                phase += 2.0 * Math.PI * f / 12000.0;
            }
        }
        if (noiseSigma > 0.0)
        {
            var rng = new Random(seed);
            for (int i = 0; i < PcmSamples; i++)
            {
                double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
                pcm[i] += (float)(noiseSigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
            }
        }
        return pcm;
    }

    /// <summary>The 174 codeword bits in the extractor's order: data symbol k, then Gray-index bit 2, 1, 0.</summary>
    private static int[] CodewordBits(byte[] tones)
    {
        var bits = new int[RawVectorLength];
        for (int k = 0; k < DataSymbols; k++)
        {
            int j = Array.IndexOf(GrayMap, (int)tones[RawSymbol(k)]);
            bits[3 * k] = (j >> 2) & 1;
            bits[3 * k + 1] = (j >> 1) & 1;
            bits[3 * k + 2] = j & 1;
        }
        return bits;
    }

    private static int SignMismatches(double[] raw, int[] bits)
    {
        int n = 0;
        for (int i = 0; i < RawVectorLength; i++)
            if ((raw[i] > 0.0 ? 1 : 0) != bits[i] || raw[i] == 0.0) n++;        // positive = bit 1; an exact zero decides nothing, so it counts as wrong
        return n;
    }

    /// <summary>A clean signal at 1500 Hz, symbol 0 at 0.55 s, the anchor on the true position (candidate convention: one symbol period later).</summary>
    private static (byte[] Tones, float[] Pcm, double F0, double T0) CleanSignal(double noiseSigma = 0.0, int seed = 1)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage("CQ Q1ABC FN20", tones);
        const double f = 1500.0, start = 0.55;
        return (tones, Synthesise(tones, f, start, noiseSigma, seed), f, start + SymbolPeriodS);
    }

    [Fact(DisplayName = "COH-MULTISET B2: the new structs have the documented sizes and offsets (ABI pin)")]
    public void StructSizes_MatchTheHeader()
    {
        Marshal.SizeOf<CohSetOutcomeNative>().Should().Be(CohSetOutcomeNative.ExpectedNativeSizeBytes).And.Be(32);
        Marshal.SizeOf<CohSetsResultNative>().Should().Be(CohSetsResultNative.ExpectedNativeSizeBytes).And.Be(216);
        Marshal.OffsetOf<CohSetsResultNative>(nameof(CohSetsResultNative.DtStep)).ToInt32().Should().Be(24);
        Marshal.OffsetOf<CohSetsResultNative>(nameof(CohSetsResultNative.WalkA910)).ToInt32().Should().Be(40);
        Marshal.OffsetOf<CohSetsResultNative>(nameof(CohSetsResultNative.V3)).ToInt32().Should().Be(56);
        Marshal.OffsetOf<CohSetsResultNative>(nameof(CohSetsResultNative.N1)).ToInt32().Should().Be(56 + 4 * 32);
    }

}
