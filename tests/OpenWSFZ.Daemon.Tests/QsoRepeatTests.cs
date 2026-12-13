using FluentAssertions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>A settable clock for the register tests.</summary>
internal sealed class ManualClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>
/// The recent-completion register (issues #313 and #314, FR-123): the full-call key (QA amendment C1)
/// and either order of "logged" and "completed" (C2). NFR-021: Q-prefix calls only.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RecentQsoRegisterTests
{
    private static RecentQsoRegister Make(ManualClock clock)
        => new(mhz => mhz > 14 && mhz < 14.4 ? "20m" : mhz > 7 && mhz < 7.3 ? "40m" : null, clock);

    private static readonly DateTimeOffset T0 = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Theory(DisplayName = "FR-123: T5c the register key is the full call: only a trailing /P /M /MM /AM /QRP is removed, a prefix form stays whole")]
    [InlineData("QAB1", "QAB1")]
    [InlineData("qab1", "QAB1")]
    [InlineData("QAB1/P", "QAB1")]
    [InlineData("QAB1/M", "QAB1")]
    [InlineData("QAB1/MM", "QAB1")]
    [InlineData("QAB1/AM", "QAB1")]
    [InlineData("QAB1/QRP", "QAB1")]
    [InlineData("DL/QAB1", "DL/QAB1")]
    [InlineData("DL/QAB1/P", "DL/QAB1")]
    public void KeyCall_FullCall(string call, string expected)
        => RecentQsoRegister.KeyCall(call).Should().Be(expected);

    [Fact(DisplayName = "FR-123: T5c two stations with one prefix are not one station; a trailing /P is the same station")]
    public void PrefixForms_DoNotCollide()
    {
        var clock = new ManualClock(T0);
        var reg = Make(clock);
        reg.RecordLogged("DL/QAB1", "20m");

        reg.RecentlyLoggedAt("DL/QXY2", "20m").Should().BeNull("a different station with the same prefix");
        reg.RecentlyLoggedAt("DL/QAB1/P", "20m").Should().NotBeNull("a trailing /P is the same station");
        reg.RecentlyLoggedAt("DL/QAB1", "40m").Should().BeNull("another band");
    }

    [Fact(DisplayName = "FR-123: T5b the save before the completion creates the entry and the completion keeps its logged time (one entry, both times)")]
    public void SaveBeforeCompletion_BothTimesKept()
    {
        var clock = new ManualClock(T0);
        var reg = Make(clock);

        reg.RecordLogged("QAB1", "20m");
        clock.Now = T0.AddSeconds(8);
        reg.RecordCompletion("QAB1", "20m", "QAB1 Q1OFZ RR73", 1500);

        var e = reg.Find("QAB1", "20m")!;
        e.LoggedAt.Should().Be(T0);
        e.CompletedAt.Should().Be(T0.AddSeconds(8));
        e.LastText.Should().Be("QAB1 Q1OFZ RR73");
        e.TxFreqHz.Should().Be(1500);
    }

    [Fact(DisplayName = "FR-123: the duplicate window runs from the logged time, the linger from the completion time; an entry older than 10 minutes on both counts is dropped")]
    public void Windows_AreIndependent()
    {
        var clock = new ManualClock(T0);
        var reg = Make(clock);
        reg.RecordCompletion("QAB1", "20m", "QAB1 Q1OFZ RR73", 1500);
        reg.RecordLogged("QAB1", "20m");

        clock.Now = T0.AddMinutes(1);
        reg.LatestRecentCompletion("20m").Should().NotBeNull();
        clock.Now = T0.AddMinutes(3);
        reg.LatestRecentCompletion("20m").Should().BeNull("the 2 minute linger has passed");
        reg.RecentlyLoggedAt("QAB1", "20m").Should().NotBeNull("the 10 minute duplicate window has not");
        clock.Now = T0.AddMinutes(11);
        reg.Find("QAB1", "20m").Should().BeNull("dropped after 10 minutes");
    }

    [Fact(DisplayName = "FR-123: at most 3 automatic re-sends per completion, only after RR73, only within the linger")]
    public void AutoResend_Limits()
    {
        var clock = new ManualClock(T0);
        var reg = Make(clock);
        reg.RecordCompletion("QAB1", "20m", "QAB1 Q1OFZ RR73", 1500);

        reg.TryTakeAutoResend("QAB1", "20m")!.Value.Count.Should().Be(1);
        reg.TryTakeAutoResend("QAB1", "20m")!.Value.Count.Should().Be(2);
        reg.TryTakeAutoResend("QAB1", "20m")!.Value.Count.Should().Be(3);
        reg.TryTakeAutoResend("QAB1", "20m").Should().BeNull("a fourth within the linger");

        reg.RecordCompletion("QAB1", "20m", "QAB1 Q1OFZ RR73", 1500);
        reg.TryTakeAutoResend("QAB1", "20m")!.Value.Count.Should().Be(1, "a new completion restarts the count");

        reg.RecordCompletion("QXY2", "20m", "QXY2 Q1OFZ 73", 1500);
        reg.TryTakeAutoResend("QXY2", "20m").Should().BeNull("the last message was 73, not RR73");
    }
}

