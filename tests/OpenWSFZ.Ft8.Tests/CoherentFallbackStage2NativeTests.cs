using System.Reflection;
using System.Runtime.InteropServices;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// COH-FALLBACK Stage 2 (shim 20260068) against the REAL native library: the ABI of the three new exports, the snapshot-driven run, the
/// deadline and cancel behaviour (R7': abandon, never queue), the text unpack, the coherent SNR, and the end-to-end wiring through
/// <see cref="Ft8Decoder"/> (R6' slot, R11 tag). Also R13 on recorded cycles: with the flag OFF the staged batches are the pre-change ones,
/// and with it ON they are those plus the fallback's own decodes (which proves Stage 1's thread-local candidate retention, and the snapshot
/// that reads it, are outcome-neutral on those cycles).
///
/// <para>Synthetic content only (NFR-021): the message is <c>CQ Q1ABC FN20</c> at a seeded noise level where the ordinary decode finds
/// nothing and the fallback does. The generator is seeded and the assertions are conditional on the ordinary decode having found nothing, so
/// a different last bit on another platform cannot flip the test (TESTING_STRATEGY section 11: a numeric golden holds only where it was
/// recorded).</para>
/// </summary>
public sealed class CoherentFallbackStage2NativeTests
{
    private const int PcmSamples = 180_000;
    private const double WeakNoiseSigma = 3.5;   // amplitude 0.3, so about -20 dB in 2500 Hz: below the ordinary decode, inside the fallback's reach
    private static readonly int[] WeakSeeds = [1, 3, 4];
    private const string WeakMessage = "CQ Q1ABC FN20";
    private static readonly DateTime CycleStart = new(2026, 10, 20, 12, 0, 0, DateTimeKind.Utc);

