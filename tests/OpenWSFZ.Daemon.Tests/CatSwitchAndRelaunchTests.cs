using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// What the CAT loop does around a restart and a live transport switch (FR-140; spec section 12,
/// T29, T30). Fake connections and a fake child state only: no port, no process, no real delay.
/// </summary>
[Trait("Category", "Unit")]
public sealed class CatSwitchAndRelaunchTests
{
    private sealed class ChildState : IRigctldLaunchState
    {
        private volatile string _state = "Running";
        public string State { get => _state; set => _state = value; }
        public int RestartCount => 0;
        public event Action? ChildListening { add { } remove { } }
    }

    private sealed class Previous : IPreviousInstance
    {
        private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _waiters;
        public int Waiters => Volatile.Read(ref _waiters);
        public void Exit() => _gone.TrySetResult();
        public Task WaitForExitAsync(CancellationToken ct) { Interlocked.Increment(ref _waiters); return _gone.Task.WaitAsync(ct); }
    }

    private sealed class Service(
        CatState state, IConfigStore store, IRadioConnection connection,
        IRigctldLaunchState? child = null, IPreviousInstance? previous = null,
        Action<int>? onChildWait = null)
        : CatPollingService(state, store, new CatEventBus(Guid.NewGuid()), NullLogger<CatPollingService>.Instance,
            NullLoggerFactory.Instance, launchState: child, previous: previous)
    {
        private readonly SemaphoreSlim _ticks = new(0);
        private int _childWaits;
        public int ChildWaits => Volatile.Read(ref _childWaits);
        public void NextPoll() => _ticks.Release();

        protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;
        protected override Task PollDelayAsync(TimeSpan delay, CancellationToken ct) => _ticks.WaitAsync(ct);
        protected override IRadioConnection? CreateConnection(CatConfig config) => connection;
        protected override Task ChildGoneDelayAsync(TimeSpan delay, CancellationToken ct)
        {
            delay.Should().Be(TimeSpan.FromMilliseconds(100));
            var n = Interlocked.Increment(ref _childWaits);   // counted with or without a callback
            onChildWait?.Invoke(n);
            return Task.CompletedTask;
        }
    }

    private static IRadioConnection Healthy()
    {
        var connection = Substitute.For<IRadioConnection>();
        connection.IsConnected.Returns(false);
        connection.GetDialFrequencyMhzAsync(Arg.Any<CancellationToken>()).Returns(14.074);
        return connection;
    }

    private static int Connects(IRadioConnection connection)
        => connection.ReceivedCalls().Count(c => c.GetMethodInfo().Name == nameof(IRadioConnection.ConnectAsync));

    private static RigTestConfigStore Store(string rigModel)
        => new(new AppConfig() with { Cat = new CatConfig { Enabled = true, RigModel = rigModel, SerialPort = "COM-NONE" } });

    [Fact(DisplayName = "FR-140: T29: no CAT connect until the previous instance has exited")]
    public async Task FirstConnect_WaitsForPreviousInstance()
    {
        var connection = Healthy();
        var previous   = new Previous();
        var state      = new CatState();
        var service    = new Service(state, Store("SerialCat"), connection, previous: previous);

        await service.StartAsync(CancellationToken.None);
        await Poll.UntilAsync(() => previous.Waiters == 1);
        Connects(connection).Should().Be(0);

        previous.Exit();
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);
        Connects(connection).Should().Be(1);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact(DisplayName = "FR-140: T30: a switch to the serial transport opens the port once, after the rigctld child has gone")]
    public async Task SwitchAwayFromRigCtld_WaitsForTheChild()
    {
        var connection = Healthy();
        var child      = new ChildState();
        var state      = new CatState();
        var store      = Store("RigCtld");
        var connectsWhileChildUp = new List<int>();
        var service    = new Service(state, store, connection, child, onChildWait: n =>
        {
            connectsWhileChildUp.Add(Connects(connection));
            if (n == 3) child.State = "Disabled";   // the supervisor has stopped it
        });

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);
        service.ChildWaits.Should().Be(0, "the first connect is not a switch");

        await store.SaveAsync(store.Current with { Cat = store.Current.Cat! with { RigModel = "SerialCat" } });
        service.NextPoll();
        await Poll.UntilAsync(() => Connects(connection) == 2);

        service.ChildWaits.Should().Be(3);
        connectsWhileChildUp.Should().OnlyContain(c => c == 1, "the port is not opened while the child is up");
        await service.StopAsync(CancellationToken.None);
    }

    [Fact(DisplayName = "FR-140: T30: a child that never goes: the port is tried after 5 s (50 looks of 100 ms)")]
    public async Task SwitchAwayFromRigCtld_ChildNeverGoes_TriedAfterFiveSeconds()
    {
        var connection = Healthy();
        var state      = new CatState();
        var store      = Store("RigCtld");
        var service    = new Service(state, store, connection, new ChildState());

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);

        await store.SaveAsync(store.Current with { Cat = store.Current.Cat! with { RigModel = "SerialCat" } });
        service.NextPoll();
        await Poll.UntilAsync(() => Connects(connection) == 2);

        service.ChildWaits.Should().Be(50);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact(DisplayName = "FR-140: T30: a change that stays on RigCtld does not wait for the child")]
    public async Task ChangeWithinRigCtld_NoWait()
    {
        var connection = Healthy();
        var state      = new CatState();
        var store      = Store("RigCtld");
        var service    = new Service(state, store, connection, new ChildState());

        await service.StartAsync(CancellationToken.None);
        await Poll.WaitForEqualAsync(() => state.Status, CatConnectionStatus.Connected);

        await store.SaveAsync(store.Current with { Cat = store.Current.Cat! with { RigctldPort = 4999 } });
        service.NextPoll();
        await Poll.UntilAsync(() => Connects(connection) == 2);

        service.ChildWaits.Should().Be(0);
        await service.StopAsync(CancellationToken.None);
    }
}
