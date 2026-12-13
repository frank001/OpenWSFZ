using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using FluentAssertions;
using OpenWSFZ.Ft8.Interop;
using Xunit;
using Xunit.Abstractions;

namespace OpenWSFZ.Ft8.Tests;

/// <summary>
/// QSO-AP test (a): with no constraints armed, the lean engine's published output and probe rows are byte-identical to the build BEFORE QSO-AP (shim 20260083, <c>main</c>
/// <c>0e6c4b1e</c>). The expected SHA-256 values below were recorded by running this same test body against that build's <c>libft8.dll</c> (it uses only the interface that build has),
/// on the committed synth-qso WAVs and their mix, with CQ-AP off and on (CQ-AP's eligibility is the code the change touches). The hash covers every result (frequency, dt bits, SNR,
/// text, tier, round) and every probe row (every field). Synthetic Q-prefix content only (NFR-021).
/// </summary>
[Trait("Category", "RequiresNativeBinary")]
public sealed class LeanEngineQsoApUnarmedGoldenTests(ITestOutputHelper output) : IDisposable
{
    private const int PcmSamples = 180_000;

    /// <summary>
    /// Recorded on the base build (shim 20260083); keyed by input and CQ-AP setting. FIT-COST (shim 20260086) RE-RECORDED these eight, because the fit is no longer bit-identical
    /// to the D2 fit (the later rounds see a residual that differs in the last float bits, so dt bits, SNR and probe fields differ); the portable hashes below (text, tier, round)
    /// did NOT move. The values before FIT-COST, in the order below: F8DDB38B..F128, 6EDBB89E..5ED4, 5E00AA5C..1DE1, C1039FC6..90B0, A04B5DC3..2176, B08EEEDE..9B65, C1BADE86..6A45, 8298375B..1C12
    /// (full values in the commit message of FIT-COST).
    /// <para>#328 (shim 20260088) RE-RECORDED these eight, under spec §3.5 (<c>qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md</c>: expected values
    /// that R5 changes are updated, each listed with its reason). R5 starts the FT8 candidate search at -13 symbols, so the probe rows hold more candidates. Checked on 2026-12-05:
    /// the same build with that one constant put back to -10 reproduces all eight previous values, and the portable hashes below (text, tier, round) did NOT move. Previous values,
    /// in the order below: E0CFDD78..4BA7, 79F67AFB..FBD9, EEA3D6B8..A0A7, FC44A1FF..1594, CC50F3D1..174E, 105202E2..8C0D, FE63FF2A..548B, CBB06FE5..25BB (full values in the
    /// commit message of #328).</para>
    /// </summary>
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["synth-qso-01 cq0"] = "492E423944CE5DA25900FB158F10B9F5BB439F1B9BB92499EBFD72F4EBD5DADD",
        ["synth-qso-01 cq1"] = "A3E82BBAF2D9114B82C4AB10C75220164E88175B421ED43F8415F8AF08131B30",
        ["synth-qso-02 cq0"] = "95596795DCC8ED432F06D1D06DEF6FBBB8BFBAA12B2035874303D8EA67A3B304",
        ["synth-qso-02 cq1"] = "11896EF3BE8FC3248D13CEA39605E9845DF8CC3E531F58E5B929B5CC4530A0DF",
        ["synth-qso-03 cq0"] = "25DB91C497D616565C288B473A35A83E8F9C595613F0FF7BD7031D814D11DC83",
        ["synth-qso-03 cq1"] = "2437C0D7273DD356F4DD8CFD821484C6C29F863D9626F05D05C5183FA570B21D",
        ["mix cq0"]          = "02922DA48936E8DF33DAB47F94BFF55E831BF1BD1C3F342594D9D064A5860216",
        ["mix cq1"]          = "67D9527793A3A726204741F3755AFBB8C068E14C75ACB705EB62F4D21E9EC794",
    };

    /// <summary>
    /// Recorded on the same base build: a hash over the PLATFORM-INDEPENDENT part only (per result: text, tier, round, in order). A numeric golden holds only on the platform that recorded it
    /// (arm64 differs from x86-64 in the last bits of a float; TESTING_STRATEGY section 11), so macOS compares this one; Windows and Linux compare both.
    /// </summary>
    private static readonly Dictionary<string, string> ExpectedPortable = new()
    {
        ["synth-qso-01 cq0"] = "BB211D130E41096CB096C481E3C2C4E36925894DDF9381546710FA4C5B04A85A",
        ["synth-qso-01 cq1"] = "BB211D130E41096CB096C481E3C2C4E36925894DDF9381546710FA4C5B04A85A",
        ["synth-qso-02 cq0"] = "5B26729DC23656787AE19DD9D4FB5EA2D081789E0CDFE8D170F6F3A908B96B6E",
        ["synth-qso-02 cq1"] = "5B26729DC23656787AE19DD9D4FB5EA2D081789E0CDFE8D170F6F3A908B96B6E",
        ["synth-qso-03 cq0"] = "3E54033E18826A197EB5F0C782BC41477608FDC99E39EFDF006C87A3EE5576B6",
        ["synth-qso-03 cq1"] = "3E54033E18826A197EB5F0C782BC41477608FDC99E39EFDF006C87A3EE5576B6",
        ["mix cq0"]           = "F6B999BFB75774BDB305B10457002E53B90572E24C58921A9E2DAC4037201F4C",
        ["mix cq1"]           = "F6B999BFB75774BDB305B10457002E53B90572E24C58921A9E2DAC4037201F4C",
    };

    public void Dispose()
    {
        Ft8LibInterop.SetDecodeParams(10, 0.10f, 60);
        Ft8LibInterop.LeanShutdown();
    }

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

    private static string Hash(LeanCycleOutcome o)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < o.Results.Length; i++)
        {
            var r = o.Results[i];
            sb.Append(r.FreqHz).Append('|').Append(BitConverter.SingleToInt32Bits(r.Dt).ToString("X8")).Append('|').Append(r.Snr).Append('|').Append(r.Message)
              .Append('|').Append(i < o.Tiers.Length ? o.Tiers[i] : -1).Append('|').Append(i < o.Rounds.Length ? o.Rounds[i] : -1).Append('\n');
        }
        sb.Append("--\n");
        foreach (var row in o.ProbeRows) sb.Append(row.ToString()).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    private static string HashPortable(LeanCycleOutcome o)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < o.Results.Length; i++)
            sb.Append(o.Results[i].Message).Append('|').Append(i < o.Tiers.Length ? o.Tiers[i] : -1).Append('|').Append(i < o.Rounds.Length ? o.Rounds[i] : -1).Append('\n');
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    [Fact(DisplayName = "QSO-AP test (a): unarmed, the lean call's results and probe rows (CQ-AP off and on) are byte-identical to the build before QSO-AP on every synth-qso WAV and their mix")]
    public void Unarmed_IsByteIdenticalToTheBuildBeforeQsoAp()
    {
        var inputs = new List<(string Name, float[] Pcm)>
        {
            ("synth-qso-01", LoadFixtureWav("synth-qso-01.wav")), ("synth-qso-02", LoadFixtureWav("synth-qso-02.wav")), ("synth-qso-03", LoadFixtureWav("synth-qso-03.wav")),
            ("mix", Mix("synth-qso-01.wav", "synth-qso-02.wav", "synth-qso-03.wav")),
        };
        var image = new byte[Ft8LibInterop.HashStateSize()];
        Ft8LibInterop.HashStateSave(image);
        bool record = Environment.GetEnvironmentVariable("QSOAP_RECORD") == "1";
        int compared = 0, rows = 0;
        foreach (var (name, pcm) in inputs)
        {
            foreach (bool cq in new[] { false, true })
            {
                Ft8LibInterop.HashStateRestore(image);
                var outcome = Ft8LibInterop.DecodeLeanCycle(pcm, new LeanCycleParams(2, CqAp: cq, Rounds: true, Probe: true));
                Ft8LibInterop.HashStateRestore(image);
                outcome.Stats.Error.Should().Be(LeanCycleStats.Ok);
                string key = $"{name} cq{(cq ? 1 : 0)}";
                string hash = Hash(outcome);
                string portable = HashPortable(outcome);
                if (record) { output.WriteLine($"RECORD {key} {hash} {portable}"); continue; }
                portable.Should().Be(ExpectedPortable[key], $"{key}: the decoded texts, tiers and rounds equal the build before QSO-AP (every platform)");
                if (!OperatingSystem.IsMacOS())   // float fields (dt, probe amplitudes, SNR terms): the recording platform's bits; macOS arm64 differs
                    hash.Should().Be(Expected[key], $"{key}: results and probe rows equal the build before QSO-AP");
                compared++;
                rows += outcome.Results.Length;
            }
        }
        output.WriteLine($"compared {compared} hashes ({rows} published rows in all)");
        if (!record) compared.Should().Be(8);
    }
}
