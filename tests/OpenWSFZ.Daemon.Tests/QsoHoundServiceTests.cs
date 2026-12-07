using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

// FR-154 to FR-158 (#225 phase 3): working a DXpedition Fox as a Hound, driven by a scripted Fox. NFR-021: Q-prefix calls only.
// Our call is Q1OFZ and the Fox is Q3FOX, as in the spec's scenarios. Cycle n starts at T0 + 15 s x n; the Fox sends in the
// even (A) cycles, so our transmissions go out in the odd (B) slots. No delays: every wait is on a processed batch or a state.

/// <summary>A <see cref="QsoHoundService"/> with a manual clock, a recording PTT and a substitute ADIF log.</summary>
internal sealed class HoundRig : QsoRigBase
{
    public const string Fox = "Q3FOX";
    public const double DialMHz = 14.090;

    private static readonly Regex TxFreq = new("TX → \"[^\"]*\" at (?<f>-?\\d+) Hz", RegexOptions.Compiled);

    public RigTestConfigStore Cfg { get; }
    public IAdifLogWriter Adif { get; } = Substitute.For<IAdifLogWriter>();
    public QsoHoundService Sut { get; }
    public RigLog<QsoHoundService> Log { get; }
    protected override object Service => Sut;
    public override IReadOnlyList<(DateTimeOffset At, string Message)> Tx => Log.Tx;
    public override IReadOnlyList<string> LogLines => Log.Lines;

    public IReadOnlyList<int> TxFrequencies
        => LogLines.Select(l => TxFreq.Match(l)).Where(m => m.Success).Select(m => int.Parse(m.Groups["f"].Value)).ToList();

    public IReadOnlyList<QsoRecord> Logged
        => Adif.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IAdifLogWriter.AppendQsoAsync))
               .Select(c => (QsoRecord)c.GetArguments()[0]!).ToList();

    /// <summary>The abort reasons the service has broadcast, in order.</summary>
    public IReadOnlyList<string> EndReasons
        => Bus.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ITxEventBus.Publish))
              .Select(c => (string?)c.GetArguments()[4]).Where(r => r is not null).Select(r => r!).ToList();

    private HoundRig(int offsetHz, bool confirmation, string callsign, TimeSpan watchdog)
    {
        Log = new RigLog<QsoHoundService>(() => Clock.Now);
        Cfg = new RigTestConfigStore(new AppConfig() with
        {
            Tx = new TxConfig
            {
                Callsign = callsign, Grid = Grid, TxAudioOffsetHz = offsetHz, QsoConfirmation = confirmation,
                RetryCount = 0, WatchdogMinutes = 4,
            },
            DecodeLog = new DecodeLogConfig { DialFrequencyMHz = DialMHz },
        });
        Adif.AppendQsoAsync(Arg.Any<QsoRecord>()).Returns(Task.CompletedTask);
        Sut = new QsoHoundService(Channel.Reader, Cfg, Ptt, Bus, Adif, Log, Clock, watchdog);
    }

    public static async Task<HoundRig> CreateAsync(
        int offsetHz = 1500, bool confirmation = false, string callsign = Ours, TimeSpan? watchdog = null)
    {
        var rig = new HoundRig(offsetHz, confirmation, callsign, watchdog ?? TimeSpan.FromMinutes(5));
        await rig.Sut.StartAsync(rig.Stop.Token);
        return rig;
    }

    /// <summary>The operator picks a decode of cycle 0, one second into the slot after it (ours).</summary>
    public async Task<HoundEngageResult> PickAsync(string message = $"CQ {Fox} JO11")
    {
        Clock.Now = Cy.Batch1Time(0);
        var result = Sut.Prepare(message, Cy.At(0), confirmed: false, out var engagement);
        if (!result.Accepted) return result;

        var before = Tx.Count;
        Sut.Start(engagement!).Should().BeTrue();
        await Poll.UntilAsync(() => Tx.Count == before + 1 && Sut.State == QsoState.WaitReport,
            timeoutMessage: () => "the first call was never sent");
        return result;
    }

    public async Task WaitIdleAsync()
        => await Poll.WaitForEqualAsync(() => Sut.State, QsoState.Idle);

    /// <summary>The Fox reports to us at <paramref name="freqHz"/> in the combined message, in cycle 2; we answer in slot 3.</summary>
    public Task FoxReportsAsync(int cycle = 2, int freqHz = 360, int snr = -7)
        => Batch1Async(cycle, Make($"Q9ABC RR73; {Ours} <{Fox}> -12", snr, freqHz));

    public override async ValueTask DisposeAsync()
    {
        await Stop.CancelAsync();
        await Sut.StopAsync(CancellationToken.None);
        await Ptt.DisposeAsync();
        Stop.Dispose();
    }
}

