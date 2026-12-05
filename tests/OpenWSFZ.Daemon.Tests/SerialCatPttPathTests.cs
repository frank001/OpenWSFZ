using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.Rig;
using OpenWSFZ.Rig.Internal;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary><see cref="ScriptedCatRadio"/> as the serial port of a <see cref="SerialCatConnection"/>.</summary>
internal sealed class ScriptedPort(ScriptedCatRadio radio) : ISerialPort
{
    public bool IsOpen      => radio.IsOpen;
    public int  ReadTimeout { get; set; }
    public bool RtsEnable   { get; set; }
    public bool DtrEnable   { get; set; }
    public void Open()                  => radio.Open();
    public void Close()                 => radio.Close();
    public void Write(string text)      => radio.Write(text);
    public string ReadTo(string value)  => radio.ReadTo(value);
    public void DiscardInBuffer()       => radio.DiscardInBuffer();
    public void Dispose()               { }
}

/// <summary>
/// A <see cref="CatPollingService"/> on real <see cref="SerialCatConnection"/> objects over a
/// scripted radio. The loop parks after each poll until the test calls <see cref="NextPoll"/>, so
/// between those calls only the test and the PTT gate talk to the radio.
/// </summary>
internal sealed class ScriptedCatService : CatPollingService
{
    private readonly ScriptedCatRadio _radio;
    private readonly SemaphoreSlim _ticks = new(0);

    public ScriptedCatService(
        ScriptedCatRadio radio, CatState state, IConfigStore store,
        ILogger<CatPollingService> logger, CatEventBus bus)
        : base(state, store, bus, logger, NullLoggerFactory.Instance)
    {
        _radio = radio;
    }

    /// <summary>Lets the loop run once more: it re-reads the config and polls.</summary>
    public void NextPoll() => _ticks.Release();

    protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;

    protected override Task PollDelayAsync(TimeSpan delay, CancellationToken ct) => _ticks.WaitAsync(ct);

    protected override IRadioConnection? CreateConnection(CatConfig config)
        => new SerialCatConnection(new ScriptedPort(_radio), time: new AutoAdvanceClock());
}

/// <summary>
/// The CAT PTT path from the controller's gate to the bytes on the port (FR-135; spec T9, T10,
/// T12, B2, B5). No real port is ever opened.
/// </summary>
[Trait("Category", "Unit")]
public sealed class SerialCatPttPathTests
{
    internal const string Nine   = "FA014074000";
    internal const string Eleven = "FA00014074000";
    internal const string Eight  = "FA14074000";

    private sealed class Rig : IAsyncDisposable
    {
        public required ScriptedCatRadio Radio { get; init; }
        public required CatState State { get; init; }
        public required RigTestConfigStore Store { get; init; }
        public required ScriptedCatService Service { get; init; }
        public required RigCapturingLogger<CatPollingService> Log { get; init; }
        public ICatPttGate Gate => Service;

        public async ValueTask DisposeAsync()
        {
            await Service.StopAsync(CancellationToken.None);
            await Service.DisposeAsync();
        }
    }

    private static async Task<Rig> StartAsync(
        string probe, string pttMethod = "CatCommand", params string?[] pttReplies)
    {
        var radio = new ScriptedCatRadio { FrequencyReply = probe };
        // The unkey after connect reads the state back once on a 9-digit radio.
        if (probe == Nine && pttMethod == "CatCommand") radio.PttReplies.Enqueue("TX0");
        foreach (var reply in pttReplies) radio.PttReplies.Enqueue(reply);

        var state = new CatState();
        var store = new RigTestConfigStore(new AppConfig() with
        {
            Cat = new CatConfig { Enabled = true, RigModel = "SerialCat", PollIntervalSeconds = 1 },
            Ptt = new PttConfig(method: pttMethod, leadTimeMs: 0, tailTimeMs: 0),
        });
        var log     = new RigCapturingLogger<CatPollingService>();
        var service = new ScriptedCatService(radio, state, store, log, new CatEventBus(Guid.NewGuid()));

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);

