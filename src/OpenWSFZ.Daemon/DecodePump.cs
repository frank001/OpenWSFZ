using System.Diagnostics;
using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;
using OpenWSFZ.Ft8;

namespace OpenWSFZ.Daemon;

/// <summary>
/// Everything <see cref="DecodePump"/> touches, as delegates and channel writers, so the pump can be driven by a
/// test or a replay harness without the daemon host (sub-feas-speed-redesign two-stage publish, design.md D9).
/// <c>Program.cs</c> wires each one to the real service it used to call inline.
/// </summary>
internal sealed record DecodePumpDependencies(
    Func<double?>                                                      CurrentDialFrequency,
    Func<double>                                                       FallbackDialFrequency,
    Func<double, string?>                                              DeriveBand,
    Func<float[], DateTime, string?, Func<int, IReadOnlyList<DecodeResult>, Task>, CancellationToken, Task> DecodeStaged,
    Func<IReadOnlyList<DecodeResult>, IReadOnlyList<DecodeResult>>    ApplyNoiseSuppression,
    Func<IReadOnlyList<DecodeResult>, Task>                            PublishToPanel,
    Func<DateTime, double, IReadOnlyList<DecodeResult>, Task>          AppendAllTxt,
    Action<float[], DateTime, DateTime, int, double>                   EnqueueArchive,
    Func<DecodeResult, DecodeFilterState?>                             AdmitNewValues,
    Action<DecodeFilterState>                                          PublishFilterState,
    ChannelWriter<DecodeBatch>                                         AnswererChannel,
    ChannelWriter<DecodeBatch>                                         CallerChannel,
    ChannelWriter<DecodeBatch>                                         ExternalReportingChannel,
    ILogger                                                            Logger)
{
    /// <summary>
    /// psk-reporter-upload (#262): optional. The PSK Reporter upload's own queue (every batch 1 to 4, after noise suppression, never
    /// early-decode preview rows). <c>null</c> (the default; every existing caller) means the pump writes nothing there and is the
    /// pre-change pump, call for call.
    /// </summary>
    public ChannelWriter<DecodeBatch>? PskReporterChannel { get; init; }

    /// <summary>Hound mode (FR-154): the Hound service's own queue, fed the same batches as the answerer's and caller's.</summary>
    public ChannelWriter<DecodeBatch>? HoundChannel { get; init; }

    /// <summary>
    /// PATH-LOG (FR-183): takes what the decoder withheld from the cycle just decoded and logs it, with the cycle's start and dial frequency. <c>null</c> (the default;
    /// every existing caller): nothing is taken. Called after the cycle's last batch, inside the decode gate.
    /// </summary>
    public Func<DateTime, double, Task>? LogWithheld { get; init; }

    /// <summary>
    /// decodes-before-slot-end (FR-131): the partial pass, or <c>null</c> (the default; every existing caller): then there is no pass, no gate wait of
    /// consequence, no filter and no <c>partial:</c> line, and the pump is the pre-change pump, call for call.
    /// </summary>
    public PartialPassDependencies? Partial { get; init; }

    /// <summary>
    /// NOISE-HUM (FR-187): takes each full window the pump decodes (window audio, cycle start, dial frequency) and measures its level and hum on its own task.
    /// It returns at once and never throws, and the pump never waits for it. <c>null</c> (the default; every existing caller): nothing is measured.
    /// </summary>
    public Action<float[], DateTime, double?>? MeasureNoise { get; init; }
}

/// <summary>What the partial pass needs beyond the pump's own delegates.</summary>
/// <param name="Decode">The partial pass: window audio, captured samples, cycle start, band, native budget in milliseconds.</param>
/// <param name="CutSeconds">The configured cut, for the log line of a cycle the pass never saw.</param>
/// <param name="UtcNow">The clock the budget is measured on.</param>
internal sealed record PartialPassDependencies(
    Func<float[], int, DateTime, string?, int, CancellationToken, Task<PartialDecodeResult>> Decode,
    Func<double>                                                                             CutSeconds,
    Func<DateTime>                                                                           UtcNow);