[Trait("Category", "Unit")]
public sealed class QsoHoundServiceTests
{
    private const string Ours = QsoRigBase.Ours, Fox = HoundRig.Fox;

    private static DecodeResult D(string message, int snr = -7, int freqHz = 360) => QsoRigBase.Make(message, snr, freqHz);

    // ── FR-154: off by default, and nothing without an engagement ────────────

    [Fact(DisplayName = "FR-154: with no engagement, DXpedition messages naming us are neither answered nor logged")]
    public async Task NoEngagement_NothingIsSentOrLogged()
    {
        await using var rig = await HoundRig.CreateAsync();

        await rig.Batch1Async(0, D($"Q9ABC RR73; {Ours} <{Fox}> -12"), D($"{Ours} RR73; Q9ABC <{Fox}> -09"), D($"{Ours} {Fox} -12"));

        rig.Tx.Should().BeEmpty();
        rig.Logged.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.Idle);
    }

    // ── FR-155: the pick and the call ────────────────────────────────────────

    [Theory(DisplayName = "FR-155: the Fox is taken from its CQ, a standard message it sends, or the third field of a DXpedition message")]
    [InlineData("CQ Q3FOX JO11", "Q3FOX")]
    [InlineData("CQ DX Q3FOX JO11", "Q3FOX")]
    [InlineData("Q9ABC Q3FOX -12", "Q3FOX")]
    [InlineData("Q9ABC Q3FOX RR73", "Q3FOX")]
    [InlineData("Q9ABC RR73; Q8XYZ <Q3FOX> -12", "Q3FOX")]
    [InlineData("CQ QK1/Q3FOX", "QK1/Q3FOX")]
    [InlineData("Q9ABC RR73; Q8XYZ <QK1/Q3FOX> -12", "QK1/Q3FOX")]
    public void Pick_IdentifiesTheFox(string message, string expected)
    {
        QsoHoundService.TryIdentifyFox(message, Ours, out var fox, out _).Should().BeTrue();
        fox.Should().Be(expected);
    }

    [Theory(DisplayName = "FR-155: a decode that names no callable Fox is refused")]
    [InlineData("Q9ABC RR73; Q8XYZ <...> -12")]
    [InlineData("CQ Q1OFZ JO33")]
    [InlineData("Q9ABC Q1OFZ -12")]
    [InlineData("HELLO WORLD")]
    [InlineData("TU; Q9ABC Q3FOX 579 MA")]
    [InlineData("")]
    public async Task Pick_NoFox_IsRefused(string message)
    {
        await using var rig = await HoundRig.CreateAsync();

        var result = await rig.PickAsync(message);

        result.Reason.Should().Be("fox-not-identified");
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-155: the call is '<Fox base> <our call> <grid>' at the operator's offset, in the period opposite the Fox")]
    public async Task Pick_CallsAtOperatorOffsetInOppositePeriod()
    {
        await using var rig = await HoundRig.CreateAsync(offsetHz: 1850);

        await rig.PickAsync();

        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33");
        rig.TxFrequencies.Should().Equal(1850);
        rig.Tx[0].At.Should().Be(Cy.At(1).AddSeconds(1), "cycle 1 is the period opposite the Fox's");
        rig.Sut.SessionArmed.Should().BeTrue("the engagement arms TX");
    }

    [Fact(DisplayName = "FR-155: picked during the Fox's period, the first call waits for the start of our slot")]
    public async Task Pick_DuringFoxPeriod_WaitsForOurSlot()
    {
        await using var rig = await HoundRig.CreateAsync();
        rig.Clock.Now = Cy.At(2).AddSeconds(5);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement).Accepted.Should().BeTrue();

        rig.Sut.Start(engagement!);
        await rig.FeedAsync(Cy.At(2).AddSeconds(6), new DecodeBatch(Cy.At(1), []));
        rig.Tx.Should().BeEmpty("the Fox is transmitting now");

        rig.Clock.FireDueTimers(Cy.At(3));

        await Poll.UntilAsync(() => rig.Tx.Count == 1);
        rig.Tx[0].At.Should().Be(Cy.At(3));
    }

    [Fact(DisplayName = "FR-155: scenario Fox works others - the Hound keeps calling, once per own period")]
    public async Task FoxWorksOthers_KeepsCalling()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        await rig.Batch1Async(1);
        await rig.Batch1Async(2, D($"Q9ABC {Fox} -05"), D($"Q8XYZ RR73; Q7DEF <{Fox}> -02"), D($"Q9ABC {Fox} RR73"));
        await rig.Batch1Async(3);
        await rig.Batch1Async(4, D($"CQ {Fox} JO11"));

        rig.TxMessages.Should().Equal(Enumerable.Repeat($"{Fox} {Ours} JO33", 3));
        rig.Sut.State.Should().Be(QsoState.WaitReport);
        rig.Sut.Partner.Should().Be(Fox);
    }

    [Theory(DisplayName = "FR-155: scenario Offset too low - the pick is refused with the reason and nothing is transmitted")]
    [InlineData(700, "offset-below-1000-hz")]
    [InlineData(999, "offset-below-1000-hz")]
    [InlineData(3001, "offset-above-3000-hz")]
    public async Task OffsetOutOfRange_IsRefused(int offsetHz, string reason)
    {
        await using var rig = await HoundRig.CreateAsync(offsetHz: offsetHz);

        var result = await rig.PickAsync();

        result.Should().Be(new HoundEngageResult(false, reason));
        rig.Tx.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.Idle);
    }

    [Theory(DisplayName = "FR-155: the pick is refused when our own call is not a standard call")]
    [InlineData("Q1OFZ/P")]
    [InlineData("QK1/Q1OFZ")]
    public async Task OwnCallNotStandard_IsRefused(string callsign)
    {
        await using var rig = await HoundRig.CreateAsync(callsign: callsign);

        (await rig.PickAsync()).Reason.Should().Be("own-call-not-standard");
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-155: scenario No answer - 4 calls, the Fox's period after the fourth is heard, then the engagement ends")]
    public async Task NoAnswer_EndsAfterFourCalls()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        for (var n = 1; n <= 8; n++) await rig.Batch1Async(n);

        rig.Tx.Should().HaveCount(4);
        rig.Sut.State.Should().Be(QsoState.WaitReport, "the Fox's period after the fourth call is still being heard");

        await rig.Batch1Async(9);
        await rig.WaitIdleAsync();
        rig.EndReasons.Should().Equal($"No answer from {Fox} after 4 calls");
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();

        await rig.Batch1Async(10, D($"{Ours} {Fox} -12"));
        rig.Tx.Should().HaveCount(4, "nothing further is transmitted");
        rig.Logged.Should().BeEmpty();
    }

    // ── FR-156: the report ───────────────────────────────────────────────────

    [Fact(DisplayName = "FR-156: scenario Report in the combined message - 'Q3FOX Q1OFZ R-07' is sent at 360 Hz, and the saved offset is not touched")]
    public async Task CombinedReport_AnsweredOnTheFoxFrequency()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.Batch1Async(1);

        await rig.FoxReportsAsync(snr: -7, freqHz: 360);

        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33", $"{Fox} {Ours} R-07");
        rig.TxFrequencies.Should().Equal(1500, 360);
        rig.Sut.State.Should().Be(QsoState.WaitRr73);
        rig.Cfg.Current.Tx!.TxAudioOffsetHz.Should().Be(1500);
    }

    [Theory(DisplayName = "FR-156: a report is taken from a standard message and from a combined message with an unresolved hash")]
    [InlineData("Q1OFZ Q3FOX -12")]
    [InlineData("<Q1OFZ> Q3FOX +03")]
    [InlineData("Q9ABC RR73; Q1OFZ <...> -12")]
    public async Task OtherReportForms_AreAnswered(string message)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        await rig.Batch1Async(2, D(message, snr: 4, freqHz: 450));

        rig.TxMessages.Last().Should().Be($"{Fox} {Ours} R+04");
        rig.TxFrequencies.Last().Should().Be(450);
    }

    [Theory(DisplayName = "FR-156: scenario Another Fox's hash - and any other message that is not a report from the Fox to us - is ignored")]
    [InlineData("Q9ABC RR73; Q1OFZ <Q4OTH> -12")]
    [InlineData("Q1OFZ Q4OTH -12")]
    [InlineData("Q9ABC RR73; Q8XYZ <Q3FOX> -12")]
    [InlineData("Q1OFZ Q3FOX R-12")]
    [InlineData("Q1OFZ Q3FOX JO11")]
    public async Task NotAReportToUs_IsIgnored(string message)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        await rig.Batch1Async(2, D(message));

        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33", $"{Fox} {Ours} JO33");
        rig.Sut.State.Should().Be(QsoState.WaitReport);
    }

    [Fact(DisplayName = "FR-156: a report in our own period is ignored")]
    public async Task ReportInOurPeriod_IsIgnored()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        await rig.Batch1Async(1, D($"{Ours} {Fox} -12"));
        await rig.Batch1Async(2);

        rig.TxMessages.Should().Equal($"{Fox} {Ours} JO33", $"{Fox} {Ours} JO33");
    }

    [Theory(DisplayName = "FR-156: at most 3 reports; a repeat moves 300 Hz (up below 600 Hz, otherwise down); a fresh report does not reset the count; then no log")]
    [InlineData(360, 660)]
    [InlineData(599, 899)]
    [InlineData(600, 300)]
    [InlineData(850, 550)]
    public async Task Reports_ThreeInAll_RepeatsShifted(int foxHz, int repeatHz)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync(freqHz: foxHz);
        await rig.Batch1Async(3);

        await rig.Batch1Async(4);                          // silence: repeat
        await rig.Batch1Async(5);
        await rig.FoxReportsAsync(cycle: 6, freqHz: foxHz); // a fresh report: the count is not reset
        await rig.Batch1Async(7);
        await rig.Batch1Async(8);                          // the period after the third is still heard
        await rig.Batch1Async(9);

        rig.TxMessages.Skip(1).Should().Equal(Enumerable.Repeat($"{Fox} {Ours} R-07", 3));
        rig.TxFrequencies.Skip(1).Should().Equal(foxHz, repeatHz, repeatHz);
        await rig.WaitIdleAsync();
        rig.EndReasons.Should().Equal($"No RR73 from {Fox} after 3 reports");
        rig.Logged.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-156: scenario Late report - after the engagement has ended nothing is transmitted")]
    public async Task ReportAfterTheEnd_IsNotAnswered()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.Sut.AbortAsync();
        await rig.WaitIdleAsync();

        await rig.FoxReportsAsync();
        await rig.FeedAsync(Cy.Batch1Time(4), new DecodeBatch(Cy.At(4), [D($"{Ours} {Fox} -12")], BatchNumber: 2));

        rig.Tx.Should().HaveCount(1);
    }

    [Fact(DisplayName = "FR-156: a report found only in a late batch, after our call has gone out, is answered in the next own period")]
    public async Task LateBatchReport_HeldForTheNextOwnPeriod()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.Batch1Async(2);   // second call, slot 3

        await rig.FeedAsync(Cy.At(3).AddSeconds(2),
            new DecodeBatch(Cy.At(2), [D($"Q9ABC RR73; {Ours} <{Fox}> -12")], BatchNumber: 2));
        rig.Tx.Should().HaveCount(2);

        await rig.Batch1Async(3);
        await rig.Batch1Async(4);

        rig.TxMessages.Last().Should().Be($"{Fox} {Ours} R-07");
        rig.TxFrequencies.Last().Should().Be(360);
        rig.LateLines.Should().ContainSingle().Which.Should().Contain("applied-deferred");
    }

    [Fact(DisplayName = "FR-155/FR-156: a late-batch report in the period after the fourth call is still answered, at once")]
    public async Task LateBatchReport_AfterTheLastCall_IsAnsweredAtOnce()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        for (var n = 1; n <= 8; n++) await rig.Batch1Async(n);
        rig.Tx.Should().HaveCount(4);

        await rig.FeedAsync(Cy.At(9).AddSeconds(2),
            new DecodeBatch(Cy.At(8), [D($"{Ours} {Fox} -12")], BatchNumber: 3));

        rig.TxMessages.Last().Should().Be($"{Fox} {Ours} R-07");
        rig.LateLines.Should().ContainSingle().Which.Should().Contain("applied-immediate");
        await rig.Batch1Async(9);
        rig.Sut.State.Should().Be(QsoState.WaitRr73);
    }

    // ── FR-157: completion ───────────────────────────────────────────────────

    [Theory(DisplayName = "FR-157: scenario Combined sign-off - one ADIF record with the dial frequency and both reports, and nothing is transmitted")]
    [InlineData("Q1OFZ RR73; Q9ABC <...> -09")]
    [InlineData("Q1OFZ RR73; Q9ABC <Q3FOX> -09")]
    [InlineData("Q1OFZ Q3FOX RR73")]
    public async Task SignOff_LogsOnceAndSendsNothing(string signOff)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync();
        await rig.Batch1Async(3);

        await rig.Batch1Async(4, D(signOff), D(signOff));
        await rig.WaitIdleAsync();
        await rig.Batch1Async(6, D(signOff));

        rig.Tx.Should().HaveCount(2, "a Hound sends no 73");
        var record = rig.Logged.Should().ContainSingle().Subject;
        record.PartnerCallsign.Should().Be(Fox);
        record.PartnerGrid.Should().Be("JO11");
        record.RstSent.Should().Be("R-07");
        record.RstRcvd.Should().Be("-12");
        record.OperatorCallsign.Should().Be(Ours);
        record.DialFrequencyMHz.Should().Be(HoundRig.DialMHz);
        rig.LogLines.Should().Contain(l => l.Contains("360 Hz audio"));
        rig.EndReasons.Should().BeEmpty("a completed QSO is not an abort");
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-157: with QSO confirmation on, the record goes to the confirmation dialog and nothing is written directly")]
    public async Task SignOff_WithConfirmation_PublishesReview()
    {
        await using var rig = await HoundRig.CreateAsync(confirmation: true);
        await rig.PickAsync();
        await rig.FoxReportsAsync();
        await rig.Batch1Async(4, D($"{Ours} {Fox} RR73"));
        await rig.WaitIdleAsync();

        rig.Bus.Received(1).PublishQsoReview(Arg.Is<QsoRecord>(r => r.PartnerCallsign == Fox), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        rig.Logged.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-157: an RR73 found only in a late batch completes the QSO")]
    public async Task LateBatchSignOff_Completes()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync();
        await rig.Batch1Async(4);   // repeat of the report

        await rig.FeedAsync(Cy.At(5).AddSeconds(3),
            new DecodeBatch(Cy.At(4), [D($"{Ours} RR73; Q9ABC <{Fox}> -09")], BatchNumber: 2));
        await rig.WaitIdleAsync();

        rig.Logged.Should().ContainSingle();
        rig.Tx.Should().HaveCount(3);
    }

    [Fact(DisplayName = "FR-157: scenario A combined message that reports to us again - not a completion; nothing is logged and the count is not reset")]
    public async Task ReportAgain_IsNotACompletion()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync();
        await rig.Batch1Async(3);

        await rig.FoxReportsAsync(cycle: 4);

        rig.Logged.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.WaitRr73);
        rig.Tx.Should().HaveCount(3, "the second report went out, as the second of three");
        await rig.Batch1Async(6);
        await rig.Batch1Async(8);
        rig.Tx.Should().HaveCount(4, "the third was the last");
    }

    [Theory(DisplayName = "FR-157: scenarios Sign-off outside the Fox's period, and one from another Fox, are ignored")]
    [InlineData(3, "Q1OFZ RR73; Q9ABC <Q3FOX> -09")]
    [InlineData(4, "Q1OFZ RR73; Q9ABC <Q4OTH> -09")]
    [InlineData(4, "Q1OFZ Q4OTH RR73")]
    public async Task SignOffNotFromTheFoxPeriod_IsIgnored(int cycle, string signOff)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync();

        await rig.Batch1Async(cycle, D(signOff));

        rig.Logged.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.WaitRr73);
    }

    [Fact(DisplayName = "FR-157: scenario Sign-off before our report - nothing is logged")]
    public async Task SignOffWhileCalling_LogsNothing()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();

        await rig.Batch1Async(2, D($"{Ours} RR73; Q9ABC <{Fox}> -09"), D($"{Ours} {Fox} RR73"));

        rig.Logged.Should().BeEmpty();
        rig.Sut.State.Should().Be(QsoState.WaitReport);
    }

    [Theory(DisplayName = "FR-156/FR-157: a compound Fox is addressed by its base call, matched by its full call, and logged with it (design D7)")]
    [InlineData("CQ QK1/Q3FOX")]
    [InlineData("Q9ABC Q3FOX -05")]   // picked by base: the full call is learned from the hash field
    public async Task CompoundFox(string pick)
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync(pick);
        rig.TxMessages.Should().Equal($"Q3FOX {Ours} JO33");

        await rig.Batch1Async(2, D($"Q9ABC RR73; {Ours} <QK1/Q3FOX> -12"));
        await rig.Batch1Async(4, D($"{Ours} RR73; Q9ABC <QK1/Q3FOX> -09"));
        await rig.WaitIdleAsync();

        rig.TxMessages.Last().Should().Be($"Q3FOX {Ours} R-07");
        rig.Logged.Should().ContainSingle().Which.PartnerCallsign.Should().Be("QK1/Q3FOX");
    }

    // ── FR-158: the operator can always stop ─────────────────────────────────

    [Fact(DisplayName = "FR-158: scenario Abort - while the report is pending, transmission stops and later Fox messages are ignored")]
    public async Task Abort_WhileReportPending()
    {
        await using var rig = await HoundRig.CreateAsync();
        await rig.PickAsync();
        await rig.FoxReportsAsync();

        await rig.Sut.AbortAsync();
        await rig.WaitIdleAsync();
        await rig.Batch1Async(4, D($"{Ours} RR73; Q9ABC <{Fox}> -09"), D($"{Ours} {Fox} -12"));

        rig.Tx.Should().HaveCount(2);
        rig.Logged.Should().BeEmpty();
        rig.EndReasons.Should().Equal("Operator abort");
        rig.Sut.Partner.Should().BeNull();
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();
        await rig.Ptt.Received().KeyUpAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-158: an abort while keyed cancels the transmission")]
    public async Task Abort_WhileKeyed()
    {
        await using var rig = await HoundRig.CreateAsync();
        var keyed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Ptt.KeyDownAsync(Arg.Any<CancellationToken>()).Returns(ci =>
        {
            keyed.TrySetResult();
            return Task.Delay(Timeout.Infinite, ci.Arg<CancellationToken>());   // on the air until cancelled
        });
        rig.Clock.Now = Cy.Batch1Time(0);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement);
        rig.Sut.Start(engagement!);
        await keyed.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await rig.Sut.AbortAsync();

        await rig.WaitIdleAsync();
        rig.Sut.Keying.Should().BeFalse();
        rig.EndReasons.Should().Equal("Operator abort");
    }

    [Fact(DisplayName = "FR-158: an abort that arrives while the engagement is being started wins: nothing is transmitted")]
    public async Task Abort_DuringStart_Wins()
    {
        await using var rig = await HoundRig.CreateAsync();
        rig.Clock.Now = Cy.Batch1Time(0);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement);
        var abortsBefore = rig.Sut.AbortCount;

        await rig.Sut.AbortAsync();   // finds nothing to abort yet

        rig.Sut.Start(engagement!, abortsBefore).Should().BeFalse();
        rig.Sut.State.Should().Be(QsoState.Idle);
        rig.Sut.Partner.Should().BeNull();
        rig.Tx.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-158: scenario Daemon stops during an engagement - the engagement never saves auto-answer, yet is armed while it runs")]
    public async Task Engagement_NeverSavesAutoAnswer()
    {
        await using var rig = await HoundRig.CreateAsync();
        var saved = new List<bool>();
        rig.Cfg.OnSaved += c => saved.Add(c.Tx!.AutoAnswer);
        rig.Sut.SessionArmed.Should().BeFalse();

        await rig.PickAsync();
        await rig.FoxReportsAsync();
        await rig.Batch1Async(3);

        rig.Sut.SessionArmed.Should().BeTrue();
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse("what a restarted daemon would read");
        saved.Should().NotContain(true);
        rig.Bus.Received().Publish(
            Arg.Is("WaitRr73"), Arg.Is("hound"), Arg.Is<string?>(Fox), Arg.Is(true), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>());
        rig.Bus.DidNotReceive().Publish(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string?>(), Arg.Is(false), Arg.Any<string?>(), Arg.Any<bool>(), Arg.Any<string?>());

        await rig.Sut.AbortAsync();
        await rig.WaitIdleAsync();
        rig.Sut.SessionArmed.Should().BeFalse();
        saved.Should().NotContain(true);
    }

    [Fact(DisplayName = "FR-158: the session watchdog ends a Hound engagement")]
    public async Task Watchdog_EndsTheEngagement()
    {
        await using var rig = await HoundRig.CreateAsync(watchdog: TimeSpan.FromMilliseconds(250));
        rig.Clock.Now = Cy.Batch1Time(0);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement);

        rig.Sut.Start(engagement!);

        await Poll.UntilAsync(() => rig.EndReasons.Count == 1 && rig.Sut.State == QsoState.Idle);
        rig.EndReasons.Should().Equal("Watchdog timeout");
    }

    [Fact(DisplayName = "FR-158: a refused key-down (transmit interlock) ends the engagement with the reason")]
    public async Task TransmitInterlock_EndsTheEngagement()
    {
        await using var rig = await HoundRig.CreateAsync();
        rig.Ptt.KeyDownAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException(new PttRefusedException("transmit-off")));
        rig.Clock.Now = Cy.Batch1Time(0);
        rig.Sut.Prepare($"CQ {Fox} JO11", Cy.At(0), confirmed: false, out var engagement);

        rig.Sut.Start(engagement!);

        await Poll.UntilAsync(() => rig.EndReasons.Count == 1 && rig.Sut.State == QsoState.Idle);
        rig.EndReasons.Should().Equal("Transmit refused: transmit-off");
    }
}

