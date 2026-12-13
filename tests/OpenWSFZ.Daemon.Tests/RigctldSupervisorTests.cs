using System.Collections.Concurrent;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Daemon.Cat;
using OpenWSFZ.Daemon.Rigctld;
using OpenWSFZ.TestSupport;
using Xunit;

namespace OpenWSFZ.Daemon.Tests;

/// <summary>
/// The rigctld launch plan and the supervisor (issue #252: T1, T2, T3, T18). A fake clock, a fake
/// delay seam and a fake process starter: no real process and no real sleep.
/// </summary>
[Trait("Category", "Unit")]
public sealed class RigctldSupervisorTests
{
    // ── T1: launch argument list ─────────────────────────────────────────────

    private static CatConfig ValidCat(RigctldLaunchConfig? launch = null) => new()
    {
        Enabled       = true,
        RigModel      = "RigCtld",
        RigctldPort   = 4600,
        RigctldLaunch = launch ?? new RigctldLaunchConfig
        {
            Enabled = true, ExecutablePath = "rigctld-path", ModelNumber = 1,
            ExtraArguments = new[] { "-P", "RIG" },
        },
    };

    [Fact(DisplayName = "FR-111: T1: a valid launch is an argument list, each argument its own element")]
    public void Plan_ValidConfig_ArgumentList()
    {
        var plan = RigctldLaunchPlan.Evaluate(ValidCat(), _ => true);

        plan.Kind.Should().Be(RigctldLaunchPlanKind.Ready);
        plan.Arguments.Should().Equal("-m", "1", "-T", "127.0.0.1", "-t", "4600", "-P", "RIG");
    }

    [Fact(DisplayName = "FR-111: T1: rig port and baud rate add -r and -s only when set")]
    public void Plan_PortAndBaud_AddedWhenSet()
    {
        var cat = ValidCat(new RigctldLaunchConfig
        {
            Enabled = true, ExecutablePath = "p", ModelNumber = 7, RigPort = "COM9", BaudRate = 19200,
        });

        RigctldLaunchPlan.Evaluate(cat, _ => true).Arguments
            .Should().Equal("-m", "7", "-r", "COM9", "-s", "19200", "-T", "127.0.0.1", "-t", "4600");
    }

    [Theory(DisplayName = "FR-111: T1: every invalid condition launches nothing")]
    [InlineData("missing-path")]
    [InlineData("model-zero")]
    [InlineData("serialcat")]
    [InlineData("cat-off")]
    public void Plan_InvalidCondition_Invalid(string which)
    {
        var cat = which switch
        {
            "model-zero" => ValidCat(new RigctldLaunchConfig { Enabled = true, ExecutablePath = "p", ModelNumber = 0 }),
            "serialcat"  => ValidCat() with { RigModel = "SerialCat" },
            "cat-off"    => ValidCat() with { Enabled = false },
            _            => ValidCat(),
        };

        var plan = RigctldLaunchPlan.Evaluate(cat, _ => which != "missing-path");

        plan.Kind.Should().Be(RigctldLaunchPlanKind.Invalid);
        plan.InvalidReason.Should().NotBeNullOrWhiteSpace();
    }

    [Fact(DisplayName = "FR-111: T1: a config without the launch block is Disabled and logs nothing")]
    public async Task Supervisor_NoLaunchBlock_DisabledAndSilent()
    {
        await using var h = new Harness(new CatConfig { Enabled = true, RigModel = "RigCtld" });
        await h.StartAsync();
        await Poll.WaitForEqualAsync(() => h.Supervisor.State, "Disabled");

        h.Starter.StartCount.Should().Be(0);
        h.Log.Entries.Should().BeEmpty();
    }

