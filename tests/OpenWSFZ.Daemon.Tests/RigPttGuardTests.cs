using FluentAssertions;
using Microsoft.Extensions.Logging;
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

    // ── FR-139: a stale TX output device id (T19) ─────────────────────────────

    private static (RigPttGuard Guard, IPttController Inner, RigTestConfigStore Store, IAudioOutputDeviceProvider Provider,
        RigCapturingLogger<RigPttGuard> Log) MakeWithOutput(string? id, string? name, params AudioDeviceInfo[] listed)
    {
        var inner    = Substitute.For<IPttController>();
        var store    = new RigTestConfigStore(new AppConfig() with { AudioOutputDeviceId = id, AudioOutputFriendlyName = name });
        var provider = Substitute.For<IAudioOutputDeviceProvider>();
        provider.GetDevicesAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<AudioDeviceInfo>>(listed));
        var log = new RigCapturingLogger<RigPttGuard>();
        var guard = new RigPttGuard(inner, store, null, new PttKeyTracker(), log, outputDevices: provider);
        return (guard, inner, store, provider, log);
    }

    [Fact(DisplayName = "FR-139: T19: a listed id keys as it is and nothing is saved")]
    public async Task Output_Listed_GoesOn()
    {
        var (guard, inner, store, _, _) = MakeWithOutput("id-1", "Speaker Q", new AudioDeviceInfo("id-1", "Renamed"));
        var before = store.Current;

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
        store.Current.Should().BeSameAs(before);
    }

    [Fact(DisplayName = "FR-139: T19: a stale id with one device of the stored name is adopted, persisted and warned")]
    public async Task Output_StaleUniqueName_Adopted()
    {
        var (guard, inner, store, _, log) = MakeWithOutput("old", "Speaker Q", new AudioDeviceInfo("new", "Speaker Q"));
        string? idAtKeyDown = null;
        inner.KeyDownAsync(Arg.Any<CancellationToken>())
             .Returns(_ => { idAtKeyDown = store.Current.AudioOutputDeviceId; return Task.CompletedTask; });

        await guard.KeyDownAsync();

        idAtKeyDown.Should().Be("new", "the controller reads the id at key-down");
        store.Current.AudioOutputFriendlyName.Should().Be("Speaker Q");
        log.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("id changed"));
    }

    [Theory(DisplayName = "FR-139: T19: no match or two matches refuse before the inner controller")]
    [InlineData(0)]
    [InlineData(2)]
    public async Task Output_NoOrSeveralMatches_Refused(int matches)
    {
        var listed = matches == 0
            ? new[] { new AudioDeviceInfo("x", "Other") }
            : new[] { new AudioDeviceInfo("a", "Speaker Q"), new AudioDeviceInfo("b", "Speaker Q") };
        var (guard, inner, store, _, _) = MakeWithOutput("old", "Speaker Q", listed);

        (await FluentActions.Awaiting(() => guard.KeyDownAsync()).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be("output-device-missing");
        await inner.DidNotReceive().KeyDownAsync(Arg.Any<CancellationToken>());
        guard.IsKeyed.Should().BeFalse();
        store.Current.AudioOutputDeviceId.Should().Be("old");
    }

    [Theory(DisplayName = "FR-139: T19: an empty list or no stored name keeps the configured id and keys")]
    [InlineData("Speaker Q", false)]
    [InlineData(null, true)]
    public async Task Output_CannotResolve_GoesOn(string? name, bool withDevices)
    {
        var listed = withDevices ? new[] { new AudioDeviceInfo("x", "Other") } : [];
        var (guard, inner, store, _, _) = MakeWithOutput("old", name, listed);

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
        store.Current.AudioOutputDeviceId.Should().Be("old");
    }

    [Fact(DisplayName = "FR-139: T19: a failing enumeration does not block TX")]
    public async Task Output_EnumerationThrows_GoesOn()
    {
        var (guard, inner, _, provider, _) = MakeWithOutput("old", "Speaker Q");
        provider.GetDevicesAsync(Arg.Any<CancellationToken>())
                .Returns(Task.FromException<IReadOnlyList<AudioDeviceInfo>>(new InvalidOperationException("boom")));

        await guard.KeyDownAsync();

        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-139: T19: with no configured id the devices are not listed")]
    public async Task Output_NoId_Skipped()
    {
        var (guard, inner, _, provider, _) = MakeWithOutput(null, null);

        await guard.KeyDownAsync();

        await provider.DidNotReceive().GetDevicesAsync(Arg.Any<CancellationToken>());
        await inner.Received(1).KeyDownAsync(Arg.Any<CancellationToken>());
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