/// <summary>
/// The answerer's automatic RR73 re-send, the engage path's quiet re-send and Resend last (issues #313
/// and #314, FR-123 to FR-125). A fake clock, fake decodes and a parked delay: no sleeps.
/// </summary>
[Trait("Category", "Unit")]
public sealed class QsoRepeatTests
{
    private sealed class Rig : QsoRigBase
    {
        public QsoAnswererService Sut { get; }
        public RigLog<QsoAnswererService> Log { get; }
        public IAdifLogWriter Adif { get; } = Substitute.For<IAdifLogWriter>();
        public RecentQsoRegister Reg { get; }
        public IConfigStore ConfigStore { get; }
        public List<TimeSpan> Delays { get; } = [];
        public TaskCompletionSource ReleaseDelay { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public const int TxHz = 1500;
        protected override object Service => Sut;
        public override IReadOnlyList<(DateTimeOffset At, string Message)> Tx => Log.Tx;
        public override IReadOnlyList<string> LogLines => Log.Lines;

        private Rig(bool autoAnswer, bool confirmation, double dialMHz)
        {
            Log = new RigLog<QsoAnswererService>(() => Clock.Now);
            Reg = new RecentQsoRegister(BandTable.DeriveBand, Clock);
            ConfigStore = Substitute.For<IConfigStore>();
            SetConfig(autoAnswer, confirmation, dialMHz);
            ConfigStore.SaveAsync(Arg.Any<AppConfig>(), Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
            Sut = new QsoAnswererService(Channel.Reader, ConfigStore, Ptt, Bus, Adif, new AudioOffsetEventBus(), Log,
                watchdogDurationOverride: TimeSpan.FromMinutes(4), timeProvider: Clock);
            Sut.Register = Reg;
            Sut.ResendDelay = (d, ct) => { lock (Delays) Delays.Add(d); return ReleaseDelay.Task.WaitAsync(ct); };
        }

        public void SetConfig(bool autoAnswer, bool confirmation, double dialMHz)
            => ConfigStore.Current.Returns(new AppConfig()
            {
                Tx = new TxConfig
                {
                    AutoAnswer = autoAnswer, Callsign = Ours, Grid = Grid, RetryCount = 3, WatchdogMinutes = 4,
                    QsoConfirmation = confirmation,
                },
                DecodeLog = new DecodeLogConfig(dialFrequencyMHz: dialMHz),
            });

        public static async Task<Rig> CreateAsync(bool autoAnswer = true, bool confirmation = true, double dialMHz = 14.074)
        {
            var rig = new Rig(autoAnswer, confirmation, dialMHz);
            await rig.Sut.StartAsync(rig.Stop.Token);
            return rig;
        }

        public string Band => Reg.BandOf(14.074);

        /// <summary>The partner's RR/RRR is decoded in cycle 0; we answer RR73 in cycle 1 (B phase) and the QSO completes.</summary>
        public async Task CompleteAsync(string partner = Partner)
        {
            Sut.TestSetJumpTarget(partner, TxHz, EngagePoint.SendRr73, isAPhase: false, rawPayload: "R-09", snr: -9);
            var before = Tx.Count;
            await Batch1Async(0);
            await Poll.UntilAsync(() => Tx.Count > before && Sut.State == QsoState.Idle,
                timeoutMessage: () => "the jump-in never completed the QSO");
        }

        public override async ValueTask DisposeAsync()
        {
            ReleaseDelay.TrySetResult();
            await Stop.CancelAsync();
            await Sut.StopAsync(CancellationToken.None);
            await Ptt.DisposeAsync();
            Stop.Dispose();
        }
    }

    private static DecodeResult Repeat(string text) => QsoRigBase.Make(text);

    // ── T1 and T2: the automatic re-send ─────────────────────────────────────

    [Fact(DisplayName = "FR-123: T1 a repeated report within 2 minutes of the completion is answered with RR73: one transmission, no dialog, no ADIF, one qsoResent, one log line, still Idle")]
    public async Task AutoResend_RepeatedReport_OneTransmission()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        rig.TxMessages.Should().Equal($"{QsoRigBase.Partner} {QsoRigBase.Ours} RR73");
        rig.Bus.Received(1).PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        rig.Bus.ClearReceivedCalls();

        // 60 s later the partner repeats his report (cycle 4, our reply slot is cycle 5).
        await rig.FeedAsync(Cy.Batch1Time(4).AddSeconds(0), new DecodeBatch(Cy.At(4), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} R-09")]));
        await Poll.UntilAsync(() => rig.Tx.Count == 2, timeoutMessage: () => "no re-send");

        rig.TxMessages[1].Should().Be($"{QsoRigBase.Partner} {QsoRigBase.Ours} RR73");
        rig.Sut.State.Should().Be(QsoState.Idle, "a re-send changes no state");
        rig.Bus.DidNotReceive().PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        await rig.Adif.DidNotReceive().AppendQsoAsync(Arg.Any<QsoRecord>());
        rig.Bus.Received(1).PublishQsoResent(QsoRigBase.Partner, $"{QsoRigBase.Partner} {QsoRigBase.Ours} RR73",
            Arg.Any<DateTimeOffset>(), false);
        rig.LogLines.Count(l => l.Contains("RR73 re-sent to")).Should().Be(1);
        rig.LogLines.Single(l => l.Contains("RR73 re-sent to")).Should().Contain("not yet logged").And.Contain("1/3");
    }

    [Fact(DisplayName = "FR-123: T2 the automatic re-send does not happen after the linger, with TX disabled, as a fourth repeat, or on another band")]
    public async Task AutoResend_Limits()
    {
        // After the linger: 135 s after the completion.
        await using (var late = await Rig.CreateAsync())
        {
            await late.CompleteAsync();
            await late.FeedAsync(Cy.At(10).AddSeconds(1), new DecodeBatch(Cy.At(9), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} R-09")]));
            late.Tx.Count.Should().Be(1);
        }

        // TX disabled.
        await using (var off = await Rig.CreateAsync())
        {
            await off.CompleteAsync();
            off.SetConfig(autoAnswer: false, confirmation: true, dialMHz: 14.074);
            await off.FeedAsync(Cy.Batch1Time(4), new DecodeBatch(Cy.At(4), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} R-09")]));
            off.Tx.Count.Should().Be(1);
        }

        // A fourth repeat within the linger.
        await using (var many = await Rig.CreateAsync())
        {
            await many.CompleteAsync();
            for (var i = 0; i < 3; i++)
            {
                var n = 2 + i;
                await many.FeedAsync(Cy.Batch1Time(n), new DecodeBatch(Cy.At(n), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} RRR")]));
                await Poll.UntilAsync(() => many.Tx.Count == 2 + i, timeoutMessage: () => $"re-send {i + 1} missing");
            }
            await many.FeedAsync(Cy.Batch1Time(5), new DecodeBatch(Cy.At(5), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} R-09")]));
            many.Tx.Count.Should().Be(4, "the completion plus exactly three re-sends");
        }

        // Another band.
        await using (var band = await Rig.CreateAsync())
        {
            await band.CompleteAsync();
            band.SetConfig(autoAnswer: true, confirmation: true, dialMHz: 7.074);
            await band.FeedAsync(Cy.Batch1Time(4), new DecodeBatch(Cy.At(4), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} R-09")]));
            band.Tx.Count.Should().Be(1);
        }
    }

    [Fact(DisplayName = "FR-123: a repeated RR73 from the partner is not answered")]
    public async Task AutoResend_RepeatedRr73_NotAnswered()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();

        await rig.FeedAsync(Cy.Batch1Time(4), new DecodeBatch(Cy.At(4), [Repeat($"{QsoRigBase.Ours} {QsoRigBase.Partner} RR73")]));

        rig.Tx.Count.Should().Be(1);
    }

    // ── T3, T3b, T4, T6: the engage path ─────────────────────────────────────

    private static async Task EngageAgainAsync(Rig rig, DateTimeOffset processedAt, int cycle)
    {
        rig.Sut.TestSetJumpTarget(QsoRigBase.Partner, Rig.TxHz, EngagePoint.SendRr73, isAPhase: false, rawPayload: "R-09", snr: -9);
        var before = rig.Tx.Count;
        await rig.FeedAsync(processedAt, new DecodeBatch(Cy.At(cycle), []));
        await Poll.UntilAsync(() => rig.Tx.Count > before && rig.Sut.State == QsoState.Idle,
            timeoutMessage: () => "the engage never completed");
    }

    [Fact(DisplayName = "FR-123: T3 a double-click on a just-completed partner whose record was logged transmits as today but raises no dialog and writes no ADIF; qsoResent is published")]
    public async Task Engage_LoggedPartner_NoDialogNoAdif()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        rig.Reg.RecordLogged(QsoRigBase.Partner, rig.Band);   // the operator saved the dialog
        rig.Bus.ClearReceivedCalls();

        await EngageAgainAsync(rig, Cy.Batch1Time(2), cycle: 2);   // 30 s after the completion

        rig.Tx.Count.Should().Be(2, "the transmission is exactly as today");
        rig.Bus.DidNotReceive().PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        await rig.Adif.DidNotReceive().AppendQsoAsync(Arg.Any<QsoRecord>());
        rig.Bus.Received(1).PublishQsoResent(QsoRigBase.Partner, Arg.Any<string>(), Arg.Any<DateTimeOffset>(), true);
    }

    [Fact(DisplayName = "FR-123: T3b (C3) a re-engage when no record was logged still raises the dialog, exactly as today: an unlogged QSO stays loggable")]
    public async Task Engage_UnloggedPartner_StillRaisesDialog()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        rig.Bus.ClearReceivedCalls();

        await EngageAgainAsync(rig, Cy.Batch1Time(2), cycle: 2);

        rig.Bus.Received(1).PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        rig.Bus.DidNotReceive().PublishQsoResent(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<DateTimeOffset>(), Arg.Any<bool>());
    }

    [Fact(DisplayName = "FR-123: T4 a double-click 11 minutes after the logged time is today's behaviour exactly (the dialog)")]
    public async Task Engage_OldLoggedPartner_AsToday()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        rig.Reg.RecordLogged(QsoRigBase.Partner, rig.Band);
        rig.Bus.ClearReceivedCalls();

        await EngageAgainAsync(rig, Cy.Batch1Time(2).AddMinutes(11), cycle: 2);

        rig.Bus.Received(1).PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
    }

    [Fact(DisplayName = "FR-123: T5b the save arrives before the completion: one entry holds both, and the re-engage raises no dialog and writes no ADIF")]
    public async Task Engage_SaveBeforeCompletion_Quiet()
    {
        await using var rig = await Rig.CreateAsync();
        rig.Reg.RecordLogged(QsoRigBase.Partner, rig.Band);   // the log shows the save 7.3 s before the completion
        rig.Clock.Now = Cy.Batch1Time(0);
        await rig.CompleteAsync();
        rig.Reg.Find(QsoRigBase.Partner, rig.Band)!.LoggedAt.Should().NotBeNull();
        rig.Reg.Find(QsoRigBase.Partner, rig.Band)!.CompletedAt.Should().NotBeNull();
        rig.Bus.ClearReceivedCalls();

        await EngageAgainAsync(rig, Cy.Batch1Time(2), cycle: 2);

        rig.Bus.DidNotReceive().PublishQsoReview(Arg.Any<QsoRecord>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>());
        await rig.Adif.DidNotReceive().AppendQsoAsync(Arg.Any<QsoRecord>());
    }

    [Fact(DisplayName = "FR-123: T6 with confirmation off a forced second completion within 10 minutes writes no second ADIF record and logs one line")]
    public async Task DirectWrite_SecondCompletion_Skipped()
    {
        await using var rig = await Rig.CreateAsync(confirmation: false);
        await rig.CompleteAsync();
        await rig.Adif.Received(1).AppendQsoAsync(Arg.Any<QsoRecord>());
        rig.Reg.RecentlyLoggedAt(QsoRigBase.Partner, rig.Band).Should().NotBeNull("the direct write is recorded as logged");

        await EngageAgainAsync(rig, Cy.Batch1Time(2), cycle: 2);

        await rig.Adif.Received(1).AppendQsoAsync(Arg.Any<QsoRecord>());
        rig.LogLines.Count(l => l.Contains("already logged at")).Should().Be(1);
    }

    // ── T7 to T9: Resend last ────────────────────────────────────────────────

    [Fact(DisplayName = "FR-125: T7 Resend last armed 0.2 s into an own slot fires in this slot from its start; armed 3 s in it waits for the next own slot and skips no clip")]
    public async Task ResendLast_Timing()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();   // our slots are the odd cycles (B phase)
        rig.Reg.RecordLogged(QsoRigBase.Partner, rig.Band);

        // Armed at 0.2 s into own slot cycle 3 (45 s): no wait.
        rig.Clock.Now = Cy.At(3).AddSeconds(0.2);
        var onTime = await rig.Sut.ResendLastAsync();
        onTime.Accepted.Should().BeTrue();
        onTime.ArmedForUtc.Should().Be(Cy.At(3));
        await Poll.UntilAsync(() => rig.Tx.Count == 2, timeoutMessage: () => "the on-time resend never fired");
        // The TX line is logged BEFORE the late-start line, and KeyDown comes after both: wait for the key-down
        // (the completion's own was the first), so the snapshot below covers every line this transmission writes.
        await Poll.WaitForCallCountAsync(() => rig.Ptt.ReceivedCalls(), nameof(IPttController.KeyDownAsync), 2);
        rig.Delays.Should().BeEmpty("it fires at once");
        var skipsAfterOnTime = rig.LogLines.Count(l => l.Contains("skipping"));   // at most the 0.2 s of its own start

        // Armed at 3 s into own slot cycle 5 (75 s): waits for cycle 7 (105 s).
        rig.Clock.Now = Cy.At(5).AddSeconds(3);
        var late = await rig.Sut.ResendLastAsync();
        late.ArmedForUtc.Should().Be(Cy.At(7));
        await Poll.UntilAsync(() => rig.Delays.Count == 1, timeoutMessage: () => "no wait was requested");
        rig.Delays[0].Should().Be(TimeSpan.FromSeconds(27));
        rig.Tx.Count.Should().Be(2, "nothing fires before the next own slot");

        rig.Clock.Now = Cy.At(7);       // the slot starts
        rig.ReleaseDelay.SetResult();
        await Poll.UntilAsync(() => rig.Tx.Count == 3, timeoutMessage: () => "the resend never fired");
        await Poll.WaitForCallCountAsync(() => rig.Ptt.ReceivedCalls(), nameof(IPttController.KeyDownAsync), 3);   // after every log line of this transmission
        rig.LogLines.Count(l => l.Contains("skipping")).Should().Be(skipsAfterOnTime, "the waiting resend starts at 0 ms: no part of its clip is skipped");
    }

    [Fact(DisplayName = "FR-125: T8 Resend last is refused with tx-disabled, nothing-to-resend and transmitting; abort after arming fires nothing")]
    public async Task ResendLast_Guards()
    {
        await using (var off = await Rig.CreateAsync(autoAnswer: false))
            (await off.Sut.ResendLastAsync()).Reason.Should().Be("tx-disabled");

        await using (var none = await Rig.CreateAsync())
            (await none.Sut.ResendLastAsync()).Reason.Should().Be("nothing-to-resend");

        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        rig.Clock.Now = Cy.At(3).AddSeconds(3);
        (await rig.Sut.ResendLastAsync()).Accepted.Should().BeTrue();
        await Poll.UntilAsync(() => rig.Delays.Count == 1);
        await rig.Sut.AbortAsync();
        rig.ReleaseDelay.SetResult();
        rig.Clock.Now = Cy.At(5);
        rig.Tx.Count.Should().Be(1, "abort cancelled the armed resend");
        rig.Sut.ResendArmedUtc.Should().BeNull();
    }

    [Fact(DisplayName = "FR-125: T8 Resend last while keyed is refused with transmitting")]
    public async Task ResendLast_WhileKeyed_Refused()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.CompleteAsync();
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        rig.Ptt.KeyDownAsync(Arg.Any<CancellationToken>()).Returns(_ => hold.Task);
        rig.Sut.TestSetJumpTarget(QsoRigBase.Partner, Rig.TxHz, EngagePoint.SendRr73, isAPhase: false, rawPayload: "R-09");
        rig.Clock.Now = Cy.Batch1Time(2);
        rig.Channel.Writer.TryWrite(new DecodeBatch(Cy.At(2), []));   // not awaited: the service is inside KeyDown
        await Poll.UntilAsync(() => rig.Sut.Keying, timeoutMessage: () => "never keyed");

        (await rig.Sut.ResendLastAsync()).Reason.Should().Be("transmitting");
        hold.SetResult();
    }

