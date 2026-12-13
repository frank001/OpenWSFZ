/*
 * ft8_shim.c — OpenWSFZ libft8.dll shim
 *
 * Wraps the kgoba/ft8_lib v2.0 decode pipeline (monitor → find candidates →
 * decode each → unpack text) behind the simple ft8_decode_all() entry point
 * declared in ft8_shim.h.
 *
 * p15 — Iterative signal subtraction (spectrogram-domain approach):
 *
 *   After the first decode pass, each decoded signal's waterfall tiles are
 *   suppressed using the EXACT decoded tone sequence (from ft8_encode).  For
 *   each of the 79 decoded symbols, the active tone bin and its ±1 nearest
 *   neighbours (to cancel Hann-window first sidelobes) are set to the
 *   noise-floor median value across all time/frequency over-sampling sub-bins.
 *   A second pass then runs on the modified waterfall using a wider candidate
 *   net (lower min_score, more candidates, more LDPC iterations).
 *
 * revert-pcm-sic — PCM-domain SIC reverted:
 *
 *   The fix-D001 PCM-domain SIC (three-pass: carrier estimation, CP-FSK
 *   waveform synthesis, PCM subtraction, waterfall rebuild) was reverted after
 *   the R&R study showed no measurable improvement (-0.1 pp) and two fatal
 *   0xC0000005 crashes occurred in production.  The two-pass spectrogram-
 *   suppression structure from p15 is restored.  FT8_SHIM_VERSION returns to
 *   20260002.  See DEFECT-native-stack-overflow-pcm-residual.md.
 *
 * fix-d001-revised — Option B: soft SNR-scaled tile attenuation:
 *
 *   The hard-zero tile suppression (noise_raw assignment) is replaced by a
 *   linear SNR-scaled attenuation factor.  At SNR ≤ K_SOFT_SUPP_SNR_MIN_DB
 *   the tile is left unchanged (factor = 1.0); at SNR ≥ K_SOFT_SUPP_SNR_MAX_DB
 *   the tile is fully suppressed (factor = 0.0).  Between those bounds the
 *   factor varies linearly.  This reduces collateral damage on adjacent
 *   weaker signals when the decoded signal is borderline (low SNR).
 *   FT8_SHIM_VERSION incremented to 20260004 (skipping 20260003, which
 *   was the reverted PCM-SIC version, to avoid any confusion).
 *
 * fix-D002 — SNR bandwidth constant calibration (FT8_SHIM_VERSION 20260006):
 *
 *   The bandwidth correction constant in the SNR formula is adjusted from
 *   -26.0 dB to -26.5 dB.  R&R study S1 runs confirmed a systematic +2.42 dB
 *   over-report in OpenWSFZ across three independent runs.  PCM RMS normalisation
 *   (managed layer) was unable to close the residual gap because both signal_db
 *   and noise_floor_db are waterfall-derived, making the formula invariant to
 *   amplitude scaling.  The -0.5 dB adjustment brings the reported bias within
 *   the ±2.0 dB R&R S1 acceptance threshold.
 *
 * diag-D001-three-pass-sic (FT8_SHIM_VERSION 20260007) — TRIED AND REVERTED:
 *
 *   K_MAX_PASSES was increased from 2 to 3 as a controlled diagnostic experiment.
 *   S7 R&R result: 50.54% overall vs 54.84% 2-pass baseline (−4.30 pp).
 *   H2 rejected: no improvement on any co-channel part (P0/P1/P2/P8 still 0/6);
 *   marginal capture regression (P11: 5→3/6, P12: 5→4/6).  The third pass
 *   provides no benefit over spectrogram-domain SIC for exact co-channel
 *   separation.  FT8_SHIM_VERSION returned to 20260006.
 *   Full findings: qa/rr-study/results/2026-06-12-3ecf8ae/report-v2.md.
 *
 * diag-d001-pcm-sic (FT8_SHIM_VERSION 20260008):
 *
 *   PCM-domain SIC replaces spectrogram suppression in the inter-pass stage
 *   (H3 diagnostic for D-001, High severity co-channel decode gap).  For each
 *   signal decoded in pass 0, a CP-FSK waveform is synthesised from the decoded
 *   tone sequence (via ft8_encode), using a heap-allocated synth_buf (720 KB),
 *   phase initialised to zero, no Gaussian shaping.  A least-squares projection
 *   amplitude is computed and the scaled waveform is subtracted from a
 *   heap-allocated PCM residual (residual_pcm, 720 KB).  After all pass-0
 *   signals have been subtracted, a second monitor_t (mon2) is initialised with
 *   the same configuration and the residual PCM is processed through it.  Pass 1
 *   operates on mon2.wf (the rebuilt residual waterfall).  Both heap buffers are
 *   freed before monitor_free; mon2 is freed before mon (Task 2.8).
 *   FT8_SHIM_VERSION 20260007 slot skipped (was the reverted three-pass SIC).
 *   diag-d001-pcm-sic (H3, FT8_SHIM_VERSION 20260008) is SUPERSEDED by H3b below.
 *
 * diag-d001-h3b-gfsk-sic (FT8_SHIM_VERSION 20260009):
 *
 *   GFSK quadrature SIC replaces the CP-FSK scalar SIC from 20260008 (H3b diagnostic
 *   for D-001).  H3 post-mortem: two compounding model errors drove cancellation
 *   amplitude to near-zero — (a) CP-FSK vs GFSK modulation mismatch at symbol
 *   boundaries; (b) cosine-only phase-zero assumption invalid for any real carrier
 *   phase φ.  H3b corrects both: `synth_ft8_gfsk_quad` synthesises the I (sin) and
 *   Q (cos) quadrature components using a normalised Gaussian pulse (BT=2.0, 3-symbol
 *   span, matching the QA Python synthesiser in modulator.py); `compute_quadrature_
 *   amplitude` estimates optimal amplitude a and phase φ analytically from two dot
 *   products — O(N), exact for any φ.  Three additional heap buffers allocated in the
 *   pass-1 SIC block: synth_buf_q (720 KB), gfsk_kernel (23 040 B), gfsk_prefix
 *   (23 044 B).  Total PCM-domain SIC heap ≈ 2.21 MB.  FT8_SHIM_VERSION 20260008 slot
 *   remains in the history above for auditability; the H3 binary is obsolete.
 *
 * diag-d001-h5-suppression-tuning (FT8_SHIM_VERSION 20260011) — REJECTED:
 *
 *   The soft SNR-scaled suppression ramp window is shifted 10 dB toward lower SNRs
 *   (single-variable diagnostic, H5).  K_SOFT_SUPP_SNR_MIN_DB: −5.0 → −15.0 dB;
 *   K_SOFT_SUPP_SNR_MAX_DB: +15.0 → +5.0 dB.  Ramp width (20 dB) is preserved;
 *   only the operating window shifts.  At the S7 test SNR of 0 dB suppression
 *   increases from 25% (H4, 20260010) to 75% (H5, 20260011).  Target: reduce the
 *   time_freq co-channel gap (P8/P9/P10: 10/18 in H4) by clearing more residual
 *   energy from pass-0 decoded signals before pass-1 candidate search.  No other
 *   shim logic, pass configuration, managed-layer logic, or struct layout changed.
 *   H4 (FT8_SHIM_VERSION 20260010) is the direct predecessor; version 20260010
 *   slot carries the H4 spectrogram reinstatement history.
 *   REJECTED: S7 overall 43/93 = 46.24% (−10.75 pp vs H4 56.99% baseline).
 *   Over-suppression confirmed — 75% attenuation at 0 dB SNR removes shared tile
 *   energy in time_freq scenarios and the weak signal's contribution in capture
 *   scenarios.  FT8_SHIM_VERSION reverted to 20260010 (H4 baseline restored).
 *
 * fix-d004-local-noise-floor (FT8_SHIM_VERSION 20260012):
 *
 *   Per-signal local noise floor replaces the global histogram-median in the SNR
 *   formula.  `compute_local_noise_floor_db` samples waterfall bins in a K=32-bin
 *   sideband window on each side of the decoded signal's 8-tone span:
 *     left  sideband: [max(0, freq_offset − 32), freq_offset)
 *     right sideband: [freq_offset + 8, min(num_bins, freq_offset + 40))
 *   across ALL time blocks and ALL time/freq sub-samples; takes the histogram
 *   median of those samples (same estimator as compute_noise_floor).  Falls back
 *   to tls_last_noise_floor_db if no sideband bins are available (safety guard,
 *   never expected in practice).
 *   The global noise floor (noise_floor_db) is still computed and stored in
 *   tls_last_noise_floor_db for the per-cycle diagnostic log; it is no longer
 *   used in the per-signal SNR formula.
 *   Root cause (D-003/D-004): the audio chain (transceiver SSB output + USB Audio
 *   CODEC) has significant frequency rolloff: signal_db falls from −39.7 dB at
 *   800–1000 Hz to −67.5 dB at 2800–3000 Hz, while the global noise_floor_db
 *   stays at −66.7 dB.  Local noise tracks the same rolloff, making the SNR
 *   formula invariant to audio-chain frequency response.
 *   Version 20260011 slot used for H5 suppression-tuning diagnostic (REJECTED;
 *   reverted).  20260012 is the D-003/D-004 fix, not a D-001 hypothesis.
 *
 * fix-seh-av-containment (FT8_SHIM_VERSION 20260013):
 *
 *   __try/__except(EXCEPTION_EXECUTE_HANDLER) wrapper added around the body
 *   of ft8_decode_all (MSVC / Windows only).  On any access violation
 *   (0xC0000005) the shim returns -2, allowing the managed layer to log the
 *   event and skip the decode cycle instead of the process dying.
 *   monitor_free intentionally NOT called in the except handler — the heap
 *   may be partially corrupted; a second AV inside the handler is worse than
 *   a per-cycle waterfall memory leak.  tls_hash_table is cleared in both
 *   paths to prevent a dangling pointer.
 *
 * diag-d006-minidump (FT8_SHIM_VERSION 20260014):
 *
 *   Crash dump capture moved from the __except body into a dedicated
 *   ft8_av_exception_filter() function called in the filter-expression
 *   position.  Root cause: GetExceptionInformation() returns a pointer into
 *   the OS exception-dispatch frame, which is freed when Windows unwinds the
 *   stack on entry to the __except body.  Calling MiniDumpWriteDump there
 *   with the stale EXCEPTION_POINTERS produced a 185 MB full-memory dump
 *   with no ExceptionStream (crash address unknown, confirmed by dump analysis
 *   2026-06-14).  The filter function runs before unwind; the EXCEPTION_POINTERS
 *   passed as its argument are valid for the duration of the filter call,
 *   including the MiniDumpWriteDump call within it.  The resulting dump will
 *   contain a valid ExceptionStream with ExceptionAddress and CONTEXT.
 *
 * fix-d006-ptr-truncation (FT8_SHIM_VERSION 20260015):
 *
 *   Binary patch to native/ft8_lib_build/obj/message.obj fixing a 32-bit
 *   pointer truncation in ftx_message_decode() (ft8/message.c, kgoba/ft8_lib
 *   v2.0 MSVC-compat branch, commit d18ed84).
 *
 *   Root cause (confirmed by dump analysis of ft8_av_20260614_133145_28356.dmp,
 *   shim 20260014, ExceptionAddress RVA 0x3D06 in libft8.dll):
 *
 *   ftx_message_decode() handles FT8 messages with the "R " reply prefix
 *   (messages where the i3/n3 type field has bit 0x20 set — FT8 Type 2
 *   "RRR/RR73/73" or standard 73 reply format).  It calls an internal stpcpy()
 *   to copy the "R " prefix into the loc_grid output buffer, then continues
 *   writing the 4-character Maidenhead grid locator into the same buffer
 *   using the returned end-pointer.
 *
 *   MSVC generated `MOVSXD RBX, EAX` (opcode 48 63 D8) at message.obj offset
 *   0x01B26 to capture stpcpy's char* return.  MOVSXD sign-extends a 32-bit
 *   register to 64-bit; it truncates the upper 32 bits of the 64-bit pointer
 *   in RAX.  When the thread stack (and therefore the caller-supplied loc_grid
 *   buffer) resides above the 4 GB VA boundary — as occurs when the OS places
 *   a thread's stack in the range 0x0000001700000000..0x0000001800000000 —
 *   the upper 32 bits (0x00000017) are silently dropped.  The subsequent write
 *   to the truncated address causes a fatal 0xC0000005 access violation.
 *
 *   Dump evidence:
 *     RCX = 0x0000001737E3B0B6  (correct 64-bit stpcpy return — still in RCX
 *                                 from the calling convention)
 *     RBX = 0x0000000037E3B0B6  (truncated — upper 0x17 dropped)
 *     Write target [RBX+4] = 0x37E3B0BA → ACCESS VIOLATION
 *
 *   Fix: change the single opcode byte at message.obj offset 0x01B27 from
 *   0x63 (MOVSXD) to 0x8B (MOV r64,r/m64), producing `MOV RBX, RAX`
 *   (48 8B D8) — a full 64-bit register move that preserves all pointer bits.
 *   DLL rebuilt from patched .obj.  No change to exported ABI, struct layout,
 *   or return codes.
 *
 *
 * ft8-qso-answerer-v1 (FT8_SHIM_VERSION 20260017):
 *
 *   Adds ft8_encode_message() — the TX encode entry point required by the
 *   QSO answerer (ft8-qso-answerer-v1 change).  Uses ftx_message_encode()
 *   (ft8/message.h) to pack a text string into the 77-bit ftx_message_t
 *   payload, then ft8_encode() (ft8/encode.h) to convert the payload to
 *   79 GFSK tone indices.  A local callsign table is set in TLS for the
 *   duration of the call so the global hash callbacks operate on it.
 *   No change to existing entry points, struct layout, or return codes.
 *   Exported via /EXPORT:ft8_encode_message in the link step.
 *
 * diag-d001-candidate-counts (FT8_SHIM_VERSION 20260018):
 *
 *   Adds ft8_get_last_candidate_counts() — a TLS getter exposing the per-pass
 *   count of candidates returned by ftx_find_candidates() before any LDPC decode
 *   attempt.  A new TLS array tls_candidate_counts[K_MAX_PASSES] is initialised
 *   to zero at the start of ft8_decode_all and populated immediately after each
 *   ftx_find_candidates() call.  Together with ft8_get_last_pass_counts() (which
 *   counts successful decodes after LDPC) this lets the managed diagnostic layer
 *   distinguish candidate-generation failure (tls_candidate_counts[i] is low)
 *   from LDPC convergence failure (tls_candidate_counts[i] is high but
 *   tls_pass_counts[i] is zero) in D-001 co-channel scenarios.
 *   No change to decode logic, struct layout, or existing entry points.
 *   Exported via /EXPORT:ft8_get_last_candidate_counts in the link step.
 *
 * diag-d001-llr-mean-abs (FT8_SHIM_VERSION 20260019):
 *
 *   Adds ft8_get_last_llr_stats() — a TLS getter exposing, per pass, the
 *   mean absolute LLR across all LDPC-failing candidates from the most
 *   recent ft8_decode_all call.  For each candidate where
 *   ftx_decode_candidate() returns false, ftx_compute_candidate_llr_mean_abs()
 *   is called (defined in patched/ft8/decode.c); it replicates the likelihood-
 *   extraction + variance-normalisation steps and returns mean(|log174[i]|)
 *   over all 174 elements without calling bp_decode.  Two new TLS arrays
 *   (tls_llr_mean_abs_sum, tls_llr_fail_count) accumulate per-pass totals;
 *   the getter computes the per-pass mean and returns alongside the fail count.
 *   Diagnostic goal: confirm the near-zero LLR hypothesis for D-001 co-channel
 *   failure cycles (expected: mean|LLR| < 0.5 for P0/P1/P2 failures vs > 1.5
 *   for successful co-channel captures).  No change to decode logic, candidate
 *   search, pass configuration, or struct layout.
 *
 * fix-d006-cleanup + fix-rq2-signal-db-oob (FT8_SHIM_VERSION 20260016):
 *
 *   Two independent changes bundled in one version step:
 *
 *   (a) Removed ft8_av_exception_filter() and its Windows-only diagnostic
 *   infrastructure (MiniDumpWriteDump, CreateFileA, dbghelp.h, hardcoded
 *   C:\Dumps\ path).  The shim 20260014 filter was a one-shot diagnostic
 *   instrument; it served its purpose (produced the dump that diagnosed D-006)
 *   and has no place in production code.  The __try/__except containment and
 *   the -2 return code are retained unchanged — they remain a genuine
 *   production safety net.  The __except clause reverts to the simple
 *   EXCEPTION_EXECUTE_HANDLER form from 20260013.
 *
 *   (b) OOB guard in signal_db computation (RQ-2).  For signals near f_max
 *   (≥ 2956 Hz, freq_offset ≥ 473) an active tone index tones[b-b0] ∈ [0,7]
 *   can push freq_offset + tone_col past num_bins, reading one waterfall row
 *   into the next.  Fix: skip the sample when freq_offset + tone_col >= nb
 *   rather than reading out of bounds.  Signals at the band edge may have
 *   slightly fewer samples contributing to signal_db; this is acceptable.
 *
 * fix-d001-osd (FT8_SHIM_VERSION 20260025):
 *
 *   Ordered Statistics Decoding (OSD) fallback added to ftx_decode_candidate
 *   and ftx_decode_candidate_ap in patched/ft8/decode.c.  When bp_decode()
 *   fails to converge under wrong-sign LLR conditions (D-001 root cause:
 *   equal-SNR co-channel interference), osd_decode() algebraically explores
 *   the most likely error patterns in the 32 least-reliable free bit positions
 *   and performs a CRC-14 check on each candidate (529 trials per failing
 *   candidate at ndeep=2, matching WSJT-X's default maxosd=2 at ndepth=3).
 *
 *   Algorithm (osd_decode + osd_try_codeword, both static C11 in decode.c):
 *     (1) Sort 174 bits by |LLR| descending (insertion sort, O(N^2)).
 *     (2) Permuted H_perm[83][174] built on stack (~14 KB).
 *     (3) GF(2) Gaussian elimination → reduced row echelon form; 83 pivots.
 *     (4) Free cols carry information bits; base = hard decisions on LLRs.
 *     (5) Enumerate 0-/1-/2-flip trials in 32 least-reliable free positions.
 *     (6) Per trial: compute pivot bits from parity eqs, un-permute, CRC-14.
 *
 *   OSD input: normalised LLRs BEFORE bp_decode (saved by memcpy of log174
 *   after ftx_normalize_logl, matching WSJT-X zsave(:,1) at BP iteration 0).
 *
 *   Also raises K_LDPC_ITERATIONS from 25 → 50 (optimal flooding BP count as
 *   established by H_ITER diagnostic on diag/d001-ldpc-iter-hypothesis branch;
 *   version slots 20260022–20260024 were used only on that unmerged branch and
 *   are permanently retired here to avoid version-number ambiguity).
 *
 * fix-d009-k10 (FT8_SHIM_VERSION 20260029):
 *
 *   K_MIN_SCORE_PASS2 raised 1 → 10 (D-009: OSD false-positive manufacture in
 *   noise).  The pass-1 sweep (qa/rr-study/results/diag-pass1-sweep-2026-06-21/
 *   pass1_sweep.md) measured the S5 FP rate and S7 co_channel_sweep across five
 *   K values on shim 20260028:
 *
 *     K=1 (baseline): 0.675 FP/slot; S7 co_channel_sweep 28.6% (hard P0–P2)
 *     K=10:           0.042 FP/slot (−94%); S7 co_channel_sweep 37.1% (hard P0–P2)
 *
 *   Setting K_MIN_SCORE_PASS2 = K_MIN_SCORE (= 10) means pass-1 admits only
 *   candidates whose sync score matches the pass-0 floor.  After pass-0 decodes
 *   and suppresses genuine signals, residual energy at that quality level is almost
 *   exclusively thermal noise; OSD's CRC-14 search over 529 trials therefore finds
 *   very few false codewords.  All other shim-20260028 gate values unchanged:
 *   OSD_NHARD_MAX = 60, OSD_CORR_THRESHOLD = 0.10, text Rules A/B/C intact.
 *   No ABI change; no struct layout change.
 *
 * decoder-settings-page (FT8_SHIM_VERSION 20260030):
 *
 *   Exposes ft8_set_decode_params(int k, float corr, int nhard) — a new runtime-
 *   configurable setter for the three OSD gate parameters previously fixed as
 *   compile-time constants.  K_MIN_SCORE_PASS2 is stored as module-level variable
 *   s_k_min_score_pass2 (default 10) read by the pass-config table in ft8_decode_all.
 *   OSD_CORR_THRESHOLD and OSD_NHARD_MAX are stored as s_osd_corr_threshold (default
 *   0.10f) and s_osd_nhard_max (default 60) and exposed to patched/ft8/decode.c via
 *   extern linkage — decode.c reads them in place of the former #define constants.
 *   Default values match shim 20260029, so calling ft8_set_decode_params is optional;
 *   omitting the call produces identical behaviour.  No change to decode logic, ABI,
 *   struct layout, or any existing entry points.
 *
 * f-001-hashed-callsign-resolution (FT8_SHIM_VERSION 20260031):
 *
 *   ft8_decode_all's callsign hash table (htbl) was previously a stack-local
 *   callsign_table_t, allocated fresh and destroyed on every call — so a Type 4
 *   message's full-text nonstandard callsign was immediately forgotten and could
 *   never be resolved by a Type 1/2/3 message's 22-bit hash reference in a later
 *   15-second cycle, even though that is the entire point of the hash mechanism
 *   (WSJT-X keeps this table alive for the life of the running session).
 *
 *   Fix: htbl is replaced by a process-global static, g_session_hash_table,
 *   guarded by a one-shot g_hash_table_initialised flag.  tls_hash_table (still
 *   _Thread_local — see D1 in the change's design.md for why a thread-local table
 *   would be worse than today's fully-deterministic-empty behaviour) is set to
 *   &g_session_hash_table at the top of every call instead of at a freshly-zeroed
 *   local, and is still cleared to NULL at the end of the call and on the __except
 *   (SEH) path — only the pointer is detached on both paths; hash_table_init is
 *   never called again after the first call, so the global's contents survive a
 *   caught access violation untouched (D2: neither documented AV root cause —
 *   D-006 message.c pointer truncation, RQ-2 waterfall OOB read — has any code
 *   path that writes into this table's memory).  Eviction policy is unchanged:
 *   hash_table_add still rejects new entries once the 256-slot table is full (D3 —
 *   true FIFO eviction deferred; see design.md Risks for the saturation mitigation).
 *   ft8_encode_message's own per-call local table is untouched.  No ABI change; no
 *   struct layout change; no new exported entry points.
 *
 * f-005-hash-table-saturation-diagnostic (FT8_SHIM_VERSION 20260032):
 *
 *   Observability-only follow-up to F-001's deferred saturation mitigation.  Adds one
 *   new exported read-only getter, ft8_get_hash_table_reject_count(), returning the
 *   existing process-global g_hash_table_reject_count (incremented by hash_table_add's
 *   reject-when-full guard, D3).  No change to resolution behaviour, the 256-slot
 *   capacity, or the eviction policy — the counter was already there; this change merely
 *   makes it readable from the managed layer so table saturation can be confirmed or
 *   ruled out during a live or completed session instead of being inferred off-line from
 *   an ALL.TXT text heuristic.  Mirrors the ft8_get_last_noise_floor_db diagnostic-getter
 *   precedent.  No struct layout change; the only ABI change is the single added export.
 *
 * fix-d012-hash-table-add-overcounting (FT8_SHIM_VERSION 20260033):
 *
 *   hash_table_add's full-table guard (`tbl->count >= HASH_TABLE_SIZE`) previously ran
 *   BEFORE the linear-probe loop that checks whether the callsign is already stored,
 *   so once the 256-slot table saturated, EVERY subsequent call incremented
 *   g_hash_table_reject_count and returned immediately — including re-announcements of
 *   callsigns already resolvable in the table.  A real 9.5h off-air corpus replay
 *   (2,291 WAVs, 42,429 total decodes) surfaced a reject-count delta of 73,627 — more
 *   "rejects" than total decodes, an arithmetic impossibility under the metric's
 *   documented meaning.  Fixed by reordering: the bounded linear probe (mirroring
 *   hash_table_lookup's existing guard) now always runs first; an already-known
 *   callsign returns as a no-op with no counter change regardless of table fullness;
 *   the `tbl->count >= HASH_TABLE_SIZE` reject check now only fires after a full probe
 *   confirms the callsign is genuinely new.  No change to the 256-slot capacity, the
 *   eviction policy, or resolution behaviour for callsigns already present.  No struct
 *   layout or ABI change; no new exported entry points — this is a same-signature
 *   behaviour fix inside an existing static function.
 *
 * g2-hash-table-sizing-and-candidate-passband (FT8_SHIM_VERSION 20260038):
 *
 *   Item (a) — HASH_TABLE_SIZE 256 → 4096.  The table keys on a 10-bit bucket
 *   (1024 distinct values) and places on first probe at (h10 * 23) % HASH_TABLE_SIZE;
 *   since gcd(23, N) == 1 for any power of two, that placement is injective up to
 *   N = 1024, so N = 256 collided 4:1 BY CONSTRUCTION before the table was full.
 *   Measured symptom: hashTableRejectCount = 35,379 on the 2026-08-08 20m leg
 *   (against 595 across C.1's entire 68-cycle corpus), and 5.5% of our decodes
 *   carrying <...> against the reference's 1.7%.  4096 restores injective placement
 *   with 4x probe headroom; sizeof(callsign_table_t) 4.0 KB → 64 KB.
 *   🛑 This buys message TEXT only and CANNOT change the decode count: message.c's
 *   two call sites already discard a hashed callsign's resolution failure without
 *   affecting whether a decode is produced.  Do not read it as a D-001 recall change.
 *   Lifetime (session-scoped, never re-initialised — f-001 D1/D2/D3) and the absence
 *   of an eviction policy are both deliberately UNCHANGED; the defect was sizing.
 *
 *   Version numbering: ONE bump covers both item (a) and item (b) of G2, rather than
 *   one per commit.  20260034-20260037 are unavailable (two claimed by unmerged
 *   branches, colliding; two are W2's proposed renumbering targets), and 20260039,
 *   20260040 and 20260041 are RESERVED for the R0/R1/R2 sync-refinement programme —
 *   so a second bump here would collide with R0.  The shim's own history has
 *   precedent for both conventions; the single-bump one is chosen deliberately.
 *
 * Build: see BUILD.md.  encode.c and patched/ft8/decode.c must be compiled and linked.
 */

