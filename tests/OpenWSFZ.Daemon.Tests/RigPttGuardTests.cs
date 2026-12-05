using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// <see cref="RigPttGuard"/>, the decorator around the selected PTT controller
/// (issue #252: T11, T17 at the controller level, and the keyed-state tracking of D1).
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigPttGuardTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class StubRig : IRigState
    {
        public RigReading? Reading { get; init; }
        public bool CanReport { get; init; } = true;
        public RigCapabilities? Capabilities => null;
        public long? AgeMs => Reading is null ? null : (long)(Now - Reading.AtUtc).TotalMilliseconds;
    }

    private static (RigPttGuard Guard, IPttController Inner, PttKeyTracker Tracker) Make(
        RigInterlockConfig interlock, double? cap, RigReading? reading, bool canReport = true)
    {
        var inner   = Substitute.For<IPttController>();
        var tracker = new PttKeyTracker();
        var store   = new RigTestConfigStore(new AppConfig() with
        {
            Cat = new CatConfig { MaxRfPowerWatts = cap },
            Tx  = new TxConfig { RigInterlock = interlock },
        });
        var guard = new RigPttGuard(inner, store, new StubRig { Reading = reading, CanReport = canReport },
            tracker, NullLogger.Instance, new FixedClock());
        return (guard, inner, tracker);
    }

    private static RigReading Reading(double watts = 40, string mode = "PKTUSB", int ageSeconds = 1)
        => new(watts / 100.0, watts, mode, Now - TimeSpan.FromSeconds(ageSeconds));

    private static readonly RigInterlockConfig On = new() { Enabled = true, RequiredMode = "PKTUSB" };

    [Fact(DisplayName = "FR-116: T11: interlock off: key-down reaches the inner controller exactly as before, whatever the rig says")]
    public async Task InterlockOff_PassesThrough()
    {
        var (guard, inner, _) = Make(new RigInterlockConfig(), cap: 50, reading: null, canReport: false);

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
    }

    [Theory(DisplayName = "FR-116: T11: interlock on refuses each bad case with its reason and never calls the inner controller")]
    [InlineData("stale", "rig-state-unknown")]
    [InlineData("none", "rig-state-unknown")]
    [InlineData("cannot-report", "rig-state-unknown")]
    [InlineData("over-cap", "power-over-cap")]
    [InlineData("unknown-watts", "power-unknown")]
    [InlineData("wrong-mode", "mode-mismatch")]
    public async Task InterlockOn_BadCase_Refused(string kase, string reason)
    {
        RigReading? reading = kase switch
        {
            "stale"         => Reading(ageSeconds: 6),
            "none"          => null,
            "cannot-report" => Reading(),
            "over-cap"      => Reading(watts: 60),
            "unknown-watts" => new RigReading(null, null, "PKTUSB", Now),
            "wrong-mode"    => Reading(mode: "USB"),
            _               => Reading(),
        };
        var (guard, inner, tracker) = Make(On, cap: 50, reading, canReport: kase != "cannot-report");

        var act = () => guard.KeyDownAsync();

        (await act.Should().ThrowAsync<PttRefusedException>()).Which.Reason.Should().Be(reason);
        await inner.DidNotReceive().KeyDownAsync(Arg.Any<CancellationToken>());
        tracker.IsKeyed.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-116: T11: interlock on with every condition good keys")]
    public async Task InterlockOn_AllGood_Keys()
    {
        var (guard, inner, _) = Make(On, cap: 50, Reading());

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-116: A3: with no cap set, power is not checked (unknown watts do not refuse)")]
    public async Task InterlockOn_NoCap_PowerNotChecked()
    {
        var (guard, inner, _) = Make(On, cap: null, new RigReading(null, null, "PKTUSB", Now));

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
    }

    [Theory(DisplayName = "FR-134: T1: transmitting off refuses every key-down before the interlock; the inner controller is never called; key-up passes")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TransmitOff_Refused(bool interlockEnabled)
    {
        var inner   = Substitute.For<IPttController>();
        var tracker = new PttKeyTracker();
        var store   = new RigTestConfigStore(new AppConfig() with
        {
            // With the interlock on and no rig reading, only the order of the checks gives transmit-off.
            Tx = new TxConfig { TransmitAllowed = false, RigInterlock = new RigInterlockConfig { Enabled = interlockEnabled } },
        });
        var guard = new RigPttGuard(inner, store, rig: null, tracker, NullLogger.Instance);

        (await FluentActions.Awaiting(() => guard.KeyDownAsync()).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be("transmit-off");
        await inner.DidNotReceive().KeyDownAsync(Arg.Any<CancellationToken>());
        tracker.IsKeyed.Should().BeFalse();

        await guard.KeyUpAsync();
        await inner.Received(1).KeyUpAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-116: A2: the guard tracks the keyed state from key-down to the end of key-up")]
    public async Task Guard_TracksKeyedState()
    {
        var (guard, inner, tracker) = Make(new RigInterlockConfig(), null, null, false);
        var gate = new TaskCompletionSource();
        inner.KeyDownAsync(Arg.Any<CancellationToken>()).Returns(_ => gate.Task);

        var down = guard.KeyDownAsync();
        tracker.IsKeyed.Should().BeTrue("keyed from the moment key-down is entered");
        gate.SetResult();
        await down;
        tracker.IsKeyed.Should().BeTrue("the line stays asserted until key-up");

        await guard.KeyUpAsync();
        tracker.IsKeyed.Should().BeFalse();
        ((IPttKeyState)guard).IsKeyed.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-116: A2: a key-down that throws leaves nothing keyed")]
    public async Task Guard_KeyDownThrows_NotKeyed()
    {
        var (guard, inner, tracker) = Make(new RigInterlockConfig(), null, null, false);
        inner.KeyDownAsync(Arg.Any<CancellationToken>()).Returns<Task>(_ => throw new InvalidOperationException("boom"));

        var act = () => guard.KeyDownAsync();

        await act.Should().ThrowAsync<InvalidOperationException>();
        tracker.IsKeyed.Should().BeFalse();
    }
}
