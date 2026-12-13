using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Daemon.Rigctld;

/// <summary>
/// Hosted service that owns the optional <c>rigctld</c> child (issue #252, FR-111). It starts the
/// child only when the launch plan is Ready, restarts it after a crash with back-off (2 s doubling to
/// 60 s, reset after 10 minutes of uptime), never kills a process it did not start (a port already
/// listening means <c>PortInUse</c>), and on a launch-field change, <c>enabled</c> turning false or a
/// daemon stop closes the child politely and kills it after 2 s. A configuration-caused stop or
/// restart waits until the transmitter is unkeyed (amendment A4); a daemon stop does not wait.
/// Time and process creation are injected, so no test needs a real sleep.
/// </summary>
public sealed class RigctldSupervisor : IHostedService, IAsyncDisposable, IRigctldLaunchState
{
    /// <summary>First restart delay.</summary>
    internal static readonly TimeSpan InitialBackoff = TimeSpan.FromSeconds(2);

    /// <summary>Largest restart delay.</summary>
    internal static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);

    /// <summary>Uptime after which the restart delay starts again from <see cref="InitialBackoff"/>.</summary>
    internal static readonly TimeSpan BackoffResetUptime = TimeSpan.FromMinutes(10);

    /// <summary>Grace period between the polite close and the kill.</summary>
    internal static readonly TimeSpan CloseGrace = TimeSpan.FromSeconds(2);

    /// <summary>How often a port that is already in use is probed again.</summary>
    internal static readonly TimeSpan PortProbeInterval = TimeSpan.FromSeconds(5);

    /// <summary>How often the loop looks at the configuration and the child.</summary>
    internal static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    private const int OutputLinesPerSecond = 10;

    private readonly IConfigStore             _configStore;
    private readonly IRigctldProcessStarter   _starter;
    private readonly IPttKeyState?            _keyState;
    private readonly ILogger<RigctldSupervisor> _logger;
    private readonly TimeProvider             _time;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<string, bool>       _fileExists;
    private readonly Func<string, int, bool>  _isPortListening;
    private readonly IPreviousInstance?       _previous;

    private CancellationTokenSource? _cts;
    private Task?                    _loop;
    private IRigctldProcess?         _child;

    private volatile string _state = "Disabled";
    private int             _restartCount;

    // Output rate limit window.
    private long _outputWindowSecond;
    private int  _outputWindowCount;

    /// <summary>Creates the supervisor; every seam has a production default.</summary>
    public RigctldSupervisor(
        IConfigStore                 configStore,
        IRigctldProcessStarter       starter,
        ILogger<RigctldSupervisor>   logger,
        IPttKeyState?                keyState        = null,
        TimeProvider?                time            = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        Func<string, bool>?          fileExists      = null,
        Func<string, int, bool>?     isPortListening = null,
        IPreviousInstance?           previous        = null)
    {
        _previous        = previous;
        _configStore     = configStore;
        _starter         = starter;
        _logger          = logger;
        _keyState        = keyState;
        _time            = time ?? TimeProvider.System;
        _delay           = delay ?? ((d, ct) => Task.Delay(d, ct));
        _fileExists      = fileExists ?? File.Exists;
        _isPortListening = isPortListening ?? DefaultIsPortListening;
    }

    /// <inheritdoc/>
    public string State => _state;

    /// <inheritdoc/>
    public int RestartCount => Volatile.Read(ref _restartCount);

    /// <inheritdoc/>
    public event Action? ChildListening;

    /// <summary>Longest wait for a started child to listen before the event is given up on.</summary>
    private const int ListenWaitPolls = 50;

    private async Task RaiseWhenListeningAsync(string host, int port, CancellationToken ct)
    {
        try
        {
            for (var i = 0; i < ListenWaitPolls && !ct.IsCancellationRequested; i++)
            {
                if (_isPortListening(host, port))
                {
                    ChildListening?.Invoke();
                    return;
                }
                await _delay(PollInterval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _logger.LogDebug("rigctld listening notification failed: {Message}", ex.Message);
        }
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var cts = new CancellationTokenSource();
        _cts  = cts;
        _loop = Task.Run(() => RunAsync(cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null) return;

        await cts.CancelAsync().ConfigureAwait(false);
        if (_loop is not null)
        {
            try { await _loop.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None).ConfigureAwait(false); }
            catch (TimeoutException) { /* the child is stopped below regardless */ }
            catch (OperationCanceledException) { }
        }

        // A daemon stop never waits for an unkey.
        await StopChildAsync(CancellationToken.None).ConfigureAwait(false);
        cts.Dispose();
    }

    /// <inheritdoc/>
    public async ValueTask DisposeAsync() => await StopAsync(CancellationToken.None).ConfigureAwait(false);

    private async Task RunAsync(CancellationToken ct)
    {
        var backoff       = InitialBackoff;
        var startedAt     = DateTimeOffset.MinValue;
        RigctldLaunchPlan? runningPlan = null;
        CatConfig?        runningCat  = null;
        string?           lastInvalid = null;
        string?           lastPortInUseKey = null;
        var               nextProbe   = DateTimeOffset.MinValue;
        Task<int>?        exited      = null;

        try
        {
            // FR-140: after a restart the old instance's child still listens until that instance is
            // gone; probing before then reads it as someone else's rigctld.
            if (_previous is not null)
                await _previous.WaitForExitAsync(ct).ConfigureAwait(false);

            while (!ct.IsCancellationRequested)
            {
                var cat  = _configStore.Current.Cat ?? new CatConfig();
                var plan = RigctldLaunchPlan.Evaluate(cat, _fileExists);

                if (_child is not null)
                {
                    var changed = plan.Kind != RigctldLaunchPlanKind.Ready
                                  || !plan.Arguments.SequenceEqual(runningPlan!.Arguments)
                                  || cat.RigctldLaunch.ExecutablePath != runningCat!.RigctldLaunch.ExecutablePath;

                    if (changed)
                    {
                        // Amendment A4: a configuration-caused stop waits until the PTT is unkeyed.
                        await WaitUntilUnkeyedAsync(ct).ConfigureAwait(false);
                        await StopChildAsync(ct).ConfigureAwait(false);
                        exited = null;
                        continue;   // next pass starts it again (no back-off) or settles in Disabled/Invalid
                    }

                    if (exited!.IsCompleted)
                    {
                        var code   = exited.Result;
                        var uptime = _time.GetUtcNow() - startedAt;
                        DisposeChild();
                        exited = null;
                        if (uptime >= BackoffResetUptime) backoff = InitialBackoff;

                        _logger.LogWarning(
                            "rigctld exited unexpectedly (exit code {ExitCode}) after {Uptime:0} s; restarting in {Delay:0} s.",
                            code, uptime.TotalSeconds, backoff.TotalSeconds);
                        _state = "Restarting";
                        await _delay(backoff, ct).ConfigureAwait(false);
                        backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, MaxBackoff.TotalSeconds));
                        Interlocked.Increment(ref _restartCount);
                        // Fall through to the start branch on the next pass.
                        continue;
                    }

                    await WaitForExitOrPollAsync(exited, ct).ConfigureAwait(false);
                    continue;
                }

                switch (plan.Kind)
                {
                    case RigctldLaunchPlanKind.Disabled:
                        _state = "Disabled";
                        lastInvalid = null;
                        lastPortInUseKey = null;
                        backoff = InitialBackoff;
                        break;

                    case RigctldLaunchPlanKind.Invalid:
                        _state = "Invalid";
                        if (!string.Equals(lastInvalid, plan.InvalidReason, StringComparison.Ordinal))
                        {
                            lastInvalid = plan.InvalidReason;
                            _logger.LogWarning("rigctld launch is enabled but not started: {Reason}.", plan.InvalidReason);
                        }
                        break;

                    default:
                        lastInvalid = null;
                        var probeKey = $"{cat.RigctldHost}:{cat.RigctldPort}";
                        // A port already known to be in use is probed about every 5 s, not every poll.
                        if (string.Equals(lastPortInUseKey, probeKey, StringComparison.Ordinal)
                            && _time.GetUtcNow() < nextProbe)
                            break;
                        if (_isPortListening(cat.RigctldHost, cat.RigctldPort))
                        {
                            _state = "PortInUse";
                            nextProbe = _time.GetUtcNow() + PortProbeInterval;
                            var key = probeKey;
                            if (!string.Equals(lastPortInUseKey, key, StringComparison.Ordinal))
                            {
                                lastPortInUseKey = key;
                                _logger.LogError(
                                    "rigctld launch skipped: {Host}:{Port} is already listening. " +
                                    "The daemon never takes over or kills a process it did not start.",
                                    cat.RigctldHost, cat.RigctldPort);
                            }
                            break;
                        }

                        lastPortInUseKey = null;
                        _state = "Starting";
                        try
                        {
                            _child = _starter.Start(cat.RigctldLaunch.ExecutablePath, plan.Arguments, OnChildOutput);
                            exited = _child.Exited;
                            runningPlan = plan;
                            runningCat  = cat;
                            startedAt   = _time.GetUtcNow();
                            _state = "Running";
                            // FR-140: every start, the first included, tells the CAT link once the
                            // child listens, so a link that failed before then reconnects by itself.
                            _ = RaiseWhenListeningAsync(cat.RigctldHost, cat.RigctldPort, ct);
                            _logger.LogInformation("rigctld started (model {Model}, port {Port}).",
                                cat.RigctldLaunch.ModelNumber, cat.RigctldPort);
                            continue;
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException)
                        {
                            _logger.LogWarning("rigctld could not be started: {Message}. Retrying in {Delay:0} s.",
                                ex.Message, backoff.TotalSeconds);
                            _state = "Restarting";
                            await _delay(backoff, ct).ConfigureAwait(false);
                            backoff = TimeSpan.FromSeconds(Math.Min(backoff.TotalSeconds * 2, MaxBackoff.TotalSeconds));
                            continue;
                        }
                }

                await _delay(PollInterval, ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            // Daemon stop: StopAsync closes the child.
        }
    }

    private async Task WaitForExitOrPollAsync(Task<int> exited, CancellationToken ct)
    {
        using var poll = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delayTask = _delay(PollInterval, poll.Token);
        await Task.WhenAny(exited, delayTask).ConfigureAwait(false);
        await poll.CancelAsync().ConfigureAwait(false);
        try { await delayTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        ct.ThrowIfCancellationRequested();
    }

    private async Task WaitUntilUnkeyedAsync(CancellationToken ct)
    {
        if (_keyState?.IsKeyed != true) return;
        _logger.LogInformation("rigctld launch change is waiting for the transmitter to unkey.");
        while (_keyState.IsKeyed)
            await _delay(PollInterval, ct).ConfigureAwait(false);
    }

    private async Task StopChildAsync(CancellationToken ct)
    {
        var child = _child;
        if (child is null) return;

        try { child.RequestClose(); } catch (Exception ex) { _logger.LogDebug("rigctld close request failed: {Message}", ex.Message); }

        using var grace = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var delayTask = _delay(CloseGrace, grace.Token);
        var finished  = await Task.WhenAny(child.Exited, delayTask).ConfigureAwait(false);
        await grace.CancelAsync().ConfigureAwait(false);
        try { await delayTask.ConfigureAwait(false); } catch (OperationCanceledException) { }

        if (!ReferenceEquals(finished, child.Exited))
        {
            _logger.LogWarning("rigctld did not close within {Grace:0} s; killing it.", CloseGrace.TotalSeconds);
            try { child.Kill(); } catch (Exception ex) { _logger.LogDebug("rigctld kill failed: {Message}", ex.Message); }
        }
        DisposeChild();
    }

    private void DisposeChild()
    {
        var child = Interlocked.Exchange(ref _child, null);
        try { child?.Dispose(); } catch { /* best effort */ }
    }

    private void OnChildOutput(string line)
    {
        var second = _time.GetUtcNow().ToUnixTimeSeconds();
        if (Interlocked.Exchange(ref _outputWindowSecond, second) != second)
            Volatile.Write(ref _outputWindowCount, 0);
        if (Interlocked.Increment(ref _outputWindowCount) > OutputLinesPerSecond) return;
        _logger.LogDebug("rigctld: {Line}", line);
    }

    private static bool DefaultIsPortListening(string host, int port)
    {
        try
        {
            using var client = new System.Net.Sockets.TcpClient();
            return client.ConnectAsync(host, port).Wait(TimeSpan.FromMilliseconds(500)) && client.Connected;
        }
        catch
        {
            return false;
        }
    }
}
