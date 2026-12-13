using System.Runtime.InteropServices;
using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// #328 (FR-133), against the REAL native library: a signal only partly inside the 15 s window is fitted and subtracted (the edge fit), a fit whose whole search range lies
/// inside the window is bit-identical with the edge fit on and off, the envelope is right at the window edge, the FT8 candidate search starts 13 symbols before the window, and
/// the edge fits are counted. Synthetic Q-prefix content only (NFR-021); no message text is printed. No delay anywhere (TESTING_STRATEGY section 11).
/// </summary>
// Same collection as the other fit tests: the pool, the reference-mode flag and the edge-fit seam are process-global, and xunit runs collections in parallel.
[Collection("subfeas-native-pool")]
[Trait("Category", "RequiresNativeBinary")]
public sealed class LeanEngineEdgeFitTests(ITestOutputHelper output) : IDisposable
{
    private const int PcmSamples = 180_000;
    private const int SymbolSamples = 1_920;
    private const int SignalSamples = 79 * SymbolSamples;                 // 151 680
    private const int DtReachSamples = 1_200;                             // the fit searches +-100 ms around its nominal start
    private const double FitTau0S = -0.16;                                // the fit's nominal start is decoded dt - 0.16 s (subfeas_fit.h)
    private const double SampleRate = 12_000.0;
    private const double CarrierHz = 1500.0;
    private const double Amp = 0.1;
    private const string Message = "CQ Q1ABC JO22";
    private const int Ft4 = 0, Ft8 = 1;                                   // ftx_protocol_t
    private const int StartEarly = -2_400, StartVeryEarly = -22_800, StartLate = 31_200;   // -0.2 s, -1.9 s, +2.6 s

    internal const string RecordedWavVariable = "OPENWSFZ_328_RECORDED_WAV";