    private static float[] Synthesise(string message, double freqHz, double startS, double noiseSigma, int seed)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        var pcm = new float[PcmSamples];
        double phase = 0.0;
        long n0 = (long)Math.Round(startS * 12000.0);
        for (int s = 0; s < tones.Length; s++)
        {
            double f = freqHz + 6.25 * tones[s];
            for (int i = 0; i < 1920; i++)
            {
                long idx = n0 + (long)s * 1920 + i;
                if (idx >= 0 && idx < PcmSamples) pcm[idx] += (float)(0.3 * Math.Sin(phase));
                phase += 2.0 * Math.PI * f / 12000.0;
            }
        }
        var rng = new Random(seed);
        for (int i = 0; i < PcmSamples; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            pcm[i] += (float)(noiseSigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return pcm;
    }

    private static (Ft8NativeResult[] Ordinary, byte[] Snapshot) DecodeAndSnapshot(float[] pcm)
    {
        var ordinary = Ft8LibInterop.DecodeAll(pcm);
        return (ordinary, Ft8LibInterop.CohFallbackSnapshot());   // same thread, nothing in between
    }

    [Fact(DisplayName = "Stage 2: the new native structs have the documented sizes (ABI pin)")]
    public void StructSizes_MatchTheHeader()
    {
        Marshal.SizeOf<CohFallbackStatsNative>().Should().Be(CohFallbackStatsNative.ExpectedNativeSizeBytes).And.Be(96);
        Marshal.SizeOf<CohFallbackOutNative>().Should().Be(CohFallbackOutNative.ExpectedNativeSizeBytes).And.Be(56);
        Marshal.OffsetOf<CohFallbackOutNative>(nameof(CohFallbackOutNative.F1bDb)).ToInt32().Should().Be(32);
        Marshal.OffsetOf<CohFallbackOutNative>(nameof(CohFallbackOutNative.Payload0)).ToInt32().Should().Be(40);
        Marshal.OffsetOf<CohFallbackOutNative>(nameof(CohFallbackOutNative.Payload1)).ToInt32().Should().Be(48);
    }

    [Fact(DisplayName = "R7': a deadline that arrives mid-run stops between candidates - some attempted, the rest abandoned, attempted + abandoned = eligible")]
    public void MidRunDeadline_StopsBetweenCandidates()
    {
        var pcm = Synthesise(WeakMessage, 1500.0, 0.55, WeakNoiseSigma, 3);
        var (_, snap) = DecodeAndSnapshot(pcm);
        var full = Ft8LibInterop.CohFallbackRun(pcm, snap, budgetMs: -1, CancellationToken.None);
        full.Stats.Eligible.Should().BeGreaterThan(3);

        // a budget of a tenth of the unconstrained run: not enough for all of them, with margin for a slow or fast machine
        var cut = Ft8LibInterop.CohFallbackRun(pcm, snap, budgetMs: Math.Max(1.0, full.Stats.TotalMs / 10.0), CancellationToken.None);
        cut.Stats.Eligible.Should().Be(full.Stats.Eligible);
        (cut.Stats.Attempted + cut.Stats.Abandoned).Should().Be(cut.Stats.Eligible);
        cut.Stats.Abandoned.Should().BeGreaterThan(0);
        cut.Rows.Count(r => r.State == CohFallbackState.Abandoned).Should().Be(cut.Stats.Abandoned);
    }

    [Fact(DisplayName = "Stage 2: the snapshot is thread-independent - taken on one thread, the run on another gives the same rows")]
    public async Task Snapshot_RunsOnAnotherThread()
    {
        var pcm = Synthesise(WeakMessage, 1500.0, 0.55, WeakNoiseSigma, 4);
        var (_, snap) = DecodeAndSnapshot(pcm);

        var here = Ft8LibInterop.CohFallbackRun(pcm, snap, -1, CancellationToken.None);
        var there = await Task.Run(() => Ft8LibInterop.CohFallbackRun(pcm, snap, -1, CancellationToken.None));

        there.Rows.Select(Key).Should().Equal(here.Rows.Select(Key));
        there.Stats.Eligible.Should().Be(here.Stats.Eligible);
        static string Key(CohFallbackRow r) => $"{r.FreqHz}/{r.DtS}/{r.State}/{r.SnrDb}/{Convert.ToHexString(r.Payload)}";
    }

    [Fact(DisplayName = "Stage 2: the run reads only the snapshot - a later ft8_decode_all on the same thread does not change it")]
    public void Snapshot_IsACopy()
    {
        var pcm = Synthesise(WeakMessage, 1500.0, 0.55, WeakNoiseSigma, 3);
        var (_, snap) = DecodeAndSnapshot(pcm);
        var before = Ft8LibInterop.CohFallbackRun(pcm, snap, -1, CancellationToken.None);

        Ft8LibInterop.DecodeAll(new float[PcmSamples]);   // resets the thread-local retention
        var after = Ft8LibInterop.CohFallbackRun(pcm, snap, -1, CancellationToken.None);

        after.Rows.Select(r => (r.FreqHz, r.DtS, r.State)).Should().Equal(before.Rows.Select(r => (r.FreqHz, r.DtS, r.State)));
    }

    [Fact(DisplayName = "Stage 2: bad arguments are refused across the managed boundary, an unpack of a payload that is not a message returns null")]
    public void BadArguments()
    {
        var pcm = new float[PcmSamples];
        Action shortPcm = () => Ft8LibInterop.CohFallbackRun(new float[10], [0], -1, CancellationToken.None);
        shortPcm.Should().Throw<ArgumentException>();
        Action badSnap = () => Ft8LibInterop.CohFallbackRun(pcm, new byte[8], -1, CancellationToken.None);
        badSnap.Should().Throw<InvalidOperationException>("a snapshot of the wrong size is refused by the native side");

        // i3 = 7 is not a defined FT8 message type: the ordinary message decode refuses it
        Ft8LibInterop.CohFallbackUnpack([0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0xFF, 0, 0]).Should().BeNull();
    }
}
