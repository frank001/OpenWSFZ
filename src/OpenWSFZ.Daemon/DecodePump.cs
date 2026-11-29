using System.Threading.Channels;
using Microsoft.Extensions.Logging;
using OpenWSFZ.Abstractions;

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
}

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
/// </summary>
internal sealed class DecodePump
{
    private readonly DecodePumpDependencies _d;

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

                // REMOVE-CLASSIC: every window takes the staged entry. Batch 1 is published as ever; the later batches (the lean engine's rounds, the
                // cross-cycle stage and its extra round) go to the same sinks (panel, ALL.TXT, filter admission, external reporting and the answerer and
                // caller as supplementary batches; not the archive), each as soon as it exists.
                await _d.DecodeStaged(
                    pcmWindow, cycleStart, currentBand,
                    (batchNumber, batch) => batchNumber == 1
                        ? PublishFirstAsync(batch, pcmWindow, cycleStart, windowClosedUtc, dialFreq)
                        : batch.Count > 0 ? PublishSecondAsync(batch, cycleStart, dialFreq, batchNumber) : Task.CompletedTask,
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break; // clean shutdown
            }
            catch (Exception ex)
            {
                _d.Logger.LogError(ex, "Decode error: {Message}", ex.Message);
            }
        }
    }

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

        _ = _d.PublishToPanel(visibleResults); // fire-and-forget: do not await WebSocket delivery
        await _d.AppendAllTxt(cycleStart, dialFreq, results); // unfiltered — ALL.TXT unaffected

        // cycle-audio-archive: non-blocking enqueue; the archive's own dedicated writer
        // task performs all file I/O (design.md Decision 2 — the pump must never await
        // disk I/O). decodeCount is unfiltered `results.Count`, matching ALL.TXT above —
        // Decoded/NoDecodes mode selection reflects what the decoder actually produced,
        // not what decode-noise-suppression hides from the UI. Runs ONCE per cycle, here (P-6).
        _d.EnqueueArchive(pcmWindow, cycleStart, windowClosedUtc, results.Count, dialFreq);

        AdmitAndBroadcastFilterState(visibleResults);

        // Fan-out to both QSO controller channels (non-blocking; DropOldest when full).
        // QsoControllerRouter activates only one service at a time via IsActive flags;
        // the inactive service's HandleIdleAsync is a no-op, so the extra batches are cheap.
        var batch = new DecodeBatch(new DateTimeOffset(cycleStart, TimeSpan.Zero), visibleResults, DialFrequencyMHz: KnownDial(dialFreq));
        _d.AnswererChannel.TryWrite(batch);
        _d.CallerChannel.TryWrite(batch);
        _d.ExternalReportingChannel.TryWrite(batch);
        _d.PskReporterChannel?.TryWrite(batch);
    }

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

        _ = _d.PublishToPanel(visibleResults);
        await _d.AppendAllTxt(cycleStart, dialFreq, results);

        AdmitAndBroadcastFilterState(visibleResults);

        var batch = new DecodeBatch(new DateTimeOffset(cycleStart, TimeSpan.Zero), visibleResults, batchNumber, KnownDial(dialFreq));
        _d.AnswererChannel.TryWrite(batch);
        _d.CallerChannel.TryWrite(batch);
        _d.ExternalReportingChannel.TryWrite(batch);
        _d.PskReporterChannel?.TryWrite(batch);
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
