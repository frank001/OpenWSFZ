using System.Reflection;
using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// T1-ROUND0 (FR-151, FR-153), against the REAL native library. Round 0's tier-B take rule and the fail-list rule are two small pure functions with test exports
/// (<c>ftz_b_take_rule</c>, <c>ftz_gated_out_decoded</c>; design D4: a round-0 GATED_OUT row, an F1b above T1 on a CRC-valid new payload, cannot be synthesised on demand), tested
/// here for every combination of round and flag; the whole cycle is tested for the property that must hold either way: with both flags on, no row is published twice, and a
/// cycle with no GATED_OUT row is byte-identical to the flags off. Synthetic Q-prefix content only (NFR-021). No delay anywhere (TESTING_STRATEGY section 11).
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class PrimaryUngatedTests : IDisposable
{
    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    [Theory(DisplayName = "FR-151: T1 flag off: round 0 takes an F1b-passed tier-B row only; a GATED_OUT row is not taken, whatever the residual flag says, and is in the fail list")]
    [InlineData(false)]
    [InlineData(true)]
    public void FlagOff_Round0_TakesOnlyPassedRows(bool residualUngated)
    {
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: true, residualUngated, primaryUngated: false).Should().Be((true, false), "an F1b-passed row is taken and not marked ungated");
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated, primaryUngated: false).Should().Be((false, false), "a GATED_OUT row is not taken in round 0");
        Ft8LibInterop.LeanGatedOutDecoded(0, residualUngated, primaryUngated: false).Should().BeFalse("it stays in the fail list");
    }

    [Theory(DisplayName = "FR-151: T2 flag on: round 0 takes a GATED_OUT row and marks it ungated; the fail list counts it as decoded; an F1b-passed row is unchanged")]
    [InlineData(false)]
    [InlineData(true)]
    public void FlagOn_Round0_TakesGatedOutRows(bool residualUngated)
    {
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated, primaryUngated: true).Should().Be((true, true), "taken, and published only because of the ungating");
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: true, residualUngated, primaryUngated: true).Should().Be((true, false), "a passed row is not marked ungated");
        Ft8LibInterop.LeanGatedOutDecoded(0, residualUngated, primaryUngated: true).Should().BeTrue();
    }

    [Fact(DisplayName = "FR-153: a round-0 row published only because of the primary ungating carries the ungated mark that the n_ungated counters count; with the flag off, or with only the residual flag, round 0 marks nothing")]
    public void Round0_UngatedMark_IsSetOnlyByThePrimaryFlag()
    {
        // ungated_out is the mark the publish step copies to the hit, and the hit's mark is what the cycle's and the round's n_ungated counters count (ftz_decoder.c, the publish loop)
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated: false, primaryUngated: true).Ungated.Should().BeTrue("marked, so the existing counters count it");
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated: true, primaryUngated: true).Ungated.Should().BeTrue();
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated: false, primaryUngated: false).Ungated.Should().BeFalse("flag off: nothing published, nothing marked");
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: false, residualUngated: true, primaryUngated: false).Ungated.Should().BeFalse("the residual flag does not mark a round-0 row");
        Ft8LibInterop.LeanBTakeRule(0, f1bPassed: true, residualUngated: true, primaryUngated: true).Ungated.Should().BeFalse("a row that passed T1 is not an ungated row");
    }

    [Theory(DisplayName = "FR-151: T1/T2 the residual rounds follow only the residual flag, as before: the new flag changes nothing there")]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ResidualRounds_Unchanged(int round)
    {
        foreach (bool primary in new[] { false, true })
        {
            Ft8LibInterop.LeanBTakeRule(round, f1bPassed: false, residualUngated: false, primary).Should().Be((false, false));
            Ft8LibInterop.LeanBTakeRule(round, f1bPassed: false, residualUngated: true, primary).Should().Be((true, true));
            Ft8LibInterop.LeanBTakeRule(round, f1bPassed: true, residualUngated: false, primary).Should().Be((true, false));
            Ft8LibInterop.LeanGatedOutDecoded(round, residualUngated: false, primary).Should().BeFalse();
            Ft8LibInterop.LeanGatedOutDecoded(round, residualUngated: true, primary).Should().BeTrue();
        }
    }

    // ── T4 (FR-151) whole cycle ─────────────────────────────────────────────────────────────────────────────────────

    private static float[] LoadFixtureWav(string wavFileName)
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        string name = asm.GetManifestResourceNames().Single(n => n.EndsWith(wavFileName, StringComparison.OrdinalIgnoreCase));
        using Stream stream = asm.GetManifestResourceStream(name)!;
        return WavReader.Read(stream);
    }

    private static float[] Mix(params string[] fixtures)
    {
        var sum = new float[180_000];
        foreach (string f in fixtures)
        {
            float[] x = LoadFixtureWav(f);
            for (int i = 0; i < sum.Length; i++) sum[i] += x[i] / fixtures.Length;
        }
        return sum;
    }

    private static LeanCycleOutcome Lean(float[] pcm, bool primary, bool residual)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, ResidualUngated: residual, PrimaryUngated: primary));

    private static string Serialise(LeanCycleOutcome o)
        => string.Join("\n", o.Results.Select((r, i) => $"{r.FreqHz}|{BitConverter.SingleToInt32Bits(r.Dt):X8}|{r.Snr}|{r.Message}|{o.Tiers[i]}|{o.Rounds[i]}"));

    private static byte[] SaveHashState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    [Fact(DisplayName = "FR-151: T4 both flags on: no row is published twice, and a cycle with no GATED_OUT row is byte-identical to the flags off (the synth-qso fixtures and their mix)")]
    public void BothFlagsOn_NoRowTwice_AndCleanCyclesAreUnchanged()
    {
        byte[] start = SaveHashState();
        var inputs = new[]
        {
            LoadFixtureWav("synth-qso-01.wav"), LoadFixtureWav("synth-qso-02.wav"), LoadFixtureWav("synth-qso-03.wav"),
            Mix("synth-qso-01.wav", "synth-qso-02.wav", "synth-qso-03.wav"),
        };
        foreach (float[] pcm in inputs)
        {
            Ft8LibInterop.HashStateRestore(start);
            var off = Lean(pcm, primary: false, residual: false);
            Ft8LibInterop.HashStateRestore(start);
            var on = Lean(pcm, primary: true, residual: true);
            Ft8LibInterop.HashStateRestore(start);

            on.Stats.Error.Should().Be(LeanCycleStats.Ok);
            on.Results.Select(r => r.Message.TrimEnd()).Should().OnlyHaveUniqueItems("the per-cycle text de-duplication still removes duplicates");
            on.Stats.Ungated.Should().Be(0, "the clean fixtures have no GATED_OUT row, so nothing is published only because of the ungating");
            Serialise(on).Should().Be(Serialise(off));
        }
    }
}