    public void Dispose()
    {
        Ft8LibInterop.SubfeasSetEdgeFit(true);
        Ft8LibInterop.SubfeasSetReferenceMode(false);
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    // ── the exact signal model of the fit ──────────────────────────────────────────────────────────────────────────

    private static byte[] Tones(string message)
    {
        var tones = new byte[79];
        Ft8LibInterop.EncodeMessage(message, tones);
        return tones;
    }

    /// <summary>
    /// The fit's own template as a real signal (subfeas_fit.c: the tone track smoothed by the 3-symbol Gaussian pulse of BT 2.0, phase = cumulative frequency, then the carrier
    /// shift), at amplitude <see cref="Amp"/>. Sample i of the returned array is template sample i (the whole 12.64 s, wherever it is placed).
    /// </summary>
    private static float[] Template(byte[] tones, double carrierHz)
    {
        const int taps = 3 * SymbolSamples;
        var cumulative = new double[taps];
        double sigma = Math.Sqrt(Math.Log(2.0)) / (2.0 * Math.PI * 2.0), sum = 0.0;
        for (int i = 0; i < taps; i++)
        {
            double t = (i - taps / 2.0 + 0.5) / SymbolSamples;
            sum += Math.Exp(-(t * t) / (2.0 * sigma * sigma));
            cumulative[i] = sum;
        }
        for (int i = 0; i < taps; i++) cumulative[i] /= sum;

        double Cum(int m) => m < 0 ? 0.0 : m >= taps - 1 ? 1.0 : cumulative[m];
        var signal = new float[SignalSamples];
        double accumulated = 0.0;
        for (int i = 0; i < SignalSamples; i++)
        {
            int n = (taps - 1) / 2 + i;
            double tone = 0.0;
            for (int s = Math.Max(0, n / SymbolSamples - 3); s <= Math.Min(78, n / SymbolSamples); s++)
                tone += tones[s] * (Cum(n - s * SymbolSamples) - Cum(n - (s + 1) * SymbolSamples));
            accumulated += tone * 6.25;
            signal[i] = (float)(Amp * Math.Cos(2.0 * Math.PI * accumulated / SampleRate + 2.0 * Math.PI * carrierHz * (i / SampleRate)));
        }
        return signal;
    }

    /// <summary>The window's 15 s with the template starting at window sample <paramref name="start"/>; what falls outside is not there.</summary>
    private static float[] Place(float[] template, int start)
    {
        var pcm = new float[PcmSamples];
        for (int i = 0; i < template.Length; i++)
            if (start + i >= 0 && start + i < PcmSamples) pcm[start + i] = template[i];
        return pcm;
    }

    /// <summary>The decoded dt a caller would pass for a signal at <paramref name="start"/>, 8 ms off so the time search has something to find.</summary>
    private static float DecodedDt(int start) => (float)((start + 96) / SampleRate - FitTau0S);

    private static double Energy(float[] x) => x.Sum(v => (double)v * v);

    private static double ResidualFraction(float[] pcm, float[] shat)
    {
        double e = 0.0;
        for (int i = 0; i < pcm.Length; i++) { double d = (double)pcm[i] - shat[i]; e += d * d; }
        return e / Energy(pcm);
    }

    /// <summary>The fit's nominal start sample, as subfeas_fit.c computes it.</summary>
    private static int BaseStart(float decodedDt)
    {
        double nominal = (double)decodedDt + FitTau0S;
        return (int)(nominal * SampleRate + (nominal >= 0 ? 0.5 : -0.5));
    }

    private enum Range { Inside, Straddling, Outside }

    /// <summary>Where a fit's search range lies against the rule of 39b4fe99 (the whole segment inside the window).</summary>
    private static Range RangeOf(float decodedDt)
    {
        int b = BaseStart(decodedDt), valid = 0;
        for (int k = -100; k <= 100; k++)
        {
            int start = b + k * 12;
            if (start >= 0 && start + SignalSamples <= PcmSamples) valid++;
        }
        return valid == 201 ? Range.Inside : valid == 0 ? Range.Outside : Range.Straddling;
    }

    // ── 1.1: a signal partly outside the window is fitted and subtracted ──────────────────────────────────────────

    [Theory(DisplayName = "FR-133: a zero-noise signal starting at -0.2 s, -1.9 s or +2.6 s is fitted and leaves at most 1 % of its in-window energy, in both fit modes; positive control: with the edge fit off the same input has no valid fit (-3)")]
    [InlineData(StartEarly, false)]
    [InlineData(StartVeryEarly, false)]
    [InlineData(StartLate, false)]
    [InlineData(StartEarly, true)]
    [InlineData(StartVeryEarly, true)]
    [InlineData(StartLate, true)]
    public void EdgeSignal_IsFittedAndSubtracted(int start, bool referenceMode)
    {
        byte[] tones = Tones(Message);
        float[] pcm = Place(Template(tones, CarrierHz), start);
        var (re, im) = Ft8LibInterop.SubfeasComputeAnalytic(pcm);
        Ft8LibInterop.SubfeasPoolConfigure(1);
        Ft8LibInterop.SubfeasSetReferenceMode(referenceMode);

        var on = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, DecodedDt(start), (float)CarrierHz);
        Ft8LibInterop.SubfeasSetEdgeFit(false);
        var off = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, DecodedDt(start), (float)CarrierHz);
        Ft8LibInterop.SubfeasSetEdgeFit(true);

