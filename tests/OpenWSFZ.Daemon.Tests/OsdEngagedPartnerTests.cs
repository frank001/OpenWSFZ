using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// OSD-ACT (FR-182): an ordered-statistics row from the partner of a QSO in progress reaches that QSO's service, which acts on it only as on any decode; none starts a
/// QSO. The services' own guard is exercised here (the decoder marks the row and the pump delivers only marked rows: <c>DecodePumpOsdTests</c>,
/// <c>OsdActDecoderTests</c>). Synthetic Q-prefix calls only (NFR-021); every wait is on the batch being processed.
/// </summary>
[Trait("Category", "Unit")]
public sealed class OsdEngagedPartnerTests
{
    private const string Ours = QsoRigBase.Ours, Partner = QsoRigBase.Partner, PartnerGrid = QsoRigBase.PartnerGrid;
    private static readonly string Report = $"{Ours} {Partner} +05";

    /// <summary>A row as the decoder marks one from the engaged partner.</summary>
    private static DecodeResult Osd(string message, bool inQso = true)
        => QsoRigBase.Make(message) with { OsdRescued = true, OsdActionable = true, OsdInQso = inQso };

    private static Task Late(QsoRigBase rig, int cycle, DecodeResult row)
        => rig.FeedAsync(Cy.At(cycle + 1).AddSeconds(1), new DecodeBatch(Cy.At(cycle), [row], BatchNumber: 5));

    [Fact(DisplayName = "FR-182: engaged, the expected report arriving only as an ordered-statistics row advances the QSO")]
    public async Task Answerer_ExpectedReport_Advances()
    {
        await using var rig = await AnswererRig.CreateAsync();
        await rig.ReachWaitReportAsync();
        int sent = rig.Tx.Count;

        await Late(rig, 2, Osd(Report));

        rig.Sut.State.Should().Be(QsoState.WaitRr73);
        rig.Tx.Should().HaveCount(sent + 1);
        rig.TxMessages[^1].Should().StartWith($"{Partner} {Ours} R");
    }

    [Fact(DisplayName = "FR-182: engaged, a row not marked, from another station, not to us, or not what is expected next changes nothing")]
    public async Task Answerer_OtherRows_ChangeNothing()
    {
        await using var rig = await AnswererRig.CreateAsync();
        await rig.ReachWaitReportAsync();
        int sent = rig.Tx.Count;
        DecodeResult[] rows =
        [
            Osd(Report, inQso: false),                       // the decoder did not mark it
            Osd($"{Ours} Q9ZZZ +05"),                        // another station
            Osd($"Q1ZZZ {Partner} +05"),                     // not to us: must not abort the QSO either
            Osd($"{Ours} {Partner} {PartnerGrid}"),          // not the message expected next
        ];

        for (int i = 0; i < rows.Length; i++) await Late(rig, 2 + i, rows[i]);

        rig.Sut.State.Should().Be(QsoState.WaitReport);
        rig.Tx.Should().HaveCount(sent);
    }

    [Fact(DisplayName = "FR-182: idle, no ordered-statistics row starts anything, a CQ included, in a batch 1 or a late batch")]
    public async Task Answerer_Idle_StartsNothing()
    {
        await using var rig = await AnswererRig.CreateAsync();

        await rig.Batch1Async(0, Osd($"CQ {Partner} {PartnerGrid}"));
        await Late(rig, 1, Osd($"CQ {Partner} {PartnerGrid}"));
        await Late(rig, 2, Osd(Report));

        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-182: calling CQ with no partner, a reply that arrives as an ordered-statistics row is not taken")]
    public async Task Caller_CallingCq_TakesNoReply()
    {
        await using var rig = await CallerRig.CreateAsync();
        await rig.ReachWaitAnswerAsync();
        int sent = rig.Tx.Count;

        await Late(rig, 2, Osd($"{Ours} {Partner} {PartnerGrid}"));

        rig.Tx.Should().HaveCount(sent);
        rig.Sut.State.Should().Be(QsoState.WaitReport /* the caller's WaitAnswer */);
        Peek.Field<string?>(rig.Sut, "_partner").Should().BeNull();
    }

    [Fact(DisplayName = "FR-182: the caller engaged with a responder takes its expected RR73 from an ordered-statistics row")]
    public async Task Caller_Engaged_TakesTheClosing()
    {
        await using var rig = await CallerRig.CreateAsync();
        await rig.ReachWaitAnswerAsync();
        await rig.Batch1Async(2, QsoRigBase.Make($"{Ours} {Partner} {PartnerGrid}"));
        Peek.Field<string?>(rig.Sut, "_partner").Should().Be(Partner);
        int sent = rig.Tx.Count;

        await Late(rig, 3, Osd($"{Ours} {Partner} R-07"));

        rig.Tx.Should().HaveCount(sent + 1);
        rig.TxMessages[^1].Should().Be($"{Partner} {Ours} RR73");
    }
}
