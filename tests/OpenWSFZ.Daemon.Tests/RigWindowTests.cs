using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>A clock a test advances by hand (the monotonic lease and the readings' time).</summary>
internal sealed class FakeClock : TimeProvider
{
    private long _ticks = TimeSpan.TicksPerSecond * 1000;
    private readonly DateTimeOffset _start = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public override long TimestampFrequency => TimeSpan.TicksPerSecond;
    public override long GetTimestamp() => Interlocked.Read(ref _ticks);
    public override DateTimeOffset GetUtcNow() => _start + TimeSpan.FromTicks(Interlocked.Read(ref _ticks));
    public void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
}

/// <summary>
/// The Radio window's backend through <see cref="CatPollingService"/> over the scripted fake
/// <c>rigctld</c> (issue #252 step 2: T-S2 to T-S8, T-S11). Polls are stepped by hand and the lease
/// runs on a fake clock, so there is no sleep and no timing.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigWindowTests
{
    private static CatConfig Cat(double? cap = null) => new()
    {
        Enabled = true, RigModel = "RigCtld", RigctldPort = 0, MaxRfPowerWatts = cap,
    };

    private static Task<RigHarness> StartAsync(
        FakeClock? clock = null, Action<FakeRigctld>? script = null, string caps = FakeRigctld.CapsStep2)
        => RigHarness.StartAsync(
            rig => { rig.Caps = caps; script?.Invoke(rig); },
            cat: Cat(), clock: clock ?? new FakeClock(), manualPolls: true);

    /// <summary>The commands the rig received while <paramref name="step"/> ran.</summary>
    private static async Task<List<string>> CommandsOfAsync(RigHarness h, Func<Task> step)
    {
        var before = h.Rig.CommandCount;
        await step();
        return h.Rig.Commands.Skip(before).ToList();
    }

    private static bool IsStep1(string c)
        => c == @"\get_freq" || c == @"\get_mode" || c == @"\get_level RFPOWER" || c.StartsWith(@"\power2mW", StringComparison.Ordinal);

    // ── T-S2: the allow-list ─────────────────────────────────────────────────

    [Fact(DisplayName = "FR-119: T-S2 a control the radio lists but the allow-list lacks (MICGAIN, COMP, VOX, TUNER) is never exposed, read or set")]
    public async Task AllowList_ListedButNotAllowed_NeverExposedOrSent()
    {
        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();
        RigControlCatalog.All.Select(s => s.Name).Should().NotContain(new[] { "MICGAIN", "COMP", "VOX", "TUNER" });

        var before = h.Rig.CommandCount;
        var level = await h.Service.SetLevelAsync("MICGAIN", 0.9);
        var func  = await h.Service.SetFuncAsync("COMP", true);

        level.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        level.Reason.Should().Be("not-allowed");
        func.Reason.Should().Be("not-allowed");
        h.Rig.CommandCount.Should().Be(before, "nothing outside the allow-list is ever sent");

        // A lease poll reads only allow-listed names.
        h.Service.GetControls();
        await h.StepAsync();
        h.Rig.Commands.Should().NotContain(c => c.Contains("MICGAIN") || c.Contains("COMP")
                                                || c.Contains("VOX") || c.Contains("TUNER"));
    }

    // ── T-S3: no lease = step 1 ──────────────────────────────────────────────

    [Fact(DisplayName = "FR-120: T-S3 with no lease the rig receives exactly step 1's per-poll commands, in step 1's order, and no range conversion")]
    public async Task NoLease_PollIsExactlyStepOne()
    {
        // Step 1's own recorded list: the same rig with a step-1 dump.
        List<string> step1;
        await using (var a = await StartAsync(caps: FakeRigctld.CapsWithPower))
        {
            await a.WaitFirstPollAsync();
            await a.StepAsync(); await a.StepAsync();
            step1 = a.Rig.Commands.SkipWhile(c => c != @"\get_freq").ToList();
        }

        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();
        for (var i = 0; i < 10; i++) await h.StepAsync();
        var step2 = h.Rig.Commands.SkipWhile(c => c != @"\get_freq").ToList();

        step2.Should().OnlyContain(c => IsStep1(c), "no extra command without a lease");
        step2.Take(step1.Count).Should().Equal(step1, "the per-poll list and its order are step 1's");
        step2.Count(c => c.StartsWith(@"\power2mW 0.05", StringComparison.Ordinal)).Should().Be(0, "no range conversion without a lease");
    }

    // ── T-S4: the lease reads ────────────────────────────────────────────────

    [Fact(DisplayName = "FR-120: T-S4 a lease, 6 polls not keyed, 2 keyed, then the lapse: the reads follow the spec scenario")]
    public async Task Lease_ReadSequence()
    {
        var clock = new FakeClock();
        await using var h = await StartAsync(clock);
        await h.WaitFirstPollAsync();
        h.Service.GetControls();   // the window opens

        var receiver = new[]
        {
            @"\get_level PREAMP", @"\get_level ATT", @"\get_func NB", @"\get_func NR", @"\get_level AF", @"\get_level RF",
        };

        // Poll 1 of the lease: the six receiver settings and STRENGTH.
        var p1 = await CommandsOfAsync(h, h.StepAsync);
        p1.Where(c => !IsStep1(c)).Should().Contain(@"\get_level STRENGTH").And.Contain(receiver);

        // Polls 2 to 5: STRENGTH only.
        for (var i = 2; i <= 5; i++)
        {
            var p = await CommandsOfAsync(h, h.StepAsync);
            p.Where(c => !IsStep1(c)).Should().Equal(new[] { @"\get_level STRENGTH" }, $"poll {i}");
        }

        // Poll 6: the receiver settings again.
        var p6 = await CommandsOfAsync(h, h.StepAsync);
        p6.Where(c => !IsStep1(c)).Should().Contain(@"\get_level STRENGTH").And.Contain(receiver);

        // Keyed: the three meters, no STRENGTH.
        h.Tracker.Set(true);
        for (var i = 0; i < 2; i++)
        {
            var p = await CommandsOfAsync(h, h.StepAsync);
            p.Where(c => !IsStep1(c)).Should().Equal(
                @"\get_level RFPOWER_METER_WATTS", @"\get_level SWR", @"\get_level ALC");
        }
        h.Tracker.Set(false);

        // The lease lapses: step 1's commands only.
        clock.Advance(CatPollingService.LeaseDuration + TimeSpan.FromSeconds(1));
        var lapsed = await CommandsOfAsync(h, h.StepAsync);
        lapsed.Should().OnlyContain(c => IsStep1(c));
    }

    // ── T-S4b: the range conversion (QA amendment B1) ────────────────────────

    [Fact(DisplayName = "FR-120: T-S4b minWatts and maxWatts are null before the first lease poll, set after it, converted again on a mode or band change, never without a lease")]
    public async Task RangeConversion_OnlyUnderLease()
    {
        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();
        int Conversions() => h.Rig.Commands.Count(c => c.StartsWith(@"\power2mW 0.05 ", StringComparison.Ordinal));

        var first = h.Service.GetControls();
        first.Power!.MinWatts.Should().BeNull("the first GET precedes any lease poll");
        first.Power.MaxWatts.Should().BeNull();
        Conversions().Should().Be(0);

        await h.StepAsync();
        var after = h.Service.GetControls();
        after.Power!.MinWatts.Should().BeApproximately(5.0, 1e-6);
        after.Power.MaxWatts.Should().BeApproximately(100.0, 1e-6);
        Conversions().Should().Be(1);

        await h.StepAsync();
        Conversions().Should().Be(1, "unchanged mode and band do not convert again");

        h.Rig.Mode = "USB";
        await h.StepAsync();
        Conversions().Should().Be(2, "a mode change converts again");

        h.Rig.FrequencyHz = 7_074_000;
        await h.StepAsync();
        Conversions().Should().Be(3, "a band change converts again");
    }

    // ── T-S5: PTT latency with meters ────────────────────────────────────────

    [Fact(DisplayName = "FR-120: T-S5 keyed with a lease, a key-up requested mid meter read reaches the rig right after the one in-flight command")]
    public async Task Ptt_DuringMeterRead_WaitsForOneCommand()
    {
        var gate   = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var parked = 0;
        await using var h = await StartAsync(script: rig => rig.BeforeAnswer = line =>
            line == @"\get_level RFPOWER_METER_WATTS" && Interlocked.Increment(ref parked) == 1 ? gate.Task : null);
        await h.WaitFirstPollAsync();
        h.Service.GetControls();
        h.Tracker.Set(true);

        h.Service.Tick();   // the poll runs and parks inside the first meter read
        await Poll.UntilAsync(() => h.Rig.Commands.Contains(@"\get_level RFPOWER_METER_WATTS"),
            timeoutMessage: () => "the poll never reached the meter read");

        ICatPttGate ptt = h.Service;
        var request = ptt.SetPttAsync(false);   // queued behind the one in-flight command
        gate.SetResult();
        await request.WaitAsync(TimeSpan.FromSeconds(5));

        var commands = h.Rig.Commands.ToList();
        var meter = commands.IndexOf(@"\get_level RFPOWER_METER_WATTS");
        var key   = commands.IndexOf(@"\set_ptt 0");
        key.Should().BeGreaterThan(meter);
        commands.Skip(meter + 1).Take(key - meter - 1).Should().BeEmpty(
            "PTT is served before the poll's next meter read");
    }

    // ── T-S6: sets ───────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-121: T-S6 listed steps and in-range values set and read back; a non-step and an out-of-range value send nothing")]
    public async Task Sets_ValidatedBeforeTheWire()
    {
        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();

        var ok = await h.Service.SetLevelAsync("PREAMP", 10);
        ok.Outcome.Should().Be(RigSetOutcome.Ok);
        ok.ReadBackLevel.Should().Be(10);

        var before = h.Rig.CommandCount;
        var step = await h.Service.SetLevelAsync("PREAMP", 15);
        step.Outcome.Should().Be(RigSetOutcome.Unprocessable);
        step.Reason.Should().Be("not-a-step");
        var range = await h.Service.SetLevelAsync("AF", 1.5);
        range.Reason.Should().Be("out-of-range");
        h.Rig.CommandCount.Should().Be(before, "each 4xx sends no command");

        (await h.Service.SetLevelAsync("ATT", 12)).ReadBackLevel.Should().Be(12);
        (await h.Service.SetLevelAsync("ATT", 0)).Outcome.Should().Be(RigSetOutcome.Ok, "Off is always valid");
        var nb = await h.Service.SetFuncAsync("NB", true);
        nb.Outcome.Should().Be(RigSetOutcome.Ok);
        nb.ReadBackFunc.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-121: T-S6 receiver sets are allowed while keyed; a set updates the read-back shown by the controls reply")]
    public async Task Sets_AllowedWhileKeyed_AndReadBackIsStored()
    {
        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();
        h.Tracker.Set(true);

        var r = await h.Service.SetLevelAsync("PREAMP", 10);

        r.Outcome.Should().Be(RigSetOutcome.Ok);
        h.Service.GetControls().Receiver!.PreampDb.Should().Be(10);
    }

    // ── T-S7: a failing read ─────────────────────────────────────────────────

    [Fact(DisplayName = "FR-120: T-S7 an error on STRENGTH nulls only that field for the poll, is counted, and never drops the link")]
    public async Task ReadFailure_NullsOnlyItsField()
    {
        await using var h = await StartAsync(script: rig => rig.Override =
            line => line == @"\get_level STRENGTH" ? "RPRT -11\n" : null);
        await h.WaitFirstPollAsync();
        h.Service.GetControls();
        var failuresBefore = h.Service.RigReadFailureCount;

        await h.StepAsync();

        var c = h.Service.GetControls();
        c.Meters!.StrengthDb.Should().BeNull();
        c.Receiver!.PreampDb.Should().Be(0, "the other reads of the poll still arrived");
        h.Service.RigReadFailureCount.Should().BeGreaterThan(failuresBefore);
        h.State.Status.Should().Be(CatConnectionStatus.Connected);
        h.Log.Entries.Should().NotContain(e => e.Message.Contains("connection lost"));
    }

    // ── T-S8: a link that cannot report ──────────────────────────────────────

    [Fact(DisplayName = "FR-121: T-S8 without a reporting link the controls reply is canReport false and nothing else")]
    public void NoReporting_CanReportFalse()
    {
        var svc = new CatPollingService(
            new CatState(), new RigTestConfigStore(new AppConfig()), new OpenWSFZ.Web.CatEventBus(Guid.NewGuid()),
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CatPollingService>.Instance,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, new RigState());

        var c = svc.GetControls();

        c.CanReport.Should().BeFalse();
        c.Power.Should().BeNull();
        c.Meters.Should().BeNull();
        c.Receiver.Should().BeNull();
        c.Modes.Should().BeNull();
    }

    // ── T-S11: the log ───────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-121: T-S11 a level set and a func set each write one UTC line with source api, the name, the request, the read-back and the outcome; the extra poll reads write none")]
    public async Task Log_SetsOnly()
    {
        await using var h = await StartAsync();
        await h.WaitFirstPollAsync();
        h.Service.GetControls();
        await h.StepAsync(); await h.StepAsync();   // lease polls: reads, no log lines
        Lines(h).Should().BeEmpty("the extra reads log nothing per poll");

        await h.Service.SetLevelAsync("PREAMP", 10);
        await h.Service.SetFuncAsync("NB", true);

        var lines = Lines(h);
        lines.Should().HaveCount(2);
        lines[0].Should().MatchRegex(@"\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}\.\d{3}Z")
                .And.Contain("source api").And.Contain("PREAMP").And.Contain("requested 10")
                .And.Contain("read back 10").And.Contain("outcome ok");
        lines[1].Should().Contain("source api").And.Contain("NB").And.Contain("requested on").And.Contain("read back on");
    }

    private static List<string> Lines(RigHarness h)
        => h.Log.Entries.Where(e => e.Level == LogLevel.Information && e.Message.Contains("rig set"))
                        .Select(e => e.Message).ToList();
}