#include "ft8_shim.h"

/* M_PI is not defined by MSVC's <math.h> under strict C11; enable it explicitly.
 * Must be defined before any header that transitively includes <math.h>.        */
#ifndef _USE_MATH_DEFINES
#define _USE_MATH_DEFINES
#endif

#include <ft8/decode.h>
#include <ft8/encode.h>
#include <ft8/message.h>
#include <common/monitor.h>
#include <refine/coherent_fallback.h>

#include <stdio.h>
#include <string.h>
#include <stdint.h>
#include <stdbool.h>
#include <math.h>

/* Forward declarations — defined in patched/ft8/decode.c */

/* Task B (shim 20260020): renamed and redesigned LLR probe */
float ftx_compute_candidate_llr_stats(
    const ftx_waterfall_t* wf,
    const ftx_candidate_t* cand,
    float*                 out_prenorm_variance);

/* N1 (shim 20260042): extract raw LLRs at a caller-supplied lattice position */
void ftx_extract_likelihood_at(
    const ftx_waterfall_t* wf,
    int16_t time_offset, int16_t freq_offset,
    uint8_t time_sub,    uint8_t freq_sub,
    float*  out_log174);

/* B4 (shim 20260044): decode a caller-supplied 174-LLR vector through
 * production's own bp_decode -> OSD (conditional) -> CRC-14 sequence. */