/// <summary>
/// The decode pump: reads completed PCM windows, decodes each, and publishes the result to every consumer.
///
/// <para>
/// Extracted from <c>Program.cs</c> so it is testable (REMOVE-CLASSIC: every window goes through the staged decode entry).
/// </para>
///
/// <para><b>Staged publish (design.md D9).</b> Round 0 is published as
/// <b>batch 1</b> through <see cref="PublishFirstAsync"/> as soon as it returns, and the later rounds' new
/// decodes follow as further batches through <see cref="PublishSecondAsync"/>, or not at all if there is nothing new. The pump stays serial: it does not
/// read the next window until the cycle's last batch has been published or abandoned.</para>
///
/// <para><b>Who receives batch 2 and 3 (P-4/P-5/P-6, amended by late-batches-in-qso).</b> The decode panel, ALL.TXT,
/// decode-filter admission, external reporting and, now, the QSO answerer and caller, carrying <c>BatchNumber</c> 2, 3, 4, 5 or 6 (6: the XC-BUILD template stage's batch; 4: the
/// coherent-fallback batch on Deep; on Normal the fallback is batch 3; 5: the LATE-SUB late round's batch, Deep only, which can arrive too late to
/// affect that cycle's TX decision, as batch 4 can).
/// The services treat such a batch as <i>heard</i> (it may drive a message-driven transition, and the answerer merges it
/// into its per-cycle snapshot) but never as a <i>cycle</i> (no retry, no CQ-repeat count). NOT the cycle-audio
/// archive: it enqueues the window once, at batch 1, with the pass-0 count.</para>
///
/// <para><b>The partial pass (FR-131).</b> Before the slot ends, <see cref="RunPartialAsync"/> publishes one first-round decode of the audio so far as
/// ordinary decodes (batch <see cref="DecodeBatch.PartialBatch"/> for the QSO services). The full-window batches then leave out, for every sink but the
/// QSO channels, the texts already published. The two never decode at once (<see cref="DecodeGate"/>).</para>
/// </summary>
internal sealed class DecodePump
{
    private const int SampleRate = 12_000;
    private static readonly TimeSpan SlotLength = TimeSpan.FromSeconds(15);

    /// <summary>FR-131: the partial pass's native budget ends this long before the window closes. It does not bound tier A.</summary>
    internal static readonly TimeSpan PartialBudgetMargin = TimeSpan.FromMilliseconds(200);

    /// <summary>FR-131: with less budget than this left, the pass is skipped.</summary>
    internal static readonly TimeSpan PartialMinimumBudget = TimeSpan.FromMilliseconds(100);

    private readonly DecodePumpDependencies _d;
    private readonly PartialPassLedger _ledger = new();

    /// <summary>
    /// FR-131: one native decode at a time, and one writer of the sinks. The pump holds it around the whole staged decode of a window (all batches); the
    /// partial pass takes it only if it is free, and publishes everything before releasing it.
    /// </summary>
    internal SemaphoreSlim DecodeGate { get; } = new(1, 1);

    public DecodePump(DecodePumpDependencies dependencies) => _d = dependencies;

