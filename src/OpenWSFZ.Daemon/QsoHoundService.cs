using System.Threading.Channels;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;
using OpenWSFZ.Web;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Works a DXpedition Fox as a Hound (FR-154 to FR-158, issue #225 phase 3).
///
/// <para>
/// Behaviour follows K1JT's <i>FT8 DXpedition Mode User Guide</i> (user documentation; no WSJT-X source was read):
/// the operator picks the Fox from a decode; the Hound calls <c>FOX OURS GRID</c> at the operator's transmit offset in the
/// period opposite the Fox, at most <see cref="MaxCalls"/> times; the Fox's report is answered <c>FOX OURS R±NN</c> on the
/// Fox's audio frequency, at most <see cref="MaxReports"/> times; the Fox's <c>RR73</c> completes and logs the QSO and no
/// <c>73</c> is sent.
/// </para>
///
/// <para>
/// It transmits through the same <see cref="IPttController"/> (with its watchdog and interlocks), <see cref="ITxEventBus"/>
/// and <see cref="IAdifLogWriter"/> as the answerer and caller (design D8). <see cref="QsoControllerRouter"/> owns the Hound
/// mode switch: this service does nothing until it is given an engagement.
/// </para>
///
/// <para>
/// Threading: an engagement is installed by <see cref="Start"/> only while Idle; after that only the service loop changes it.
/// An abort cancels the engagement's token (also the session watchdog), which the loop observes before it does anything else.
/// </para>
/// </summary>
public sealed class QsoHoundService : BackgroundService, IQsoController
{
    /// <summary>Calls sent without an answer before the engagement ends: 2 minutes at one call per 30 s (design D3).</summary>
    internal const int MaxCalls = 4;

    /// <summary>Reports sent without an <c>RR73</c> before the engagement ends (design D4).</summary>
    internal const int MaxReports = 3;

    /// <summary>A call's audio offset must be at least this (FR-155).</summary>
    internal const int MinCallOffsetHz = 1000;

    /// <summary>The application's transmit-offset ceiling.</summary>
    internal const int MaxCallOffsetHz = 3000;

    /// <summary>A repeated report moves this far from the Fox's frequency (FR-156) ...</summary>
    internal const int RepeatShiftHz = 300;

    /// <summary>... up when the Fox is below this frequency, otherwise down.</summary>
    internal const int RepeatShiftUpBelowHz = 600;

    private const int    GridLength = 4;
    private const string RoleName   = "hound";
    private const string Rr73       = "RR73";

    private static readonly TimeSpan Slot = TimeSpan.FromSeconds(15);

    /// <summary>One engagement with one Fox.</summary>
    internal sealed class Engagement
    {
        public required string         Fox          { get; set; }   // full call; learned later when only the base was picked
        public required string         FoxBase      { get; init; }
        public required string?        FoxGrid      { get; init; }
        public required bool           FoxIsAPhase  { get; init; }
        public required DateTimeOffset PickedCycle  { get; init; }
        public required string         OwnCall      { get; init; }
        public required string         OwnGrid      { get; init; }
        public required int            CallOffsetHz { get; init; }
        public DateTime                StartUtc     { get; set; }

        public int             CallsSent       { get; set; }
        public int             ReportsSent     { get; set; }
        public string?         RstReceived     { get; set; }   // set once the Fox has reported: the report phase
        public string          RstToSend       { get; set; } = string.Empty;
        public string          RstSent         { get; set; } = string.Empty;
        public int             FoxFreqHz       { get; set; }
        public int             ReportFreqHz    { get; set; }   // audio frequency of the last report sent
        public DateTimeOffset? FirstReportSlot { get; set; }
        public DateTimeOffset  LastTxSlot      { get; set; } = DateTimeOffset.MinValue;

        public bool InReportPhase => RstReceived is not null;
        public bool Exhausted     => InReportPhase ? ReportsSent >= MaxReports : CallsSent >= MaxCalls;
    }

    private readonly ChannelReader<DecodeBatch>  _decodeChannel;
    private readonly IConfigStore                _configStore;
    private readonly IPttController              _pttController;
    private readonly ITxEventBus                 _txEventBus;
    private readonly IAdifLogWriter              _adifLog;
    private readonly ILogger<QsoHoundService>    _logger;
    private readonly ICatState?                  _catState;
    private readonly IEngagementTargetValidator? _engagementValidator;
    private readonly IWorkedBeforeIndex?         _workedBefore;
    private readonly TimeProvider                _timeProvider;
    private readonly TimeSpan?                   _watchdogDurationOverride;
    private readonly Ft8AudioSynthesiser         _synthesiser = new();
    private readonly QueuedReplyTimer            _firstCallTimer;

    private readonly Channel<DecodeBatch> _wakeupChannel =
        Channel.CreateUnbounded<DecodeBatch>(new UnboundedChannelOptions { SingleWriter = false, SingleReader = true });

    private readonly object _stateLock = new();
    private volatile QsoState   _state = QsoState.Idle;
    private volatile Engagement? _engagement;
    private volatile bool       _keying;
    private volatile bool       _operatorAbortRequested;
    private volatile string?    _lastTxMessage;
    private DateTimeOffset      _lastBatch1Cycle = DateTimeOffset.MinValue;
    private volatile int        _abortCount;

    /// <summary>Aborts requested so far; lets a start in progress see one that found nothing to abort yet.</summary>
    internal int AbortCount => _abortCount;

    /// <summary>The running engagement, or <c>null</c>. For the router's pick decisions (FR-164) and its end-reason switch-off (FR-161).</summary>
    internal Engagement? CurrentEngagement => _engagement;

    /// <summary>
    /// Raised once when an engagement has ended and the service is Idle again: the ended engagement, and whether it ended as a
    /// completed QSO (FR-157, the Fox's <c>RR73</c>, including "already logged") rather than by no answer, exhausted reports,
    /// abort, watchdog or an error. The router decides from this whether Hound mode switches itself off (FR-161).
    /// </summary>
    internal event Action<Engagement, bool>? EngagementEnded;

    // One per engagement: cancelled by an operator abort or by the session watchdog (CancelAfter). Never disposed, as in the
    // other roles, because AbortAsync may hold the reference.
    private volatile CancellationTokenSource _txCts = new();

    /// <summary>The register of recent saves, shared with the other roles (set by the DI wiring).</summary>
    internal RecentQsoRegister Register { get; set; }

    /// <summary>Production constructor.</summary>
    public QsoHoundService(
        ChannelReader<DecodeBatch>  decodeChannel,
        IConfigStore                configStore,
        IPttController              pttController,
        ITxEventBus                 txEventBus,
        IAdifLogWriter              adifLog,
        ILogger<QsoHoundService>    logger,
        ICatState?                  catState = null,
        IEngagementTargetValidator? engagementValidator = null,
        IWorkedBeforeIndex?         workedBefore = null)
        : this(decodeChannel, configStore, pttController, txEventBus, adifLog, logger,
               TimeProvider.System, watchdogDurationOverride: null, catState, engagementValidator, workedBefore)
    {
    }

    /// <summary>Test constructor: an injectable clock and session-watchdog duration.</summary>
    internal QsoHoundService(
        ChannelReader<DecodeBatch>  decodeChannel,
        IConfigStore                configStore,
        IPttController              pttController,
        ITxEventBus                 txEventBus,
        IAdifLogWriter              adifLog,
        ILogger<QsoHoundService>    logger,
        TimeProvider                timeProvider,
        TimeSpan?                   watchdogDurationOverride,
        ICatState?                  catState = null,
        IEngagementTargetValidator? engagementValidator = null,
        IWorkedBeforeIndex?         workedBefore = null)
    {
        _decodeChannel            = decodeChannel;
        _configStore              = configStore;
        _pttController            = pttController;
        _txEventBus               = txEventBus;
        _adifLog                  = adifLog;
        _logger                   = logger;
        _timeProvider             = timeProvider;
        _watchdogDurationOverride = watchdogDurationOverride;
        _catState                 = catState;
        _engagementValidator      = engagementValidator;
        _workedBefore             = workedBefore;
        _firstCallTimer           = new QueuedReplyTimer(timeProvider);
        Register                  = new RecentQsoRegister(BandTable.DeriveBand, timeProvider);
    }

    // ── IQsoController ───────────────────────────────────────────────────────

    /// <inheritdoc/>
    public QsoState State => _state;

    /// <inheritdoc/>
    public string? Partner => _engagement?.Fox;

    /// <inheritdoc/>
    public string? LastTxMessage => _lastTxMessage;

    /// <inheritdoc/>
    public QsoRole Role => QsoRole.Hound;

    /// <inheritdoc/>
    public bool Keying => _keying;

    /// <inheritdoc/>
    public bool SessionArmed => _engagement is not null;

    // Hound mode takes the operator's pick through Prepare/Start only; the other roles' entry points do nothing here.

    /// <inheritdoc/>
    public Task AnswerCqAsync(string callsign, double frequencyHz, DateTimeOffset cqCycleStart, CancellationToken ct)
        => Task.CompletedTask;

    /// <inheritdoc/>
    public Task SelectResponderAsync(string callsign, double frequencyHz, DateTimeOffset responseCycleStart, CancellationToken ct)
        => Task.CompletedTask;

    /// <inheritdoc/>
    public Task EngageAtAsync(
        string partnerCallsign, double frequencyHz, DateTimeOffset theirCycleStart, EngagePoint point, string rawPayload, int snr,
        CancellationToken ct)
        => Task.CompletedTask;

    /// <inheritdoc/>
    public async Task AbortAsync(CancellationToken ct = default)
    {
        lock (_stateLock)
        {
            _abortCount++;
            if (_engagement is null) return;
            _operatorAbortRequested = true;
            _txCts.Cancel();
        }
        _firstCallTimer.Cancel();

        _logger.LogInformation("QsoHoundService: abort requested (state: {State}).", _state);

        try
        {
            await _pttController.KeyUpAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoHoundService: KeyUpAsync threw during abort — ignoring.");
        }
    }

    // ── The pick (FR-155) ────────────────────────────────────────────────────

    /// <summary>
    /// Checks a picked decode and builds the engagement it would start. Changes nothing, so a refused pick leaves a running
    /// engagement alone.
    /// </summary>
    internal HoundEngageResult Prepare(string message, DateTimeOffset cycleStart, bool confirmed, out Engagement? engagement)
    {
        engagement = null;
        var tx = _configStore.Current.Tx ?? new TxConfig();

        if (string.IsNullOrWhiteSpace(tx.Callsign) || string.IsNullOrWhiteSpace(tx.Grid))
            return new HoundEngageResult(false, "callsign-not-configured");
        if (!Ft8CallsignPacker.IsStandardCall(tx.Callsign))
            return new HoundEngageResult(false, "own-call-not-standard");
        if (tx.TxAudioOffsetHz < MinCallOffsetHz)
            return new HoundEngageResult(false, "offset-below-1000-hz");
        if (tx.TxAudioOffsetHz > MaxCallOffsetHz)
            return new HoundEngageResult(false, "offset-above-3000-hz");

        if (!TryIdentifyFox(message, tx.Callsign, out var fox, out var grid))
            return new HoundEngageResult(false, "fox-not-identified");

        var foxBase = QsoMessageParsing.BaseCall(fox);

        engagement = new Engagement
        {
            Fox          = fox,
            FoxBase      = foxBase,
            FoxGrid      = grid,
            FoxIsAPhase  = IsAPhase(cycleStart),
            PickedCycle  = cycleStart,
            OwnCall      = tx.Callsign,
            OwnGrid      = tx.Grid.Length > GridLength ? tx.Grid[..GridLength] : tx.Grid,
            CallOffsetHz = tx.TxAudioOffsetHz,
        };

        // Questions the operator can override: the engagement validator (FR-155) and "already in your log on this band" (FR-163).
        // One dialog shows all of them, and a confirmed pick covers all of them. The engagement is returned even when a question is
        // open, so the router can tell the Fox it is already calling (FR-164) before it asks anything.
        var reasons    = new List<string>();
        var validation = _engagementValidator?.Validate(foxBase) ?? EngagementValidationResult.Allowed;
        if (!validation.IsAllowed)
            reasons.Add(validation.RejectionReason ?? "Rejected.");
        if (IsWorkedOnThisBand(foxBase))
            reasons.Add($"{foxBase} is already in your log on this band. A Fox counts one QSO per band. Call it again?");

        if (reasons.Count > 0 && !confirmed)
        {
            _logger.LogInformation(
                "QsoHoundService: pick of '{Callsign}' needs confirmation — {Reason}", foxBase, string.Join(" / ", reasons));
            return new HoundEngageResult(false, string.Join("\n", reasons), RequiresConfirmation: true);
        }

        return new HoundEngageResult(true);
    }

    /// <summary>
    /// FR-163: the Fox is already in the log on the current band. The band comes from the same function the index registers
    /// logged QSOs under (<see cref="AdifLogWriter.DeriveBand"/>) and the same dial frequency the decoder uses, so a decode's
    /// "worked" tag and this question agree. Fails open: no index, no band or no match asks nothing.
    /// </summary>
    private bool IsWorkedOnThisBand(string foxBase)
    {
        if (_workedBefore is null) return false;
        var band = AdifLogWriter.DeriveBand(WebApp.ResolveEffectiveFrequency(_catState, _configStore.Current));
        return band is not null && _workedBefore.Resolve(foxBase, band).Contact == WorkedBeforeState.ThisBand;
    }

    /// <summary>
    /// The Fox a decode names: the station of its CQ, the sender of a standard message, or the third field of a DXpedition
    /// message. <c>false</c> for our own call, an unresolved hash, or a call whose base is not a standard call.
    /// </summary>
    internal static bool TryIdentifyFox(string message, string ownCall, out string fox, out string? grid)
    {
        grid = null;
        string candidate;

        if (QsoMessageParsing.TrySplitDxpedition(message, out var halves))
            candidate = halves.FoxField;
        else if (message.Trim().StartsWith("CQ ", StringComparison.OrdinalIgnoreCase)
                 && QsoAnswererService.TryParseCq(message, out var caller, out var cqGrid))
        {
            candidate = caller;
            grid      = cqGrid is not null && Ft8Decoder.IsAcknowledgedGrid(cqGrid) ? cqGrid : null;
        }
        else if (QsoAnswererService.TryParseMessage(message, out _, out var src, out _))
            candidate = src;
        else
            candidate = string.Empty;

        fox = QsoMessageParsing.StripBrackets(candidate).ToUpperInvariant();
        if (QsoMessageParsing.IsUnresolvedHashMarker(fox)) return false;

        var foxBase = QsoMessageParsing.BaseCall(fox);
        return Ft8CallsignPacker.IsStandardCall(foxBase)
            && !foxBase.Equals(ownCall, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Starts a prepared engagement: the first call goes out at once when the current slot is ours, otherwise at the start of
    /// the next one. <c>false</c> when an engagement is already running, or an abort arrived after <paramref name="abortsBefore"/>.
    /// <c>tx.autoAnswer</c> is deliberately NOT saved: a daemon that stops mid-engagement must not come back armed
    /// (see <see cref="IQsoController.SessionArmed"/>).
    /// </summary>
    internal bool Start(Engagement engagement, int? abortsBefore = null)
    {
        var tx = _configStore.Current.Tx ?? new TxConfig();
        lock (_stateLock)
        {
            if (_engagement is not null || (abortsBefore is { } before && _abortCount != before)) return false;
            engagement.StartUtc     = _timeProvider.GetUtcNow().UtcDateTime;
            _operatorAbortRequested = false;
            _lastTxMessage          = null;
            _txCts                  = new CancellationTokenSource();
            _txCts.CancelAfter(WatchdogDuration(tx));
            _engagement             = engagement;
            _state                  = QsoState.WaitReport;
        }

        _logger.LogInformation(
            "QsoHoundService: calling {Fox} at {FreqHz} Hz in the {Phase} period.",
            engagement.Fox, engagement.CallOffsetHz, engagement.FoxIsAPhase ? "B" : "A");
        Publish();

        // FR-166: the first call is keyed only as a WHOLE clip. In our own slot it goes out at once only when the start is no later
        // than slot minus clip (Ft8TimeHelper.IsWholeClipStart, the arithmetic AlignLateStart uses); otherwise, and in the Fox's
        // slot, it waits for the start of the next own slot. The wake-up's CycleStart is (slot - 15 s), so that CycleStart + 15 s
        // is the slot it names. An abort or the switch-off cancels the wait (AbortAsync), and the watchdog covers it.
        // The loop may be parked on a token that does not yet include the engagement's: this wake-up (a partial batch, which is heard and
        // never acted on) makes it read again with it, so an abort or the watchdog also ends a call that is still waiting.
        _wakeupChannel.Writer.TryWrite(new DecodeBatch(RoundDownTo15s(_timeProvider.GetUtcNow()) - Slot, [], DecodeBatch.PartialBatch));

        var now      = _timeProvider.GetUtcNow();
        var slot     = RoundDownTo15s(now);
        var ourSlot  = IsAPhase(slot) != engagement.FoxIsAPhase;
        if (ourSlot && Ft8TimeHelper.IsWholeClipStart(now, Ft8AudioSynthesiser.TotalSampleCount, Ft8AudioSynthesiser.SampleRateHz))
            PostWakeUp(slot);
        else
            _firstCallTimer.Arm(ourSlot ? slot + Slot + Slot : slot + Slot, PostWakeUp);
        return true;
    }

    private void PostWakeUp(DateTimeOffset slot)
        => _wakeupChannel.Writer.TryWrite(new DecodeBatch(slot - Slot, []) { IsReplyWakeUp = true });

    // ── BackgroundService ────────────────────────────────────────────────────

    /// <inheritdoc/>
    public override Task StopAsync(CancellationToken cancellationToken)
    {
        _firstCallTimer.Close();
        return base.StopAsync(cancellationToken);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (_engagement is not null && _txCts.IsCancellationRequested)
                {
                    await EndAsync(stoppingToken, _operatorAbortRequested ? "Operator abort" : "Watchdog timeout")
                        .ConfigureAwait(false);
                    continue;
                }

                var batch = await ReadNextBatchAsync(stoppingToken).ConfigureAwait(false);
                if (batch is null || (_engagement is not null && _txCts.IsCancellationRequested))
                    continue;   // aborted or timed out: handled at the top of the loop

                await ProcessBatchAsync(batch, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (OperationCanceledException)
            {
                await EndAsync(stoppingToken, _operatorAbortRequested ? "Operator abort" : "Watchdog timeout")
                    .ConfigureAwait(false);
            }
            catch (PttRefusedException ex)
            {
                _logger.LogWarning("QsoHoundService: transmit refused ({Reason}); ending the engagement.", ex.Reason);
                await EndAsync(stoppingToken, $"Transmit refused: {ex.Reason}").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "QsoHoundService: unexpected error in state {State}; ending the engagement.", _state);
                await EndAsync(stoppingToken, $"Internal error: {ex.GetType().Name}").ConfigureAwait(false);
            }
        }

        _firstCallTimer.Cancel();
    }

    /// <summary>The next decode batch or wake-up; <c>null</c> when the engagement's token fired while waiting.</summary>
    private async ValueTask<DecodeBatch?> ReadNextBatchAsync(CancellationToken stoppingToken)
    {
        using var linked = _engagement is null
            ? CancellationTokenSource.CreateLinkedTokenSource(stoppingToken)
            : CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _txCts.Token);

        while (true)
        {
            if (_wakeupChannel.Reader.TryRead(out var wakeup)) return wakeup;
            if (_decodeChannel.TryRead(out var decode))        return decode;

            var wakeupReady = _wakeupChannel.Reader.WaitToReadAsync(linked.Token).AsTask();
            var decodeReady = _decodeChannel.WaitToReadAsync(linked.Token).AsTask();
            await Task.WhenAny(wakeupReady, decodeReady).ConfigureAwait(false);

            stoppingToken.ThrowIfCancellationRequested();
            if (linked.IsCancellationRequested) return null;
        }
    }

    // ── State machine ────────────────────────────────────────────────────────

    private async Task ProcessBatchAsync(DecodeBatch batch, CancellationToken stoppingToken)
    {
        // The partial pass's rows are heard, never acted on (FR-131).
        if (batch.IsPartial) return;

        // FR-156: nothing is answered without a running engagement.
        var e = _engagement;
        if (e is null) return;

        if (batch.IsReplyWakeUp)
        {
            // Only the first call is sent by a wake-up; every later transmission follows a decode of the Fox's period.
            if (e.CallsSent == 0 && !e.InReportPhase)
                await TransmitDueAsync(e, batch.CycleStart + Slot, stoppingToken).ConfigureAwait(false);
            return;
        }

        if (batch.BatchNumber > 1)
        {
            await ProcessLateBatchAsync(e, batch, stoppingToken).ConfigureAwait(false);
            return;
        }

        if (batch.CycleStart > _lastBatch1Cycle) _lastBatch1Cycle = batch.CycleStart;

        // Only the Fox's period is heard: the same text in our own period is ignored.
        bool foxPeriod = IsAPhase(batch.CycleStart) == e.FoxIsAPhase && batch.CycleStart >= e.PickedCycle;

        if (foxPeriod)
        {
            if (IsSignOff(e, batch))
            {
                await CompleteAsync(e, stoppingToken).ConfigureAwait(false);
                return;
            }
            if (TryFindReport(e, batch, out var report, out var payload))
                Adopt(e, report, payload);
        }

        // The Fox's period after the last call or report has been heard in full (its late batches included) once a batch 1
        // two slots after that transmission arrives.
        if (e.Exhausted && batch.CycleStart >= e.LastTxSlot + Slot + Slot)
        {
            await EndAsync(stoppingToken, e.InReportPhase
                ? $"No RR73 from {e.Fox} after {MaxReports} reports"
                : $"No answer from {e.Fox} after {MaxCalls} calls").ConfigureAwait(false);
            return;
        }

        if (foxPeriod)
            await TransmitDueAsync(e, batch.CycleStart + Slot, stoppingToken).ConfigureAwait(false);
    }

    /// <summary>
    /// A supplementary batch (2 to 6) of the Fox's period: heard, never a cycle. An <c>RR73</c> completes the QSO (nothing
    /// has to be sent). A first report is answered at once when it can still start whole, otherwise after the next batch 1.
    /// </summary>
    private async Task ProcessLateBatchAsync(Engagement e, DecodeBatch batch, CancellationToken stoppingToken)
    {
        if (IsAPhase(batch.CycleStart) != e.FoxIsAPhase || batch.CycleStart < e.PickedCycle) return;

        if (IsSignOff(e, batch))
        {
            LogLate(batch.BatchNumber, LateOutcome.AppliedImmediate);
            await CompleteAsync(e, stoppingToken).ConfigureAwait(false);
            return;
        }

        if (e.InReportPhase || !TryFindReport(e, batch, out var report, out var payload))
        {
            LogLate(batch.BatchNumber, LateOutcome.NoMatch);
            return;
        }
        if (batch.CycleStart < _lastBatch1Cycle)
        {
            LogLate(batch.BatchNumber, LateOutcome.IgnoredStale);
            return;
        }

        Adopt(e, report, payload);
        if (LateBatch.CanStartWhole(_timeProvider.GetUtcNow(), batch.CycleStart) && batch.CycleStart + Slot > e.LastTxSlot)
        {
            LogLate(batch.BatchNumber, LateOutcome.AppliedImmediate);
            await TransmitDueAsync(e, batch.CycleStart + Slot, stoppingToken).ConfigureAwait(false);
        }
        else
        {
            LogLate(batch.BatchNumber, LateOutcome.AppliedDeferred);
        }
    }

    private void LogLate(int batchNumber, LateOutcome outcome)
        => _logger.LogInformation("QsoHoundService: late batch {BatchNumber} {Outcome}.", batchNumber, LateBatch.Token(outcome));

    /// <summary>
    /// <c>true</c> when the batch holds the Fox's <c>RR73</c> to us, after our report went out: <c>OURS FOX RR73</c>, or the
    /// first half of <c>OURS RR73; NEXT &lt;FOX&gt; -nn</c> (FR-157).
    /// </summary>
    private static bool IsSignOff(Engagement e, DecodeBatch batch)
    {
        if (e.FirstReportSlot is not { } reported || batch.CycleStart <= reported) return false;

        foreach (var r in batch.Results)
        {
            if (QsoMessageParsing.TrySplitDxpedition(r.Message, out var halves))
            {
                if (QsoMessageParsing.DestMatchesOwnCallsign(halves.Rr73To, e.OwnCall)
                    && QsoMessageParsing.FoxFieldMatches(halves.FoxField, e.Fox))
                {
                    LearnFullCall(e, halves.FoxField);
                    return true;
                }
            }
            else if (QsoAnswererService.TryParseMessage(r.Message, out var dest, out var src, out var payload)
                     && payload.Equals(Rr73, StringComparison.OrdinalIgnoreCase)
                     && QsoMessageParsing.DestMatchesOwnCallsign(dest, e.OwnCall)
                     && QsoMessageParsing.IsFoxCall(src, e.Fox))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The Fox's report to us: <c>OURS FOX -nn</c>, or the second half of <c>PREV RR73; OURS &lt;FOX&gt; -nn</c> (FR-156).
    /// </summary>
    private static bool TryFindReport(Engagement e, DecodeBatch batch, out DecodeResult decode, out string report)
    {
        foreach (var r in batch.Results)
        {
            if (QsoMessageParsing.TrySplitDxpedition(r.Message, out var halves))
            {
                if (QsoMessageParsing.DestMatchesOwnCallsign(halves.ReportTo, e.OwnCall)
                    && QsoMessageParsing.FoxFieldMatches(halves.FoxField, e.Fox)
                    && IsPlainReport(halves.Report))
                {
                    LearnFullCall(e, halves.FoxField);
                    decode = r;
                    report = halves.Report;
                    return true;
                }
            }
            else if (QsoAnswererService.TryParseMessage(r.Message, out var dest, out var src, out var payload)
                     && IsPlainReport(payload)
                     && QsoMessageParsing.DestMatchesOwnCallsign(dest, e.OwnCall)
                     && QsoMessageParsing.IsFoxCall(src, e.Fox))
            {
                decode = r;
                report = payload;
                return true;
            }
        }

        decode = null!;
        report = string.Empty;
        return false;
    }

    /// <summary>A report to a Hound is <c>±nn</c>; a roger report (<c>R±nn</c>) is another Hound's message.</summary>
    private static bool IsPlainReport(string payload)
        => payload.Length == 3 && payload[0] is '+' or '-' && char.IsAsciiDigit(payload[1]) && char.IsAsciiDigit(payload[2]);

    /// <summary>Takes the full call from a resolved hash field, when the pick only gave the base call (design D7).</summary>
    private static void LearnFullCall(Engagement e, string foxField)
    {
        var inner = QsoMessageParsing.StripBrackets(foxField);
        if (!QsoMessageParsing.IsUnresolvedHashMarker(inner) && inner.Contains('/') && !e.Fox.Contains('/'))
            e.Fox = inner.ToUpperInvariant();
    }

    /// <summary>
    /// Records the Fox's report. The first one enters the report phase; a later one refreshes the values without touching the
    /// count of reports already sent.
    /// </summary>
    private void Adopt(Engagement e, DecodeResult decode, string report)
    {
        bool first = !e.InReportPhase;
        e.RstReceived = report;
        e.RstToSend   = "R" + QsoCallerService.FormatSnrReport(decode.Snr);
        e.FoxFreqHz   = decode.FreqHz;
        if (!first) return;

        _logger.LogInformation("QsoHoundService: report {Report} from {Fox} at {FreqHz} Hz.", report, e.Fox, decode.FreqHz);
        _firstCallTimer.Cancel();
        ResetWatchdog();
        SetState(QsoState.WaitRr73);
    }

    /// <summary>
    /// Sends the call or the report due in <paramref name="slot"/>, if it is ours, not yet used, not past the last-start
    /// limit, and the count allows it.
    /// </summary>
    private async Task TransmitDueAsync(Engagement e, DateTimeOffset slot, CancellationToken stoppingToken)
    {
        if (slot <= e.LastTxSlot || e.Exhausted) return;

        // A batch handled very late must not key in the Fox's period.
        var now     = _timeProvider.GetUtcNow();
        var current = RoundDownTo15s(now);
        if (IsAPhase(current) == e.FoxIsAPhase || Ft8TimeHelper.IsPastLastStart(now)) return;

        bool   report = e.InReportPhase;

        // FR-166: the first call is a whole clip or it waits for the next own slot, whichever path got us here (a decode batch handled late
        // included). `current` is our slot, by the guard above.
        if (!report && e.CallsSent == 0
            && !Ft8TimeHelper.IsWholeClipStart(now, Ft8AudioSynthesiser.TotalSampleCount, Ft8AudioSynthesiser.SampleRateHz))
        {
            _firstCallTimer.Arm(current + Slot + Slot, PostWakeUp);
            return;
        }

        string message;
        int    freqHz;
        if (report)
        {
            message = $"{e.FoxBase} {e.OwnCall} {e.RstToSend}";
            freqHz  = e.ReportsSent == 0 ? e.FoxFreqHz
                    : e.FoxFreqHz + (e.FoxFreqHz < RepeatShiftUpBelowHz ? RepeatShiftHz : -RepeatShiftHz);
        }
        else
        {
            message = $"{e.FoxBase} {e.OwnCall} {e.OwnGrid}";
            freqHz  = e.CallOffsetHz;
        }

        var rst = e.RstToSend;
        _lastTxMessage = message;
        var waitState = report ? QsoState.WaitRr73 : QsoState.WaitReport;
        SetState(report ? QsoState.TxReport : QsoState.TxAnswer);

        if (await TransmitAsync(message, freqHz, stoppingToken).ConfigureAwait(false))
        {
            e.LastTxSlot = current;
            if (report)
            {
                e.ReportsSent++;
                e.RstSent         = rst;
                e.ReportFreqHz    = freqHz;
                e.FirstReportSlot ??= current;
                if (e.Exhausted) ResetWatchdog();   // time for the last listen
            }
            else
            {
                e.CallsSent++;
                if (e.CallsSent == 1 || e.Exhausted) ResetWatchdog();
            }
        }

        SetState(waitState);
    }

    // ── Completion (FR-157) ──────────────────────────────────────────────────

    private async Task CompleteAsync(Engagement e, CancellationToken stoppingToken)
    {
        SetState(QsoState.QsoComplete);
        _logger.LogInformation(
            "QsoHoundService: QSO with {Fox} complete; our report was sent at {AudioHz} Hz audio.", e.Fox, e.ReportFreqHz);

        var tx   = _configStore.Current.Tx ?? new TxConfig();
        var dial = WebApp.ResolveEffectiveFrequency(_catState, _configStore.Current);
        var record = new QsoRecord
        {
            PartnerCallsign  = e.Fox,
            PartnerGrid      = e.FoxGrid,
            RstSent          = e.RstSent,
            RstRcvd          = e.RstReceived!,
            QsoStartUtc      = e.StartUtc,
            QsoEndUtc        = Ft8TimeHelper.DeriveFt8CycleStartUtc(_timeProvider.GetUtcNow().UtcDateTime),
            OperatorCallsign = e.OwnCall,
            OperatorGrid     = tx.Grid,
            DialFrequencyMHz = dial,   // as the other roles record it; the audio frequency is in the log line above
        };

        // Logged once: the shared register and the existing confirmation setting, as in the other roles. A Hound records no
        // "completion" there, so Resend last can never send a Hound message (FR-158).
        var band = Register.BandOf(record.DialFrequencyMHz);
        if (Register.RecentlyLoggedAt(e.Fox, band) is { } loggedAt)
        {
            _logger.LogInformation(
                "QsoHoundService: QSO with {Fox} was already logged at {LoggedAt:HH:mm:ss}Z — no second record.",
                e.Fox, loggedAt.UtcDateTime);
        }
        else if (tx.QsoConfirmation)
        {
            _txEventBus.PublishQsoReview(record, tx.RetainedTxPower, tx.RetainedComment, tx.RetainedPropMode);
        }
        else
        {
            await _adifLog.AppendQsoAsync(record).ConfigureAwait(false);
            Register.RecordLogged(e.Fox, band);
        }

        await EndAsync(stoppingToken).ConfigureAwait(false);
    }

    // ── TX ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Keys one message, time-aligned to the slot exactly as the other roles do (#259). <c>false</c> when nothing was keyed.
    /// </summary>
    private async Task<bool> TransmitAsync(string message, int freqHz, CancellationToken stoppingToken)
    {
        _logger.LogInformation("QsoHoundService: TX → \"{Message}\" at {FreqHz} Hz.", message, freqHz);

        var tones = new byte[Ft8Encoder.ToneCount];
        Ft8Encoder.EncodeMessage(message, tones);
        var samples = _synthesiser.Synthesise(tones, freqHz);

        var now  = _timeProvider.GetUtcNow();
        var late = Ft8TimeHelper.ApplyLateStart(now, samples, Ft8AudioSynthesiser.SampleRateHz);
        if (!late.Alignment.ShouldKey) return false;
        samples = Ft8TimeHelper.ClampToWindowBoundary(now, late.Samples!, Ft8AudioSynthesiser.SampleRateHz, out _);
        if (samples.Length == 0) return false;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, _txCts.Token);
        linked.Token.ThrowIfCancellationRequested();   // aborted while the audio was being built: never key
        _pttController.LoadAudio(samples);

        _keying = true;
        Publish();
        try
        {
            await _pttController.KeyDownAsync(linked.Token).ConfigureAwait(false);
        }
        finally
        {
            try
            {
                await _pttController.KeyUpAsync(CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "QsoHoundService: KeyUpAsync threw after a transmission — ignoring.");
            }
            _keying = false;
            Publish();
        }
        linked.Token.ThrowIfCancellationRequested();
        return true;
    }

    // ── State transitions ────────────────────────────────────────────────────

    private void SetState(QsoState state)
    {
        _state = state;
        Publish();
    }

    private void Publish()
        => _txEventBus.Publish(
            state:             _state.ToString(),
            role:              RoleName,
            partner:           _engagement?.Fox,
            autoAnswerEnabled: true,
            keying:            _keying,
            lastTxMessage:     _lastTxMessage);

    /// <summary>Ends the engagement, whatever the reason (<c>null</c> = completed): unkeys, disarms and goes Idle.</summary>
    private async Task EndAsync(CancellationToken stoppingToken, string? abortReason = null)
    {
        var e = _engagement;
        if (e is null) return;

        _firstCallTimer.Cancel();
        _operatorAbortRequested = false;

        try
        {
            await _pttController.KeyUpAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoHoundService: KeyUpAsync threw while ending — ignoring.");
        }

        try
        {
            var current = _configStore.Current;
            await _configStore.SaveAsync(
                current with { Tx = (current.Tx ?? new TxConfig()) with { AutoAnswer = false } },
                stoppingToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "QsoHoundService: failed to save autoAnswer=false — ignoring.");
        }

        if (abortReason is not null)
            _logger.LogInformation("QsoHoundService: engagement with {Fox} ended — {Reason}.", e.Fox, abortReason);

        // Publish BEFORE going Idle: whoever waits for Idle (the router switching Hound mode off) publishes after us.
        _txEventBus.Publish(
            state:             QsoState.Idle.ToString(),
            role:              RoleName,
            partner:           null,
            autoAnswerEnabled: false,
            abortReason:       abortReason,
            keying:            _keying,
            lastTxMessage:     _lastTxMessage);

        lock (_stateLock)
        {
            _engagement = null;
            _state      = QsoState.Idle;
        }

        // FR-161: tell the router, now that the engagement is gone, why it ended (null reason = a completed QSO).
        try { EngagementEnded?.Invoke(e, abortReason is null); }
        catch (Exception ex) { _logger.LogWarning(ex, "QsoHoundService: an engagement-ended handler threw — ignoring."); }
    }

    // ── Watchdog and phases ──────────────────────────────────────────────────

    private TimeSpan WatchdogDuration(TxConfig tx)
        => _watchdogDurationOverride ?? TimeSpan.FromMinutes(Math.Clamp(tx.WatchdogMinutes, 1, 60));

    /// <summary>Restarts the session watchdog. Re-times the same token, so an abort already given is never lost.</summary>
    private void ResetWatchdog()
        => _txCts.CancelAfter(WatchdogDuration(_configStore.Current.Tx ?? new TxConfig()));

    private static bool IsAPhase(DateTimeOffset cycleStart) => cycleStart.Second % 30 == 0;

    private static DateTimeOffset RoundDownTo15s(DateTimeOffset t)
        => new(t.Year, t.Month, t.Day, t.Hour, t.Minute, t.Second / 15 * 15, 0, TimeSpan.Zero);
}