int ftx_ldpc_decode_llrs(
    const float* llr174,
    int          max_iters,
    int          osd_depth,
    uint8_t*     out_a91,
    int*         out_ldpc_errors,
    int*         out_path,
    int*         out_crc_ok);

/* Task A (shim 20260020): AP-constrained decode */
bool ftx_decode_candidate_ap(
    const ftx_waterfall_t*  wf,
    const ftx_candidate_t*  cand,
    int                     max_iterations,
    const float*            ap_overrides,
    ftx_message_t*          message,
    ftx_decode_status_t*    status);

/* cq-ap (shim 20260072): BP-only CQ a-priori decode (forced LLRs written AFTER normalisation), its pure injection step and a
 * probe on caller-supplied raw LLRs. force[i]: 0 = not forced, 1 = force bit 0, 2 = force bit 1. All in patched/ft8/decode.c. */
bool ftx_decode_candidate_cq_ap(
    const ftx_waterfall_t*  wf,
    const ftx_candidate_t*  cand,
    int                     max_iterations,
    const uint8_t*          force,
    ftx_message_t*          message,
    ftx_decode_status_t*    status);
void ftx_cq_ap_inject(float* log174, const uint8_t* force);
int  ftx_cq_ap_probe_llrs(
    const float*    raw_llr174,
    const uint8_t*  force,
    int             max_iterations,
    int             allow_osd,
    float*          out_final_llr,
    uint8_t*        out_a91,
    int*            out_ldpc_errors);

/* Fallback definition of M_PI in case the platform still does not provide it */
#ifndef M_PI
#define M_PI 3.14159265358979323846
#endif

/* EXCEPTION_EXECUTE_HANDLER is declared in <excpt.h> on MSVC.
 * Include explicitly so the __try/__except wrapper in ft8_decode_all compiles
 * cleanly even when <windows.h> is not transitively pulled in.               */
#ifdef _MSC_VER
#  include <excpt.h>
#endif

#ifdef _MSC_VER
char* stpcpy(char* dest, const char* src)
{
    while ((*dest = *src) != '\0') { dest++; src++; }
    return dest;
}
#endif

/* ── Runtime-configurable OSD gate parameters (decoder-settings-page, shim 20260030) ─── */
/*
 * These three module-level variables are set once per config-change event via
 * ft8_set_decode_params() and read on every ft8_decode_all() call.  They replace
 * the former compile-time #define constants:
 *
 *   s_k_min_score_pass2  ← was K_MIN_SCORE_PASS2 = 10 (used in pass-config table)
 *   s_osd_corr_threshold ← was OSD_CORR_THRESHOLD = 0.10f (used in decode.c)
 *   s_osd_nhard_max      ← was OSD_NHARD_MAX = 60 (used in decode.c)
 *
 * Non-static: decode.c accesses s_osd_corr_threshold and s_osd_nhard_max via extern
 * declarations.  Thread safety: module-level writes vs. thread-pool reads; a missed
 * update means one cycle uses old values — acceptable per design (D2 in design.md).
 */
int   s_k_min_score_pass2  = 10;      /* default: D-009 calibrated value (K=10)  */
float s_osd_corr_threshold = 0.10f;   /* default: D-009 calibrated value (0.10)  */
int   s_osd_nhard_max      = 60;      /* default: D-009 calibrated value (60)     */
/* osd-sign-fix (#215, shim 20260060): 1 = negate the pre-BP LLRs into osd_decode's convention
 * (positive = bit 0) before OSD AND its gate; 0 = previous (inverted) behaviour, kept so one binary can
 * run both arms.  Not wired to config, UI or API; set only by ft8_set_osd_sign_fix. */
int   s_osd_sign_fix       = 1;

/*
 * ft8_set_decode_params — update the three runtime-configurable OSD gate parameters.
 *
 * Safe to call before the first ft8_decode_all invocation (no library init required).
 * Values take effect on the next ft8_decode_all call.
 */
void ft8_set_decode_params(int k_min_score_pass2, float osd_corr_threshold, int osd_nhard_max)
{
    s_k_min_score_pass2  = k_min_score_pass2;
    s_osd_corr_threshold = osd_corr_threshold;
    s_osd_nhard_max      = osd_nhard_max;
}

/* ft8_set_osd_sign_fix / ft8_get_osd_sign_fix — osd-sign-fix switch (#215, shim 20260060). */
void ft8_set_osd_sign_fix(int enabled) { s_osd_sign_fix = (enabled != 0) ? 1 : 0; }
int  ft8_get_osd_sign_fix(void)        { return s_osd_sign_fix; }

/* ── Decode configuration ────────────────────────────────────────────────── */

#define FT8_SAMPLE_RATE      12000
#define FT8_EXPECTED_SAMPLES 180000

/* Samples per FT8 symbol: 12000 Hz / 6.25 symbols-per-second = 1920 */
#define FT8_SAMPLES_PER_SYMBOL 1920

/* Float-typed equivalents — avoid integer-division errors in synthesis math */
#define TONE_SPACING_HZ   6.25f    /* Hz per FT8 tone step (6.25 Hz / tone)        */
#define FT8_SAMPLE_RATE_F 12000.0f /* Nominal sample rate used by all synthesis math */

#define K_MIN_SCORE       10
#define K_MAX_CANDIDATES  140
#define K_LDPC_ITERATIONS 50   /* raised 25→50 (shim 20260025): optimal flooding BP count per H_ITER diagnostic */
#define K_FREQ_OSR        2
#define K_TIME_OSR        2

/* ── Iterative subtraction parameters ───────────────────────────────────── */
/*
 * K_MAX_PASSES — total number of decode passes.
 * Pass 0: full waterfall (unchanged input PCM).
 * Pass 1: spectrogram-suppressed — for each candidate decoded in pass 0 the shim
 *         attenuates that signal's energy in the waterfall using a soft SNR-scaled
 *         factor (suppress_candidate_tiles) before re-running candidate search and
 *         decode.  (H3b PCM-domain SIC call site removed in shim 20260010; GFSK
 *         helpers retained but not called.)
 */
#define K_MAX_PASSES   2

/* ── Soft SNR-scaled tile suppression constants ───────────────────────────── */
/*
 * Attenuation factor is a linear ramp between these SNR bounds:
 *   SNR ≤ K_SOFT_SUPP_SNR_MIN_DB  → factor = 1.0  (no suppression)
 *   SNR ≥ K_SOFT_SUPP_SNR_MAX_DB  → factor = 0.0  (full suppression)
 *   Between the two bounds         → factor = 1 − (snr − min) / (max − min)
 *
 * Rationale: a borderline decode (SNR near the decoder floor) has a higher
 * probability of tile overlap with an adjacent co-channel signal.  Scaling
 * the suppression by SNR reduces collateral damage in proportion to the
 * confidence in the decoded signal's tile locations.
 */
#define K_SOFT_SUPP_SNR_MIN_DB  (-5.0f)   /* below this: no suppression    */
#define K_SOFT_SUPP_SNR_MAX_DB  (15.0f)   /* above this: full suppression   */

/*
 * Pass 1 uses a wider candidate net.
 * K_MIN_SCORE_PASS2 default was 10 (D-009 calibrated); now a runtime variable
 * s_k_min_score_pass2 set via ft8_set_decode_params() — see decoder-settings-page shim note.
 */
#define K_MAX_CANDIDATES_PASS2  200
#define K_LDPC_ITERATIONS_PASS2 50

/*
 * K_MAX_DECODED — cross-pass dedup hash table entries.
 * Sized to accommodate all two passes: 140 + 200 = 340.
 */
#define K_MAX_DECODED  (K_MAX_CANDIDATES + K_MAX_CANDIDATES_PASS2)

/*
 * K_MAX_CANDIDATES_ANY_PASS (D-001 C.1, 2026-07-26) — the true maximum per-pass
 * candidate count across BOTH passes, in either direction. Previously the pass-loop's
 * local `candidates[]` array (below) was hardcoded to K_MAX_CANDIDATES_PASS2 on the
 * stale assumption that 200 is always the larger of the two caps. That is only true
 * while K_MAX_CANDIDATES <= K_MAX_CANDIDATES_PASS2 (140 <= 200). ftx_find_candidates()
 * writes up to pass_max_cands entries into whatever array it is given, with no bound
 * tied to the array's actual declared size — so raising K_MAX_CANDIDATES past 200
 * without widening this macro silently overruns a 200-element stack array on pass 0.
 * See dev-tasks/2026-07-26-d001-candidate-cap-sweep.md §2.
 */
#define K_MAX_CANDIDATES_ANY_PASS \
    (K_MAX_CANDIDATES > K_MAX_CANDIDATES_PASS2 ? K_MAX_CANDIDATES : K_MAX_CANDIDATES_PASS2)

/* ── Local noise floor estimation ─────────────────────────────────────────── */
/*
 * K_LOCAL_NOISE_WINDOW — number of waterfall bins sampled on each side of the
 * decoded signal's 8-tone span.  With freq_osr=2 and 6.25 Hz/bin, 32 bins =
 * 200 Hz of audio bandwidth per sideband.
 */
#define K_LOCAL_NOISE_WINDOW 32

/* ── Thread-local per-pass stats and noise floor ─────────────────────────── */

/* osd-sign-fix R6 (shim 20260060): per-ft8_decode_all-call OSD gate diagnostics, numbers only (HK-037). */
#define K_OSD_DIAG_MAX 256
static _Thread_local int   tls_osd_acc_total = 0;                 /* gate accepts, including any beyond K_OSD_DIAG_MAX */
static _Thread_local int   tls_osd_acc_nhard[K_OSD_DIAG_MAX];
static _Thread_local float tls_osd_acc_corr_norm[K_OSD_DIAG_MAX];
static _Thread_local int   tls_osd_acc_depth[K_OSD_DIAG_MAX];
static _Thread_local int   tls_osd_acc_batch[K_OSD_DIAG_MAX];
static _Thread_local int   tls_osd_rej_nhard[K_MAX_PASSES];       /* rejected by the nhard cap, per pass */
static _Thread_local int   tls_osd_rej_corr[K_MAX_PASSES];        /* nhard ok, rejected by corr/norm, per pass */
static _Thread_local int   tls_osd_cur_pass = 0;

/* COH-FALLBACK Stage 1 (shim 20260066), R2: every candidate ftx_find_candidates returned in the last ft8_decode_all call on this
 * thread, with its lattice position in the CANDIDATE convention (the numbers ft8_decode_all reports as a decode's frequency and dt),
 * the pass that found it and whether the ordinary decode decoded it (a CRC-valid payload, whether or not its text later decoded).
 * Also the payloads (10 bytes, 77 bits) of those CRC-valid decodes, so the fallback can skip a payload already decoded in the
 * call. Reset at the top of every ft8_decode_all; read only by ft8_coherent_fallback_cycle. Nothing here changes a decode. */
#define CF_CAND_CAPACITY K_MAX_DECODED
typedef struct { float freq_hz; float dt; int pass; int decoded; } cf_cand_rec_t;

void ft8_osd_diag_accept(int nhard, float corr_norm, int depth)
{
    int k = tls_osd_acc_total++;
    if (k >= K_OSD_DIAG_MAX) return;
    tls_osd_acc_nhard[k] = nhard; tls_osd_acc_corr_norm[k] = corr_norm;
    tls_osd_acc_depth[k] = depth; tls_osd_acc_batch[k] = tls_osd_cur_pass;
}

void ft8_osd_diag_reject(int reason)
{
    int p = (tls_osd_cur_pass >= 0 && tls_osd_cur_pass < K_MAX_PASSES) ? tls_osd_cur_pass : 0;
    if (reason == 0) tls_osd_rej_nhard[p]++; else tls_osd_rej_corr[p]++;
}
static _Thread_local float tls_last_noise_floor_db = 0.0f;

/* Amendment 2 (shim 20260045): per-decode SNR-formula terms, index-aligned
 * with results[]/FT8Result[] from the same ft8_decode_all call. See
 * ft8_get_last_snr_terms's own header comment in ft8_shim.h for the full
 * contract. */

/* ── Thread-local AP decode state (Task A, shim 20260020) ────────────────── */
/*
 * AP bit constraints supplied by ft8_set_ap_bits().  Copied into an override
 * array before each pass-0 decode loop.  num_mycall_bits=0 disables AP entirely.
 *
 * FTX_LDPC_N is defined in ft8/decode.h (== 174).  We use a fixed-size array
 * matching that constant.  The 174-float array is zeroed by default; non-zero
 * entries are the ±LLR_HARD overrides applied to log174 before normalisation.
 */
#define FT8_AP_LLR_HARD    40.0f   /* hard prior magnitude for AP-constrained bits */
#define FT8_AP_PAYLOAD_N   174     /* FTX_LDPC_N — max bit positions               */