    [Fact(DisplayName = "FR-125: T9 Resend last in WaitReport retransmits the last message once and counts one retry; T9b the automatic retry of that slot is skipped (exactly one transmission)")]
    public async Task ResendLast_WaitState_ReplacesTheAutomaticRetry()
    {
        await using var rig = await Rig.CreateAsync();
        await rig.Batch1Async(0, QsoRigBase.Make($"CQ {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}"));
        await Poll.WaitForEqualAsync(() => rig.Sut.State, QsoState.WaitReport, timeout: TimeSpan.FromSeconds(3));
        await rig.Batch1Async(1);   // consumes the first-empty-cycle guard
        var answer = $"{QsoRigBase.Partner} {QsoRigBase.Ours} {QsoRigBase.Grid}";
        rig.TxMessages.Should().Equal(answer);
        var retriesBefore = rig.RetryCount;

        // Armed at 31 s (slot 30, A phase): our own slot is the odd cycle at 45 s.
        var armed = await rig.Sut.ResendLastAsync();
        armed.Accepted.Should().BeTrue();
        armed.Message.Should().Be(answer);
        armed.ArmedForUtc.Should().Be(Cy.At(3));
        await Poll.UntilAsync(() => rig.Delays.Count == 1);

        rig.Clock.Now = Cy.At(3);
        rig.ReleaseDelay.SetResult();
        await Poll.UntilAsync(() => rig.Tx.Count == 2, timeoutMessage: () => "the resend never fired");
        rig.TxMessages[1].Should().Be(answer);

        // The batch that would trigger this slot's automatic retry: it is skipped.
        await rig.Batch1Async(2);
        rig.Tx.Count.Should().Be(2, "one transmission per slot: the retry was replaced, never added");
        rig.RetryCount.Should().Be(retriesBefore + 1, "the resend counts as one retry");
    }
}