    [Fact(DisplayName = "FR-111: T1: enabled but invalid launches nothing and logs exactly one Warning with the reason")]
    public async Task Supervisor_EnabledButInvalid_OneWarning()
    {
        await using var h = new Harness(ValidCat(), fileExists: false);
        await h.StartAsync();
        await Poll.WaitForEqualAsync(() => h.Supervisor.State, "Invalid");
        await h.WaitForPollsAsync(3);

        h.Starter.StartCount.Should().Be(0);
        h.Log.Entries.Where(e => e.Level == LogLevel.Warning).Should().ContainSingle()
            .Which.Message.Should().Contain("does not exist");
    }

    // ── T2: restart back-off ─────────────────────────────────────────────────

    [Fact(DisplayName = "FR-111: T2: three crashes restart after 2, 4 and 8 s, count 3; the delay resets after 10 minutes up")]
    public async Task Supervisor_Crashes_BackoffDoublesThenResets()
    {
        await using var h = new Harness(ValidCat());
        await h.StartAsync();
        await Poll.UntilAsync(() => h.Starter.StartCount == 1);

        foreach (var (expected, n) in new[] { (2, 1), (4, 2), (8, 3) })
        {
            h.Starter.Processes[^1].Exit(1);
            var delay = await h.NextBackoffAsync();
            delay.Should().Be(TimeSpan.FromSeconds(expected));
            h.Release(delay);
            await Poll.UntilAsync(() => h.Starter.StartCount == n + 1);
            h.Supervisor.RestartCount.Should().Be(n);
        }

        // The fourth process stays up for more than 10 minutes, then crashes: back to 2 s.
        h.Time.Advance(TimeSpan.FromMinutes(11));
        h.Starter.Processes[^1].Exit(1);
        var reset = await h.NextBackoffAsync();
        reset.Should().Be(TimeSpan.FromSeconds(2));
        h.Release(reset);
        await Poll.UntilAsync(() => h.Starter.StartCount == 5);
        h.Supervisor.RestartCount.Should().Be(4);
    }

    // ── T3: port in use ──────────────────────────────────────────────────────

    [Fact(DisplayName = "FR-111: T3: a port already listening is never taken over: PortInUse, one Error, nothing started or killed")]
    public async Task Supervisor_PortInUse_NoLaunchOneError()
    {
        await using var h = new Harness(ValidCat(), portListening: true);
        await h.StartAsync();
        await Poll.WaitForEqualAsync(() => h.Supervisor.State, "PortInUse");
        await h.WaitForPollsAsync(3);

        h.Starter.StartCount.Should().Be(0);
        h.Starter.Processes.Should().BeEmpty("no process exists, so none can have been killed");
        h.Log.Entries.Where(e => e.Level == LogLevel.Error).Should().ContainSingle();
    }

    [Fact(DisplayName = "FR-111: T3: a port in use is probed about every 5 s, not every poll")]
    public async Task Supervisor_PortInUse_ProbedEveryFiveSeconds()
    {
        var probes = 0;
        await using var h = new Harness(ValidCat(), portProbe: () => { Interlocked.Increment(ref probes); return true; });
        await h.StartAsync();
        await Poll.WaitForEqualAsync(() => h.Supervisor.State, "PortInUse");
        await h.WaitForPollsAsync(50);
        Volatile.Read(ref probes).Should().Be(1, "many polls passed on a fixed clock, so no second probe");

        h.Time.Advance(TimeSpan.FromSeconds(5));
        await Poll.UntilAsync(() => Volatile.Read(ref probes) == 2, timeoutMessage: () => "no probe after 5 s");
        await h.WaitForPollsAsync(50);
        Volatile.Read(ref probes).Should().Be(2);
    }

