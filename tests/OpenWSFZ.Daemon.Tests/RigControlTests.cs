using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// Rig control through <see cref="CatPollingService"/> over a scripted fake <c>rigctld</c>
/// (issue #252: T5 to T10, T12, T15). No radio, no Hamlib, no sleeps: every wait is on a positive
/// condition or a parked gate.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigControlTests
{
    // ── T5: reads ────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-113: T5: a rig with RFPOWER and power2mW reports fraction, watts and mode")]
    public async Task Poll_RigWithPowerAndWatts_PopulatesAllFields()
    {
        await using var h = await RigHarness.StartAsync();
        await h.WaitForReadingAsync(where: r => r.PowerWatts is not null);

        var r = h.RigState.Reading!;
        r.PowerFraction.Should().Be(0.5);
        r.PowerWatts.Should().BeApproximately(50.0, 1e-6);
        r.Mode.Should().Be("PKTUSB");
        h.RigState.CanReport.Should().BeTrue();
        h.RigState.Capabilities!.PowerSettable.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-113: T5: a rig with only RF gain (RF( token) has no power fields and no RFPOWER read is sent")]
    public async Task Poll_RigWithOnlyRfGain_PowerIsNullAndNeverRead()
    {
        await using var h = await RigHarness.StartAsync(rig => rig.Caps = FakeRigctld.CapsRfGainOnly);
        await h.WaitForReadingAsync(where: r => r.Mode is not null);

        h.RigState.Reading!.PowerFraction.Should().BeNull("RF( is RF gain, not RFPOWER");
        h.RigState.Reading!.PowerWatts.Should().BeNull();
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\get_level", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "FR-113: T5: a rig without power2mW reports the fraction and null watts")]
    public async Task Poll_RigWithoutWattsConversion_KeepsFraction()
    {
        await using var h = await RigHarness.StartAsync(rig =>
            rig.Caps = FakeRigctld.CapsWithPower.Replace("Can get power2mW:\tY", "Can get power2mW:\tN"));
        await h.WaitForReadingAsync(where: r => r.PowerFraction is not null);

        h.RigState.Reading!.PowerWatts.Should().BeNull();
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\power2mW", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "FR-113: T5: a connection that is not IRigControl (SerialCat) gives all rig fields null")]
    public async Task Poll_NonRigControlConnection_AllRigFieldsNull()
    {
        var connection = Substitute.For<IRadioConnection>();
        connection.IsConnected.Returns(true);
        connection.GetDialFrequencyMhzAsync(Arg.Any<CancellationToken>()).Returns(14.074);

        var state = new CatState();
        var rig   = new RigState();
        var store = new RigTestConfigStore(new AppConfig() with { Cat = new CatConfig { Enabled = true, RigModel = "SerialCat" } });
        var svc   = new NonRigService(state, store, rig, connection);

        await svc.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);
        await svc.StopAsync(CancellationToken.None);

        rig.CanReport.Should().BeFalse();
        rig.Reading.Should().BeNull();
        var fields = RigStatusFields.From(rig, null);
        fields.RfPowerWatts.Should().BeNull();
        fields.RfPowerFraction.Should().BeNull();
        fields.Mode.Should().BeNull();
        fields.StateAgeMs.Should().BeNull();
    }

    private sealed class NonRigService : CatPollingService
    {
        private readonly IRadioConnection _c;
        public NonRigService(CatState s, IConfigStore st, RigState r, IRadioConnection c)
            : base(s, st, new CatEventBus(Guid.NewGuid()),
                   Microsoft.Extensions.Logging.Abstractions.NullLogger<CatPollingService>.Instance,
                   Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, r)
            => _c = c;
        protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;
        protected override IRadioConnection? CreateConnection(CatConfig config) => _c;
    }

    // ── T6: a failed extra read is a null field, never a connection failure ──

    [Fact(DisplayName = "FR-113: T6: RPRT -11 on the power read gives a null power field, counted, link stays up")]
    public async Task Poll_PowerReadErrors_FieldNullLinkUp()
    {
        await using var h = await RigHarness.StartAsync(rig =>
            rig.Override = line => line.StartsWith(@"\get_level", StringComparison.Ordinal) ? "RPRT -11\n" : null);
        await h.WaitForReadingAsync(where: r => r.Mode is not null);

        h.RigState.Reading!.PowerFraction.Should().BeNull();
        h.Service.RigReadFailureCount.Should().BeGreaterThan(0);
        h.State.Status.Should().Be(CatConnectionStatus.Connected);
        h.Log.Entries.Should().NotContain(e => e.Message.Contains("connection lost"));
    }

    [Fact(DisplayName = "FR-113: T6: a timeout on the power read gives a null field for that poll; the next poll recovers")]
    public async Task Poll_PowerReadTimesOut_NullThenRecovers()
    {
        await using var h = await RigHarness.StartAsync(rig =>
            rig.Override = line => line.StartsWith(@"\get_level", StringComparison.Ordinal) ? "" : null);
        await h.WaitForReadingAsync(where: r => r.Mode is not null);
        h.RigState.Reading!.PowerFraction.Should().BeNull();
        h.State.Status.Should().Be(CatConnectionStatus.Connected);

        h.Rig.Override = null;   // the rig answers again
        await h.WaitForReadingAsync(where: r => r.PowerFraction is not null);

        h.RigState.Reading!.PowerFraction.Should().Be(0.5);
        h.State.Status.Should().Be(CatConnectionStatus.Connected);
        h.Log.Entries.Should().NotContain(e => e.Message.Contains("connection lost"));
    }

    [Fact(DisplayName = "FR-113: T6: a power reply that arrives AFTER its timeout is dropped; the next frequency read is correct and the link stays up")]
    public async Task Poll_LateReplyAfterTimeout_DoesNotCorruptNextRead()
    {
        var gate   = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parked = 0;
        await using var h = await RigHarness.StartAsync(rig =>
            rig.BeforeAnswer = line =>
                line.StartsWith(@"\get_level", StringComparison.Ordinal) && Interlocked.Increment(ref parked) == 1
                    ? gate.Task : null);

        // The first power read times out (its reply is parked); the poll goes on.
        await Poll.UntilAsync(() => h.Service.RigReadFailureCount >= 1,
            timeoutMessage: () => "the power read never timed out");

        var opened = DateTimeOffset.UtcNow;
        gate.SetResult();   // the late reply is now sent, on the old connection

        // A positive condition, not a wall: a reading taken AFTER the gate opened with the right power.
        // (The reading of the poll that timed out may or may not exist yet, so nothing dereferences it.)
        await h.WaitForReadingAsync(after: opened, where: r => r.PowerFraction == 0.5);
        h.State.Status.Should().Be(CatConnectionStatus.Connected);
        h.State.DialFrequencyMHz.Should().BeApproximately(14.074, 1e-9);
        h.Log.Entries.Should().NotContain(e => e.Message.Contains("connection lost"));
    }

    // ── Recovery after a rigctld restart (W3) ────────────────────────────────

    [Fact(DisplayName = "FR-140: T28: a suspended CAT link reconnects by itself when the daemon's rigctld is listening, with no manual retry")]
    public async Task ChildListening_SuspendedLink_ReconnectsWithoutManualRetry()
    {
        var launch = new StubLaunchState();
        await using var h = await RigHarness.StartAsync(launch: launch);
        await h.WaitForReadingAsync();

        await h.Rig.DisposeAsync();   // rigctld dies; the link is lost and CAT suspends
        await Poll.WaitForEqualAsync(() => h.State.Status, CatConnectionStatus.Error);

        await using var second = new FakeRigctld();   // the supervisor's new child
        h.Port = second.Port;
        launch.Raise();

        await Poll.WaitForEqualAsync(() => h.State.Status, CatConnectionStatus.Connected);
        await Poll.UntilAsync(() => second.CommandCount > 0, timeoutMessage: () => "no traffic on the new rigctld");
    }

    [Fact(DisplayName = "FR-140: T28: the listening event on a healthy link does not reset it")]
    public async Task ChildListening_HealthyLink_NotReset()
    {
        var launch = new StubLaunchState();
        await using var h = await RigHarness.StartAsync(launch: launch);
        await h.WaitForReadingAsync();

        launch.Raise();
        var t = h.RigState.Reading!.AtUtc;
        await h.WaitForReadingAsync(after: t);

        h.State.Status.Should().Be(CatConnectionStatus.Connected);
        h.Rig.Commands.Count(c => c == @"\dump_caps").Should().Be(1, "no reconnect happened");
    }

    // ── T7: PTT waits for at most one command ────────────────────────────────

    [Fact(DisplayName = "FR-113: T7: a PTT request mid-poll reaches the rig right after the in-flight command, before any further extra read")]
    public async Task Ptt_DuringPoll_WaitsForAtMostOneCommand()
    {
        var gate    = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parked  = 0;
        await using var h = await RigHarness.StartAsync(rig =>
            rig.BeforeAnswer = line =>
                line == @"\get_mode" && Interlocked.Increment(ref parked) == 1 ? gate.Task : null);

        // The poll is now inside its first mode read, parked on the gate, holding the lock for that one command.
        await Poll.UntilAsync(() => h.Rig.Commands.Contains(@"\get_mode"),
            timeoutMessage: () => "the poll never reached the mode read");

        ICatPttGate ptt = h.Service;
        var request = ptt.SetPttAsync(true);   // queued behind the one in-flight command
        gate.SetResult();                       // that command now completes
        await request.WaitAsync(TimeSpan.FromSeconds(5));

        var commands = h.Rig.Commands.ToList();
        var mode = commands.IndexOf(@"\get_mode");
        var key  = commands.IndexOf(@"\set_ptt 1");
        key.Should().BeGreaterThan(mode);
        commands.Skip(mode + 1).Take(key - mode - 1).Should().BeEmpty(
            "PTT must be served before the poll's next extra read: it waits for one command, not for the poll");
    }

    // ── T8: power set, cap and range ─────────────────────────────────────────

    [Fact(DisplayName = "FR-114: T8: 30 W with cap 50 is set and read back")]
    public async Task SetPower_UnderCap_SetsAndReadsBack()
    {
        await using var h = await RigHarness.StartAsync(cat: Cat(50));
        await h.WaitForReadingAsync();

        var r = await h.Service.SetPowerWattsAsync(30);

        r.Outcome.Should().Be(RigSetOutcome.Ok);
        r.ReadBackWatts.Should().BeApproximately(30.0, 1e-3);
        h.Rig.Commands.Should().Contain(@"\set_level RFPOWER 0.3");
    }

    [Fact(DisplayName = "FR-114: T8: 60 W with cap 50 is refused with no command at all sent to the rig")]
    public async Task SetPower_OverCap_RefusedBeforeAnyCommand()
    {
        await using var h = await RigHarness.StartAsync(cat: Cat(50), manualPolls: true);
        await h.WaitFirstPollAsync();   // and no further poll runs, so only the call under test can send a command
        var before = h.Rig.CommandCount;

        var r = await h.Service.SetPowerWattsAsync(60);

        r.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        r.Reason.Should().Be("over-cap");
        h.Rig.CommandCount.Should().Be(before, "the cap is enforced before the wire");
    }

    [Fact(DisplayName = "FR-114: T8: a rig without a settable power answers Conflict")]
    public async Task SetPower_NotSettable_Conflict()
    {
        await using var h = await RigHarness.StartAsync(rig => rig.Caps = FakeRigctld.CapsRfGainOnly, cat: Cat(null));
        await h.WaitForReadingAsync();

        var r = await h.Service.SetPowerWattsAsync(30);

        r.Outcome.Should().Be(RigSetOutcome.Conflict);
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\set_level", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "FR-114: T8: a request below the capability minimum is refused and no set command is sent")]
    public async Task SetPower_BelowCapabilityRange_UnprocessableNoSet()
    {
        await using var h = await RigHarness.StartAsync(cat: Cat(null));
        await h.WaitForReadingAsync();

        var r = await h.Service.SetPowerWattsAsync(1);   // 0.01 of full scale; the dump's minimum is 0.05

        r.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\set_level", StringComparison.Ordinal));
    }

    // ── T9: mode set ─────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-114: T9: a token in the mode list (any case) is set and read back")]
    public async Task SetMode_InList_SetsAndReadsBack()
    {
        await using var h = await RigHarness.StartAsync();
        await h.WaitForReadingAsync();

        var r = await h.Service.SetModeAsync("usb");

        r.Outcome.Should().Be(RigSetOutcome.Ok);
        r.ReadBackMode.Should().Be("USB");
        h.Rig.Commands.Should().Contain(@"\set_mode USB 0");
    }

    [Fact(DisplayName = "FR-114: T9: a token outside the list is refused and no command is sent")]
    public async Task SetMode_NotInList_UnprocessableNoCommand()
    {
        await using var h = await RigHarness.StartAsync();
        await h.WaitForReadingAsync();

        var r = await h.Service.SetModeAsync("BOGUS");

        r.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\set_mode", StringComparison.Ordinal));
    }

    // ── T10: change log ──────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-115: T10: one UTC line per set and per observed change; meter jitter writes nothing; no call sign")]
    public async Task ChangeLog_OneLinePerSetAndPerObservedChange()
    {
        // #345: a poll publishes its reading BEFORE it writes the change line, so a test that waits on the reading can look
        // at the log too early. Manual polls: StepAsync returns only when the whole poll has finished.
        await using var h = await RigHarness.StartAsync(cat: Cat(null), manualPolls: true);
        await h.WaitFirstPollAsync();
        h.RigState.Reading!.PowerWatts.Should().NotBeNull();

        await h.Service.SetPowerWattsAsync(30);
        var setLines = Lines(h, "rig set");
        setLines.Should().ContainSingle();
        setLines[0].Should().MatchRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z");
        Lines(h, "rig change observed").Should().BeEmpty("the set already moved the baseline");

        // A front-panel change (0.3 -> 0.9) seen by the poll.
        h.Rig.PowerText = "0.9";
        await h.StepAsync();
        h.RigState.Reading!.PowerFraction.Should().Be(0.9);
        var observed = Lines(h, "rig change observed");
        observed.Should().ContainSingle();
        observed[0].Should().Contain("power").And.NotContain("mode", "only the field that changed is logged");
        observed[0].Should().MatchRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z");

        // Jitter of 0.005 writes nothing.
        h.Rig.PowerText = "0.905";
        await h.StepAsync();
        h.RigState.Reading!.PowerFraction.Should().Be(0.905);
        Lines(h, "rig change observed").Should().HaveCount(1);

        h.Log.Entries.Select(e => e.Message).Should().NotContain(m => m.Contains("Q1OFZ"));
    }

    // ── T12: unkey after reconnect ───────────────────────────────────────────

    [Fact(DisplayName = "FR-112: T12: with CatCommand the first command after connect is set_ptt 0, and a keyed session is aborted on reconnect")]
    public async Task Reconnect_CatCommand_FirstCommandUnkeysAndAbortsSession()
    {
        var qso = Substitute.For<IQsoController>();
        var services = new ServiceCollection().AddSingleton(qso).BuildServiceProvider();
        await using var h = await RigHarness.StartAsync(pttMethod: "CatCommand", services: services);
        await h.WaitForReadingAsync();
        h.Rig.Commands[0].Should().Be(@"\set_ptt 0", "the first command after connect unkeys");

        // The link drops while a transmission was running ...
        h.Tracker.Set(true);
        await h.Rig.DisposeAsync();
        await Poll.WaitForEqualAsync(() => h.State.Status, CatConnectionStatus.Error);

        // ... and comes back on a new rigctld.
        await using var second = new FakeRigctld();
        h.Port = second.Port;
        h.Service.TriggerRetry();
        await Poll.UntilAsync(() => second.CommandCount > 0, timeoutMessage: () => "no reconnect");

        second.Commands[0].Should().Be(@"\set_ptt 0");
        await Poll.UntilAsync(
            () => qso.ReceivedCalls().Any(c => c.GetMethodInfo().Name == nameof(IQsoController.AbortAsync)),
            timeoutMessage: () => "the interrupted session was not aborted");
    }

    [Fact(DisplayName = "FR-112: with AudioVox PTT no set_ptt is sent on connect (today's behaviour)")]
    public async Task Connect_AudioVox_NoUnkeyCommand()
    {
        await using var h = await RigHarness.StartAsync();
        await h.WaitForReadingAsync();
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\set_ptt", StringComparison.Ordinal));
    }

    // ── T15: sets while keyed ────────────────────────────────────────────────

    [Fact(DisplayName = "FR-114: T15: while keyed a mode set is Conflict 'transmitting' with no command; a power set under the cap works; above it is refused")]
    public async Task SetsWhileKeyed_ModeRefusedPowerAllowedUpToCap()
    {
        await using var h = await RigHarness.StartAsync(cat: Cat(50), manualPolls: true);
        await h.WaitFirstPollAsync();
        h.Tracker.Set(true);

        var mode = await h.Service.SetModeAsync("USB");
        mode.Outcome.Should().Be(RigSetOutcome.Conflict);
        mode.Reason.Should().Be("transmitting");
        h.Rig.Commands.Should().NotContain(c => c.StartsWith(@"\set_mode", StringComparison.Ordinal));

        var ok = await h.Service.SetPowerWattsAsync(25);
        ok.Outcome.Should().Be(RigSetOutcome.Ok);
        ok.ReadBackWatts.Should().BeApproximately(25.0, 1e-3);

        var before = h.Rig.CommandCount;
        var over = await h.Service.SetPowerWattsAsync(60);
        over.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        h.Rig.CommandCount.Should().Be(before);
    }

    // ── #353: a set that runs during a poll is not overwritten by the poll's older reading ──

    [Fact(DisplayName = "FR-115: #353: a mode set that runs after a poll's reads and before its publish is kept; the poll's older reading is discarded with no false change line")]
    public async Task SetDuringPoll_PollReadingDiscarded_NoFalseChange()
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var h = await RigHarness.StartAsync(cat: Cat(null), manualPolls: true);
        await h.WaitFirstPollAsync();
        h.RigState.Reading!.Mode.Should().Be("PKTUSB");

        // Poll 2 reads the OLD mode "PKTUSB", then parks before it publishes.
        h.Service.ParkBeforePublish = () => { reached.TrySetResult(); return release.Task; };
        var pollsBefore = h.Service.PollsCompleted;
        h.Service.Tick();
        await reached.Task.WaitAsync(TimeSpan.FromSeconds(8));

        // The whole set runs now (no lock is held by the parked poll), including its read-back and publish.
        var set = await h.Service.SetModeAsync("USB");
        set.Outcome.Should().Be(RigSetOutcome.Ok);
        h.RigState.Reading!.Mode.Should().Be("USB");

        h.Service.ParkBeforePublish = null;
        release.SetResult();                     // the poll resumes holding the older mode and goes to publish
        await Poll.UntilAsync(() => h.Service.PollsCompleted > pollsBefore, timeout: TimeSpan.FromSeconds(8),
            timeoutMessage: () => "the poll did not finish");

        h.RigState.Reading!.Mode.Should().Be("USB", "the set's value is not overwritten by the poll's older reading");
        Lines(h, "rig change observed").Should().BeEmpty();
        Lines(h, "rig set").Should().ContainSingle("the set's own line is unchanged");

        await h.StepAsync();                     // the next poll reads afresh and finds nothing new
        h.RigState.Reading!.Mode.Should().Be("USB");
        Lines(h, "rig change observed").Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-115: #353: control, a mode change made at the radio between polls is still logged once")]
    public async Task ChangeAtRadio_StillLoggedOnce()
    {
        await using var h = await RigHarness.StartAsync(cat: Cat(null), manualPolls: true);
        await h.WaitFirstPollAsync();
        h.RigState.Reading!.Mode.Should().Be("PKTUSB");

        h.Rig.Mode = "LSB";                      // the operator turns the knob
        await h.StepAsync();

        h.RigState.Reading!.Mode.Should().Be("LSB");
        var observed = Lines(h, "rig change observed");
        observed.Should().ContainSingle();
        observed[0].Should().Contain("mode").And.Contain("source rig");

        await h.StepAsync();
        Lines(h, "rig change observed").Should().HaveCount(1, "the baseline moved with the first line");
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private CatConfig Cat(double? cap) => new()
    {
        Enabled = true, RigModel = "RigCtld", RigctldPort = 0, MaxRfPowerWatts = cap,
    };

    private static List<string> Lines(RigHarness h, string needle)
        => h.Log.Entries.Where(e => e.Level == LogLevel.Information && e.Message.Contains(needle))
                        .Select(e => e.Message).ToList();
}
