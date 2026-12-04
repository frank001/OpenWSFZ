using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// decodes-before-slot-end (FR-131), the pump half: the partial pass's publishing, the filter on the full-window batches, the decode gate and the one
/// <c>partial:</c> line per cycle. Recording delegates, a fixed clock, no sleeps. NFR-021: Q-prefix messages only.
/// </summary>
[Trait("Category", "Unit")]
public sealed class DecodePumpPartialPassTests
{
    private static readonly DateTime Cycle1 = new(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Cycle2 = Cycle1.AddSeconds(15);
    private const double Dial = 14.074;
    private const string A = "CQ Q1AAA JO22", B = "CQ Q1BBB JO33", C = "Q1AAA Q1CCC -10", Hidden = "CQ Q1HID IO91";

    private static DecodeResult R(string message, int snr = -10)
        => new(Time: "12:00:00", Snr: snr, Dt: 0.2, FreqHz: 1500, Message: message);

    private sealed class Lines : ILogger
    {
        private readonly List<string> _all = [];
        public IReadOnlyList<string> All { get { lock (_all) return _all.ToList(); } }
        public IReadOnlyList<string> Partial => All.Where(l => l.StartsWith("partial:", StringComparison.Ordinal)).ToList();
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (_all) _all.Add(formatter(state, exception));
        }
    }

    /// <summary>A channel writer that records each batch and whether the decode gate was held when it was written.</summary>
    private sealed class Sink(Func<bool> gateHeld) : ChannelWriter<DecodeBatch>
    {
        public List<(DecodeBatch Batch, bool GateHeld)> Written { get; } = [];
        public override bool TryWrite(DecodeBatch item) { Written.Add((item, gateHeld())); return true; }
        public override ValueTask<bool> WaitToWriteAsync(CancellationToken cancellationToken = default) => new(true);
        public IEnumerable<(int Number, string[] Messages)> Batches
            => Written.Select(w => (w.Batch.BatchNumber, w.Batch.Results.Select(r => r.Message).ToArray()));
    }

    private sealed class Rig
    {
        public DecodePump Pump { get; private set; } = null!;
        public Lines Log { get; } = new();
        public List<(DecodeResult[] Rows, bool GateHeld)> Panel { get; } = [];
        public List<(DecodeResult[] Rows, bool GateHeld)> AllTxt { get; } = [];
        public List<int> Archive { get; } = [];
        public List<(string Message, bool GateHeld)> Admitted { get; } = [];
        public Sink Answerer = null!, Caller = null!, External = null!, Psk = null!;
        public double? CurrentDial = Dial;
        public DateTime Now = Cycle1.AddSeconds(13.1);
        public Func<Task<PartialDecodeResult>> Early = () => Task.FromResult(new PartialDecodeResult([R(A, -20), R(Hidden)], 12.5, Failed: false));
        public List<int> Budgets { get; } = [];
        public int StagedCalls;
        public IReadOnlyList<DecodeResult> Batch1 = [R(A), R(B), R(Hidden)];
        public IReadOnlyList<DecodeResult> Batch2 = [R(C)];
        public double CutSetting = 13.0;

        private bool Held => Pump.DecodeGate.CurrentCount == 0;

        public Rig(bool partialWired = true)
        {
            Answerer = new Sink(() => Held);
            Caller   = new Sink(() => Held);
            External = new Sink(() => Held);
            Psk      = new Sink(() => Held);
            var d = new DecodePumpDependencies(
                CurrentDialFrequency:     () => CurrentDial,
                FallbackDialFrequency:    () => 0.0,
                DeriveBand:               _ => "20m",
                DecodeStaged:             async (_, _, _, publish, _) =>
                {
                    StagedCalls++;
                    await publish(1, Batch1);
                    if (Batch2.Count > 0) await publish(2, Batch2);
                },
                ApplyNoiseSuppression:    r => r.Any(x => x.Message == Hidden) ? r.Where(x => x.Message != Hidden).ToList() : r,
                PublishToPanel:           r => { Panel.Add((r.ToArray(), Held)); return Task.CompletedTask; },
                AppendAllTxt:             (_, _, r) => { AllTxt.Add((r.ToArray(), Held)); return Task.CompletedTask; },
                EnqueueArchive:           (_, _, _, count, _) => Archive.Add(count),
                AdmitNewValues:           r => { Admitted.Add((r.Message, Held)); return null; },
                PublishFilterState:       _ => { },
                AnswererChannel:          Answerer,
                CallerChannel:            Caller,
                ExternalReportingChannel: External,
                Logger:                   Log)
            {
                PskReporterChannel = Psk,
                Partial = !partialWired ? null : new PartialPassDependencies(
                    Decode:     (_, _, _, _, budgetMs, _) => { Budgets.Add(budgetMs); return Early(); },
                    CutSeconds: () => CutSetting,
                    UtcNow:     () => Now),
            };
            Pump = new DecodePump(d);
        }