    // Spec section 12 (G1) changed the earlier rule "never for the first start".
    [Fact(DisplayName = "FR-140: T27: every child start raises the event once it listens, the first start included")]
    public async Task Supervisor_ListeningEvent_EveryStart()
    {
        const int QuietProbes = 3;   // the child needs a few looks before it listens
        var events      = 0;
        var probesSince = 0;         // probes since the latest start
        var seenStarts  = 0;
        var heardAt     = new ConcurrentQueue<int>();
        Harness? hh = null;
        hh = new Harness(ValidCat(), portProbe: () =>
        {
            var starts = hh!.Starter.StartCount;
            if (starts == 0) return false;   // the in-use check before a start
            if (Interlocked.Exchange(ref seenStarts, starts) != starts) Interlocked.Exchange(ref probesSince, 0);
            return Interlocked.Increment(ref probesSince) > QuietProbes;
        });
        await using var h = hh;
        h.Supervisor.ChildListening += () => { heardAt.Enqueue(Volatile.Read(ref probesSince)); Interlocked.Increment(ref events); };

        await h.StartAsync();
        await Poll.UntilAsync(() => Volatile.Read(ref events) == 1, timeoutMessage: () => "no event for the first start");

        // The restart: the port is free again until the new child is started.
        h.Starter.Processes[0].Exit(1);
        var delay = await h.NextBackoffAsync();
        Interlocked.Exchange(ref seenStarts, -1);
        h.Release(delay);
        await Poll.UntilAsync(() => Volatile.Read(ref events) == 2, timeoutMessage: () => "no event for the restart");

        heardAt.Should().OnlyContain(n => n > QuietProbes, "never before the child listens");
    }

    [Fact(DisplayName = "FR-140: T27: a child that never listens raises nothing")]
    public async Task Supervisor_NeverListens_NoEvent()
    {
        var events = 0;
        await using var h = new Harness(ValidCat());   // the port never listens
        h.Supervisor.ChildListening += () => Interlocked.Increment(ref events);
        await h.StartAsync();
        await Poll.UntilAsync(() => h.Starter.StartCount == 1);

        await h.WaitForPollsAsync(200);   // well past the longest wait for the port

        Volatile.Read(ref events).Should().Be(0);
    }

    // ── T29: a relaunched instance waits for the one it replaces (FR-140) ────

    private sealed class FakePrevious : IPreviousInstance
    {
        private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _waiters;
        public int Waiters => Volatile.Read(ref _waiters);
        public void Exit() => _gone.TrySetResult();
        public Task WaitForExitAsync(CancellationToken ct) { Interlocked.Increment(ref _waiters); return _gone.Task.WaitAsync(ct); }
    }

    [Fact(DisplayName = "FR-140: T29: no port probe and no launch until the previous instance has exited")]
    public async Task Supervisor_WaitsForPreviousInstance()
    {
        var probes   = 0;
        var previous = new FakePrevious();
        await using var h = new Harness(ValidCat(), portProbe: () => { Interlocked.Increment(ref probes); return false; },
            previous: previous);
        await h.StartAsync();
        await Poll.UntilAsync(() => previous.Waiters == 1);

        Volatile.Read(ref probes).Should().Be(0);
        h.Starter.StartCount.Should().Be(0);

        previous.Exit();
        await Poll.UntilAsync(() => h.Starter.StartCount == 1);
    }

    [Fact(DisplayName = "FR-140: T29: the gate completes when the process exits, logs the wait once for all waiters")]
    public async Task Gate_CompletesOnExit_LogsOnce()
    {
        var exited = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var log    = new RigCapturingLogger<PreviousInstanceGate>();
        var gate   = new PreviousInstanceGate(1234, log, (_, _) => exited.Task,
            (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct));

        var first  = gate.WaitForExitAsync(CancellationToken.None);
        var second = gate.WaitForExitAsync(CancellationToken.None);
        first.IsCompleted.Should().BeFalse();
        second.IsCompleted.Should().BeFalse();

        exited.SetResult();
        await Task.WhenAll(first, second).WaitAsync(TimeSpan.FromSeconds(5));

        log.Entries.Should().ContainSingle().Which.Message.Should()
            .Be("Waiting for the previous instance (PID 1234) to exit before using the radio.");
    }

