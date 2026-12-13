using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// PATH-LOG (FR-183), against the REAL native library: the per-result origin byte, and the path names it gives rows of the whole decoder. The fixtures are those of
/// START-CUT, OSD-RESCUE and OSD-WEAK (Q-prefix content only, NFR-021; seeded noise; no delay).
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class PathLogNativeTests : IDisposable
{
    private static readonly DateTime T0 = new(2026, 12, 13, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    private static float[] CutCycle() => StartCutRetryTests.Cycle(cutStart: true, -17.0);

    private static LeanCycleParams Request(bool origin) => new(2, Rounds: true, Thin: Ft8Decoder.LeanThin, TimeOsr: Ft8Decoder.LeanTimeOsr,
        FreqOsr: Ft8Decoder.LeanFreqOsr, SkipFits: true, StartRetry: true, OsdRescue: true, OsdWeak: true, WantOrigin: origin);

    private static string Serialise(LeanCycleOutcome o)
        => string.Join("\n", o.Results.Select((r, i) => $"{r.FreqHz}|{BitConverter.SingleToInt32Bits(r.Dt):X8}|{r.Snr}|{r.Message}|{o.Tiers[i]}|{o.Rounds[i]}"));

    [Fact(DisplayName = "FR-183: the origin buffer changes no row, tier or round, is empty when not asked for, and is the same at the round-0 hand-off")]
    public void Origin_ChangesNothing()
    {
        float[][] cycles = [OsdRescueNativeTests.IntactCycle(), CutCycle(), OsdRescueNativeTests.DamagedCycle(), OsdWeakNativeTests.WeakCycle()];
        var saved = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.DecodeLeanCycle(cycles[0], Request(false));
        Ft8LibInterop.HashStateSave(saved);
        foreach (float[] pcm in cycles)
        {
            Ft8LibInterop.HashStateRestore(saved);
            var without = Ft8LibInterop.DecodeLeanCycle(pcm, Request(false));
            Ft8LibInterop.HashStateRestore(saved);
            LeanRound0? round0 = null;
            var with = Ft8LibInterop.DecodeLeanCycle(pcm, Request(true), r => round0 = r);

            Serialise(with).Should().Be(Serialise(without));
            without.Origins.Should().BeEmpty();
            with.Origins.Should().HaveCount(with.Results.Length);
            for (int i = 0; i < with.Results.Length; i++)
            {
                if (with.Tiers[i] == LeanTier.Osd) with.Origins[i].Should().BeOneOf(LeanOrigin.OsdRescue, LeanOrigin.OsdWeak);
                else with.Origins[i].Should().BeOneOf(LeanOrigin.None, LeanOrigin.StartCut);
            }
            int n0 = with.Rounds.Count(r => r == 0);
            round0!.Origins.Should().Equal(with.Origins.Take(n0));
        }
    }

    [Theory(DisplayName = "FR-183: the tags are those of the step that made each row")]
    [InlineData("intact", LeanTier.A, LeanOrigin.None)]
    [InlineData("cut", LeanTier.A, LeanOrigin.StartCut)]
    [InlineData("damaged", LeanTier.Osd, LeanOrigin.OsdRescue)]
    [InlineData("weak", LeanTier.Osd, LeanOrigin.OsdWeak)]
    public void Origin_NamesTheStep(string fixture, byte tier, byte origin)
    {
        // Each fixture was built for its own request: the start-cut and rescue ones for the default grid without tier B, the weak one for the decoder's grid.
        var plain = new LeanCycleParams(2, NoTierB: true, StartRetry: true, OsdRescue: true, WantOrigin: true);
        (float[] pcm, LeanCycleParams request) = fixture switch
        {
            "intact" => (OsdRescueNativeTests.IntactCycle(), plain), "cut" => (CutCycle(), plain),
            "damaged" => (OsdRescueNativeTests.DamagedCycle(), plain), _ => (OsdWeakNativeTests.WeakCycle(), Request(true)),
        };

        var o = Ft8LibInterop.DecodeLeanCycle(pcm, request);

        int row = Array.FindIndex(o.Results, r => r.Message.TrimEnd() == "CQ Q1ABC JO22");
        row.Should().BeGreaterThanOrEqualTo(0);
        (o.Tiers[row], o.Origins[row]).Should().Be((tier, origin));
    }

    [Theory(DisplayName = "FR-183: through the whole decoder a row carries its path name, round 0 and the full pass")]
    [InlineData("cut", DecodePath.StartCut)]
    [InlineData("damaged", DecodePath.OsdRescue)]
    [InlineData("weak", DecodePath.OsdWeak)]
    public async Task Decoder_NamesThePath(string fixture, DecodePath path)
    {
        var d = new Ft8Decoder(new FakeClock(T0));
        if (fixture != "weak") d.SetEffort(DecoderEffort.Fast);   // as the rescue's own whole-decoder tests: tier B would take these signals first
        d.SetStartCutRetry(true);
        d.SetOsdRescue(true);
        d.SetOsdWeak(true);
        // An earlier cycle so that the call is "heard" (FR-172); the intact one is also the plain tier-A row.
        var first = await d.DecodeAsync(OsdWeakNativeTests.StrongCycle(), T0, null);
        first.Should().ContainSingle().Which.DecodedBy.Should().Be(DecodePath.A);

        float[] pcm = fixture switch { "cut" => CutCycle(), "damaged" => OsdRescueNativeTests.DamagedCycle(), _ => OsdWeakNativeTests.WeakCycle() };
        var rows = await d.DecodeAsync(pcm, T0.AddSeconds(15), null);

        var row = rows.Should().ContainSingle(r => r.Message == "CQ Q1ABC JO22").Subject;
        row.DecodedBy.Should().Be(path);
        row.DecodeRound.Should().Be(0);
        row.PartialPass.Should().BeFalse();
    }
}
