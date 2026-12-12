using System.Threading.Channels;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// OSD-RESCUE (FR-173): the pump shows and logs an ordered-statistics row but hands it to no automatic QSO service, spot uploader or external reporting feed, on every
/// publish path. Q-prefix messages (NFR-021); no delay.
/// </summary>
[Trait("Category", "Unit")]
public sealed class DecodePumpOsdTests
{
    private static readonly DateTime Cycle = new(2026, 12, 12, 12, 0, 0, DateTimeKind.Utc);
    private const double Dial = 14.074;

    private static readonly DecodeResult Plain = new("12:00:00", -10, 0.2, 1500, "CQ Q1ABC JO22");
    private static readonly DecodeResult Rescued = new("12:00:00", -18, 0.2, 2100, "CQ Q2DEF JO33") { OsdRescued = true };

    private sealed class Rig
    {
        public readonly List<DecodeResult> Panel = [];
        public readonly List<DecodeResult> AllTxt = [];
        public readonly Dictionary<string, Channel<DecodeBatch>> Feeds =
            new[] { "answerer", "caller", "hound", "external", "psk" }.ToDictionary(n => n, _ => Channel.CreateUnbounded<DecodeBatch>());

        public DecodePump Build(IReadOnlyList<DecodeResult> batch1, IReadOnlyList<DecodeResult> batch2) => new(new DecodePumpDependencies(
            CurrentDialFrequency:     () => Dial,
            FallbackDialFrequency:    () => 0.0,
            DeriveBand:               _ => "20m",
            DecodeStaged:             async (_, _, _, publish, _) => { await publish(1, batch1); if (batch2.Count > 0) await publish(2, batch2); },
            ApplyNoiseSuppression:    r => r,
            PublishToPanel:           r => { Panel.AddRange(r); return Task.CompletedTask; },
            AppendAllTxt:             (_, _, r) => { AllTxt.AddRange(r); return Task.CompletedTask; },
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
        });

        public List<DecodeBatch> Drain(string name)
        {
            var list = new List<DecodeBatch>();
            while (Feeds[name].Reader.TryRead(out var b)) list.Add(b);
            return list;
        }
    }

    private static async IAsyncEnumerable<(float[] Pcm, DateTime CycleStart, double? DialFrequency)> OneWindow()
    {
        yield return (new float[180_000], Cycle, Dial);
        await Task.CompletedTask;
    }

    private static void AssertNoOsdRowReachedAFeed(Rig rig, int batches)
    {
        foreach (var name in rig.Feeds.Keys)
        {
            var got = rig.Drain(name);
            got.Should().HaveCount(batches, "an emptied batch is still written ({0}): batch 1 is a cycle to the QSO services", name);
            got.SelectMany(b => b.Results).Should().NotContain(r => r.OsdRescued, "{0} must never get a rescue row", name);
        }
    }

    [Fact(DisplayName = "FR-173: batches 1 and 2: the panel and ALL.TXT keep the OSD rows, no QSO service, spot uploader or external feed gets one")]
    public async Task StagedBatches_KeepOsdRowsAtHome()
    {
        var rig = new Rig();
        await rig.Build([Plain, Rescued], [Rescued]).RunAsync(OneWindow(), CancellationToken.None);

        rig.Panel.Should().Equal(Plain, Rescued, Rescued);
        rig.AllTxt.Should().Equal(Plain, Rescued, Rescued);
        AssertNoOsdRowReachedAFeed(rig, batches: 2);
    }

    [Fact(DisplayName = "FR-173: a batch with only OSD rows reaches the QSO services empty, on the first and on a later batch")]
    public async Task OnlyOsdRows()
    {
        var rig = new Rig();
        var pump = rig.Build([], []);

        await pump.PublishFirstAsync([Rescued], new float[180_000], Cycle, Cycle, Dial);
        AssertNoOsdRowReachedAFeed(rig, batches: 1);

        await pump.PublishSecondAsync([Rescued, Plain], Cycle, Dial);
        AssertNoOsdRowReachedAFeed(rig, batches: 1);
    }
}