    [Fact(DisplayName = "FR-140: T29: a process that never exits: the gate gives up at 15 s")]
    public async Task Gate_NeverExits_GoesOnAfterTheBound()
    {
        var bound       = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        TimeSpan? asked = null;
        var log  = new RigCapturingLogger<PreviousInstanceGate>();
        var gate = new PreviousInstanceGate(1234, log,
            (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct),
            (d, _) => { asked = d; return bound.Task; });

        var wait = gate.WaitForExitAsync(CancellationToken.None);
        wait.IsCompleted.Should().BeFalse();
        asked.Should().Be(TimeSpan.FromSeconds(15));

        bound.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
        log.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    [Fact(DisplayName = "FR-140: T29: the real process watcher keeps waiting on a live process, until the bound")]
    public async Task Gate_RealWatcher_LiveProcess()
    {
        var bound = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var gate  = new PreviousInstanceGate(Environment.ProcessId, new RigCapturingLogger<PreviousInstanceGate>(),
            delay: (_, _) => bound.Task);

        var wait = gate.WaitForExitAsync(CancellationToken.None);
        wait.IsCompleted.Should().BeFalse("this test process is still running");

        bound.SetResult();
        await wait.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "FR-140: T29: the real process watcher goes on at once when no such process exists")]
    public async Task Gate_RealWatcher_NoSuchProcess()
    {
        var gate = new PreviousInstanceGate(int.MaxValue - 7, new RigCapturingLogger<PreviousInstanceGate>(),
            delay: (_, ct) => Task.Delay(Timeout.InfiniteTimeSpan, ct));

        await gate.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact(DisplayName = "FR-140: T29: an ordinary start waits for nothing and logs nothing")]
    public void Gate_NoRelaunch_CompletedAtOnce()
    {
        var log  = new RigCapturingLogger<PreviousInstanceGate>();
        var gate = new PreviousInstanceGate(null, log);

        gate.WaitForExitAsync(CancellationToken.None).IsCompletedSuccessfully.Should().BeTrue();
        log.Entries.Should().BeEmpty();
    }

    // ── T18: launch change while keyed ───────────────────────────────────────

    [Fact(DisplayName = "FR-111: T18: a launch-field change while keyed waits for the unkey, then restarts")]
    public async Task Supervisor_LaunchChangeWhileKeyed_WaitsForUnkey()
    {
        await using var h = new Harness(ValidCat());
        await h.StartAsync();
        await Poll.UntilAsync(() => h.Starter.StartCount == 1);

        h.Tracker.Set(true);
        await h.Store.SaveAsync(h.Store.Current with
        {
            Cat = ValidCat(new RigctldLaunchConfig
            {
                Enabled = true, ExecutablePath = "rigctld-path", ModelNumber = 2,
            }),
        });

        await Poll.UntilAsync(
            () => h.Log.Entries.Any(e => e.Message.Contains("waiting for the transmitter to unkey")),
            timeoutMessage: () => "the supervisor never reported waiting");
        h.Starter.Processes[0].CloseRequests.Should().Be(0, "the child must not be stopped while keyed");
        h.Starter.StartCount.Should().Be(1);

        h.Tracker.Set(false);
        await Poll.UntilAsync(() => h.Starter.StartCount == 2, timeoutMessage: () => "no restart after the unkey");
        h.Starter.Processes[0].CloseRequests.Should().Be(1);
        h.Starter.Arguments[1].Should().Contain("2");
    }

