using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Background service that drives the FT8 QSO caller state machine (qso-caller feature).
///
/// <para>
/// On each decode cycle the service reads a batch of <see cref="DecodeResult"/> items from
/// a shared <c>Channel</c> (fed by the main decode pump) and advances the caller state machine:
/// </para>
/// <list type="table">
///   <item><term>Idle</term><description>When armed, transmit <c>CQ {callsign} {grid}</c>.</description></item>
///   <item><term>WaitAnswer</term><description>Scan for a response to our CQ; select partner and transmit report.</description></item>
///   <item><term>WaitRr73</term><description>Await partner's <c>R+{report}</c>; send <c>RR73</c> to complete.</description></item>
/// </list>
///
/// <para>
/// <c>CallerPartnerSelect = First</c>: auto-engage the first responder.
/// <c>CallerPartnerSelect = None</c>: operator clicks a highlighted decode-table row;
/// <see cref="SelectResponderAsync"/> stores the pending responder and wakes the service.
/// </para>
///
/// <para>
/// All watchdog, retry, ADIF-logging, H6 AP decode, and HoldTxFreq mechanics are
/// identical to <see cref="QsoAnswererService"/>.
/// </para>
///
/// <para>
/// Registered in DI only when <c>TxConfig.Role == TxRole.Caller</c>; the answerer
/// is not instantiated in that case (D3 in design.md).
/// </para>
/// </summary>
public sealed class QsoCallerService : BackgroundService, IQsoController
{
    // ── Private state ─────────────────────────────────────────────────────────

    private readonly ChannelReader<DecodeBatch> _decodeChannel;
    private readonly IConfigStore                               _configStore;
    private readonly IPttController                             _pttController;
    private readonly ITxEventBus                                 _txEventBus;
    private readonly AudioOffsetEventBus                        _audioOffsetEventBus;
    private readonly ILogger<QsoCallerService>                  _logger;
    private readonly Ft8AudioSynthesiser                        _synthesiser = new();
    // D-CALLER-021: used by TransmitAsync's window-boundary truncation. Defaults to
    // TimeProvider.System (production behaviour identical to DateTimeOffset.UtcNow); only
    // overridden by the internal test constructor so tests can control "seconds into window"
    // deterministically, mirroring QsoAnswererService's identical _timeProvider field.
    private readonly TimeProvider                                _timeProvider;

    // Issues #313 and #314: the shared register, the resend scheduler, the phase of our last TX.
    private RecentQsoRegister  _register;
    private ResendScheduler?   _resendSched;
    private bool?              _lastOwnPhaseIsA;

    /// <summary>Test seam: the wait before an armed resend fires.</summary>
    internal Func<TimeSpan, CancellationToken, Task>? ResendDelay { get; set; }

    private ResendScheduler Resend
        => _resendSched ??= new ResendScheduler(_timeProvider, (d, ct) => (ResendDelay ?? Task.Delay)(d, ct), () => _txEventBus.PublishStateChanged());

    /// <summary>The register shared with the answerer and the save endpoint (set by the DI wiring).</summary>
    internal RecentQsoRegister Register { get => _register; set => _register = value; }
    private readonly IAdifLogWriter                              _adifLog;
    private readonly IApConstraintSink?                         _decoder;
    // D-013: live CAT state for resolving the true dial frequency at QSO-completion time
    // (WebApp.ResolveEffectiveFrequency's tier 1); null means CAT genuinely not wired up.
    private readonly ICatState?                                  _catState;
    // decode-panel-filtering: consulted once at the responder-selection decision point in
    // HandleWaitAnswerAsync and SelectResponderAsync; null behaves as fully unfiltered (no
    // regression for callers that don't supply one — mirrors D-013's ICatState? posture).
    private readonly IDecodeFilterStore?                         _decodeFilterStore;
    // engagement-target-validation: consulted in the First-mode auto-engage responder loop in
    // HandleWaitAnswerAsync before treating a reply as the active partner; null behaves as
    // always-Allowed (no regression for callers that don't supply one).
    private readonly IEngagementTargetValidator?                 _engagementValidator;

    // Volatile: readable from the HTTP handler thread without a lock.
    private volatile CallerState _callerState = CallerState.Idle;
    private volatile string?     _partner     = null;
    // Partner's grid, captured from the CQ-answer message that engaged them (First-mode) or
    // re-derived from the recorded decode at selection time (None-mode). Null when the
    // responder answered with a bare signal report instead of a grid — normal FT8 behaviour,
    // not a gap. Written to ADIF.log's GRIDSQUARE field via QsoRecord.PartnerGrid.
    private string?              _partnerGrid = null;

    // True only while TransmitAsync is inside its KeyDownAsync call (dev-task
    // 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A). Volatile for the same
    // reason as _callerState/_partner — read from the HTTP handler thread via Keying.
    private volatile bool _keying;

    /// <summary>
    /// When <see langword="false"/>, <see cref="HandleIdleAsync"/> returns immediately without
    /// initiating any new CQ session.  Managed by <see cref="QsoControllerRouter"/>; defaults
    /// to <see langword="true"/> so unit tests and the single-role startup path work without a router.
    /// </summary>
    internal bool IsActive { get; set; } = true;

    /// <summary>
    /// Optional callback invoked by <see cref="SafeAbortToIdleAsync"/> after the service
    /// transitions to <see cref="CallerState.Idle"/>.  Set by <see cref="QsoControllerRouter"/>
    /// to revert the active role back to Answerer after a caller QSO completes or is aborted.
    /// </summary>
    internal Action? OnBecameIdle;

    // Per-session TX state.
    private int      _lastTxFreqHz  = 0;
    private string   _rstRcvd       = "+00";
    // TX-D04: the real formatted report last transmitted (e.g. "-07"), persisted so the WaitRr73
    // retry path (RetryOrAbortAsync) and the ADIF RstSent field reuse the exact value chosen at
    // ExecuteTxReportAsync time rather than recomputing (or fabricating) a new one.
    private string   _rstSent       = "+00";
    // fix-tx-transcript-real-message (TX-D05): the exact text of the last message actually
    // passed to TransmitAsync (CQ, signal report, or RR73), mirroring QsoAnswererService's
    // existing _lastTxMessage. Surfaced externally via LastTxMessage so the frontend can show
    // the real transmitted content instead of its static per-state template.
    private string?  _lastTxMessage = null;
    private int      _retryCount    = 0;
    private bool     _skipNextRetry = false;
    private DateTime _qsoStartUtc   = DateTime.MinValue;

    // ── late-batches-in-qso (batch 2 / 3 decodes used in a QSO) ───────────────
    // Only a batch 1 is a cycle. A supplementary batch counts as heard: it may cause a message-driven transition and
    // its reply goes out at once only if it can still start whole (<= S + 2.36 s); otherwise it is held and sent by the
    // first later batch 1 of the reply's parity. Touched only on the service loop's thread.
    private DateTimeOffset _lastBatch1Cycle = DateTimeOffset.MinValue; // newest cycle whose batch 1 was processed (stale guard)
    private DateTimeOffset _transitionCycle = DateTimeOffset.MinValue; // cycle in which a message-driven transition was made (already-answered guard)
    private DeferredTx?    _deferred;                                  // the held reply, if any

    // Phase-aware pending-responder for SelectResponderAsync (None mode).
    // Mirrors _pendingTargetCallsign in QsoAnswererService.
    private readonly object  _stateLock                   = new();
    private string?          _pendingResponderCallsign;
    private double           _pendingResponderFrequencyHz;
    private bool             _pendingResponderIsAPhase;
    private DateTimeOffset   _pendingResponderSetAt;
    // Grid recovered from the responder's original CQ-answer message (re-derived from
    // _recentResponderDecodes at selection time — see SelectResponderAsync). Null when the
    // responder answered with a bare signal report instead of a grid (normal FT8 behaviour).
    private string?          _pendingResponderGrid;
    // TX-D04: the responder's real measured Snr, re-derived from _recentResponderDecodes at the
    // same selection point as _pendingResponderGrid above (sibling field, identical pattern).
    // Null only if the responder's decode was somehow never recorded — see SelectResponderAsync.
    private int?             _pendingResponderSnr;

    // decode-panel-filtering: the most recently observed DecodeResult for each responder
    // callsign seen this WaitAnswer session (CallerPartnerSelectMode.None path), keyed by
    // callsign. Lets SelectResponderAsync — which receives only a callsign, not a DecodeResult
    // — evaluate the active filter at the moment of operator selection. A callsign absent from
    // this map (e.g. a caller that bypasses the normal decode-batch path) fails open, matching
    // every other "unresolved data" case in this feature. Cleared on every return to Idle.
    private readonly Dictionary<string, DecodeResult> _recentResponderDecodes =
        new(StringComparer.OrdinalIgnoreCase);

    // The slot each of those decodes was heard in, by the same key (FR-132). A row of the partial pass exists INSIDE its slot, so "the last
    // completed slot" computed from the clock is not it.
    private readonly Dictionary<string, DateTimeOffset> _recentResponderCycles = new(StringComparer.OrdinalIgnoreCase);

    private volatile CancellationTokenSource _txCts = new();
    private volatile bool _operatorAbortRequested;

    /// <summary>
    /// Set by <see cref="GracefulStopAsync"/> (f-004-operator-visibility-improvements,
    /// design.md Decision 2b). Mirrors <see cref="_operatorAbortRequested"/> but drives a
    /// graceful stop rather than an immediate one: checked in <see cref="ProcessBatchAsync"/>
    /// alongside the existing <c>_txCts.IsCancellationRequested</c> check, never inside
    /// <see cref="TransmitAsync"/> — so an in-progress TX sample is never interrupted.
    /// </summary>
    private volatile bool _gracefulStopRequested;

    // Dedicated abort signal used by ReadNextBatchAsync in the Idle/WaitAnswer path.
    // Token.Register on _txCts.Token has ordering fragility (volatile reference swap);
    // a TCS set directly by AbortAsync is simpler and provably correct.
    // Reset to a fresh TCS in SafeAbortToIdleAsync so subsequent sessions can abort.
    private volatile TaskCompletionSource _abortTcs =
        new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    // Non-null only in unit tests — avoids 60-second watchdog waits.
    private readonly TimeSpan? _watchdogDurationOverride;

    /// <summary>
    /// Written by <see cref="SelectResponderAsync"/> so the background loop wakes up
    /// without waiting for the next regular decode batch.
    /// Exposed as <c>internal</c> so unit tests can drain it to avoid phase-dependent races.
    /// </summary>
    internal readonly Channel<DecodeBatch> _wakeupChannel =
        Channel.CreateUnbounded<DecodeBatch>(
            new UnboundedChannelOptions { SingleWriter = false, SingleReader = true });

    // ── Constructors ──────────────────────────────────────────────────────────