        public Task PartialAsync(DateTime? cycle = null, double? dial = Dial)
            => Pump.HandlePartialAsync(new PartialWindow(new float[180_000], 156_000, cycle ?? Cycle1, dial));

        public Task FullAsync(params DateTime[] cycles) => Pump.RunAsync(Windows(cycles), CancellationToken.None);

        private static async IAsyncEnumerable<(float[], DateTime, double?)> Windows(DateTime[] cycles)
        {
            foreach (var c in cycles) yield return (new float[180_000], c, Dial);
            await Task.CompletedTask;
        }

        public static string[] Messages(IEnumerable<(DecodeResult[] Rows, bool GateHeld)> calls)
            => calls.SelectMany(c => c.Rows).Select(r => r.Message).ToArray();
    }

    [Fact(DisplayName = "FR-131: a partial row appears once on the panel, ALL.TXT, UDP and PSK Reporter, with the partial values; the QSO channels get the full batch 1")]
    public async Task PartialRow_AppearsOnce()
    {
        var rig = new Rig();

        await rig.PartialAsync();
        await rig.FullAsync(Cycle1);

        Rig.Messages(rig.AllTxt).Should().Equal(A, Hidden, B, C);          // ALL.TXT is not noise-suppressed
        Rig.Messages(rig.Panel).Should().Equal(A, B, C);                    // the panel is
        rig.Panel[0].Rows.Single().Snr.Should().Be(-20, "the row keeps the values it was published with");
        rig.Admitted.Select(a => a.Message).Should().Equal(A, B, C);

        foreach (var sink in new[] { rig.External, rig.Psk })
            sink.Batches.Should().BeEquivalentTo(new[] { (0, new[] { A }), (1, new[] { B }), (2, new[] { C }) }, o => o.WithStrictOrdering());
        foreach (var sink in new[] { rig.Answerer, rig.Caller })
            sink.Batches.Should().BeEquivalentTo(new[] { (0, new[] { A }), (1, new[] { A, B }), (2, new[] { C }) }, o => o.WithStrictOrdering());

        rig.Archive.Should().Equal(new[] { 3 }, "the archive is written once, with the full-window count");
        rig.Log.Partial.Should().ContainSingle().Which.Should().MatchRegex(
            @"^partial: cut_s=13\.0 outcome=ran rows=2 wall_ms=\d+\.\d cpu_ms=12\.5 fullRows=4 alreadyShown=2 partialOnly=0 gateWait_ms=\d+\.\d$");
    }

    [Fact(DisplayName = "FR-131: a partial row the full window does not find stands, and is counted as partialOnly")]
    public async Task PartialOnlyRow_Stands()
    {
        var rig = new Rig { Batch1 = [R(B)], Batch2 = [] };

        await rig.PartialAsync();
        await rig.FullAsync(Cycle1);

        Rig.Messages(rig.AllTxt).Should().Equal(A, Hidden, B);
        rig.Log.Partial.Should().ContainSingle().Which.Should().Contain("fullRows=1 alreadyShown=0 partialOnly=2");
    }

    [Fact(DisplayName = "FR-131: a text published for one cycle is not filtered from the next")]
    public async Task Record_IsPerCycle()
    {
        var rig = new Rig();

        await rig.PartialAsync();
        await rig.FullAsync(Cycle1, Cycle2);

        Rig.Messages(rig.Panel).Should().Equal(A, B, C, A, B, C);
        rig.Log.Partial.Should().HaveCount(2);
        rig.Log.Partial[1].Should().Contain("outcome=skipped-off rows=0").And.Contain("cut_s=13.0");
    }