/* ── CQ-AP (cq-ap, shim 20260072) ────────────────────────────────────────────
 * The per-call flag is THREAD-LOCAL and travels in the same bracket as ft8_set_ap_bits (the managed side sets it on the
 * decoding thread right before every ft8_decode_all, exactly as it sets the AP bits); it is not a process-global.
 * Default 0 = the decoder as it was. The counters are per ft8_decode_all call (reset at its top).
 *   tls_cq_ap_attempts  : CQ-AP attempts made (a candidate whose normal attempt failed, flag on)
 *   tls_cq_ap_decodes   : CQ-AP decodes that reached results[] (past dedup and the text decode)
 *   tls_cq_ap_osd       : OSD entries from the CQ-AP path (D4; production never enters OSD there, so it reads 0)
 *   tls_ap_kinds[i]     : apKind of results[i] (0 none, 1 cq), index-aligned with results[] like tls_signal_db
 * FT8Result itself is NOT widened (it stays 48 bytes: Python ctypes harnesses allocate arrays of it). */
#define FT8_AP_KIND_NONE 0
#define FT8_AP_KIND_CQ   1
static _Thread_local int     tls_cq_ap_osd      = 0;

/* sub-feas-speed-redesign M2: per-thread switch for the per-pass DIAGNOSTIC accumulation done on the
 * LDPC-fail path (ftx_compute_candidate_llr_stats and the tls_llr_* sums). Default ON, so every
 * existing caller behaves exactly as before. The residual-pass decode turns it OFF for its own call
 * (ft8_set_diagnostics_enabled(0) immediately before, (1) after) because nothing reads those getters
 * after that call. Decode OUTPUT never depends on it: the statistics only feed
 * ft8_get_last_llr_stats. The noise floor is NOT gated: it feeds the local-noise SNR fallback. */
static _Thread_local int     tls_diagnostics_enabled = 1;

/* ── Callsign hash table ─────────────────────────────────────────────────── */

/* g2-hash-table-sizing (shim 20260038): 256 → 4096.
 *
 * The table keys on a 10-bit bucket (h10, below), so the key space has exactly
 * 1024 distinct values.  First-probe placement is (h10 * 23) % HASH_TABLE_SIZE,
 * and gcd(23, N) == 1 for every power of two, so that placement is INJECTIVE up
 * to N = 1024.  At the previous N = 256 it therefore collided 4:1 by construction
 * — before the table was anywhere near full — which is a sizing defect, not a
 * genuine exhaustion of distinct callsigns.
 *
 * 1024 is the bijective floor; 4096 adds 4x probe headroom for distinct callsigns
 * that legitimately share a 10-bit bucket (an unbounded population against 1024
 * buckets).  Cost: sizeof(callsign_table_t) goes 4.0 KB → 64 KB.
 *
 * NOT changed here, deliberately: the session-scoped, never-re-initialised
 * lifetime (f-001 D1/D2/D3) is BY DESIGN — a Type 4 message decoded in an earlier
 * cycle must stay resolvable later — and there is still no eviction policy.  Any
 * finite table eventually saturates on a multi-day daemon, which is exactly what
 * g_hash_table_reject_count is retained to detect.
 */
#define HASH_TABLE_SIZE 4096
typedef struct { char callsign[12]; uint32_t hash; uint32_t announce_stamp; } callsign_entry_t;
typedef struct { callsign_entry_t entries[HASH_TABLE_SIZE]; int count; } callsign_table_t;

static void hash_table_init(callsign_table_t* tbl) { memset(tbl, 0, sizeof(*tbl)); }

static bool hash_table_lookup(callsign_table_t* tbl,
                               ftx_callsign_hash_type_t hash_type,
                               uint32_t hash, char* callsign)
{
    uint8_t  sh  = (hash_type == FTX_CALLSIGN_HASH_10_BITS) ? 12
                 : (hash_type == FTX_CALLSIGN_HASH_12_BITS) ? 10 : 0;
    uint16_t h10 = (hash >> (12 - sh)) & 0x3FFu;
    int      idx = (h10 * 23) % HASH_TABLE_SIZE;
    /* Probe-limit guard: cap at HASH_TABLE_SIZE iterations so a full table
     * (all slots occupied) cannot spin forever.  Mirrors the count-check in
     * hash_table_add (R3-2). */
    for (int probe = 0; probe < HASH_TABLE_SIZE; probe++) {
        if (tbl->entries[idx].callsign[0] == '\0') break;
        if (((tbl->entries[idx].hash & 0x3FFFFFu) >> sh) == hash) {
            strcpy(callsign, tbl->entries[idx].callsign); return true; }
        idx = (idx + 1) % HASH_TABLE_SIZE;
    }
    callsign[0] = '\0'; return false;
}

/* SUP-B (shim 20260047): 12-bit-path unique-match sizing instrumentation (TRAP 1).
 * MEASURE-ONLY -- never called from anywhere that could change what a lookup
 * returns. Replays the SAME probe sequence hash_table_lookup uses (identical
 * h10/idx derivation, identical EMPTY-slot termination, identical
 * HASH_TABLE_SIZE bound) but continues past the first match purely to count
 * every matching entry and to compare the FIRST match against the
 * MOST-RECENTLY-ANNOUNCED one (by announce_stamp, TRAP 2). Read-only: never
 * writes to tbl, never allocates. sh is fixed at 10 because this is only ever
 * called for FTX_CALLSIGN_HASH_12_BITS (see cb_lookup_hash below) -- if a
 * future caller needs this for another hash width, thread sh through as a
 * parameter rather than hardcoding a different constant here. */
static void hash_table_count_h12_multiplicity(const callsign_table_t* tbl, uint32_t hash,
                                               int* out_count, bool* out_divergent)
{
    const uint8_t  sh  = 10; /* FTX_CALLSIGN_HASH_12_BITS, matches hash_table_lookup's own ternary */
    uint16_t       h10 = (hash >> (12 - sh)) & 0x3FFu;
    int            idx = (h10 * 23) % HASH_TABLE_SIZE;
    int            count = 0;
    int            first_match_idx = -1;
    int            most_recent_idx = -1;
    uint32_t       most_recent_stamp = 0;

    for (int probe = 0; probe < HASH_TABLE_SIZE; probe++) {
        if (tbl->entries[idx].callsign[0] == '\0') break;
        if (((tbl->entries[idx].hash & 0x3FFFFFu) >> sh) == hash) {
            count++;
            if (first_match_idx < 0) first_match_idx = idx;
            if (tbl->entries[idx].announce_stamp >= most_recent_stamp) {
                most_recent_stamp = tbl->entries[idx].announce_stamp;
                most_recent_idx   = idx;
            }
        }
        idx = (idx + 1) % HASH_TABLE_SIZE;
    }
    *out_count     = count;
    *out_divergent = (count >= 2) && (most_recent_idx != first_match_idx);
}

/* #225 (shim 20260089): the same probe walk as hash_table_count_h12_multiplicity, for the 10-bit lookup a type 0.1 (DXpedition) message makes,
 * returning only the number of entries that match. Read-only; no state; deliberately separate from the 12-bit function and its tls_h12_* /
 * g_h12_* counters, which stay exactly as they were. */
static int hash_table_count_h10_matches(const callsign_table_t* tbl, uint32_t hash)
{
    const uint8_t sh  = 12; /* FTX_CALLSIGN_HASH_10_BITS, matches hash_table_lookup's own ternary */
    int           idx = (int)(((hash >> (12 - sh)) & 0x3FFu) * 23u) % HASH_TABLE_SIZE;
    int           count = 0;
    for (int probe = 0; probe < HASH_TABLE_SIZE; probe++) {
        if (tbl->entries[idx].callsign[0] == '\0') break;
        if (((tbl->entries[idx].hash & 0x3FFFFFu) >> sh) == hash) count++;
        idx = (idx + 1) % HASH_TABLE_SIZE;
    }
    return count;
}

/* f-001-hashed-callsign-resolution (shim 20260031): counter for hash_table_add's
 * reject-when-full guard.  f-005-hash-table-saturation-diagnostic (shim 20260032) now
 * exposes it read-only via ft8_get_hash_table_reject_count() — the 256-slot saturation
 * risk flagged in F-001's design has plausibly materialised in a long endurance session,
 * so the diagnostic promised at the time is now due.
 * Deliberately not thread-local: it is a best-effort diagnostic counter, not used for
 * any decode-affecting decision, so an occasional missed increment under concurrent
 * decode is an acceptable trade-off against adding synchronisation to the hot path. */
static int g_hash_table_reject_count = 0;

/* SUP-B (shim 20260047): monotonic recency stamp for the 12-bit-path divergence
 * ceiling D. Incremented in hash_table_add ONLY -- on a genuinely new insert and
 * on a repeat announcement of an already-known callsign (both are "announcements"
 * that should refresh recency). hash_table_lookup must NEVER write this -- doing
 * so would contaminate announcement recency with lookup recency (the exact defect
 * named in SUP-A Amendment 1's SimTable.lookup() last_used refresh). Same
 * best-effort, not-thread-local convention as g_hash_table_reject_count above:
 * an occasional missed/racy increment under concurrent decode is an acceptable
 * trade-off against synchronising the hot path (see that counter's own comment). */
static uint32_t g_h12_announce_clock = 0;

/* SUP-B (shim 20260047): the three counters spec Sec.3.1 defines. Same
 * best-effort, not-thread-local convention as g_hash_table_reject_count. */
static int g_h12_displaying = 0;
static int g_h12_ambiguous  = 0;
static int g_h12_divergent  = 0;

/* f001-h12-unique-match-suppression (shim 20260049): how many of g_h12_ambiguous's displays
 * were actually suppressed (== all of them, by design -- see the getter's own comment below
 * for why this is a wiring invariant, not new information). */
static int g_h12_suppressed = 0;

/* SUP-B Amendment 2 (shim 20260048): per-code (n12) cluster table for Sec.6.2's
 * clustered bootstrap. The 12-bit code is already in scope at the counting site
 * (cb_lookup_hash) and the code space is exactly 4096 by construction, so this
 * is a fixed-size static array -- no allocation, no growth, no hashing, no
 * iteration order. A complete sufficient statistic for the bootstrap;
 * per-lookup rows are NOT produced. Same best-effort, not-thread-local
 * convention as g_hash_table_reject_count and the three scalars above. */
#define H12_CODE_SPACE 4096          /* 12-bit hash type: codes are 0..4095 by construction */
static int      g_h12_by_code_displaying[H12_CODE_SPACE];
static int      g_h12_by_code_ambiguous [H12_CODE_SPACE];
static int      g_h12_by_code_divergent [H12_CODE_SPACE];
static int      g_h12_unresolved_by_code[H12_CODE_SPACE];   /* F-001 L3 (shim 20260050) */
static int      g_h12_code_out_of_range = 0;   /* MUST stay 0 -- see ROW 0c-ii */
/* g_h12_code_out_of_range is REUSED for the unresolved branch too, not duplicated -- see design.md D3. */

static void hash_table_add(callsign_table_t* tbl, const char* callsign, uint32_t hash)
{
    uint16_t h10 = (hash >> 12) & 0x3FFu;
    int      idx = (h10 * 23) % HASH_TABLE_SIZE;

    /* Bounded probe (mirrors hash_table_lookup's guard above): safe even when the
     * table is completely full (all HASH_TABLE_SIZE slots occupied, no '\0' terminator
     * to stop an unbounded linear scan). When the table has room, an empty slot is always
     * reachable within HASH_TABLE_SIZE probes, so the bound never changes behaviour
     * in that case — it only prevents an infinite loop in the all-slots-occupied case.
     * D-012: checking for an existing match BEFORE the full-table guard (rather than
     * after, as the previous version did) is the actual fix — a repeat announcement
     * of an already-known callsign must never increment g_hash_table_reject_count,
     * only a genuinely new callsign turned away for lack of room may. */
    for (int probe = 0; probe < HASH_TABLE_SIZE; probe++) {
        if (tbl->entries[idx].callsign[0] == '\0') break; /* empty slot — genuinely new, room found */
        if (((tbl->entries[idx].hash & 0x3FFFFFu) == hash) &&
            !strcmp(tbl->entries[idx].callsign, callsign)) {
            tbl->entries[idx].hash &= 0x3FFFFFu;
            tbl->entries[idx].announce_stamp = ++g_h12_announce_clock; /* SUP-B TRAP 2: re-announcement refreshes recency */
            return; /* already known — no-op, NOT a reject */
        }
        idx = (idx + 1) % HASH_TABLE_SIZE;
    }

    /* Not found after a full probe: this is a genuinely new callsign. Reject only
     * now, if the table has no room left.  Full table → unknown callsigns display
     * as <HASH>, matching WSJT-X first-seen behaviour; no crash, no hang, no data
     * corruption. */
    if (tbl->count >= HASH_TABLE_SIZE) { g_hash_table_reject_count++; return; }

    tbl->count++;
    strncpy(tbl->entries[idx].callsign, callsign, 11);
    tbl->entries[idx].callsign[11] = '\0';
    tbl->entries[idx].hash = hash;
    tbl->entries[idx].announce_stamp = ++g_h12_announce_clock; /* SUP-B TRAP 2: new insert */
}

/* f-001-hashed-callsign-resolution (shim 20260031): session-scoped hash table for
 * ft8_decode_all.  Process-global rather than thread-local — see design D1 — so a
 * Type 4 message's callsign, once decoded, resolves against a later hash reference
 * regardless of which thread-pool thread the .NET side happens to run each decode
 * cycle on.  Initialised once on first use; never re-initialised, so its contents
 * persist for the life of the process (see ft8_decode_all section 2 and the
 * cleanup / __except paths below). */
static callsign_table_t g_session_hash_table;
static bool              g_hash_table_initialised = false;