    /// <summary>Production constructor — all dependencies from DI.</summary>
    public QsoCallerService(
        ChannelReader<DecodeBatch>  decodeChannel,
        IConfigStore                configStore,
        IPttController              pttController,
        ITxEventBus                 txEventBus,
        IAdifLogWriter              adifLog,
        AudioOffsetEventBus         audioOffsetEventBus,
        ILogger<QsoCallerService>   logger,
        IApConstraintSink?          decoder = null,
        ICatState?                  catState = null,
        IDecodeFilterStore?         decodeFilterStore = null,
        IEngagementTargetValidator? engagementValidator = null)
    {
        _decodeChannel       = decodeChannel;
        _configStore         = configStore;
        _pttController       = pttController;
        _txEventBus          = txEventBus;
        _audioOffsetEventBus = audioOffsetEventBus;
        _adifLog             = adifLog;
        _logger              = logger;
        _decoder             = decoder;
        _catState            = catState;
        _decodeFilterStore   = decodeFilterStore;
        _engagementValidator = engagementValidator;
        _timeProvider        = TimeProvider.System;
        _register            = new RecentQsoRegister(BandTable.DeriveBand, _timeProvider);
    }

    /// <summary>
    /// Test constructor — allows watchdog duration override, and (f-003-ap-assist-nonstandard-
    /// callsigns) an optional <see cref="IApConstraintSink"/> so tests can verify H6 AP
    /// constraint arming without waiting through the production watchdog duration. Also accepts
    /// an optional <see cref="ICatState"/> (D-013) so tests can exercise the live-CAT
    /// dial-frequency resolution path without waiting through the real watchdog duration, and an
    /// optional <see cref="TimeProvider"/> override (D-CALLER-021) so tests can exercise
    /// <c>TransmitAsync</c>'s window-boundary truncation deterministically.
    /// </summary>
    internal QsoCallerService(
        ChannelReader<DecodeBatch>  decodeChannel,
        IConfigStore                configStore,
        IPttController              pttController,
        ITxEventBus                 txEventBus,
        IAdifLogWriter              adifLog,
        AudioOffsetEventBus         audioOffsetEventBus,
        ILogger<QsoCallerService>   logger,
        TimeSpan                    watchdogDurationOverride,
        IApConstraintSink?          decoder = null,
        ICatState?                  catState = null,
        IDecodeFilterStore?         decodeFilterStore = null,
        TimeProvider?               timeProvider = null,
        IEngagementTargetValidator? engagementValidator = null)
        : this(decodeChannel, configStore, pttController, txEventBus, adifLog, audioOffsetEventBus, logger, decoder, catState, decodeFilterStore, engagementValidator)
    {
        _watchdogDurationOverride = watchdogDurationOverride;
        _timeProvider             = timeProvider ?? TimeProvider.System;
        _register                 = new RecentQsoRegister(BandTable.DeriveBand, _timeProvider);
    }

    // ── IQsoController ───────────────────────────────────────────────────────

    /// <summary>
    /// Maps <see cref="CallerState"/> to the nearest <see cref="QsoState"/> proxy (design.md D8).
    /// TODO: remove this mapping when QsoState is renamed to AnswererState and the interface
    ///       is updated to use a role-discriminated state type.
    /// </summary>
    public QsoState State => _callerState switch
    {
        CallerState.Idle        => QsoState.Idle,
        CallerState.TxCq        => QsoState.TxAnswer,    // nearest: TX active
        CallerState.WaitAnswer  => QsoState.WaitReport,  // nearest: waiting for partner
        CallerState.TxReport    => QsoState.TxReport,
        CallerState.WaitRr73    => QsoState.WaitRr73,
        CallerState.TxRr73      => QsoState.Tx73,
        CallerState.QsoComplete => QsoState.QsoComplete,
        _                       => QsoState.Idle,
    };

    /// <inheritdoc/>
    public string? Partner => _partner;

    /// <inheritdoc/>
    public string? LastTxMessage => _lastTxMessage;

    /// <inheritdoc/>
    public QsoRole Role => QsoRole.Caller;

    /// <inheritdoc/>
    public bool Keying => _keying;

    /// <inheritdoc/>
    public async Task AbortAsync(CancellationToken ct = default)
    {
        _resendSched?.Cancel();   // abort also cancels an armed Resend last (#314)
        ClearQueuedReply();       // and a queued row reply (FR-132)
        if (_callerState == CallerState.Idle) return;

        _logger.LogInformation(
            "QsoCallerService: abort requested (HTTP) — partner: {Partner}, state: {State}.",
            _partner, _callerState);

        _operatorAbortRequested = true;
        _txCts.Cancel();
        // Signal the dedicated TCS so ReadNextBatchAsync wakes up from the Idle/WaitAnswer
        // Task.WhenAny even though _txCts is not directly linked there.
        _abortTcs.TrySetResult();

        try
        {
            await _pttController.KeyUpAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoCallerService: KeyUpAsync threw during abort — ignoring.");
        }
    }

    /// <inheritdoc/>
    /// <remarks>
    /// f-004-operator-visibility-improvements, design.md Decision 2b (FR-CQ-STOP-001).
    /// Unlike <see cref="AbortAsync"/>, this does NOT cancel <see cref="_txCts"/> or call
    /// <c>IPttController.KeyUpAsync</c> — any TX sample already in flight completes normally.
    /// The state machine picks up the request the next time <see cref="ProcessBatchAsync"/>
    /// runs (i.e. once it has returned to a Wait state), at which point it transitions to
    /// <see cref="CallerState.Idle"/> via <see cref="SafeAbortToIdleAsync"/> without
    /// transmitting again.
    /// </remarks>
    public Task GracefulStopAsync(CancellationToken ct = default)
    {
        if (_callerState == CallerState.Idle) return Task.CompletedTask;

        _gracefulStopRequested = true;

        // Post a wakeup so the service exits ReadNextBatchAsync promptly in
        // Wait states, rather than waiting up to 15 s for the next decode batch.
        // In TX states the wakeup is queued and consumed after TransmitAsync returns
        // and the state machine re-enters a Wait state.
        var wakeupCycleStart = RoundDownTo15s(DateTimeOffset.UtcNow) - TimeSpan.FromSeconds(15);
        _wakeupChannel.Writer.TryWrite(new DecodeBatch(wakeupCycleStart, []));

        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task AnswerCqAsync(
        string callsign, double frequencyHz, DateTimeOffset cqCycleStart, CancellationToken ct)
        => Task.CompletedTask; // Caller does not answer CQs.

    /// <inheritdoc/>
    public Task SelectResponderAsync(
        string callsign, double frequencyHz, DateTimeOffset responseCycleStart, CancellationToken ct)
    {
        DecodeResult? recentDecode;
        lock (_stateLock)
        {
            if (_callerState != CallerState.WaitAnswer)
                return Task.CompletedTask; // Guard: only valid in WaitAnswer

            // decode-panel-filtering: reject a call naming a currently filtered-out callsign —
            // unconditional for this entry point (the manual/browser call path — double-click,
            // POST /api/v1/tx/select-responder), regardless of
            // externalReporting.restrictExternalRepliesToDecodeFilter. That flag applies only to
            // TryEngageExternalResponder's own, separate, conditional check below — never to this
            // manual seam (fix-external-reporting-clear-and-reply-filter, design.md Decision 3).
            // The filter applies uniformly regardless of partner-selection mode, not only to the
            // automatic First path. Fails open when the callsign isn't in _recentResponderDecodes.
            var filterState = _decodeFilterStore?.Current ?? DecodeFilterState.Unfiltered;
            _recentResponderDecodes.TryGetValue(callsign, out recentDecode);
            if (recentDecode is not null && !DecodeFilterEvaluator.IsVisible(recentDecode, filterState))
                return Task.CompletedTask;
        }

        SelectResponderCore(callsign, frequencyHz, responseCycleStart, recentDecode);
        return Task.CompletedTask;
    }

    /// <summary>
    /// Shared state-transition core for arming the pending responder — extracted from
    /// <see cref="SelectResponderAsync"/> (fix-external-reporting-clear-and-reply-filter,
    /// design.md Decision 3) so both the manual/browser entry point (via
    /// <see cref="SelectResponderAsync"/>, which always applies the decode-panel filter first)
    /// and the external-reply entry point (via <see cref="TryEngageExternalResponder"/>, which
    /// applies its own, separately-configurable filter check) share exactly one implementation of
    /// "arm the pending responder and wake the service," rather than duplicating it. Re-checks
    /// <see cref="CallerState.WaitAnswer"/> under the lock — mirroring
    /// <c>QsoAnswererService.ArmPendingTarget</c>'s identical pattern — since both callers only
    /// verified state in an earlier, separate lock acquisition; returns <c>false</c> if state
    /// changed concurrently, in which case no field is written and no wakeup is posted.
    /// </summary>
    private bool SelectResponderCore(
        string callsign, double frequencyHz, DateTimeOffset responseCycleStart, DecodeResult? recentDecode)
    {
        lock (_stateLock)
        {
            if (_callerState != CallerState.WaitAnswer)
                return false;

            // Re-derive the partner's grid (if any) from the raw decode already recorded for
            // this responder — TryParseResponder already validated this exact message once
            // when it was recorded into _recentResponderDecodes; re-running it here costs a
            // little redundant parsing but avoids a second parallel cache structure. `grid`
            // stays null (safe default) if the lookup misses or the message no longer parses.
            string? grid = null;
            if (recentDecode is not null)
            {
                var ours = _configStore.Current.Tx?.Callsign ?? string.Empty;
                TryParseResponder(recentDecode.Message, ours, out _, out _, out grid);
            }

            // The responder answered on phase P → we reply on the opposite phase.
            bool responseIsAPhase          = IsAPhase(responseCycleStart);
            _pendingResponderCallsign      = callsign;
            _pendingResponderFrequencyHz   = frequencyHz;
            _pendingResponderIsAPhase      = !responseIsAPhase;   // opposite phase
            _pendingResponderGrid          = grid;
            // TX-D04: re-derived from the same recorded decode as `grid` above — no new lookup.
            _pendingResponderSnr           = recentDecode?.Snr;
            _pendingResponderSetAt         = DateTimeOffset.UtcNow;
        }

        QueueReply(!IsAPhase(responseCycleStart));
        return true;
    }

    // ── The queued row reply (FR-132) ─────────────────────────────────────────

    private QueuedReplyTimer? _queuedReplyTimer;
    // One instance for the life of the service: Close() on it must also reach a later arm.
    private QueuedReplyTimer QueuedReply
        => LazyInitializer.EnsureInitialized(ref _queuedReplyTimer, () => new QueuedReplyTimer(_timeProvider));

    /// <summary>
    /// Stops the service. The queued-reply timer is closed here and not only when the loop ends: since
    /// .NET 10 a service stopped right after it was started may never run <c>ExecuteAsync</c> at all,
    /// and its armed timer would stay behind (FR-132, #338).
    /// </summary>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        QueuedReply.Close();
        return base.StopAsync(cancellationToken);
    }

