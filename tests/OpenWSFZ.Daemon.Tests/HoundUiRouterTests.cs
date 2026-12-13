using FluentAssertions;
using Microsoft.Extensions.Logging;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Config;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

// FR-160 to FR-164 (Hound mode UI), the daemon half: click-started Hound mode, the switch-off table (design D2), the re-pick race
// (D2.5), the report-phase question and the ordinary-row rule (D3a, M1 and M2) and "already in your log on this band" (D5a).
// NFR-021: Q-prefix calls only. Our call is Q1OFZ, the Fox Q3FOX. No bare delays: every wait is on a processed batch, a state or a log line.

/// <summary>A Hound service, an answerer and a caller behind the real router, with a manual clock.</summary>
internal sealed class HoundUiRig : QsoRigBase
{
    public const string Fox = "Q3FOX", OtherFox = "Q4OTH";
    public const double DialMHz = 14.090;
    public static readonly string FoxRow      = $"Q9ABC RR73; Q9XYZ <{Fox}> -12";
    public static readonly string OtherFoxRow = $"Q9ABC RR73; Q9XYZ <{OtherFox}> -12";

    public RigTestConfigStore Cfg { get; }
    public IAdifLogWriter Adif { get; } = Substitute.For<IAdifLogWriter>();
    public IWorkedBeforeIndex Worked { get; } = Substitute.For<IWorkedBeforeIndex>();
    public QsoHoundService Hound { get; }
    public QsoAnswererService Answerer { get; }
    public QsoCallerService Caller { get; }
    public QsoControllerRouter Router { get; }
    public RigLog<QsoHoundService> Log { get; }
    public RigCapturingLogger<QsoControllerRouter> RouterLog { get; } = new();
    protected override object Service => Hound;
    public override IReadOnlyList<(DateTimeOffset At, string Message)> Tx => Log.Tx;
    public override IReadOnlyList<string> LogLines => Log.Lines;