/* SUP-B (shim 20260047): per-message 12-bit-lookup scratch (TRAP 3). Reset to
 * lookup_performed=false in ft8_decode_all immediately before each message's
 * ftx_message_decode call (see below) and read immediately after, iff
 * that decode succeeds AND is about to be emitted. message.c:431 is the ONLY
 * 12-bit lookup call site and fires at most once per message, so this simple
 * reset-then-read bracket is sufficient -- no accumulation, no stack. */
static _Thread_local bool     tls_h12_lookup_performed = false;
static _Thread_local bool     tls_h12_resolved         = false;
static _Thread_local int      tls_h12_multiplicity     = 0;
static _Thread_local bool     tls_h12_divergent        = false;
static _Thread_local uint32_t tls_h12_code             = 0; /* SUP-B Amendment 2: the 12-bit code itself */
static _Thread_local bool     tls_h12_suppressed       = false; /* f001-h12-unique-match-suppression D3 */

static _Thread_local callsign_table_t* tls_hash_table = NULL;
static bool cb_lookup_hash(ftx_callsign_hash_type_t t, uint32_t h, char* cs) {
    if (!tls_hash_table) { cs[0] = '\0'; return false; }
    bool found = hash_table_lookup(tls_hash_table, t, h, cs); /* UNCHANGED return path -- TRAP 1 */
    if (t == FTX_CALLSIGN_HASH_10_BITS) {
        /* #225 (shim 20260089): "NO NAME BEATS A WRONG NAME" for the 10-bit lookup too (a type 0.1 message's hashed call). Two or more
         * entries on the probe chain share the 10-bit code: not found (the caller renders <...>). Same rule as the 12-bit path below,
         * with no counters and no tls_h12_* state: that path's own bookkeeping is left exactly as it was. */
        return found && hash_table_count_h10_matches(tls_hash_table, h) < 2;
    }
    if (t == FTX_CALLSIGN_HASH_12_BITS) {
        tls_h12_lookup_performed = true;
        tls_h12_resolved         = found; /* f001-h12-unique-match-suppression D3: "the table
                                            * resolved it" -- unchanged meaning, NOT gated on
                                            * suppression. SUP-B's counters depend on this. */
        tls_h12_code             = h; /* SUP-B Amendment 2: set unconditionally in this branch */
        if (found) {
            hash_table_count_h12_multiplicity(tls_hash_table, h, &tls_h12_multiplicity, &tls_h12_divergent);
            /* f001-h12-unique-match-suppression D1/D2: "NO NAME BEATS A WRONG NAME" -- suppress
             * (return not-found) when the probe chain holds >=2 candidates. Multiplicity, NOT
             * divergence (divergent is a strictly narrower signal SUP-B kept separate). Do not
             * touch cs: it already holds hash_table_lookup's resolved callsign, and
             * lookup_callsign (message.c:594) overwrites it with "<...>" on a false return and
             * never reads it again -- clearing it here would be redundant, not "helpful". */
            tls_h12_suppressed = (tls_h12_multiplicity >= 2);
        } else {
            tls_h12_multiplicity = 0;
            tls_h12_divergent    = false;
            tls_h12_suppressed   = false;
        }
    }
    return found && !tls_h12_suppressed; /* f001-h12-unique-match-suppression D1: the ONLY line
                                           * that changes decode output in this whole diff. */
}
static void cb_save_hash(const char* cs, uint32_t h) {
    if (tls_hash_table) hash_table_add(tls_hash_table, cs, h);
}
static ftx_callsign_hash_interface_t s_hash_if = { cb_lookup_hash, cb_save_hash };

/* OSD-RESCUE (FR-171): the interface an ordered-statistics result is unpacked with. It resolves a hash by the same "no name beats a wrong name" rule, and writes nothing:
 * no callsign is saved, and none of the 12-bit-hash accounting state (tls_h12_*, which feeds counters) is touched. */
static bool cb_lookup_hash_only(ftx_callsign_hash_type_t t, uint32_t h, char* cs) {
    if (!tls_hash_table) { cs[0] = '\0'; return false; }
    if (!hash_table_lookup(tls_hash_table, t, h, cs)) return false;
    if (t == FTX_CALLSIGN_HASH_10_BITS) return hash_table_count_h10_matches(tls_hash_table, h) < 2;
    if (t == FTX_CALLSIGN_HASH_12_BITS) {
        int multiplicity = 0;
        bool divergent = false;
        hash_table_count_h12_multiplicity(tls_hash_table, h, &multiplicity, &divergent);
        return multiplicity < 2;
    }
    return true;
}
static void cb_save_nothing(const char* cs, uint32_t h) { (void)cs; (void)h; }
static ftx_callsign_hash_interface_t s_hash_if_lookup_only = { cb_lookup_hash_only, cb_save_nothing };

/* ── decode-early-batch-panel (shim 20260058): snapshot / restore of the process-global decode state ──────────
 *
 * WHY.  One decode WRITES the process-global hash state (hash_table_add via cb_save_hash, the announce clock, the
 * reject count, the g_h12_* counters).  An early decode of a zero-filled partial window (phase 4a, panel only) must
 * leave NONE of that behind, or it can change what the FINAL decode of the same window resolves (the V2 loss of the
 * gate-4a replay: one decode in 20 175).  The managed caller brackets the early decode with
 *   save -> DecodeAll -> restore (in a finally).
 * The restore makes the final decode start from exactly the state a run without the early decode would have had.
 * The pair relies on the managed decode gate (no other decode runs between them).
 *
 * THE IMAGE is one struct, copied to and from a CALLER-SUPPLIED buffer (heap on the managed side; ~150 KB, never a
 * stack).  A caller-supplied buffer, not a static one, is what lets acceptance A2b compare two saved images byte
 * for byte.  Padding bytes are zeroed on save (memset) so a byte compare is meaningful.
 *
 * COMPLETENESS IS CHECKED MECHANICALLY, not trusted (HK-026).  Every mutable file-scope static and every
 * thread-local static in the native sources is listed below as either HSM-IMAGE (it is in the image) or HSM-EXEMPT
 * (with the reason it cannot carry an early decode into a final one).  tests/OpenWSFZ.Ft8.Tests/
 * HashStateCompletenessTests.cs scans the sources and FAILS when a variable is in neither list, or when a listed
 * name no longer exists, or when the save/restore bodies below do not both mention every HSM-IMAGE name.
 * Adding a global without listing it here therefore fails the build.  Keep each marker on its own line.
 *
 * HSM-IMAGE g_session_hash_table
 * HSM-IMAGE g_hash_table_initialised
 * HSM-IMAGE g_hash_table_reject_count
 * HSM-IMAGE g_h12_announce_clock
 * HSM-IMAGE g_h12_displaying
 * HSM-IMAGE g_h12_ambiguous
 * HSM-IMAGE g_h12_divergent
 * HSM-IMAGE g_h12_suppressed
 * HSM-IMAGE g_h12_by_code_displaying
 * HSM-IMAGE g_h12_by_code_ambiguous
 * HSM-IMAGE g_h12_by_code_divergent
 * HSM-IMAGE g_h12_unresolved_by_code
 * HSM-IMAGE g_h12_code_out_of_range
 *
 * Thread-local statics and other statics the decode path touches, each classified by FILE:LINE evidence.
 * HSM-RESET   = reset or assigned per call / per message (evidence: the line, inside a function on the pass-0 path);
 * HSM-NOWRITE = not written on the pass-0 path (the test proves no function reachable from ft8_decode_all assigns it).
 * HSM-RESET tls_pass_counts ft8_shim.c:1862  reset at the top of ft8_decode_all
 * HSM-RESET tls_candidate_counts ft8_shim.c:1863  reset at the top of ft8_decode_all
 * HSM-RESET tls_llr_mean_abs_sum ft8_shim.c:1864  reset at the top of ft8_decode_all
 * HSM-RESET tls_llr_prenorm_var_sum ft8_shim.c:1865  reset at the top of ft8_decode_all
 * HSM-RESET tls_llr_fail_count ft8_shim.c:1866  reset at the top of ft8_decode_all
 * HSM-RESET tls_num_passes ft8_shim.c:1868  reset at the top of ft8_decode_all
 * HSM-RESET tls_num_decoded_snr_terms ft8_shim.c:1867  reset at the top of ft8_decode_all, set to the count at the end
 * HSM-RESET tls_last_noise_floor_db ft8_shim.c:1855  assigned per call before any read
 * HSM-RESET tls_signal_db ft8_shim.c:2172  overwritten per decoded message, read only below tls_num_decoded_snr_terms (ft8_get_last_snr_terms)
 * HSM-RESET tls_local_noise_db ft8_shim.c:2173  overwritten per decoded message, read only below tls_num_decoded_snr_terms (ft8_get_last_snr_terms)
 * HSM-RESET tls_hash_table ft8_shim.c:1849  assigned per call, cleared at the end and in the __except handler
 * HSM-RESET tls_h12_lookup_performed ft8_shim.c:2070  reset per message before ftx_message_decode
 * HSM-RESET tls_h12_suppressed ft8_shim.c:2071  reset per message before ftx_message_decode
 * HSM-RESET tls_h12_resolved ft8_shim.c:2085  written whenever a 12-bit lookup is performed; read only under tls_h12_lookup_performed
 * HSM-RESET tls_h12_multiplicity ft8_shim.c:2087  written whenever a 12-bit lookup is performed; read only under tls_h12_lookup_performed (the guard is the enclosing if)
 * HSM-RESET tls_h12_divergent ft8_shim.c:2088  written whenever a 12-bit lookup is performed; read only under tls_h12_lookup_performed (the guard is the enclosing if)
 * HSM-RESET tls_h12_code ft8_shim.c:2097  written whenever a 12-bit lookup is performed; read only under tls_h12_lookup_performed (the guard is the enclosing if)
 * HSM-RESET tls_ap_mycall_bits ft8_shim.c:1705  set by ft8_set_ap_bits, which the managed caller calls before EVERY DecodeAll (the early lambda too)
 * HSM-RESET tls_ap_num_mycall_bits ft8_shim.c:1698  set by ft8_set_ap_bits, which the managed caller calls before EVERY DecodeAll (the early lambda too)
 * HSM-RESET tls_ap_hiscall_bits ft8_shim.c:1706  set by ft8_set_ap_bits, which the managed caller calls before EVERY DecodeAll (the early lambda too)
 * HSM-RESET tls_ap_num_hiscall_bits ft8_shim.c:1699  set by ft8_set_ap_bits, which the managed caller calls before EVERY DecodeAll (the early lambda too)
 * HSM-NOWRITE tls_diagnostics_enabled ft8_shim.c:1685  written only by ft8_set_diagnostics_enabled, called only by SubtractionPass (residual pass); the pass-0 path only reads it
 * HSM-NOWRITE s_k_min_score_pass2 ft8_shim.c:514  decoder config, written only by ft8_set_decode_params (the Settings page / config save); the pass-0 path only reads it
 * HSM-NOWRITE s_osd_corr_threshold ft8_shim.c:515  as s_k_min_score_pass2
 * HSM-NOWRITE s_osd_nhard_max ft8_shim.c:516  as s_k_min_score_pass2
 * HSM-NOWRITE s_osd_sign_fix ft8_shim.c:504  osd-sign-fix switch (#215), written only by ft8_set_osd_sign_fix (replay harness); the decode only reads it
 * HSM-RESET tls_osd_acc_total ft8_shim.c:1869  reset at the top of ft8_decode_all
 * HSM-RESET tls_osd_cur_pass ft8_shim.c:1870  reset at the top of ft8_decode_all, set per pass
 * HSM-RESET tls_osd_rej_nhard ft8_shim.c:1871  reset at the top of ft8_decode_all
 * HSM-RESET tls_osd_rej_corr ft8_shim.c:1872  reset at the top of ft8_decode_all
 * HSM-RESET tls_osd_acc_nhard ft8_shim.c:639  written per accept in ft8_osd_diag_accept; read only below tls_osd_acc_total (reset per call)
 * HSM-RESET tls_osd_acc_corr_norm ft8_shim.c:639  as tls_osd_acc_nhard
 * HSM-RESET tls_osd_acc_depth ft8_shim.c:640  as tls_osd_acc_nhard
 * HSM-RESET tls_osd_acc_batch ft8_shim.c:640  as tls_osd_acc_nhard
 * HSM-NOWRITE s_hash_if ft8_shim.c:925  two function pointers set by the initialiser, never assigned afterwards
 * HSM-NOWRITE s_hash_if_lookup_only ft8_shim.c:942  two function pointers set by the initialiser, never assigned afterwards (OSD-RESCUE, FR-171)
 * HSM-RESET tls_cf_ncands ft8_shim.c:1873 reset at the top of ft8_decode_all (COH-FALLBACK R2: the retained candidate list)
 * HSM-RESET tls_cf_cands ft8_shim.c:1994 one slot written per candidate of this call, indices below tls_cf_ncands (reset per call); read only by ft8_coherent_fallback_cycle
 * HSM-RESET tls_cf_npayloads ft8_shim.c:1874 reset at the top of ft8_decode_all (COH-FALLBACK R2: the decoded payloads)
 * HSM-RESET tls_cf_payloads ft8_shim.c:2031 one slot written per CRC-valid decode of this call, indices below tls_cf_npayloads (reset per call); read only by ft8_coherent_fallback_cycle
 * HSM-RESET tls_cq_ap_enabled ft8_shim.c:1754  set by ft8_set_cq_ap, which the managed caller calls before EVERY DecodeAll (the early lambda and the residual pass too); the decode only reads it (cq-ap)
 * HSM-RESET tls_cq_ap_attempts ft8_shim.c:1877  reset at the top of ft8_decode_all (cq-ap)
 * HSM-RESET tls_cq_ap_decodes ft8_shim.c:1878  reset at the top of ft8_decode_all (cq-ap)
 * HSM-RESET tls_cq_ap_osd ft8_shim.c:1879  reset at the top of ft8_decode_all; incremented only on the test-only OSD hook path, never in production (cq-ap D4)
 * HSM-RESET tls_num_ap_kinds ft8_shim.c:1880  reset at the top of ft8_decode_all, set to the count at the end (cq-ap D6)
 * HSM-RESET tls_ap_kinds ft8_shim.c:2175  one slot written per decoded message of this call, read only below tls_num_ap_kinds (ft8_get_last_ap_kinds) (cq-ap D6)
 * HSM-NOWRITE g_pool_lock subfeas_fit.c:828  subfeas fit-workspace pool: written only by the pool functions of the residual pass
 * HSM-NOWRITE g_pool_idle subfeas_fit.c:837  as g_pool_lock
 * HSM-NOWRITE g_pool_idle_n subfeas_fit.c:838  as g_pool_lock
 * HSM-NOWRITE g_pool_bound subfeas_fit.c:839  as g_pool_lock
 * HSM-NOWRITE g_pool_live subfeas_fit.c:840  as g_pool_lock
 * HSM-NOWRITE g_pool_leased subfeas_fit.c:841  as g_pool_lock
 * HSM-NOWRITE g_pool_peak_leased subfeas_fit.c:842  as g_pool_lock
 * HSM-NOWRITE g_pool_refusals subfeas_fit.c:843  as g_pool_lock
 * HSM-NOWRITE g_pool_closing subfeas_fit.c:844  as g_pool_lock
 * HSM-NOWRITE g_ref_mode subfeas_fit.c:98  DR-2 step 2e test seam (ft8_subfeas_set_reference_mode): written only by a test; never on the pass-0 path
 *
 * The lean engine (#327, FR-131: the partial pass runs it between a save and a restore). Its statics are not decode state:
 * HSM-SCRATCH = a lock, a worker pool, per-worker scratch or a test seam; it carries nothing from one decode into the next.
 * HSM-SCRATCH g_ftz_call_lock ftz_decoder.c:130  the process-wide call lock
 * HSM-SCRATCH g_ftz_pool ftz_decoder.c:197  the worker pool (threads, rebuilt only when the thread count changes)
 * HSM-SCRATCH g_ftz_cf ftz_decoder.c:317  one coherent context per worker: scratch, each candidate sets its own carrier and reads only what it computed
 * HSM-SCRATCH g_park subfeas_fit.c:129  test seam (ft8_subfeas_set_test_park): written only by a test
 * HSM-SCRATCH g_edge_fit subfeas_fit.c:135  test seam (#328, ft8_subfeas_set_edge_fit): written only by a test; each fit reads it once
 */
