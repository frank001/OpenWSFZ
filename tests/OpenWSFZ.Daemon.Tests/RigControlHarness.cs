using System.Collections.Concurrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.Rig;
using OpenWSFZ.TestSupport;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>In-memory <see cref="IConfigStore"/> for the rig-control tests.</summary>
internal sealed class RigTestConfigStore : IConfigStore
{
    private AppConfig _current;
    public RigTestConfigStore(AppConfig config) => _current = config;
    public AppConfig Current => _current;
    public event Action<AppConfig>? OnSaved;
    public Task SaveAsync(AppConfig config, CancellationToken ct = default)
    {
        _current = config;
        OnSaved?.Invoke(config);
        return Task.CompletedTask;
    }
}

/// <summary>Collects log entries so a test can count and read them.</summary>
internal sealed class RigCapturingLogger<T> : ILogger<T>
{
    private readonly ConcurrentQueue<(LogLevel Level, string Message)> _entries = new();

    public IReadOnlyList<(LogLevel Level, string Message)> Entries => _entries.ToArray();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
        => _entries.Enqueue((logLevel, formatter(state, exception)));
}

/// <summary>A <see cref="CatPollingService"/> that connects to the fake <c>rigctld</c> over real TCP.</summary>
internal sealed class RigTestService : CatPollingService
{
    private readonly Func<int> _port;

    public RigTestService(
        CatState state, IConfigStore store, ILogger<CatPollingService> logger,
        RigState rig, PttKeyTracker tracker, IServiceProvider? services, Func<int> port,
        IRigctldLaunchState? launch = null)
        : base(state, store, new CatEventBus(Guid.NewGuid()), logger, NullLoggerFactory.Instance,
               rig, tracker, services, launch)
        => _port = port;

    protected override TimeSpan PostConnectSettleDelay => TimeSpan.Zero;

    protected override IRadioConnection? CreateConnection(CatConfig config)
        => new RigctldConnection("127.0.0.1", _port());
}

/// <summary>A launch state a test can fire the restart event of.</summary>
internal sealed class StubLaunchState : IRigctldLaunchState
{
    public string State => "Running";
    public int RestartCount => 0;
    public event Action? ChildRestarted;
    public void Raise() => ChildRestarted?.Invoke();
}

/// <summary>A running <see cref="CatPollingService"/> over a <see cref="FakeRigctld"/>.</summary>
internal sealed class RigHarness : IAsyncDisposable
{
    public FakeRigctld                    Rig      { get; }
    public CatState                       State    { get; } = new();
    public RigState                       RigState { get; } = new();
    public PttKeyTracker                  Tracker  { get; } = new();
    public RigTestConfigStore             Store    { get; }
    public RigCapturingLogger<CatPollingService> Log  { get; } = new();
    public RigTestService                 Service  { get; }
    public int                            Port     { get; set; }

    private RigHarness(FakeRigctld rig, RigTestConfigStore store, IServiceProvider? services,
        IRigctldLaunchState? launch)
    {
        Rig     = rig;
        Store   = store;
        Port    = rig.Port;
        Service = new RigTestService(State, store, Log, RigState, Tracker, services, () => Port, launch);
    }

    public static async Task<RigHarness> StartAsync(
        Action<FakeRigctld>? script   = null,
        CatConfig?           cat      = null,
        string               pttMethod = "AudioVox",
        RigInterlockConfig?  interlock = null,
        IServiceProvider?    services  = null,
        IRigctldLaunchState? launch    = null)
    {
        var rig = new FakeRigctld();
        script?.Invoke(rig);
        var config = new AppConfig() with
        {
            Cat = cat ?? new CatConfig { Enabled = true, RigModel = "RigCtld", RigctldPort = rig.Port },
            Ptt = new PttConfig { Method = pttMethod },
            Tx  = new TxConfig { RigInterlock = interlock ?? new RigInterlockConfig() },
        };
        var h = new RigHarness(rig, new RigTestConfigStore(config), services, launch);
        await h.Service.StartAsync(CancellationToken.None);
        return h;
    }

    /// <summary>Waits for a reading newer than <paramref name="after"/> (a completed poll).</summary>
    public Task WaitForReadingAsync(DateTimeOffset? after = null, Func<RigReading, bool>? where = null)
        => Poll.UntilAsync(
            () => RigState.Reading is { } r && (after is null || r.AtUtc > after) && (where?.Invoke(r) ?? true),
            timeout: TimeSpan.FromSeconds(8),
            timeoutMessage: () => "no rig reading arrived");

    public async ValueTask DisposeAsync()
    {
        await Service.StopAsync(CancellationToken.None);
        await Rig.DisposeAsync();
    }
}