    public IReadOnlyList<QsoRecord> Logged
        => Adif.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IAdifLogWriter.AppendQsoAsync))
               .Select(c => (QsoRecord)c.GetArguments()[0]!).ToList();

    /// <summary>How many "the engagement ... ended" decisions the router has logged: the positive condition for "it did not switch off".</summary>
    public int EndDecisions => RouterLog.Entries.Count(e => e.Message.Contains("ended ("));

    private HoundUiRig(TxRole role, int offsetHz, bool confirmation, TimeSpan watchdog, double dialMHz, IWorkedBeforeIndex? index)
    {
        Log = new RigLog<QsoHoundService>(() => Clock.Now);
        Cfg = new RigTestConfigStore(new AppConfig() with
        {
            Tx = new TxConfig
            {
                Callsign = Ours, Grid = Grid, Role = role, TxAudioOffsetHz = offsetHz, QsoConfirmation = confirmation,
                RetryCount = 0, WatchdogMinutes = 4,
            },
            DecodeLog = new DecodeLogConfig { DialFrequencyMHz = dialMHz },
        });
        Adif.AppendQsoAsync(Arg.Any<QsoRecord>()).Returns(Task.CompletedTask);
        Worked.Resolve(Arg.Any<string>(), Arg.Any<string?>()).Returns(WorkedBeforeInfo.None);
        Answerer = new QsoAnswererService(ObservedDecodeChannel.Create().Reader, Cfg, Ptt, Bus, Adif, new AudioOffsetEventBus(),
            NullLoggerFor<QsoAnswererService>(), watchdogDurationOverride: TimeSpan.FromMinutes(4), timeProvider: Clock);
        Caller = new QsoCallerService(ObservedDecodeChannel.Create().Reader, Cfg, Ptt, Bus, Adif, new AudioOffsetEventBus(),
            NullLoggerFor<QsoCallerService>(), watchdogDurationOverride: TimeSpan.FromMinutes(4), timeProvider: Clock);
        Hound = new QsoHoundService(Channel.Reader, Cfg, Ptt, Bus, Adif, Log, Clock, watchdog,
            catState: null, engagementValidator: null, workedBefore: index ?? Worked);
        Router = new QsoControllerRouter(Answerer, Caller, Cfg, Bus, RouterLog, Hound);
    }

    private static ILogger<T> NullLoggerFor<T>() => Microsoft.Extensions.Logging.Abstractions.NullLogger<T>.Instance;

    public static async Task<HoundUiRig> CreateAsync(
        TxRole role = TxRole.Answerer, int offsetHz = 1500, bool confirmation = false, TimeSpan? watchdog = null,
        double dialMHz = DialMHz, IWorkedBeforeIndex? index = null)
    {
        var rig = new HoundUiRig(role, offsetHz, confirmation, watchdog ?? TimeSpan.FromMinutes(5), dialMHz, index);
        await rig.Hound.StartAsync(rig.Stop.Token);
        return rig;
    }

    /// <summary>A pick of a decode of cycle 0, one second into the slot after it (ours), through the router.</summary>
    public async Task<HoundEngageResult> PickAsync(string message, bool houndPick, bool confirmed = false, bool waitForFirstCall = true)
    {
        Clock.Now = Cy.Batch1Time(0);
        var before = Tx.Count;
        var result = await Router.PickAsync(message, Cy.At(0), confirmed, houndPick);
        if (result.Accepted && waitForFirstCall)
            await Poll.UntilAsync(() => Tx.Count == before + 1 && Hound.State == QsoState.WaitReport,
                timeoutMessage: () => "the first call was never sent");
        return result;
    }

    public Task WaitHoundModeAsync(bool on)
        => Poll.UntilAsync(() => Router.IsHoundMode == on, timeoutMessage: () => $"Hound mode did not become {(on ? "on" : "off")}");

    public Task WaitDecisionsAsync(int count)
        => Poll.UntilAsync(() => EndDecisions >= count, timeoutMessage: () => "the router never decided about the end of the engagement");

    public Task WaitIdleAsync() => Poll.WaitForEqualAsync(() => Hound.State, QsoState.Idle);

    public Task FoxReportsAsync(int cycle = 2, string fox = Fox)
        => Batch1Async(cycle, Make($"Q9ABC RR73; {Ours} <{fox}> -12", -7, 360));

    /// <summary>Reaches the report phase: the Fox has reported and we have answered.</summary>
    public async Task ReachReportPhaseAsync()
    {
        await FoxReportsAsync();
        await Batch1Async(3);
    }

    public Task FoxSignsOffAsync(int cycle = 4, string text = "")
        => Batch1Async(cycle, Make(text.Length > 0 ? text : $"{Ours} {Fox} RR73"));

    public void AssertBackToConfiguredRole(QsoRole expected)
    {
        Router.IsHoundMode.Should().BeFalse();
        Router.IsClickStarted.Should().BeFalse();
        Router.Role.Should().Be(expected);
        Answerer.IsActive.Should().Be(expected == QsoRole.Answerer);
        Caller.IsActive.Should().Be(expected == QsoRole.Caller);
        Cfg.Current.Tx!.AutoAnswer.Should().BeFalse("the switch leaves TX disarmed");
    }

    public override async ValueTask DisposeAsync()
    {
        await Stop.CancelAsync();
        await Hound.StopAsync(CancellationToken.None);
        await Ptt.DisposeAsync();
        Stop.Dispose();
    }
}

[Trait("Category", "Unit")]
public sealed class HoundUiRouterTests
{
    private const string Ours = QsoRigBase.Ours, Fox = HoundUiRig.Fox, OtherFox = HoundUiRig.OtherFox;
    private static string FoxRow => HoundUiRig.FoxRow;
    private static string OtherFoxRow => HoundUiRig.OtherFoxRow;

    private static WorkedBeforeInfo WorkedOn(WorkedBeforeState contact)
        => WorkedBeforeInfo.None with { Contact = contact };

    // ═══ FR-161: a click starts Hound mode and the engagement ════════════════════════════════════════════════

    [Theory(DisplayName = "FR-161: scenario Click, then the QSO is logged - an accepted click turns Hound mode on, started by a click, and calls the Fox")]
    [InlineData(TxRole.Answerer)]
    [InlineData(TxRole.Caller)]
    public async Task Click_AcceptedStartsHoundMode(TxRole configured)
    {
        await using var rig = await HoundUiRig.CreateAsync(configured);

        var result = await rig.PickAsync(FoxRow, houndPick: true);

        result.Accepted.Should().BeTrue();
        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.IsClickStarted.Should().BeTrue();
        rig.Router.Role.Should().Be(QsoRole.Hound);
        rig.Router.Partner.Should().Be(Fox);
        rig.Answerer.IsActive.Should().BeFalse();
        rig.Caller.IsActive.Should().BeFalse();
        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33");
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse("a Hound engagement never saves tx.autoAnswer (FR-158)");
    }