    /// <summary>
    /// Runs until <paramref name="windows"/> completes or <paramref name="stoppingToken"/> is cancelled. Serial: the
    /// next window is not read until the current one is fully handled (both batches, or batch 1 alone).
    /// </summary>
    public async Task RunAsync(
        IAsyncEnumerable<(float[] Pcm, DateTime CycleStart, double? DialFrequency)> windows,
        CancellationToken stoppingToken)
    {
        await foreach (var (pcmWindow, cycleStart, windowDialFreq) in windows.WithCancellation(stoppingToken))
        {
            // cycle-audio-archive: sampled as close to the window's actual close as possible
            // (design.md Decision 6 — "the true wall-clock instant the window closed"), before
            // any decode latency below is incurred.
            var windowClosedUtc = DateTime.UtcNow;
            double gateWaitMs = 0;
            try
            {
                // Snapshot the live frequency immediately before decoding.
                // If a band change occurred during the 15-second capture window, the audio
                // spans two bands and cannot be reliably labeled with either frequency.
                // Discard the cycle: a mislabeled decode is worse than no decode (FR-032,
                // defect: dial-freq-snapshot).
                var currentDialFreq = _d.CurrentDialFrequency();
                if (windowDialFreq != currentDialFreq)
                {
                    _d.Logger.LogInformation(
                        "Cycle {CycleStart:HH:mm:ss}: discarded — dial frequency changed " +
                        "from {Before} to {After} MHz during capture window.",
                        cycleStart,
                        windowDialFreq?.ToString("F3") ?? "unknown",
                        currentDialFreq?.ToString("F3") ?? "unknown");
                    continue;
                }

                // cycleStart is the UTC instant at which CycleFramer began accumulating
                // this window — the authoritative cycle timestamp (R3 / FR-028).
                // dialFreq falls back to the configured value when CAT is absent.
                var dialFreq = windowDialFreq ?? _d.FallbackDialFrequency();

                // qso-confirmation-band-awareness: resolve the session's current active band
                // alongside dialFreq, using the same already-trustworthy (D-013) value.
                var currentBand = _d.DeriveBand(dialFreq);

                // NOISE-HUM (FR-187): after the dial discard above (a discarded window is not measured), before and outside the decode gate. The monitor copies the
                // window and measures on its own task; this call returns at once.
                _d.MeasureNoise?.Invoke(pcmWindow, cycleStart, windowDialFreq);

                // REMOVE-CLASSIC: every window takes the staged entry. Batch 1 is published as ever; the later batches (the lean engine's rounds, the
                // cross-cycle stage and its extra round) go to the same sinks (panel, ALL.TXT, filter admission, external reporting and the answerer and
                // caller as supplementary batches; not the archive), each as soon as it exists.
                var waited = Stopwatch.StartNew();
                await DecodeGate.WaitAsync(stoppingToken);
                gateWaitMs = waited.Elapsed.TotalMilliseconds;
                try
                {
                    await _d.DecodeStaged(
                        pcmWindow, cycleStart, currentBand,
                        (batchNumber, batch) => batchNumber == 1
                            ? PublishFirstAsync(batch, pcmWindow, cycleStart, windowClosedUtc, dialFreq)
                            : batch.Count > 0 ? PublishSecondAsync(batch, cycleStart, dialFreq, batchNumber) : Task.CompletedTask,
                        stoppingToken);
                    if (_d.LogWithheld is { } logWithheld)
                        await logWithheld(cycleStart, dialFreq);
                }
                finally
                {
                    DecodeGate.Release();
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // clean shutdown
            }
            catch (Exception ex)
            {
                _d.Logger.LogError(ex, "Decode error: {Message}", ex.Message);
            }
            finally
            {
                // FR-131: one line per cycle, after its last batch (or its discard or failure).
                if (_d.Partial is { } partial && !stoppingToken.IsCancellationRequested)
                    _ledger.Finish(cycleStart, gateWaitMs, partial.CutSeconds(), _d.Logger);
            }
        }
    }

    // ── The partial pass (decodes-before-slot-end, FR-131) ────────────────────

    /// <summary>Handles the framer's partial windows until <paramref name="windows"/> completes or the daemon stops. Never stops on a fault.</summary>
    public async Task RunPartialAsync(IAsyncEnumerable<PartialWindow> windows, CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var window in windows.WithCancellation(stoppingToken))
                await HandlePartialAsync(window, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // clean shutdown
        }
    }

