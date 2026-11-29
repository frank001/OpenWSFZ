namespace OpenWSFZ.Ft8.Interop;

/// <summary>
/// Abstraction over the native ft8_lib P/Invoke binding layer.
///
/// <para>
/// Introduced so that <see cref="Ft8Decoder"/> can be unit-tested without
/// requiring the native <c>libft8</c> binary.  The production implementation
/// is <see cref="Ft8NativeInteropAdapter"/>; test doubles can throw
/// <see cref="NativeAccessViolationException"/> to simulate an AV in the
/// native pipeline.
/// </para>
/// </summary>
internal interface IFt8NativeInterop
{


    /// <summary>
    /// Return the process-lifetime count of Type 4 callsign announcements discarded because
    /// the native session-scoped hash table was already at its 4096-slot capacity
    /// (f-005-hash-table-saturation-diagnostic, shim 20260032; capacity raised from 256 to
    /// 4096 at shim 20260038, g2-hash-table-sizing-and-candidate-passband).
    /// <para>
    /// Process-global (not thread-local): unlike the other getters here it may be read from
    /// any thread, including the daemon shutdown path.  Read-only — reading it never resets the
    /// counter or alters hash resolution.  Returns 0 if the table never reached capacity.
    /// </para>
    /// </summary>
    int GetHashTableRejectCount();

    /// <summary>
    /// Process-lifetime count of EMITTED decodes whose display resolved via the 12-bit
    /// nonstandard-callsign hash path (f001-sup-b-instrumented-suppression-sizing, shim
    /// 20260047). Denominator for spec Sec.3.1's S and D. Process-global, read-only.
    /// </summary>
    int GetH12DisplayingCount();

    /// <summary>
    /// Of <see cref="GetH12DisplayingCount"/>, how many resolved against a probe chain
    /// holding ≥2 matching entries (shim 20260047). Process-global, read-only.
    /// </summary>
    int GetH12AmbiguousCount();

    /// <summary>
    /// Of <see cref="GetH12DisplayingCount"/>, how many had their most-recently-announced
    /// matching entry differ from the first (displayed) match (shim 20260047). A ceiling
    /// on change, not a benefit — see spec Sec.6.5's three prohibitions before citing this
    /// anywhere. Process-global, read-only.
    /// </summary>
    int GetH12DivergentCount();

    /// <summary>
    /// Process-lifetime count of EMITTED decodes whose 12-bit callsign was suppressed because
    /// its probe chain held ≥2 matching entries (f001-h12-unique-match-suppression, shim
    /// 20260049). By design, arithmetically identical to <see cref="GetH12AmbiguousCount"/> on
    /// every run — a wiring invariant between the decision site and the counting site, not new
    /// information; see the native getter's own doc comment. Process-global, read-only.
    /// </summary>
    int GetH12SuppressedCount();