/// <summary>The router owns the Hound switch (FR-154, design D8-3).</summary>
[Trait("Category", "Unit")]
public sealed class QsoHoundRouterTests
{
    private sealed class Rig : IAsyncDisposable
    {
        public RigTestConfigStore Cfg { get; }
        public IPttController Ptt { get; } = Substitute.For<IPttController>();
        public ITxEventBus Bus { get; } = Substitute.For<ITxEventBus>();
        public ObservedDecodeChannel AnswererChannel { get; } = ObservedDecodeChannel.Create();
        public QsoAnswererService Answerer { get; }
        public QsoCallerService Caller { get; }
        public QsoHoundService Hound { get; }
        public QsoControllerRouter Router { get; }
        public RigLog<QsoAnswererService> AnswererLog { get; } = new(() => Cy.T0);

        public Rig(TxRole role = TxRole.Answerer)
        {
            Cfg = new RigTestConfigStore(new AppConfig() with
            {
                Tx = new TxConfig { Callsign = QsoRigBase.Ours, Grid = QsoRigBase.Grid, Role = role, TxAudioOffsetHz = 1500 },
            });
            var adif = Substitute.For<IAdifLogWriter>();
            Answerer = new QsoAnswererService(AnswererChannel.Reader, Cfg, Ptt, Bus, adif, new AudioOffsetEventBus(), AnswererLog);
            Caller = new QsoCallerService(ObservedDecodeChannel.Create().Reader, Cfg, Ptt, Bus, adif, new AudioOffsetEventBus(),
                NullLogger<QsoCallerService>.Instance);
            Hound = new QsoHoundService(ObservedDecodeChannel.Create().Reader, Cfg, Ptt, Bus, adif, NullLogger<QsoHoundService>.Instance);
            Router = new QsoControllerRouter(Answerer, Caller, Cfg, Bus, NullLogger<QsoControllerRouter>.Instance, Hound);
        }