    [Fact(DisplayName = "FR-111: T18: a daemon stop does not wait for the unkey")]
    public async Task Supervisor_DaemonStopWhileKeyed_DoesNotWait()
    {
        await using var h = new Harness(ValidCat());
        await h.StartAsync();
        await Poll.UntilAsync(() => h.Starter.StartCount == 1);
        h.Tracker.Set(true);

        await h.Supervisor.StopAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5));

        h.Starter.Processes[0].CloseRequests.Should().Be(1);
    }

    // ── harness ──────────────────────────────────────────────────────────────

    private sealed class Harness : IAsyncDisposable
    {
        public ManualTime Time { get; } = new();
        public FakeStarter Starter { get; } = new();
        public RigCapturingLogger<RigctldSupervisor> Log { get; } = new();
        public PttKeyTracker Tracker { get; } = new();
        public RigTestConfigStore Store { get; }
        public RigctldSupervisor Supervisor { get; }

        private readonly ConcurrentQueue<(TimeSpan Duration, TaskCompletionSource Gate)> _parked = new();
        private int _polls;

        public Harness(CatConfig cat, bool fileExists = true, bool portListening = false, Func<bool>? portProbe = null,
            IPreviousInstance? previous = null)
        {
            Store = new RigTestConfigStore(new AppConfig() with { Cat = cat });
            Supervisor = new RigctldSupervisor(
                Store, Starter, Log, Tracker, Time, Delay, _ => fileExists, (_, _) => portProbe?.Invoke() ?? portListening, previous);
        }

        public Task StartAsync() => Supervisor.StartAsync(CancellationToken.None);

        /// <summary>Poll-interval delays complete at once (after a yield); longer delays park on a gate.</summary>
        private async Task Delay(TimeSpan d, CancellationToken ct)
        {
            if (d <= RigctldSupervisor.PollInterval)
            {
                Interlocked.Increment(ref _polls);
                await Task.Yield();
                ct.ThrowIfCancellationRequested();
                return;
            }
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _parked.Enqueue((d, gate));
            using var reg = ct.Register(() => gate.TrySetCanceled(ct));
            await gate.Task;
        }

        public async Task<TimeSpan> NextBackoffAsync()
        {
            await Poll.UntilAsync(() => _parked.Any(p => !p.Gate.Task.IsCompleted),
                timeoutMessage: () => "no back-off delay was requested");
            return _parked.First(p => !p.Gate.Task.IsCompleted).Duration;
        }

        public void Release(TimeSpan duration)
            => _parked.First(p => p.Duration == duration && !p.Gate.Task.IsCompleted).Gate.TrySetResult();

        public Task WaitForPollsAsync(int more)
        {
            var target = Volatile.Read(ref _polls) + more;
            return Poll.UntilAsync(() => Volatile.Read(ref _polls) >= target);
        }

        public async ValueTask DisposeAsync()
        {
            foreach (var p in _parked) p.Gate.TrySetResult();
            await Supervisor.StopAsync(CancellationToken.None);
        }
    }

    private sealed class ManualTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class FakeStarter : IRigctldProcessStarter
    {
        private readonly List<FakeProcess> _processes = new();
        private readonly List<IReadOnlyList<string>> _arguments = new();
        private readonly object _gate = new();

        public int StartCount { get { lock (_gate) return _processes.Count; } }
        public IReadOnlyList<FakeProcess> Processes { get { lock (_gate) return _processes.ToArray(); } }
        public IReadOnlyList<IReadOnlyList<string>> Arguments { get { lock (_gate) return _arguments.ToArray(); } }

        public IRigctldProcess Start(string executablePath, IReadOnlyList<string> arguments, Action<string> onOutput)
        {
            var p = new FakeProcess();
            lock (_gate) { _processes.Add(p); _arguments.Add(arguments); }
            return p;
        }
    }

    private sealed class FakeProcess : IRigctldProcess
    {
        private readonly TaskCompletionSource<int> _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _closeRequests;

        public Task<int> Exited => _exited.Task;
        public int CloseRequests => Volatile.Read(ref _closeRequests);

        /// <summary>A polite close ends the process (as the real child does on SIGTERM).</summary>
        public void RequestClose()
        {
            Interlocked.Increment(ref _closeRequests);
            _exited.TrySetResult(0);
        }

        public void Exit(int code) => _exited.TrySetResult(code);
        public void Kill() => _exited.TrySetResult(-9);
        public void Dispose() { }
    }
}
