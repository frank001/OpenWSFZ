using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// decodes-before-slot-end (FR-127): the QSO services hear the partial pass's batch and never act on it. NFR-021: Q-prefix callsigns only.
/// </summary>
public sealed class PartialBatchServiceTests
{
    /// <summary>The partial batch of cycle <paramref name="n"/>, processed 13.3 s into it.</summary>
    private static Task PartialAsync(QsoRigBase rig, int n, params DecodeResult[] results)
        => rig.FeedAsync(Cy.At(n).AddSeconds(13.3), new DecodeBatch(Cy.At(n), results, DecodeBatch.PartialBatch));

    private static DecodeResult Cq() => QsoRigBase.Make($"CQ {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}");
    private static DecodeResult ToUs(string payload) => QsoRigBase.Make($"{QsoRigBase.Ours} {QsoRigBase.Partner} {payload}", -9, 1100);

    [Fact(DisplayName = "FR-127: answerer Idle: a partial batch with a CQ answers nothing, even with auto-answer on, and an external reply on its row is accepted")]
    public async Task Answerer_Idle_PartialFeedsOnlyTheSnapshot()
    {
        await using var rig = await AnswererRig.CreateAsync();

        await PartialAsync(rig, 0, Cq());

        rig.Tx.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.RetryCount.Should().Be(0);
        rig.LateLines.Should().BeEmpty("a partial batch is not a late batch");
        (await rig.Sut.TryEngageExternal(QsoRigBase.Partner)).Should().BeTrue("the row is in the snapshot");
    }

    [Fact(DisplayName = "FR-127: answerer waiting for a report: the report in a partial batch changes nothing; batch 1 then acts as today")]
    public async Task Answerer_WaitReport_PartialCausesNothing()
    {
        await using var rig = await AnswererRig.CreateAsync();
        await rig.ReachWaitReportAsync();

        await PartialAsync(rig, 2, ToUs("-12"));

        rig.Sut.State.Should().Be(QsoState.WaitReport);
        rig.Tx.Should().HaveCount(1);
        rig.RetryCount.Should().Be(0);
        rig.SkipNextRetry.Should().BeFalse();
        rig.LateLines.Should().BeEmpty();

        await rig.Batch1Async(2, ToUs("-12"));
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));
        rig.TxMessages.Should().HaveCount(2);
        rig.TxMessages[1].Should().Be($"{QsoRigBase.Partner} {QsoRigBase.Ours} R-09");
    }

    [Fact(DisplayName = "FR-127: caller awaiting answers (First mode): a responder in a partial batch is not engaged, counted or retried")]
    public async Task Caller_WaitAnswer_PartialCausesNothing()
    {
        await using var rig = await CallerRig.CreateAsync();
        await rig.ReachWaitAnswerAsync();

        await PartialAsync(rig, 2, ToUs(QsoRigBase.PartnerGrid));
        await PartialAsync(rig, 3);

        rig.Sut.State.Should().Be(QsoState.WaitReport);   // the caller's WaitAnswer
        rig.Tx.Should().HaveCount(1);
        rig.RetryCount.Should().Be(0);
        rig.LateLines.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-127: caller waiting for RR73: the roger report in a partial batch changes nothing")]
    public async Task Caller_WaitRr73_PartialCausesNothing()
    {
        await using var rig = await CallerRig.CreateAsync();
        await rig.ReachWaitAnswerAsync();
        await rig.Batch1Async(2, ToUs(QsoRigBase.PartnerGrid));
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));

        await PartialAsync(rig, 4, ToUs("R-07"));

        rig.Sut.State.Should().Be(QsoState.WaitRr73);
        rig.Tx.Should().HaveCount(2);
        rig.RetryCount.Should().Be(0);
    }
}
