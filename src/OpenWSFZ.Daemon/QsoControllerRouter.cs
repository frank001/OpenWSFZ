using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Runtime role switcher that wraps <see cref="QsoAnswererService"/>,
/// <see cref="QsoCallerService"/> and <see cref="QsoHoundService"/> and delegates <see cref="IQsoController"/> calls
/// to whichever service is currently active.
///
/// <para>
/// Allows the operator to click "Call CQ" at any time — even when the daemon was
/// started in Answerer mode — without a settings visit or daemon restart.  After the
/// caller QSO completes or is aborted, the active role reverts automatically to the
/// configured role (typically Answerer).
/// </para>
///
/// <para>
/// <see cref="SwitchToCallerAsync"/> is called by <c>POST /api/v1/tx/call-cq</c>.
/// <see cref="QsoCallerService.OnBecameIdle"/> is wired to <see cref="RevertToConfiguredRole"/>
/// in the constructor so that revert happens automatically on QSO completion or abort.
/// </para>
///
/// <para>
/// Owns the Hound mode switch (FR-154): off at every start, never persisted. While it is on, every
/// <see cref="IQsoController"/> call goes to the Hound, and calling CQ, answering, resending and external
/// replies are refused. Switching it off ends the engagement and returns to the configured role.
/// </para>
///
/// <para>
/// Registered in DI as both <see cref="IQsoController"/> and <see cref="QsoControllerRouter"/>
/// so that WebApp route handlers can resolve the concrete type when they need
/// <see cref="SwitchToCallerAsync"/>.
/// </para>
/// </summary>
public sealed class QsoControllerRouter : IQsoController, IQsoRoleSwitcher, IExternalReplyTarget, IHoundModeController
{
    private readonly QsoAnswererService           _answerer;
    private readonly QsoCallerService             _caller;
    private readonly QsoRole                      _configuredRole;
    private          QsoRole                      _activeRole;
    private readonly IConfigStore                 _configStore;
    private readonly ITxEventBus                  _txEventBus;
    private readonly ILogger<QsoControllerRouter> _logger;
    private readonly QsoHoundService?             _hound;
    private volatile bool                         _houndMode;
    private readonly SemaphoreSlim                _houndGate = new(1, 1);

    /// <summary>How long the switch waits for a transmission to stop after an abort.</summary>
    private static readonly TimeSpan StopDeadline = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Initialises the router, determines the configured role from <paramref name="configStore"/>,
    /// and sets the initial <see cref="QsoAnswererService.IsActive"/> /
    /// <see cref="QsoCallerService.IsActive"/> flags.
    /// </summary>
    public QsoControllerRouter(
        QsoAnswererService           answerer,
        QsoCallerService             caller,
        IConfigStore                 configStore,
        ITxEventBus                  txEventBus,
        ILogger<QsoControllerRouter> logger,
        QsoHoundService?             hound = null)
    {
        _hound       = hound;
        _answerer    = answerer;
        _caller      = caller;
        _configStore = configStore;
        _txEventBus  = txEventBus;
        _logger      = logger;

        // Determine the configured role from the persisted config.
        _configuredRole = (configStore.Current.Tx?.Role ?? TxRole.Answerer) == TxRole.Caller
            ? QsoRole.Caller
            : QsoRole.Answerer;
        _activeRole = _configuredRole;

        // Enforce initial IsActive flags based on the configured role.
        // (The factory lambdas in Program.cs also set these, but set them here too
        // for safety so tests that construct the router directly get correct behaviour.)
        _answerer.IsActive = (_configuredRole == QsoRole.Answerer);
        _caller.IsActive   = (_configuredRole == QsoRole.Caller);

        // Wire the revert callback so that after any caller QSO ends, the active role
        // is automatically switched back to the configured role.
        _caller.OnBecameIdle = RevertToConfiguredRole;
    }

    // ── IQsoController delegation ─────────────────────────────────────────────