    /// <summary>
    /// A responder has just been armed by a click or an external reply: it replaces every other queued transmission (an armed Resend last included),
    /// wakes the loop now (a click in the right phase fires at once) and, when the current slot is not the reply's phase, arms the timer that wakes it at
    /// the start of the next slot of that phase, whether or not any decode batch has arrived.
    /// </summary>
    private void QueueReply(bool replyIsAPhase)
    {
        _resendSched?.CancelArmed();

        var slot = RoundDownTo15s(_timeProvider.GetUtcNow());
        PostReplyWakeUp(slot);
        if (IsAPhase(slot) == replyIsAPhase)
            QueuedReply.Cancel();
        else
            QueuedReply.Arm(slot + TimeSpan.FromSeconds(15), PostReplyWakeUp);
    }

    /// <summary>Wakes the loop for the slot starting at <paramref name="slot"/> (the timer names its target slot; it is never recomputed).</summary>
    private void PostReplyWakeUp(DateTimeOffset slot)
        => _wakeupChannel.Writer.TryWrite(new DecodeBatch(slot - TimeSpan.FromSeconds(15), []) { IsReplyWakeUp = true });

    /// <summary>True while a clicked responder's report is waiting to be sent.</summary>
    private bool HasQueuedReply
    {
        get { lock (_stateLock) return _callerState == CallerState.WaitAnswer && _pendingResponderCallsign is not null; }
    }

    private void ClearQueuedReply()
    {
        lock (_stateLock)
        {
            _pendingResponderCallsign = null;
            _pendingResponderGrid     = null;
            _pendingResponderSnr      = null;
        }
        _queuedReplyTimer?.Cancel();
    }

