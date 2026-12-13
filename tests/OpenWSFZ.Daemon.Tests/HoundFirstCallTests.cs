using FluentAssertions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

// FR-166 (hound-mode-ui design D3b): the Hound's FIRST call is keyed only as a whole clip. Manual clock, so every boundary is exact;
// no bare delays. Cycle n starts at T0 + 15 s x n; the Fox sends in the even (A) cycles, so our own slots are the odd cycles.
// NFR-021: Q-prefix calls only.

[Trait("Category", "Unit")]
public sealed class HoundFirstCallTests
{
    private const string Ours = QsoRigBase.Ours, Fox = HoundRig.Fox;

    private static readonly int Whole = Ft8AudioSynthesiser.TotalSampleCount;

    /// <summary>15 s slot minus the 12.64 s clip, as exact ticks (no use of the code under test).</summary>
    private static readonly TimeSpan Threshold = TimeSpan.FromTicks(23_600_000);

    private static async Task<(HoundRig Rig, QsoHoundService.Engagement Engagement)> PreparedAsync(DateTimeOffset now)
    {
        var rig = await HoundRig.CreateAsync();
        rig.Clock.Now = now;
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement).Accepted.Should().BeTrue();
        return (rig, engagement!);
    }

    /// <summary>Waits until <paramref name="calls"/> clips have been loaded (the log line comes first), then checks that every one is whole.</summary>
    private static async Task AssertNothingSkippedAsync(HoundRig rig, int calls)
    {
        await Poll.UntilAsync(() => { lock (rig.AudioLengths) return rig.AudioLengths.Count == calls; },
            timeoutMessage: () => "the clip was never loaded");
        lock (rig.AudioLengths) rig.AudioLengths.Should().OnlyContain(n => n == Whole, "every Hound transmission is a whole clip");
    }

    [Theory(DisplayName = "FR-166: a pick up to the whole-clip threshold into our slot is keyed at once, whole (1.0 s, the exact 2.36 s, and the slot start)")]
    [InlineData(0L)]
    [InlineData(10_000_000L)]
    [InlineData(23_600_000L)]
    public async Task Pick_UpToTheThreshold_IsKeyedAtOnce(long offsetTicks)
    {
        var (rig, engagement) = await PreparedAsync(Cy.At(1) + TimeSpan.FromTicks(offsetTicks));
        await using var _ = rig;

        rig.Sut.Start(engagement).Should().BeTrue();

        await Poll.UntilAsync(() => rig.Tx.Count == 1, timeoutMessage: () => "the first call was not keyed at once");
        rig.Clock.ArmedTimers.Should().BeEmpty();
        await AssertNothingSkippedAsync(rig, 1);
    }

    [Theory(DisplayName = "FR-166: a pick one tick past the threshold, or 5.0 s into our slot, keys nothing now and sends the first call, whole, at the start of our next slot")]
    [InlineData(23_600_001L)]
    [InlineData(50_000_000L)]
    [InlineData(110_000_000L)]
    public async Task Pick_PastTheThreshold_WaitsForTheNextOwnSlot(long offsetTicks)
    {
        var (rig, engagement) = await PreparedAsync(Cy.At(1) + TimeSpan.FromTicks(offsetTicks));
        await using var _ = rig;

        rig.Sut.Start(engagement).Should().BeTrue();
        await rig.FeedAsync(Cy.At(1) + TimeSpan.FromTicks(offsetTicks), new DecodeBatch(Cy.At(0), []));   // the loop has seen it all

        rig.Tx.Should().BeEmpty("nothing is keyed in this slot");
        rig.Clock.ArmedTimers.Should().ContainSingle().Which.Should().Be(Cy.At(3), "the next slot of ours, 30 s after the start of this one");

        rig.Clock.FireDueTimers(Cy.At(3));

        await Poll.UntilAsync(() => rig.Tx.Count == 1);
        rig.Tx[0].At.Should().Be(Cy.At(3));
        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33");
        await AssertNothingSkippedAsync(rig, 1);
    }

    [Fact(DisplayName = "FR-166: a pick in the Fox's slot still waits for the start of our slot, as before")]
    public async Task Pick_InTheFoxsSlot_WaitsForOurSlot()
    {
        var (rig, engagement) = await PreparedAsync(Cy.At(2).AddSeconds(5));
        await using var _ = rig;

        rig.Sut.Start(engagement);

        rig.Clock.ArmedTimers.Should().ContainSingle().Which.Should().Be(Cy.At(3));
        rig.Clock.FireDueTimers(Cy.At(3));
        await Poll.UntilAsync(() => rig.Tx.Count == 1);
        await AssertNothingSkippedAsync(rig, 1);
    }

    [Fact(DisplayName = "FR-166: scenario Picked late in our slot - all four calls of the engagement are whole, and the count is four")]
    public async Task LatePick_FourWholeCalls()
    {
        var (rig, engagement) = await PreparedAsync(Cy.At(1).AddSeconds(5));
        await using var _ = rig;
        rig.Sut.Start(engagement);
        rig.Clock.FireDueTimers(Cy.At(3));
        await Poll.UntilAsync(() => rig.Tx.Count == 1);

        for (var n = 4; n <= 10; n++) await rig.Batch1Async(n);   // the Fox's periods after the first call (even cycles) and ours

        rig.Tx.Should().HaveCount(4);
        engagement.CallsSent.Should().Be(4);
        await AssertNothingSkippedAsync(rig, 4);
        rig.LogLines.Should().NotContain(l => l.Contains("late start", StringComparison.OrdinalIgnoreCase));
    }

    [Fact(DisplayName = "FR-166: an abort during the wait cancels it: nothing is keyed in the next slot")]
    public async Task Abort_DuringTheWait_CancelsIt()
    {
        var (rig, engagement) = await PreparedAsync(Cy.At(1).AddSeconds(5));
        await using var _ = rig;
        rig.Sut.Start(engagement);

        await rig.Sut.AbortAsync();
        await rig.WaitIdleAsync();
        rig.Clock.ArmedTimers.Should().BeEmpty("the wait was dropped");
        rig.Clock.FireDueTimers(Cy.At(3));
        await rig.FeedAsync(Cy.At(3).AddSeconds(1), new DecodeBatch(Cy.At(2), []));

        rig.Tx.Should().BeEmpty();
        rig.EndReasons.Should().Equal("Operator abort");
    }

    [Fact(DisplayName = "FR-166: the session watchdog still ends an engagement that is waiting for its first call")]
    public async Task Watchdog_CoversTheWait()
    {
        await using var rig = await HoundRig.CreateAsync(watchdog: TimeSpan.FromMilliseconds(250));
        rig.Clock.Now = Cy.At(1).AddSeconds(5);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement);

        rig.Sut.Start(engagement!);

        await Poll.UntilAsync(() => rig.EndReasons.Count == 1 && rig.Sut.State == QsoState.Idle);
        rig.EndReasons.Should().Equal("Watchdog timeout");
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-166: a re-pick late in our slot waits for the next own slot too, and Hound mode stays on while it waits")]
    public async Task RePick_LateInOurSlot_Waits()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        (await rig.PickAsync(HoundUiRig.FoxRow, houndPick: true)).Accepted.Should().BeTrue();   // call 1 keyed at once, whole
        rig.Tx.Should().HaveCount(1);

        rig.Clock.Now = Cy.At(3).AddSeconds(5);
        var result = await rig.Router.PickAsync(HoundUiRig.OtherFoxRow, Cy.At(2), confirmed: false, houndPick: true);
        await Poll.UntilAsync(() => rig.Router.Partner == HoundUiRig.OtherFox);
        await rig.WaitDecisionsAsync(1);

        result.Accepted.Should().BeTrue();
        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Tx.Should().HaveCount(1, "the re-pick keyed nothing in this slot");
        rig.Clock.ArmedTimers.Should().ContainSingle().Which.Should().Be(Cy.At(5));

        rig.Clock.FireDueTimers(Cy.At(5));

        await Poll.UntilAsync(() => rig.Tx.Count == 2);
        rig.TxMessages.Last().Should().Be($"{HoundUiRig.OtherFox} {Ours} JO33");
        await Poll.UntilAsync(() => { lock (rig.AudioLengths) return rig.AudioLengths.Count == 2; });
        lock (rig.AudioLengths) rig.AudioLengths.Should().OnlyContain(n => n == Whole);
    }

    [Fact(DisplayName = "FR-166: the threshold is AlignLateStart's own: IsWholeClipStart is true exactly when AlignLateStart skips nothing, tick by tick around 2.36 s")]
    public void Threshold_IsTheSameArithmeticAsAlignLateStart()
    {
        const int rate = Ft8AudioSynthesiser.SampleRateHz;
        foreach (var delta in new[] { -10_000L, -2L, -1L, 0L, 1L, 2L, 10_000L })
        {
            var now   = Cy.At(1) + Threshold + TimeSpan.FromTicks(delta);
            var whole = Ft8TimeHelper.IsWholeClipStart(now, Whole, rate);
            var align = Ft8TimeHelper.AlignLateStart(now, Whole, rate);

            whole.Should().Be(delta <= 0, $"at the threshold {delta:+0;-0;0} ticks");
            (align.ShouldKey && align.SkipSamples == 0).Should().Be(whole, $"AlignLateStart at {delta:+0;-0;0} ticks");
        }
    }
}