    private IQsoController ActiveController =>
        _activeRole switch
        {
            QsoRole.Hound  => _hound!,
            QsoRole.Caller => _caller,
            _              => _answerer,
        };

    /// <inheritdoc/>
    /// <remarks>
    /// Returns the ACTIVE role (transient, may differ from the configured role during a
    /// Call CQ session) so that all HTTP status responses and WS events are consistent.
    /// The configured role is available only from the persisted config via
    /// <c>GET /api/v1/config</c> — it is not surfaced through this property.
    /// </remarks>
    public QsoRole Role => _activeRole;

    /// <inheritdoc/>
    public QsoState State => ActiveController.State;

    /// <inheritdoc/>
    public string? Partner => ActiveController.Partner;

    /// <inheritdoc/>
    public string? LastTxMessage => ActiveController.LastTxMessage;

    /// <inheritdoc/>
    public bool Keying => ActiveController.Keying;

    /// <inheritdoc/>
    public bool SessionArmed => ActiveController.SessionArmed;

    /// <inheritdoc/>
    public Task AbortAsync(CancellationToken ct = default)
        => ActiveController.AbortAsync(ct);

    /// <summary>
    /// Resend last (#314): to the active service while a QSO is in a Wait* state; after a completion (the
    /// active service Idle) to the answerer, which owns the register's completions.
    /// </summary>
    /// <remarks>Refused in Hound mode: a Hound message is never sent again by hand (FR-158).</remarks>
    public Task<QsoResendResult> ResendLastAsync(CancellationToken ct = default)
        => _houndMode
            ? Task.FromResult(new QsoResendResult(false, "nothing-to-resend"))
            : ActiveController.State == QsoState.Idle
                ? _answerer.ResendLastAsync(ct)
                : ActiveController.ResendLastAsync(ct);

    public DateTimeOffset? ResendArmedUtc => _answerer.ResendArmedUtc ?? _caller.ResendArmedUtc;

    /// <inheritdoc/>
    public Task GracefulStopAsync(CancellationToken ct = default)
        => ActiveController.GracefulStopAsync(ct);

    /// <inheritdoc/>
    public Task AnswerCqAsync(
        string callsign, double frequencyHz, DateTimeOffset cqCycleStart, CancellationToken ct)
        => ActiveController.AnswerCqAsync(callsign, frequencyHz, cqCycleStart, ct);

    /// <inheritdoc/>
    public Task SelectResponderAsync(
        string callsign, double frequencyHz, DateTimeOffset responseCycleStart, CancellationToken ct)
        => ActiveController.SelectResponderAsync(callsign, frequencyHz, responseCycleStart, ct);

    /// <inheritdoc/>
    /// <remarks>
    /// D-CALLER-012: mid-exchange jump-in always uses the answerer service.
    /// If the active role is Caller, the router switches to Answerer here so that
    /// <see cref="QsoAnswererService.HandleIdleAsync"/> fires with <c>IsActive = true</c>.
    /// Phase 1 supports answerer-configured roles; for caller-configured roles the
    /// switch may race with the <c>OnBecameIdle</c> revert — document as untested.
    /// </remarks>
    public Task EngageAtAsync(
        string partnerCallsign,
        double frequencyHz,
        DateTimeOffset theirCycleStart,
        EngagePoint point,
        string rawPayload,
        int snr,
        CancellationToken ct)
    {
        if (_houndMode)
            return Task.CompletedTask;

        // Switch to answerer if currently active as caller.
        if (_activeRole != QsoRole.Answerer)
        {
            _logger.LogInformation(
                "QsoControllerRouter: switching to Answerer for mid-exchange jump-in (D-CALLER-012).");
            _caller.IsActive   = false;
            _answerer.IsActive = true;
            _activeRole        = QsoRole.Answerer;
        }

        return _answerer.EngageAtAsync(partnerCallsign, frequencyHz, theirCycleStart, point, rawPayload, snr, ct);
    }

    // ── IExternalReplyTarget (external-reporting, gridtracker-udp-reporting) ──────