        off.ReturnCode.Should().Be(Ft8LibInterop.SubfeasRcNoFit, "positive control: no position of this search range has the whole signal inside the window");
        on.ReturnCode.Should().Be(0);
        double fraction = ResidualFraction(pcm, on.Shat);
        output.WriteLine($"start {start}, reference {referenceMode}: residual fraction {fraction:E3}, fitted start {on.Params[3]:F0}");
        fraction.Should().BeLessThanOrEqualTo(0.01, "the fit's own self-test bar for a zero-noise exact-model round trip, applied to the in-window part");
        ((int)on.Params[3]).Should().BeInRange(start - 120, start + 120, "within 10 ms of where the signal is");
        int from = (int)on.Params[3], to = from + SignalSamples;
        for (int i = 0; i < PcmSamples; i++)
            if (i < from || i >= to) on.Shat[i].Should().Be(0f, "nothing is written outside the fitted signal");
    }

    // ── 1.3: the envelope at the window edge ──────────────────────────────────────────────────────────────────────

    [Theory(DisplayName = "FR-133: for a signal starting at -0.2 s the fitted gain over the first 0.16 s inside the window is within 10 % of the synthesised gain")]
    [InlineData(false)]
    [InlineData(true)]
    public void Envelope_AtTheEdge_HasTheTrueGain(bool referenceMode)
    {
        byte[] tones = Tones(Message);
        float[] pcm = Place(Template(tones, CarrierHz), StartEarly);
        var (re, im) = Ft8LibInterop.SubfeasComputeAnalytic(pcm);
        Ft8LibInterop.SubfeasPoolConfigure(1);
        Ft8LibInterop.SubfeasSetReferenceMode(referenceMode);

        var fit = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, DecodedDt(StartEarly), (float)CarrierHz);
        fit.ReturnCode.Should().Be(0);

        // the gain is the projection of the fitted signal on the synthesised one: 1 when the envelope is right
        double Gain(int from, int count)
        {
            double dot = 0.0, energy = 0.0;
            for (int i = from; i < from + count; i++) { dot += (double)fit.Shat[i] * pcm[i]; energy += (double)pcm[i] * pcm[i]; }
            return dot / energy;
        }
        double first = Gain(0, SymbolSamples), edge = Gain(0, 240);
        output.WriteLine($"reference {referenceMode}: gain over the first 0.16 s {first:F4}, over the first 20 ms {edge:F4}, over the next 0.16 s {Gain(SymbolSamples, SymbolSamples):F4}");
        first.Should().BeInRange(0.9, 1.1);
    }

    // ── 1.2: a fully inside fit is bit-identical with the edge fit on and off ─────────────────────────────────────

    private static bool SameBits(float[] a, float[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));
    private static bool SameBits(double[] a, double[] b) => MemoryMarshal.AsBytes(a.AsSpan()).SequenceEqual(MemoryMarshal.AsBytes(b.AsSpan()));

    private static bool FitIsIdentical(float[] re, float[] im, byte[] tones, float dt, float freqHz)
    {
        var on = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, dt, freqHz);
        Ft8LibInterop.SubfeasSetEdgeFit(false);
        var off = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, dt, freqHz);
        Ft8LibInterop.SubfeasSetEdgeFit(true);
        return on.ReturnCode == off.ReturnCode && SameBits(on.Shat, off.Shat) && SameBits(on.Params, off.Params);
    }

    [Theory(DisplayName = "FR-133: every fit whose whole search range lies inside the window gives bit-identical out_shat and out_params with the edge fit on and off")]
    [InlineData(false)]
    [InlineData(true)]
    public void FullyInsideFits_AreBitIdentical(bool referenceMode)
    {
        var cases = LeanEngineFitCostTests.FitCases().ToList();
        // exact-model signals well inside, the two ends of the range that is inside included (start 1 200 and 27 000 samples)
        byte[] tones = Tones(Message);
        float[] template = Template(tones, CarrierHz);
        foreach (int start in new[] { 1_200, 6_000, 18_000, 27_000 })
            cases.Add((Place(template, start), tones, DecodedDt(start - 96), (float)CarrierHz, $"template at {start}"));

        Ft8LibInterop.SubfeasPoolConfigure(1);
        Ft8LibInterop.SubfeasSetReferenceMode(referenceMode);
        int compared = 0, straddling = 0, outside = 0;
        var different = new List<int>();
        for (int n = 0; n < cases.Count; n++)
        {
            var c = cases[n];
            Range range = RangeOf(c.Dt);
            if (range == Range.Straddling) { straddling++; continue; }
            if (range == Range.Outside) { outside++; continue; }
            var (re, im) = Ft8LibInterop.SubfeasComputeAnalytic(c.Pcm);
            compared++;
            if (!FitIsIdentical(re, im, c.Tones, c.Dt, c.FreqHz)) different.Add(n);
        }

        output.WriteLine($"reference {referenceMode}: {cases.Count} fit cases, {compared} fully inside and compared, {straddling} straddling, {outside} outside (not compared)");
        compared.Should().BeGreaterThanOrEqualTo(20, "most of the fixture is fully inside, or the comparison is vacuous");
        different.Should().BeEmpty("a fully inside fit is exactly the fit of 39b4fe99 (R3)");
    }

    // ── 1.2: a whole lean cycle in which no fit touches an edge ───────────────────────────────────────────────────

    private static byte[] SaveHashState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    private static (LeanCycleOutcome On, LeanCycleOutcome Off) CycleBothWays(float[] pcm)
    {
        byte[] state = SaveHashState();
        var request = new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: false);
        var on = Ft8LibInterop.DecodeLeanCycle(pcm, request);
        Ft8LibInterop.HashStateRestore(state);
        Ft8LibInterop.SubfeasSetEdgeFit(false);
        var off = Ft8LibInterop.DecodeLeanCycle(pcm, request);
        Ft8LibInterop.SubfeasSetEdgeFit(true);
        Ft8LibInterop.HashStateRestore(state);
        return (on, off);
    }

    private static float[] LoadFixtureWav(string wavFileName)
    {
        var assembly = System.Reflection.Assembly.GetExecutingAssembly();
        string name = assembly.GetManifestResourceNames().Single(n => n.EndsWith(wavFileName, StringComparison.OrdinalIgnoreCase));
        using Stream stream = assembly.GetManifestResourceStream(name)!;
        return WavReader.Read(stream);
    }

    [Fact(DisplayName = "FR-133: a whole lean cycle on a fixture where no fit touches an edge (the step 2c cycle and the three synth-qso WAVs) is identical with the edge fit on and off: rows, tiers, rounds and residual")]
    public void LeanCycle_WithNoEdgeFit_IsIdentical()
    {
        var fixtures = new (string Name, float[] Pcm)[]
        {
            ("step 2c cycle", LeanEngineRoundsTests.Synth(LeanEngineRoundsTests.WeakAmp)),
            ("synth-qso-01", LoadFixtureWav("synth-qso-01.wav")),
            ("synth-qso-02", LoadFixtureWav("synth-qso-02.wav")),
            ("synth-qso-03", LoadFixtureWav("synth-qso-03.wav")),
        };
        int fitsInAll = 0;
        foreach (var (name, pcm) in fixtures)
        {
            var (on, off) = CycleBothWays(pcm);
            int straddling = on.Results.Count(r => RangeOf(r.Dt) != Range.Inside);
            int fits = on.Stats.Rounds.Skip(1).Sum(r => r.Fits);
            fitsInAll += fits;
            output.WriteLine($"{name}: {on.Results.Length} rows, {fits} fits, {straddling} rows whose search range leaves the window, fit_edge {on.Stats.S3FitEdge}");
            straddling.Should().Be(0, "the fixture {0} has no fit that touches an edge", name);
            on.Stats.S3FitEdge.Should().Be(0);
            LeanEngineFitCostTests.Digest(on).Should().Be(LeanEngineFitCostTests.Digest(off), "the cycle on {0} is byte-identical", name);
        }
        fitsInAll.Should().BeGreaterThan(0, "or the comparison is vacuous");
    }

    /// <summary>Skipped, visibly, unless the environment variable names a local 15 s, 12 kHz mono WAV (never committed: a recording carries real callsigns).</summary>
    private sealed class RecordedWavFactAttribute : FactAttribute
    {
        public RecordedWavFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(RecordedWavVariable)))
                Skip = $"opt-in: set {RecordedWavVariable} to a local 15 s recording (never committed, NFR-021)";
        }
    }

    // HK-037 / NFR-021: this test reads a real recording. It prints and asserts counts and indices ONLY: never message text, a callsign, a file name or a digest of text.
    [RecordedWavFact(DisplayName = "FR-133: opt-in: on one local recorded cycle, every fully inside fit is bit-identical with the edge fit on and off (counts only)")]
    public void RecordedCycle_FullyInsideFits_AreBitIdentical()
    {
        float[] pcm = WavReader.Read(Environment.GetEnvironmentVariable(RecordedWavVariable)!);
        float[] normalised = Ft8Decoder.NormalisePcm(pcm, 0.20f);
        var (on, off) = CycleBothWays(normalised);
        var (re, im) = Ft8LibInterop.SubfeasComputeAnalytic(normalised);
        Ft8LibInterop.SubfeasPoolConfigure(1);

        int compared = 0, identical = 0, straddling = 0, outside = 0, edge = 0, notEncodable = 0;
        foreach (bool referenceMode in new[] { false, true })
        {
            Ft8LibInterop.SubfeasSetReferenceMode(referenceMode);
            foreach (var row in on.Results)
            {
                var tones = new byte[79];
                try { Ft8LibInterop.EncodeMessage(row.Message.TrimEnd(), tones); }
                catch (Exception) { notEncodable++; continue; }   // the exception may quote the message: it is not rethrown or printed
                Range range = RangeOf(row.Dt);
                if (range == Range.Inside)
                {
                    compared++;
                    if (FitIsIdentical(re, im, tones, row.Dt, row.FreqHz)) identical++;
                    continue;
                }
                if (range == Range.Straddling) straddling++; else outside++;
                var fit = Ft8LibInterop.SubfeasFitSignalWithParams(re, im, tones, row.Dt, row.FreqHz);
                if (fit.ReturnCode == 0 && (fit.Params[3] < 0 || fit.Params[3] > PcmSamples - SignalSamples)) edge++;
            }
        }

        output.WriteLine($"recorded cycle, both fit modes together: {on.Results.Length} rows on, {off.Results.Length} rows off; fits compared {compared}, identical {identical}, " +
                         $"straddling {straddling}, outside {outside}, fitted at an edge position {edge}, rows not encodable from text {notEncodable}; cycle fit_edge {on.Stats.S3FitEdge}");
        compared.Should().BeGreaterThan(0, "or the comparison is vacuous");
        identical.Should().Be(compared);
        bool sameCycle = LeanEngineFitCostTests.Digest(on) == LeanEngineFitCostTests.Digest(off);
        output.WriteLine($"whole cycle identical with the edge fit on and off: {sameCycle}");
        if (straddling == 0 && outside == 0) sameCycle.Should().BeTrue("no row's search range leaves the window");
    }

    // ── 1.4: the earlier first candidate ──────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-133: a signal starting at -1.9 s is decoded by round 0 and then subtracted, leaving at most 1 % of its in-window energy; the edge fit is counted")]
    public void SignalOneNineSecondsEarly_IsDecodedByRound0AndSubtracted()
    {
        byte[] tones = Tones(Message);
        float[] pcm = Place(Template(tones, CarrierHz), StartVeryEarly);
        var rng = new Random(328);
        const double sigma = 0.0005;                                       // 200 times below the signal: no spectrogram bin is exactly empty
        for (int i = 0; i < pcm.Length; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }

        byte[] state = SaveHashState();
        var outcome = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, WantResidual: true, SkipFits: false));
        Ft8LibInterop.HashStateRestore(state);

        outcome.Stats.Error.Should().Be(LeanCycleStats.Ok);
        int row = Array.FindIndex(outcome.Results, r => r.Message.TrimEnd() == Message);
        row.Should().BeGreaterThanOrEqualTo(0, "the candidate search reaches -13 symbols");
        (outcome.Rounds.Length == 0 ? (byte)0 : outcome.Rounds[row]).Should().Be(0, "found by round 0");
        outcome.Stats.Rounds[1].Subtracted.Should().BeGreaterThan(0);
        outcome.Stats.S3FitEdge.Should().BeGreaterThan(0, "the fit of this signal is at an edge position");
        outcome.Residual.Should().NotBeNull();
        double left = Energy(outcome.Residual!) / Energy(pcm);
        output.WriteLine($"dt {outcome.Results[row].Dt:F2}, residual fraction {left:E3}, fit_edge {outcome.Stats.S3FitEdge}");
        left.Should().BeLessThanOrEqualTo(0.01);
    }

    [Fact(DisplayName = "FR-133: the candidate search starts at -13 symbols for FT8 and stays at -10 for FT4, and the candidate grid capacity is that range times bins times sub-positions")]
    public void CandidateRange_AndGridCapacity()
    {
        foreach (var (bins, timeOsr, freqOsr) in new[] { (469, 2, 2), (469, 4, 4), (100, 1, 3) })
        {
            var ft8 = Ft8LibInterop.LeanTestGridCapacity(Ft8, bins, timeOsr, freqOsr);
            var ft4 = Ft8LibInterop.LeanTestGridCapacity(Ft4, bins, timeOsr, freqOsr);
            (ft8.First, ft8.End).Should().Be((-13, 20));
            (ft4.First, ft4.End).Should().Be((-10, 20));
            ft8.Capacity.Should().Be(33 * bins * timeOsr * freqOsr);
            ft4.Capacity.Should().Be(30 * bins * timeOsr * freqOsr);
        }
    }

    // ── 1.5: the count, from the cross-cycle round too (C2) ───────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-133: the cross-cycle round counts its edge fit")]
    public void XcRound_CountsTheEdgeFit()
    {
        byte[] tones = Tones(Message);
        float[] pcm = Place(Template(tones, CarrierHz), StartEarly);
        byte[] state = SaveHashState();
        var outcome = Ft8LibInterop.DecodeLeanXcRound(pcm, new LeanCycleParams(2), (float[])pcm.Clone(),
            [new LeanXcDetection((float)CarrierHz, DecodedDt(StartEarly), tones)]);
        Ft8LibInterop.HashStateRestore(state);

        outcome.Stats.Error.Should().Be(LeanCycleStats.Ok);
        outcome.Stats.Rounds[1].Subtracted.Should().Be(1);
        outcome.Stats.S3FitEdge.Should().Be(1);
    }
}