    [Fact(DisplayName = "FR-131: the native budget is the time to the window's close less 200 ms; under 100 ms the pass is skipped")]
    public async Task Budget()
    {
        var rig = new Rig();
        await rig.PartialAsync();
        rig.Budgets.Should().Equal(1700);   // 15 000 - 13 100 - 200

        rig.Now = Cycle2.AddSeconds(15 - 0.299);
        await rig.PartialAsync(Cycle2);

        rig.Budgets.Should().HaveCount(1, "99 ms is under the minimum");
        await rig.FullAsync(Cycle2);
        rig.Log.Partial.Should().ContainSingle().Which.Should().Contain("outcome=skipped-budget");
    }

    [Fact(DisplayName = "FR-131: busy at the cut skips the pass without waiting and publishes nothing")]
    public async Task BusyAtTheCut_Skips()
    {
        var rig = new Rig();
        await rig.Pump.DecodeGate.WaitAsync();   // the previous cycle is still decoding

        var pass = rig.PartialAsync();

        pass.IsCompletedSuccessfully.Should().BeTrue("nothing waits for the gate");
        rig.Budgets.Should().BeEmpty();
        rig.Panel.Should().BeEmpty();
        rig.External.Written.Should().BeEmpty();
        rig.Pump.DecodeGate.Release();
        await rig.FullAsync(Cycle1);
        rig.Log.Partial.Should().ContainSingle().Which.Should().Contain("outcome=skipped-busy rows=0").And.Contain("fullRows=4 alreadyShown=0 partialOnly=0");
    }

    [Fact(DisplayName = "FR-131: a dial change after the window opened skips the pass")]
    public async Task DialChange_Skips()
    {
        var rig = new Rig();

        await rig.PartialAsync(dial: 7.074);

        rig.Budgets.Should().BeEmpty();
        await rig.FullAsync(Cycle1);
        rig.Log.Partial.Should().ContainSingle().Which.Should().Contain("outcome=skipped-dial");
    }

    [Fact(DisplayName = "FR-131: a pass that throws is logged and releases the gate; the same and the next cycle decode as ever")]
    public async Task ThrowingPass_DoesNotStopTheNextCycle()
    {
        var rig = new Rig { Early = () => throw new InvalidOperationException("boom") };

        await rig.PartialAsync();

        rig.Pump.DecodeGate.CurrentCount.Should().Be(1);
        rig.Panel.Should().BeEmpty();
        await rig.FullAsync(Cycle1);
        rig.StagedCalls.Should().Be(1);
        Rig.Messages(rig.Panel).Should().Equal(A, B, C);
        rig.Log.Partial.Should().ContainSingle().Which.Should().Contain("outcome=error");
    }

    [Fact(DisplayName = "FR-131: everything the pass publishes is published while it holds the decode gate (one writer)")]
    public async Task Publishing_HappensInsideTheGate()
    {
        var rig = new Rig();

        await rig.PartialAsync();

        rig.Panel.Should().NotBeEmpty().And.OnlyContain(x => x.GateHeld);
        rig.AllTxt.Should().NotBeEmpty().And.OnlyContain(x => x.GateHeld);
        rig.Admitted.Should().NotBeEmpty().And.OnlyContain(x => x.GateHeld);
        foreach (var sink in new[] { rig.Answerer, rig.Caller, rig.External, rig.Psk })
            sink.Written.Should().ContainSingle().Which.GateHeld.Should().BeTrue();
        rig.Pump.DecodeGate.CurrentCount.Should().Be(1, "and then released");
    }

    [Fact(DisplayName = "FR-131: the full-window decode waits for a running pass, and the line carries the wait")]
    public async Task FullDecode_WaitsForTheGate()
    {
        var release = new TaskCompletionSource<PartialDecodeResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var rig = new Rig { Early = () => release.Task };
        var pass = rig.PartialAsync();

        var full = rig.FullAsync(Cycle1);   // runs synchronously up to the gate

        rig.StagedCalls.Should().Be(0);
        release.SetResult(new PartialDecodeResult([R(B)], 1, Failed: false));
        await pass;
        await full;
        rig.StagedCalls.Should().Be(1);
        Rig.Messages(rig.Panel).Should().Equal(B, A, C);
    }

    [Fact(DisplayName = "FR-131: with no pass wired the pump publishes the batches as before and logs no partial line")]
    public async Task NotWired_IsThePreChangePump()
    {
        var rig = new Rig(partialWired: false);

        await rig.FullAsync(Cycle1);

        Rig.Messages(rig.Panel).Should().Equal(A, B, C);
        rig.External.Written[0].Batch.Should().BeSameAs(rig.Answerer.Written[0].Batch);
        rig.Log.Partial.Should().BeEmpty();
    }
}
