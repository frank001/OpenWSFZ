using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// OSD-RESCUE3 (FR-185, FR-186), against the REAL native library: the order-3 search on caller-built likelihoods, and the flag and origin byte on the constructed
/// cycles of <see cref="OsdRescueNativeTests"/>. Random payloads and Q-prefix content only (NFR-021; the junk words are only counted, never written out); seeded; no delay.
/// <para>
/// The caller-built vectors give the 91 systematic positions the magnitude <c>Strong</c> and the 83 parity positions <c>Weak</c>, so the most reliable basis is the
/// message and CRC bits themselves and a wrong sign there is one basis bit to flip.
/// </para>
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class OsdRescue3NativeTests : IDisposable
{
    private const int   K = 91;
    private const int   N = 174;
    private const int   PayloadBits = 77;
    private const float Strong = 2.0f;
    private const float Weak = 1.0f;

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    private static byte[] Codeword(byte[] payload77)
        => TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(payload77)).Select(b => (byte)b).ToArray();

    private static byte[] RandomCodeword(int seed)
    {
        var rng = new Random(seed);
        return Codeword(Enumerable.Range(0, PayloadBits).Select(_ => (byte)rng.Next(2)).ToArray());
    }

    /// <summary>Signs from <paramref name="basisFrom"/> on the 91 basis positions and from <paramref name="parityFrom"/> on the rest.</summary>
    private static float[] Vector(byte[] basisFrom, byte[] parityFrom)
        => Enumerable.Range(0, N).Select(p => p < K ? (basisFrom[p] == 1 ? Strong : -Strong) : (parityFrom[p] == 1 ? Weak : -Weak)).ToArray();

    /// <summary><paramref name="codeword"/> with <paramref name="wrong"/> basis signs inverted.</summary>
    private static float[] Damaged(byte[] codeword, int wrong)
    {
        float[] llr = Vector(codeword, codeword);
        foreach (int p in new[] { 5, 33, 71, 88 }.Take(wrong)) llr[p] = -llr[p];
        return llr;
    }

    private static double Distance(float[] llr, byte[] word)
        => Enumerable.Range(0, N).Where(p => (word[p] == 1) != (llr[p] > 0)).Sum(p => (double)Math.Abs(llr[p]));

    [Theory(DisplayName = "FR-185: a codeword with 0 to 3 wrong basis bits is returned by order 3 with that flip count, and by order 2 only up to 2")]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void Order3_ReachesThreeWrongBasisBits(int wrong)
    {
        for (int seed = 0; seed < 5; seed++)
        {
            byte[] codeword = RandomCodeword(seed);
            float[] llr = Damaged(codeword, wrong);

            var order3 = Ft8LibInterop.LeanOsd3(llr);

            order3.Should().NotBeNull();
            order3!.Value.Codeword.Should().Equal(codeword);
            order3.Value.Flips.Should().Be(wrong);
            if (wrong <= 2) Ft8LibInterop.LeanOsd(llr).Should().Equal(codeword);
            else (Ft8LibInterop.LeanOsd(llr) ?? []).Should().NotEqual(codeword, "order 2 cannot reach it");
        }
    }

    [Fact(DisplayName = "FR-185: four wrong basis bits are out of reach")]
    public void Order3_DoesNotReachFour()
    {
        byte[] codeword = RandomCodeword(1);

        (Ft8LibInterop.LeanOsd3(Damaged(codeword, 4))?.Codeword ?? []).Should().NotEqual(codeword);
    }

    [Fact(DisplayName = "FR-185: order 3 never returns a farther word than order 2, and returns order 2's word unless it needed three flips")]
    public void Order3_KeepsOrder2sWordUnlessStrictlyNearer()
    {
        var rng = new Random(17);
        int three = 0, fewer = 0;
        for (int trial = 0; trial < 60; trial++)
        {
            byte[] codeword = RandomCodeword(100 + trial);
            float noise = trial < 30 ? 1.3f : 2.5f;
            float[] llr = codeword.Select(b => (b == 1 ? 1f : -1f) + (float)(rng.NextDouble() * 2.0 - 1.0) * noise).ToArray();

            byte[]? order2 = Ft8LibInterop.LeanOsd(llr);
            var order3 = Ft8LibInterop.LeanOsd3(llr);
            if (order2 is null) continue;

            order3.Should().NotBeNull();
            Distance(llr, order3!.Value.Codeword).Should().BeLessThanOrEqualTo(Distance(llr, order2));
            if (order3.Value.Flips == 3) three++;
            else { order3.Value.Codeword.Should().Equal(order2); fewer++; }
        }

        three.Should().BeGreaterThan(0, "otherwise the property was tested on one side only");
        fewer.Should().BeGreaterThan(0, "otherwise the property was tested on one side only");
    }

    /// <summary>A CRC-valid payload difference whose 91 message and CRC bits differ in only 4 or 5 places.</summary>
    private static byte[] NearDifference()
    {
        for (int a = 0; a < PayloadBits; a++)
        for (int b = a; b < PayloadBits; b++)
        for (int c = b; c < PayloadBits; c++)
        {
            var diff = new byte[PayloadBits];
            diff[a] = diff[b] = diff[c] = 1;
            int weight = TestFt8Encoder.AppendCrc14(diff).Count(x => x != 0);
            if (weight is 4 or 5) return diff;
        }
        throw new InvalidOperationException("No near pair of CRC-valid words.");
    }

    [Theory(DisplayName = "FR-185: of two CRC-valid words in reach the smaller soft distance wins, whichever order it is")]
    [InlineData(true)]
    [InlineData(false)]
    public void SmallerSoftDistanceWins(bool parityOfTheOrder3Word)
    {
        var rng = new Random(5);
        byte[] payload = Enumerable.Range(0, PayloadBits).Select(_ => (byte)rng.Next(2)).ToArray();
        byte[] diff = NearDifference();
        byte[] far = Codeword(payload);                                                        // three flips from the basis signs
        byte[] near = Codeword(payload.Zip(diff, (p, d) => (byte)(p ^ d)).ToArray());          // one or two
        int[] differ = Enumerable.Range(0, K).Where(p => far[p] != near[p]).ToArray();
        byte[] basis = (byte[])far.Clone();
        foreach (int p in differ.Take(3)) basis[p] = near[p];
        float[] llr = Vector(basis, parityOfTheOrder3Word ? far : near);

        var order3 = Ft8LibInterop.LeanOsd3(llr);

        Ft8LibInterop.LeanOsd(llr).Should().Equal(near, "order 2 sees only the near word");
        order3!.Value.Codeword.Should().Equal(parityOfTheOrder3Word ? far : near);
        order3.Value.Flips.Should().Be(parityOfTheOrder3Word ? 3 : differ.Length - 3);
        Distance(llr, order3.Value.Codeword).Should().BeLessThan(Distance(llr, parityOfTheOrder3Word ? near : far));
    }

    [Theory(DisplayName = "FR-186: the rescue reports origin OSD-RESCUE3 for a three-flip word and OSD-RESCUE for fewer")]
    [InlineData(0, LeanOrigin.OsdRescue)]
    [InlineData(1, LeanOrigin.OsdRescue)]
    [InlineData(2, LeanOrigin.OsdRescue)]
    [InlineData(3, LeanOrigin.OsdRescue3)]
    public void Rescue_ReportsTheOrigin(int wrong, byte origin)
    {
        byte[] codeword = RandomCodeword(2);

        var (start, payload, got) = Ft8LibInterop.LeanOsdRescue3(Damaged(codeword, wrong), maxIterations: 1);

        start.Should().Be(0);
        Enumerable.Range(0, PayloadBits).Select(i => (byte)((payload[i / 8] >> (7 - i % 8)) & 1)).Should().Equal(codeword.Take(PayloadBits));
        got.Should().Be(origin);
    }

    // ── The cycle ────────────────────────────────────────────────────────────

    private static LeanCycleOutcome Lean(float[] pcm, bool rescue, bool order3, bool weak = false, int threads = 2)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, NoTierB: !weak, StartRetry: true, OsdRescue: rescue, OsdWeak: weak,
            OsdRescueOrder3: order3, WantOrigin: true));

    private static string Serialise(LeanCycleOutcome o, Func<int, bool>? keep = null)
        => string.Join("\n", Enumerable.Range(0, o.Results.Length).Where(i => keep?.Invoke(i) ?? true)
            .Select(i => $"{o.Results[i].FreqHz}|{BitConverter.SingleToInt32Bits(o.Results[i].Dt):X8}|{o.Results[i].Snr}|{o.Results[i].Message}|{o.Tiers[i]}|{o.Rounds[i]}|{o.Origins[i]}"));

    [Theory(DisplayName = "FR-185: the order-3 flag without the rescue changes nothing, OSD-WEAK included")]
    [InlineData(false)]
    [InlineData(true)]
    public void Flag_WithoutTheRescue_ChangesNothing(bool weak)
    {
        float[][] cycles = [OsdRescueNativeTests.DamagedCycle(), OsdWeakNativeTests.WeakCycle()];
        var saved = new byte[Ft8LibInterop.HashStateSize()];
        Lean(OsdRescueNativeTests.IntactCycle(), rescue: false, order3: false);
        Ft8LibInterop.HashStateSave(saved);
        foreach (float[] pcm in cycles)
        {
            Ft8LibInterop.HashStateRestore(saved);
            var off = Lean(pcm, rescue: false, order3: false, weak);
            Ft8LibInterop.HashStateRestore(saved);
            var on = Lean(pcm, rescue: false, order3: true, weak);

            Serialise(on).Should().Be(Serialise(off));
            on.Stats.OsdAttempts.Should().Be(0);
        }
    }

    [Fact(DisplayName = "FR-186: with the flag, the rescue's rows carry origin 2 or 4, some of them 4, the other rows are unchanged, at any thread count")]
    public void Flag_AddsOrder3Rows()
    {
        float[] pcm = OsdRescueNativeTests.DamagedCycle();

        var off = Lean(pcm, rescue: true, order3: false);
        var on = Lean(pcm, rescue: true, order3: true);

        on.Stats.Error.Should().Be(LeanCycleStats.Ok);
        off.Origins.Should().NotContain(LeanOrigin.OsdRescue3);
        on.Origins.Should().Contain(LeanOrigin.OsdRescue3, "order 3 finds some CRC-valid word at nearly every failed strong candidate");
        Enumerable.Range(0, on.Results.Length).Where(i => on.Tiers[i] == LeanTier.Osd).Select(i => on.Origins[i])
            .Should().OnlyContain(o => o == LeanOrigin.OsdRescue || o == LeanOrigin.OsdRescue3);
        on.Results.Select(r => r.Message.TrimEnd()).Should().Contain("CQ Q1ABC JO22");
        Serialise(on, i => on.Tiers[i] != LeanTier.Osd).Should().Be(Serialise(off, i => off.Tiers[i] != LeanTier.Osd));
        foreach (int threads in new[] { 1, 4 })
            Serialise(Lean(pcm, rescue: true, order3: true, threads: threads)).Should().Be(Serialise(on));
    }
}