    /// <summary>
    /// External reply engages a specific responder to our CQ (<c>external-reporting</c>
    /// capability's inbound Reply command, gridtracker-udp-reporting change; updated by
    /// fix-external-reporting-clear-and-reply-filter). Calls the shared
    /// <see cref="SelectResponderCore"/> directly — rather than through
    /// <see cref="SelectResponderAsync"/> as originally implemented — with a frequency resolved
    /// from the most recently observed decode of this callsign responding to our CQ
    /// (<see cref="_recentResponderDecodes"/>, populated by <see cref="HandleWaitAnswerAsync"/>'s
    /// None-mode responder tracking), because this path now applies its own,
    /// separately-configurable decode-panel-filter check (see below) instead of
    /// <see cref="SelectResponderAsync"/>'s unconditional one.
    /// </summary>
    /// <remarks>
    /// Whether a filtered-out responder may still be engaged here depends on
    /// <c>externalReporting.restrictExternalRepliesToDecodeFilter</c>: default <c>false</c>
    /// bypasses the filter (an explicit external command is authoritative); opt-in <c>true</c>
    /// restores the same rejection <see cref="SelectResponderAsync"/> always applies to the
    /// manual/browser path. This flag has no effect on <see cref="SelectResponderAsync"/> itself
    /// or on the <c>CallerPartnerSelect = First</c> automatic-selection path — both continue to
    /// respect the active <see cref="DecodeFilterState"/> unconditionally.
    /// </remarks>
    internal Task<bool> TryEngageExternalResponder(string callsign, CancellationToken ct = default)
    {
        DecodeResult? recent;
        DateTimeOffset heardIn;
        lock (_stateLock)
        {
            if (_callerState != CallerState.WaitAnswer)
            {
                _logger.LogInformation(
                    "TryEngageExternalResponder: ignoring external reply for '{Callsign}' — not WaitAnswer (state={State}).",
                    callsign, _callerState);
                return Task.FromResult(false);
            }
            _recentResponderDecodes.TryGetValue(callsign, out recent);
            _recentResponderCycles.TryGetValue(callsign, out heardIn);
        }

        if (recent is null)
        {
            _logger.LogInformation(
                "TryEngageExternalResponder: ignoring external reply — '{Callsign}' has not been observed responding to our CQ.",
                callsign);
            return Task.FromResult(false);
        }

        var restrictToFilter =
            _configStore.Current.ExternalReporting?.RestrictExternalRepliesToDecodeFilter ?? false;
        if (restrictToFilter)
        {
            var filterState = _decodeFilterStore?.Current ?? DecodeFilterState.Unfiltered;
            if (!DecodeFilterEvaluator.IsVisible(recent, filterState))
            {
                _logger.LogInformation(
                    "TryEngageExternalResponder: ignoring external reply for '{Callsign}' — filtered out under the active decode filter.",
                    callsign);
                return Task.FromResult(false);
            }
        }

        // The response's slot is the one its decode was recorded from, never one computed from the clock: a row of the partial pass is replied to
        // while its slot is still running, and "the last completed slot" would then name the partner's phase as ours (FR-132). Every recorded decode
        // has its slot (RecordResponder writes both).
        var responseCycleStart = heardIn;

        var armed = SelectResponderCore(callsign, recent.FreqHz, responseCycleStart, recent);
        if (!armed)
        {
            _logger.LogInformation(
                "TryEngageExternalResponder: ignoring external reply for '{Callsign}' — state changed concurrently.",
                callsign);
        }
        return Task.FromResult(armed);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Not implemented: <see cref="QsoControllerRouter"/> always delegates
    /// <c>EngageAtAsync</c> to <see cref="QsoAnswererService"/> (D-CALLER-012).
    /// </remarks>
    public Task EngageAtAsync(
        string partnerCallsign,
        double frequencyHz,
        DateTimeOffset theirCycleStart,
        EngagePoint point,
        string rawPayload,
        int snr,
        CancellationToken ct)
        => Task.CompletedTask;

    /// <summary>
    /// Test-only helper: directly set pending-responder fields without pushing a wakeup batch.
    /// This avoids the race in unit tests between the service reading the wakeup channel and
    /// the test trying to drain it.  Only call from within tests that verify the pending-
    /// responder state machine; production code must always use <see cref="SelectResponderAsync"/>.
    /// </summary>
    internal void TestSetPendingResponder(
        string callsign, double freqHz, bool isAPhase, DateTimeOffset? setAt = null,
        string? grid = null, int? snr = null)
    {
        lock (_stateLock)
        {
            _pendingResponderCallsign    = callsign;
            _pendingResponderFrequencyHz = freqHz;
            _pendingResponderIsAPhase    = isAPhase;
            _pendingResponderGrid        = grid;
            _pendingResponderSnr         = snr;
            _pendingResponderSetAt       = setAt ?? DateTimeOffset.UtcNow;
        }
    }

    // ── BackgroundService ─────────────────────────────────────────────────────

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("QsoCallerService started; initial state: {State}.", _callerState);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var batch = await ReadNextBatchAsync(stoppingToken).ConfigureAwait(false);
                if (batch is null)
                {
                    _logger.LogInformation(
                        "QsoCallerService: TX session cancelled while waiting (state: {State}).",
                        _callerState);
                    var reason1 = _operatorAbortRequested ? "Operator abort" : "Watchdog timeout";
                    _operatorAbortRequested = false;
                    await SafeAbortToIdleAsync(stoppingToken, reason1).ConfigureAwait(false);
                    continue;
                }

                await ProcessBatchAsync(batch, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                _logger.LogInformation(
                    "QsoCallerService: TX session cancelled during TX (state: {State}).",
                    _callerState);
                var reason2 = _operatorAbortRequested ? "Operator abort" : "Watchdog timeout";
                _operatorAbortRequested = false;
                await SafeAbortToIdleAsync(stoppingToken, reason2).ConfigureAwait(false);
            }
            catch (PttRefusedException ex)
            {
                // Issue #252 (FR-116, FR-134, FR-135): the key-down was refused. Not a software
                // fault: abort to idle through the existing path and carry the reason.
                _logger.LogWarning(
                    "QsoCallerService: transmit refused ({Reason}) in state {State}; resetting to Idle.",
                    ex.Reason, _callerState);
                await SafeAbortToIdleAsync(stoppingToken, $"Transmit refused: {ex.Reason}").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex,
                    "QsoCallerService: unexpected error in state {State}; resetting to Idle.",
                    _callerState);
                await SafeAbortToIdleAsync(stoppingToken, $"Internal error: {ex.GetType().Name}").ConfigureAwait(false);
            }
        }

        _queuedReplyTimer?.Cancel();
        _logger.LogInformation("QsoCallerService stopped.");
    }

    // ── Batch read helper ─────────────────────────────────────────────────────

    /// <summary>
    /// Awaits the next <see cref="DecodeBatch"/> from either the main decode channel or
    /// the internal wakeup channel. When in <see cref="CallerState.Idle"/>,
    /// <see cref="CallerState.WaitAnswer"/>, or <see cref="CallerState.WaitRr73"/>, both
    /// channels are raced so that a wakeup posted by <see cref="SelectResponderAsync"/> or
    /// <see cref="GracefulStopAsync"/> can fire immediately. <see cref="CallerState.WaitRr73"/>
    /// was added to this set for <see cref="GracefulStopAsync"/>
    /// (f-004-operator-visibility-improvements) — without it, a stop requested while holding
    /// in WaitRr73 would stall for up to the current 15 s decode cycle instead of firing
    /// immediately. In all other states only the decode channel is read, with the TX CTS
    /// also linked.
    /// </summary>
    private async ValueTask<DecodeBatch?> ReadNextBatchAsync(CancellationToken stoppingToken)
    {
        bool needsWakeup = _callerState is CallerState.Idle or CallerState.WaitAnswer or CallerState.WaitRr73;

        if (!needsWakeup)
        {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(
                stoppingToken, _txCts.Token);
            try
            {
                return await _decodeChannel.ReadAsync(linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
            {
                return null;
            }
        }

        // Idle or WaitAnswer: race decode channel, wakeup channel, and the abort TCS.
        // _abortTcs is set directly by AbortAsync — simpler and more reliable than
        // linking _txCts.Token through Task.Delay or Token.Register approaches.
        if (_txCts.IsCancellationRequested) return null;
        if (_wakeupChannel.Reader.TryRead(out var pending)) return pending;

        while (!stoppingToken.IsCancellationRequested)
        {
            if (_txCts.IsCancellationRequested)                  return null;
            if (_decodeChannel.TryRead(out var decode))          return decode;
            if (_wakeupChannel.Reader.TryRead(out var wakeup)) return wakeup;

            var decodeReady = _decodeChannel.WaitToReadAsync(stoppingToken).AsTask();
            var wakeupReady = _wakeupChannel.Reader.WaitToReadAsync(stoppingToken).AsTask();
            await Task.WhenAny(decodeReady, wakeupReady, _abortTcs.Task).ConfigureAwait(false);
            stoppingToken.ThrowIfCancellationRequested();
            if (_txCts.IsCancellationRequested) return null;
        }

        stoppingToken.ThrowIfCancellationRequested();
        return null!;
    }

    // ── State machine ─────────────────────────────────────────────────────────

    private async Task ProcessBatchAsync(DecodeBatch batch, CancellationToken stoppingToken)
    {
        // decodes-before-slot-end (FR-131): the partial pass's rows are heard, never acted on. First of all, so that nothing below (the "> 1" dispatch,
        // the abort and graceful-stop checks, the cycle paths) can take one for a cycle.
        if (batch.IsPartial)
        {
            RecordPartialResponders(batch);
            return;
        }

        // An abort written to the wakeup channel (see AbortAsync comment) arrives here as a
        // regular batch.  Detect the cancelled CTS before dispatching to state handlers so we
        // never start a TX operation on a cancelled session.
        if (_txCts.IsCancellationRequested)
        {
            var reason = _operatorAbortRequested ? "Operator abort" : "Watchdog timeout";
            _operatorAbortRequested = false;
            await SafeAbortToIdleAsync(stoppingToken, reason).ConfigureAwait(false);
            return;
        }

        // f-004-operator-visibility-improvements: graceful stop requested via
        // POST /api/v1/tx/stop-cq (GracefulStopAsync). By the time ProcessBatchAsync runs,
        // the state machine is always in a Wait state or Idle (Tx* states are transient,
        // handled synchronously inside the Handle*Async methods below) — so no TX is ever
        // in flight here, and this transition never interrupts an in-progress transmission.
        if (_gracefulStopRequested)
        {
            _gracefulStopRequested = false;
            await SafeAbortToIdleAsync(stoppingToken, "Operator stop").ConfigureAwait(false);
            return;
        }

        // FR-132: a wake-up for a reply that has already been sent, replaced or aborted does nothing.
        if (batch.IsReplyWakeUp && !HasQueuedReply) return;

        var tx = _configStore.Current.Tx ?? new TxConfig();

        // FR-182: an ordered-statistics row is acted on only from the partner of the QSO in progress: none while calling CQ (no partner yet), so none records a
        // responder or starts a QSO.
        batch = QsoMessageParsing.OnlyPartnerOsdRows(batch, _callerState is CallerState.Idle or CallerState.TxCq or CallerState.WaitAnswer ? null : _partner, tx.Callsign ?? "");

        // late-batches-in-qso: a supplementary batch never takes the cycle paths below (no retry, no skip guard,
        // no CQ repeat, no pending responder).
        if (batch.BatchNumber > 1)
        {
            await ProcessLateBatchAsync(batch, tx, stoppingToken).ConfigureAwait(false);
            return;
        }
        if (batch.CycleStart > _lastBatch1Cycle) _lastBatch1Cycle = batch.CycleStart;

        // decodes-before-slot-end (C1): a batch 1 from before our transmission is never a cycle. The queued report goes out at the start of slot N+1,
        // so batch 1 of N is read AFTER it; taken as a cycle it would eat the skip guard and retransmit (or repeat the CQ) in the partner's slot.
        if (!batch.IsReplyWakeUp && batch.CycleStart <= _transitionCycle)
        {
            _logger.LogDebug("QsoCallerService: batch of a cycle not later than the last transition; not counted as a cycle.");
            return;
        }

        switch (_callerState)
        {
            case CallerState.Idle:
                await HandleIdleAsync(batch, tx, stoppingToken).ConfigureAwait(false);
                break;

            case CallerState.WaitAnswer:
                await HandleWaitAnswerAsync(batch, tx, stoppingToken).ConfigureAwait(false);
                break;

            case CallerState.WaitRr73:
                await HandleWaitRr73Async(batch, tx, stoppingToken).ConfigureAwait(false);
                break;

            default:
                _logger.LogWarning(
                    "QsoCallerService received a batch in unexpected state {State}; ignoring.",
                    _callerState);
                break;
        }
    }

    /// <summary>Records a responder's latest decode, and the start of the slot it was heard in (an external reply takes its phase from that).</summary>
    private void RecordResponder(string responder, DecodeResult decode, DateTimeOffset cycleStart)
    {
        lock (_stateLock)
        {
            _recentResponderDecodes[responder] = decode;
            _recentResponderCycles[responder]  = cycleStart;
        }
    }

    /// <summary>
    /// FR-131: while we await answers, a responder seen only in the partial batch is recorded, so that a click on its row carries that row's SNR and grid.
    /// Record only: nothing is selected, sent or counted.
    /// </summary>
    private void RecordPartialResponders(DecodeBatch batch)
    {
        _logger.LogDebug("QsoCallerService: partial batch heard ({Count} row(s)); nothing is done with it.", batch.Results.Count);
        if (_callerState != CallerState.WaitAnswer) return;

        var ours = _configStore.Current.Tx?.Callsign ?? string.Empty;
        foreach (var r in batch.Results)
        {
            if (TryParseResponder(r.Message, ours, out var responder, out _, out _, _logger))
                RecordResponder(responder, r, batch.CycleStart);
        }
    }

    // ── Idle handler ──────────────────────────────────────────────────────────

    private async Task HandleIdleAsync(
        DecodeBatch       batch,
        TxConfig          tx,
        CancellationToken stoppingToken)
    {
        // Router guard: when the active role is Answerer, the caller must not initiate
        // any CQ session (even if AutoAnswer is set).
        if (!IsActive) return;

        if (!tx.AutoAnswer)
            return;

        if (string.IsNullOrWhiteSpace(tx.Callsign) || string.IsNullOrWhiteSpace(tx.Grid))
        {
            _logger.LogWarning(
                "QsoCallerService: TX suppressed — callsign or grid is not configured. " +
                "Set both in Settings → FT8 auto-answer (TX) before enabling auto-answer.");
            return;
        }

        // Initialise session.
        _partner       = null;
        _partnerGrid   = null;
        _retryCount    = 0;
        _rstRcvd       = "+00";
        _rstSent       = "+00";
        _lastTxMessage = null; // fix-tx-transcript-real-message (TX-D05): clear stale text from any prior QSO
        _qsoStartUtc   = DateTime.UtcNow;

        // HoldTxFreq semantics — identical to QsoAnswererService's ExecuteTxAnswerAsync.
        int txFreqHz;
        if (tx.HoldTxFreq)
        {
            txFreqHz = tx.TxAudioOffsetHz;
            _logger.LogDebug(
                "QsoCallerService: HoldTxFreq=true — transmitting at operator-set {Freq} Hz.", txFreqHz);
        }
        else
        {
            txFreqHz = tx.TxAudioOffsetHz; // CQ always uses configured offset; no caller freqHz yet
            // No need to save TxAudioOffsetHz here — we're using the stored value.
        }

        _lastTxFreqHz = txFreqHz;
        StartWatchdog(tx);

        var cqMessage = $"CQ {tx.Callsign} {tx.Grid}";
        _lastTxMessage = cqMessage;
        SetStateAndNotify(CallerState.TxCq);
        await TransmitAsync(cqMessage, _lastTxFreqHz, stoppingToken).ConfigureAwait(false);

        ResetWatchdog(tx);
        _skipNextRetry = true; // A-01: next cycle is the answer window — do not count as missed
        SetStateAndNotify(CallerState.WaitAnswer);
    }

    // ── WaitAnswer handler ────────────────────────────────────────────────────

    private async Task HandleWaitAnswerAsync(
        DecodeBatch       batch,
        TxConfig          tx,
        CancellationToken stoppingToken)
    {
        var ours = tx.Callsign;

        // ── None mode: pending-responder path ────────────────────────────────
        string?        pendingCallsign;
        double         pendingFrequencyHz;
        bool           pendingIsAPhase;
        string?        pendingGrid;
        int?           pendingSnr;
        DateTimeOffset pendingSetAt;

        lock (_stateLock)
        {
            pendingCallsign    = _pendingResponderCallsign;
            pendingFrequencyHz = _pendingResponderFrequencyHz;
            pendingIsAPhase    = _pendingResponderIsAPhase;
            pendingGrid        = _pendingResponderGrid;
            pendingSnr         = _pendingResponderSnr;
            pendingSetAt       = _pendingResponderSetAt;
        }

        if (pendingCallsign is not null)
        {
            // Timeout guard: stale pending responder.
            if (DateTimeOffset.UtcNow - pendingSetAt > TimeSpan.FromSeconds(60))
            {
                _logger.LogWarning(
                    "QsoCallerService: pending responder '{Callsign}' expired after 60 s — discarding.",
                    pendingCallsign);
                lock (_stateLock)
                {
                    _pendingResponderCallsign = null;
                    _pendingResponderGrid     = null;
                    _pendingResponderSnr      = null;
                }
                _queuedReplyTimer?.Cancel();
            }
            else
            {
                // Phase check: only fire on the correct answer phase.
                bool nextCycleIsAPhase = IsAPhase(batch.CycleStart + TimeSpan.FromSeconds(15));
                if (nextCycleIsAPhase != pendingIsAPhase)
                {
                    // Wrong phase — retain pending responder.
                    return;
                }

                // #259: WSJT-X allows no start at or after 11.25 s into the slot. Retain the
                // pending responder (do not clear it) so the next correct-phase batch
                // re-evaluates it. The 60 s expiry above keeps UtcNow.
                var responderNow = _timeProvider.GetUtcNow();
                if (Ft8TimeHelper.IsPastLastStart(responderNow))
                {
                    _logger.LogInformation(
                        "QsoCallerService: pending responder '{Callsign}' retained — {OffsetMs} ms into the slot " +
                        "is past the last-start limit; it will fire in the next correct-phase window.",
                        pendingCallsign, (long)Ft8TimeHelper.OffsetIntoSlot(responderNow).TotalMilliseconds);
                    return;
                }

                // Correct phase — fire TxReport for the pending responder.
                _logger.LogInformation(
                    "QsoCallerService: pending responder '{Callsign}' at {FreqHz} Hz — sending report at {Phase} phase.",
                    pendingCallsign, (int)Math.Round(pendingFrequencyHz), pendingIsAPhase ? "A" : "B");
                lock (_stateLock)
                {
                    _pendingResponderCallsign = null;
                    _pendingResponderGrid     = null;
                    _pendingResponderSnr      = null;
                }

                _queuedReplyTimer?.Cancel();   // FR-132: a reply sent from a decode batch leaves no timer behind
                _skipNextRetry = false; // responding — clear skip guard
                MarkTransition(batch);
                // TX-D04: pendingSnr is null only if the responder's decode was somehow never
                // recorded in _recentResponderDecodes; 0 dB is a safe, honest fallback (formats
                // to "+00" — the same value this path always sent before this fix).
                await ExecuteTxReportAsync(pendingCallsign, pendingFrequencyHz, pendingGrid, pendingSnr ?? 0, tx, stoppingToken)
                    .ConfigureAwait(false);
                return;
            }
        }

        // ── First mode: auto-engage ───────────────────────────────────────────
        // decode-panel-filtering: skip any responder whose callsign fails the active filter;
        // select the first non-filtered-out one. If every response in the cycle is filtered
        // out, the loop falls through to the retry/watchdog accounting below exactly as if
        // the cycle had been genuinely empty.
        if (tx.CallerPartnerSelect == CallerPartnerSelectMode.First)
        {
            var filterState = _decodeFilterStore?.Current ?? DecodeFilterState.Unfiltered;

            foreach (var r in batch.Results)
            {
                if (!TryParseResponder(r.Message, ours, out var responder, out var freqHz, out var grid, _logger))
                    continue;

                if (!DecodeFilterEvaluator.IsVisible(r, filterState))
                    continue; // filtered out — skip entirely, do not deprioritise

                // engagement-target-validation: hard-skip a responder the region-anchored
                // grammar check rejects — no operator is looking at this specific decode, so
                // there is no override path (design.md Decision 4). Continue scanning.
                var validation = _engagementValidator?.Validate(responder) ?? EngagementValidationResult.Allowed;
                if (!validation.IsAllowed)
                {
                    _logger.LogInformation(
                        "QsoCallerService: skipping responder candidate {Responder} — {Reason}",
                        responder, validation.RejectionReason);
                    continue;
                }

                _logger.LogInformation(
                    "QsoCallerService: {Responder} answered our CQ at {FreqHz} Hz — sending report.",
                    responder, (int)Math.Round(freqHz > 0 ? freqHz : r.FreqHz));

                _skipNextRetry = false; // matched — clear skip guard
                MarkTransition(batch);
                var effectiveFreq = freqHz > 0 ? freqHz : r.FreqHz;
                await ExecuteTxReportAsync(responder, effectiveFreq, grid, r.Snr, tx, stoppingToken)
                    .ConfigureAwait(false);
                return;
            }
        }
        // None mode with no pending responder: stay in WaitAnswer if this batch
        // contains at least one response to our CQ — the operator must click a
        // highlighted row.  Only proceed to retry when the batch is genuinely empty
        // of responses. Every recognised responder decode is recorded (regardless of
        // filter state) so a later SelectResponderAsync call can evaluate the filter at
        // the moment of operator selection (decode-panel-filtering).
        if (tx.CallerPartnerSelect == CallerPartnerSelectMode.None)
        {
            var sawResponse = false;

            foreach (var r in batch.Results)
            {
                if (!TryParseResponder(r.Message, ours, out var responder, out _, out _, _logger))
                    continue;

                sawResponse = true;
                RecordResponder(responder, r, batch.CycleStart);
            }

            if (sawResponse) return; // responses present — hold in WaitAnswer
        }

        // No matching message — retry or abort.
        // A-01: first empty cycle after entering WaitAnswer = our own TX window; skip it.
        if (_skipNextRetry) { _skipNextRetry = false; return; }
        await RetryOrAbortAsync(tx, stoppingToken).ConfigureAwait(false);
    }

    // ── ExecuteTxReportAsync ─────────────────────────────────────────────────

    private async Task ExecuteTxReportAsync(
        string            partner,
        double            frequencyHz,
        string?           partnerGrid,
        int               snr,
        TxConfig          tx,
        CancellationToken stoppingToken,
        bool              deferTx = false,
        DecodeBatch?      batch   = null)
    {
        if (string.IsNullOrWhiteSpace(tx.Callsign))
        {
            _logger.LogWarning("QsoCallerService: TX suppressed — callsign not configured.");
            return;
        }

        _partner     = partner;
        _partnerGrid = partnerGrid;
        _retryCount  = 0;

        // Adopt the responder's frequency (HoldTxFreq semantics mirror the answerer).
        int txFreqHz;
        if (tx.HoldTxFreq)
        {
            txFreqHz = tx.TxAudioOffsetHz;
        }
        else
        {
            txFreqHz = (int)Math.Round(frequencyHz);
            var currentTx = _configStore.Current.Tx ?? new TxConfig();
            try
            {
                await _configStore.SaveAsync(
                    _configStore.Current with
                    {
                        Tx = currentTx with { TxAudioOffsetHz = txFreqHz }
                    },
                    stoppingToken).ConfigureAwait(false);
                _audioOffsetEventBus.Publish(currentTx.RxAudioOffsetHz, txFreqHz, holdTxFreq: false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "QsoCallerService: failed to save TxAudioOffsetHz — ignoring.");
            }
        }

        _lastTxFreqHz = txFreqHz;

        // Arm H6 AP decode (D-001).
        ApplyApConstraints(tx.Callsign, partner);

        // TX-D04: real measured report of the triggering decode, not a fixed placeholder.
        // Persisted as _rstSent so the WaitRr73 retry branch and the ADIF RstSent field reuse
        // this exact value rather than recomputing (or fabricating) a new one.
        _rstSent = FormatSnrReport(snr);
        var reportMessage = $"{partner} {tx.Callsign} {_rstSent}";
        _lastTxMessage = reportMessage; // fix-tx-transcript-real-message (TX-D05)

        // late-batches-in-qso: the responder was found in a batch 2/3 too late to start whole. The transition is made now
        // (partner, report, WaitRr73); the report is held and sent by the first batch 1 of its parity.
        if (deferTx && batch is not null)
        {
            _deferred = new DeferredTx(DeferredKind.Report, batch.CycleStart, batch.BatchNumber);
            SetStateAndNotify(CallerState.WaitRr73);
            return;
        }

        await SendReportReplyAsync(tx, stoppingToken).ConfigureAwait(false);
    }

    // ── WaitRr73 handler ─────────────────────────────────────────────────────

    private async Task HandleWaitRr73Async(
        DecodeBatch       batch,
        TxConfig          tx,
        CancellationToken stoppingToken)
    {
        var ours    = tx.Callsign;
        var partner = _partner!;

        foreach (var r in batch.Results)
        {
            if (!TryParseMessage(r.Message, out var dest, out var src, out var payload))
                continue;

            // F-001 R5 L2: normalise a bracket-wrapped dest before comparing (Shape B,
            // dev-tasks/2026-08-27-1645-f001-r5-l1l2-developer-slice.md Sec.2/4.3).
            bool fromPartner = src.Equals(partner, StringComparison.OrdinalIgnoreCase);
            bool toUs        = QsoMessageParsing.DestMatchesOwnCallsign(dest, ours);

            if (fromPartner && toUs)
            {
                // Partner sending R+nn or R-nn (roger report) → fire RR73.
                if (IsRogerReport(payload))
                {
                    _rstRcvd = payload.StartsWith("R", StringComparison.OrdinalIgnoreCase)
                        ? payload[1..]  // strip leading R → "+07", "-05", etc.
                        : payload;
                    _logger.LogInformation(
                        "QsoCallerService: roger report {Report} from {Partner} — sending RR73.",
                        payload, partner);
                    _skipNextRetry = false;
                    MarkTransition(batch);
                    await ExecuteTxRr73Async(tx, stoppingToken).ConfigureAwait(false);
                    return;
                }
            }

            // Partner working another station — abort. Distinguish this from the partner simply
            // still calling CQ (dest == "CQ"), which is not evidence they've moved on — see D-CALLER-020.
            if (fromPartner && !toUs && !dest.Equals("CQ", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation(
                    "QsoCallerService: {Partner} is working {OtherDest} — aborting.",
                    partner, dest);
                MarkTransition(batch);
                await SafeAbortToIdleAsync(stoppingToken, $"Partner {partner} is working another station")
                    .ConfigureAwait(false);
                return;
            }
        }

        // late-batches-in-qso: a reply held by a late batch is sent by the first batch 1 of its parity (not a retry);
        // a batch 1 of the other parity (our own slot) is not a missed response while a reply is held.
        if (_deferred is not null) { await SendDeferredIfDueAsync(batch, tx, stoppingToken).ConfigureAwait(false); return; }

        // No matching message.
        if (_skipNextRetry) { _skipNextRetry = false; return; }
        await RetryOrAbortAsync(tx, stoppingToken).ConfigureAwait(false);
    }

    // ── late-batches-in-qso ───────────────────────────────────────────────────

    /// <summary>
    /// Records that a message-driven transition was made in <paramref name="batch"/>'s cycle (the already-answered guard)
    /// and drops any held reply: a newer message-driven transition, or the operator's, wins.
    /// </summary>
    private void MarkTransition(DecodeBatch batch)
    {
        _transitionCycle = batch.CycleStart;
        if (_deferred is not null) SupersedeDeferred();
    }

    /// <summary>Drops the held reply and logs the <c>superseded</c> outcome against the batch that created it.</summary>
    private void SupersedeDeferred()
    {
        var d = _deferred;
        _deferred = null;
        if (d is not null) LogLate(d.BatchNumber, LateOutcome.Superseded);
    }

    /// <summary>One AC10 line: the batch number and exactly one outcome token; no message text, no callsigns.</summary>
    private void LogLate(int batchNumber, LateOutcome outcome)
        => _logger.LogInformation(
            "QsoCallerService: late batch {BatchNumber} {Outcome}.", batchNumber, LateBatch.Token(outcome));

    /// <summary>
    /// Handles a supplementary batch (2, 3, 4 or 5). It counts as heard, never as a cycle: nothing here calls the retry path,
    /// touches the skip guard or any repeat counter, or fires an operator-armed pending responder.
    /// </summary>
    private async Task ProcessLateBatchAsync(DecodeBatch batch, TxConfig tx, CancellationToken stoppingToken)
    {
        LateOutcome outcome;
        if (batch.CycleStart < _lastBatch1Cycle)
            outcome = LateOutcome.IgnoredStale;
        else if (batch.CycleStart == _transitionCycle)
            outcome = LateOutcome.IgnoredAnswered;
        else
            outcome = _callerState switch
            {
                CallerState.WaitAnswer => await HandleLateWaitAnswerAsync(batch, tx, stoppingToken).ConfigureAwait(false),
                CallerState.WaitRr73   => await HandleLateWaitRr73Async(batch, tx, stoppingToken).ConfigureAwait(false),
                _                      => LateOutcome.NoMatch,   // Idle: the caller starts a CQ by itself, not from a decode
            };

        LogLate(batch.BatchNumber, outcome);
    }

    /// <summary>WaitAnswer: a station that answered our CQ, found only in a late batch (First mode engages it).</summary>
    private async Task<LateOutcome> HandleLateWaitAnswerAsync(DecodeBatch batch, TxConfig tx, CancellationToken stoppingToken)
    {
        var ours = tx.Callsign;

        if (tx.CallerPartnerSelect == CallerPartnerSelectMode.First)
        {
            var filterState = _decodeFilterStore?.Current ?? DecodeFilterState.Unfiltered;
            bool skippedTemplate = false;

            foreach (var r in batch.Results)
            {
                if (!TryParseResponder(r.Message, ours, out var responder, out var freqHz, out var grid, _logger))
                    continue;
                if (!DecodeFilterEvaluator.IsVisible(r, filterState))
                    continue;
                var validation = _engagementValidator?.Validate(responder) ?? EngagementValidationResult.Allowed;
                if (!validation.IsAllowed)
                    continue;

                // XC-BUILD: a template row (batch 6) never engages a new station. Checked only for a row that would otherwise have engaged one (counted as ignored-template).
                if (r.Path == DecodeResult.PathTemplate) { skippedTemplate = true; continue; }

                _logger.LogInformation(
                    "QsoCallerService: {Responder} answered our CQ at {FreqHz} Hz — sending report.",
                    responder, (int)Math.Round(freqHz > 0 ? freqHz : r.FreqHz));

                var immediate = LateBatch.CanStartWhole(_timeProvider.GetUtcNow(), batch.CycleStart);
                MarkTransition(batch);
                var effectiveFreq = freqHz > 0 ? freqHz : r.FreqHz;
                await ExecuteTxReportAsync(responder, effectiveFreq, grid, r.Snr, tx, stoppingToken,
                    deferTx: !immediate, batch: batch).ConfigureAwait(false);
                return immediate ? LateOutcome.AppliedImmediate : LateOutcome.AppliedDeferred;
            }
            if (skippedTemplate) return LateOutcome.IgnoredTemplate;
        }
        else if (tx.CallerPartnerSelect == CallerPartnerSelectMode.None)
        {
            // None mode: the operator picks the responder. A late response is still a valid decode, so record it for
            // SelectResponderAsync; nothing is armed or transmitted from here.
            foreach (var r in batch.Results)
            {
                if (!TryParseResponder(r.Message, ours, out var responder, out _, out _, _logger))
                    continue;
                RecordResponder(responder, r, batch.CycleStart);
            }
        }
        return LateOutcome.NoMatch;
    }

    /// <summary>WaitRr73: the partner's roger report found only in a late batch (we answer RR73), or the partner busy.</summary>
    private async Task<LateOutcome> HandleLateWaitRr73Async(DecodeBatch batch, TxConfig tx, CancellationToken stoppingToken)
    {
        var ours    = tx.Callsign;
        var partner = _partner!;

        foreach (var r in batch.Results)
        {
            if (!TryParseMessage(r.Message, out var dest, out var src, out var payload))
                continue;

            bool fromPartner = src.Equals(partner, StringComparison.OrdinalIgnoreCase);
            bool toUs        = QsoMessageParsing.DestMatchesOwnCallsign(dest, ours);

            if (fromPartner && toUs && IsRogerReport(payload))
            {
                _rstRcvd = payload.StartsWith("R", StringComparison.OrdinalIgnoreCase)
                    ? payload[1..]
                    : payload;
                _logger.LogInformation(
                    "QsoCallerService: roger report {Report} from {Partner} — sending RR73.",
                    payload, partner);

                var immediate = LateBatch.CanStartWhole(_timeProvider.GetUtcNow(), batch.CycleStart);
                MarkTransition(batch);
                if (immediate)
                {
                    await ExecuteTxRr73Async(tx, stoppingToken).ConfigureAwait(false);
                    return LateOutcome.AppliedImmediate;
                }

                _retryCount    = 0;
                _lastTxMessage = $"{partner} {ours} RR73";
                _deferred      = new DeferredTx(DeferredKind.Closing, batch.CycleStart, batch.BatchNumber);
                return LateOutcome.AppliedDeferred;
            }

            if (fromPartner && !toUs && !dest.Equals("CQ", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation(
                    "QsoCallerService: {Partner} is working {OtherDest} — aborting.", partner, dest);
                MarkTransition(batch);
                await SafeAbortToIdleAsync(stoppingToken, $"Partner {partner} is working another station")
                    .ConfigureAwait(false);
                return LateOutcome.AppliedImmediate;
            }
        }
        return LateOutcome.NoMatch;
    }

    /// <summary>
    /// Sends the held reply if <paramref name="batch"/> (a batch 1) is the first of a later cycle whose next slot has the
    /// reply's parity. Not a retry: no retry increment; the transmit paths set the skip guard as after any transmission.
    /// A batch 1 of the other parity (our own slot) changes nothing.
    /// </summary>
    private async Task SendDeferredIfDueAsync(DecodeBatch batch, TxConfig tx, CancellationToken stoppingToken)
    {
        var d = _deferred!;
        if (batch.CycleStart <= d.CycleStart
            || LateBatch.ReplySlotIsAPhase(batch.CycleStart) != LateBatch.ReplySlotIsAPhase(d.CycleStart))
            return;

        _deferred = null;
        _logger.LogInformation(
            "QsoCallerService: sending the reply held since batch {BatchNumber}.", d.BatchNumber);
        switch (d.Kind)
        {
            case DeferredKind.Report:
                await SendReportReplyAsync(tx, stoppingToken).ConfigureAwait(false);
                break;
            case DeferredKind.Closing:
                await ExecuteTxRr73Async(tx, stoppingToken).ConfigureAwait(false);
                break;
        }
    }

    /// <summary>Transmits the report held in <see cref="_lastTxMessage"/> and settles in WaitRr73.</summary>
    private async Task SendReportReplyAsync(TxConfig tx, CancellationToken stoppingToken)
    {
        SetStateAndNotify(CallerState.TxReport);
        await TransmitAsync(_lastTxMessage!, _lastTxFreqHz, stoppingToken).ConfigureAwait(false);

        ResetWatchdog(tx);
        _skipNextRetry = true; // A-01
        SetStateAndNotify(CallerState.WaitRr73);
    }

    // ── ExecuteTxRr73Async ────────────────────────────────────────────────────

    private async Task ExecuteTxRr73Async(TxConfig tx, CancellationToken stoppingToken)
    {
        var ours    = tx.Callsign;
        var partner = _partner!;

        var rr73Message = $"{partner} {ours} RR73";
        _lastTxMessage = rr73Message; // fix-tx-transcript-real-message (TX-D05)

        // Build the QSO record (used for both qsoReview event and ADIF write).
        var record = new QsoRecord
        {
            PartnerCallsign  = partner,
            // Captured from the CQ-answer message that engaged this responder (First-mode) or
            // re-derived from the recorded decode at selection time (None-mode). Null here is
            // normal/expected when the responder's first message to us was a bare signal report
            // rather than a grid — not a gap.
            PartnerGrid      = _partnerGrid,
            RstSent          = _rstSent,    // TX-D04: real measured report, not a fixed placeholder
            RstRcvd          = _rstRcvd,
            QsoStartUtc      = _qsoStartUtc,
            QsoEndUtc        = Ft8TimeHelper.DeriveFt8CycleStartUtc(DateTime.UtcNow),
            OperatorCallsign = ours,
            OperatorGrid     = tx.Grid,
            DialFrequencyMHz = WebApp.ResolveEffectiveFrequency(_catState, _configStore.Current),
        };

        // qso-log-dialog: if confirmation is enabled, emit the qsoReview WS event so the
        // browser opens the confirmation dialog.  The browser is responsible for calling
        // POST /api/v1/tx/log-qso once the operator clicks OK.
        if (tx.QsoConfirmation)
        {
            _txEventBus.PublishQsoReview(
                record,
                retainedTxPower:  tx.RetainedTxPower,
                retainedComment:  tx.RetainedComment,
                retainedPropMode: tx.RetainedPropMode);
        }

        SetStateAndNotify(CallerState.TxRr73);
        await TransmitAsync(rr73Message, _lastTxFreqHz, stoppingToken).ConfigureAwait(false);

        SetStateAndNotify(CallerState.QsoComplete);
        _logger.LogInformation("QsoCallerService: QSO with {Partner} complete!", partner);

        // Issues #313/#314 (FR-123): record the completion; the save may already have arrived (the
        // dialog above is published BEFORE RR73), and the register keeps both times either way.
        var band = _register.BandOf(record.DialFrequencyMHz);
        _register.RecordCompletion(partner, band, rr73Message, _lastTxFreqHz);

        // Write ADIF log entry.
        // When qsoConfirmation is enabled the browser sends the record via POST /api/v1/tx/log-qso;
        // the daemon must NOT also write it here (double-entry prevention — qso-log-dialog D3).
        if (!tx.QsoConfirmation)
        {
            if (_register.RecentlyLoggedAt(partner, band) is { } loggedAt)
            {
                _logger.LogInformation(
                    "QsoCallerService: QSO with {Partner} was already logged at {LoggedAt:HH:mm:ss}Z — not writing a second record.",
                    partner, loggedAt.UtcDateTime);
            }
            else
            {
                await _adifLog.AppendQsoAsync(record).ConfigureAwait(false);
                _register.RecordLogged(partner, band);
            }
        }

        await SafeAbortToIdleAsync(stoppingToken).ConfigureAwait(false);
    }

    // ── Resend last (#314, FR-125) ────────────────────────────────────────────

    /// <inheritdoc/>
    public DateTimeOffset? ResendArmedUtc => _resendSched?.ArmedSlot;

    /// <inheritdoc/>
    public Task<QsoResendResult> ResendLastAsync(CancellationToken ct = default)
    {
        var tx = _configStore.Current.Tx ?? new TxConfig();
        if (!tx.AutoAnswer) return Task.FromResult(new QsoResendResult(false, "tx-disabled"));
        if (_keying || _callerState is CallerState.TxCq or CallerState.TxReport or CallerState.TxRr73)
            return Task.FromResult(new QsoResendResult(false, "transmitting"));
        // Only a Wait* state resends here; after a completion the router sends the request to the answerer.
        if (_callerState is not (CallerState.WaitAnswer or CallerState.WaitRr73)
            || string.IsNullOrEmpty(_lastTxMessage) || _lastOwnPhaseIsA is not { } phaseA)
            return Task.FromResult(new QsoResendResult(false, "nothing-to-resend"));

        var message = _lastTxMessage;
        var freq    = _lastTxFreqHz;
        ClearQueuedReply();   // FR-132: one queued transmission: arming Resend last clears a queued row reply
        var slot = Resend.Arm(phaseA, async token =>
        {
            if (_keying) return;
            _retryCount++;   // it replaces the automatic retry of this slot and counts as one retry (C4)
            await TransmitAsync(message, freq, token).ConfigureAwait(false);
        }, _logger);
        _logger.LogInformation(
            "QsoCallerService: Resend last armed for the own slot at {Slot:HH:mm:ss}Z (\"{Message}\").",
            slot.UtcDateTime, message);
        return Task.FromResult(new QsoResendResult(true, null, message, slot));
    }

    // ── Retry / abort ─────────────────────────────────────────────────────────

    private async Task RetryOrAbortAsync(TxConfig tx, CancellationToken stoppingToken)
    {
        _retryCount++;
        var maxRetries = tx.RetryCount;

        // QA amendment C4: an armed (or just fired) Resend last has this own slot; the automatic retry
        // of the slot is skipped, so exactly one transmission goes out (the resend counted as the retry).
        if (_resendSched is { } sched && sched.OccupiesSlot(ResendScheduler.SlotStart(_timeProvider.GetUtcNow())))
        {
            _retryCount--;   // FireResendAsync counts the resend
            _logger.LogInformation(
                "QsoCallerService: the automatic retry for this slot is replaced by Resend last.");
            _skipNextRetry = true;
            return;
        }

        if (_callerState == CallerState.WaitAnswer)
        {
            // Caller-specific retry: retransmit CQ (not last TX message — D9 in design.md).
            if (maxRetries > 0 && _retryCount > maxRetries)
            {
                _logger.LogInformation(
                    "QsoCallerService: retry count {Count} exceeded {Max} — aborting.",
                    _retryCount - 1, maxRetries);
                await SafeAbortToIdleAsync(stoppingToken, $"No response after {maxRetries} CQ retries")
                    .ConfigureAwait(false);
                return;
            }

            _logger.LogInformation(
                "QsoCallerService: no response to CQ (retry {Retry}/{Max}) — retransmitting CQ.",
                _retryCount, maxRetries);

            // Retransmit CQ.
            var cqMessage = $"CQ {tx.Callsign} {tx.Grid}";
            _lastTxMessage = cqMessage; // fix-tx-transcript-real-message (TX-D05)
            SetStateAndNotify(CallerState.TxCq);
            await TransmitAsync(cqMessage, _lastTxFreqHz, stoppingToken).ConfigureAwait(false);
            _skipNextRetry = true;
            SetStateAndNotify(CallerState.WaitAnswer);
        }
        else
        {
            // WaitRr73 retry: same as answerer (retransmit last message).
            if (maxRetries > 0 && _retryCount > maxRetries)
            {
                _logger.LogInformation(
                    "QsoCallerService: retry count {Count} exceeded {Max} — aborting QSO with {Partner}.",
                    _retryCount - 1, maxRetries, _partner);
                await SafeAbortToIdleAsync(stoppingToken, $"No response from {_partner} after {maxRetries} retries")
                    .ConfigureAwait(false);
                return;
            }

            _logger.LogInformation(
                "QsoCallerService: no response from {Partner} (retry {Retry}/{Max}) — retransmitting report.",
                _partner, _retryCount, maxRetries);

            // TX-D04: resend the exact report chosen at ExecuteTxReportAsync time (_rstSent),
            // not a freshly recomputed or fabricated value — there may be no fresh decode of the
            // partner available on a retry, which is the entire point of retrying.
            var reportMessage = $"{_partner} {tx.Callsign} {_rstSent}";
            _lastTxMessage = reportMessage; // fix-tx-transcript-real-message (TX-D05)
            SetStateAndNotify(CallerState.TxReport);
            await TransmitAsync(reportMessage, _lastTxFreqHz, stoppingToken).ConfigureAwait(false);
            _skipNextRetry = true;
            SetStateAndNotify(CallerState.WaitRr73);
        }
    }

    // ── TX helper ────────────────────────────────────────────────────────────

    private async Task TransmitAsync(string message, int freqHz, CancellationToken stoppingToken)
    {
        _logger.LogInformation(
            "QsoCallerService: TX → \"{Message}\" at {FreqHz} Hz.", message, freqHz);

        var tones = new byte[Ft8Encoder.ToneCount];
        Ft8Encoder.EncodeMessage(message, tones);

        var samples = _synthesiser.Synthesise(tones, freqHz);

        // #259: a transmission that starts late in its slot is TIME-ALIGNED, as WSJT-X does: the
        // START of the clip is skipped so each symbol keeps its slot-relative time (D-CALLER-021's
        // tail truncation shifted every symbol by the lateness, outside a decoder's +-2.5 s sync
        // search), and the new start is faded in over 5 ms. No start at or after 11.25 s. The time
        // comes from _timeProvider (one read, used for the skip and the safety-net clamp).
        var now  = _timeProvider.GetUtcNow();
        _lastOwnPhaseIsA = ResendScheduler.SlotStart(now).Second % 30 == 0;   // the phase Resend last goes out in
        var late = Ft8TimeHelper.ApplyLateStart(now, samples, Ft8AudioSynthesiser.SampleRateHz);
        var align = late.Alignment;
        if (!align.ShouldKey)
        {
            _logger.LogInformation(
                "QsoCallerService: late start at {OffsetMs} ms into the slot is at or after the {CutoffMs} ms " +
                "last-start limit — not keying.",
                (long)align.Offset.TotalMilliseconds, (long)Ft8TimeHelper.LastStartOffset.TotalMilliseconds);
            return;
        }
        if (align.SkipSamples > 0)
        {
            _logger.LogInformation(
                "QsoCallerService: late start at {OffsetMs} ms into the slot — skipping {SkipMs} ms of the clip, " +
                "loading {LoadMs} ms.",
                (long)align.Offset.TotalMilliseconds,
                (long)align.SkipSamples * 1000 / Ft8AudioSynthesiser.SampleRateHz,
                (long)align.LoadSamples * 1000 / Ft8AudioSynthesiser.SampleRateHz);
        }
        samples = late.Samples!;

        // D-CALLER-021 safety net, now AFTER the skip: the transmission must never key past the
        // current window's boundary. The skip above already guarantees it up to the PTT lead and
        // device latency, so this should not cut anything; when it does, it says how much.
        samples = Ft8TimeHelper.ClampToWindowBoundary(
            now, samples, Ft8AudioSynthesiser.SampleRateHz, out var clampCut);
        if (clampCut > 0)
        {
            _logger.LogInformation(
                "QsoCallerService: the window-boundary clamp cut {CutSamples} samples ({CutMs} ms) off the end.",
                clampCut, (long)clampCut * 1000 / Ft8AudioSynthesiser.SampleRateHz);
        }
        if (samples.Length == 0)
        {
            _logger.LogDebug(
                "QsoCallerService: window already closed — skipping transmission of \"{Message}\".",
                message);
            return;
        }

        _pttController.LoadAudio(samples);

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _txCts.Token);

        // Keying (dev-task 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A):
        // bracket the one KeyDownAsync call site with the true/false transitions and their
        // own broadcast, independent of the Tx*/Wait* state broadcasts around this method.
        _keying = true;
        PublishKeyingTransition();
        try
        {
            await _pttController.KeyDownAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            // dev-task 2026-07-12-cat-tx-ptt-missing-keyup-after-transmit.md: KeyUpAsync
            // MUST run here, not only from the abort path (AbortAsync/SafeAbortToIdleAsync)
            // — that path is for operator/watchdog-initiated abort of an in-progress
            // *session*, this is the ordinary, successful (or cancelled) end of a single
            // transmission. Every KeyDownAsync must be paired with a KeyUpAsync in the
            // normal-completion path or PTT relies on the 20 s PttWatchdog failsafe to ever
            // release, which breaks FT8 slot timing on every single transmission. Use
            // CancellationToken.None so release still happens even if linked.Token is
            // already cancelled — both controllers' KeyUpAsync bodies already tolerate being
            // called when nothing is asserted (a safe no-op).
            try
            {
                await _pttController.KeyUpAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "QsoCallerService: KeyUpAsync threw after TransmitAsync — ignoring.");
            }
            _keying = false;
            PublishKeyingTransition();
        }
        linked.Token.ThrowIfCancellationRequested();

        _logger.LogDebug("QsoCallerService: TX complete for \"{Message}\".", message);
    }

    /// <summary>
    /// Broadcasts the current <see cref="_callerState"/>/<see cref="_partner"/> together with
    /// the just-updated <see cref="_keying"/> value, without advancing <see cref="_callerState"/>
    /// itself. Called from <see cref="TransmitAsync"/> immediately before and after the
    /// bracketed <c>KeyDownAsync</c> call (dev-task
    /// 2026-07-10-tx-btn-live-verify-and-settings-tab-wrap.md item A).
    /// </summary>
    private void PublishKeyingTransition()
    {
        _txEventBus.Publish(
            state:             _callerState.ToString(),
            role:              "caller",
            partner:           _partner,
            autoAnswerEnabled: true,
            keying:            _keying,
            lastTxMessage:     _lastTxMessage);
    }

    // ── State transitions ─────────────────────────────────────────────────────

    private void SetStateAndNotify(CallerState newState)
    {
        var partner = _partner;
        _callerState = newState;
        _logger.LogDebug("QsoCallerService: state → {State} (partner: {Partner}).",
            newState, partner ?? "(none)");
        _txEventBus.Publish(
            state:              newState.ToString(),
            role:               "caller",
            partner:            partner,
            autoAnswerEnabled:  true,
            keying:             _keying,
            lastTxMessage:      _lastTxMessage);
    }

    /// <summary>
    /// Aborts to <see cref="CallerState.Idle"/>, calls <see cref="IPttController.KeyUpAsync"/>,
    /// resets session state, clears pending responder, and replaces <see cref="_txCts"/>.
    /// </summary>
    private async Task SafeAbortToIdleAsync(CancellationToken stoppingToken, string? abortReason = null)
    {
        var effectiveReason = abortReason
            ?? (_operatorAbortRequested ? "Operator abort" : (string?)null);
        _operatorAbortRequested = false;
        // Clear any pending graceful-stop flag — a superseding immediate abort (or any other
        // path into Idle) must not leave a stale request that fires on a future session.
        _gracefulStopRequested = false;

        // Clear pending responder under lock.
        lock (_stateLock)
        {
            _pendingResponderCallsign    = null;
            _pendingResponderFrequencyHz = 0.0;
            _pendingResponderIsAPhase    = false;
            _pendingResponderGrid        = null;
            _pendingResponderSnr         = null;
            _pendingResponderSetAt       = default;
            // decode-panel-filtering: discard stale per-session responder decode data so a
            // future WaitAnswer session never evaluates SelectResponderAsync against a
            // previous session's decode.
            _recentResponderDecodes.Clear();
            _recentResponderCycles.Clear();
        }

        var wasPartner = _partner;
        _partner       = null;
        _partnerGrid   = null;
        _skipNextRetry = false;
        _deferred      = null; // late-batches-in-qso: a held reply never outlives its session
        ClearQueuedReply();    // FR-132: nor does a queued row reply

        // Clear H6 AP constraints.
        _decoder?.SetApConstraints(null);

        _txCts    = new CancellationTokenSource();
        // Reset the abort TCS so future sessions can also be aborted cleanly.
        _abortTcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Drain any stale wakeup batches (e.g. from a SelectResponderAsync call that
        // raced with the abort) so re-entering Idle does not immediately re-arm the
        // CQ loop via HandleIdleAsync.
        while (_wakeupChannel.Reader.TryRead(out _)) { }

        try
        {
            await _pttController.KeyUpAsync(stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoCallerService: KeyUpAsync threw during abort — ignoring.");
        }

        // Supervised disarm: save autoAnswer=false so the operator must re-arm explicitly.
        try
        {
            var currentTx = _configStore.Current.Tx ?? new TxConfig();
            await _configStore.SaveAsync(
                _configStore.Current with { Tx = currentTx with { AutoAnswer = false } },
                stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoCallerService: failed to save autoAnswer=false on disarm — ignoring.");
        }

        if (_callerState != CallerState.Idle)
        {
            _logger.LogInformation(
                "QsoCallerService: aborted to Idle (was: {State}, partner: {Partner}).",
                _callerState, wasPartner ?? "(none)");
        }

        _callerState = CallerState.Idle;
        _retryCount  = 0;
        _txEventBus.Publish(
            state:             "Idle",
            role:              "caller",
            partner:           null,
            autoAnswerEnabled: false,
            abortReason:       effectiveReason,
            keying:            _keying,
            lastTxMessage:     _lastTxMessage);

        // Notify the router (if wired) that this service has become idle.
        // The router uses this to revert the active role back to Answerer when
        // the configured role is Answerer (e.g. after a "Call CQ" session ends).
        OnBecameIdle?.Invoke();
    }

    // ── H6 AP decode helper ───────────────────────────────────────────────────

    private void ApplyApConstraints(string mycall, string hiscall)
    {
        if (_decoder is null) return;

        byte[] mc = Ft8CallsignPacker.Pack28(mycall);
        byte[] hc = Ft8CallsignPacker.Pack28(hiscall);

        if (mc.Length == 0 || hc.Length == 0)
        {
            _logger.LogWarning(
                "QsoCallerService H6: callsign packing failed — AP decode disabled " +
                "(mycall='{Mycall}' {McOk}, hiscall='{Hiscall}' {HcOk}).",
                mycall, mc.Length > 0 ? "OK" : "FAILED",
                hiscall, hc.Length > 0 ? "OK" : "FAILED");
            _decoder.SetApConstraints(null);
            return;
        }

        _decoder.SetApConstraints(new Ft8ApConstraints(mc, hc));
        _logger.LogDebug(
            "QsoCallerService H6: AP constraints armed (mycall={Mycall}, hiscall={Hiscall}).",
            mycall, hiscall);
    }

    // ── Watchdog ──────────────────────────────────────────────────────────────

    private void StartWatchdog(TxConfig tx)
    {
        var minutes = Math.Clamp(tx.WatchdogMinutes, 1, 60);
        var timeout = _watchdogDurationOverride ?? TimeSpan.FromMinutes(minutes);
        _txCts.CancelAfter(timeout);
        _logger.LogInformation("QsoCallerService: watchdog armed for {Minutes} minutes.", minutes);
    }

    private void ResetWatchdog(TxConfig tx)
    {
        var minutes = Math.Clamp(tx.WatchdogMinutes, 1, 60);
        var timeout = _watchdogDurationOverride ?? TimeSpan.FromMinutes(minutes);
        _txCts = new CancellationTokenSource(timeout);
        _logger.LogInformation("QsoCallerService: watchdog reset for {Minutes} minutes.", minutes);
    }

    // ── Phase helpers ─────────────────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> if the cycle starting at <paramref name="cycleStart"/> is
    /// A-phase (:00 or :30 seconds within the minute).
    /// </summary>
    private static bool IsAPhase(DateTimeOffset cycleStart)
        => cycleStart.Second % 30 == 0;

    private static DateTimeOffset RoundDownTo15s(DateTimeOffset t) =>
        new DateTimeOffset(t.Year, t.Month, t.Day,
            t.Hour, t.Minute, (t.Second / 15) * 15, 0, TimeSpan.Zero);

    // ── Message parsers ───────────────────────────────────────────────────────

    /// <summary>
    /// Returns <c>true</c> if <paramref name="msg"/> is a standard three-part FT8
    /// exchange message (<c>dest src payload</c>) and extracts the three parts.
    ///
    /// <para>
    /// Also accepts the 2-token Type-4 shorthand (<c>dest src</c>, e.g. <c>&lt;PD2FZ&gt;
    /// RR73</c>) — F-001 R5 L1, <c>dev-tasks/2026-08-27-1645-f001-r5-l1l2-developer-slice.md</c>
    /// Action 4.2. This is an independent copy of <see cref="QsoAnswererService.TryParseMessage"/>
    /// — both must move together, or a single-copy fix is a defect (AC-1).
    /// <paramref name="payload"/> is <see cref="string.Empty"/> in that case.
    /// </para>
    /// </summary>
    internal static bool TryParseMessage(
        string msg, out string dest, out string src, out string payload)
    {
        var parts = msg.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 3)
        {
            dest    = parts[0];
            src     = parts[1];
            payload = parts[2];
            return true;
        }

        if (parts.Length == 2)
        {
            dest    = parts[0];
            src     = parts[1];
            payload = string.Empty;
            return true;
        }

        dest = src = payload = string.Empty;
        return false;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="msg"/> appears to be a response to our CQ:
    /// <c>{ourCallsign} {theirCallsign} {theirGrid|signalReport}</c>.
    /// The third token may be a 4-character Maidenhead grid (never <c>RR73</c>/<c>RRR</c>) OR a signal
    /// report (<c>+NN</c>, <c>-NN</c>, <c>R+NN</c>, <c>R-NN</c>): some operators skip the
    /// grid exchange and answer a CQ directly with a report, which is valid FT8 behaviour.
    /// Accepts both the full compound callsign (e.g. <c>PD2FZ/P</c>) and the base callsign
    /// (<c>PD2FZ</c>), because some FT8 decoder implementations drop the portable suffix
    /// when packing the destination token.
    /// </summary>
    /// <remarks>
    /// 🔴 F-001 R5 Sec.3 (<c>dev-tasks/2026-08-27-1645-f001-r5-l1l2-developer-slice.md</c>):
    /// deliberately NOT extended with L1 (2-token acceptance) or L2 (bracket-strip
    /// normalisation). This is the one site with no <c>fromPartner</c> conjunction to contain
    /// a false hash-fire (the unengaged <c>WaitAnswer</c> state — no partner bound yet), and
    /// G3 measured a 71.02% CP-lower-bound false-fire rate for an own-hash-equivalent match
    /// with no partner bound. Captain decision, recorded 2026-08-27: restrict this slice to
    /// the partner-bound sites (1–5) only; site 6 waits for L3 (the real hash compare) plus a
    /// mitigation in a second slice. This omission is deliberate, not an oversight — do not
    /// "fix" it as a missed call site without a new recorded decision.
    /// </remarks>
    internal static bool TryParseResponder(
        string msg, string ourCallsign, out string partner, out double freqHz,
        out string? grid, ILogger? logger = null)
    {
        partner = string.Empty;
        freqHz  = 0.0;
        grid    = null;

        var parts = msg.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 3)
            return false;

        // Accept both the full compound callsign ("PD2FZ/P") and the base callsign
        // ("PD2FZ"), because some FT8 decoder implementations drop the portable suffix
        // when packing the destination token.
        var baseCallsign = ourCallsign.Contains('/')
            ? ourCallsign[..ourCallsign.IndexOf('/')]
            : ourCallsign;

        if (!parts[0].Equals(ourCallsign, StringComparison.OrdinalIgnoreCase) &&
            !parts[0].Equals(baseCallsign, StringComparison.OrdinalIgnoreCase))
            return false;

        // Third token must be either a 4-char Maidenhead grid (not RR73, #192)
        // or a signal report (+NN / -NN / R+NN / R-NN).
        // Some operators skip the grid-square exchange and respond to a CQ directly
        // with a signal report; this is valid FT8 behaviour.
        var thirdToken = parts[2];
        var isGrid   = IsReplyGrid(thirdToken);
        var isReport = IsSignalReport(thirdToken);
        if (!isGrid && !isReport)
            return false;

        partner = parts[1];
        grid    = isGrid ? thirdToken : null;

        logger?.LogDebug(
            "QsoCallerService TryParseResponder: msg='{Msg}' ourCallsign='{Ours}' → match={Match}",
            msg, ourCallsign, true);

        return true;
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="token"/> is a 4-character Maidenhead field+square
    /// (<c>[A-R]{2}[0-9]{2}</c>) and not the closing token <c>RR73</c>, which fits that
    /// pattern but is never a grid (GitHub #192). <c>RRR</c> fails on length.
    /// </summary>
    internal static bool IsReplyGrid(string token) =>
        token.Length == 4
        && !token.Equals("RR73", StringComparison.OrdinalIgnoreCase)
        && char.ToUpperInvariant(token[0]) is >= 'A' and <= 'R'
        && char.ToUpperInvariant(token[1]) is >= 'A' and <= 'R'
        && char.IsAsciiDigit(token[2])
        && char.IsAsciiDigit(token[3]);

    /// <summary>
    /// Returns <c>true</c> if <paramref name="payload"/> looks like an FT8 signal
    /// report — <c>+NN</c>, <c>-NN</c>, <c>R+NN</c>, or <c>R-NN</c>.
    /// </summary>
    internal static bool IsSignalReport(string payload)
    {
        var s = payload.StartsWith("R", StringComparison.OrdinalIgnoreCase)
            ? payload[1..]
            : payload;
        return s.Length >= 2 &&
               (s[0] == '+' || s[0] == '-') &&
               s[1..].All(char.IsAsciiDigit);
    }

    /// <summary>
    /// Returns <c>true</c> if <paramref name="payload"/> is a roger report:
    /// <c>R+NN</c> or <c>R-NN</c> (i.e. a signal report with a leading <c>R</c>).
    /// </summary>
    internal static bool IsRogerReport(string payload)
        => payload.Length >= 3 &&
           payload.StartsWith("R", StringComparison.OrdinalIgnoreCase) &&
           IsSignalReport(payload);

    /// <summary>
    /// Formats <paramref name="snr"/> (dB, relative to the 2500 Hz noise floor —
    /// <see cref="DecodeResult.Snr"/>) as a standard two-digit signed FT8 signal report
    /// (<c>"+07"</c>, <c>"-13"</c>, <c>"+00"</c>), clamped to the FT8/WSJT-X range of
    /// <c>±30</c> (TX-D04: replaces the fixed <c>"+00"</c>/<c>"R+00"</c> placeholder previously
    /// sent regardless of the real measured signal quality). Callers needing the answerer's
    /// <c>R</c>-prefixed roger-report form prepend <c>"R"</c> themselves — this method is
    /// prefix-agnostic, matching the existing protocol-position split between
    /// <see cref="QsoCallerService"/> (bare report) and <c>QsoAnswererService</c> (roger report).
    /// </summary>
    internal static string FormatSnrReport(int snr)
    {
        var clamped = Math.Clamp(snr, -30, 30);
        var sign    = clamped < 0 ? '-' : '+';
        return $"{sign}{Math.Abs(clamped):00}";
    }
}
