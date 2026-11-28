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

    /// <summary>Recorded on the base build (shim 20260083); keyed by input and CQ-AP setting.</summary>
    private static readonly Dictionary<string, string> Expected = new()
    {
        ["synth-qso-01 cq0"] = "F8DDB38B347AFFC9CC46594F5834339420DD5F0A7DFA892BB1E0E3022643F128",
        ["synth-qso-01 cq1"] = "6EDBB89EDD3A274EE7738416510018CF22E28FA42CFC1A7E484EE62B28285ED4",
        ["synth-qso-02 cq0"] = "5E00AA5CADF8971C1305E90344B019E112ECFF90E72540E902B431DFBD861DE1",
        ["synth-qso-02 cq1"] = "C1039FC64101F91B13F8AD482008FBCC2B516E69930E81C067393678DFB590B0",
        ["synth-qso-03 cq0"] = "A04B5DC39B8F2D7E6AEF39D13B60256482D4FC63AFF95B759F7C230C58162176",
        ["synth-qso-03 cq1"] = "B08EEEDE2C28E675466B1EB9F8BE7479EEAB1993E9A9CA45B65914B236EC9B65",
        ["mix cq0"]          = "C1BADE869EADF1E096FEF7C237C4F1E94596FCEFB3D4263C54695270F0556A45",
        ["mix cq1"]          = "8298375BD44525DFEBCC2240F0D712522C79CC7E2950589390F931FA4E231C12",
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
        Ft8LibInterop.SetCqApEnabled(false);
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
