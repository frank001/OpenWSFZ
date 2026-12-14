using System.Text;
using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.Ft8;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// PATH-LOG (FR-183, FR-184): <c>decode-paths.csv</c> beside ALL.TXT, through the real writers and pump, on files in a temporary folder. Q-prefix messages
/// (NFR-021); no delay.
/// </summary>
[Trait("Category", "Unit")]
public sealed class DecodePathLogTests : IDisposable
{
    private static readonly DateTime Cycle = new(2026, 12, 13, 20, 34, 30, DateTimeKind.Utc);
    private const double Dial = 7.074;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "owsfz-pathlog-" + Guid.NewGuid().ToString("N"));
    private string AllTxtPath => Path.Combine(_dir, "ALL.TXT");
    private string CsvPath => Path.Combine(_dir, "decode-paths.csv");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static readonly DecodeResult Plain = new("20:34:30", -14, 0.3, 1234, "CQ Q1ABC JO22") { DecodedBy = DecodePath.A, DecodeRound = 0 };
    private static readonly DecodeResult Later = new("20:34:30", -18, -0.1, 900, "Q1ABC Q2DEF RR73") { DecodedBy = DecodePath.B, DecodeRound = 2 };
    private static readonly DecodeResult Act = new("20:34:30", -21, 0.2, 2100, "CQ Q3GHI JO33")
        { DecodedBy = DecodePath.OsdRescue, DecodeRound = 0, OsdRescued = true, OsdActionable = true, OsdInQso = true };
    private static readonly DecodeResult Unconf = new("20:34:30", -22, 0.2, 2200, "Q4JKL Q5MNO KN12")
        { DecodedBy = DecodePath.OsdWeak, DecodeRound = 0, OsdRescued = true, OsdUnconfirmed = true };

    private static readonly WithheldDecode Hidden = new("20:34:30", -23, 0.5, 2300, DecodePath.OsdWeak, 0, DecodeWithheldReason.Hidden);
    private static readonly WithheldDecode Gated = new("20:34:30", -17, 0.5, 2400, DecodePath.OsdRescue, 0, DecodeWithheldReason.Gated);

    private sealed class Store(AppConfig config) : IConfigStore
    {
        public AppConfig Current { get; } = config;
        public event Action<AppConfig>? OnSaved;
        public Task SaveAsync(AppConfig c, CancellationToken ct = default) { OnSaved?.Invoke(c); return Task.CompletedTask; }
    }

    private sealed class Warnings : ILogger<DecodePathLogWriter>
    {
        public List<string> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning) All.Add(formatter(state, exception));
        }
    }

    private (AllTxtWriter AllTxt, DecodePathLogWriter Paths, Warnings Warnings) Writers(bool pathLog = true, bool enabled = true)
    {
        var store = new Store(new AppConfig() with { DecodeLog = new DecodeLogConfig(enabled, AllTxtPath, 0.0, pathLog) });
        var warnings = new Warnings();
        var paths = new DecodePathLogWriter(store, warnings);
        return (new AllTxtWriter(store, NullLogger<AllTxtWriter>.Instance, paths), paths, warnings);
    }

    [Fact(DisplayName = "FR-183: shown rows are ALL.TXT's lines, in order, with equal utc, snr, dt and freq_hz; path, round, pass and flags beside them")]
    public async Task ShownRows_AgreeWithAllTxt()
    {
        var (allTxt, _, _) = Writers();

        await allTxt.AppendAsync(Cycle, Dial, [Plain, Later, Act, Unconf, Plain with { PartialPass = true, DecodeRound = null }]);

        var lines = File.ReadAllLines(AllTxtPath);
        var rows = File.ReadAllLines(CsvPath);
        rows[0].Should().Be("utc,dial_mhz,snr,dt,freq_hz,path,round,pass,status,osd");
        rows.Skip(1).Should().Equal(
            "261213_203430,7.074,-14,0.3,1234,A,0,full,shown,",
            "261213_203430,7.074,-18,-0.1,900,B,2,full,shown,",
            "261213_203430,7.074,-21,0.2,2100,OSD-RESCUE,0,full,shown,act+qso",
            "261213_203430,7.074,-22,0.2,2200,OSD-WEAK,0,full,shown,unconf",
            "261213_203430,7.074,-14,0.3,1234,A,,partial,shown,");
        for (int i = 0; i < lines.Length; i++)
        {
            string[] txt = lines[i].Split(' ', StringSplitOptions.RemoveEmptyEntries);
            string[] csv = rows[i + 1].Split(',');
            (csv[0], csv[1], csv[2], csv[3], csv[4]).Should().Be((txt[0], txt[1], txt[4], txt[5], txt[6]));
        }
        rows.Length.Should().Be(lines.Length + 1);
    }

    [Fact(DisplayName = "FR-183: withheld rows are written hidden or gated, with no flags; duplicates are written as counted")]
    public async Task WithheldRows()
    {
        var (_, paths, _) = Writers();

        await paths.AppendWithheldAsync(Cycle, Dial, [Hidden, Gated, Gated]);

        File.ReadAllLines(CsvPath).Skip(1).Should().Equal(
            "261213_203430,7.074,-23,0.5,2300,OSD-WEAK,0,full,hidden,",
            "261213_203430,7.074,-17,0.5,2400,OSD-RESCUE,0,full,gated,",
            "261213_203430,7.074,-17,0.5,2400,OSD-RESCUE,0,full,gated,");
    }

    [Fact(DisplayName = "FR-186: an order-3 rescue row is written with path OSD-RESCUE3, shown or withheld")]
    public async Task OrderThreeRows()
    {
        var (allTxt, paths, _) = Writers();

        await allTxt.AppendAsync(Cycle, Dial, [Act with { DecodedBy = DecodePath.OsdRescue3 }]);
        await paths.AppendWithheldAsync(Cycle, Dial, [Gated with { Path = DecodePath.OsdRescue3 }]);

        File.ReadAllLines(CsvPath).Skip(1).Should().Equal(
            "261213_203430,7.074,-21,0.2,2100,OSD-RESCUE3,0,full,shown,act+qso",
            "261213_203430,7.074,-17,0.5,2400,OSD-RESCUE3,0,full,gated,");
    }

    [Fact(DisplayName = "FR-184: no field of any row, shown, hidden or gated, holds three or more characters of a message, callsign or grid of the cycle")]
    public async Task NoMessageContent()
    {
        var (allTxt, paths, _) = Writers();
        DecodeResult[] shown = [Plain, Later, Act, Unconf];

        await allTxt.AppendAsync(Cycle, Dial, shown);
        await paths.AppendWithheldAsync(Cycle, Dial, [Hidden, Gated]);

        var secrets = shown.Select(r => r.Message).SelectMany(m => m.Split(' ').Append(m))
            .SelectMany(s => Enumerable.Range(0, Math.Max(0, s.Length - 2)).Select(i => s.Substring(i, 3))).Distinct().ToList();
        foreach (string field in File.ReadAllLines(CsvPath).SelectMany(l => l.Split(',')))
            foreach (string part in secrets)
                field.Should().NotContain(part);
    }

    [Fact(DisplayName = "FR-183: the header is written to a new or empty file only, and the file is CRLF ASCII")]
    public async Task HeaderOnce_CrlfAscii()
    {
        var (allTxt, _, _) = Writers();
        Directory.CreateDirectory(_dir);
        File.WriteAllText(CsvPath, "");

        await allTxt.AppendAsync(Cycle, Dial, [Plain]);
        await allTxt.AppendAsync(Cycle.AddSeconds(15), Dial, [Plain]);

        byte[] bytes = File.ReadAllBytes(CsvPath);
        bytes.Should().OnlyContain(b => b < 128);
        string text = Encoding.ASCII.GetString(bytes);
        text.Split("\r\n").Should().HaveCount(4).And.HaveElementAt(3, "");
        text.Split("\r\n").Count(l => l == DecodePathLogWriter.Header).Should().Be(1);
        text.Should().StartWith(DecodePathLogWriter.Header + "\r\n");
    }

    [Theory(DisplayName = "FR-183: pathLog off, or the decode log off, creates no path file")]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task SettingOff_NoFile(bool pathLog, bool enabled)
    {
        var (allTxt, paths, _) = Writers(pathLog, enabled);

        await allTxt.AppendAsync(Cycle, Dial, [Plain]);
        await paths.AppendWithheldAsync(Cycle, Dial, [Hidden]);

        File.Exists(CsvPath).Should().BeFalse();
        File.Exists(AllTxtPath).Should().Be(enabled);
    }

    [Fact(DisplayName = "FR-183: an empty list writes nothing")]
    public async Task EmptyList_NoFile()
    {
        var (allTxt, paths, _) = Writers();

        await allTxt.AppendAsync(Cycle, Dial, []);
        await paths.AppendWithheldAsync(Cycle, Dial, []);

        File.Exists(CsvPath).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-183: a path file that cannot be written gives one warning and ALL.TXT is written")]
    public async Task WriteFailure_OneWarning()
    {
        var (allTxt, _, warnings) = Writers();
        Directory.CreateDirectory(CsvPath);   // a folder where the file should be

        await allTxt.AppendAsync(Cycle, Dial, [Plain]);

        File.ReadAllLines(AllTxtPath).Should().ContainSingle();
        warnings.All.Should().ContainSingle().Which.Should().NotContain("Q1ABC");
    }

    private sealed class Rig
    {
        public readonly List<DecodeResult> Panel = [];
        public readonly Dictionary<string, Channel<DecodeBatch>> Feeds =
            new[] { "answerer", "caller", "hound", "external", "psk" }.ToDictionary(n => n, _ => Channel.CreateUnbounded<DecodeBatch>());

        public DecodePump Build(AllTxtWriter allTxt, DecodePathLogWriter paths, DecodeResult[] batch1, DecodeResult[] batch2, WithheldDecode[] withheld) => new(new DecodePumpDependencies(
            CurrentDialFrequency:     () => Dial,
            FallbackDialFrequency:    () => 0.0,
            DeriveBand:               _ => "40m",
            DecodeStaged:             async (_, _, _, publish, _) => { await publish(1, batch1); if (batch2.Length > 0) await publish(2, batch2); },
            ApplyNoiseSuppression:    r => r,
            PublishToPanel:           r => { Panel.AddRange(r); return Task.CompletedTask; },
            AppendAllTxt:             allTxt.AppendAsync,
            EnqueueArchive:           (_, _, _, _, _) => { },
            AdmitNewValues:           _ => null,
            PublishFilterState:       _ => { },
            AnswererChannel:          Feeds["answerer"].Writer,
            CallerChannel:            Feeds["caller"].Writer,
            ExternalReportingChannel: Feeds["external"].Writer,
            Logger:                   NullLogger.Instance)
        {
            HoundChannel = Feeds["hound"].Writer,
            PskReporterChannel = Feeds["psk"].Writer,
            LogWithheld = (cycle, dial) => paths.AppendWithheldAsync(cycle, dial, withheld),
            Partial = Partial,
        });

        public PartialPassDependencies? Partial { get; init; }

        public string Drained() => string.Join("\n", Feeds.OrderBy(f => f.Key).Select(f =>
        {
            var batches = new List<string>();
            while (f.Value.Reader.TryRead(out var b)) batches.Add($"{b.BatchNumber}:{string.Join('|', b.Results.Select(r => r.ToString()))}");
            return f.Key + " " + string.Join(";", batches);
        }));
    }

    private static async IAsyncEnumerable<(float[] Pcm, DateTime CycleStart, double? DialFrequency)> OneWindow()
    {
        yield return (new float[180_000], Cycle, Dial);
        await Task.CompletedTask;
    }

    [Fact(DisplayName = "FR-183: a row the partial pass showed is logged pass=partial, and the full window adds no second shown row for it")]
    public async Task PartialThenFull_OneShownRow()
    {
        var (allTxt, paths, _) = Writers();
        var early = Plain with { PartialPass = true, DecodeRound = null };
        var rig = new Rig
        {
            Partial = new PartialPassDependencies(
                Decode:     (_, _, _, _, _, _) => Task.FromResult(new PartialDecodeResult([early], 0, Failed: false)),
                CutSeconds: () => 13.0,
                UtcNow:     () => Cycle.AddSeconds(13)),
        };
        var pump = rig.Build(allTxt, paths, [], [], []);

        await pump.HandlePartialAsync(new PartialWindow(new float[180_000], 156_000, Cycle, Dial));
        await pump.PublishFirstAsync([Plain, Later], new float[180_000], Cycle, Cycle, Dial);

        File.ReadAllLines(AllTxtPath).Should().HaveCount(2);
        File.ReadAllLines(CsvPath).Skip(1).Select(l => string.Join(',', l.Split(',')[4..9])).Should().Equal(
            "1234,A,,partial,shown", "900,B,2,full,shown");
    }

    [Fact(DisplayName = "FR-183: with the setting on or off, ALL.TXT's bytes, the panel and every feed are the same; on, the pump logs shown then withheld rows")]
    public async Task OnAndOff_NothingElseChanges()
    {
        var seen = new List<(string AllTxt, DecodeResult[] Panel, string Feeds)>();
        foreach (bool on in new[] { false, true })
        {
            if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
            var (allTxt, paths, _) = Writers(pathLog: on);
            var rig = new Rig();

            await rig.Build(allTxt, paths, [Plain, Act], [Later, Unconf], [Hidden, Gated]).RunAsync(OneWindow(), CancellationToken.None);

            seen.Add((File.ReadAllText(AllTxtPath), rig.Panel.ToArray(), rig.Drained()));
            File.Exists(CsvPath).Should().Be(on);
        }

        seen[1].AllTxt.Should().Be(seen[0].AllTxt);
        seen[1].Panel.Should().Equal(seen[0].Panel);
        seen[1].Feeds.Should().Be(seen[0].Feeds);
        File.ReadAllLines(CsvPath).Skip(1).Select(l => l.Split(',')[8]).Should().Equal("shown", "shown", "shown", "shown", "hidden", "gated");
    }
}