typedef struct {
    callsign_table_t session_table;                        /* g_session_hash_table          */
    int              hash_table_initialised;               /* g_hash_table_initialised      */
    int              reject_count;                         /* g_hash_table_reject_count     */
    uint32_t         announce_clock;                       /* g_h12_announce_clock          */
    int              h12_displaying;                       /* g_h12_displaying              */
    int              h12_ambiguous;                        /* g_h12_ambiguous               */
    int              h12_divergent;                        /* g_h12_divergent               */
    int              h12_suppressed;                       /* g_h12_suppressed              */
    int              h12_code_out_of_range;                /* g_h12_code_out_of_range       */
    int              by_code_displaying[H12_CODE_SPACE];   /* g_h12_by_code_displaying      */
    int              by_code_ambiguous [H12_CODE_SPACE];   /* g_h12_by_code_ambiguous       */
    int              by_code_divergent [H12_CODE_SPACE];   /* g_h12_by_code_divergent       */
    int              unresolved_by_code[H12_CODE_SPACE];   /* g_h12_unresolved_by_code      */
} ft8_hash_state_image_t;

/* ft8_hash_state_size -- bytes a caller must supply to ft8_hash_state_save. */
int ft8_hash_state_size(void)
{
    return (int)sizeof(ft8_hash_state_image_t);
}

/* ft8_hash_state_save -- copy the whole process-global decode state to `buf` (capacity `cap` bytes).
 * Returns the number of bytes written (== ft8_hash_state_size()), or -1 when buf is NULL or cap is too small. */
int ft8_hash_state_save(void* buf, int cap)
{
    if (!buf || cap < (int)sizeof(ft8_hash_state_image_t)) return -1;
    ft8_hash_state_image_t* img = (ft8_hash_state_image_t*)buf;
    memset(img, 0, sizeof(*img));                          /* padding bytes are deterministic */
    img->session_table          = g_session_hash_table;
    img->hash_table_initialised = g_hash_table_initialised ? 1 : 0;
    img->reject_count           = g_hash_table_reject_count;
    img->announce_clock         = g_h12_announce_clock;
    img->h12_displaying         = g_h12_displaying;
    img->h12_ambiguous          = g_h12_ambiguous;
    img->h12_divergent          = g_h12_divergent;
    img->h12_suppressed         = g_h12_suppressed;
    img->h12_code_out_of_range  = g_h12_code_out_of_range;
    memcpy(img->by_code_displaying, g_h12_by_code_displaying, sizeof(g_h12_by_code_displaying));
    memcpy(img->by_code_ambiguous,  g_h12_by_code_ambiguous,  sizeof(g_h12_by_code_ambiguous));
    memcpy(img->by_code_divergent,  g_h12_by_code_divergent,  sizeof(g_h12_by_code_divergent));
    memcpy(img->unresolved_by_code, g_h12_unresolved_by_code, sizeof(g_h12_unresolved_by_code));
    return (int)sizeof(*img);
}

/* ft8_hash_state_restore -- put the state held in `buf` (written by ft8_hash_state_save) back.
 * Returns 0 on success, -1 when buf is NULL or len is not exactly ft8_hash_state_size(). */
int ft8_hash_state_restore(const void* buf, int len)
{
    if (!buf || len != (int)sizeof(ft8_hash_state_image_t)) return -1;
    const ft8_hash_state_image_t* img = (const ft8_hash_state_image_t*)buf;
    g_session_hash_table       = img->session_table;
    g_hash_table_initialised   = img->hash_table_initialised != 0;
    g_hash_table_reject_count  = img->reject_count;
    g_h12_announce_clock       = img->announce_clock;
    g_h12_displaying           = img->h12_displaying;
    g_h12_ambiguous            = img->h12_ambiguous;
    g_h12_divergent            = img->h12_divergent;
    g_h12_suppressed           = img->h12_suppressed;
    g_h12_code_out_of_range    = img->h12_code_out_of_range;
    memcpy(g_h12_by_code_displaying, img->by_code_displaying, sizeof(g_h12_by_code_displaying));
    memcpy(g_h12_by_code_ambiguous,  img->by_code_ambiguous,  sizeof(g_h12_by_code_ambiguous));
    memcpy(g_h12_by_code_divergent,  img->by_code_divergent,  sizeof(g_h12_by_code_divergent));
    memcpy(g_h12_unresolved_by_code, img->unresolved_by_code, sizeof(g_h12_unresolved_by_code));
    return 0;
}

/* ── Spectrogram-domain tile suppression ─────────────────────────────────── */

/* ── Noise floor computation (shared helper) ─────────────────────────────── */
/*
 * compute_noise_floor — histogram-median estimator over all waterfall bins.
 * Sets *noise_floor_db and *noise_raw from mon.wf.
 */
static void compute_noise_floor(
    const monitor_t* mon,
    float*           noise_floor_db,
    WF_ELEM_T*       noise_raw)
{
    uint32_t hist[256];
    memset(hist, 0, sizeof(hist));
    int total = mon->wf.num_blocks * mon->wf.block_stride;
    const WF_ELEM_T* wp = mon->wf.mag;
    for (int i = 0; i < total; i++) hist[wp[i]]++;
    uint32_t cum = 0; int med = 0;
    for (int v = 0; v < 256; v++) {
        cum += hist[v];
        if (cum * 2 >= (uint32_t)total) { med = v; break; }
    }
    *noise_floor_db = (float)med * 0.5f - 120.0f;
    *noise_raw      = (WF_ELEM_T)med;
}

/* ── T2 pre-condition: monitor_t isolation gate (task 1.1) ───────────────── */
/*
 * monitor.c isolation check (verified 2026-06-12 against native/ft8_lib_build/patched/common/monitor.c):
 *
 * monitor_init() allocates all internal state (window, last_frame, fft_work,
 * fft_cfg, and wf.mag) via malloc/calloc and stores each pointer exclusively in
 * fields of the monitor_t struct passed by pointer.  No static or TLS variables
 * are read or written by monitor_init or monitor_free.  monitor_free() only frees
 * those same heap pointers.  The kiss_fftr_alloc work area is likewise stored in
 * me->fft_work / me->fft_cfg — no library-level global state.
 *
 * VERDICT: Two monitor_t instances can be independently initialised and freed
 * within the same ft8_decode_all call stack without any interference.
 * GO — waterfall rebuild via a second monitor_t (T2 Decision 4) is safe.
 */

/* ── GFSK quadrature synthesis helpers (H3b, retained for H3c) ─────────── */
/*
 * These three helpers are currently unreferenced — the H3b PCM-domain SIC call
 * site was removed in shim 20260010 (H4 recovery).  They are retained for a
 * potential H3c hybrid experiment.  Annotated UNUSED to suppress -Wunused-function
 * on GCC/Clang; __attribute__((unused)) is a no-op on MSVC (which does not warn
 * on unreferenced static functions with /W3).
 */
#ifdef __GNUC__
#  define FT8_UNUSED_STATIC __attribute__((unused)) static
#else
#  define FT8_UNUSED_STATIC static
#endif

/* GFSK pulse parameters (BT=2.0, 3-symbol span — matches QA Python synthesiser) */
#define GFSK_BT         2.0f
#define GFSK_SPAN_SYMS  3
#define GFSK_KERNEL_LEN (GFSK_SPAN_SYMS * FT8_SAMPLES_PER_SYMBOL)   /* 5760 */




/* ── Local noise floor for per-signal SNR computation ────────────────────── */
/*
 * compute_local_noise_floor_db — histogram-median noise floor estimated from
 * waterfall bins adjacent to the decoded signal's frequency.
 *
 * Samples bins in [max(0, freq_offset − K_LOCAL_NOISE_WINDOW), freq_offset)
 * and [freq_offset + 8, min(num_bins, freq_offset + 8 + K_LOCAL_NOISE_WINDOW))
 * across ALL time blocks and ALL time/freq sub-samples.
 *
 * Falls back to tls_last_noise_floor_db if no bins are available (safety guard —
 * only reachable if num_bins ≤ 8, far below any real configuration).
 *
 * This makes the SNR formula invariant to audio-chain frequency response:
 * both signal and noise are measured in the same spectral neighbourhood.
 */
static float compute_local_noise_floor_db(
    const ftx_waterfall_t* wf,
    int                    freq_offset)
{
    uint32_t hist[256];
    memset(hist, 0, sizeof(hist));
    int total = 0;

    int lo_start = freq_offset - K_LOCAL_NOISE_WINDOW;
    if (lo_start < 0) lo_start = 0;
    int lo_end   = freq_offset;                         /* exclusive; signal tones start here  */

    int hi_start = freq_offset + 8;                     /* skip 8-tone signal span              */
    int hi_end   = freq_offset + 8 + K_LOCAL_NOISE_WINDOW;
    if (hi_end > wf->num_bins) hi_end = wf->num_bins;

    int pt = wf->freq_osr * wf->num_bins;               /* per-time_sub stride in a block       */

    for (int b = 0; b < wf->num_blocks; b++) {
        const WF_ELEM_T* block = wf->mag + b * wf->block_stride;
        for (int ts = 0; ts < wf->time_osr; ts++) {
            for (int fs = 0; fs < wf->freq_osr; fs++) {
                const WF_ELEM_T* row = block + ts * pt + fs * wf->num_bins;
                for (int f = lo_start; f < lo_end; f++) { hist[row[f]]++; total++; }
                for (int f = hi_start; f < hi_end; f++) { hist[row[f]]++; total++; }
            }
        }
    }

    if (total == 0) return tls_last_noise_floor_db;     /* safety fallback — never expected     */

    uint32_t cum = 0; int med = 0;
    for (int v = 0; v < 256; v++) {
        cum += hist[v];
        if (cum * 2 >= (uint32_t)total) { med = v; break; }
    }
    return (float)med * 0.5f - 120.0f;
}

/* ── ABI sentinel ────────────────────────────────────────────────────────── */
int ft8_lib_version_check(void) { return FT8_SHIM_VERSION; }



/* ── Hash table saturation query ─────────────────────────────────────────── */
/*
 * ft8_get_hash_table_reject_count — return the process-lifetime count of Type 4
 * callsign announcements discarded by hash_table_add because g_session_hash_table
 * was already at its HASH_TABLE_SIZE capacity (4096 since shim 20260038; 256 before)
 * (f-005-hash-table-saturation-diagnostic, D1).
 *
 * Read-only: never resets the counter, never touches the table (D3 — no reset-on-read).
 * Not thread-local — g_hash_table_reject_count is a process-global best-effort diagnostic
 * (see its definition above); this getter mirrors that lifecycle, resetting to 0 only on
 * daemon restart, exactly like g_session_hash_table itself.  Returns 0 if the table has
 * never reached capacity this session.
 */
int ft8_get_hash_table_reject_count(void) { return g_hash_table_reject_count; }