    /// <summary>
    /// Update the three runtime-configurable OSD gate parameters (decoder-settings-page,
    /// shim 20260030).  Values take effect on the next <see cref="DecodeAll"/> call.
    /// Safe to call before the first <see cref="DecodeAll"/> invocation.
    /// </summary>
    /// <param name="kMinScorePass2">Pass-1 candidate score floor (default 10, valid [5, 30]).</param>
    /// <param name="osdCorrThreshold">OSD normalised correlation gate (default 0.10f, valid [0.05, 0.40]).</param>
    /// <param name="osdNhardMax">OSD maximum Hamming-distance gate (native default 60; the daemon passes its managed default 24 and enforces [24, 100] in the config API).</param>
    void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax);

    /// <summary>
    /// Diagnostic-only per-candidate coherent sync refinement
    /// (r1-sync-refiner-instrument-validation, shim 20260040; extended with the coarse/fine
    /// time-search decomposition at r1b-sync-refiner-instrument-correction, shim 20260041).
    /// Given the cycle's PCM and a candidate's coarse <c>(freq_hz, dt)</c> position, returns a
    /// refined <c>(Δf, Δt)</c> RELATIVE TO that coarse position, a sync quality score, and the
    /// two search-stage selections (<c>CoarseDtSamp</c>, <c>FineDtSamp</c>) whose sum equals
    /// the returned <c>Δt</c> to within float32 rounding tolerance.
    /// <para>
    /// Reachable only from the validation harness and test code — no production call site
    /// invokes it.
    /// </para>
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1]; must be exactly 180 000 samples.</param>
    /// <param name="coarseFreqHz">Coarse candidate frequency (Hz).</param>
    /// <param name="coarseTimeOffsetS">Coarse candidate time offset (s) from cycle start.</param>
    (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(
        float[] pcm, int coarseFreqHz, float coarseTimeOffsetS);

    /// <summary>
    /// Diagnostic-only per-candidate coherent multi-symbol LLR formation
    /// (r2-coherent-llr-instrument, Route B2 Phase 1, shim 20260043). Given the cycle's
    /// PCM and a candidate's EXISTING, UNREFINED grid <c>(freqHz, timeOffsetS)</c>, returns
    /// 174 coherent per-bit LLRs, normalised to the same scale production's <c>log174</c>
    /// uses. NEVER calls <c>ft8_refine_candidate</c>/<see cref="RefineCandidate"/>
    /// internally (design.md D1).
    /// <para>
    /// Reachable only from test code and the Phase 1 gate harness — no production call
    /// site invokes it.
    /// </para>
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1]; must be exactly 180 000 samples.</param>
    /// <param name="freqHz">Candidate grid frequency (Hz) — tone 0's frequency, unrefined.</param>
    /// <param name="timeOffsetS">Candidate grid time offset (s) from cycle start, unrefined.</param>
    float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS);

    /// <summary>
    /// Encodes an FT8 message string to exactly 79 tone indices. Mirrors
    /// <see cref="Ft8LibInterop.EncodeMessage"/> through the interface so callers built on
    /// <see cref="IFt8NativeInterop"/> (e.g. the sub-feas-native-subtraction orchestrator) are
    /// unit-testable with a fake, matching this interface's existing purpose.
    /// </summary>
    /// <param name="message">FT8 message text, e.g. <c>"Q1OFZ Q1TST JO33"</c>.</param>
    /// <returns>79 tone indices in [0, 7].</returns>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the native encoder rejects <paramref name="message"/>.
    /// </exception>
    byte[] EncodeMessage(string message);

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055): Hilbert-transforms a 180 000-sample PCM
    /// buffer to its analytic signal — ONE call per cycle. No production call site yet; see
    /// <c>ft8_shim.h</c>'s <c>ft8_subfeas_compute_analytic</c> doc comment for the full contract.
    /// </summary>
    (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm);

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055): fits and synthesizes one signal's
    /// subtraction waveform against a cycle's precomputed analytic signal. Self-contained,
    /// safe to call concurrently. No production call site yet; see <c>ft8_shim.h</c>'s
    /// <c>ft8_subfeas_fit_signal</c> doc comment for the full contract.
    /// </summary>
    /// <param name="cancelFlag">
    /// sub-feas-speed-redesign A5: <see cref="IntPtr.Zero"/> (no deadline) or a pointer to an int owned by the
    /// caller for the whole call; the caller sets it non-zero (volatile write) to cancel. A cancelled fit returns
    /// <c>ReturnCode == -4</c> (a deadline outcome, never thrown) with a zeroed <c>Shat</c>.
    /// </param>
    (int ReturnCode, float[] Shat) SubfeasFitSignal(
        float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz, IntPtr cancelFlag);

    /// <summary>
    /// sub-feas-speed-redesign A3: bounds and (re)opens the native fit-workspace pool. Called at a cycle boundary
    /// with no fit in flight. Default: no-op (a fake that does not model the pool needs no implementation).
    /// </summary>
    void SubfeasPoolConfigure(int bound) { }

    /// <summary>
    /// DR-2 step 2a: one lean-engine cycle (<c>ftz_decode_cycle</c>). A native error is reported in the returned statistics, never thrown.
    /// No default body: every implementer says what it means (a class that implements this member with a different parameter list fails to compile instead of silently
    /// landing on a default).
    /// </summary>
    LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request);

    /// <summary>
    /// DR-2 step 2d: as <see cref="DecodeLeanCycle(float[], LeanCycleParams)"/>, and <paramref name="onRound0"/> (may be null) is called once, on the decoding thread,
    /// right after round 0 is unpacked and before round 1 starts, with a COPY of round 0's results; it must return quickly and must not throw. The default calls
    /// the plain overload and then <paramref name="onRound0"/> with the results tagged round 0 (a fake that does not model the hand-off still delivers batch 1).
    /// No default body.
    /// </summary>
    LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0);

    /// <summary>
    /// XC-ROUND (shim 20260082): one more subtract-and-retry round after the cross-cycle stage (<c>ftz_xc_round</c>): fits and subtracts <paramref name="detections"/> on
    /// <paramref name="residual"/>, searches and decodes only near them, and returns the new results (round 4). No default body: the empty default of the past let a changed
    /// signature silently disable the round (twice on 2026-11-27), so a missed implementation is now a compile error.
    /// </summary>
    LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections);

    /// <summary>DR-2 step 2a: frees the lean engine's native worker pool at decoder dispose. No default body.</summary>
    void LeanShutdown();

    /// <summary>
    /// sub-feas-speed-redesign A3: frees the native fit-workspace pool at decoder dispose. Default: no-op.
    /// </summary>
    void SubfeasPoolShutdown() { }

    /// <summary>
    /// sub-feas-speed-redesign M2: per-thread switch for the LDPC-failure LLR-statistics accumulation, used by
    /// the residual-pass decode (turned off immediately before it, restored in a <c>finally</c>). Decode output does
    /// not depend on it. Default: no-op.
    /// </summary>
    void SetDiagnosticsEnabled(bool enabled) { }

    /// <summary>
    /// decode-early-batch-panel (shim 20260058): the size in bytes of the native process-global decode-state image.
    /// Default: 0 (a fake that does not model the state needs no implementation).
    /// </summary>
    int HashStateSize() => 0;

    /// <summary>
    /// decode-early-batch-panel: copies the process-global decode state (session hash table, reject count, announce
    /// clock, h12 counters) into <paramref name="buffer"/> (at least <see cref="HashStateSize"/> bytes). Default: no-op.
    /// </summary>
    void HashStateSave(byte[] buffer) { }

    /// <summary>
    /// decode-early-batch-panel: puts an image written by <see cref="HashStateSave"/> back. Default: no-op.
    /// </summary>
    void HashStateRestore(byte[] buffer) { }

    /// <summary>osd-sign-fix (#215, shim 20260060): sets the OSD sign switch. Default: no-op (a fake does not model it).</summary>
    void SetOsdSignFix(int enabled) { }

    /// <summary>osd-sign-fix (#215, shim 20260060): reads the OSD sign switch. Default: 1 (the corrected behaviour).</summary>
    int GetOsdSignFix() => 1;

    /// <summary>
    /// osd-sign-fix R6 (shim 20260060): the last decode's OSD gate diagnostics (numbers only). Default: none.
    /// </summary>
    (int[] Nhard, float[] CorrNorm, int[] Depth, int[] Batch, int TotalAccepts, int[] RejectNhard, int[] RejectCorr)
        GetLastOsdDiag(int passCapacity)
        => ([], [], [], [], 0, new int[passCapacity], new int[passCapacity]);
}