        public Task ArmTxAsync() => Cfg.SaveAsync(Cfg.Current with { Tx = Cfg.Current.Tx! with { AutoAnswer = true } });

        public async ValueTask DisposeAsync()
        {
            await Answerer.StopAsync(CancellationToken.None);
            await Hound.StopAsync(CancellationToken.None);
        }
    }

    [Fact(DisplayName = "FR-154: Hound mode is off at start; switching it on gives the Hound all events and disarms TX")]
    public async Task OffByDefault_ThenOn()
    {
        await using var rig = new Rig();
        rig.Router.IsHoundMode.Should().BeFalse();
        rig.Router.Role.Should().Be(QsoRole.Answerer);
        await rig.ArmTxAsync();

        (await rig.Router.SetHoundModeAsync(true)).Should().BeTrue();

        rig.Router.IsHoundMode.Should().BeTrue();
        rig.Router.Role.Should().Be(QsoRole.Hound);
        rig.Answerer.IsActive.Should().BeFalse();
        rig.Caller.IsActive.Should().BeFalse();
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();
        rig.Bus.Received().Publish("Idle", "hound", null, false, null, false, null);
    }

    [Fact(DisplayName = "FR-154: scenario On, auto-answer enabled - a decoded CQ is not answered")]
    public async Task On_ACqIsNotAnswered()
    {
        await using var rig = new Rig();
        await rig.Answerer.StartAsync(CancellationToken.None);
        await rig.Router.SetHoundModeAsync(true);
        await rig.ArmTxAsync();

        rig.AnswererChannel.Writer.TryWrite(new DecodeBatch(Cy.At(0), [QsoRigBase.Make("CQ Q3FOX JO11")]));
        await Poll.UntilAsync(() => rig.AnswererChannel.IsProcessedThroughLastDequeue);

        rig.AnswererLog.Tx.Should().BeEmpty();
        await rig.Ptt.DidNotReceive().KeyDownAsync(Arg.Any<CancellationToken>());
    }

