using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// DR-2 step 2e (FR-108), against the REAL native library: the exact speedups of the fit (D2: the fast path and the reference path give the same bytes), the fit-skip
/// rule (D3), the residual accept rule (D4) and the two tidies (D5). Synthetic Q-prefix content only (NFR-021). No delay anywhere (TESTING_STRATEGY section 11).
/// </summary>
// Same collection as SubfeasNativeSpeedTests: the pool, the reference-mode flag and the park seam are process-global, and xunit runs collections in parallel.
[Collection("subfeas-native-pool")]
[Trait("Category", "RequiresNativeBinary")]
public sealed class LeanEngineFitCostTests(ITestOutputHelper output) : IDisposable
{
    private const string StrongMessage = "CQ Q1ABC JO22";
    private const string WeakMessage = "Q2DEF Q3GHI -07";

    public void Dispose()
    {
        Ft8LibInterop.SubfeasSetReferenceMode(false);
        Ft8LibInterop.LeanShutdown();
    }

    private static byte[] SaveHashState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    // ── D2: the fast path is bit-identical to the reference path ────────────────────────────────────────────────

    private static double Gauss(Random rng)
    {
        double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
        return Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
    }

    /// <summary>
    /// One 8-FSK message with a linear carrier drift at a known place, in seeded Gaussian noise. #328: the returned Dt is NOT the decoder's convention (which is
    /// start / 12000 + 0.16 s): it puts the signal about 3 100 samples from the fit's nominal start, outside its +-1 200 search range, so cases built on it test that the two
    /// fits agree WITHOUT a correlation peak. They are kept as FIT-COST measured them; the cases with the signal inside the search range are <see cref="InRangeCases"/>.
    /// </summary>
    private static (float[] Pcm, byte[] Tones, float Dt, float FreqHz) Signal(int seed, double freqHz, int startSample, double amp, double sigma, double driftHz, string message)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        var pcm = new float[180_000];
        double phase = 0.0;
        for (int sym = 0; sym < 79; sym++)
            for (int i = 0; i < 1920; i++)
            {
                long idx = startSample + (long)sym * 1920 + i;
                double f = freqHz + 6.25 * tones[sym] + driftHz * ((sym * 1920.0 + i) / 151_680.0 - 0.5);
                if (idx >= 0 && idx < pcm.Length) pcm[idx] += (float)(amp * Math.Sin(phase));
                phase += 2.0 * Math.PI * f / 12000.0;
            }
        var rng = new Random(seed);
        for (int i = 0; i < pcm.Length; i++) pcm[i] += (float)(sigma * Gauss(rng));
        // the decoder's published dt convention is (start sample / 12000 - 0.1 s) at most; the fit searches +-100 ms around it, so a small offset is realistic
        return (pcm, tones, (float)(startSample / 12000.0 - 0.1 + ((seed % 7) - 3) * 0.004), (float)Math.Round(freqHz + ((seed % 5) - 2)));
    }

    /// <summary>One grid step of each of the fit's own searches (subfeas_fit.h): the bars of check C1 (spec-fit-cost.md section 5).</summary>
    private const double DtBarS = 0.001, DfBarHz = 12000.0 / 262144.0, FdotBarHzPerS = 0.005, ResidualBarDb = 0.1, GridSlack = 1e-9;

    internal static (float[] Pcm, byte[] Tones, float Dt, float FreqHz, string Label)[] FitCases()
    {
        var cases = new List<(float[] Pcm, byte[] Tones, float Dt, float FreqHz, string Label)>();
        for (int n = 0; n < 36; n++)
        {
            double freq = 300.0 + (n * 61) % 2500;
            int start = 1_000 + (n * 997) % 9_000;
            double amp = 0.02 + 0.015 * (n % 7);
            double sigma = 0.01 + 0.012 * (n % 5);
            double drift = ((n % 9) - 4) * 0.08;
            string msg = n % 2 == 0 ? StrongMessage : WeakMessage;
            var s = Signal(100 + n, freq, start, amp, sigma, drift, msg);
            cases.Add((s.Pcm, s.Tones, s.Dt, s.FreqHz, $"seed {100 + n}: {freq:F0} Hz, start {start}, amp {amp:F3}, sigma {sigma:F3}, drift {drift:F2}"));
        }
        // the step 2c fixture (a strong signal and a masked weak one in noise): fit both published positions
        float[] fixture = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start0 = SaveHashState();
        var decoded = Ft8LibInterop.DecodeLeanCycle(fixture, new LeanCycleParams(2, Rounds: true));
        Ft8LibInterop.HashStateRestore(start0);
        decoded.Results.Length.Should().BeGreaterThanOrEqualTo(2, "precondition: the fixture decodes both messages");
        foreach (var r in decoded.Results)
        {
            var tones = new byte[79];
            Ft8LibInterop.EncodeMessage(r.Message.TrimEnd(), tones);
            cases.Add((fixture, tones, r.Dt, r.FreqHz, $"fixture {r.Message.TrimEnd()}"));
        }
        cases.Count.Should().BeGreaterThanOrEqualTo(30);
        return [.. cases];
    }

    private const int InRangeCasesPerGroup = 6;

    /// <summary>
    /// #328 (R4): signals INSIDE the fit's search range (Dt = start / 12000 + 0.16 s, a few ms off), in four groups of <see cref="InRangeCasesPerGroup"/>: every search position
    /// wholly inside the window; starting before it; ending after it (in both, no position wholly inside); and straddling (some positions wholly inside, some not).
    /// </summary>
    private static IEnumerable<(string Group, float[] Pcm, byte[] Tones, float Dt, float FreqHz, string Label)> InRangeCases()
    {
        var groups = new (string Group, int[] Starts)[]
        {
            ("inside",     [2_000, 6_000, 12_000, 18_000, 24_000, 26_500]),
            ("early",      [-2_400, -6_000, -10_000, -14_000, -19_000, -22_800]),
            ("late",       [29_900, 31_200, 33_000, 35_000, 38_000, 40_000]),
            ("straddling", [-900, -300, 600, 27_600, 28_300, 29_000]),
        };
        int n = 0;
        foreach (var (group, starts) in groups)
            foreach (int start in starts)
            {
                double amp = 0.02 + 0.015 * (n % 7), sigma = 0.01 + 0.012 * (n % 5), drift = ((n % 9) - 4) * 0.08;
                var s = Signal(300 + n, 300.0 + (n * 97) % 2500, start, amp, sigma, drift, n % 2 == 0 ? StrongMessage : WeakMessage);
                float dt = (float)(start / 12000.0 + 0.16 + ((n % 7) - 3) * 0.004);
                yield return (group, s.Pcm, s.Tones, dt, s.FreqHz, $"{group} seed {300 + n}: start {start}, amp {amp:F3}, sigma {sigma:F3}, drift {drift:F2}");
                n++;
            }
    }

    /// <summary>How many of a fit's 201 time positions hold the whole signal inside the window (the rule of shim 20260087), from its decoded Dt.</summary>
    private static int PositionsWhollyInside(float dt)
    {
        double nominal = (double)dt - 0.16;
        int baseStart = (int)(nominal * 12000.0 + (nominal >= 0 ? 0.5 : -0.5)), n = 0;
        for (int k = -100; k <= 100; k++)
        {
            int start = baseStart + k * 12;
            if (start >= 0 && start + 151_680 <= 180_000) n++;
        }
        return n;
    }

    /// <summary>Sum of (pcm - shat)^2 over [from, from + 151 680), the part of it inside the window (#328: a fitted start may lie outside).</summary>
    private static double ResidualEnergy(float[] pcm, float[] shat, int from)
    {
        double e = 0.0;
        for (int i = Math.Max(0, from); i < from + 151_680 && i < pcm.Length; i++) { double d = (double)pcm[i] - shat[i]; e += d * d; }
        return e;
    }

    [Fact(DisplayName = "FR-108: FIT-COST C1: the FIT-COST fit and the reference fit (the D2 fit) agree: same return code on every case (38 signals, and #328's 24 with the signal inside the search range, inside, early, late and straddling); where compared |dt| <= 1 ms, |df| <= 1 bin, |fdot| <= 1 step, and the residual energy over the span within 0.1 dB. C2 (the |k3 - k1| distribution) is reported")]
    public void FitCost_Fit_AgreesWithTheReferenceFit_WithinTheGridSteps()
    {
        // "peakless" is FIT-COST's population (see Signal): the bars apply to those the build before #328 could fit at all (at least one position wholly inside the window)
        var cases = FitCases().Select(c => (Group: "peakless", c.Pcm, c.Tones, c.Dt, c.FreqHz, c.Label)).Concat(InRangeCases()).ToArray();
        var comparedByGroup = new Dictionary<string, int>();
        Ft8LibInterop.SubfeasPoolConfigure(1);
        int fitted = 0;
        double maxDt = 0, maxDf = 0, maxFdot = 0, maxDb = 0;
        var k3MinusK1 = new List<int>();
        var failures = new List<string>();
        var cpuRef = new System.Diagnostics.Stopwatch();
        var cpuNew = new System.Diagnostics.Stopwatch();
        foreach (var c in cases)
        {
            var (re, im) = Ft8LibInterop.SubfeasComputeAnalytic(c.Pcm);
            Ft8LibInterop.SubfeasSetReferenceMode(true);
            cpuRef.Start();
            var reference = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, c.Tones, c.Dt, c.FreqHz);
            cpuRef.Stop();
            Ft8LibInterop.SubfeasSetReferenceMode(false);
            cpuNew.Start();
            var fresh = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, c.Tones, c.Dt, c.FreqHz);
            cpuNew.Stop();

            if (fresh.ReturnCode != reference.ReturnCode) { failures.Add($"{c.Label}: return code {fresh.ReturnCode}, reference {reference.ReturnCode}"); continue; }
            if (reference.ReturnCode != 0) continue;
            int inside = PositionsWhollyInside(c.Dt);
            if (c.Group == "peakless" && inside == 0) continue;   // never compared before #328: no position was valid; with no peak in range the two searches need not agree
            if (c.Group == "inside") inside.Should().Be(201, c.Label);
            if (c.Group is "early" or "late") inside.Should().Be(0, c.Label);
            if (c.Group == "straddling") inside.Should().BeInRange(1, 200, c.Label);
            comparedByGroup[c.Group] = comparedByGroup.GetValueOrDefault(c.Group) + 1;
            fitted++;
            double dDt = Math.Abs(fresh.Params[0] - reference.Params[0]);
            double dDf = Math.Abs(fresh.Params[1] - reference.Params[1]);
            double dFd = Math.Abs(fresh.Params[2] - reference.Params[2]);
            int from = (int)reference.Params[3];
            double db = 10.0 * Math.Log10(ResidualEnergy(c.Pcm, fresh.Shat, from) / ResidualEnergy(c.Pcm, reference.Shat, from));
            maxDt = Math.Max(maxDt, dDt); maxDf = Math.Max(maxDf, dDf); maxFdot = Math.Max(maxFdot, dFd); maxDb = Math.Max(maxDb, Math.Abs(db));
            k3MinusK1.Add((int)Math.Round((reference.Params[0] * 12000.0 - reference.Params[4]) / 12.0));
            if (dDt > DtBarS + GridSlack) failures.Add($"{c.Label}: |dt| {dDt * 1000:F3} ms > 1 ms");
            if (dDf > DfBarHz + GridSlack) failures.Add($"{c.Label}: |df| {dDf:F4} Hz > 1 bin");
            if (dFd > FdotBarHzPerS + GridSlack) failures.Add($"{c.Label}: |fdot| {dFd:F4} Hz/s > 1 step");
            if (Math.Abs(db) > ResidualBarDb) failures.Add($"{c.Label}: residual energy {db:+0.000;-0.000} dB against the reference (bar 0.1 dB)");
        }
        comparedByGroup.GetValueOrDefault("peakless").Should().Be(35, "FIT-COST's population, as before #328");
        foreach (string group in new[] { "inside", "early", "late", "straddling" })
            comparedByGroup.GetValueOrDefault(group).Should().Be(InRangeCasesPerGroup, "every {0} case is compared", group);
        output.WriteLine($"C1: compared by group: {string.Join(", ", comparedByGroup.Select(g => $"{g.Key} {g.Value}"))}");
        output.WriteLine($"C1: {fitted} of {cases.Length} compared; max |dt| {maxDt * 1000:F3} ms, max |df| {maxDf:F4} Hz, max |fdot| {maxFdot:F4} Hz/s, worst residual {maxDb:F4} dB");
        output.WriteLine($"C2: |k3 - k1| on the reference path, counts by value: {string.Join(", ", k3MinusK1.Select(Math.Abs).GroupBy(v => v).OrderBy(g => g.Key).Select(g => $"{g.Key}: {g.Count()}"))}; cases >= 8: {k3MinusK1.Count(v => Math.Abs(v) >= 8)}");
        output.WriteLine($"timing (wall, reported not asserted): reference {cpuRef.ElapsedMilliseconds / (double)cases.Length:F0} ms, FIT-COST {cpuNew.ElapsedMilliseconds / (double)cases.Length:F0} ms per fit");
        failures.Should().BeEmpty("C1: every signal agrees within the bars (not loosened silently; a failure is reported to QA)");
    }

    // ── D3: the fit-skip rule ───────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-108: DR-2 2e D3: the fit-skip rule needs a failed candidate in [f - 50, f + 100] Hz of the result: tested at the window edges, with none, one inside and one outside")]
    public void FitNeeded_Rule()
    {
        Ft8LibInterop.LeanFitNeeded(1000f, [1000f]).Should().BeTrue("a failed candidate at the result");
        Ft8LibInterop.LeanFitNeeded(1000f, [950f]).Should().BeTrue("50 Hz below is inside");
        Ft8LibInterop.LeanFitNeeded(1000f, [949.9f]).Should().BeFalse();
        Ft8LibInterop.LeanFitNeeded(1000f, [1100f]).Should().BeTrue("100 Hz above is inside");
        Ft8LibInterop.LeanFitNeeded(1000f, [1100.1f]).Should().BeFalse();
        Ft8LibInterop.LeanFitNeeded(1000f, [400f, 1500f, 1080f]).Should().BeTrue("one inside among others outside");
        Ft8LibInterop.LeanFitNeeded(1000f, [400f, 1500f, 2400f]).Should().BeFalse("all outside");
        Ft8LibInterop.LeanFitNeeded(1000f, []).Should().BeFalse("no failed candidate: nothing may be hiding there");
        Ft8LibInterop.LeanFitNeeded(float.NaN, [1000f]).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-108: DR-2 2e D3 fixture A: a lone signal with no failed candidate near it is not fitted (the fit CPU is zero), and the published set is the same as with the rule off")]
    public void SkipRule_LoneSignal_SkipsTheFit_PublishedSetUnchanged()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(0f);
        byte[] start = SaveHashState();
        // a round-0 candidate list of one: the strong signal itself, so no candidate failed anywhere
        var off = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, MaxCandidates: 1, SkipFits: false));
        Ft8LibInterop.HashStateRestore(start);
        var on = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, MaxCandidates: 1, SkipFits: true));
        Ft8LibInterop.HashStateRestore(start);

        off.Stats.Rounds[1].Fits.Should().Be(1, "the rule off: the one result is fitted");
        on.Stats.Rounds[1].Fits.Should().Be(0);
        on.Stats.Rounds[1].FitSkipped.Should().Be(1, "the rule on: skipped");
        on.Stats.S3FitCpuUs.Should().Be(0, "no fit ran");
        on.Stats.RoundsRun.Should().Be(0);
        on.Results.Select(r => r.Message.TrimEnd()).Should().Equal(off.Results.Select(r => r.Message.TrimEnd()), "the published set is unchanged");
    }

    [Fact(DisplayName = "FR-108: DR-2 2e D3 fixture B: when the masked signal was never a candidate of round 0 the skipped fit WOULD have unmasked it: the rule loses it, the rule off finds it (what is lost, stated)")]
    public void SkipRule_MaskedSignalNeverACandidate_IsLost()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        var off = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, MaxCandidates: 1, SkipFits: false));
        Ft8LibInterop.HashStateRestore(start);
        var on = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, MaxCandidates: 1, SkipFits: true));
        Ft8LibInterop.HashStateRestore(start);

        off.Results.Select(r => r.Message.TrimEnd()).Should().Contain(WeakMessage, "without the rule the subtraction unmasks the weak signal");
        on.Results.Select(r => r.Message.TrimEnd()).Should().NotContain(WeakMessage, "with the rule the strong signal is not subtracted (no failed candidate near it), so the weak one stays masked: this is what the rule can lose");
        on.Results.Select(r => r.Message.TrimEnd()).Should().Contain(StrongMessage);
        on.Stats.Rounds[1].FitSkipped.Should().Be(1);
    }

    [Fact(DisplayName = "FR-108: DR-2 2e D3: at the default candidate cap the rule skips nothing on the step 2c fixture (its round 0 has failed candidates all over the band), and the output is byte-identical to the rule off")]
    public void SkipRule_DefaultCap_SkipsNothing_OnThisFixture()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        var off = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: false));
        Ft8LibInterop.HashStateRestore(start);
        var on = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: true));
        Ft8LibInterop.HashStateRestore(start);

        on.Stats.S3FitSkipped.Should().Be(0, "the rule needs a failed candidate near NO result to skip anything; here there is always one");
        Digest(on).Should().Be(Digest(off));
        output.WriteLine($"round-0 candidates {on.Stats.Rounds[0].Found}, fits skipped {on.Stats.S3FitSkipped}");
    }

    // ── the rule off restores step 2d ───────────────────────────────────────────────────────────────────────────

    /// <summary>The published rows of a cycle as text: every result's frequency, dt bits, snr, text, tier and round.</summary>
    private static string ResultRows(LeanCycleOutcome o)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < o.Results.Length; i++)
        {
            var r = o.Results[i];
            sb.Append(r.FreqHz).Append('|').Append(BitConverter.SingleToInt32Bits(r.Dt).ToString("X8")).Append('|').Append(r.Snr).Append('|').Append(r.Message.TrimEnd())
              .Append('|').Append(o.Tiers[i]).Append('|').Append(o.Rounds[i]).Append('\n');
        }
        return sb.ToString();
    }

    /// <summary>SHA-256 over every result (frequency, dt bits, snr, text, tier, round) and the residual bytes: two runs are "byte for byte" the same iff the digests are.</summary>
    internal static string Digest(LeanCycleOutcome o)
    {
        var sb = new StringBuilder(ResultRows(o));
        using var sha = SHA256.Create();
        sha.TransformBlock(Encoding.UTF8.GetBytes(sb.ToString()), 0, Encoding.UTF8.GetByteCount(sb.ToString()), null, 0);
        byte[] resid = o.Residual is null ? [] : MemoryMarshal.AsBytes(o.Residual.AsSpan()).ToArray();
        sha.TransformFinalBlock(resid, 0, resid.Length);
        return Convert.ToHexString(sha.Hash!);
    }

    /// <summary>
    /// The digest of the step 2c fixture's lean cycle (results, tiers, rounds and residual bytes) as the FIT-COST build (shim 20260086) produces it on Windows x64.
    /// It is recorded on that platform only (a numeric golden holds only where it was recorded: libm differs on arm64 and Linux), so it is asserted there only.
    /// FIT-COST RE-RECORDED it. OLD (the step 2d build, commit 6c746029, and the D2 build, shim 20260085): B66E5B0683BDBC56C0C7CEB45CD4B94271E2DC6E9FD98DF3598EC49B01CB5E3E.
    /// The published rows are unchanged (asserted in process against the reference fit, below); the residual bytes differ in the last float bits, because the envelope
    /// denominator and the smoothed tone track are computed differently (F3).
    /// </summary>
    private const string Digest2dWindowsX64 = "A387B253C224620312B3735C217116E68220665FA9EE8D351C18F35BDD9CC11A";

    /// <summary>Largest absolute difference between two residuals, in float PCM units.</summary>
    private static double MaxAbsDiff(float[] a, float[] b)
    {
        double m = 0.0;
        for (int i = 0; i < a.Length; i++) m = Math.Max(m, Math.Abs((double)a[i] - b[i]));
        return m;
    }

    [Fact(DisplayName = "FR-108: DR-2 2e D3 / FIT-COST: with the fit-skip rule off, the step 2c fixture's published rows equal those of the reference (D2) fit and its residual differs by float rounding only (in process, everywhere); its digest equals the re-recorded one (Windows x64 only)")]
    public void RuleOff_RestoresStep2d_ByteForByte()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        var fast = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: false));
        Ft8LibInterop.HashStateRestore(start);

        // In process, everywhere: the whole cycle with the reference fit (the D2 fit) against the whole cycle with the FIT-COST fit: the same published rows, and a residual
        // that differs by float rounding only (the bar is stated below; the measured value is printed).
        Ft8LibInterop.SubfeasSetReferenceMode(true);
        var reference = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: false));
        Ft8LibInterop.HashStateRestore(start);
        Ft8LibInterop.SubfeasSetReferenceMode(false);
        ResultRows(fast).Should().Be(ResultRows(reference), "the FIT-COST fit changes nothing the cycle publishes on this fixture");
        double maxDiff = MaxAbsDiff(fast.Residual!, reference.Residual!);
        output.WriteLine($"residual: max |FIT-COST - reference| = {maxDiff:E3} (float PCM units)");
        maxDiff.Should().BeLessThan(1e-4, "the residual differs by float rounding of the envelope only");

        output.WriteLine($"digest of this build: {Digest(fast)}; the reference fit's digest: {Digest(reference)}");
        if (OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64)
            Digest(fast).Should().Be(Digest2dWindowsX64, "the digest recorded for the FIT-COST build");
    }

    // ── operator threads setting (D7): the cap is 16 ────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-108: operator threads setting D7: a lean cycle at 16 threads is byte-identical to 1, 2, 4 and 8 threads (results, tiers, rounds and residual), and the effective worker count is 16")]
    public void SixteenThreads_ByteIdentical_AndEffective()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        var digests = new Dictionary<int, string>();
        foreach (int threads in new[] { 1, 2, 4, 8, 16 })
        {
            Ft8LibInterop.HashStateRestore(start);
            var o = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, Rounds: true, WantResidual: true));
            o.Stats.Error.Should().Be(LeanCycleStats.Ok);
            if (threads > 1) o.Stats.Threads.Should().Be(threads, "the pool has the configured worker count (the fixture has more than one candidate)");
            digests[threads] = Digest(o);
        }
        Ft8LibInterop.HashStateRestore(start);
        digests.Values.Distinct().Should().ContainSingle("byte-identical at 1, 2, 4, 8 and 16 threads");
    }

    [Fact(DisplayName = "FR-108: operator threads setting D7: memory of a 16-worker cycle against an 8-worker one (reported, not asserted); a value above 16 is clamped to 16 by the native side")]
    public void SixteenWorkers_MemoryAgainstEight()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        long Private() => System.Diagnostics.Process.GetCurrentProcess().PrivateMemorySize64;
        var delta = new Dictionary<int, long>();
        foreach (int threads in new[] { 8, 16 })
        {
            Ft8LibInterop.LeanShutdown();
            Ft8LibInterop.SubfeasPoolShutdown();
            long before = Private();
            Ft8LibInterop.SubfeasPoolConfigure(threads);
            var o = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, Rounds: true));
            long after = Private();
            Ft8LibInterop.HashStateRestore(start);
            o.Stats.Error.Should().Be(LeanCycleStats.Ok);
            delta[threads] = after - before;
        }
        int bytesPerFitWorkspace = Ft8LibInterop.SubfeasPoolGetStats()[6];
        output.WriteLine($"private memory after one cycle: 8 workers +{delta[8] / 1048576.0:F1} MB, 16 workers +{delta[16] / 1048576.0:F1} MB " +
                         $"(difference {(delta[16] - delta[8]) / 1048576.0:F1} MB); one fit workspace is {bytesPerFitWorkspace / 1048576.0:F1} MB and exists only while a fit runs, so the fit stage can hold up to 16 of them at 16 workers");

        var over = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(99, Rounds: true));
        Ft8LibInterop.HashStateRestore(start);
        over.Stats.Threads.Should().Be(16, "the native clamp is at 16");
    }

    // ── D5 (2): a non-fault error after partial chunks exports no half-subtracted residual ──────────────────────

    [Fact(DisplayName = "FR-108: DR-2 2e D5: a non-fault error after the first chunk of a round's fits returns the earlier rounds' results and NO residual buffer (it would be half-subtracted)")]
    public void ErrorAfterFirstChunk_ExportsNoResidual()
    {
        float[] pcm = LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp);
        byte[] start = SaveHashState();
        var ok = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true));
        Ft8LibInterop.HashStateRestore(start);
        var failed = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, InjectErrorRound: 2));
        Ft8LibInterop.HashStateRestore(start);

        ok.Residual.Should().NotBeNull("control: the cycle without the injected error returns a residual");
        failed.Stats.Error.Should().Be(LeanCycleStats.ErrNoMem);
        failed.Results.Select(r => r.Message.TrimEnd()).Should().Contain(StrongMessage).And.Contain(WeakMessage, "rounds 0 and 1 stand");
        failed.Residual.Should().BeNull("the buffer was being subtracted into when the error came: it is not a residual");
    }
}
