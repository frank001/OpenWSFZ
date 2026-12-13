using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// decodes-before-slot-end (FR-132): a clicked row's reply is queued for the next transmit window, the latest click wins, and a batch from before our
/// transmission is never a cycle (design C1, C2, C6). The queued reply's timer is a manual one (<see cref="QsoRigClock"/>): nothing here waits for a
/// slot or sleeps. NFR-021: Q-prefix callsigns only.
/// </summary>
public sealed class QueuedReplyTests
{
    private const string Other = "Q9OTH";
    private const int WholeClipSamples = 606_720;   // 12.64 s at 48 kHz

    /// <summary>13.5 s into the partner's slot (cycle <paramref name="n"/>): a row of the partial pass has just appeared.</summary>
    private static DateTimeOffset ClickTime(int n) => Cy.At(n).AddSeconds(13.5);

    private static async Task SendsAsync(QsoRigBase rig, int count)
        => await Poll.UntilAsync(() => rig.Tx.Count >= count,
            timeout: TimeSpan.FromSeconds(5),
            timeoutMessage: () => $"expected {count} transmission(s), saw {rig.Tx.Count}");

    private static async Task<AnswererRig> ClickCqAsync(string partner = QsoRigBase.Partner, int retryCount = 3)
    {
        var rig = await AnswererRig.CreateAsync(autoAnswer: false, retryCount: retryCount);
        rig.Clock.Now = ClickTime(0);
        await rig.Sut.AnswerCqAsync(partner, 897, Cy.At(0), CancellationToken.None);
        return rig;
    }

    // ── 3.1: one whole clip at the next slot start, with no decode batch ────────