    [Fact(DisplayName = "FR-154/FR-158: in Hound mode, calling CQ, external replies and Resend last are refused")]
    public async Task On_OtherEntryPointsAreRefused()
    {
        await using var rig = new Rig();
        await rig.Router.SetHoundModeAsync(true);

        await rig.Router.SwitchToCallerAsync();
        await rig.Router.EngageAtAsync("Q3FOX", 900, Cy.At(0), EngagePoint.SendReport, "-12", -7, CancellationToken.None);

        rig.Router.Role.Should().Be(QsoRole.Hound);
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();
        rig.Caller.IsActive.Should().BeFalse();
        (await rig.Router.TryEngageAsync("Q3FOX")).Should().BeFalse();
        (await rig.Router.ResendLastAsync()).Accepted.Should().BeFalse();
    }

    [Theory(DisplayName = "FR-154: switching Hound mode off aborts the engagement and returns to the configured role")]
    [InlineData(TxRole.Answerer, QsoRole.Answerer)]
    [InlineData(TxRole.Caller, QsoRole.Caller)]
    public async Task Off_AbortsAndReturnsToConfiguredRole(TxRole configured, QsoRole expected)
    {
        await using var rig = new Rig(configured);
        await rig.Hound.StartAsync(CancellationToken.None);
        await rig.Router.SetHoundModeAsync(true);
        (await rig.Router.EngageFoxAsync("CQ Q3FOX JO11", Cy.At(0), confirmed: false)).Accepted.Should().BeTrue();
        rig.Router.Partner.Should().Be("Q3FOX");
        ((IQsoController)rig.Router).SessionArmed.Should().BeTrue("the status must say armed");
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();

        (await rig.Router.SetHoundModeAsync(false)).Should().BeTrue();
        ((IQsoController)rig.Router).SessionArmed.Should().BeFalse();

        rig.Hound.State.Should().Be(QsoState.Idle);
        rig.Hound.Partner.Should().BeNull();
        rig.Router.Role.Should().Be(expected);
        rig.Answerer.IsActive.Should().Be(expected == QsoRole.Answerer);
        rig.Caller.IsActive.Should().Be(expected == QsoRole.Caller);
        rig.Cfg.Current.Tx!.AutoAnswer.Should().BeFalse();
        (await rig.Router.EngageFoxAsync("CQ Q3FOX JO11", Cy.At(0), confirmed: false)).Reason.Should().Be("hound-mode-off");
    }

    [Fact(DisplayName = "FR-155: a refused pick leaves the running engagement alone; a new pick replaces it")]
    public async Task RefusedPick_KeepsTheEngagement()
    {
        await using var rig = new Rig();
        await rig.Hound.StartAsync(CancellationToken.None);
        await rig.Router.SetHoundModeAsync(true);
        await rig.Router.EngageFoxAsync("CQ Q3FOX JO11", Cy.At(0), confirmed: false);

        (await rig.Router.EngageFoxAsync("Q9ABC RR73; Q8XYZ <...> -12", Cy.At(0), confirmed: false)).Accepted.Should().BeFalse();
        rig.Router.Partner.Should().Be("Q3FOX");

        (await rig.Router.EngageFoxAsync("CQ Q4OTH JO11", Cy.At(0), confirmed: false)).Accepted.Should().BeTrue();
        rig.Router.Partner.Should().Be("Q4OTH");
    }
}