    /// <summary>
    /// One partial window: the dial rule, the gate (never waited for), the budget, the pass, and its publishing, all of it before the gate is released.
    /// Its rows are ordinary decodes for the panel, ALL.TXT, filter admission, external reporting and PSK Reporter; the QSO services get them as a
    /// <see cref="DecodeBatch.PartialBatch"/>. Not the cycle-audio archive. A failure skips this cycle's pass and nothing else.
    /// </summary>
    internal async Task HandlePartialAsync(PartialWindow window, CancellationToken ct = default)
    {
        if (_d.Partial is not { } partial) return;
        double cutSeconds = (double)window.CapturedSamples / SampleRate;

        try
        {
            // The same rule as the pump's own: rows must not be labelled with a band the audio was not captured on.
            if (window.DialFrequencyMHz != _d.CurrentDialFrequency())
            {
                _ledger.RecordPass(window.CycleStart, PartialPassLedger.SkippedDial, cutSeconds);
                return;
            }

            if (!DecodeGate.Wait(0, ct))
            {
                _ledger.RecordPass(window.CycleStart, PartialPassLedger.SkippedBusy, cutSeconds);
                return;
            }

            try
            {
                var budget = window.CycleStart + SlotLength - partial.UtcNow() - PartialBudgetMargin;
                if (budget < PartialMinimumBudget)
                {
                    _ledger.RecordPass(window.CycleStart, PartialPassLedger.SkippedBudget, cutSeconds);
                    return;
                }

                var dialFreq = window.DialFrequencyMHz ?? _d.FallbackDialFrequency();
                var sw       = Stopwatch.StartNew();
                var result   = await partial.Decode(
                    window.Pcm, window.CapturedSamples, window.CycleStart, _d.DeriveBand(dialFreq), (int)budget.TotalMilliseconds, ct);
                double wallMs = sw.Elapsed.TotalMilliseconds;

                if (result.Rows.Count > 0)
                    await PublishPartialAsync(result.Rows, window.CycleStart, dialFreq);

                // Recorded after the publishing and before the gate is released, so the full window cannot miss it. If publishing failed half way, the
                // texts are not recorded: the full window then shows them (twice is better than not at all).
                _ledger.RecordPass(window.CycleStart, result.Failed ? PartialPassLedger.Error : PartialPassLedger.Ran, cutSeconds,
                    wallMs, result.CpuMs, result.Rows);
            }
            finally
            {
                DecodeGate.Release();
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            _d.Logger.LogWarning(ex, "Partial pass of cycle {CycleStart:HH:mm:ss} failed: {Message}", window.CycleStart, ex.Message);
            _ledger.RecordPass(window.CycleStart, PartialPassLedger.Error, cutSeconds);
        }
    }

    private async Task PublishPartialAsync(IReadOnlyList<DecodeResult> results, DateTime cycleStart, double dialFreq)
    {
        var visibleResults = _d.ApplyNoiseSuppression(results);

        _ = _d.PublishToPanel(visibleResults);
        await _d.AppendAllTxt(cycleStart, dialFreq, results);

        AdmitAndBroadcastFilterState(visibleResults);

        var batch = new DecodeBatch(new DateTimeOffset(cycleStart, TimeSpan.Zero), visibleResults, DecodeBatch.PartialBatch, KnownDial(dialFreq));
        var offered = WithoutOsd(batch);                          // the partial pass runs no ordered-statistics step
        _d.AnswererChannel.TryWrite(offered);
        _d.CallerChannel.TryWrite(offered);
        _d.HoundChannel?.TryWrite(offered);
        _d.ExternalReportingChannel.TryWrite(offered);
        _d.PskReporterChannel?.TryWrite(offered);
    }

    /// <summary>
    /// FR-131: the rows of a full-window batch that the partial pass has not already published for this cycle. Used for the panel, ALL.TXT, filter
    /// admission, external reporting and PSK Reporter only: the QSO services always get the batch in full. Returns <paramref name="rows"/> itself when
    /// there is nothing to drop.
    /// </summary>
    private static IReadOnlyList<DecodeResult> Unpublished(IReadOnlyList<DecodeResult> rows, IReadOnlySet<string>? published)
        => published is null || !rows.Any(r => published.Contains(r.Message))
            ? rows
            : rows.Where(r => !published.Contains(r.Message)).ToList();

    /// <summary>
    /// Publishes a cycle's single batch (flag OFF) or batch 1 (flag ON) to EVERY consumer, in the order the inline
    /// pump always used.
    /// </summary>
    internal async Task PublishFirstAsync(
        IReadOnlyList<DecodeResult> results, float[] pcmWindow, DateTime cycleStart, DateTime windowClosedUtc,
        double dialFreq)
    {
        // decode-noise-suppression: a deliberate, operator-opt-in exception to the
        // region-lookup capability's "a lookup miss ... SHALL still reach ALL.TXT and the
        // UI" invariant — see DecodeNoiseSuppressionFilter's doc comment. region-lookup's
        // own resolution logic above is untouched; only the decode-panel broadcast and the
        // QSO-controller batches below are gated. ALL.TXT (next line) always receives the
        // unfiltered `results`.
        var visibleResults = _d.ApplyNoiseSuppression(results);
        var shown          = _d.Partial is null ? null : _ledger.NoteFullBatch(cycleStart, results);   // FR-131: what the partial pass published
        var newResults     = Unpublished(results, shown);
        var newVisible     = Unpublished(visibleResults, shown);

        _ = _d.PublishToPanel(newVisible); // fire-and-forget: do not await WebSocket delivery
        await _d.AppendAllTxt(cycleStart, dialFreq, newResults); // unfiltered by noise suppression — ALL.TXT unaffected

        // cycle-audio-archive: non-blocking enqueue; the archive's own dedicated writer
        // task performs all file I/O (design.md Decision 2 — the pump must never await
        // disk I/O). decodeCount is unfiltered `results.Count`, matching ALL.TXT above —
        // Decoded/NoDecodes mode selection reflects what the decoder actually produced,
        // not what decode-noise-suppression hides from the UI. Runs ONCE per cycle, here (P-6).
        _d.EnqueueArchive(pcmWindow, cycleStart, windowClosedUtc, results.Count, dialFreq);

        AdmitAndBroadcastFilterState(newVisible);

        // Fan-out to both QSO controller channels (non-blocking; DropOldest when full).
        // QsoControllerRouter activates only one service at a time via IsActive flags;
        // the inactive service's HandleIdleAsync is a no-op, so the extra batches are cheap.
        var batch = new DecodeBatch(new DateTimeOffset(cycleStart, TimeSpan.Zero), visibleResults, DialFrequencyMHz: KnownDial(dialFreq));
        var reported = WithoutUnconfirmed(ReferenceEquals(newVisible, visibleResults) ? batch : batch with { Results = newVisible });
        var engaged = WithoutOsdOutsideQso(batch);
        _d.AnswererChannel.TryWrite(engaged);
        _d.CallerChannel.TryWrite(engaged);
        _d.HoundChannel?.TryWrite(WithoutOsd(batch));             // FR-182: Hound mode gets no ordered-statistics row
        _d.ExternalReportingChannel.TryWrite(reported);
        _d.PskReporterChannel?.TryWrite(reported);
    }

    /// <summary>
    /// OSD-ACT (FR-182): the batch as the answerer and the caller get it: without any ordered-statistics row except one from the partner of the QSO in progress
    /// (<see cref="DecodeResult.OsdInQso"/>, set by the decoder). The service checks the partner again before it acts. Returns <paramref name="batch"/> itself when
    /// there is nothing to drop.
    /// </summary>
    private static DecodeBatch WithoutOsdOutsideQso(DecodeBatch batch)
        => batch.Results.Any(r => r.OsdRescued && !r.OsdInQso)
            ? batch with { Results = batch.Results.Where(r => !r.OsdRescued || r.OsdInQso).ToList() }
            : batch;

    /// <summary>
    /// OSD-RESCUE (FR-173): the batch without any ordered-statistics row, as the Hound service (and the partial pass's consumers) get it. The panel and ALL.TXT keep
    /// them. Returns <paramref name="batch"/> itself when there is nothing to drop.
    /// </summary>
    private static DecodeBatch WithoutOsd(DecodeBatch batch)
        => batch.Results.Any(r => r.OsdRescued) ? batch with { Results = batch.Results.Where(r => !r.OsdRescued).ToList() } : batch;

    /// <summary>
    /// OSD-ACT (FR-180): the batch as the spot uploader and the external reporting feed get it: without the ordered-statistics rows that did not pass the live test.
    /// Returns <paramref name="batch"/> itself when there is nothing to drop.
    /// </summary>
    private static DecodeBatch WithoutUnconfirmed(DecodeBatch batch)
        => batch.Results.Any(r => r.OsdRescued && !r.OsdActionable)
            ? batch with { Results = batch.Results.Where(r => !r.OsdRescued || r.OsdActionable).ToList() }
            : batch;

    /// <summary>psk-reporter-upload (#262): the dial frequency a batch carries, or <c>null</c> when the pump had none (a 0 fallback).</summary>
    private static double? KnownDial(double dialFreqMHz) => dialFreqMHz > 0 ? dialFreqMHz : null;

    /// <summary>
    /// Publishes batch 2 (or, on the Deep path, batch 3, the coherent fallback's batch 4 / Normal batch 3, or the late round's batch 5) of a flag-ON cycle: the panel (appended, never replacing), ALL.TXT
    /// (appended, same stamp), decode-filter admission, external reporting and, since late-batches-in-qso, the answerer and
    /// caller channels carrying <paramref name="batchNumber"/> (the services treat it as heard but never as a cycle).
    /// Deliberately NOT the cycle-audio archive (P-6; see the class remarks).
    /// </summary>
    internal async Task PublishSecondAsync(
        IReadOnlyList<DecodeResult> results, DateTime cycleStart, double dialFreq, int batchNumber = 2)
    {
        var visibleResults = _d.ApplyNoiseSuppression(results);
        var shown          = _d.Partial is null ? null : _ledger.NoteFullBatch(cycleStart, results);
        var newResults     = Unpublished(results, shown);
        var newVisible     = Unpublished(visibleResults, shown);

        _ = _d.PublishToPanel(newVisible);
        await _d.AppendAllTxt(cycleStart, dialFreq, newResults);

        AdmitAndBroadcastFilterState(newVisible);

        var batch = new DecodeBatch(new DateTimeOffset(cycleStart, TimeSpan.Zero), visibleResults, batchNumber, KnownDial(dialFreq));
        var reported = WithoutUnconfirmed(ReferenceEquals(newVisible, visibleResults) ? batch : batch with { Results = newVisible });

        // OSD-RESCUE / OSD-ACT (FR-175, FR-180, FR-182): a batch of nothing but ordered-statistics rows exists only because of those settings, so no QSO service hears
        // of it, not even as an empty batch, unless it holds a row of the QSO in progress (then the answerer and caller get those rows only); the spot uploader and
        // the external feed get it only when it holds an actionable row. (A batch emptied by noise suppression is still written, as ever.)
        if (results.Count > 0 && results.All(r => r.OsdRescued))
        {
            if (results.Any(r => r.OsdInQso))
            {
                var partner = WithoutOsdOutsideQso(batch);
                _d.AnswererChannel.TryWrite(partner);
                _d.CallerChannel.TryWrite(partner);
            }
            if (results.Any(r => r.OsdActionable))
            {
                _d.ExternalReportingChannel.TryWrite(reported);
                _d.PskReporterChannel?.TryWrite(reported);
            }
            return;
        }

        var engaged = WithoutOsdOutsideQso(batch);
        _d.AnswererChannel.TryWrite(engaged);
        _d.CallerChannel.TryWrite(engaged);
        _d.HoundChannel?.TryWrite(WithoutOsd(batch));
        _d.ExternalReportingChannel.TryWrite(reported);
        _d.PskReporterChannel?.TryWrite(reported);
    }

    /// <summary>
    /// fix-decode-filter-new-value-admission, design.md Decision 4: admit any previously-unseen attribute value on a
    /// narrowed-but-non-empty axis BEFORE the QSO-controller fan-out, so this same decode cycle's engagement decision
    /// sees the already-corrected filter state. Runs unconditionally (no WebSocketHub.HasClients gate). Coalesced to
    /// at most one broadcast per batch, not once per admitted value.
    /// </summary>
    private void AdmitAndBroadcastFilterState(IReadOnlyList<DecodeResult> visibleResults)
    {
        DecodeFilterState? admittedState = null;
        foreach (var r in visibleResults)
        {
            var updated = _d.AdmitNewValues(r);
            if (updated is not null)
                admittedState = updated;
        }
        if (admittedState is not null)
            _d.PublishFilterState(admittedState);
    }
}