/* ── 12-bit-path unique-match sizing (SUP-B, shim 20260047) ───────────────── */
/*
 * ft8_get_h12_displaying_count / ft8_get_h12_ambiguous_count /
 * ft8_get_h12_divergent_count — process-lifetime counts backing spec Sec.3.1's
 * S = h12Ambiguous / h12Displaying and D = h12Divergent / h12Displaying.
 * MEASURE-ONLY: these three getters and the counters behind them have zero
 * effect on decode output (spec Sec.3.4). Read-only, never reset, same
 * lifecycle as ft8_get_hash_table_reject_count (0 on daemon restart, may be
 * read from any thread).
 */
int ft8_get_h12_displaying_count(void) { return g_h12_displaying; }
int ft8_get_h12_ambiguous_count(void)  { return g_h12_ambiguous; }
int ft8_get_h12_divergent_count(void)  { return g_h12_divergent; }

/*
 * ft8_get_h12_suppressed_count -- f001-h12-unique-match-suppression (shim 20260049).
 * Process-lifetime count of EMITTED decodes whose 12-bit callsign was suppressed (probe chain
 * multiplicity >= 2). Incremented at the EMISSION point, never in cb_lookup_hash (design D4 /
 * SUP-B TRAP 3 again -- the callback also fires for messages whose ftx_message_decode later
 * fails and is discarded; counting there would measure decode ATTEMPTS, not displays). By
 * construction this is arithmetically identical to ft8_get_h12_ambiguous_count() on every run --
 * it is a WIRING INVARIANT between the decision site (cb_lookup_hash) and the counting site
 * (the emission block), not new information: a divergence between the two proves a wiring
 * fault; it cannot detect an error in the multiplicity computation itself, since both counters
 * descend from the same tls_h12_multiplicity (AC-5's behavioural scenarios cover that instead).
 * Read-only, process-global, zero on daemon restart, same lifecycle as its three siblings.
 */
int ft8_get_h12_suppressed_count(void) { return g_h12_suppressed; }

/*
 * ft8_get_h12_by_code — SUP-B Amendment 2 (shim 20260048). Copies the full
 * 4096-row per-code cluster table into caller-supplied buffers. Returns
 * H12_CODE_SPACE (4096) on success; -1 if capacity < H12_CODE_SPACE or any
 * pointer (including out_of_range) is NULL -- caller must check for -1, not
 * assume success. *out_of_range receives g_h12_code_out_of_range (ROW 0c-ii).
 * Read-only, process-lifetime cumulative, zero on daemon restart, same
 * lifecycle as the three scalar getters above. Intended caller is the Python
 * replay harness by ctypes (once per run, at the end -- NOT per cycle: this
 * copies 48 KB, and per-cycle would add ~90 MB of copying per leg for
 * nothing), not IFt8NativeInterop -- see Ft8LibInterop.cs's own changelog
 * entry for why no C# binding exists.
 */
int ft8_get_h12_by_code(int* displaying, int* ambiguous, int* divergent,
                         int capacity, int* out_of_range)
{
    if (!displaying || !ambiguous || !divergent || !out_of_range || capacity < H12_CODE_SPACE)
        return -1;
    for (int c = 0; c < H12_CODE_SPACE; c++) {
        displaying[c] = g_h12_by_code_displaying[c];
        ambiguous[c]  = g_h12_by_code_ambiguous[c];
        divergent[c]  = g_h12_by_code_divergent[c];
    }
    *out_of_range = g_h12_code_out_of_range;
    return H12_CODE_SPACE;
}

/*
 * ft8_get_h12_unresolved_by_code — F-001 L3 (shim 20260050). Copies the
 * complete 4096-row per-code table of UNRESOLVED 12-bit hash-path lookups
 * (the complement of ft8_get_h12_by_code's resolved-and-displayed
 * population) into the caller-supplied counts buffer. Returns
 * H12_CODE_SPACE (4096) on success; -1 if capacity < H12_CODE_SPACE or any
 * pointer (including out_of_range) is NULL -- caller must check for -1, not
 * assume success. *out_of_range receives the SHARED g_h12_code_out_of_range
 * counter (design.md D3 -- not duplicated). Read-only, process-lifetime
 * cumulative, zero on daemon restart, same lifecycle as ft8_get_h12_by_code.
 * Intended caller is QA's own Python replay harness by ctypes, NOT
 * IFt8NativeInterop -- see Ft8LibInterop.cs's own changelog entry for why no
 * C# binding exists (design.md D2).
 */
int ft8_get_h12_unresolved_by_code(int* counts, int capacity, int* out_of_range)
{
    if (!counts || !out_of_range || capacity < H12_CODE_SPACE)
        return -1;
    for (int c = 0; c < H12_CODE_SPACE; c++)
        counts[c] = g_h12_unresolved_by_code[c];
    *out_of_range = g_h12_code_out_of_range;
    return H12_CODE_SPACE;
}

/* ── Encode entry point ──────────────────────────────────────────────────── */
/*
 * ft8_encode_message — encode an FT8 text message to 79 tone indices.
 *
 * Uses ftx_message_encode() from ft8/message.h to pack the text into the
 * 77-bit ftx_message_t payload, then ft8_encode() from ft8/encode.h to
 * convert the payload to 79 GFSK tone indices.
 *
 * A local callsign table is used so Type-4 compressed callsigns can be
 * stored and looked up within the same encode call.  This is safe for
 * all standard QSO message formats (Type 1 / Type 2 / Type 0.0).
 *
 * Returns FT8_NN (79) on success; -1 if tones_capacity < FT8_NN;
 * -2 if ftx_message_encode() rejects the text.
 */
int ft8_encode_message(const char* message, uint8_t* tones_out, int tones_capacity)
{
    if (tones_capacity < FT8_NN) return -1;

    /* Local callsign table for hash callbacks during encode. */
    callsign_table_t htbl;
    hash_table_init(&htbl);

    /* Set TLS pointer so the global callbacks (cb_lookup_hash / cb_save_hash)
     * operate on this local table for the duration of the encode call.
     * Save and restore the previous pointer so nested calls (if ever made)
     * are not disrupted. */
    callsign_table_t* prev = tls_hash_table;
    tls_hash_table = &htbl;

    ftx_message_t msg;
    ftx_message_rc_t rc = ftx_message_encode(&msg, &s_hash_if, message);

    tls_hash_table = prev;

    if (rc != FTX_MESSAGE_RC_OK) return -2;

    ft8_encode(msg.payload, tones_out);
    return FT8_NN;
}


/* ── OSD gate diagnostics query (osd-sign-fix R6, shim 20260060) ──────────── */
int ft8_get_last_osd_diag(int capacity, int* out_nhard, float* out_corr_norm, int* out_depth, int* out_batch,
                          int* out_total_accepts, int* out_reject_nhard, int* out_reject_corr, int pass_capacity)
{
    int stored = (tls_osd_acc_total < K_OSD_DIAG_MAX) ? tls_osd_acc_total : K_OSD_DIAG_MAX;
    int n = (stored < capacity) ? stored : capacity;
    for (int i = 0; i < n; i++) {
        if (out_nhard)     out_nhard[i]     = tls_osd_acc_nhard[i];
        if (out_corr_norm) out_corr_norm[i] = tls_osd_acc_corr_norm[i];
        if (out_depth)     out_depth[i]     = tls_osd_acc_depth[i];
        if (out_batch)     out_batch[i]     = tls_osd_acc_batch[i];
    }
    if (out_total_accepts) *out_total_accepts = tls_osd_acc_total;
    int np = (pass_capacity < K_MAX_PASSES) ? pass_capacity : K_MAX_PASSES;
    for (int i = 0; i < np; i++) {
        if (out_reject_nhard) out_reject_nhard[i] = tls_osd_rej_nhard[i];
        if (out_reject_corr)  out_reject_corr[i]  = tls_osd_rej_corr[i];
    }
    return n;
}


/* ── Per-pass LLR stats query (redesigned at shim 20260020) ─────────────── */

/* ── Per-decode SNR-terms query (Amendment 2, shim 20260045) ─────────────── */

/* ── AP decode setter (Task A, shim 20260020) ────────────────────────────── */
/*
 * ft8_set_ap_bits — supply known AP bit constraints for the next decode cycle.
 *
 * Copies the caller-supplied packed bit arrays into TLS storage.  ft8_decode_all
 * reads these TLS values before the pass-0 decode loop and applies them as hard
 * LLR overrides via ftx_decode_candidate_ap.  Pass num_mycall_bits=0 to disable
 * AP constraints entirely (the default; decode behaves as in shim 20260019).
 */
void ft8_set_diagnostics_enabled(int enabled)
{
    tls_diagnostics_enabled = enabled ? 1 : 0;
}


/* ── CQ-AP (cq-ap, shim 20260072) ────────────────────────────────────────── */

/* The message whose encoding supplies the forced bits. Only its first call field (the token "CQ") and its i3 are used; the rest
 * is a valid standard message so the encoder accepts it. The bit values come from ft8_lib's own encoder, not from a retyped
 * constant (the c28 of "CQ" is the encoder's own, message.c pack28). */
#define CQ_AP_PATTERN_MESSAGE "CQ Q1ABC JO22"
#define CQ_AP_CALL1_BITS      29    /* payload bits [0,29): n29a = c28 << 1 | ipa */
#define CQ_AP_I3_FIRST_BIT    74    /* payload bits [74,77): i3                    */
#define CQ_AP_PAYLOAD_BITS    77

/* Fill force[FTX_LDPC_N] (0 / 1 = force bit 0 / 2 = force bit 1) for payload bits 0-28 and 74-76. Returns the number of
 * forced positions (32), or -1 if the encoder rejected the pattern message (then CQ-AP is disabled for the call). */
static int cq_ap_build_force(uint8_t* force)
{
    ftx_message_t msg;
    ftx_message_init(&msg);
    if (ftx_message_encode(&msg, NULL, CQ_AP_PATTERN_MESSAGE) != FTX_MESSAGE_RC_OK)
        return -1;

    memset(force, 0, FTX_LDPC_N);
    int n = 0;
    for (int i = 0; i < CQ_AP_PAYLOAD_BITS; ++i)
    {
        if (i >= CQ_AP_CALL1_BITS && i < CQ_AP_I3_FIRST_BIT)
            continue;
        int bit = (msg.payload[i / 8] >> (7 - (i % 8))) & 1;
        force[i] = (uint8_t)(bit ? 2 : 1);
        ++n;
    }
    return n;
}

int ft8_cq_ap_pattern(uint8_t* out_force174)
{
    if (out_force174 == NULL) return -1;
    return cq_ap_build_force(out_force174);
}


void ft8_cq_ap_osd_entered(void)
{
    tls_cq_ap_osd++;
}



int ft8_cq_ap_probe_llrs(
    const float*   raw_llr174,
    int            max_iters,
    int            allow_osd,
    int            flip_sign,
    float*         out_final_llr174,
    uint8_t*       out_a91,
    int*           out_ldpc_errors)
{
    if (raw_llr174 == NULL) return -1;
    uint8_t force[FTX_LDPC_N];
    if (cq_ap_build_force(force) < 0) return -1;
    if (flip_sign)
        for (int i = 0; i < FTX_LDPC_N; ++i)
            if (force[i] != 0) force[i] = (uint8_t)(3 - force[i]);   /* 1 <-> 2: the opposite-sign override (D1b) */
    return ftx_cq_ap_probe_llrs(raw_llr174, force, max_iters, allow_osd, out_final_llr174, out_a91, out_ldpc_errors);
}


/* ── N1 diagnostic: extract raw LLRs at a caller-supplied position ────────── */
/*
 * ft8_extract_llrs_at — diagnostic-only export (n1-extract-llrs-at-position,
 * shim 20260042).
 *
 * Builds the waterfall from the supplied PCM exactly as ft8_decode_all does
 * (same monitor_config_t literal — copied, not shared, per design.md D2's
 * minimality instruction), snaps the caller-supplied (freq_hz, time_offset_s)
 * to the nearest point on the SAME frequency/time lattice production
 * candidates already live on (K_FREQ_OSR / K_TIME_OSR, unchanged), and runs
 * the existing, unmodified ft8_extract_likelihood() extraction path there via
 * the ftx_extract_likelihood_at() probe. Returns the raw, pre-normalisation
 * 174 log-likelihoods — ftx_normalize_logl() is deliberately NOT called; N1's
 * harness (c2_phase2c_ber_measurement.py's hard_decision_ber()) documents and
 * depends on working from the raw, unnormalised value.
 *
 * No production call site: reachable only from test code and QA harnesses
 * invoking it directly (e.g. Python ctypes). ft8_decode_all's production
 * decode path, candidate selection, and every existing exported symbol are
 * unaffected.
 *
 * Parameters:
 *   pcm            — float32 samples, 12 kHz mono, normalised to [-1, 1]
 *   pcm_len        — must be 180 000 (15 s x 12 000 Hz)
 *   freq_hz        — requested centre frequency, Hz
 *   time_offset_s  — requested time offset from cycle start, seconds
 *   out_llr174     — caller-allocated FTX_LDPC_N (174) floats; receives the
 *                    raw log-likelihoods on success, untouched otherwise
 *
 * Returns: 0 on success.
 *          -1 if pcm_len != 180 000 or out_llr174 is NULL.
 *          -2 if an access violation or other SEH fault occurs inside the
 *             waterfall/extraction pipeline (MSVC / Windows builds only).
 *          -3 if the resolved frequency bin falls outside the waterfall's
 *             valid range [0, num_bins) — the position is rejected, not
 *             silently clamped (design.md D3): a caller-supplied position,
 *             unlike ftx_find_candidates()'s own output, carries no guarantee
 *             of being in-band.
 */