    [Fact(DisplayName = "FR-132: a click 13.5 s into the partner's slot sends exactly one whole clip at the next slot start with no decode batch arriving")]
    public async Task Click_InPartnersSlot_SendsAtNextSlotStart()
    {
        await using var rig = await ClickCqAsync();
        rig.Clock.ArmedTimers.Should().Equal(Cy.At(1));
        rig.Tx.Should().BeEmpty("the click is 13.5 s into the wrong phase");

        rig.Clock.FireDueTimers(Cy.At(1));
        await SendsAsync(rig, 1);

        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));
        rig.Tx.Should().ContainSingle().Which.At.Should().Be(Cy.At(1));
        rig.TxMessages.Should().Equal($"{QsoRigBase.Partner} {QsoRigBase.Ours} {QsoRigBase.Grid}");
        rig.AudioLengths.Should().Equal(WholeClipSamples);
    }

    // ── 3.2: latest click wins, across kinds ────────────────────────────────────

    [Fact(DisplayName = "FR-132: a second click (a non-CQ row) before the queued CQ reply replaces it: one transmission, the second row")]
    public async Task SecondClick_AcrossKinds_ReplacesTheFirst()
    {
        await using var rig = await ClickCqAsync();

        rig.Clock.Now = ClickTime(0).AddSeconds(0.5);
        await rig.Sut.EngageAtAsync(Other, 1200, Cy.At(0), EngagePoint.SendReport, "-05", -7, CancellationToken.None);
        rig.Clock.ArmedTimers.Should().Equal(new[] { Cy.At(1) }, "the second click replaces the first timer");

        rig.Clock.FireDueTimers(Cy.At(1));
        await SendsAsync(rig, 1);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));
        await rig.Batch1Async(0);

        rig.TxMessages.Should().Equal($"{Other} {QsoRigBase.Ours} R-07");
    }

    [Fact(DisplayName = "FR-132: a second CQ click before the queued reply replaces the first")]
    public async Task SecondCqClick_ReplacesTheFirst()
    {
        await using var rig = await ClickCqAsync();

        rig.Clock.Now = ClickTime(0).AddSeconds(1);
        await rig.Sut.AnswerCqAsync(Other, 1200, Cy.At(0), CancellationToken.None);

        rig.Clock.FireDueTimers(Cy.At(1));
        await SendsAsync(rig, 1);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));

        rig.TxMessages.Should().Equal($"{Other} {QsoRigBase.Ours} {QsoRigBase.Grid}");
    }

    // ── 3.4: abort ──────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-132: Abort before the window sends nothing and cancels the timer")]
    public async Task Abort_BeforeTheWindow_SendsNothing()
    {
        await using var rig = await ClickCqAsync();

        await rig.Sut.AbortAsync(CancellationToken.None);

        rig.Clock.ArmedTimers.Should().BeEmpty();
        rig.Clock.FireDueTimers(Cy.At(1));
        await rig.Batch1Async(0);
        await rig.Batch1Async(1);
        rig.Tx.Should().BeEmpty();
    }

    // ── 3.5: a timer that fires early ───────────────────────────────────────────

    [Fact(DisplayName = "FR-132: a timer that fires 20 ms early re-arms and still sends once, at the target slot")]
    public async Task EarlyTimer_ReArms_AndSendsAtTheTargetSlot()
    {
        await using var rig = await ClickCqAsync();

        rig.Clock.Now = Cy.At(1).AddMilliseconds(-20);
        rig.Clock.FireAllTimers();

        rig.Clock.ArmedTimers.Should().Equal(new[] { Cy.At(1) }, "it re-arms for the rest of the wait");
        rig.Tx.Should().BeEmpty();

        rig.Clock.FireDueTimers(Cy.At(1));
        await SendsAsync(rig, 1);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));
        await rig.Batch1Async(0);
        rig.Tx.Should().ContainSingle().Which.At.Should().Be(Cy.At(1));
    }

    // ── No timer left behind ────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-132: a decode batch that sends the queued reply first cancels the timer, and nothing is sent twice")]
    public async Task ReplyFromABatch_CancelsTheTimer()
    {
        await using var rig = await ClickCqAsync();

        await rig.Batch1Async(0);   // processed before the timer fired (a late timer): today's path sends the reply
        await SendsAsync(rig, 1);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));

        rig.Clock.ArmedTimers.Should().BeEmpty();
        rig.Clock.FireDueTimers(Cy.At(2));
        await rig.Batch1Async(1);
        rig.Tx.Should().HaveCount(1);
    }

    [Fact(DisplayName = "FR-132: stopping a service cancels its queued reply's timer")]
    public async Task Stop_CancelsTheTimer()
    {
        var rig = await ClickCqAsync();
        rig.Clock.ArmedTimers.Should().NotBeEmpty();

        await rig.DisposeAsync();

        rig.Clock.ArmedTimers.Should().BeEmpty();
    }

    // #338: since .NET 10 a service stopped at once may never run ExecuteAsync, where the timer used to
    // be cancelled. Never starting it reaches the same state every time.
    [Fact(DisplayName = "FR-132: a service whose loop never ran leaves no timer behind when stopped, and a later click arms none")]
    public async Task StopBeforeTheLoopRan_LeavesNoTimer_AndNoneAfterwards()
    {
        await using var rig = AnswererRig.CreateUnstarted();
        rig.Clock.Now = ClickTime(0);
        await rig.Sut.AnswerCqAsync(QsoRigBase.Partner, 897, Cy.At(0), CancellationToken.None);
        rig.Clock.ArmedTimers.Should().Equal(Cy.At(1));

        await rig.Sut.StopAsync(CancellationToken.None);
        rig.Clock.ArmedTimers.Should().BeEmpty();

        await rig.Sut.AnswerCqAsync(QsoRigBase.Partner, 897, Cy.At(0), CancellationToken.None);
        rig.Clock.ArmedTimers.Should().BeEmpty("nothing is armed after the service has stopped");
    }

    // ── 3.7 / 3.8: C1 ───────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-132: answerer: batch 1 of the slot before the queued reply, then our own slot, cause no retransmission and count no retry")]
    public async Task Answerer_BatchesAfterTheQueuedReply_CountNothing()
    {
        await using var rig = await ClickCqAsync();
        rig.Clock.FireDueTimers(Cy.At(1));
        await SendsAsync(rig, 1);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));

        await rig.Batch1Async(0);   // the partner's slot N, read after our transmission
        rig.Tx.Should().HaveCount(1);
        await rig.Batch1Async(1);   // N+1: our own slot

        rig.Tx.Should().HaveCount(1, "neither batch is a missed reply");
        rig.RetryCount.Should().Be(0);
        rig.Sut.State.Should().Be(QsoState.WaitReport);

        await rig.Batch1Async(2);   // the next partner slot, silent: counts as today
        rig.Tx.Should().HaveCount(2);
        rig.RetryCount.Should().Be(1);
    }

    private static async Task<CallerRig> CallerQueuedReportAsync(int snr = -12)
    {
        var rig = await CallerRig.CreateAsync(retryCount: 3, mode: CallerPartnerSelectMode.None);
        await rig.ReachWaitAnswerAsync();   // our CQ went out in cycle 1 (B phase); batch 1 of cycle 1 consumed the skip guard

        await rig.FeedAsync(ClickTime(2).AddSeconds(-0.2), new DecodeBatch(Cy.At(2),
            [QsoRigBase.Make($"{QsoRigBase.Ours} {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}", snr, 1100)], DecodeBatch.PartialBatch));
        rig.Clock.Now = ClickTime(2);
        await rig.Sut.SelectResponderAsync(QsoRigBase.Partner, 1100, Cy.At(2), CancellationToken.None);
        return rig;
    }

    [Fact(DisplayName = "FR-132: caller: a responder known only from a partial batch gets the report with that row's SNR, at the next slot start")]
    public async Task Caller_PartialOnlyResponder_GetsTheRowsSnr()
    {
        await using var rig = await CallerQueuedReportAsync(snr: -12);
        rig.Tx.Should().HaveCount(1, "only the CQ: the click is in the wrong phase");

        rig.Clock.FireDueTimers(Cy.At(3));
        await SendsAsync(rig, 2);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));

        rig.TxMessages[1].Should().Be($"{QsoRigBase.Partner} {QsoRigBase.Ours} -12");
        rig.Tx[1].At.Should().Be(Cy.At(3));
    }

    [Fact(DisplayName = "FR-132: caller: batch 1 of the slot before the queued report, then our own slot, cause no retransmission, CQ repeat or retry")]
    public async Task Caller_BatchesAfterTheQueuedReply_CountNothing()
    {
        await using var rig = await CallerQueuedReportAsync();
        rig.Clock.FireDueTimers(Cy.At(3));
        await SendsAsync(rig, 2);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));

        await rig.Batch1Async(2);
        rig.Tx.Should().HaveCount(2);
        await rig.Batch1Async(3);

        rig.Tx.Should().HaveCount(2, "no retransmission and no CQ repeat");
        rig.RetryCount.Should().Be(0);
        rig.Sut.State.Should().Be(QsoState.WaitRr73);

        await rig.Batch1Async(4);   // the next partner slot, silent
        rig.Tx.Should().HaveCount(3);
        rig.RetryCount.Should().Be(1);
    }

    // ── External reply on a row of the slot still running (QA review RC1) ─────────

    /// <summary>The caller awaiting answers, with a responder known only from the partial batch of cycle 2 (the partner's slot).</summary>
    private static async Task<CallerRig> CallerWithPartialResponderAsync()
    {
        var rig = await CallerRig.CreateAsync(retryCount: 3, mode: CallerPartnerSelectMode.None);
        await rig.ReachWaitAnswerAsync();
        await rig.FeedAsync(Cy.At(2).AddSeconds(13.3), new DecodeBatch(Cy.At(2),
            [QsoRigBase.Make($"{QsoRigBase.Ours} {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}", -12, 1100) with { Time = "00:00:30" }],
            DecodeBatch.PartialBatch));
        return rig;
    }

    [Fact(DisplayName = "FR-132: an external reply 13.5 s into the slot of a partial-only responder sends exactly once, at the start of our next slot")]
    public async Task ExternalReply_InsideThePartnersSlot_SendsInOurNextSlot()
    {
        await using var rig = await CallerWithPartialResponderAsync();
        rig.Clock.Now = ClickTime(2);

        (await rig.Sut.TryEngageExternalResponder(QsoRigBase.Partner)).Should().BeTrue();

        rig.Clock.ArmedTimers.Should().Equal(new[] { Cy.At(3) }, "the reply's slot is the one after the row's, not the row's own phase");
        rig.Clock.FireDueTimers(Cy.At(3));
        await SendsAsync(rig, 2);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));
        await rig.Batch1Async(2);
        await rig.Batch1Async(3);

        rig.Tx.Should().HaveCount(2, "the CQ and one report");
        rig.Tx[1].At.Should().Be(Cy.At(3));
    }

    [Fact(DisplayName = "FR-132: the same external reply 2 s into our own slot sends at once, in that slot")]
    public async Task ExternalReply_InOurSlot_SendsAtOnce()
    {
        await using var rig = await CallerWithPartialResponderAsync();
        rig.Clock.Now = Cy.At(3).AddSeconds(2);

        (await rig.Sut.TryEngageExternalResponder(QsoRigBase.Partner)).Should().BeTrue();

        await SendsAsync(rig, 2);
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitRr73, timeout: TimeSpan.FromSeconds(3));
        rig.Tx[1].At.Should().Be(Cy.At(3).AddSeconds(2));
        rig.TxMessages[1].Should().Be($"{QsoRigBase.Partner} {QsoRigBase.Ours} -12");
        rig.Clock.ArmedTimers.Should().BeEmpty();
    }

    // ── 3.3: C6, one queued transmission ────────────────────────────────────────

    [Fact(DisplayName = "FR-132: a row click cancels an armed Resend last")]
    public async Task RowClick_CancelsAnArmedResend()
    {
        await using var rig = await CallerRig.CreateAsync(retryCount: 3, mode: CallerPartnerSelectMode.None);
        rig.Sut.ResendDelay = (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);   // parked until cancelled
        await rig.ReachWaitAnswerAsync();
        await rig.Batch1Async(2, QsoRigBase.Make($"{QsoRigBase.Ours} {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}", -9, 1100));

        rig.Clock.Now = ClickTime(4);
        var resend = await rig.Sut.ResendLastAsync();
        resend.Accepted.Should().BeTrue();
        rig.Sut.ResendArmedUtc.Should().NotBeNull();

        await rig.Sut.SelectResponderAsync(QsoRigBase.Partner, 1100, Cy.At(2), CancellationToken.None);

        rig.Sut.ResendArmedUtc.Should().BeNull();
    }

    [Fact(DisplayName = "FR-132: Resend last clears a queued row reply")]
    public async Task ResendLast_ClearsTheQueuedReply()
    {
        await using var rig = await CallerQueuedReportAsync();
        rig.Sut.ResendDelay = (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);

        var resend = await rig.Sut.ResendLastAsync();
        resend.Accepted.Should().BeTrue();

        rig.Clock.ArmedTimers.Should().BeEmpty();
        Peek.Field<string?>(rig.Sut, "_pendingResponderCallsign").Should().BeNull();
    }
}