    [Theory(DisplayName = "FR-161: scenario Refused click - a refused pick leaves Hound mode off and the configured role unchanged")]
    [InlineData(TxRole.Answerer, 700, "offset-below-1000-hz")]
    [InlineData(TxRole.Caller, 700, "offset-below-1000-hz")]
    [InlineData(TxRole.Answerer, 3100, "offset-above-3000-hz")]
    public async Task Click_RefusedLeavesTheModeOff(TxRole configured, int offsetHz, string reason)
    {
        await using var rig = await HoundUiRig.CreateAsync(configured, offsetHz);

        var result = await rig.PickAsync(FoxRow, houndPick: true);

        result.Accepted.Should().BeFalse();
        result.Reason.Should().Be(reason);
        rig.Tx.Should().BeEmpty();
        rig.Router.IsHoundMode.Should().BeFalse();
        rig.Router.Role.Should().Be(configured == TxRole.Caller ? QsoRole.Caller : QsoRole.Answerer);
        rig.Answerer.IsActive.Should().Be(configured == TxRole.Answerer);
        rig.Caller.IsActive.Should().Be(configured == TxRole.Caller);
    }

    [Fact(DisplayName = "FR-161: a Fox row that names no callable Fox is refused with Hound mode left off")]
    public async Task Click_UnresolvedFoxIsRefused()
    {
        await using var rig = await HoundUiRig.CreateAsync();

        var result = await rig.PickAsync($"Q9ABC RR73; {Ours} <...> -12", houndPick: true);

        result.Reason.Should().Be("fox-not-identified");
        rig.Router.IsHoundMode.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-161/FR-163: a click that needs confirmation leaves Hound mode off; the confirmed retry (with houndPick) starts it")]
    public async Task Click_NeedsConfirmation_ThenConfirmedRetryStartsIt()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        rig.Worked.Resolve(Fox, Arg.Any<string?>()).Returns(WorkedOn(WorkedBeforeState.ThisBand));

        var first = await rig.PickAsync(FoxRow, houndPick: true);

        first.Accepted.Should().BeFalse();
        first.RequiresConfirmation.Should().BeTrue();
        first.Reason.Should().Contain("already in your log on this band");
        rig.Router.IsHoundMode.Should().BeFalse();
        rig.Router.Role.Should().Be(QsoRole.Answerer);
        rig.Tx.Should().BeEmpty();

        var retry = await rig.PickAsync(FoxRow, houndPick: true, confirmed: true);

        retry.Accepted.Should().BeTrue();
        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.IsClickStarted.Should().BeTrue();
        rig.Router.Partner.Should().Be(Fox);
    }

    [Fact(DisplayName = "FR-161: without houndPick, a pick while Hound mode is off is not a Hound pick")]
    public async Task NoHoundPick_ModeOff_IsRefused()
    {
        await using var rig = await HoundUiRig.CreateAsync();

        (await rig.PickAsync(FoxRow, houndPick: false)).Reason.Should().Be("hound-mode-off");
        rig.Router.IsHoundMode.Should().BeFalse();
    }

    // ═══ The switch-off table (design D2) ════════════════════════════════════════════════════════════════════

    public enum End { Completed, NoAnswer, ReportsExhausted, Abort, Watchdog }

    private static async Task<HoundUiRig> RigFor(End end, TxRole role = TxRole.Answerer)
        => await HoundUiRig.CreateAsync(role, watchdog: end == End.Watchdog ? TimeSpan.FromMilliseconds(250) : null);