int ft8_extract_llrs_at(
    const float* pcm, int pcm_len,
    float freq_hz, float time_offset_s,
    float* out_llr174)
{
    if (pcm_len != FT8_EXPECTED_SAMPLES || out_llr174 == NULL) return -1;

    /* monitor_t mon is declared before __try so the __except handler could
     * reference it if ever needed — same discipline ft8_decode_all uses. */
    monitor_t mon;

#ifdef _MSC_VER
    __try {
#endif

    monitor_config_t cfg = {
        .f_min = 140.0f, .f_max = 3075.0f,
        .sample_rate = FT8_SAMPLE_RATE,
        .time_osr = K_TIME_OSR, .freq_osr = K_FREQ_OSR,
        .protocol = FTX_PROTOCOL_FT8
    };
    monitor_init(&mon, &cfg);
    for (int pos = 0; pos + mon.block_size <= pcm_len; pos += mon.block_size)
        monitor_process(&mon, pcm + pos);

    /* Inverse of ft8_decode_all's own forward mapping (this file, the
     * "Frequency, time offset, and SNR" block):
     *   freq_hz = (mon.min_bin + freq_offset + freq_sub / freq_osr) / symbol_period
     *   dt      = (time_offset + time_sub / time_osr) * symbol_period          */
    float raw_freq_bin = freq_hz * mon.symbol_period - mon.min_bin;
    float raw_time_bin = time_offset_s / mon.symbol_period;

    long total_freq_sub = lroundf(raw_freq_bin * mon.wf.freq_osr);
    long total_time_sub = lroundf(raw_time_bin * mon.wf.time_osr);

    long freq_offset = total_freq_sub / mon.wf.freq_osr;
    long freq_sub     = total_freq_sub % mon.wf.freq_osr;
    long time_offset  = total_time_sub / mon.wf.time_osr;
    long time_sub      = total_time_sub % mon.wf.time_osr;
    /* C's truncating %/ can give a negative sub for a negative dividend —
     * normalise so freq_sub/time_sub stay in [0, osr).                       */
    if (freq_sub < 0) { freq_sub += mon.wf.freq_osr; freq_offset--; }
    if (time_sub  < 0) { time_sub  += mon.wf.time_osr;  time_offset--; }

    /* D3 guard: get_cand_mag() does no bounds checking on freq_offset before
     * indexing wf->mag — an out-of-[0,num_bins) value is an out-of-bounds
     * read, not a graceful failure. Production never hits this because
     * ftx_find_candidates() only enumerates in-range positions; this export
     * accepts a caller-supplied position with no such guarantee.
     * time_offset/time_sub are NOT guarded the same way — ft8_extract_likelihood
     * already bounds-checks cand->time_offset + sym_idx against wf->num_blocks
     * per-symbol and zero-fills gracefully; that existing behaviour is
     * sufficient and is not duplicated here. */
    if (freq_offset < 0 || freq_offset >= mon.wf.num_bins) {
        monitor_free(&mon);
        return -3;
    }

    ftx_extract_likelihood_at(&mon.wf,
        (int16_t)time_offset, (int16_t)freq_offset,
        (uint8_t)time_sub, (uint8_t)freq_sub,
        out_llr174);
    /* Deliberately NOT calling ftx_normalize_logl() — N1 and
     * c2_phase2c_ber_measurement.py both require raw, pre-normalisation LLRs;
     * normalisation is a positive scale factor and does not change
     * hard-decision sign, but the harness's own documented convention is to
     * work from the raw value. */

    monitor_free(&mon);
    return 0;

#ifdef _MSC_VER
    }
    __except (EXCEPTION_EXECUTE_HANDLER) {
        /* Same containment discipline as ft8_decode_all: monitor_free is
         * intentionally skipped (the waterfall heap may be partially
         * corrupted after an AV; a second fault in the handler is worse
         * than the per-call waterfall memory leak). */
        return -2;
    }
#endif
}

/*
 * ft8_ldpc_decode_llrs — diagnostic-only export (B4, r2-coherent-llr-
 * instrument Phase B Amendment 1, shim 20260044).
 *
 * Thin wrapper over decode.c's ftx_ldpc_decode_llrs — see ft8_shim.h and
 * that function's own header comment for the full contract, the exact
 * 7-step sequence, and the B4-a..e acceptance checks. Unlike
 * ft8_extract_llrs_at / ft8_coherent_llr_at, this export needs no
 * monitor_t/waterfall plumbing at all — it operates purely on a
 * caller-supplied LLR vector, so there is nothing here beyond the NULL
 * check and a direct pass-through call.
 */
int ft8_ldpc_decode_llrs(
    const float* llr174,
    int          max_iters,
    int          osd_depth,
    uint8_t*     out_a91,
    int*         out_ldpc_errors,
    int*         out_path,
    int*         out_crc_ok)
{
    if (llr174 == NULL || out_ldpc_errors == NULL || out_path == NULL || out_crc_ok == NULL)
        return -1;

    return ftx_ldpc_decode_llrs(llr174, max_iters, osd_depth, out_a91,
                                 out_ldpc_errors, out_path, out_crc_ok);
}

/* ── COH-FALLBACK (A' step 3) Stage 1: native core + diagnostic export (shim 20260066) ─────────────────────────────────────────
 *
 * ft8_coherent_fallback_at / ft8_coherent_fallback_cycle -- NEW, diagnostic-only exports with NO product wiring: nothing in
 * ft8_decode_all, the managed layer, the config or any other export calls them. The method is a port of our own clean-room
 * Python reference (see native/ft8_lib_vendor/refine/coherent_fallback.c); the decode is BP only (osd_depth -1, 50 iterations,
 * ftx_ldpc_decode_llrs's production normalisation) then CRC-14. See ft8_shim.h for the contract. */

static void cf_run_bp(const double* v3, FT8CohFallbackResult* r, float* llr_out)
{
    float llr[FTX_LDPC_N];
    for (int i = 0; i < FTX_LDPC_N; i++) llr[i] = (float)v3[i];
    if (llr_out) memcpy(llr_out, llr, sizeof(llr));
    r->bp_path = -1;
    r->bp_rc = ftx_ldpc_decode_llrs(llr, K_LDPC_ITERATIONS, -1 /* BP only, no OSD (R5) */, r->a91,
                                    &r->bp_ldpc_errors, &r->bp_path, &r->bp_crc_ok);
}

/* COH-MULTISET Stage 2: what the walk did for one candidate. entered = 1 iff V3's BP gave no CRC-valid output AND the context's multi-set
 * bit was on; provenance = 0 (V3, or the bit off), 1..4 (C1, J2, J3, N1 produced the payload), -1 (the walk ran and found nothing). */
typedef struct { int entered; int provenance; } cf_walk_info_t;

/* One anchor: estimate, F1b (unless skipped), the gate, and (if it passes or is forced) C3 + BP. With the context's multi-set bit on and
 * V3's BP giving no CRC-valid output, the walk then tries C1, J2, J3, N1 in that fixed order (BP only, no OSD); the first CRC-valid output
 * ends it and replaces r's BP fields. wi (may be NULL) receives what the walk did. */
static void cf_process_one(cf_ctx_t* ctx, const float* pcm, double f0, double t0, int flags, FT8CohFallbackResult* r, float* llr_out,
                           cf_walk_info_t* wi)
{
    if (wi) { wi->entered = 0; wi->provenance = 0; }
    memset(r, 0, sizeof(*r));
    r->bp_rc = FT8_COH_BP_NOT_RUN;
    r->bp_path = -1;
    r->f1b_db = (double)NAN;
    const double t_begin = cf_monotonic_ms();

    cf_estimate_t est;
    cf_estimate(ctx, pcm, f0, t0, &est);
    r->est_df_hz = est.est_df_hz; r->est_dt_s = est.est_dt_s; r->peak = est.peak; r->dt_step = est.dt_step; r->edge = est.edge;
    const double t_est = cf_monotonic_ms();
    r->estimate_ms = t_est - t_begin;

    double t_f1b = t_est;
    int run_c3 = !(flags & FT8_COH_FLAG_ESTIMATE_ONLY);
    if (run_c3 && !(flags & FT8_COH_FLAG_SKIP_F1B)) {
        int nrefs = 0;
        r->f1b_db = cf_f1b_db(ctx, pcm, f0, t0, est.peak, &nrefs);
        r->n_refs = nrefs;
        r->gated = (r->f1b_db <= CF_T1_DB) ? 1 : 0;
        if (!r->gated && !(flags & FT8_COH_FLAG_FORCE_C3)) run_c3 = 0;
        t_f1b = cf_monotonic_ms();
        r->f1b_ms = t_f1b - t_est;
    }
    if (run_c3) {
        double v3[CF_N_LLR];
        cf_v3_llrs(ctx, pcm, f0, t0, &est, v3);
        cf_run_bp(v3, r, llr_out);
        r->c3_ran = 1;
        if (cf_ctx_multiset(ctx) && !(r->bp_rc == 0 && r->bp_crc_ok)) {
            /* The walk (COH-MULTISET): the sets read the correlations cf_v3_llrs just left in the context, at the same estimate. */
            if (wi) { wi->entered = 1; wi->provenance = -1; }
            for (int set = CF_SET_C1; set <= CF_SET_N1; set++) {
                double raw[CF_N_LLR];
                FT8CohFallbackResult t;
                memset(&t, 0, sizeof(t));
                cf_multiset_llrs(ctx, set, raw);
                cf_run_bp(raw, &t, NULL);
                if (t.bp_rc == 0 && t.bp_crc_ok) {
                    r->bp_rc = t.bp_rc; r->bp_path = t.bp_path; r->bp_crc_ok = t.bp_crc_ok; r->bp_ldpc_errors = t.bp_ldpc_errors;
                    memcpy(r->a91, t.a91, sizeof(r->a91));
                    if (wi) wi->provenance = set;
                    break;          /* the first CRC-valid output ends the walk */
                }
            }
        }
        r->c3_bp_ms = cf_monotonic_ms() - t_f1b;
    }
    r->elapsed_ms = cf_monotonic_ms() - t_begin;
}







/* ── COH-FALLBACK Stage 2 (shim 20260068): the product entry points ─────────────────────────────────────────────────────────
 * ft8_coherent_fallback_snapshot   copies the calling thread's retained candidate list and decoded payloads (R2) into a flat buffer,
 *                                  so the fallback can run on ANOTHER thread, concurrently with the residual pass (whose own
 *                                  ft8_decode_all calls reset the retention of the thread they run on).
 * ft8_coherent_fallback_run        the deadline-aware, snapshot-driven cycle: estimate + C3 + BP on every eligible candidate (output-
 *                                  first, R4'), F1b only for a CRC-valid output whose payload the ordinary decode did not produce;
 *                                  it stops BETWEEN candidates when the deadline passes or the cancel flag is set (R7': abandon, never
 *                                  queue) and reports the abandoned candidates. It writes NO shared state: no hash table, no counter.
 * ft8_coherent_fallback_unpack     the text of one payload through the ordinary message decode (the only hash-table access of the
 *                                  fallback, R9). The caller must make sure no other decode runs at the same time.
 * ft8_coherent_fallback_at, the F1b code and ft8_coherent_fallback_cycle are unchanged. */
typedef struct
{
    int32_t         n_cands;
    int32_t         n_payloads;
    cf_cand_rec_t   cands[CF_CAND_CAPACITY];
    uint8_t         payloads[K_MAX_DECODED][FTX_PAYLOAD_LENGTH_BYTES];
} cf_snapshot_t;










/* ── Lean decoder engine, step 2a (DR-2, shim 20260073) ──────────────────────────────────────────────────────────────────
 * ftz_decode_cycle / ftz_shutdown live in native/ftz_decoder/ftz_decoder.c and are compiled INTO this translation unit, at
 * the very end, so they share the callsign table, the message-text interface and the SNR helpers above without duplicating
 * them, and so no build recipe needs a new compile line. Nothing above this line refers to them: the classic path is
 * untouched. */
#include "../../../native/ftz_decoder/ftz_decoder.c"

/* ── QSO-AP test exports (lean, shim 20260084) ─────────────────────────────────────────────────────────────────────────────
 * Defined after the include above because they use ftz_qso_ap_build_force and ftz_qso_guard_ok. Test-only: the daemon never calls them. */

/* The force pattern of a MyCall / HisCall pair (Pack28's four bytes each): 0 / 1 / 2 per LDPC position. Returns 56, or -1 on a NULL argument. */
int ft8_qso_ap_pattern(const uint8_t* mycall4, const uint8_t* hiscall4, uint8_t* out_force174)
{
    return ftz_qso_ap_build_force(mycall4, hiscall4, out_force174);
}

/* The QSO-AP core (normalise -> force -> BP only -> CRC) on a caller-supplied RAW 174-LLR vector, then the consistency guard. Returns 1 when a CRC-valid codeword
 * came out (out_guard_ok then says whether it carried the forced bits), 0 when none did, -1 on bad arguments. out_a91 (12 bytes) receives the packed codeword. */
int ft8_qso_ap_probe_llrs(
    const float*   raw_llr174,
    const uint8_t* mycall4,
    const uint8_t* hiscall4,
    int            max_iters,
    float*         out_final_llr174,
    uint8_t*       out_a91,
    int*           out_ldpc_errors,
    int*           out_guard_ok)
{
    if (raw_llr174 == NULL) return -1;
    uint8_t force[FTX_LDPC_N];
    if (ftz_qso_ap_build_force(mycall4, hiscall4, force) < 0) return -1;
    uint8_t a91[FTX_LDPC_K_BYTES];
    memset(a91, 0, sizeof(a91));
    const int ok = ftx_cq_ap_probe_llrs(raw_llr174, force, max_iters, 0 /* BP only */, out_final_llr174, a91, out_ldpc_errors);
    if (out_a91 != NULL) memcpy(out_a91, a91, sizeof(a91));
    if (out_guard_ok != NULL) *out_guard_ok = ok ? ftz_qso_guard_ok(a91, force) : 0;
    return ok;
}
