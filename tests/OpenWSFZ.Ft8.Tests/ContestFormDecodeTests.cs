using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// #225 (FR-147 to FR-150), against the REAL native library: the decoder renders type 0.1 (DXpedition) and type 3 (ARRL RTTY Roundup) messages, remembers,
/// fits and subtracts them like any other, saves their calls to the hash table, and applies the "no name beats a wrong name" rule to the 10-bit hash a
/// type 0.1 message carries. Synthetic Q-prefix content only (NFR-021). No delay anywhere (TESTING_STRATEGY section 11).
///
/// <para>The 77-bit payloads are built by <see cref="ContestPayload"/> from the field table (<c>native/ft8_lib_vendor/ft8/message.h</c>, MIT) and the published FT8
/// protocol description (QEX July/August 2020, Table 1), NOT from the code under test; the expected texts are written out in each test. Each payload goes through
/// the test encoder (CRC-14, LDPC, GFSK tones) and the lean decoder, so a pass covers the whole chain from tones to text.</para>
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class ContestFormDecodeTests(ITestOutputHelper output) : IDisposable
{
    private const double CarrierHz = 1500.0;
    private readonly byte[] _hashStateAtStart = SaveHashState();

    public void Dispose()
    {
        Ft8LibInterop.HashStateRestore(_hashStateAtStart);
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

    private static byte[] SaveHashState()
    {
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        return image;
    }

    /// <summary>An all-zero image is an empty session table (the shim initialises it on first use).</summary>
    private static void EmptyHashTable() => Ft8LibInterop.HashStateRestore(new byte[Ft8LibInterop.HashStateSize()]);

    private static float[] PcmFromPayload(bool[] payload77, double baseHz = CarrierHz, int startSample = 0, float amplitude = 0.5f)
    {
        var bits = new byte[77];
        for (int i = 0; i < 77; i++) bits[i] = payload77[i] ? (byte)1 : (byte)0;
        int[] syms = TestFt8Encoder.BitsToSymbols(TestFt8Encoder.LdpcEncode(TestFt8Encoder.AppendCrc14(bits)));
        return TestFt8Encoder.SymbolsToPcm(syms, baseHz, startSample, amplitude);
    }

    private static float[] PcmFromMessage(string message, double baseHz = CarrierHz)
    {
        var tones = new byte[Ft8LibInterop.EncodedToneCount];
        Ft8LibInterop.EncodeMessage(message, tones);
        return TestFt8Encoder.SymbolsToPcm(tones.Select(t => (int)t).ToArray(), baseHz);
    }

    private static string[] Decode(float[] pcm) => LeanDecode.All(pcm).Select(r => r.Message.TrimEnd()).ToArray();

    /// <summary>Decodes <paramref name="pcm"/> and requires exactly one result; returns its text.</summary>
    private static string DecodeOne(float[] pcm)
    {
        string[] texts = Decode(pcm);
        texts.Should().HaveCount(1, "one clean synthetic signal gives one decode");
        return texts[0];
    }

    // ── T1 (FR-147): round trip ─────────────────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-147: T1 a type 0.1 payload with its hashed call unresolved decodes as 'call RR73; call <...> report', in every report from -30 to +32")]
    public void Dxpedition_Unresolved_RoundTrip()
    {
        EmptyHashTable();
        foreach (int report in new[] { -30, -12, -2, 0, 4, 32 })
        {
            float[] pcm = PcmFromPayload(ContestPayload.Dxpedition("Q1ABC", "Q2XYZ", ContestPayload.Hash10("Q3FOX"), report));
            string sign = report < 0 ? "-" : "+";
            DecodeOne(pcm).Should().Be($"Q1ABC RR73; Q2XYZ <...> {sign}{Math.Abs(report):00}", $"report {report}");
        }
    }

    [Fact(DisplayName = "FR-147: T1/T2 a type 0.1 hashed call is '<...>' before any message saved the call and '<CALL>' after one did")]
    public void Dxpedition_Hash10_UnresolvedThenResolved()
    {
        EmptyHashTable();
        float[] dx = PcmFromPayload(ContestPayload.Dxpedition("Q1ABC", "Q2XYZ", ContestPayload.Hash10("Q3FOX"), -12));

        DecodeOne(dx).Should().Be("Q1ABC RR73; Q2XYZ <...> -12", "before any message saved Q3FOX");

        // A message that carries Q3FOX as a standard call saves it (unpack28 -> save_callsign), at every hash width.
        DecodeOne(PcmFromMessage("CQ Q3FOX FN42")).Should().Be("CQ Q3FOX FN42");

        DecodeOne(dx).Should().Be("Q1ABC RR73; Q2XYZ <Q3FOX> -12", "after Q3FOX was saved");
    }

    [Theory(DisplayName = "FR-147: T1 a type 3 payload decodes as '[TU; ]call call [R ]RST serial' for TU; set/clear and R set/clear")]
    [InlineData(false, false, "Q1ABC Q2XYZ 579 0123")]
    [InlineData(false, true,  "Q1ABC Q2XYZ R 579 0123")]
    [InlineData(true,  false, "TU; Q1ABC Q2XYZ 579 0123")]
    [InlineData(true,  true,  "TU; Q1ABC Q2XYZ R 579 0123")]
    public void ArrlRtty_Serial_RoundTrip(bool tu, bool r, string expected)
    {
        EmptyHashTable();
        float[] pcm = PcmFromPayload(ContestPayload.ArrlRtty(tu, "Q1ABC", "Q2XYZ", r, rstMiddleDigit: 7, s13: 123));
        DecodeOne(pcm).Should().Be(expected);
    }

    [Theory(DisplayName = "FR-147: T1 a type 3 payload's RST (529 to 599) and serial (0000 to 7999) edges")]
    [InlineData(2, 0,    "Q1ABC Q2XYZ 529 0000")]
    [InlineData(9, 7999, "Q1ABC Q2XYZ 599 7999")]
    [InlineData(5, 7,    "Q1ABC Q2XYZ 559 0007")]
    public void ArrlRtty_RstAndSerialEdges(int rstMiddleDigit, int serial, string expected)
    {
        EmptyHashTable();
        DecodeOne(PcmFromPayload(ContestPayload.ArrlRtty(false, "Q1ABC", "Q2XYZ", false, rstMiddleDigit, serial))).Should().Be(expected);
    }

    [Fact(DisplayName = "FR-147: T1 a type 3 call field that is a 22-bit hash decodes as '<...>' unresolved and '<CALL>' once saved (the shape the night's log shows)")]
    public void ArrlRtty_HashedCallField()
    {
        EmptyHashTable();
        // "Q0DX/TST" is not a standard call: it travels as a 22-bit hash in a 28-bit field.
        float[] pcm = PcmFromPayload(ContestPayload.ArrlRtty(true, "Q1ABC", ContestPayload.HashedCallField("Q0DX/TST"), false, 7, 42));
        DecodeOne(pcm).Should().Be("TU; Q1ABC <...> 579 0042");

        // Q0DX/TST is saved by a type 4 announcement (full text); the same signal then resolves it.
        float[] announce = TestFt8Encoder.BuildPcmFromType4Bits(TestFt8Encoder.PackType4CqAnnounce("Q0DX/TST"), CarrierHz);
        Decode(announce).Should().Contain(m => m.Contains("Q0DX/TST"));
        DecodeOne(pcm).Should().Be("TU; Q1ABC <Q0DX/TST> 579 0042");
    }

    /// <summary>
    /// s13 8001 to 8065 in order, typed from <c>states_provinces.txt</c> of the QEX 2020 paper's public-domain archive (SHA-256
    /// 19d680a2...84f84). Written here independently of the tables in message.c and Ft8Decoder.cs, so a drift in either one fails.
    /// </summary>
    private static readonly string[] StatesAndProvinces =
        ("AL AK AZ AR CA CO CT DE FL GA HI ID IL IN IA KS KY LA ME MD " +
         "MA MI MN MS MO MT NE NV NH NJ NM NY NC ND OH OK OR PA RI SC " +
         "SD TN TX UT VT VA WA WV WI WY NB NS QC ON MB SK AB BC NWT NF " +
         "LB NU YT PEI DC").Split(' ');

    [Fact(DisplayName = "FR-147: every state or province multiplier (s13 8001 to 8065) decodes through the native library to its abbreviation and passes the contest-form filter")]
    public void ArrlRtty_EveryMultiplier_RoundTrip_AndIsAccepted()
    {
        StatesAndProvinces.Should().HaveCount(65, "fixture: the published table has 65 entries");
        EmptyHashTable();
        for (int i = 0; i < StatesAndProvinces.Length; i++)
        {
            int s13 = ContestPayload.MultiplierFirst + 1 + i;
            string text = DecodeOne(PcmFromPayload(ContestPayload.ArrlRtty(false, "Q1ABC", "Q2XYZ", false, 7, s13)));
            text.Should().Be($"Q1ABC Q2XYZ 579 {StatesAndProvinces[i]}", $"s13 {s13}");
            Ft8Decoder.IsContestFormMessage(text).Should().BeTrue($"the filter must accept s13 {s13}");
        }
    }

    [Theory(DisplayName = "FR-147: a type 3 multiplier with TU; and R, including the three-letter entries")]
    [InlineData(8059, "TU; Q1ABC Q2XYZ R 579 NWT")]
    [InlineData(8064, "TU; Q1ABC Q2XYZ R 579 PEI")]
    public void ArrlRtty_Multiplier_WithTuAndR(int s13, string expected)
    {
        EmptyHashTable();
        string text = DecodeOne(PcmFromPayload(ContestPayload.ArrlRtty(true, "Q1ABC", "Q2XYZ", true, 7, s13)));
        text.Should().Be(expected);
        Ft8Decoder.IsContestFormMessage(text).Should().BeTrue();
    }

    [Theory(DisplayName = "FR-147: a type 3 s13 that names nothing (8000, 8066, 8191) is not rendered: no wrong text is ever published")]
    [InlineData(8000)]
    [InlineData(8066)]
    [InlineData(8191)]
    public void ArrlRtty_UnassignedMultiplierIsNotRendered(int s13)
    {
        EmptyHashTable();
        float[] pcm = PcmFromPayload(ContestPayload.ArrlRtty(false, "Q1ABC", "Q2XYZ", false, 7, s13));
        Decode(pcm).Should().BeEmpty();
    }

    // ── T2b (FR-148): 10-bit multiplicity ───────────────────────────────────────────────────────────────────────

    /// <summary>The first two standard calls Q1AAA.. that share a 10-bit hash (deterministic).</summary>
    private static (string A, string B) TwoCallsSharingAHash10()
    {
        var seen = new Dictionary<int, string>();
        for (char x = 'A'; x <= 'Z'; x++)
            for (char y = 'A'; y <= 'Z'; y++)
            {
                string call = $"Q1{x}{y}Z";
                int h = ContestPayload.Hash10(call);
                if (seen.TryGetValue(h, out string? other)) return (other, call);
                seen[h] = call;
            }
        throw new InvalidOperationException("no 10-bit collision among 676 calls (cannot happen: 1024 codes)");
    }

    [Fact(DisplayName = "FR-148: T2b two table entries sharing a 10-bit hash: a type 0.1 lookup is '<...>' (no name beats a wrong name); with exactly one entry it resolves; the 12-bit counters do not move")]
    public void Hash10_Multiplicity()
    {
        var (a, b) = TwoCallsSharingAHash10();
        ContestPayload.Hash10(a).Should().Be(ContestPayload.Hash10(b), "fixture: a genuine 10-bit collision");
        float[] dx = PcmFromPayload(ContestPayload.Dxpedition("Q1ABC", "Q2XYZ", ContestPayload.Hash10(a), 6));

        // exactly one entry: resolves
        EmptyHashTable();
        DecodeOne(PcmFromMessage($"CQ {a} FN42")).Should().Be($"CQ {a} FN42");
        DecodeOne(dx).Should().Be($"Q1ABC RR73; Q2XYZ <{a}> +06", "one entry on the chain");

        // two entries: not found
        int ambiguous12 = Ft8LibInterop.GetH12AmbiguousCount(), displaying12 = Ft8LibInterop.GetH12DisplayingCount(), suppressed12 = Ft8LibInterop.GetH12SuppressedCount();
        DecodeOne(PcmFromMessage($"CQ {b} FN42")).Should().Be($"CQ {b} FN42");
        DecodeOne(dx).Should().Be("Q1ABC RR73; Q2XYZ <...> +06", "two entries share the 10-bit code: no name beats a wrong name");

        Ft8LibInterop.GetH12AmbiguousCount().Should().Be(ambiguous12, "the 10-bit path leaves the 12-bit counters alone");
        Ft8LibInterop.GetH12DisplayingCount().Should().Be(displaying12);
        Ft8LibInterop.GetH12SuppressedCount().Should().Be(suppressed12);
    }

    // ── T3a (FR-147): 28-bit calls are saved ─────────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-147: T3a after a type 0.1 message, a later hashed (type 4, 12-bit) message naming either of its 28-bit calls resolves it")]
    public void Dxpedition_SavesItsCalls()
    {
        EmptyHashTable();
        const string first = "Q2SAV", second = "Q4SAV";
        DecodeOne(PcmFromPayload(ContestPayload.Dxpedition(first, second, ContestPayload.Hash10("Q3FOX"), -4)))
            .Should().Be("Q2SAV RR73; Q4SAV <...> -04");

        DecodeOne(TestFt8Encoder.BuildPcmFromType4Bits(TestFt8Encoder.PackType4HashReference(TestFt8Encoder.Compute12BitCode(first), "Q9ZZZ"), CarrierHz))
            .Should().Be($"<{first}> Q9ZZZ");
        DecodeOne(TestFt8Encoder.BuildPcmFromType4Bits(TestFt8Encoder.PackType4HashReference(TestFt8Encoder.Compute12BitCode(second), "Q9ZZZ"), CarrierHz))
            .Should().Be($"<{second}> Q9ZZZ");
    }

    [Fact(DisplayName = "FR-147: T3a after a type 3 message, a later hashed (type 4, 12-bit) message naming either of its 28-bit calls resolves it")]
    public void ArrlRtty_SavesItsCalls()
    {
        EmptyHashTable();
        const string first = "Q2SAV", second = "Q4SAV";
        DecodeOne(PcmFromPayload(ContestPayload.ArrlRtty(true, first, second, true, 7, 5))).Should().Be("TU; Q2SAV Q4SAV R 579 0005");

        DecodeOne(TestFt8Encoder.BuildPcmFromType4Bits(TestFt8Encoder.PackType4HashReference(TestFt8Encoder.Compute12BitCode(first), "Q9ZZZ"), CarrierHz))
            .Should().Be($"<{first}> Q9ZZZ");
        DecodeOne(TestFt8Encoder.BuildPcmFromType4Bits(TestFt8Encoder.PackType4HashReference(TestFt8Encoder.Compute12BitCode(second), "Q9ZZZ"), CarrierHz))
            .Should().Be($"<{second}> Q9ZZZ");
    }

    // ── T4 (FR-149): plausibility ─────────────────────────────────────────────────────────────────────────────────

    [Theory(DisplayName = "FR-149: T4 both forms are plausible: with and without TU;, with and without R, with a <...> or <CALL> field, every legal report")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> -12")]
    [InlineData("Q1ABC RR73; Q2XYZ <Q3FOX> +04")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> -30")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> +32")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> +00")]
    [InlineData("<...> RR73; Q2XYZ <...> -02")]
    [InlineData("Q1ABC RR73; <...> <...> -06")]
    [InlineData("TU; Q1ABC Q2XYZ R 579 0123")]
    [InlineData("TU; Q1ABC Q2XYZ 579 0123")]
    [InlineData("Q1ABC Q2XYZ R 579 0123")]
    [InlineData("Q1ABC Q2XYZ 529 7999")]
    [InlineData("TU; Q1ABC <...> 599 0000")]
    [InlineData("TU; <...> Q2XYZ R 539 0042")]
    [InlineData("Q1ABC Q2XYZ 579 CA")]
    [InlineData("TU; Q1ABC <...> R 599 PEI")]
    public void Forms_ArePlausible(string text) => Ft8Decoder.IsPlausibleMessage(text).Should().BeTrue();

    [Theory(DisplayName = "FR-149: T4 a 5-token text of any other shape, and a malformed field in either form, stays rejected")]
    [InlineData("Q1ABC Q2XYZ Q3FOX Q4ABC FN42")]               // any other 5-token shape
    [InlineData("Q1ABC Q2XYZ R FN42 X")]
    [InlineData("CQ DX Q1ABC FN42 X")]
    [InlineData("Q1ABC RR73 Q2XYZ <...> -12")]                 // "RR73" without the ';'
    [InlineData("Q1ABC RR73; Q2XYZ Q3FOX -12")]                // the third call is a hash field only
    [InlineData("Q1ABC RR73; Q2XYZ <...> -13")]                // odd report
    [InlineData("Q1ABC RR73; Q2XYZ <...> +34")]                // out of range
    [InlineData("Q1ABC RR73; Q2XYZ <...> -32")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> R-12")]
    [InlineData("Q1ABC RR73; Q2XYZ <...> 12")]
    [InlineData("NOTACALLSIGN RR73; Q2XYZ <...> -12")]         // malformed call field in type 0.1
    [InlineData("Q1ABC RR73; ZZZZZZZZZZZZ <...> -12")]
    [InlineData("Q1ABC RR73; Q2XYZ <NOT A CALL> -12")]
    [InlineData("TU; NOTACALLSIGN Q2XYZ R 579 0123")]          // malformed call field in type 3
    [InlineData("TU; Q1ABC ZZZZZZZZZZZZ 579 0123")]
    [InlineData("TU; Q1ABC Q2XYZ R 519 0123")]                 // RST out of range
    [InlineData("TU; Q1ABC Q2XYZ R 5A9 0123")]
    [InlineData("TU; Q1ABC Q2XYZ R 579 123")]                  // serial not four digits
    [InlineData("TU; Q1ABC Q2XYZ R 579 01234")]
    [InlineData("TU; Q1ABC Q2XYZ X 579 0123")]                 // the token before the RST is R or nothing
    [InlineData("Q1ABC Q2XYZ Q3FOX 579 0123")]                 // three calls
    [InlineData("TU; Q1ABC 579 0123")]                         // one call
    [InlineData("TU; TU; Q1ABC Q2XYZ 579 0123")]
    [InlineData("Q1ABC Q2XYZ 579 XX")]                         // not in the state/province table
    [InlineData("Q1ABC Q2XYZ 579 NWTX")]
    [InlineData("TU; Q1ABC Q2XYZ R 579 ca")]                   // the table is upper case
    [InlineData("TU; Q1ABC Q2XYZ R 519 CA")]                   // RST out of range
    public void OtherShapesAndMalformedFields_AreRejected(string text) => Ft8Decoder.IsPlausibleMessage(text).Should().BeFalse();

    [Theory(DisplayName = "FR-149: T4 the existing rows for other 4-token and 5+-token texts are unchanged")]
    [InlineData("CQ DX Q1ABC FN42", true)]
    [InlineData("Q1ABC Q2XYZ R FN42", true)]
    [InlineData("Q1ABC Q2XYZ R-07", true)]
    [InlineData("Q1ABC Q2XYZ RR73", true)]
    [InlineData("Q1ABC Q2XYZ RRR FN42", false)]
    [InlineData("Q1ABC Q2XYZ 579 FN42", false)]
    [InlineData("Q1ABC Q2XYZ 579 012", false)]
    [InlineData("A B C D E F", false)]
    public void ExistingRowsUnchanged(string text, bool plausible) => Ft8Decoder.IsPlausibleMessage(text).Should().Be(plausible);

    // ── T6 (FR-149): a decoded type 0.1 signal is subtracted ───────────────────────────────────────────────────────

    private const int PcmSamples = 180_000, StrongStart = 6_000, WeakStart = 7_500, NoiseSeed = 7;
    private const float StrongAmp = 0.10f, WeakAmp = 0.04f, PcmTargetRms = 0.20f;
    private const double NoiseSigma = 0.02;
    private const string WeakMessage = "Q2DEF Q3GHI -07";
    private const int ProbeGateUnpack = 1, ProbeOutcomeGate = 11;   // FTZ_PG_UNPACK, FTZ_PO_GATE (native/ftz_decoder/ftz_decoder.h)

    /// <summary>The masked-signal fixture of LeanEngineRoundsTests, with the strong signal built from a raw payload: a strong signal, and a weak message 125 ms later at the same frequency, in seeded noise.</summary>
    private static float[] MaskedFixture(bool[] strongPayload)
    {
        float[] a = PcmFromPayload(strongPayload, CarrierHz, StrongStart, StrongAmp);
        var t2 = new byte[79];
        Ft8LibInterop.EncodeMessage(WeakMessage, t2);
        float[] b = TestFt8Encoder.SymbolsToPcm(t2.Select(t => (int)t).ToArray(), CarrierHz, WeakStart, WeakAmp);
        var rng = new Random(NoiseSeed);
        var pcm = new float[PcmSamples];
        for (int i = 0; i < PcmSamples; i++)
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = 1.0 - rng.NextDouble();
            pcm[i] = a[i] + b[i] + (float)(NoiseSigma * Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
        }
        return Ft8Decoder.NormalisePcm(pcm, PcmTargetRms);
    }

    private static LeanCycleOutcome LeanWithProbe(float[] pcm)
        => Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, Rounds: true, Probe: true));

    [Fact(DisplayName = "FR-149: T6 a strong type 0.1 signal masking a weak message is subtracted: the weak one is found in round 1, and no candidate row records FTZ_PG_UNPACK")]
    public void StrongDxpeditionSignal_IsSubtracted_WeakOneIsFound()
    {
        EmptyHashTable();
        const string strongText = "Q1ABC RR73; Q4XYZ <...> -12";
        float[] pcm = MaskedFixture(ContestPayload.Dxpedition("Q1ABC", "Q4XYZ", ContestPayload.Hash10("Q3FOX"), -12));

        var outcome = LeanWithProbe(pcm);
        outcome.Stats.Error.Should().Be(LeanCycleStats.Ok);
        string[] texts = outcome.Results.Select(r => r.Message.TrimEnd()).ToArray();
        output.WriteLine($"rows: {texts.Length}; rounds run: {outcome.Stats.RoundsRun}");

        texts.Should().Contain(strongText, "the strong 0.1 signal decodes and is rendered");
        texts.Should().Contain(WeakMessage, "once the strong signal is subtracted, the signal it masked is found");
        outcome.Rounds[Array.FindIndex(outcome.Results, r => r.Message.TrimEnd() == WeakMessage)].Should().BeGreaterThanOrEqualTo(1, "found in a subtract round, not round 0");
        outcome.ProbeRows.Should().NotContain(r => r.Kind == LeanProbe.Cand && r.Gate == ProbeGateUnpack, "no CRC-valid payload of a supported type is dropped at FTZ_PG_UNPACK");
    }

    [Fact(DisplayName = "FR-149: T6 positive control: the same fixture with a payload that still does not unpack (type 0.2, out of scope) records FTZ_PG_UNPACK and the masked weak message stays unfound")]
    public void StrongUnrenderedPayload_IsDropped_AtUnpack_AndMasksTheWeakOne()
    {
        EmptyHashTable();
        // type 0.2 (EU VHF contest): i3 = 0, n3 = 2; the rest of the bits are arbitrary. ftx_message_decode does not render it.
        var payload = new bool[77];
        for (int i = 0; i < 71; i++) payload[i] = i % 3 == 0;
        payload[71] = false; payload[72] = true; payload[73] = false;   // n3 = 2
        payload[74] = payload[75] = payload[76] = false;                // i3 = 0

        var outcome = LeanWithProbe(MaskedFixture(payload));
        outcome.Stats.Error.Should().Be(LeanCycleStats.Ok);
        outcome.Results.Select(r => r.Message.TrimEnd()).Should().NotContain(WeakMessage, "an unrendered strong signal is never subtracted, so what it masks stays masked");
        outcome.ProbeRows.Should().Contain(r => r.Kind == LeanProbe.Cand && r.Gate == ProbeGateUnpack && r.Outcome == ProbeOutcomeGate,
            "the probe records the strong payload as dropped at the unpack gate: the control that makes the test above able to fail");
    }
}

/// <summary>
/// An independent 77-bit payload builder for types 0.1 and 3, from message.h's field table and the published protocol description (QEX 2020, Table 1). Not shared
/// with, and not derived from, <c>message.c</c>.
/// <list type="bullet">
/// <item>0.1 DXpedition: n28 n28 h10 r5 | n3 = 1 | i3 = 0 (28 + 28 + 10 + 5 + 3 + 3 = 77); r5 = (report + 30) / 2.</item>
/// <item>3 ARRL RTTY Roundup: t1 n28 n28 R1 r3 s13 | i3 = 3 (1 + 28 + 28 + 1 + 3 + 13 + 3 = 77); r3 = RST middle digit - 2; s13 below 8000 is a serial number, 8001 to 8065 a state or province.</item>
/// <item>n28 of a standard call: 2063592 + 2^22 + the mixed-radix call number; of a hashed call: 2063592 + its 22-bit hash.</item>
/// </list>
/// </summary>
internal static class ContestPayload
{
    private const ulong Ntokens = 2_063_592UL, Max22 = 4_194_304UL;
    private const ulong HashMultiplier = 47_055_833_459UL;
    internal const int MultiplierFirst = 8000;

    private static void Put(bool[] bits, int start, int count, ulong value)
    {
        for (int i = count - 1; i >= 0; i--) { bits[start + i] = (value & 1UL) != 0; value >>= 1; }
    }

    /// <summary>28-bit field of a standard call (digit in position 2 of 6, the call right-aligned before it).</summary>
    internal static ulong StandardCall28(string call)
    {
        string c6 = call.Length >= 3 && char.IsAsciiDigit(call[2]) ? call : " " + call;
        c6 = c6.PadRight(6);
        static ulong Alnum37(char c) => c == ' ' ? 0UL : char.IsAsciiDigit(c) ? (ulong)(c - '0' + 1) : (ulong)(c - 'A' + 11);
        static ulong Letter27(char c) => c == ' ' ? 0UL : (ulong)(c - 'A' + 1);
        ulong n = Alnum37(c6[0]);
        n = n * 36 + (c6[1] == ' ' ? 0UL : char.IsAsciiDigit(c6[1]) ? (ulong)(c6[1] - '0') : (ulong)(c6[1] - 'A' + 10));
        n = n * 10 + (ulong)(c6[2] - '0');
        n = n * 27 + Letter27(c6[3]);
        n = n * 27 + Letter27(c6[4]);
        n = n * 27 + Letter27(c6[5]);
        return Ntokens + Max22 + n;
    }

    private static ulong Hash22(string call) => (HashMultiplier * TestFt8Encoder.EncodeNonstandardCall58(call)) >> 42 & 0x3FFFFFUL;

    /// <summary>The 28-bit field that carries <paramref name="call"/> as its 22-bit hash (a call that is not standard).</summary>
    internal static ulong HashedCallField(string call) => Ntokens + Hash22(call);

    /// <summary>The 10-bit hash of a call (the top 10 of its 22 bits).</summary>
    internal static int Hash10(string call) => (int)(Hash22(call) >> 12);

    internal static bool[] Dxpedition(string call1, string call2, int hash10, int report)
    {
        var bits = new bool[77];
        Put(bits, 0, 28, StandardCall28(call1));
        Put(bits, 28, 28, StandardCall28(call2));
        Put(bits, 56, 10, (ulong)hash10);
        Put(bits, 66, 5, (ulong)((report + 30) / 2));
        Put(bits, 71, 3, 1);
        Put(bits, 74, 3, 0);
        return bits;
    }

    internal static bool[] ArrlRtty(bool tu, string call1, string call2, bool r, int rstMiddleDigit, int s13)
        => ArrlRtty(tu, StandardCall28(call1), StandardCall28(call2), r, rstMiddleDigit, s13);

    internal static bool[] ArrlRtty(bool tu, string call1, ulong field2, bool r, int rstMiddleDigit, int s13)
        => ArrlRtty(tu, StandardCall28(call1), field2, r, rstMiddleDigit, s13);

    private static bool[] ArrlRtty(bool tu, ulong field1, ulong field2, bool r, int rstMiddleDigit, int s13)
    {
        var bits = new bool[77];
        Put(bits, 0, 1, tu ? 1UL : 0UL);
        Put(bits, 1, 28, field1);
        Put(bits, 29, 28, field2);
        Put(bits, 57, 1, r ? 1UL : 0UL);
        Put(bits, 58, 3, (ulong)(rstMiddleDigit - 2));
        Put(bits, 61, 13, (ulong)s13);
        Put(bits, 74, 3, 3);
        return bits;
    }
}