    private static async Task EndEngagementAsync(HoundUiRig rig, End end)
    {
        switch (end)
        {
            case End.Completed:
                await rig.ReachReportPhaseAsync();
                await rig.FoxSignsOffAsync();
                break;
            case End.NoAnswer:
                for (var n = 1; n <= 9; n++) await rig.Batch1Async(n);
                break;
            case End.ReportsExhausted:
                await rig.ReachReportPhaseAsync();
                for (var n = 4; n <= 9; n++) await rig.Batch1Async(n);
                break;
            case End.Abort:
                await rig.Router.AbortAsync();
                break;
            case End.Watchdog:
                break;   // the 250 ms watchdog of the rig fires by itself
        }
    }

    [Theory(DisplayName = "FR-161: D2 table, click-started - the mode switches off after EVERY end, back to the configured role with TX disarmed")]
    [InlineData(End.Completed, TxRole.Answerer)]
    [InlineData(End.NoAnswer, TxRole.Answerer)]
    [InlineData(End.ReportsExhausted, TxRole.Answerer)]
    [InlineData(End.Abort, TxRole.Answerer)]
    [InlineData(End.Watchdog, TxRole.Answerer)]
    [InlineData(End.Completed, TxRole.Caller)]
    [InlineData(End.NoAnswer, TxRole.Caller)]
    public async Task ClickStarted_SwitchesOffAfterEveryEnd(End end, TxRole configured)
    {
        await using var rig = await RigFor(end, configured);
        (await rig.PickAsync(FoxRow, houndPick: true, waitForFirstCall: end != End.Watchdog)).Accepted.Should().BeTrue();

        await EndEngagementAsync(rig, end);

        await rig.WaitHoundModeAsync(false);
        rig.AssertBackToConfiguredRole(configured == TxRole.Caller ? QsoRole.Caller : QsoRole.Answerer);
        rig.Hound.State.Should().Be(QsoState.Idle);
    }

    [Theory(DisplayName = "FR-161: D2 table, ticked by hand - the mode switches off only after a COMPLETED QSO")]
    [InlineData(End.Completed, true)]
    [InlineData(End.NoAnswer, false)]
    [InlineData(End.ReportsExhausted, false)]
    [InlineData(End.Abort, false)]
    [InlineData(End.Watchdog, false)]
    public async Task Manual_SwitchesOffOnlyAfterACompletedQso(End end, bool switchesOff)
    {
        await using var rig = await RigFor(end);
        (await rig.Router.SetHoundModeAsync(true)).Should().BeTrue();
        (await rig.PickAsync($"CQ {Fox} JO11", houndPick: false, waitForFirstCall: end != End.Watchdog)).Accepted.Should().BeTrue();
        rig.Router.IsClickStarted.Should().BeFalse();

        await EndEngagementAsync(rig, end);

        await rig.WaitDecisionsAsync(1);   // the router has decided: positive condition for "it stayed on"
        if (switchesOff)
        {
            await rig.WaitHoundModeAsync(false);
            rig.AssertBackToConfiguredRole(QsoRole.Answerer);
        }
        else
        {
            rig.Router.IsHoundMode.Should().BeTrue();
            rig.Router.Role.Should().Be(QsoRole.Hound);
            rig.RouterLog.Entries.Should().Contain(e => e.Message.Contains("switched on by hand and stays on"));
        }
    }

    [Fact(DisplayName = "FR-161: scenario Manual mode, QSO complete - with QSO confirmation on the mode is off at once, before the review is saved or discarded")]
    public async Task Manual_CompletionWithConfirmation_SwitchesOffBeforeTheReview()
    {
        await using var rig = await HoundUiRig.CreateAsync(confirmation: true);
        await rig.Router.SetHoundModeAsync(true);
        await rig.PickAsync($"CQ {Fox} JO11", houndPick: false);

        await rig.ReachReportPhaseAsync();
        await rig.FoxSignsOffAsync();

        await rig.WaitHoundModeAsync(false);
        rig.Bus.Received(1).PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        rig.Logged.Should().BeEmpty("the record waits in the review dialog; the mode did not");
        rig.AssertBackToConfiguredRole(QsoRole.Answerer);
    }

    [Fact(DisplayName = "FR-161: a completion that writes no second record (already logged) also switches Hound mode off")]
    public async Task Completion_AlreadyLogged_SwitchesOff()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        rig.Hound.Register.RecordLogged(Fox, rig.Hound.Register.BandOf(HoundUiRig.DialMHz));
        await rig.Router.SetHoundModeAsync(true);
        await rig.PickAsync($"CQ {Fox} JO11", houndPick: false);

