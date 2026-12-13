using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>FR-130: the scheduler reports an armed, cancelled or fired Resend last, so every page can follow.</summary>
public sealed class ResendSchedulerNoticeTests
{
    private int _changes;

    /// <summary>A clock standing 7 s into a slot, so an armed resend always has to wait.</summary>
    private sealed class MidSlotClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 4, 12, 0, 7, TimeSpan.Zero);
    }

    private ResendScheduler Scheduler(Task release)
        => new(new MidSlotClock(), (_, ct) => release.WaitAsync(ct), () => Interlocked.Increment(ref _changes));

    [Fact(DisplayName = "FR-130: arming and cancelling a resend are each reported once; cancelling nothing is not")]
    public void ArmAndCancel_AreReported()
    {
        var scheduler = Scheduler(new TaskCompletionSource().Task);   // the delay never ends

        scheduler.Cancel();
        _changes.Should().Be(0);

        scheduler.Arm(ownPhaseIsA: true, _ => Task.CompletedTask, NullLogger.Instance);
        _changes.Should().Be(1);

        scheduler.Cancel();
        scheduler.Cancel();
        _changes.Should().Be(2);
    }

    [Fact(DisplayName = "FR-130: an armed resend replaced by a row reply (FR-132) is reported once; with nothing armed it is not")]
    public void CancelArmed_IsReported()
    {
        var scheduler = Scheduler(new TaskCompletionSource().Task);

        scheduler.CancelArmed();
        _changes.Should().Be(0);

        scheduler.Arm(ownPhaseIsA: true, _ => Task.CompletedTask, NullLogger.Instance);
        scheduler.CancelArmed();
        scheduler.CancelArmed();

        _changes.Should().Be(2, "one for arming, one for the cancel");
        scheduler.ArmedSlot.Should().BeNull();
    }

    [Fact(DisplayName = "FR-130: a resend that fires is reported before it transmits")]
    public async Task Fire_IsReportedFirst()
    {
        var release = new TaskCompletionSource();
        var seenAtFire = new TaskCompletionSource<(int Changes, DateTimeOffset? Armed)>();
        var scheduler = Scheduler(release.Task);
        scheduler.Arm(ownPhaseIsA: true, _ =>
        {
            seenAtFire.SetResult((Volatile.Read(ref _changes), scheduler.ArmedSlot));
            return Task.CompletedTask;
        }, NullLogger.Instance);

        release.SetResult();
        var seen = await seenAtFire.Task.WaitAsync(TimeSpan.FromSeconds(30));

        seen.Changes.Should().Be(2);
        seen.Armed.Should().BeNull();
    }
}
