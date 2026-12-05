using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Rig;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon.Cat;

/// <summary>
/// Background service that polls rig frequency via <see cref="IRadioConnection"/>
/// and keeps <see cref="CatState"/> up to date (FR-032, FR-034, FR-045).
///
/// <para>
/// Lifecycle:
/// <list type="bullet">
///   <item>If <c>Cat.Enabled = false</c>, sets status to <see cref="CatConnectionStatus.Disabled"/>
///         and waits without opening any port.</item>
///   <item>Otherwise, creates a connection via <see cref="RigModelFactory"/>, connects,
///         and enters the poll loop.</item>
///   <item>Any connection or poll failure is logged at Warning and status set to
///         Error; polling is then <em>suspended</em> — no further attempts are made
///         until a CAT config field changes (port, baud, rigModel, enabled toggle).
///         This ensures the daemon does not hammer an unresponsive radio.</item>
///   <item>Config changes (port, baud, rigModel, enabled toggle) clear the
///         suspension and take effect without a daemon restart.</item>
/// </list>
/// </para>
///
/// <para>
/// Also implements <see cref="ICatTuner"/> (FR-045): <see cref="SetDialFrequencyAsync"/>
/// sends a frequency-set command on the currently active connection and updates
/// <see cref="CatState"/> optimistically.
/// </para>
///
/// <para>
/// Also implements <see cref="ICatPttGate"/> (FR-056, FR-135): <see cref="ICatPttGate.SetPttAsync"/>
/// sends a PTT-set command on the currently active connection, serialised through the
/// same <see cref="_connectionLock"/> gate the poll loop and <see cref="SetDialFrequencyAsync"/>
/// already use, so poll reads, tune commands, and PTT commands can never interleave bytes
/// on the wire (design.md Decision 1 of the <c>cat-tx-ptt</c> change). This is the only
/// component outside <c>CatPollingService</c> permitted to key PTT via CAT — no other
/// component holds a direct reference to the shared <see cref="IRadioConnection"/>.
/// </para>
/// </summary>
public partial class CatPollingService : IHostedService, IAsyncDisposable, ICatTuner, ICatController, ICatPttGate, IRigController
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Settle after open: the pause between a successful <see cref="IRadioConnection.ConnectAsync"/>
    /// and the first <see cref="IRadioConnection.GetDialFrequencyMhzAsync"/> poll, so that anything
    /// the radio or adapter still sends after the connect probe has arrived before the first poll
    /// discards the input buffer.
    ///
    /// <para>
    /// Override to <see cref="TimeSpan.Zero"/> in test subclasses to eliminate
    /// the latency from the unit-test run.
    /// </para>
    /// </summary>
    protected virtual TimeSpan PostConnectSettleDelay => TimeSpan.FromMilliseconds(150);

    /// <summary>The wait between two polls; a test seam (a test replaces it with a gate it opens per poll).</summary>
    protected virtual Task PollDelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, ct);

    private readonly CatState                   _catState;
    private readonly IConfigStore               _configStore;
    private readonly CatEventBus                _catEventBus;
    private readonly ILogger<CatPollingService> _logger;
    private readonly ILoggerFactory             _loggerFactory;

    private CancellationTokenSource? _cts;
    private Task?                    _pollingTask;

    // The active connection; set by the poll loop, read by SetDialFrequencyAsync.
    // Volatile ensures the reference is visible across threads.
    private volatile IRadioConnection? _activeConnection;

    // Serialises concurrent GetDialFrequencyMhzAsync (poll loop) and
    // SetDialFrequencyMhzAsync (HTTP request) on the same IRadioConnection
    // to prevent interleaved command / response sequences (F-006 Root B).
    private readonly SemaphoreSlim _connectionLock = new(1, 1);

    // Set to true by TriggerRetry() (ICatController) when the operator requests
    // an immediate reconnect via POST /api/v1/cat/retry.  The poll loop consumes
    // the flag (clears it and drops suspendedAfterFailure) on its next tick.
    // Volatile ensures the flag is immediately visible to the poll-loop thread
    // without a lock.
    private volatile bool _retryRequested = false;

    // Last values broadcast to clients via _catEventBus.  Promoted from
    // RunAsync-local variables to class fields so SetDialFrequencyAsync can
    // update the comparison baseline after an optimistic tune, allowing the
    // poll loop to publish a correction event when the rig silently ignores
    // the command (F-006 Root C).
    private double?             _lastBroadcastFreq;
    private CatConnectionStatus _lastBroadcastStatus;
    private RigStatusFields?    _lastBroadcastRig;
    private string?             _lastBroadcastReason;
    private string?             _lastBroadcastNote;

    // Rig control (issue #252). All optional so existing callers and tests construct the service
    // exactly as before; with none of them supplied the service behaves as the build before.
    private readonly RigState?        _rigState;
    private readonly PttKeyTracker?   _keyTracker;
    private readonly IServiceProvider? _services;
    private readonly IRigctldLaunchState? _launchState;
    private readonly IPreviousInstance?   _previous;

    // FR-140: how long a live switch away from RigCtld waits for the daemon's own child to go.
    private static readonly TimeSpan ChildGoneStep  = TimeSpan.FromMilliseconds(100);
    private const int                ChildGoneSteps = 50;   // 5 s

    public CatPollingService(
        CatState                    catState,
        IConfigStore                configStore,
        CatEventBus                 catEventBus,
        ILogger<CatPollingService>  logger,
        ILoggerFactory              loggerFactory,
        RigState?                   rigState    = null,
        PttKeyTracker?              keyTracker  = null,
        IServiceProvider?           services    = null,
        IRigctldLaunchState?        launchState = null,
        IPreviousInstance?          previous    = null)
    {
        _previous      = previous;
        _catState      = catState;
        _configStore   = configStore;
        _catEventBus   = catEventBus;
        _logger        = logger;
        _loggerFactory = loggerFactory;
        _rigState      = rigState;
        _keyTracker    = keyTracker;
        _services      = services;
        _launchState   = launchState;
        if (launchState is not null) launchState.ChildListening += OnChildListening;
    }

    /// <summary>
    /// The supervised rigctld was started and listens: ask the poll loop to reconnect, exactly
    /// as POST /api/v1/cat/retry does. Only for an enabled RigCtld transport. A healthy link is not
    /// touched: the request is consumed only by the suspended state, and a successful connect clears it.
    /// </summary>
    private void OnChildListening()
    {
        var cat = _configStore.Current.Cat;
        if (cat is { Enabled: true } && string.Equals(cat.RigModel, "RigCtld", StringComparison.Ordinal))
        {
            _logger.LogInformation("CAT: the daemon's rigctld is listening.");
            _retryRequested = true;
        }
    }

    // ── IHostedService ────────────────────────────────────────────────────────

    /// <summary>
    /// Starts the CAT polling background task.
    /// Returns immediately; polling runs on the thread pool.
    /// </summary>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var cts      = new CancellationTokenSource();
        _cts         = cts;
        _pollingTask = Task.Run(() => RunAsync(cts.Token), CancellationToken.None);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Cancels the poll loop and waits for it to finish (up to 3 seconds).
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        // Atomically take ownership of _cts (same pattern as DisposeAsync) so a
        // concurrent DisposeAsync cannot null the field between the check and
        // CancelAsync (GitHub #181). Whichever caller wins disposes the source.
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null) return;   // never started, or already stopped/disposed

        await cts.CancelAsync().ConfigureAwait(false);

        if (_pollingTask is not null)
        {
            try
            {
                await _pollingTask.WaitAsync(TimeSpan.FromSeconds(3), CancellationToken.None)
                                  .ConfigureAwait(false);
            }
            catch (TimeoutException) { /* loop did not finish in time — acceptable on shutdown */ }
            catch (OperationCanceledException) { /* expected */ }
        }

        cts.Dispose();
    }

    // ── IAsyncDisposable ─────────────────────────────────────────────────────

    public async ValueTask DisposeAsync()
    {
        // Atomically take ownership of _cts so a second call sees null and
        // exits immediately — prevents the double-dispose ObjectDisposedException
        // that arises when the DI container tracks the same CatPollingService
        // instance twice (once via AddSingleton, once via the AddHostedService
        // factory) and calls DisposeAsync on both tracked references (F-003).
        var cts = Interlocked.Exchange(ref _cts, null);
        if (cts is null) return;   // never started, or already disposed

        await cts.CancelAsync().ConfigureAwait(false);

        if (_pollingTask is not null)
        {
            try
            {
                await _pollingTask.WaitAsync(TimeSpan.FromSeconds(3), CancellationToken.None)
                                  .ConfigureAwait(false);
            }
            catch (TimeoutException) { /* loop did not finish in time — acceptable on shutdown */ }
            catch (OperationCanceledException) { /* expected */ }
        }

        cts.Dispose();
    }

    // ── ICatTuner ─────────────────────────────────────────────────────────────

    /// <inheritdoc/>
    public async Task SetDialFrequencyAsync(
        double            frequencyMHz,
        CancellationToken cancellationToken = default)
    {
        var conn = _activeConnection
            ?? throw new InvalidOperationException(
                "No active rig connection — CAT is not yet connected.");

        // Acquire the connection lock so the poll loop cannot interleave its
        // GetDialFrequencyMhzAsync I/O with this set command (F-006 Root B).
        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-check after lock acquisition: _activeConnection may have been
            // nulled by the poll loop's error handler between the fast pre-check
            // above and here (TOCTOU guard).
            conn = _activeConnection
                ?? throw new InvalidOperationException(
                    "No active rig connection — CAT is not yet connected.");

            _logger.LogInformation(
                "CAT: dispatching tune command — {FreqMHz:F3} MHz via {ConnType}.",
                frequencyMHz, conn.GetType().Name);

            await conn.SetDialFrequencyMhzAsync(frequencyMHz, cancellationToken)
                      .ConfigureAwait(false);

            _logger.LogInformation(
                "CAT: tune command sent — {FreqMHz:F3} MHz (rig will confirm on next poll).",
                frequencyMHz);

            // Optimistic update: push the requested frequency to the status bar
            // immediately so the operator sees a response before the next poll
            // cycle confirms it.
            // Also advance _lastBroadcastFreq so the poll loop can detect a rig
            // that silently ignores the command — if the next poll returns the
            // old frequency, HasFreqChanged fires and a correction event is
            // published (F-006 Root C).
            _catState.Update(frequencyMHz, _catState.Status);
            _lastBroadcastFreq = frequencyMHz;
            Publish(_catState.Status, frequencyMHz, CurrentRigFields());
        }
        finally
        {
            _connectionLock.Release();
        }
    }

    // ── ICatPttGate ───────────────────────────────────────────────────────────

    /// <summary>How long a best-effort unkey (after a failed key, or before closing a keyed link) may take.</summary>
    private static readonly TimeSpan BestEffortUnkeyTimeout = TimeSpan.FromSeconds(2);

    // The connection a key was sent on and not yet released; null when nothing is keyed through
    // this gate. Read and written under _connectionLock.
    private IRadioConnection? _keyedOn;

    /// <inheritdoc/>
    /// <remarks>
    /// Acquires the same <see cref="_connectionLock"/> gate the poll loop and
    /// <see cref="SetDialFrequencyAsync"/> use, so a PTT command can never interleave
    /// bytes on the wire with an in-flight poll read or tune command (FR-056).
    /// A key request is refused with <see cref="PttRefusedException"/> when CAT is disabled or not
    /// connected. A release is never refused (FR-135): it is written whenever a connection exists,
    /// whatever the setting says, and only a failed write throws.
    /// </remarks>
    public Task SetPttAsync(bool transmitting, CancellationToken cancellationToken = default)
        => transmitting ? KeyAsync(cancellationToken) : ReleaseAsync();

    private async Task KeyAsync(CancellationToken cancellationToken)
    {
        if (!(_configStore.Current.Cat?.Enabled ?? false))
            throw new PttRefusedException("cat-off");

        if (_activeConnection is null)
            throw new PttRefusedException("cat-not-connected");

        await _connectionLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            // Re-check after lock acquisition: _activeConnection may have been
            // nulled by the poll loop's error handler between the fast pre-check
            // above and here (TOCTOU guard) — same pattern as SetDialFrequencyAsync.
            var conn = _activeConnection ?? throw new PttRefusedException("cat-not-connected");

            _logger.LogInformation(
                "CAT: dispatching PTT command — transmitting=True via {ConnType}.", conn.GetType().Name);

            // Recorded before the command: anything but a refusal may leave the radio keyed.
            _keyedOn = conn;
            PttOutcome? outcome;
            try
            {
                outcome = await SendPttAsync(conn, true, cancellationToken).ConfigureAwait(false);
            }
            catch (PttRefusedException)
            {
                // A refusal means the connection wrote nothing, or has already written the unkey.
                _keyedOn = null;
                throw;
            }
            catch (Exception ex)
            {
                // Anything else may have keyed the radio (a lost acknowledgement, a cancellation),
                // and nothing else would unkey: the controller never saw the key succeed.
                _logger.LogWarning("CAT: the key command failed — {Message}. Sending the unkey.", ex.Message);
                await TryReleaseAsync(conn, "after the failed key").ConfigureAwait(false);
                throw;
            }

            _catState.PttNote = outcome == PttOutcome.SentUnconfirmed ? CatReasons.SentNotConfirmed : null;
            if (outcome == PttOutcome.Confirmed) _catState.TxAlert = null;

            _logger.LogInformation("CAT: PTT command sent — transmitting=True.");
        }
        finally
        {
            PublishNoticesIfChanged();
            _connectionLock.Release();
        }
    }

    private async Task ReleaseAsync()
    {
        // Never cancellable: this is the unkey.
        await _connectionLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            var conn = _activeConnection;
            if (conn is null)
            {
                _catState.PttNote = null;
                _logger.LogWarning(
                    "CAT: there is no connection, so no unkey command can be sent.");
                return;
            }

            _logger.LogInformation(
                "CAT: dispatching PTT command — transmitting=False via {ConnType}.", conn.GetType().Name);
            await ReleaseOnAsync(conn, CancellationToken.None).ConfigureAwait(false);
            _logger.LogInformation("CAT: PTT command sent — transmitting=False.");
        }
        finally
        {
            PublishNoticesIfChanged();
            _connectionLock.Release();
        }
    }

    /// <summary>Unkeys <paramref name="conn"/> and records what it said. Caller holds <see cref="_connectionLock"/>.</summary>
    private async Task<PttOutcome?> ReleaseOnAsync(IRadioConnection conn, CancellationToken cancellationToken)
    {
        _catState.PttNote = null;

        PttOutcome? outcome;
        try
        {
            outcome = await SendPttAsync(conn, false, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            if (ReferenceEquals(_keyedOn, conn)) _catState.TxAlert = CatReasons.StillKeyed;
            throw;
        }

        _keyedOn = null;
        switch (outcome)
        {
            case PttOutcome.StillTransmitting:
                _catState.TxAlert = CatReasons.StillKeyed;
                break;
            case PttOutcome.TransmittingByItself:
                // On the air after our unkey: the operator must see it, whatever keyed it.
                _catState.TxAlert = CatReasons.TransmittingByItself;
                break;
            // null: a connection that reports no outcome returned normally (its own acknowledgement).
            case null or PttOutcome.Confirmed or PttOutcome.SentUnconfirmed:
                _catState.TxAlert = null;
                break;
        }
        return outcome;
    }

    /// <summary>
    /// A best-effort unkey on its own bounded token. A failure is logged and sets the alert, and
    /// never replaces the caller's exception. Caller holds <see cref="_connectionLock"/>.
    /// </summary>
    private async Task TryReleaseAsync(IRadioConnection conn, string when)
    {
        using var timeout = new CancellationTokenSource(BestEffortUnkeyTimeout);
        try
        {
            await ReleaseOnAsync(conn, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                "CAT: the unkey {When} failed — {Message}. The radio may still be transmitting.", when, ex.Message);
        }
    }

    private static async Task<PttOutcome?> SendPttAsync(
        IRadioConnection conn, bool transmitting, CancellationToken cancellationToken)
    {
        if (conn is IPttReportingConnection reporting)
            return await reporting.SetPttReportedAsync(transmitting, cancellationToken).ConfigureAwait(false);

        await conn.SetPttAsync(transmitting, cancellationToken).ConfigureAwait(false);
        return null;
    }

    /// <summary>
    /// Closes a connection the poll loop is giving up. If it was keyed through this gate, the unkey
    /// is written first: once the link is closed the controller's own release has nothing to write to.
    /// </summary>
    private async Task CloseLinkAsync(IRadioConnection connection)
    {
        await _connectionLock.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        try
        {
            if (ReferenceEquals(_keyedOn, connection))
            {
                _logger.LogWarning("CAT: closing the link while the transmitter is keyed — unkeying first.");
                await TryReleaseAsync(connection, "before closing the link").ConfigureAwait(false);
                _keyedOn = null;   // this connection is gone either way
                PublishNoticesIfChanged();
            }
        }
        finally
        {
            _connectionLock.Release();
        }

        await SafeDisconnectAsync(connection).ConfigureAwait(false);
    }

    // ── ICatController ───────────────────────────────────────────────────────

    /// <inheritdoc/>
    /// <remarks>
    /// Thread-safe: the volatile write to <c>_retryRequested</c> is immediately
    /// visible to the poll-loop thread on its next read.  The flag is consumed
    /// (read, cleared, and acted upon) inside the suspension block of
    /// <see cref="RunAsync"/> on the next 200 ms tick.
    /// </remarks>
    public void TriggerRetry()
    {
        _retryRequested = true;
    }

    // ── Core poll loop ────────────────────────────────────────────────────────

    private async Task RunAsync(CancellationToken ct)
    {
        IRadioConnection? connection            = null;
        CatConfig?        lastConfig            = null;
        // Set to true after any connect or poll failure; cleared only when a CAT
        // config field changes or the disabled path is entered.  While set, the
        // loop idles without attempting further connections so the daemon does not
        // hammer an unresponsive radio.
        bool              suspendedAfterFailure = false;
        // FR-136: "connected" is said only once the radio has answered a frequency read.
        bool              announceConnected     = false;
        // FR-140: a reconnect caused by a config change may have to wait for the old rigctld child.
        bool              configChanged         = false;
        bool              previousGone          = _previous is null;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var config = _configStore.Current.Cat ?? new CatConfig();

                // ── Detect config change (task 7.4) ───────────────────────────
                // HasConnectionConfigChanged deliberately excludes LastPolledFrequencyMHz
                // so that the FR-039 persist of the last-polled frequency does not
                // trigger a needless reconnect on every poll cycle (F-010).
                if (lastConfig is not null && HasConnectionConfigChanged(lastConfig, config))
                {
                    _logger.LogInformation(
                        "CAT config changed — reconnecting with new parameters.");
                    suspendedAfterFailure = false;   // operator changed config — allow retry
                    configChanged         = true;
                    if (connection is not null)
                    {
                        _activeConnection = null;
                        await CloseLinkAsync(connection).ConfigureAwait(false);
                        connection = null;
                    }
                }
                lastConfig = config;

                // ── Disabled path ─────────────────────────────────────────────
                // CAT and audio decoding are independent subsystems: an operator may
                // legitimately run CAT without an audio device (frequency display,
                // PTT control, etc.).  The disabled path is entered only when the
                // operator has explicitly set Enabled = false in config.
                // An existing connection is closed when the operator disables CAT.
                if (!config.Enabled)
                {
                    if (connection is not null)
                    {
                        _activeConnection = null;
                        await CloseLinkAsync(connection).ConfigureAwait(false);
                        connection = null;
                    }
                    suspendedAfterFailure = false;   // entering disabled resets failure state
                    _catState.Update(null, CatConnectionStatus.Disabled);
                    EmitIfChanged(null, CatConnectionStatus.Disabled);
                    await Task.Delay(TimeSpan.FromSeconds(1), ct).ConfigureAwait(false);
                    continue;
                }

                // ── Suspended after failure — idle until config changes or retry requested ─
                // A prior connect or poll failure has been logged.  Do not hammer
                // the radio: wait here until HasConnectionConfigChanged clears the
                // flag (see config-change block above) or the operator explicitly
                // requests a retry via ICatController.TriggerRetry().
                // 200 ms keeps the config-change and retry response times short
                // while avoiding a busy-loop.
                if (suspendedAfterFailure)
                {
                    if (_retryRequested)
                    {
                        _retryRequested       = false;
                        suspendedAfterFailure = false;
                        _logger.LogInformation(
                            "CAT: manual retry requested — attempting to reconnect via {RigModel}.",
                            config.RigModel);
                        // Fall through to the connection block below.
                    }
                    else
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(200), ct).ConfigureAwait(false);
                        continue;
                    }
                }

                // ── Validate poll interval ────────────────────────────────────
                var interval = config.PollIntervalSeconds;
                if (interval < 1 || interval > 60)
                {
                    var clamped = Math.Clamp(interval, 1, 60);
                    _logger.LogWarning(
                        "CAT: pollIntervalSeconds {Original} is out of range [1, 60] — clamped to {Clamped}.",
                        interval, clamped);
                    interval = clamped;
                }

                // ── Ensure connected ──────────────────────────────────────────
                if (connection is null || !connection.IsConnected)
                {
                    connection = CreateConnection(config);
                    if (connection is null)
                    {
                        // Unknown rigModel — disable CAT.
                        _catState.Update(null, CatConnectionStatus.Disabled);
                        EmitIfChanged(null, CatConnectionStatus.Disabled);
                        await Task.Delay(RetryDelay, ct).ConfigureAwait(false);
                        continue;
                    }

                    _catState.Update(null, CatConnectionStatus.Connecting);
                    EmitIfChanged(null, CatConnectionStatus.Connecting);

                    // FR-140: not before the instance this one replaces has exited, and not while
                    // the daemon's own rigctld child may still hold the serial port.
                    if (!previousGone)
                    {
                        await _previous!.WaitForExitAsync(ct).ConfigureAwait(false);
                        previousGone = true;
                    }
                    if (configChanged)
                    {
                        configChanged = false;
                        await WaitForChildToGoAsync(config, ct).ConfigureAwait(false);
                    }

                    try
                    {
                        await connection.ConnectAsync(ct).ConfigureAwait(false);
                        _activeConnection = connection; // expose to SetDialFrequencyAsync
                        _retryRequested   = false;      // a pending reconnect request is now satisfied
                        announceConnected = true;
                        _logger.LogInformation(
                            "CAT port opened via {RigModel}.", config.RigModel);

                        // Settle delay — see PostConnectSettleDelay for full rationale.
                        // Must run inside the connected try-block so that an
                        // OperationCanceledException during the delay is handled by
                        // the existing OCE catch rather than the generic Exception catch.
                        await Task.Delay(PostConnectSettleDelay, ct).ConfigureAwait(false);

                        // Issue #252 (FR-112): with the CAT-command PTT method the first command
                        // after every (re)connect unkeys, acknowledgement checked, before the poll
                        // or any other command; a transmission that was running is aborted.
                        await UnkeyAfterConnectAsync(connection, config, ct).ConfigureAwait(false);

                        // Issue #252 (FR-113): capabilities once per connect, one command.
                        await ReadRigCapabilitiesAsync(connection, ct).ConfigureAwait(false);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested)
                    {
                        break;
                    }
                    catch (Exception ex)
                    {
                        // TimeoutException means the port opened but the radio is off or
                        // the CAT cable is disconnected — a normal operator condition, not a
                        // software fault.  Log at Information without the exception object
                        // (no stack trace) and guide the operator toward the real remedy.
                        // All other exceptions (port in use, port not found, …) indicate a
                        // configuration problem and are logged at Warning.
                        if (ex is TimeoutException)
                            _logger.LogInformation(
                                "CAT: no response from radio via {RigModel} — another program may be using " +
                                "the radio's CAT; otherwise check that the radio is on, the cable and the " +
                                "baud rate. Polling suspended; Retry to reconnect.",
                                config.RigModel);
                        else
                            _logger.LogWarning(
                                "CAT: could not connect via {RigModel} — {Message}. " +
                                "Polling suspended; another program may be using the radio's CAT, otherwise " +
                                "check the CAT port settings.",
                                config.RigModel, ex.Message);

                        _catState.FailureReason = CatReasons.For(ex, config, connecting: true);
                        _catState.Update(null, CatConnectionStatus.Error);
                        _activeConnection = null;
                        EmitIfChanged(null, CatConnectionStatus.Error);
                        await CloseLinkAsync(connection).ConfigureAwait(false);
                        connection            = null;
                        suspendedAfterFailure = true;
                        continue;
                    }
                }

                // ── Poll frequency ────────────────────────────────────────────
                // Acquire _connectionLock across the I/O exchange to serialise
                // with any concurrent SetDialFrequencyAsync call (F-006 Root B).
                // If WaitAsync itself is cancelled (ct already fired), the OCE
                // propagates to the outer catch; the lock was never acquired so
                // no Release() is needed.
                try
                {
                    await _connectionLock.WaitAsync(ct).ConfigureAwait(false);
                    double freq;
                    try
                    {
                        freq = await connection.GetDialFrequencyMhzAsync(ct).ConfigureAwait(false);
                        _catState.Update(freq, CatConnectionStatus.Connected);
                        // EmitIfChanged is called while the lock is held so that
                        // _lastBroadcastFreq is updated atomically with respect to
                        // any concurrent SetDialFrequencyAsync (F-006 Root C).
                        EmitIfChanged(freq, CatConnectionStatus.Connected);
                        if (announceConnected)
                        {
                            announceConnected = false;
                            _logger.LogInformation("CAT connected via {RigModel}.", config.RigModel);
                        }
                    }
                    finally
                    {
                        _connectionLock.Release();
                    }

                    // Issue #252 (FR-113): power and mode, each command under its own lock
                    // acquisition; a failed extra read never reaches the failure path below.
                    await PollRigAsync(connection, freq, ct).ConfigureAwait(false);

                    // FR-039: persist last-known frequency across restarts when
                    // changed by ≥ 1 Hz.  ConfigStore I/O is independent of the
                    // rig connection and can safely run outside the lock.
                    var storedLast = _configStore.Current.Cat?.LastPolledFrequencyMHz;
                    if (HasFreqChanged(storedLast, freq))
                    {
                        var updated = _configStore.Current with
                        {
                            Cat = (_configStore.Current.Cat ?? new CatConfig()) with
                            {
                                LastPolledFrequencyMHz = freq
                            }
                        };
                        // Fire-and-forget — a failed persist is not fatal.
                        _ = _configStore.SaveAsync(updated, CancellationToken.None)
                                        .ContinueWith(t => _logger.LogWarning(
                                            "CAT: failed to persist last-known frequency: {Msg}",
                                            t.Exception?.GetBaseException().Message),
                                            TaskContinuationOptions.OnlyOnFaulted);
                    }
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    // Radio became unreachable mid-session — an operator condition,
                    // not a software fault.  Log at Warning (unexpected during a live
                    // session) but without the exception object so no stack trace is
                    // emitted; the message already contains the relevant description.
                    _logger.LogWarning(
                        "CAT: radio connection lost via {RigModel} — {Message}. " +
                        "Polling suspended; another program may be using the radio's CAT, otherwise check " +
                        "the radio, the cable and the baud rate.",
                        config.RigModel, ex.Message);
                    _catState.FailureReason = CatReasons.For(ex, config, connecting: false);
                    _catState.Update(null, CatConnectionStatus.Error);
                    _activeConnection = null;
                    EmitIfChanged(null, CatConnectionStatus.Error);
                    await CloseLinkAsync(connection).ConfigureAwait(false);
                    connection            = null;
                    suspendedAfterFailure = true;
                    continue;
                }

                await PollDelayAsync(TimeSpan.FromSeconds(interval), ct).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
        finally
        {
            _activeConnection = null;
            if (connection is not null)
                await CloseLinkAsync(connection).ConfigureAwait(false);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    /// <summary>The wait between two looks at the rigctld child; a test seam.</summary>
    protected virtual Task ChildGoneDelayAsync(TimeSpan delay, CancellationToken ct) => Task.Delay(delay, ct);

    /// <summary>
    /// A live switch away from <c>RigCtld</c> (FR-140): the child holds the radio's serial port until
    /// the supervisor has stopped it, so wait for that, at most 5 s. Still held then, the open fails
    /// and the page says the port is in use.
    /// </summary>
    private async Task WaitForChildToGoAsync(CatConfig config, CancellationToken ct)
    {
        if (_launchState is null || string.Equals(config.RigModel, "RigCtld", StringComparison.Ordinal))
            return;

        for (var i = 0; i < ChildGoneSteps && _launchState.State is "Starting" or "Running" or "Restarting"; i++)
            await ChildGoneDelayAsync(ChildGoneStep, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Creates the <see cref="IRadioConnection"/> for the given <paramref name="config"/>.
    /// Returns <c>null</c> if the rig model is unrecognised.
    /// Protected virtual to allow injection of test doubles in unit tests.
    /// </summary>
    protected virtual IRadioConnection? CreateConnection(CatConfig config)
    {
        try
        {
            // The logger factory goes with it, or the connection's PTT lines never reach the log.
            return RigModelFactory.Create(config, _loggerFactory);
        }
        catch (ArgumentException ex)
        {
            _logger.LogWarning(
                "CAT: unrecognised rigModel '{RigModel}' — disabling CAT. {Message}",
                config.RigModel, ex.Message);
            return null;
        }
    }

    private static async Task SafeDisconnectAsync(IRadioConnection connection)
    {
        try
        {
            await connection.DisconnectAsync().ConfigureAwait(false);
        }
        catch { /* best-effort */ }
        finally
        {
            (connection as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Emits a <c>cat_status</c> WebSocket event only when frequency changed by ≥ 1 Hz
    /// or connection status changed (D5).
    /// </summary>
    private void EmitIfChanged(double? newFreq, CatConnectionStatus newStatus)
    {
        // The link is down or not yet up: forget the rig reading (issue #252).
        if (newStatus != CatConnectionStatus.Connected) { _rigState?.Clear(); ResetControls(); }

        var freqChanged   = HasFreqChanged(_lastBroadcastFreq, newFreq);
        var statusChanged = _lastBroadcastStatus != newStatus;

        if (!freqChanged && !statusChanged && !NoticesChanged()) return;

        _lastBroadcastFreq   = newFreq;
        _lastBroadcastStatus = newStatus;

        _lastBroadcastRig    = CurrentRigFields();
        Publish(newStatus, newFreq, _lastBroadcastRig);
    }

    private bool NoticesChanged()
        => _lastBroadcastReason != _catState.Reason || _lastBroadcastNote != _catState.PttNote;

    /// <summary>Sends <c>cat_status</c> when only the reason or the PTT note changed (FR-135, FR-136).</summary>
    private void PublishNoticesIfChanged()
    {
        if (NoticesChanged())
            Publish(_catState.Status, _catState.DialFrequencyMHz, CurrentRigFields());
    }

    private void Publish(CatConnectionStatus status, double? freqMHz, RigStatusFields? rig)
    {
        _lastBroadcastReason = _catState.Reason;
        _lastBroadcastNote   = _catState.PttNote;
        _catEventBus.Publish(status, freqMHz, rig, _lastBroadcastReason, _lastBroadcastNote);
    }

    /// <summary>
    /// Returns <c>true</c> only when a field that governs the physical rig
    /// connection has changed.  <see cref="CatConfig.LastPolledFrequencyMHz"/>
    /// is intentionally excluded: it is updated by the FR-039 frequency-persist
    /// path and must not cause a reconnect (F-010).
    /// </summary>
    private static bool HasConnectionConfigChanged(CatConfig prev, CatConfig next)
        => prev.Enabled             != next.Enabled
        || prev.RigModel            != next.RigModel
        || prev.SerialPort          != next.SerialPort
        || prev.BaudRate            != next.BaudRate
        || prev.RigctldHost         != next.RigctldHost
        || prev.RigctldPort         != next.RigctldPort
        || prev.PollIntervalSeconds != next.PollIntervalSeconds;

    private static bool HasFreqChanged(double? prev, double? next)
    {
        if (prev is null && next is null) return false;
        if (prev is null || next is null) return true;
        return Math.Abs(prev.Value - next.Value) * 1_000_000.0 >= 1.0; // ≥ 1 Hz
    }
}