        await rig.ReachReportPhaseAsync();
        await rig.FoxSignsOffAsync();

        await rig.WaitHoundModeAsync(false);
        rig.Logged.Should().BeEmpty("no second record");
        rig.LogLines.Should().Contain(l => l.Contains("already logged"));
        rig.AssertBackToConfiguredRole(QsoRole.Answerer);
    }

    [Fact(DisplayName = "FR-161: scenario The Fox repeats its RR73 - after a completed QSO nothing is transmitted or logged and Hound mode stays off")]
    public async Task FoxRepeatsRr73_NothingHappens()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);
        await rig.ReachReportPhaseAsync();
        await rig.FoxSignsOffAsync();
        await rig.WaitHoundModeAsync(false);
        var tx = rig.Tx.Count;

        await rig.FoxSignsOffAsync(cycle: 6, text: $"{Ours} RR73; Q9ABC <{Fox}> -09");
        await rig.FoxSignsOffAsync(cycle: 8);

        rig.Tx.Should().HaveCount(tx);
        rig.Logged.Should().ContainSingle();
        rig.Router.IsHoundMode.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-161: the checkbox clears the click-started mark: ticking while click-started makes the mode manual, which then survives a failed engagement")]
    public async Task Ticking_MakesAClickStartedModeManual()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);
        rig.Router.IsClickStarted.Should().BeTrue();

        (await rig.Router.SetHoundModeAsync(true)).Should().BeTrue();

        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.IsClickStarted.Should().BeFalse();

        await rig.Router.AbortAsync();
        await rig.WaitDecisionsAsync(1);
        rig.Router.IsHoundMode.Should().BeTrue("a manual mode stays on after an abort");
    }

    [Fact(DisplayName = "FR-161: unticking switches a click-started mode off, as before")]
    public async Task Unticking_SwitchesOff()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);

        (await rig.Router.SetHoundModeAsync(false)).Should().BeTrue();

        rig.AssertBackToConfiguredRole(QsoRole.Answerer);
        rig.Hound.State.Should().Be(QsoState.Idle);
    }

    // ═══ D2.5: the re-pick race ══════════════════════════════════════════════════════════════════════════════

    [Theory(DisplayName = "FR-161: scenario Re-pick - replacing a calling engagement does not switch Hound mode off between the abort and the new start")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RePick_KeepsTheModeOn(bool clickStarted)
    {
        await using var rig = await HoundUiRig.CreateAsync();
        if (clickStarted) await rig.PickAsync(FoxRow, houndPick: true);
        else
        {
            await rig.Router.SetHoundModeAsync(true);
            await rig.PickAsync(FoxRow, houndPick: false);
        }
        var modeChanges = new List<bool>();
        rig.Bus.When(b => b.Publish(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Any<bool>(),
                Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>()))
            .Do(_ => modeChanges.Add(rig.Router.IsHoundMode));

        var result = await rig.PickAsync(OtherFoxRow, houndPick: true, waitForFirstCall: false);
        await rig.WaitDecisionsAsync(1);   // the abort's end has been seen and decided

        result.Accepted.Should().BeTrue();
        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.IsClickStarted.Should().Be(clickStarted, "a re-pick does not change how the mode was started");
        rig.Router.Partner.Should().Be(OtherFox);
        modeChanges.Should().OnlyContain(on => on, "Hound mode was on at every status the re-pick published");
        rig.RouterLog.Entries.Should().Contain(e => e.Message.Contains("replaced by a new pick"));
    }

    // ═══ FR-164 rule M1: after the Fox's report, ask before leaving ══════════════════════════════════════════

    [Theory(DisplayName = "FR-164: M1 - in the report phase another Fox gets the question and the engagement is untouched; confirmed replaces it")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task M1_ReportPhase_AnotherFoxAsksFirst(bool clickStarted)
    {
        await using var rig = await HoundUiRig.CreateAsync();
        if (clickStarted) await rig.PickAsync(FoxRow, houndPick: true);
        else { await rig.Router.SetHoundModeAsync(true); await rig.PickAsync(FoxRow, houndPick: false); }
        await rig.ReachReportPhaseAsync();
        var tx = rig.Tx.Count;

        var asked = await rig.PickAsync(OtherFoxRow, houndPick: true, waitForFirstCall: false);

        asked.Accepted.Should().BeFalse();
        asked.RequiresConfirmation.Should().BeTrue();
        asked.Reason.Should().Be($"{Fox} has sent you its report and its RR73 may still come. Leave this QSO? It will not be in your log.");
        rig.Router.Partner.Should().Be(Fox, "the engagement is untouched");
        rig.Hound.State.Should().Be(QsoState.WaitRr73);
        rig.Tx.Should().HaveCount(tx);

        var confirmed = await rig.PickAsync(OtherFoxRow, houndPick: true, confirmed: true, waitForFirstCall: false);

        confirmed.Accepted.Should().BeTrue();
        await Poll.UntilAsync(() => rig.Router.Partner == OtherFox);
        rig.Router.IsHoundMode.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-164: M1 - cancelled (no retry): the engagement continues and a later RR73 still logs the QSO")]
    public async Task M1_Cancelled_TheQsoStillLogs()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);
        await rig.ReachReportPhaseAsync();
        (await rig.PickAsync(OtherFoxRow, houndPick: true, waitForFirstCall: false)).RequiresConfirmation.Should().BeTrue();

        await rig.FoxSignsOffAsync();

        await rig.WaitHoundModeAsync(false);
        rig.Logged.Should().ContainSingle().Which.PartnerCallsign.Should().Be(Fox);
    }

    [Theory(DisplayName = "FR-164: M1 - the same Fox in the report phase is accepted and changes nothing: no restart, nothing extra keyed")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task M1_SameFox_ChangesNothing(bool clickStarted)
    {
        await using var rig = await HoundUiRig.CreateAsync();
        if (clickStarted) await rig.PickAsync(FoxRow, houndPick: true);
        else { await rig.Router.SetHoundModeAsync(true); await rig.PickAsync(FoxRow, houndPick: false); }
        await rig.ReachReportPhaseAsync();
        var tx = rig.Tx.Count;
        var engagement = rig.Hound.CurrentEngagement;
        var reports = engagement!.ReportsSent;

        var same = await rig.PickAsync($"CQ {Fox} JO11", houndPick: true, waitForFirstCall: false);

        same.Accepted.Should().BeTrue();
        same.RequiresConfirmation.Should().BeFalse();
        rig.Hound.CurrentEngagement.Should().BeSameAs(engagement, "no restart");
        engagement.ReportsSent.Should().Be(reports);
        rig.Tx.Should().HaveCount(tx);
        rig.Hound.State.Should().Be(QsoState.WaitRr73);
    }

    [Fact(DisplayName = "FR-164: M1 - while still calling, another Fox replaces the engagement at once with no question")]
    public async Task M1_Calling_AnotherFoxReplacesAtOnce()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);

        var result = await rig.PickAsync(OtherFoxRow, houndPick: true, waitForFirstCall: false);

        result.Accepted.Should().BeTrue();
        result.RequiresConfirmation.Should().BeFalse();
        await Poll.UntilAsync(() => rig.Router.Partner == OtherFox);
    }

    [Fact(DisplayName = "FR-164: M1 and FR-163 together - one question carries both reasons, and one confirmation covers both")]
    public async Task M1_AndWorked_OneDialogWithBothReasons()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);
        await rig.ReachReportPhaseAsync();
        rig.Worked.Resolve(OtherFox, Arg.Any<string?>()).Returns(WorkedOn(WorkedBeforeState.ThisBand));

        var asked = await rig.PickAsync(OtherFoxRow, houndPick: true, waitForFirstCall: false);

        asked.RequiresConfirmation.Should().BeTrue();
        asked.Reason.Should().Contain("may still come").And.Contain("already in your log on this band");

        (await rig.PickAsync(OtherFoxRow, houndPick: true, confirmed: true, waitForFirstCall: false)).Accepted.Should().BeTrue();
    }

    // ═══ FR-164 rule M2 (provisional): an ordinary row during a click-started call ═══════════════════════════

    [Fact(DisplayName = "FR-164: M2 - an ordinary CQ during a click-started call ends Hound mode and goes on down the normal path")]
    public async Task M2_OrdinaryCq_EndsClickStartedMode()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);

        var result = await rig.PickAsync("CQ Q9XYZ AB12", houndPick: false, waitForFirstCall: false);

        result.FallThrough.Should().BeTrue();
        result.Accepted.Should().BeFalse();
        rig.AssertBackToConfiguredRole(QsoRole.Answerer);
        rig.Hound.State.Should().Be(QsoState.Idle);
    }

    [Fact(DisplayName = "FR-164: M2 - in the report phase the M1 question comes first; cancel changes nothing; confirmed ends Hound mode")]
    public async Task M2_ReportPhase_AsksFirst()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);
        await rig.ReachReportPhaseAsync();

        var asked = await rig.PickAsync("CQ Q9XYZ AB12", houndPick: false, waitForFirstCall: false);

        asked.RequiresConfirmation.Should().BeTrue();
        asked.FallThrough.Should().BeFalse();
        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.Partner.Should().Be(Fox);

        var confirmed = await rig.PickAsync("CQ Q9XYZ AB12", houndPick: false, confirmed: true, waitForFirstCall: false);

        confirmed.FallThrough.Should().BeTrue();
        rig.AssertBackToConfiguredRole(QsoRole.Answerer);
    }

    [Fact(DisplayName = "FR-164: M2 - in a manual Hound mode the same CQ is picked as the Fox (FR-155), as today")]
    public async Task M2_Manual_CqIsPickedAsTheFox()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.Router.SetHoundModeAsync(true);
        await rig.PickAsync(FoxRow, houndPick: false);

        var result = await rig.PickAsync("CQ Q9XYZ AB12", houndPick: false, waitForFirstCall: false);

        result.Accepted.Should().BeTrue();
        result.FallThrough.Should().BeFalse();
        await Poll.UntilAsync(() => rig.Router.Partner == "Q9XYZ");
        rig.Router.IsHoundMode.Should().BeTrue();
    }

    [Fact(DisplayName = "FR-164: M2 - a Fox row (type 0.1) during a click-started call is still a Fox pick, not an ordinary row")]
    public async Task M2_FoxRow_IsStillAFoxPick()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        await rig.PickAsync(FoxRow, houndPick: true);

        var result = await rig.PickAsync(OtherFoxRow, houndPick: false, waitForFirstCall: false);

        result.Accepted.Should().BeTrue();
        result.FallThrough.Should().BeFalse();
        await Poll.UntilAsync(() => rig.Router.Partner == OtherFox);
        rig.Router.IsClickStarted.Should().BeTrue();
    }

    // ═══ FR-163: "already in your log on this band" ══════════════════════════════════════════════════════════

    [Theory(DisplayName = "FR-163: Prepare asks only when the Fox resolves ThisBand: DifferentBand, Never and no index are accepted with no question")]
    [InlineData(WorkedBeforeState.ThisBand, true)]
    [InlineData(WorkedBeforeState.DifferentBand, false)]
    [InlineData(WorkedBeforeState.Never, false)]
    public async Task Worked_OnlyThisBandAsks(WorkedBeforeState contact, bool asks)
    {
        await using var rig = await HoundUiRig.CreateAsync();
        rig.Worked.Resolve(Fox, Arg.Any<string?>()).Returns(WorkedOn(contact));

        var result = rig.Hound.Prepare(FoxRow, Cy.At(0), confirmed: false, out _);

        result.RequiresConfirmation.Should().Be(asks);
        result.Accepted.Should().Be(!asks);
        if (asks) result.Reason.Should().Be($"{Fox} is already in your log on this band. A Fox counts one QSO per band. Call it again?");
    }

    [Fact(DisplayName = "FR-163: a confirmed pick of a worked Fox is accepted")]
    public async Task Worked_ConfirmedIsAccepted()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        rig.Worked.Resolve(Fox, Arg.Any<string?>()).Returns(WorkedOn(WorkedBeforeState.ThisBand));

        rig.Hound.Prepare(FoxRow, Cy.At(0), confirmed: true, out var engagement).Accepted.Should().BeTrue();
        engagement.Should().NotBeNull();
    }

    [Fact(DisplayName = "FR-163: the same question covers a manual pick from the Fox's CQ, a row the page cannot tag")]
    public async Task Worked_ManualPickFromACqAsksToo()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        rig.Worked.Resolve(Fox, Arg.Any<string?>()).Returns(WorkedOn(WorkedBeforeState.ThisBand));
        await rig.Router.SetHoundModeAsync(true);

        var asked = await rig.PickAsync($"CQ {Fox} JO11", houndPick: false);

        asked.RequiresConfirmation.Should().BeTrue();
        asked.Reason.Should().Contain("already in your log on this band");
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-163: no worked-before index means no question")]
    public async Task Worked_NoIndex_NoQuestion()
    {
        await using var rig = await HoundUiRig.CreateAsync();
        var bare = new QsoHoundService(ObservedDecodeChannel.Create().Reader, rig.Cfg, rig.Ptt, rig.Bus, rig.Adif,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<QsoHoundService>.Instance);

        bare.Prepare(FoxRow, Cy.At(0), confirmed: false, out _).Accepted.Should().BeTrue();
    }

    [Theory(DisplayName = "FR-163: the band Prepare asks the index about is the band a logged QSO is registered under (14.074 MHz is 20 m)")]
    [InlineData(14.074, "20m")]
    [InlineData(7.074, "40m")]
    public async Task Worked_BandPin(double dialMHz, string band)
    {
        var spy = new SpyIndex();
        await using var rig = await HoundUiRig.CreateAsync(dialMHz: dialMHz, index: spy);

        rig.Hound.Prepare(FoxRow, Cy.At(0), confirmed: false, out _);

        AdifLogWriter.DeriveBand(dialMHz).Should().Be(band);
        spy.Bands.Should().Equal(band);
    }

    [Fact(DisplayName = "FR-163: a QSO registered under the band AdifLogWriter derives from 14.074 MHz is found by the question at the same dial frequency")]
    public async Task Worked_RegisteredQsoIsFound()
    {
        var spy = new SpyIndex();
        spy.Register(Fox, AdifLogWriter.DeriveBand(14.074));
        await using var rig = await HoundUiRig.CreateAsync(dialMHz: 14.074, index: spy);

        rig.Hound.Prepare(FoxRow, Cy.At(0), confirmed: false, out _).RequiresConfirmation.Should().BeTrue();
    }

    private sealed class SpyIndex : IWorkedBeforeIndex
    {
        private readonly HashSet<(string, string?)> _worked = [];
        public List<string?> Bands { get; } = [];
        public Task LoadAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public void Register(string callsign, string? band) => _worked.Add((callsign.ToUpperInvariant(), band));
        public WorkedBeforeInfo Resolve(string callsignToken, string? currentBand)
        {
            Bands.Add(currentBand);
            return _worked.Contains((callsignToken.ToUpperInvariant(), currentBand))
                ? WorkedBeforeInfo.None with { Contact = WorkedBeforeState.ThisBand }
                : WorkedBeforeInfo.None;
        }
    }

    // ═══ FR-162: the stored setting ══════════════════════════════════════════════════════════════════════════

    [Fact(DisplayName = "FR-162: tx.showHoundSwitch defaults to false, a stored value is read back, and a file without the key loads as false")]
    public async Task ShowHoundSwitch_DefaultsToFalseAndRoundTrips()
    {
        new TxConfig().ShowHoundSwitch.Should().BeFalse();

        var dir  = Path.Combine(Path.GetTempPath(), "owsfz-houndswitch-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "app.json");
        try
        {
            Directory.CreateDirectory(dir);
            var first = new JsonConfigStore(path);
            first.Current.Tx?.ShowHoundSwitch.Should().NotBe(true);
            await first.SaveAsync(first.Current with { Tx = new TxConfig { ShowHoundSwitch = true, Callsign = Ours } });

            new JsonConfigStore(path).Current.Tx!.ShowHoundSwitch.Should().BeTrue();

            await File.WriteAllTextAsync(path, """{"tx":{"callsign":"Q1OFZ"}}""");
            new JsonConfigStore(path).Current.Tx!.ShowHoundSwitch.Should().BeFalse("a missing key loads as off");
        }
        finally
        {
            try { Directory.Delete(dir, recursive: true); } catch { /* best-effort */ }
        }
    }
}