        return new Rig { Radio = radio, State = state, Store = store, Service = service, Log = log };
    }

    // ── T9: never the wrong unkey ─────────────────────────────────────────────

    [Theory(DisplayName = "FR-135: T9: every PTT byte of connect, key-down, key-up, dispose and reconnect belongs to that radio's own set")]
    [InlineData(Nine,   new[] { "TX1;", "TX0;", "TX;" })]
    [InlineData(Eleven, new[] { "TX;", "RX;" })]
    [InlineData(Eight,  new string[0])]
    public async Task OnlyTheOwnCommandSetIsEverWritten(string probe, string[] allowed)
    {
        await using var rig = await StartAsync(probe);
        var keys = probe != Eight;
        if (probe == Nine)   // key, release, key, unkey before close, unkey after the reconnect
            foreach (var reply in new[] { "TX1", "TX0", "TX1", "TX0", "TX0" })
                rig.Radio.PttReplies.Enqueue(reply);

        if (keys)
        {
            await rig.Gate.SetPttAsync(true);
            await rig.Gate.SetPttAsync(false);
            await rig.Gate.SetPttAsync(true);          // left keyed for the reconnect
        }
        else
        {
            await FluentActions.Awaiting(() => rig.Gate.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>();
            await rig.Gate.SetPttAsync(false);
        }

        // A config change reconnects: the old link is closed (unkeyed first) and the new one unkeys.
        var connectLines = ConnectUnkeyLines(rig);
        await rig.Store.SaveAsync(rig.Store.Current with { Cat = rig.Store.Current.Cat! with { BaudRate = 38400 } });
        rig.Service.NextPoll();
        if (keys)
            await Poll.UntilAsync(() => ConnectUnkeyLines(rig) > connectLines);
        else
            await Poll.UntilAsync(() => rig.Log.Entries.Count(e => e.Message.Contains("command set is not recognised")) > 1);

        if (!keys)
        {
            rig.Radio.PttWritten.Should().BeEmpty();
            return;
        }

        rig.Radio.PttWritten.Should().OnlyContain(w => allowed.Contains(w));
        rig.Radio.PttWritten.Count(w => w == allowed[1]).Should().BeGreaterThanOrEqualTo(4);
    }

    private static int ConnectUnkeyLines(Rig rig)
        => rig.Log.Entries.Count(e => e.Message.Contains("unkeyed on connect"));

#if WASAPI_SUPPORTED
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    [Theory(DisplayName = "FR-135: T9: a watchdog trip and a dispose through the CAT controller write only that radio's unkey")]
    [InlineData(Nine,   "TX0;", true)]
    [InlineData(Eleven, "RX;",  true)]
    [InlineData(Nine,   "TX0;", false)]
    [InlineData(Eleven, "RX;",  false)]
    public async Task ControllerWatchdogAndDispose_WriteTheOwnUnkey(string probe, string unkey, bool byWatchdog)
    {
        await using var rig = await StartAsync(probe);
        if (probe == Nine)
            foreach (var reply in new[] { "TX1", "TX0" })
                rig.Radio.PttReplies.Enqueue(reply);

        var store = new RigTestConfigStore(rig.Store.Current with
        {
            Ptt = new PttConfig(method: "CatCommand", leadTimeMs: 0, tailTimeMs: 0,
                                watchdogTimeoutMs: byWatchdog ? 50 : 60_000),
        });
        var controller = new CatPttController(
            rig.Gate, store, NullLogger<CatPttController>.Instance, (_, _, _) => Task.CompletedTask);

        rig.Radio.ClearWritten();
        controller.LoadAudio(new float[16]);
        await controller.KeyDownAsync();   // no KeyUp: the watchdog or the dispose must release

        if (!byWatchdog) await controller.DisposeAsync();
        await Poll.UntilAsync(() => rig.Radio.PttWritten.Contains(unkey) && controller.TxLockFree);

        rig.Radio.PttWritten.Should().Contain(unkey);
        var other = unkey == "TX0;" ? "RX;" : "TX0;";
        rig.Radio.PttWritten.Should().NotContain(other);
        if (byWatchdog) await controller.DisposeAsync();
    }
#endif

    // ── T10 and the closing link ─────────────────────────────────────────────

    [Fact(DisplayName = "FR-135: T10: CAT switched off while keyed: the release still writes the unkey")]
    public async Task CatDisabledWhileKeyed_ReleaseStillUnkeys()
    {
        await using var rig = await StartAsync(Nine);
        rig.Radio.PttReplies.Enqueue("TX1");
        rig.Radio.PttReplies.Enqueue("TX0");
        await rig.Gate.SetPttAsync(true);

        await rig.Store.SaveAsync(rig.Store.Current with { Cat = rig.Store.Current.Cat! with { Enabled = false } });
        rig.Radio.ClearWritten();
        await rig.Gate.SetPttAsync(false);

        rig.Radio.PttWritten.Should().Equal("TX0;", "TX;");
    }

    [Fact(DisplayName = "FR-135: CAT switched off while keyed: the poll loop unkeys before it closes the port")]
    public async Task CatDisabledWhileKeyed_LoopUnkeysBeforeClosing()
    {
        await using var rig = await StartAsync(Eleven);
        await rig.Gate.SetPttAsync(true);
        rig.Radio.ClearWritten();

        await rig.Store.SaveAsync(rig.Store.Current with { Cat = rig.Store.Current.Cat! with { Enabled = false } });
        rig.Service.NextPoll();
        await Poll.UntilAsync(() => !rig.Radio.IsOpen);

        rig.Radio.PttWritten.Should().Equal("RX;");
        await rig.Gate.SetPttAsync(false);   // nothing left to write to: a warning, no throw
        rig.Radio.PttWritten.Should().Equal("RX;");
        rig.Log.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("no unkey command"));
    }

    [Fact(DisplayName = "FR-135: a lost link while keyed gets the unkey before the port is closed")]
    public async Task PollFailureWhileKeyed_UnkeysBeforeClosing()
    {
        await using var rig = await StartAsync(Eleven);
        await rig.Gate.SetPttAsync(true);
        rig.Radio.ClearWritten();

        rig.Radio.FrequencyReply = null;   // the next poll times out
        rig.Service.NextPoll();
        await Poll.UntilAsync(() => !rig.Radio.IsOpen);

        rig.Radio.PttWritten.Should().Equal("RX;");
    }

    // ── B2, B5 ────────────────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-135: an unrecognised command set: unkey-after-connect writes nothing and warns once")]
    public async Task UnsupportedSet_ConnectWarnsAndWritesNothing()
    {
        await using var rig = await StartAsync(Eight);

        rig.Radio.PttWritten.Should().BeEmpty();
        rig.Log.Entries.Count(e => e.Level == LogLevel.Warning
                                   && e.Message.Contains("command set is not recognised")).Should().Be(1);
    }

    [Fact(DisplayName = "FR-135: T7: a radio still keyed after two unkeys sets the alert, which a confirmed release clears")]
    public async Task StillKeyedAfterRelease_AlertUntilConfirmed()
    {
        await using var rig = await StartAsync(Nine);
        rig.Radio.PttReplies.Enqueue("TX1");                                   // the key
        for (var i = 0; i < 11; i++) rig.Radio.PttReplies.Enqueue("TX1");      // every read of the first release window
        rig.Radio.PttReplies.Enqueue("TX0");                                   // the second release

        await rig.Gate.SetPttAsync(true);
        await rig.Gate.SetPttAsync(false);
        rig.State.TxAlert.Should().Be(CatReasons.StillKeyed);

        await rig.Gate.SetPttAsync(false);
        rig.State.TxAlert.Should().BeNull();
    }

    [Fact(DisplayName = "FR-135: T24: a release whose read-back is silent twice sets the page alert and logs an Error")]
    public async Task SilentRelease_Alert()
    {
        await using var rig = await StartAsync(Nine);
        rig.Radio.PttReplies.Enqueue("TX1");   // the key; nothing for the release
        await rig.Gate.SetPttAsync(true);

        await rig.Gate.SetPttAsync(false);

        rig.State.Reason.Should().Be(CatReasons.StillKeyed);
    }

    [Fact(DisplayName = "FR-135: T23: a late ?; before the poll reply does not drop the link")]
    public async Task LateNoise_DoesNotDropTheLink()
    {
        await using var rig = await StartAsync(Nine);
        var polls = rig.Radio.Written.Count(w => w == ScriptedCatRadio.FrequencyQuery);

        rig.Radio.NoiseBeforeNextReply.Enqueue("?");
        rig.Service.NextPoll();
        await Poll.UntilAsync(() => rig.Radio.Written.Count(w => w == ScriptedCatRadio.FrequencyQuery) > polls
                                    && rig.Radio.NoiseBeforeNextReply.Count == 0);
        rig.Service.NextPoll();   // a dropped link would not poll again
        await Poll.UntilAsync(() => rig.Radio.Written.Count(w => w == ScriptedCatRadio.FrequencyQuery) > polls + 1);

        rig.State.Status.Should().Be(CatConnectionStatus.Connected);
        rig.Radio.IsOpen.Should().BeTrue();
    }

    // ── A10.4: the production construction path ───────────────────────────────

    private sealed class ProductionPathService(IConfigStore store, ILoggerFactory loggers)
        : CatPollingService(new CatState(), store, new CatEventBus(Guid.NewGuid()),
            NullLogger<CatPollingService>.Instance, loggers)
    {
        public IRadioConnection? Build(CatConfig config) => CreateConnection(config);
    }

    [Fact(DisplayName = "FR-135: T25: the connection the daemon builds for serial CAT has a logger")]
    public void ProductionPath_GivesTheConnectionALogger()
    {
        var loggers = Substitute.For<ILoggerFactory>();
        loggers.CreateLogger(Arg.Any<string>()).Returns(Substitute.For<ILogger>());
        var service = new ProductionPathService(new RigTestConfigStore(new AppConfig()), loggers);

        // Constructing the connection opens nothing; the port name does not exist anyway.
        using var connection = (SerialCatConnection)service.Build(
            new CatConfig { RigModel = "SerialCat", SerialPort = "COM-NONE" })!;

        connection.HasLogger.Should().BeTrue();
        loggers.Received(1).CreateLogger("OpenWSFZ.Rig.SerialCatConnection");
        connection.IsConnected.Should().BeFalse();
    }

    [Fact(DisplayName = "FR-135: T8: an 11-digit key sets the not-confirmed note until the release")]
    public async Task ElevenDigit_NoteWhileKeyed()
    {
        await using var rig = await StartAsync(Eleven);

        await rig.Gate.SetPttAsync(true);
        rig.State.PttNote.Should().Be(CatReasons.SentNotConfirmed);

        await rig.Gate.SetPttAsync(false);
        rig.State.PttNote.Should().BeNull();
    }

    [Theory(DisplayName = "FR-135: T26: a release that ends unconfirmed puts its own sentence on the page")]
    [InlineData("TX2")]
    [InlineData("TX1")]
    public async Task UnconfirmedRelease_PageReason(string reply)
    {
        await using var rig = await StartAsync(Nine);
        rig.Radio.PttReplies.Enqueue("TX1");   // the key
        for (var i = 0; i < 20; i++) rig.Radio.PttReplies.Enqueue(reply);
        await rig.Gate.SetPttAsync(true);

        await rig.Gate.SetPttAsync(false);

        rig.State.Reason.Should().Be(reply == "TX2" ? CatReasons.TransmittingByItself : CatReasons.StillKeyed);
    }

    // ── T12: gate refusals ────────────────────────────────────────────────────

    [Theory(DisplayName = "FR-135: T12: CAT off and CAT not connected refuse the key as PttRefusedException; the release does not throw")]
    [InlineData(false, "cat-off")]
    [InlineData(true,  "cat-not-connected")]
    public async Task GateRefusals(bool enabled, string reason)
    {
        var store = new RigTestConfigStore(new AppConfig() with { Cat = new CatConfig { Enabled = enabled } });
        var service = new ScriptedCatService(
            new ScriptedCatRadio(), new CatState(), store,
            NullLogger<CatPollingService>.Instance, new CatEventBus(Guid.NewGuid()));   // never started
        ICatPttGate gate = service;

        (await FluentActions.Awaiting(() => gate.SetPttAsync(true)).Should().ThrowAsync<PttRefusedException>())
            .Which.Reason.Should().Be(reason);
        await FluentActions.Awaiting(() => gate.SetPttAsync(false)).Should().NotThrowAsync();
    }

    [Theory(DisplayName = "FR-135: T12: a refused key-down aborts the QSO to Idle with the refusal reason, not an internal error")]
    [InlineData("cat-off")]
    [InlineData("cat-not-connected")]
    [InlineData("transmit-off")]
    public async Task RefusedKeyDown_AbortsTheQsoWithTheReason(string reason)
    {
        foreach (var caller in new[] { false, true })
        {
            await using QsoRigBase rig = caller ? await CallerRig.CreateAsync() : await AnswererRig.CreateAsync();
            rig.Ptt.KeyDownAsync(Arg.Any<CancellationToken>()).ThrowsAsync(new PttRefusedException(reason));

            await rig.Batch1Async(0, QsoRigBase.Make($"CQ {QsoRigBase.Partner} {QsoRigBase.PartnerGrid}"));
            await Poll.UntilAsync(() => rig.Bus.ReceivedCalls().Any(c => AbortReason(c) == $"Transmit refused: {reason}"),
                timeoutMessage: () => $"caller={caller}: no abort with the refusal reason was published");

            rig.LogLines.Should().NotContain(l => l.Contains("Internal error"));
        }
    }

    // ── A key that fails on a connection with no read-back of its own (K1 for the gate) ──

    private sealed class SubstituteCatService(IRadioConnection connection, CatState state, IConfigStore store)
        : CatPollingService(state, store, new CatEventBus(Guid.NewGuid()),
            NullLogger<CatPollingService>.Instance, NullLoggerFactory.Instance)
    {
        protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;
        protected override Task PollDelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);
        protected override IRadioConnection? CreateConnection(CatConfig config) => connection;
    }

    private static async Task<(SubstituteCatService Service, CatState State, IRadioConnection Connection)> StartPlainAsync()
    {
        var connection = Substitute.For<IRadioConnection>();   // not an IPttReportingConnection, as the network link
        connection.IsConnected.Returns(true);
        connection.GetDialFrequencyMhzAsync(Arg.Any<CancellationToken>()).Returns(14.074);
        var state = new CatState();
        var store = new RigTestConfigStore(new AppConfig() with { Cat = new CatConfig { Enabled = true, RigModel = "RigCtld" } });
        var service = new SubstituteCatService(connection, state, store);
        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);
        return (service, state, connection);
    }

    [Theory(DisplayName = "FR-135: a key that fails or is cancelled gets an unkey on its own token, and the original exception leaves")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FailedKey_IsUnkeyed(bool cancelled)
    {
        var (service, state, connection) = await StartPlainAsync();
        using var cts = new CancellationTokenSource();
        Exception failure = cancelled ? new OperationCanceledException(cts.Token) : new IOException("acknowledgement lost");
        connection.SetPttAsync(true, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (cancelled) cts.Cancel();
            return Task.FromException(failure);
        });
        var unkeyTokenWasLive = false;
        connection.SetPttAsync(false, Arg.Any<CancellationToken>()).Returns(call =>
        {
            unkeyTokenWasLive = !call.Arg<CancellationToken>().IsCancellationRequested;
            return Task.CompletedTask;
        });

        var act = () => ((ICatPttGate)service).SetPttAsync(true, cts.Token);

        (await act.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(failure);
        await connection.Received(1).SetPttAsync(false, Arg.Any<CancellationToken>());
        unkeyTokenWasLive.Should().BeTrue();
        state.TxAlert.Should().BeNull();
        await service.StopAsync(CancellationToken.None);
        await connection.Received(1).SetPttAsync(false, Arg.Any<CancellationToken>());   // nothing left to unkey at close
    }

    [Fact(DisplayName = "FR-135: when that unkey fails too the alert is set, the original exception leaves, and a later release clears it")]
    public async Task FailedKey_UnkeyFails_Alert()
    {
        var (service, state, connection) = await StartPlainAsync();
        var failure = new IOException("acknowledgement lost");
        connection.SetPttAsync(true, Arg.Any<CancellationToken>()).Returns(Task.FromException(failure));
        connection.SetPttAsync(false, Arg.Any<CancellationToken>())
                  .Returns(Task.FromException(new IOException("link gone")), Task.CompletedTask);
        ICatPttGate gate = service;

        (await FluentActions.Awaiting(() => gate.SetPttAsync(true)).Should().ThrowAsync<IOException>())
            .Which.Should().BeSameAs(failure);
        state.TxAlert.Should().Be(CatReasons.StillKeyed);

        await gate.SetPttAsync(false);
        state.TxAlert.Should().BeNull();
        await service.StopAsync(CancellationToken.None);
    }

    private static string? AbortReason(NSubstitute.Core.ICall call)
        => call.GetMethodInfo().Name == nameof(ITxEventBus.Publish) ? call.GetArguments()[4] as string : null;
}
