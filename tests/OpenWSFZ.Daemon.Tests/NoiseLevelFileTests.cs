using System.Text;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// NOISE-HUM (FR-187, FR-188; spec section 7 items 4 to 6): the key latch, <c>noise-levels.csv</c> through the real writer and monitor on files in a temporary
/// folder, and the monitor's isolation from the decode path. No delay: waits are on a condition (<see cref="Poll"/>) or on a gate the test controls.
/// </summary>
[Trait("Category", "Unit")]
public sealed class NoiseLevelFileTests : IDisposable
{
    private static readonly DateTime Cycle = new(2026, 12, 15, 20, 15, 0, DateTimeKind.Utc);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "owsfz-noise-" + Guid.NewGuid().ToString("N"));
    private string CsvPath => Path.Combine(_dir, "noise-levels.csv");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class Store(AppConfig config) : IConfigStore
    {
        public AppConfig Current { get; } = config;
        public event Action<AppConfig>? OnSaved;
        public Task SaveAsync(AppConfig c, CancellationToken ct = default) { OnSaved?.Invoke(c); return Task.CompletedTask; }
    }

    private sealed class Recorder<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Text)> All { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (All) All.Add((logLevel, formatter(state, exception)));
        }
        public int Warnings { get { lock (All) return All.Count(e => e.Level >= LogLevel.Warning); } }
    }

    private NoiseLevelWriter Writer(Recorder<NoiseLevelWriter> log, bool enabled = true, bool noiseLog = true, string? allTxt = null)
        => new(new Store(new AppConfig() with { DecodeLog = new DecodeLogConfig(enabled, allTxt ?? Path.Combine(_dir, "ALL.TXT"), 0.0, true, noiseLog) }), log);

    private static NoiseLevelRow Row(string utc = "261215_201500", double? dial = 7.074, double level = -46.34, double floor = 12.449, double ft8 = 41.0,
        double h50 = 9.8, double h100 = 18.25, bool tx = false, bool alert = false)
        => new(utc, dial, level, floor, ft8, h50, h100, tx, alert, null);

    // ── The key latch (design D4) ───────────────────────────────────────────

    private sealed class Clock { public DateTime Now = Cycle; }

    [Fact(DisplayName = "FR-187: a transmission that ended inside the window counts as keyed in it, though IsKeyed is false at the window's end")]
    public void Latch_KeyUpInsideWindow_StillKeyed()
    {
        var clock = new Clock();
        var tracker = new PttKeyTracker(() => clock.Now);

        clock.Now = Cycle.AddSeconds(2);  tracker.Set(true);
        clock.Now = Cycle.AddSeconds(14); tracker.Set(false);

        tracker.IsKeyed.Should().BeFalse("the instantaneous state is what the old reading would have used");
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeTrue();
    }

    [Fact(DisplayName = "FR-187: a transmission wholly before the window, or starting after it, is not keyed in it")]
    public void Latch_OutsideWindow_NotKeyed()
    {
        var clock = new Clock();
        var tracker = new PttKeyTracker(() => clock.Now);
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeFalse("never keyed");

        clock.Now = Cycle.AddSeconds(-14); tracker.Set(true);
        clock.Now = Cycle.AddSeconds(-1);  tracker.Set(false);
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeFalse("it ended before the window began");

        clock.Now = Cycle.AddSeconds(15.5); tracker.Set(true);
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeFalse("it began after the window closed");
    }

    [Fact(DisplayName = "FR-187: a transmission that began in the window and is still keyed, or began before it and ended inside it, is keyed in it")]
    public void Latch_SpansTheEdges()
    {
        var clock = new Clock();
        var tracker = new PttKeyTracker(() => clock.Now);

        clock.Now = Cycle.AddSeconds(-5); tracker.Set(true);
        clock.Now = Cycle.AddSeconds(3);  tracker.Set(false);
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeTrue("it began before and ended inside");

        clock.Now = Cycle.AddSeconds(10); tracker.Set(true);
        tracker.WasKeyedBetween(Cycle, Cycle.AddSeconds(15)).Should().BeTrue("still keyed at the end");
    }

    // ── The file (spec section 5) ───────────────────────────────────────────

    private const string RowPattern = @"^\d{6}_\d{6},(\d+\.\d{3})?,-?\d+\.\d,-?\d+\.\d,-?\d+\.\d,-?\d+\.\d,-?\d+\.\d,[01],[01]$";

    [Fact(DisplayName = "FR-188: header once, the columns in order, CRLF, F1 numbers, F3 dial; every written row passes the numbers-only format check")]
    public async Task File_HeaderOnce_ColumnsInOrder_NumbersOnly()
    {
        var writer = Writer(new Recorder<NoiseLevelWriter>());

        await writer.AppendAsync(Row());
        await writer.AppendAsync(Row("261215_201515", dial: null, level: -999.0, floor: -90.0, ft8: -90.0, h50: 0.0, h100: 0.0, tx: true, alert: true));
        await writer.AppendAsync(Row("261215_201530", level: -0.04, h50: -0.04));

        var bytes = await File.ReadAllBytesAsync(CsvPath);
        var text = Encoding.ASCII.GetString(bytes);
        text.Should().EndWith("\r\n");
        text.Replace("\r\n", "").Should().NotContain("\n").And.NotContain("\r");
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        lines[0].Should().Be("utc,dial_mhz,level_dbfs,floor_db,ft8_band_db,hum50_db,hum100_db,tx,alert");
        lines.Count(l => l == lines[0]).Should().Be(1, "the header is written once");
        lines[1].Should().Be("261215_201500,7.074,-46.3,12.4,41.0,9.8,18.2,0,0");
        lines[2].Should().Be("261215_201515,,-999.0,-90.0,-90.0,0.0,0.0,1,1", "an unknown dial is empty");
        lines[3].Should().Be("261215_201530,7.074,0.0,12.4,41.0,0.0,18.2,0,0", "-0.0 is written as 0.0");
        foreach (var line in lines.Skip(1)) Regex.IsMatch(line, RowPattern).Should().BeTrue(line);
        bytes.Should().OnlyContain(b => b < 128, "ASCII");
    }

    [Fact(DisplayName = "FR-188: an existing non-empty file gets no second header; an empty one gets one")]
    public async Task File_HeaderOnlyForNewOrEmpty()
    {
        Directory.CreateDirectory(_dir);
        await File.WriteAllTextAsync(CsvPath, "");
        var writer = Writer(new Recorder<NoiseLevelWriter>());
        await writer.AppendAsync(Row());
        (await File.ReadAllLinesAsync(CsvPath)).Should().HaveCount(2);

        var again = Writer(new Recorder<NoiseLevelWriter>());   // a second run of the daemon
        await again.AppendAsync(Row("261215_201515"));
        (await File.ReadAllLinesAsync(CsvPath)).Should().HaveCount(3);
    }

    [Fact(DisplayName = "FR-188: noiseLog false, or decodeLog.enabled false: no file is created")]
    public async Task Settings_Off_NoFile()
    {
        await Writer(new Recorder<NoiseLevelWriter>(), noiseLog: false).AppendAsync(Row());
        await Writer(new Recorder<NoiseLevelWriter>(), enabled: false).AppendAsync(Row());

        File.Exists(CsvPath).Should().BeFalse();
    }

    [Fact(DisplayName = "FR-188: the file goes beside the configured ALL.TXT, not beside the daemon")]
    public async Task File_BesideConfiguredAllTxt()
    {
        var elsewhere = Path.Combine(_dir, "sub", "ALL.TXT");

        await Writer(new Recorder<NoiseLevelWriter>(), allTxt: elsewhere).AppendAsync(Row());

        File.Exists(Path.Combine(_dir, "sub", "noise-levels.csv")).Should().BeTrue();
    }

    [Fact(DisplayName = "FR-188: an I/O failure is one warning and does not throw")]
    public async Task IoFailure_OneWarning()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "blocker");
        await File.WriteAllTextAsync(blocker, "a file where a folder is needed");
        var log = new Recorder<NoiseLevelWriter>();

        await Writer(log, allTxt: Path.Combine(blocker, "ALL.TXT")).AppendAsync(Row());

        log.Warnings.Should().Be(1);
        log.All.Single(e => e.Level >= LogLevel.Warning).Text.Should().Contain("FR-188");
    }

    // ── The monitor: rows, history, off the decode path ──────────────────────

    private sealed class Rig
    {
        public readonly List<NoiseLevelRow> Published = [];
        public readonly List<NoiseLevelRow> Written = [];
        public readonly Recorder<NoiseMonitor> Log = new();
        public Func<DateTime, DateTime, bool> WasKeyed = (_, _) => false;
        public Func<float[], NoiseMeasurementResult> Measure = _ => new NoiseMeasurementResult(-46.0, 10.0, 40.0, 5.0, 12.0);

        public NoiseMonitor Build() => new(
            (from, to) => WasKeyed(from, to),
            row => { lock (Written) Written.Add(row); return Task.CompletedTask; },
            row => { lock (Published) Published.Add(row); },
            Log,
            pcm => Measure(pcm));
        public int PublishedCount { get { lock (Published) return Published.Count; } }
    }

    [Fact(DisplayName = "FR-187: a window gives one row: the stamp as ALL.TXT writes it, the dial, the numbers, tx from the latch, and the larger hum")]
    public async Task Monitor_OneRowPerWindow()
    {
        var rig = new Rig { WasKeyed = (from, to) => from == Cycle && to == Cycle.AddSeconds(15) };
        var monitor = rig.Build();

        monitor.Offer(new float[10], Cycle, 7.074);
        await Poll.UntilAsync(() => rig.PublishedCount == 1);

        var row = rig.Published.Single();
        row.Utc.Should().Be("261215_201500");
        row.DialMhz.Should().Be(7.074);
        row.LevelDbfs.Should().Be(-46.0);
        row.Tx.Should().BeTrue("the latch was asked about exactly this window");
        row.HumDb.Should().Be(12.0);
        row.Alert.Should().BeFalse();
        monitor.Snapshot().Should().Equal(row);
    }

    [Fact(DisplayName = "FR-187: the history keeps the last 240 rows, oldest first, with no file and decodeLog off (it is memory)")]
    public async Task Monitor_History_240_Trimmed()
    {
        var rig = new Rig();
        var monitor = rig.Build();

        for (int i = 0; i < NoiseHistory.Capacity + 5; i++)
        {
            monitor.Offer(new float[10], Cycle.AddSeconds(15 * i), 7.074);
            await monitor.WhenIdleAsync();
        }

        var snapshot = monitor.Snapshot();
        snapshot.Should().HaveCount(NoiseHistory.Capacity);
        snapshot[0].Utc.Should().Be(Cycle.AddSeconds(15 * 5).ToString("yyMMdd_HHmmss"));
        snapshot[^1].Utc.Should().Be(Cycle.AddSeconds(15 * (NoiseHistory.Capacity + 4)).ToString("yyMMdd_HHmmss"));
        rig.Written.Should().HaveCount(NoiseHistory.Capacity + 5, "every row goes to the file writer, which decides on its own settings");
    }

    [Fact(DisplayName = "FR-187: the alert state in a row is the state after that row, from 124 non-TX cycles")]
    public async Task Monitor_AlertInRow()
    {
        double hum = 5.0;
        var rig = new Rig { Measure = _ => new NoiseMeasurementResult(-46.0, 10.0, 40.0, 1.0, hum) };
        var monitor = rig.Build();
        int n = 0;
        async Task Next() { monitor.Offer(new float[10], Cycle.AddSeconds(15 * n++), 7.074); await monitor.WhenIdleAsync(); }

        for (int i = 0; i < NoiseHumAlert.BaselineCycles; i++) await Next();
        hum = 17.0;
        for (int i = 0; i < NoiseHumAlert.AlertCycles; i++) await Next();

        var rows = monitor.Snapshot();
        rows.Take(NoiseHumAlert.BaselineCycles).Should().OnlyContain(r => !r.Alert && r.Baseline == null);
        rows[^2].Alert.Should().BeFalse();
        rows[^1].Alert.Should().BeTrue();
        rows[^1].Baseline.Should().Be(5.0);
    }

    [Fact(DisplayName = "FR-187: a measurement that throws is one warning, and the next window is measured")]
    public async Task Monitor_ThrowingMeasurement_OneWarning()
    {
        var rig = new Rig();
        int calls = 0;
        rig.Measure = _ => ++calls == 1 ? throw new InvalidOperationException("boom") : new NoiseMeasurementResult(-46, 10, 40, 5, 12);
        var monitor = rig.Build();

        monitor.Offer(new float[10], Cycle, 7.074);
        await monitor.WhenIdleAsync();
        monitor.Offer(new float[10], Cycle.AddSeconds(15), 7.074);
        await monitor.WhenIdleAsync();

        rig.Log.Warnings.Should().Be(1);
        rig.PublishedCount.Should().Be(1);
    }

    [Fact(DisplayName = "FR-187: a non-finite measurement is not recorded or written")]
    public async Task Monitor_NonFinite_NotRecorded()
    {
        var rig = new Rig { Measure = _ => new NoiseMeasurementResult(double.NaN, 1, 1, 1, 1) };
        var monitor = rig.Build();

        monitor.Offer(new float[10], Cycle, 7.074);
        await monitor.WhenIdleAsync();

        rig.PublishedCount.Should().Be(0);
        rig.Written.Should().BeEmpty();
        monitor.Snapshot().Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-187: the monitor measures a copy: the caller's array may change at once")]
    public async Task Monitor_MeasuresACopy()
    {
        var gate = new ManualResetEventSlim(false);
        float firstSample = 0;
        var rig = new Rig();
        rig.Measure = pcm => { gate.Wait(); firstSample = pcm[0]; return new NoiseMeasurementResult(-46, 10, 40, 5, 12); };
        var monitor = rig.Build();
        var window = new float[10];
        window[0] = 0.25f;

        monitor.Offer(window, Cycle, 7.074);
        window[0] = 99f;
        gate.Set();
        await monitor.WhenIdleAsync();

        firstSample.Should().Be(0.25f);
    }

    // ── Off the decode path (spec section 7 item 4) ──────────────────────────

    /// <summary>What a run of the pump produced, to compare with and without the measurement.</summary>
    private sealed record Outcome(List<string> Events, List<string> AllTxt, List<DecodeBatch> Batches);

    private static DecodeResult R(string message, int freq) => new("20:15:00", -10, 0.2, freq, message);

    private static async Task<Outcome> RunPumpAsync(Action<float[], DateTime, double?>? measureNoise, int windows)
    {
        var events = new List<string>();
        var allTxt = new List<string>();
        var answerer = System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>();
        var caller   = System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>();
        var external = System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>();
        var pump = new DecodePump(new DecodePumpDependencies(
            CurrentDialFrequency:     () => 14.074,
            FallbackDialFrequency:    () => 0.0,
            DeriveBand:               _ => "20m",
            DecodeStaged:             async (pcm, cs, band, publishBatch, _) =>
            {
                await publishBatch(1, [R("CQ Q1ABC JO33", 1500)]);
                await publishBatch(2, [R("CQ Q1DEF EN37", 2100)]);
            },
            ApplyNoiseSuppression:    r => r,
            PublishToPanel:           r => { events.Add($"panel:{r.Count}"); return Task.CompletedTask; },
            AppendAllTxt:             (stamp, dial, r) => { allTxt.Add($"{stamp:yyMMdd_HHmmss}|{dial:F3}|{string.Join(';', r.Select(x => $"{x.FreqHz}:{x.Message}"))}"); return Task.CompletedTask; },
            EnqueueArchive:           (pcm, cs, closed, count, dial) => events.Add($"archive:{count}"),
            AdmitNewValues:           r => null,
            PublishFilterState:       _ => { },
            AnswererChannel:          answerer.Writer,
            CallerChannel:            caller.Writer,
            ExternalReportingChannel: external.Writer,
            Logger:                   Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
        {
            MeasureNoise = measureNoise,
        });

        async IAsyncEnumerable<(float[] Pcm, DateTime CycleStart, double? DialFrequency)> Source()
        {
            for (int i = 0; i < windows; i++)
                yield return (new float[180_000], Cycle.AddSeconds(15 * i), 14.074);
            await Task.CompletedTask;
        }

        await pump.RunAsync(Source(), CancellationToken.None);

        var batches = new List<DecodeBatch>();
        while (answerer.Reader.TryRead(out var b)) batches.Add(b);
        while (caller.Reader.TryRead(out var b)) batches.Add(b);
        while (external.Reader.TryRead(out var b)) batches.Add(b);
        return new Outcome(events, allTxt, batches);
    }

    [Fact(DisplayName = "FR-187: with the measurement parked, decode rows, ALL.TXT lines and every channel's batches equal a run without it, and the skip counter rises")]
    public async Task OffTheDecodePath_SlowMeasurement_ChangesNothing()
    {
        var baseline = await RunPumpAsync(measureNoise: null, windows: 4);

        var gate = new ManualResetEventSlim(false);
        var rig = new Rig { Measure = _ => { gate.Wait(); return new NoiseMeasurementResult(-46, 10, 40, 5, 12); } };
        var monitor = rig.Build();
        Outcome withMeasurement;
        try
        {
            // The first window parks the measurement for the whole run; windows 2 to 4 arrive while it runs.
            withMeasurement = await RunPumpAsync(monitor.Offer, windows: 4);
            monitor.SkippedCount.Should().Be(3, "windows 2, 3 and 4 found the measurement still running");
            rig.PublishedCount.Should().Be(0, "the parked measurement has published nothing, and the pump did not wait for it");
        }
        finally { gate.Set(); }
        await monitor.WhenIdleAsync();

        withMeasurement.Events.Should().Equal(baseline.Events);
        withMeasurement.AllTxt.Should().Equal(baseline.AllTxt);
        withMeasurement.Batches.Should().HaveSameCount(baseline.Batches);
        withMeasurement.Batches.Select(b => (b.BatchNumber, b.CycleStart, string.Join(';', b.Results.Select(r => r.Message))))
            .Should().Equal(baseline.Batches.Select(b => (b.BatchNumber, b.CycleStart, string.Join(';', b.Results.Select(r => r.Message)))));
        rig.PublishedCount.Should().Be(1, "after release, the one measurement that ran is published; the skipped windows have no row");
    }

    [Fact(DisplayName = "FR-187: a window the pump discards for a dial change is not measured")]
    public async Task DiscardedWindow_NotMeasured()
    {
        var offered = new List<DateTime>();
        var pump = new DecodePump(new DecodePumpDependencies(
            CurrentDialFrequency:     () => 7.074,                 // the live dial moved on
            FallbackDialFrequency:    () => 0.0,
            DeriveBand:               _ => "40m",
            DecodeStaged:             (pcm, cs, band, publishBatch, _) => Task.CompletedTask,
            ApplyNoiseSuppression:    r => r,
            PublishToPanel:           _ => Task.CompletedTask,
            AppendAllTxt:             (_, _, _) => Task.CompletedTask,
            EnqueueArchive:           (_, _, _, _, _) => { },
            AdmitNewValues:           _ => null,
            PublishFilterState:       _ => { },
            AnswererChannel:          System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>().Writer,
            CallerChannel:            System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>().Writer,
            ExternalReportingChannel: System.Threading.Channels.Channel.CreateUnbounded<DecodeBatch>().Writer,
            Logger:                   Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance)
        {
            MeasureNoise = (_, cs, _) => offered.Add(cs),
        });

        async IAsyncEnumerable<(float[] Pcm, DateTime CycleStart, double? DialFrequency)> Source()
        {
            yield return (new float[180_000], Cycle, 14.074);          // captured on 20 m, dial now 40 m: discarded
            yield return (new float[180_000], Cycle.AddSeconds(15), 7.074);
            await Task.CompletedTask;
        }
        await pump.RunAsync(Source(), CancellationToken.None);

        offered.Should().Equal(Cycle.AddSeconds(15));
    }
}
