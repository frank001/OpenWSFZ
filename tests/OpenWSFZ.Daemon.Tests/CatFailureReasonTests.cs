using FluentAssertions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// Why CAT failed, in words (FR-136; spec T13), and "CAT connected" only after a valid frequency
/// read. Fake connections and a scripted radio only.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CatFailureReasonTests
{
    private static readonly CatConfig Serial = new() { Enabled = true, RigModel = "SerialCat", SerialPort = "COM99" };

    private sealed class FakeService(
        CatState state, IConfigStore store, RigCapturingLogger<CatPollingService> log, Func<IRadioConnection> connection)
        : CatPollingService(state, store, new CatEventBus(Guid.NewGuid()), log,
            Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance)
    {
        protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;
        protected override Task PollDelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct);
        protected override IRadioConnection? CreateConnection(CatConfig config) => connection();
    }

    private static (FakeService Service, CatState State, RigCapturingLogger<CatPollingService> Log) Make(
        Func<IRadioConnection> connection)
    {
        var state = new CatState();
        var log   = new RigCapturingLogger<CatPollingService>();
        var store = new RigTestConfigStore(new AppConfig() with { Cat = Serial });
        return (new FakeService(state, store, log, connection), state, log);
    }

    private static IRadioConnection Failing(Exception onConnect)
    {
        var connection = Substitute.For<IRadioConnection>();
        connection.ConnectAsync(Arg.Any<CancellationToken>()).Returns(Task.FromException(onConnect));
        return connection;
    }

    private static IRadioConnection Healthy()
    {
        var connection = Substitute.For<IRadioConnection>();
        connection.IsConnected.Returns(true);
        connection.GetDialFrequencyMhzAsync(Arg.Any<CancellationToken>()).Returns(14.074);
        return connection;
    }

    public static TheoryData<Exception, string> ConnectFailures => new()
    {
        { new UnauthorizedAccessException("denied"), CatReasons.PortInUse },
        { new FileNotFoundException("no such port"), CatReasons.PortNotFound("COM99") },
        { new IOException("no such port"),           CatReasons.PortNotFound("COM99") },
        { new TimeoutException("silence"),           CatReasons.NoReply },
        { new CatReplyException("junk"),             CatReasons.BadReply },
    };

    [Theory(DisplayName = "FR-136: T13: each connect failure carries its own reason, naming another program where that can be the cause")]
    [MemberData(nameof(ConnectFailures))]
    public async Task ConnectFailure_Reason(Exception failure, string expected)
    {
        var (service, state, log) = Make(() => Failing(failure));

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Error);
        await service.StopAsync(CancellationToken.None);

        state.Reason.Should().Be(expected);
        log.Entries.Should().NotContain(e => e.Message.StartsWith("CAT connected"));
    }

    [Theory(DisplayName = "FR-136: T13: a failure during a session: silence and a bad reply have their own reasons")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LostInSession_Reason(bool badReply)
    {
        var radio = new ScriptedCatRadio();
        var state = new CatState();
        var store = new RigTestConfigStore(new AppConfig() with { Cat = Serial with { PollIntervalSeconds = 1 } });
        var service = new ScriptedCatService(radio, state, store,
            new RigCapturingLogger<CatPollingService>(), new CatEventBus(Guid.NewGuid()));

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);
        state.Reason.Should().BeNull();

        radio.FrequencyReply = badReply ? "XY1" : null;
        service.NextPoll();
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Error);
        await service.StopAsync(CancellationToken.None);

        state.Reason.Should().Be(badReply ? CatReasons.BadReply : CatReasons.NoReply);
    }

    [Fact(DisplayName = "FR-136: T13: the reason is cleared by the next Connected, and connected is said only after a valid read")]
    public async Task ReasonCleared_AndConnectedAfterFirstRead()
    {
        var attempts = 0;
        var firstRead = new TaskCompletionSource<double>(TaskCreationOptions.RunContinuationsAsynchronously);
        var (service, state, log) = Make(() =>
        {
            if (Interlocked.Increment(ref attempts) == 1) return Failing(new TimeoutException("silence"));
            var connection = Healthy();
            connection.GetDialFrequencyMhzAsync(Arg.Any<CancellationToken>()).Returns(_ => firstRead.Task);
            return connection;
        });

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Error);

        service.TriggerRetry();
        await Poll.UntilAsync(() => log.Entries.Any(e => e.Message.StartsWith("CAT port opened")));
        log.Entries.Should().NotContain(e => e.Message.StartsWith("CAT connected"), "no frequency has been read yet");
        state.Reason.Should().Be(CatReasons.NoReply, "kept until the radio really answers");

        firstRead.SetResult(14.074);
        await Poll.UntilAsync(() => log.Entries.Any(e => e.Message.StartsWith("CAT connected")));
        state.Reason.Should().BeNull();
        await service.StopAsync(CancellationToken.None);
    }
}
