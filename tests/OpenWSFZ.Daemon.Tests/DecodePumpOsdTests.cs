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

    private static readonly DecodeResult Actionable = Rescued with { Message = "CQ Q3GHI JO44", OsdActionable = true };
    private static readonly DecodeResult Unconfirmed = Rescued with { Message = "Q1ABC Q2DEF -05", OsdUnconfirmed = true };

    private sealed class Rig
    {
        public readonly List<DecodeResult> Panel = [];
        public readonly List<DecodeResult> AllTxt = [];
        public readonly Dictionary<string, Channel<DecodeBatch>> Feeds =
            new[] { "answerer", "caller", "hound", "external", "psk" }.ToDictionary(n => n, _ => Channel.CreateUnbounded<DecodeBatch>());

        public Func<IReadOnlyList<DecodeResult>, IReadOnlyList<DecodeResult>> Suppress = r => r;

        public DecodePump Build(IReadOnlyList<DecodeResult> batch1, IReadOnlyList<DecodeResult> batch2) => new(new DecodePumpDependencies(
            CurrentDialFrequency:     () => Dial,
            FallbackDialFrequency:    () => 0.0,
            DeriveBand:               _ => "20m",
            DecodeStaged:             async (_, _, _, publish, _) => { await publish(1, batch1); if (batch2.Count > 0) await publish(2, batch2); },
            ApplyNoiseSuppression:    r => Suppress(r),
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

    [Fact(DisplayName = "FR-175: the trailing batch of only OSD rows reaches the panel and ALL.TXT, and no QSO service or feed gets any batch for it")]
    public async Task OsdOnlyBatch_ReachesNoFeed()
    {
        var rig = new Rig();
        var pump = rig.Build([], []);
        await pump.PublishFirstAsync([Plain], new float[180_000], Cycle, Cycle, Dial);
        foreach (var name in rig.Feeds.Keys) rig.Drain(name).Should().HaveCount(1);

        await pump.PublishSecondAsync([Rescued], Cycle, Dial, batchNumber: 5);

        rig.Panel.Should().Equal(Plain, Rescued);
        rig.AllTxt.Should().Equal(Plain, Rescued);
        foreach (var name in rig.Feeds.Keys) rig.Drain(name).Should().BeEmpty("{0} must receive exactly what it receives with the setting off", name);
    }

    [Fact(DisplayName = "FR-180: a batch of OSD rows with an actionable one reaches the spot uploader and the external feed, without the unconfirmed row, and no QSO service at all")]
    public async Task ActionableBatch_ReachesReportingOnly()
    {
        var rig = new Rig();

        await rig.Build([], []).PublishSecondAsync([Actionable, Unconfirmed], Cycle, Dial, batchNumber: 5);

        rig.Panel.Should().Equal(Actionable, Unconfirmed);
        rig.AllTxt.Should().Equal(Actionable, Unconfirmed);
        foreach (var name in new[] { "answerer", "caller", "hound" }) rig.Drain(name).Should().BeEmpty("{0} gets no OSD row and no OSD-only batch", name);
        foreach (var name in new[] { "external", "psk" }) rig.Drain(name).Should().ContainSingle().Which.Results.Should().Equal(Actionable);
    }

    [Fact(DisplayName = "FR-180: a batch of only unconfirmed rows reaches the panel and ALL.TXT and no channel")]
    public async Task UnconfirmedBatch_ReachesNoChannel()
    {
        var rig = new Rig();

        await rig.Build([], []).PublishSecondAsync([Unconfirmed], Cycle, Dial, batchNumber: 5);

        rig.Panel.Should().Equal(Unconfirmed);
        rig.AllTxt.Should().Equal(Unconfirmed);
        foreach (var name in rig.Feeds.Keys) rig.Drain(name).Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-180: in a mixed batch, on either publish path, the services get the ordinary rows and reporting also the actionable one")]
    public async Task MixedBatch_ByKind()
    {
        var rig = new Rig();
        await rig.Build([Plain, Actionable, Unconfirmed], [Plain, Actionable, Unconfirmed]).RunAsync(OneWindow(), CancellationToken.None);

        foreach (var name in new[] { "answerer", "caller", "hound" })
            rig.Drain(name).SelectMany(b => b.Results).Should().Equal([Plain, Plain], "{0} must never get an OSD row", name);
        foreach (var name in new[] { "external", "psk" })
            rig.Drain(name).SelectMany(b => b.Results).Should().Equal(Plain, Actionable, Plain, Actionable);
    }

    [Fact(DisplayName = "FR-182: only a row marked as the QSO partner's reaches the answerer and caller, alone or in a mixed batch; Hound gets none")]
    public async Task PartnerRow_ReachesTheEngagedServicesOnly()
    {
        var partner = Actionable with { Message = "Q9ME Q9PARTNER -05", OsdInQso = true };
        var rig = new Rig();
        var pump = rig.Build([], []);

        await pump.PublishSecondAsync([partner, Actionable, Unconfirmed], Cycle, Dial, batchNumber: 5);

        foreach (var name in new[] { "answerer", "caller" }) rig.Drain(name).Should().ContainSingle().Which.Results.Should().Equal(partner);
        rig.Drain("hound").Should().BeEmpty();
        foreach (var name in new[] { "external", "psk" }) rig.Drain(name).Should().ContainSingle().Which.Results.Should().Equal(partner, Actionable);

        await pump.PublishFirstAsync([Plain, partner, Actionable], new float[180_000], Cycle, Cycle, Dial);
        foreach (var name in new[] { "answerer", "caller" }) rig.Drain(name).Should().ContainSingle().Which.Results.Should().Equal(Plain, partner);
        rig.Drain("hound").Should().ContainSingle().Which.Results.Should().Equal(Plain);
    }

    [Fact(DisplayName = "FR-175: an ordinary batch that noise suppression empties is still written, as with the setting off")]
    public async Task SuppressedOrdinaryBatch_IsStillWritten()
    {
        var rig = new Rig { Suppress = _ => [] };
        await rig.Build([], []).PublishSecondAsync([Plain], Cycle, Dial);

        foreach (var name in rig.Feeds.Keys) rig.Drain(name).Should().ContainSingle();
    }

    [Fact(DisplayName = "FR-173: a mixed batch keeps its OSD rows from every service and feed; the panel and ALL.TXT get them")]
    public async Task MixedBatch_IsFiltered()
    {
        var rig = new Rig();
        await rig.Build([Plain, Rescued], [Plain, Rescued]).RunAsync(OneWindow(), CancellationToken.None);

        rig.Panel.Should().Equal(Plain, Rescued, Plain, Rescued);
        rig.AllTxt.Should().Equal(Plain, Rescued, Plain, Rescued);
        foreach (var name in rig.Feeds.Keys)
        {
            var got = rig.Drain(name);
            got.Should().HaveCount(2);
            got.SelectMany(b => b.Results).Should().Equal([Plain, Plain], "{0} must never get a rescue row", name);
        }
    }
}