    /// <inheritdoc/>
    /// <remarks>
    /// Routes by the currently ACTIVE role (not the configured role), consistent with
    /// <see cref="Role"/>'s own remarks: when the active role is Answerer, delegates to
    /// <see cref="QsoAnswererService.TryEngageExternal"/>; when Caller, delegates to
    /// <see cref="QsoCallerService.TryEngageExternalResponder"/>.
    /// </remarks>
    public Task<bool> TryEngageAsync(string callsign, CancellationToken ct = default)
    {
        // FR-154: in Hound mode only the operator picks a station.
        if (_houndMode)
        {
            _logger.LogInformation("QsoControllerRouter: ignoring an external reply while Hound mode is on.");
            return Task.FromResult(false);
        }

        return _activeRole == QsoRole.Caller
            ? _caller.TryEngageExternalResponder(callsign, ct)
            : _answerer.TryEngageExternal(callsign, ct);
    }

    // ── IHoundModeController (FR-154, FR-155) ─────────────────────────────────

    /// <inheritdoc/>
    public bool IsHoundMode => _houndMode;

    /// <inheritdoc/>
    public async Task<bool> SetHoundModeAsync(bool enabled, CancellationToken ct = default)
    {
        if (_hound is null) return false;

        await _houndGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (enabled == _houndMode) return true;

            if (enabled)
            {
                // Set first: from here on nothing new is started through the router, and the other roles stay inactive.
                _houndMode         = true;
                _answerer.IsActive = false;
                _caller.IsActive   = false;
                await _answerer.AbortAsync(ct).ConfigureAwait(false);
                await _caller.AbortAsync(ct).ConfigureAwait(false);
                if (!await WaitForIdleAsync(() => _answerer.State == QsoState.Idle && _caller.State == QsoState.Idle, ct)
                        .ConfigureAwait(false))
                {
                    _houndMode         = false;
                    _answerer.IsActive = _activeRole == QsoRole.Answerer;
                    _caller.IsActive   = _activeRole == QsoRole.Caller;
                    return false;
                }
                _activeRole = QsoRole.Hound;
            }
            else
            {
                await _hound.AbortAsync(ct).ConfigureAwait(false);
                if (!await WaitForIdleAsync(() => _hound.State == QsoState.Idle, ct).ConfigureAwait(false))
                    return false;
                _activeRole        = _configuredRole;
                _houndMode         = false;
                _answerer.IsActive = _configuredRole == QsoRole.Answerer;
                _caller.IsActive   = _configuredRole == QsoRole.Caller;
            }

            // Either way the switch leaves TX disarmed: nothing starts until the operator acts.
            var tx = _configStore.Current.Tx ?? new TxConfig();
            await _configStore.SaveAsync(_configStore.Current with { Tx = tx with { AutoAnswer = false } }, ct)
                .ConfigureAwait(false);

            _logger.LogInformation("QsoControllerRouter: Hound mode {State}.", enabled ? "on" : "off");
            PublishIdle(autoAnswerEnabled: false);
            return true;
        }
        finally
        {
            _houndGate.Release();
        }
    }

    /// <inheritdoc/>
    public async Task<HoundEngageResult> EngageFoxAsync(
        string message, DateTimeOffset cycleStart, bool confirmed, CancellationToken ct = default)
    {
        await _houndGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_hound is null || !_houndMode)
                return new HoundEngageResult(false, "hound-mode-off");

            // Checked before any abort: a refused pick leaves a running engagement alone.
            var result = _hound.Prepare(message, cycleStart, confirmed, out var engagement);
            if (!result.Accepted) return result;

            await _hound.AbortAsync(ct).ConfigureAwait(false);
            var abortsBefore = _hound.AbortCount;   // an operator abort from here on must win over this start
            if (!await WaitForIdleAsync(() => _hound.State == QsoState.Idle, ct).ConfigureAwait(false)
                || !_hound.Start(engagement!, abortsBefore))
                return new HoundEngageResult(false, "busy");

            return result;
        }
        finally
        {
            _houndGate.Release();
        }
    }

    private static async Task<bool> WaitForIdleAsync(Func<bool> idle, CancellationToken ct)
    {
        var deadline = DateTimeOffset.UtcNow + StopDeadline;
        while (!idle())
        {
            if (DateTimeOffset.UtcNow >= deadline) return false;
            await Task.Delay(10, ct).ConfigureAwait(false);
        }
        return true;
    }

    // ── Router-specific ───────────────────────────────────────────────────────

    /// <summary>
    /// Switches the active role to Caller and arms <c>AutoAnswer</c>:
    /// <list type="number">
    ///   <item>If the answerer is currently active and not Idle, aborts it.</item>
    ///   <item>Deactivates the answerer (<see cref="QsoAnswererService.IsActive"/> = false)
    ///         and activates the caller (<see cref="QsoCallerService.IsActive"/> = true).</item>
    ///   <item>Saves <c>AutoAnswer = true</c> in the config store so the caller's
    ///         <c>HandleIdleAsync</c> fires on the next FT8 cycle.</item>
    /// </list>
    /// If the active role is already Caller, only step 3 is performed (idempotent).
    /// Refused (nothing happens) while Hound mode is on (FR-154).
    /// </summary>
    public async Task SwitchToCallerAsync(CancellationToken ct = default)
    {
        if (_houndMode)
        {
            _logger.LogInformation("QsoControllerRouter: Call CQ refused while Hound mode is on.");
            return;
        }

        if (_activeRole == QsoRole.Answerer)
        {
            // Abort the answerer if a QSO is in progress.
            if (_answerer.State != QsoState.Idle)
            {
                _logger.LogInformation(
                    "QsoControllerRouter: aborting answerer before switching to caller.");
                await _answerer.AbortAsync(ct).ConfigureAwait(false);
            }

            _answerer.IsActive = false;
            _caller.IsActive   = true;
            _activeRole        = QsoRole.Caller;

            _logger.LogInformation("QsoControllerRouter: active role switched to Caller.");
        }

        // Arm AutoAnswer so the caller transmits CQ on the next batch.
        var currentTx = _configStore.Current.Tx ?? new TxConfig();
        await _configStore.SaveAsync(
            _configStore.Current with { Tx = currentTx with { AutoAnswer = true } }, ct)
            .ConfigureAwait(false);
    }

    // ── Private ───────────────────────────────────────────────────────────────

    /// <summary>
    /// Called by <see cref="QsoCallerService.OnBecameIdle"/> after a caller QSO
    /// completes or is aborted.  Reverts the active role to the configured role and
    /// publishes a synthetic <c>txState</c> WS event so connected browsers immediately
    /// update their TX panel without waiting for the next answerer batch.
    /// </summary>
    private void RevertToConfiguredRole()
    {
        // A caller aborted by the Hound switch must not take the role back from the Hound.
        if (_houndMode || _configuredRole == _activeRole)
            return; // already at configured role — nothing to do

        _logger.LogInformation(
            "QsoControllerRouter: caller QSO ended — reverting active role to {Role}.",
            _configuredRole);

        if (_configuredRole == QsoRole.Answerer)
        {
            _caller.IsActive   = false;
            _answerer.IsActive = true;
        }
        // (If configured role is Caller, stay as Caller — no revert needed.)

        _activeRole = _configuredRole;

        // Broadcast a synthetic txState so the frontend knows the role reverted.
        // autoAnswerEnabled: SafeAbortToIdleAsync already saved false; read current state.
        PublishIdle(_configStore.Current.Tx?.AutoAnswer ?? false);
    }

    private void PublishIdle(bool autoAnswerEnabled)
        => _txEventBus.Publish(
            state:             "Idle",
            role:              _activeRole.ToString().ToLowerInvariant(),
            partner:           null,
            autoAnswerEnabled: autoAnswerEnabled,
            abortReason:       null,
            keying:            false); // no session is running here — never mid-keying
}
