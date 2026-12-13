using System.Reflection;
using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8.Interop;
using OpenWSFZ.Ft8.Subfeas;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// QSO-AP in the lean engine (shim 20260084, FR-108): a-priori decoding of MyCall and HisCall, against the REAL native library. (b) the force pattern is the encoder's own bits at payload
/// 0-27 and 29-56 and the sign of classic's ap_log174; (c) it recovers what it is for: a weak directed message alone in a cycle, armed against unarmed over an SNR sweep with seeded noise,
/// armed never fewer and strictly more at some SNR; (d) it is an extra attempt, never instead of one: armed with a pair that is not on the air, every unarmed decode is still published;
/// (e) the consistency guard drops a CRC-valid word with a forced bit flipped; (g) armed output is byte-identical at 1, 4 and 16 threads. Test (a), unarmed equals the build before the
/// change, is <see cref="LeanEngineQsoApUnarmedGoldenTests"/>. Synthetic Q-prefix calls only (NFR-021). No delay anywhere; every random draw is seeded (TESTING_STRATEGY section 11).
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class LeanEngineQsoApNativeTests(ITestOutputHelper output) : IDisposable
{
    private const int    PcmSamples   = 180_000;
    private const string MyCall       = "Q1ABC";
    private const string HisCall      = "Q2XYZ";
    private const string Directed     = "Q1ABC Q2XYZ -15";       // MyCall's QSO partner calls MyCall: HisCall is the SENDER, in the second field (as a reply to MyCall)
    private const string Pattern      = "Q1ABC Q2XYZ -10";
    private const double BaseHz       = 1500.0;
    private const int    StartSample  = 6_000;
    private const float  SignalAmp    = 0.1f;
    private const float  PcmTargetRms = 0.20f;
    private const int    CodewordBits = 174;
    private const int    CallBits     = 28;
    private const int    HisBase      = 29;
    private const int    SweepSeeds   = 20;
    private const double OffGridHz     = 3.7;
    private const double OffGridStepHz = 1.3;

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    private static float[] LoadFixtureWav(string wavFileName)
    {
        Assembly asm = Assembly.GetExecutingAssembly();
        string name = asm.GetManifestResourceNames().Single(n => n.EndsWith(wavFileName, StringComparison.OrdinalIgnoreCase));
        using Stream stream = asm.GetManifestResourceStream(name)!;
        return WavReader.Read(stream);
    }

    private static float[] Mix(params string[] fixtures)
    {
        var sum = new float[PcmSamples];
        foreach (string f in fixtures)
        {
            float[] x = LoadFixtureWav(f);
            for (int i = 0; i < sum.Length; i++) sum[i] += x[i] / fixtures.Length;
        }
        return sum;
    }

    private static byte[] SaveHashState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    /// <summary>One 15 s cycle: the message at <paramref name="snrDb"/> (2500 Hz noise bandwidth) in seeded white noise, RMS-normalised like the decoder does.</summary>
    private static float[] Synthesise(string message, double snrDb, int seed, params double[] baseHz)
    {
        var pcm = new float[PcmSamples];
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        foreach (double hz in baseHz)
        {
            var frame = TestFt8Encoder.SymbolsToPcm(tones.Select(t => (int)t).ToArray(), hz, StartSample, SignalAmp);
            for (int i = 0; i < PcmSamples; i++) pcm[i] += frame[i];
        }
        double sigma = Math.Sqrt((SignalAmp * SignalAmp / 2.0) / Math.Pow(10.0, snrDb / 10.0) * (6000.0 / 2500.0));
        var rng = new Random(seed);
        for (int i = 0; i < PcmSamples; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = 1.0 - rng.NextDouble();
            pcm[i] += (float)(sigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, PcmTargetRms);
    }

    private static LeanCycleOutcome Lean(float[] pcm, int threads = 2, string? my = null, string? his = null, bool probe = true)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(threads, Rounds: true, Probe: probe,
            QsoApMycall: my is null ? null : Ft8CallsignPacker.Pack28(my), QsoApHiscall: his is null ? null : Ft8CallsignPacker.Pack28(his)));

    [Fact(DisplayName = "QSO-AP: a caller built against params version 8 (104 bytes) keeps the flag; one built against version 7 (96 bytes) has it read as off")]
    public void OlderParamsSize_KeepsQsoApFromVersion8()
    {
        float[] pcm = Synthesise(Directed, -20.0, 1, BaseHz);
        byte[] saved = SaveHashState();
        LeanCycleOutcome Run(int structSize)
        {
            Ft8LibInterop.HashStateRestore(saved);
            return Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, StructSize: structSize,
                QsoApMycall: Ft8CallsignPacker.Pack28(MyCall), QsoApHiscall: Ft8CallsignPacker.Pack28(HisCall)));
        }
        var whole = Run(0);
        var version8 = Run(104);
        var version7 = Run(96);

        whole.Stats.QsoApAttempts.Should().BeGreaterThan(0);
        version8.Stats.QsoApAttempts.Should().Be(whole.Stats.QsoApAttempts);
        version7.Stats.QsoApAttempts.Should().Be(0);
    }

    private static string Serialise(LeanCycleOutcome o)
        => string.Join("\n", o.Results.Select((r, i) => $"{r.FreqHz}|{BitConverter.SingleToInt32Bits(r.Dt):X8}|{r.Snr}|{r.Message}|{o.Tiers[i]}|{o.Rounds[i]}|{r.ApKind}"))
         + "\n--\n" + string.Join("\n", o.ProbeRows.Select(r => $"{r.Kind}|{r.Round}|{r.FreqHz:R}|{r.TimeS:R}|{r.Score}|{r.Kept}|{r.Outcome}|{r.CqCode}|{r.CqUnsat}"));

    private static bool Has(LeanCycleOutcome o, string message) => o.Results.Any(r => r.Message.TrimEnd() == message);

    private static (byte[] Tones, byte[] Payload, byte[] Codeword) Encode(string message)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        bool[] bits77 = SubfeasPayload.ExtractPayload77(tones);
        var payload = bits77.Select(b => (byte)(b ? 1 : 0)).ToArray();
        var codeword = TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(payload));
        TestFt8Encoder.BitsToSymbols(codeword).Select(s => (byte)s).Should().Equal(tones, "the test's own LDPC encoder reproduces the native frame");
        return (tones, payload, codeword);
    }

    // ── test (b): the pattern ────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (b): the 56 forced positions and values for Q1ABC / Q2XYZ equal the encoder's bits of 'Q1ABC Q2XYZ -10' at payload 0-27 and 29-56, equal classic's ap_log174 signs, and nothing else is forced")]
    public void Pattern_IsTheEncodersOwnBits_AndClassicsSigns()
    {
        byte[] my = Ft8CallsignPacker.Pack28(MyCall), his = Ft8CallsignPacker.Pack28(HisCall);
        byte[] force = Ft8LibInterop.QsoApPattern(my, his);
        var (_, payload, _) = Encode(Pattern);

        force.Should().HaveCount(CodewordBits);
        int forced = 0, matchedEncoder = 0, matchedClassic = 0;
        for (int i = 0; i < CodewordBits; i++)
        {
            bool inMy = i < CallBits, inHis = i >= HisBase && i < HisBase + CallBits;
            if (!inMy && !inHis) { force[i].Should().Be(0, $"position {i} is not a call bit: ipa (28), ipb (57), the report and i3 and the parity stay unforced"); continue; }
            forced++;
            force[i].Should().NotBe(0, $"position {i}");
            // Source of truth 1: ft8_lib's own encoding of the pattern message (the payload bit 0 = 1 forces a positive LLR, value 2).
            if ((force[i] == 2 ? 1 : 0) == payload[i]) matchedEncoder++;
            // Source of truth 2: classic's loops (ft8_shim.c, "ap_log174"): mycall bit i at i, hiscall bit i at 29 + i, MSB-first from Pack28's bytes, bit 1 = +LLR.
            int classicBit = inMy ? (my[i / 8] >> (7 - (i % 8))) & 1 : (his[(i - HisBase) / 8] >> (7 - ((i - HisBase) % 8))) & 1;
            if ((force[i] == 2 ? 1 : 0) == classicBit) matchedClassic++;
        }
        output.WriteLine($"forced {forced}, equal to the encoder's bits {matchedEncoder}, equal to classic's signs {matchedClassic}");
        forced.Should().Be(56);
        matchedEncoder.Should().Be(56, "the pattern is the bits of the encoded message at 0-27 and 29-56");
        matchedClassic.Should().Be(56, "and the sign of classic's ap_log174 at the same positions");
    }

    // ── test (c): recovery ───────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (c): a weak 'Q1ABC Q2XYZ -15' alone in a cycle, -24 to -16 dB, 20 seeds each: armed decodes at least as many as unarmed at every SNR, and strictly more at one at least")]
    public void Recovery_ArmedBeatsUnarmed_OverAnSnrSweep()
    {
        byte[] start = SaveHashState();
        int sumOff = 0, sumOn = 0, strictlyMoreAt = 0, qsoTagged = 0;
        var lines = new List<string>();
        for (int snr = -24; snr <= -16; snr++)
        {
            int off = 0, on = 0;
            for (int seed = 1; seed <= SweepSeeds; seed++)
            {
                // Off the search grid, as real signals are: a fixed offset plus a seeded one of up to 5.2 Hz (a signal ON the grid has the best magnitude likelihoods and leaves the least to gain).
                float[] pcm = Synthesise(Directed, snr, seed * 1000 + (snr + 40), BaseHz + OffGridHz + (seed % 5) * OffGridStepHz);
                Ft8LibInterop.HashStateRestore(start);
                var unarmed = Lean(pcm, probe: false);
                Ft8LibInterop.HashStateRestore(start);
                var armed = Lean(pcm, my: MyCall, his: HisCall, probe: false);
                if (Has(unarmed, Directed)) off++;
                if (Has(armed, Directed)) on++;
                qsoTagged += armed.Tiers.Count(t => t == LeanTier.Qso);
                // Unarmed must not carry the tier or the counters at all.
                unarmed.Tiers.Should().NotContain(LeanTier.Qso);
                unarmed.Stats.QsoApAttempts.Should().Be(0);
            }
            output.WriteLine($"SNR {snr,3} dB: unarmed {off,2}/{SweepSeeds}, armed {on,2}/{SweepSeeds}");
            lines.Add($"{snr}:{off}/{on}");
            on.Should().BeGreaterThanOrEqualTo(off, $"armed is an extra attempt, never instead of one (SNR {snr} dB)");
            if (on > off) strictlyMoreAt++;
            sumOff += off; sumOn += on;
        }
        output.WriteLine($"counts (SNR:unarmed/armed) {string.Join(' ', lines)}; totals unarmed {sumOff}, armed {sumOn}; rows tagged QSO {qsoTagged}");
        strictlyMoreAt.Should().BeGreaterThan(0, "the a-priori attempt recovers messages the normal attempt does not");
        qsoTagged.Should().BeGreaterThan(0, "the extra decodes carry the QSO tier");
    }

    // ── test (d): extra, never instead ───────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (d): armed with a pair that is not on the air (Q9AAA, Q9BBB), every unarmed decode of every synth-qso WAV is still published, and the QSO-AP decode count is reported (expected 0)")]
    public void AbsentPair_EveryUnarmedDecodeIsStillPublished()
    {
        byte[] start = SaveHashState();
        int unarmedTotal = 0, qsoDecodes = 0, attempts = 0;
        foreach (string wav in new[] { "synth-qso-01.wav", "synth-qso-02.wav", "synth-qso-03.wav" })
        {
            float[] pcm = LoadFixtureWav(wav);
            Ft8LibInterop.HashStateRestore(start);
            var unarmed = Lean(pcm);
            Ft8LibInterop.HashStateRestore(start);
            var armed = Lean(pcm, my: "Q9AAA", his: "Q9BBB");
            Ft8LibInterop.HashStateRestore(start);
            unarmed.Stats.Error.Should().Be(LeanCycleStats.Ok);
            armed.Stats.Error.Should().Be(LeanCycleStats.Ok);
            foreach (var r in unarmed.Results)
                Has(armed, r.Message.TrimEnd()).Should().BeTrue($"{wav}: the unarmed decode '{r.Message.TrimEnd()}' is still published when armed");
            unarmedTotal += unarmed.Results.Length;
            qsoDecodes += armed.Tiers.Count(t => t == LeanTier.Qso);
            attempts += armed.Stats.QsoApAttempts;
            armed.Stats.QsoApDecodes.Should().Be(armed.Tiers.Count(t => t == LeanTier.Qso), "the counter equals the rows tagged QSO");
        }
        output.WriteLine($"unarmed decodes {unarmedTotal}; armed with the absent pair: QSO-AP attempts {attempts}, QSO-AP decodes {qsoDecodes}");
        unarmedTotal.Should().BeGreaterThan(0, "control: the files do decode");
        qsoDecodes.Should().Be(0, "nobody on those files is Q9AAA calling Q9BBB: every QSO-AP decode would be false");
    }

    // ── test (e): the guard ──────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (e): the consistency guard: a CRC-valid codeword with ONE forced bit flipped is reported by the probe as decoded but not guard-ok (dropped), the right word is guard-ok, and the predicate agrees")]
    public void Guard_DropsAWordWithAFlippedForcedBit()
    {
        byte[] my = Ft8CallsignPacker.Pack28(MyCall), his = Ft8CallsignPacker.Pack28(HisCall);
        byte[] force = Ft8LibInterop.QsoApPattern(my, his);
        var (_, payload, _) = Encode(Pattern);                       // carries Q1ABC and Q2XYZ at the forced positions

        // The right word: clean LLRs of the pattern message decode, and the guard accepts.
        float[] raw(byte[] pl) { var cw = TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(pl)); return cw.Select(b => b == 1 ? 4f : -4f).ToArray(); }
        var right = Ft8LibInterop.QsoApProbeLlrs(raw(payload), my, his, maxIters: 40);
        right.Decoded.Should().BeTrue();
        right.GuardOk.Should().BeTrue("a word that carries the forced bits is kept");

        // A CRC-valid word that differs from the forced values in one forced bit (payload bit 40, inside HisCall), with every channel LLR agreeing with IT.
        const int flipped = 40;
        force[flipped].Should().NotBe(0, "control: bit 40 is a forced position");
        byte[] other = (byte[])payload.Clone();
        other[flipped] ^= 1;
        var crafted = Ft8LibInterop.QsoApProbeLlrs(raw(other), my, his, maxIters: 40);
        output.WriteLine($"crafted vector (payload bit {flipped} flipped, 173 other channel LLRs agree): decoded {crafted.Decoded}, guard ok {crafted.GuardOk}, unsatisfied checks {crafted.LdpcErrors}");
        if (crafted.Decoded)
        {
            crafted.GuardOk.Should().BeFalse("BP followed the channel and flipped the forced bit: a CRC-valid word that is not 'to MyCall from HisCall' is dropped");
            ((crafted.A91[flipped / 8] >> (7 - flipped % 8)) & 1).Should().Be(other[flipped], "the returned word has the flipped bit");
        }

        // The predicate, directly (and as the fallback if BP had not converged on the crafted vector).
        var a91 = new byte[10];
        for (int i = 0; i < 77; i++) if (payload[i] == 1) a91[i / 8] |= (byte)(0x80 >> (i % 8));
        Ft8LibInterop.QsoGuardOk(a91, force).Should().BeTrue("the pattern message carries every forced bit");
        for (int i = 0; i < CodewordBits; i++)
        {
            if (force[i] == 0) continue;
            var bad = (byte[])a91.Clone();
            bad[i / 8] ^= (byte)(0x80 >> (i % 8));
            Ft8LibInterop.QsoGuardOk(bad, force).Should().BeFalse($"flipping forced bit {i} is caught");
        }
        for (int i = 0; i < 77; i++)
        {
            if (force[i] != 0) continue;
            var free = (byte[])a91.Clone();
            free[i / 8] ^= (byte)(0x80 >> (i % 8));
            Ft8LibInterop.QsoGuardOk(free, force).Should().BeTrue($"bit {i} is not forced (ipa, ipb, the report and i3 may differ)");
        }
    }

    // ── test (g): determinism ────────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "QSO-AP test (g): armed output (rows, tiers, rounds, probe rows) is byte-identical at 1, 4 and 16 threads, on a weak QSO signal and on the synth-qso mix")]
    public void Armed_OutputIsByteIdentical_AtAnyThreadCount()
    {
        byte[] start = SaveHashState();
        var inputs = new List<(string Name, float[] Pcm)>
        {
            ("weak QSO -20 dB", Synthesise(Directed, -20, 4242, BaseHz)),
            ("two weak copies", Synthesise(Directed, -21, 99, BaseHz, 2100.0)),
            ("synth-qso mix", Mix("synth-qso-01.wav", "synth-qso-02.wav", "synth-qso-03.wav")),
        };
        int qso = 0;
        foreach (var (name, pcm) in inputs)
        {
            Ft8LibInterop.HashStateRestore(start);
            var one = Lean(pcm, threads: 1, my: MyCall, his: HisCall);
            Ft8LibInterop.HashStateRestore(start);
            var four = Lean(pcm, threads: 4, my: MyCall, his: HisCall);
            Ft8LibInterop.HashStateRestore(start);
            var sixteen = Lean(pcm, threads: 16, my: MyCall, his: HisCall);
            Ft8LibInterop.HashStateRestore(start);
            one.Stats.Error.Should().Be(LeanCycleStats.Ok);
            Serialise(four).Should().Be(Serialise(one), $"{name}: 4 threads equal 1");
            Serialise(sixteen).Should().Be(Serialise(one), $"{name}: 16 threads equal 1");
            four.Stats.QsoApAttempts.Should().Be(one.Stats.QsoApAttempts);
            sixteen.Stats.QsoApDecodes.Should().Be(one.Stats.QsoApDecodes);
            qso += one.Tiers.Count(t => t == LeanTier.Qso);
            output.WriteLine($"{name}: rows {one.Results.Length}, QSO tier {one.Tiers.Count(t => t == LeanTier.Qso)}, attempts {one.Stats.QsoApAttempts}, mismatch {one.Stats.QsoApMismatch}, probe rows {one.ProbeRows.Length}");
        }
        qso.Should().BeGreaterThan(0, "control: the determinism check covered at least one QSO-AP row");
    }
}
