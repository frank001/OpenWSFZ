using System.Buffers.Binary;
using System.Runtime.InteropServices;
using OpenWSFZ.Abstractions;

namespace OpenWSFZ.Ft8.Interop;


/// <summary>
/// P/Invoke binding layer between managed C# and the native <c>libft8.dll</c> shim.
///
/// <para>
/// The DLL is loaded lazily on the first call to <see cref="DecodeAll"/> via
/// <see cref="NativeLibrary.Load"/> from <c>AppContext.BaseDirectory</c>.
/// An ABI self-test (<c>ft8_lib_version_check</c>) runs immediately after loading;
/// a version mismatch throws <see cref="InvalidOperationException"/> before any
/// decode call is attempted.
/// </para>
///
/// <para>
/// This class is sealed, static-only (all members static), and thread-safe after
/// the lazy init completes.  <see cref="DecodeAll"/> must be called from a single
/// thread (matching <c>Ft8Decoder.DecodeAsync</c> which is already single-threaded
/// after the p12 rewrite).
/// </para>
/// </summary>
internal static class Ft8LibInterop
{
    /// <summary>Samples in one 15 s FT8 cycle at 12 kHz (shared with SubtractionPass).</summary>
    internal const int PcmSampleCount = 180_000;

    /// <summary>
    /// The compile-time version constant embedded in the shim (<c>FT8_SHIM_VERSION</c>).
    /// Must match the value returned by <c>ft8_lib_version_check()</c>.
    /// History: 20240001 (single-pass), 20260001 (p15 iterative subtraction),
    /// 20260002 (R6 weak-signal correction removed — R&amp;R-001 linearity fix;
    ///           revert-pcm-sic: PCM-domain SIC reverted, two-pass spectrogram suppression restored),
    /// 20260004 (fix-d001-revised Option B: hard-zero tile suppression replaced with soft
    ///           SNR-scaled linear attenuation; version 20260003 skipped — was the reverted PCM-SIC),
    /// 20260005 (D-003 diagnostics: add ft8_get_last_noise_floor_db TLS getter; no decode change),
    /// 20260006 (D-002 fix: SNR bandwidth constant -26.0 → -26.5 dB; bias calibration).
    /// Note: 20260007 (diag-D001-three-pass-sic, K_MAX_PASSES 2→3) was tried and reverted —
    ///   S7 R&amp;R result −4.30 pp regression; H2 rejected. See results/2026-06-12-3ecf8ae/report-v2.md.
    /// 20260008 (diag-d001-pcm-sic, H3 diagnostic): PCM-domain SIC replaces spectrogram suppression
    ///   in the inter-pass stage.  For each pass-0 decoded signal a CP-FSK waveform is synthesised
    ///   (heap-allocated synth_buf, phase zero, no Gaussian shaping), scaled via least-squares
    ///   projection, and subtracted from a heap-allocated PCM residual.  Pass 1 operates on a
    ///   waterfall rebuilt from the residual via a second monitor_t.  No change to K_MAX_PASSES,
    ///   MaxDecodePasses, or MaxResults.  Version 20260007 slot skipped (was the reverted 3-pass SIC).
    ///   SUPERSEDED by 20260009 (H3b GFSK quadrature SIC).
    /// 20260009 (diag-d001-h3b-gfsk-sic, H3b diagnostic): GFSK quadrature SIC replaces CP-FSK
    ///   scalar SIC.  <c>synth_ft8_gfsk_quad</c> produces I (sin) and Q (cos) quadrature components
    ///   using a normalised Gaussian pulse (BT=2.0, 3-symbol span, matching the QA Python synthesiser).
    ///   <c>compute_quadrature_amplitude</c> estimates amplitude and phase analytically (O(N), exact
    ///   for any carrier phase).  Three additional heap buffers in the pass-1 SIC stage:
    ///   synth_buf_q, gfsk_kernel, gfsk_prefix; total PCM-domain SIC heap increases from
    ///   ~1.44 MB to ~2.21 MB.  No change to K_MAX_PASSES, MaxDecodePasses, or MaxResults.
    ///   REJECTED (H3b): S7 overall 37.63% vs 54.84% baseline (−17.21 pp); P0/P1 both 0/6.
    ///   PCM-domain SIC alone cannot match spectrogram suppression baseline.
    ///   SUPERSEDED by 20260010.
    /// 20260010 (diag-d001-h4-spectrogram-reinstate, H4): H3b PCM-domain GFSK quadrature SIC
    ///   call site removed; spectrogram-domain soft-SNR tile suppression reinstated as the sole
    ///   inter-pass mechanism (<c>suppress_candidate_tiles</c> loop, as in 20260006).  GFSK
    ///   helpers retained in shim source but not called.  D-003 TLS diagnostic retained.
    ///   Single-variable recovery experiment (H4) for D-001 co-channel decode gap.
    ///   ACCEPTED: S7 56.99% (53/93), +2.15 pp vs 54.84% pre-H4 baseline.
    ///   Active S7 baseline. FT8_SHIM_VERSION reverted to 20260010 after H5 rejection.
    /// 20260011 (diag-d001-h5-suppression-tuning, H5): suppression ramp shifted 10 dB toward
    ///   lower SNRs: <c>K_SOFT_SUPP_SNR_MIN_DB</c> −5.0 → −15.0 dB,
    ///   <c>K_SOFT_SUPP_SNR_MAX_DB</c> +15.0 → +5.0 dB.  At 0 dB SNR (S7 test condition)
    ///   suppression increases from 25% (H4) to 75% (H5).  No other shim logic, pass
    ///   configuration, or struct layout changed.  Single-variable diagnostic experiment (H5)
    ///   for D-001 co-channel decode gap.
    ///   REJECTED: S7 overall 43/93 = 46.24% (−10.75 pp vs H4 baseline).
    ///   Over-suppression confirmed.  FT8_SHIM_VERSION reverted to 20260010.
    /// 20260012 (fix-d004-local-noise-floor): per-signal local noise floor replaces the global
    ///   histogram-median in the SNR formula.  <c>compute_local_noise_floor_db</c> samples
    ///   waterfall bins in a K=32-bin sideband window on each side of the decoded signal's
    ///   8-tone span (200 Hz per sideband at 6.25 Hz/bin), taking the histogram median of
    ///   those samples across all time blocks and all time/freq sub-samples.  The global noise
    ///   floor is retained for per-cycle diagnostic logging (<c>ft8_get_last_noise_floor_db</c>)
    ///   but is no longer used in the per-signal SNR formula.  <c>FT8Result</c> struct layout
    ///   is unchanged (48 bytes); this is not an ABI break.  Resolves D-003 and D-004: the
    ///   audio-chain rolloff (up to −22 dB at 2800–3000 Hz) drove the global-noise-floor-based
    ///   SNR to be systematically under-reported at high frequencies; local noise tracks the
    ///   same rolloff and eliminates this frequency-dependent bias.
    ///   Version 20260011 slot used for H5 suppression diagnostic (REJECTED; reverted);
    ///   20260012 is the D-003/D-004 fix, not a D-001 hypothesis.
    /// 20260013 (fix-seh-av-containment): <c>__try/__except(EXCEPTION_EXECUTE_HANDLER)</c>
    ///   wrapper added around the body of <c>ft8_decode_all</c> (MSVC / Windows builds only).
    ///   On any access violation (0xC0000005) the shim now returns -2 instead of crashing
    ///   the process; the managed layer (<see cref="DecodeAll"/>) translates -2 into a
    ///   <see cref="NativeAccessViolationException"/>, which <see cref="Ft8Decoder"/> catches,
    ///   logs at WARNING, and converts to an empty-result skip.
    ///   Struct layout unchanged (48 bytes).  Return-code -2 is a semantic addition
    ///   (new contract term), hence the version bump.  Non-MSVC builds are unaffected
    ///   (no SEH; SIGSEGV behaviour unchanged on Linux/macOS).
    ///   Root cause of the AV (D-006) remains under investigation.
    /// 20260014 (diag-d006-minidump): MiniDumpWriteDump capture moved from the
    ///   <c>__except</c> body into a dedicated <c>ft8_av_exception_filter()</c> function
    ///   called in the filter-expression position.  <c>GetExceptionInformation()</c> is
    ///   valid only during filter evaluation (before stack unwind); the v20260013 approach
    ///   called MiniDumpWriteDump in the handler body after unwind, leaving
    ///   <c>EXCEPTION_POINTERS</c> stale and producing a dump with no ExceptionStream
    ///   (crash address unknown).  The filter writes <c>MiniDumpWithFullMemory</c> to
    ///   <c>C:\Dumps\</c> with valid <c>EXCEPTION_POINTERS</c> before returning
    ///   <c>EXCEPTION_EXECUTE_HANDLER</c>.  No ABI change; struct layout unchanged.
    /// 20260015 (fix-d006-ptr-truncation): Binary patch to message.obj fixing a 32-bit
    ///   pointer truncation in <c>ftx_message_decode()</c> (ft8/message.c, kgoba/ft8_lib
    ///   v2.0).  Crash-dump analysis of ft8_av_20260614_133145_28356.dmp (shim 20260014,
    ///   ExceptionAddress RVA 0x3D06) revealed: MSVC generated <c>MOVSXD RBX, EAX</c>
    ///   (sign-extend 32-bit) instead of <c>MOV RBX, RAX</c> (full 64-bit move) to
    ///   capture the <c>char*</c> return from an internal stpcpy() call.  When the thread
    ///   stack or caller-supplied buffer resides above the 4 GB VA boundary the upper 32
    ///   bits of the pointer are silently dropped, producing an invalid write address
    ///   (WRITE AV to 0x37E3B0BA; correct address 0x1737E3B0B6).  Only triggered by FT8
    ///   messages with the "R " reply-prefix (i3/n3 bit 0x20 set).  Fix: opcode byte at
    ///   message.obj offset 0x01B27 changed 0x63 (MOVSXD) to 0x8B (MOV); DLL rebuilt.
    ///   No ABI change; struct layout and return codes unchanged.  D-006 RESOLVED.
    /// 20260016 (fix-d006-cleanup + fix-rq2-signal-db-oob): Removed
    ///   <c>ft8_av_exception_filter()</c> and MiniDumpWriteDump infrastructure —
    ///   hardcoded <c>C:\Dumps\</c> path and WinAPI diagnostic code removed; the
    ///   <c>__try/__except</c> containment reverts to simple
    ///   <c>EXCEPTION_EXECUTE_HANDLER</c> (shim 20260013 form).  Also fixes RQ-2:
    ///   signal_db loop now guards <c>freq_offset + tone_col >= num_bins</c> for
    ///   signals ≥ 2956 Hz, skipping out-of-range samples rather than reading past
    ///   the waterfall row boundary.  No ABI change.
    /// 20260017 (ft8-qso-answerer-v1): Adds <c>ft8_encode_message</c> — the TX encode
    ///   entry point. Uses <c>ftx_message_encode()</c> + <c>ft8_encode()</c> to convert
    ///   text → 79 tone indices.  No change to existing entry points or struct layout.
    /// 20260018 (diag-d001-candidate-counts): Adds <c>ft8_get_last_candidate_counts</c> —
    ///   a TLS getter exposing the per-pass count of candidates returned by
    ///   <c>ftx_find_candidates()</c> before any LDPC decode attempt.  Compare with
    ///   <see cref="GetLastPassCounts"/> to distinguish candidate-generation failure
    ///   (result[i] is low) from LDPC convergence failure (result[i] is high but
    ///   GetLastPassCounts[i] is zero).  No change to decode logic or struct layout.
    /// 20260019 (diag-d001-llr-mean-abs): Adds <c>ft8_get_last_llr_stats</c> —
    ///   per-pass mean abs(LLR) across LDPC-failing candidates. Counterpart
    ///   function <c>ftx_compute_candidate_llr_mean_abs</c> added to decode.c
    ///   (non-static); replicates likelihood extraction + normalisation without
    ///   calling bp_decode.  No change to existing entry points or struct layout.
    /// 20260020 (diag-d001-h6-ap-probe): Two changes:
    ///   (A) Adds <c>ft8_set_ap_bits</c> — directed AP decode setter for H6.
    ///   Supplies known mycall/hiscall bits as hard LLR constraints (±40.0) to
    ///   the pass-0 LDPC input path via <c>ftx_decode_candidate_ap</c> in decode.c.
    ///   C# caller NOT yet wired (interop seam only; <see cref="SetApBits"/> exists
    ///   but <see cref="Ft8Decoder"/> does not call it yet).
    ///   (B) Redesigns <c>ft8_get_last_llr_stats</c>: adds a third output array for
    ///   pre-normalisation variance.  <c>ftx_compute_candidate_llr_mean_abs</c> renamed
    ///   to <c>ftx_compute_candidate_llr_stats</c> with updated signature.  <c>isfinite</c>
    ///   guard added to skip degenerate (NaN) candidates before accumulation.
    /// 20260021 (fix-d001-h6-ap-hiscall-offset): Corrects hiscall AP injection position.
    ///   Shim 20260020 injected hiscall bits at log174[28..55]; the correct positions
    ///   in a standard FT8 i3=1 message are log174[29..56] (bit 28 is the mycall ipa
    ///   suffix flag, not the first hiscall bit).  C# <see cref="Ft8CallsignPacker"/>
    ///   also corrected (wrong character-set ordering for positions 0 and 1, wrong
    ///   N28 offset).  C# AP wiring is now complete for H6.
    /// Note: versions 20260022–20260024 were used only on the unmerged diagnostic
    ///   branch diag/d001-ldpc-iter-hypothesis (H_ITER / H_ITER2 experiments).
    ///   Those version slots are permanently retired and are absent from main.
    /// 20260025 (fix-d001-osd): Ordered Statistics Decoding (OSD) fallback wired
    ///   into <c>ftx_decode_candidate</c> and <c>ftx_decode_candidate_ap</c> in
    ///   patched/ft8/decode.c.  When BP fails to converge (ldpc_errors > 0),
    ///   <c>osd_decode(llr_for_osd, ndeep=2, plain174)</c> is called with the
    ///   pre-BP normalised LLRs, matching WSJT-X's default maxosd=2 at ndepth=3
    ///   (osd174_91.f90, zsave(:,1) LLR snapshot).  Explores up to 529 trial
    ///   codewords (0-/1-/2-flips in the 32 least-reliable free bit positions) and
    ///   returns the first CRC-14 valid hit.  Stack per call: ≈18 KB.
    ///   Also raises <c>K_LDPC_ITERATIONS</c> from 25 → 50 (optimal flooding BP
    ///   count, established in H_ITER diagnostic; retired slots 20260022–20260024).
    ///   No ABI change; struct layout and all existing entry points unchanged.
    ///   Target: close D-001 blind co-channel decode gap to ≥80% MSG-01 at Δ7 Hz.
    /// 20260026 (fix-d009-r2): OSD correlation gate in decode.c (native, both call sites).
    ///   Rejects OSD candidates whose normalised correlation score (corr/norm) is below
    ///   OSD_CORR_THRESHOLD = 0.10.  Closes the text-level ceiling identified in D-009 R1
    ///   verification (d40b4cd, 2026-06-20).  Text-level D9-R3 Gap A and Gap C extensions
    ///   applied in Ft8Decoder.IsPlausibleMessage.
    /// 20260027 (fix-d009-r3): OSD_CORR_THRESHOLD raised 0.10 → 0.15 in decode.c.
    ///   S5 R2 verification (8eea3c4, 2026-06-20): 75.0% FP rate at 0.10 (9 events / 12 slots).
    ///   Category B residual (3-token structurally-valid FPs) and Category C (CQ &lt;...&gt;)
    ///   are not addressable by text filtering; gate calibration is the only lever.
    ///   Text-layer: 4-token non-CQ messages now rejected by IsPlausibleMessage (no shim change).
    /// 20260028 (fix-d009-r5): OSD two-feature gate — nhard Hamming-distance check added
    ///   alongside the existing corr/norm check (D-009 R5).  The R4 single-knob calibration
    ///   loop proved ceilinged: 0 FP on S5 required OSD_CORR_THRESHOLD &gt;= 0.40, which
    ///   conflicts with S7 co-channel decode (needs &lt;= 0.35).  The nhard discriminant is
    ///   orthogonal to corr/norm (magnitude-independent) and mirrors WSJT-X's nharderrors
    ///   metric (osd174_91.f90).  Genuine decodes are Hamming-close to the channel hard
    ///   decisions regardless of SNR; noise CRC-14 coincidences cluster near 87 (= 174/2).
    ///   OSD_CORR_THRESHOLD reverted to 0.10 (nhard carries noise rejection).
    ///   OSD_NHARD_MAX = 60 (calibrated against S5 noise and S7 genuine histograms).
    ///   Text-layer Rules A/B/C added to IsPlausibleMessage: single-token reject (Rule A);
    ///   5+-token reject (Rule B); &quot;CQ &lt;hash&gt;&quot; 2-token reject (Rule C).
    ///   NFR-021: real callsigns replaced with Q-prefix in D009FpFilterTests.cs.
    ///   No ABI change; struct layout unchanged (48 bytes).
    /// 20260029 (fix-d009-k10): K_MIN_SCORE_PASS2 raised 1 → 10.
    ///   Pass-1 sweep (diag-pass1-sweep-2026-06-21) selected K=10 as the operating
    ///   point: S5 FP rate cut 94% (0.675 → 0.042 FP/slot); S7 co-channel recovery
    ///   improves +8.5 pp on the hard P0–P2 subset vs K=1 baseline.  All other
    ///   shim-20260028 gate values unchanged: OSD_NHARD_MAX=60, OSD_CORR_THRESHOLD=0.10,
    ///   text Rules A/B/C intact.  No ABI change; struct layout unchanged (48 bytes).
    /// 20260030 (decoder-settings-page): runtime-configurable OSD gate parameters via
    ///   <see cref="SetDecodeParams"/>.  K_MIN_SCORE_PASS2 promoted from compile-time
    ///   <c>#define</c> to module-level variable <c>s_k_min_score_pass2</c> (default 10).
    ///   OSD_CORR_THRESHOLD and OSD_NHARD_MAX in decode.c replaced by extern globals owned
    ///   by ft8_shim.c (defaults 0.10f, 60).  No change to decode logic, ABI, struct layout
    ///   (48 bytes), or existing entry points.  Default values identical to shim 20260029.
    /// 20260031 (f-001-hashed-callsign-resolution): the native callsign hash table used by
    ///   <see cref="DecodeAll"/> is now a process-global static (g_session_hash_table)
    ///   instead of a per-call stack-local one, so a Type 4 message's nonstandard callsign,
    ///   once decoded, resolves correctly when referenced by 22-bit hash in a Type 1/2/3
    ///   message in a later decode cycle. No change to this managed layer, ABI, or struct
    ///   layout (48 bytes) — <see cref="ExpectedShimVersion"/> is bumped purely so the
    ///   startup ABI check catches a stale (pre-fix) native binary.
    /// 20260032 (f-005-hash-table-saturation-diagnostic): adds one exported read-only getter,
    ///   <c>ft8_get_hash_table_reject_count</c> (surfaced here as <see cref="GetHashTableRejectCount"/>),
    ///   returning the existing process-global reject-when-full counter added at 20260031.
    ///   Observability-only: no change to decode/resolution behaviour, the 256-slot capacity,
    ///   or struct layout (48 bytes).  The bump ensures the startup ABI check rejects a native
    ///   binary too old to export the new symbol.
    /// 20260033 (fix-d012-hash-table-add-overcounting): native <c>hash_table_add</c> no longer
    ///   increments the reject counter for re-announcements of callsigns already present in the
    ///   table once it is full — the full-table guard now runs after the already-known check,
    ///   not before. Fixes D-012 (a real 9.5h corpus replay showed a reject-count delta of
    ///   73,627 against only 42,429 total decodes, an arithmetic impossibility). No change to
    ///   this managed layer, ABI, or struct layout (48 bytes) — the bump exists purely so the
    ///   startup ABI check catches a stale (pre-fix) native binary whose reject count cannot be
    ///   trusted once the hash table saturates.
    /// 20260038 (g2-hash-table-sizing-and-candidate-passband): two native constant changes
    ///   shipped under one version bump. (a) the native callsign hash table's
    ///   <c>HASH_TABLE_SIZE</c> goes 256 to 4096. The table keys on a 10-bit bucket (1024
    ///   distinct values) placed on first probe at <c>(h10 * 23) % HASH_TABLE_SIZE</c>, which
    ///   is injective up to N = 1024, so the previous 256 collided 4:1 by construction before
    ///   the table was ever full. This buys message TEXT only — fewer <c>&lt;...&gt;</c>
    ///   placeholders where a resolvable callsign exists — and cannot change the decode count,
    ///   because a hashed callsign's resolution failure never suppresses a decode.
    ///   (b) this entry originally claimed the decode candidate passband widened from
    ///   [200, 3000) Hz to [140, 3030) Hz, covering 99.90% of the pooled three-corpus
    ///   reference decode-frequency distribution. <b>CORRECTED 2026-09-14: that claim was
    ///   false.</b> The native shim's actual compiled constants never changed at this bump —
    ///   <c>ft8_shim.c</c> still read <c>.f_min = 200.0f, .f_max = 3000.0f</c> at both call
    ///   sites (<c>ft8_shim.c:1472,1872</c>) right up until shim 20260051 (passband-140-ship,
    ///   see below), the first bump that actually ships a passband edit — and it ships
    ///   [140, 3075) Hz, not the [140, 3030) Hz claimed here. Found false on <c>main</c> by the
    ///   Architect drafting the 20260051 pre-registration and independently confirmed by QA,
    ///   both before any build. Item (a) is unaffected by this correction. Neither item changes
    ///   this managed layer, the ABI, or struct layout (48 bytes) — the bump exists so the
    ///   startup ABI check catches a stale (pre-G2) native binary. 20260034-20260037 are
    ///   unavailable and 20260039-20260041 are reserved for the R0/R1/R2 programme, hence a
    ///   single bump.
    /// 20260051 (passband-140-ship): the change 20260038 claimed above but never shipped, now
    ///   actually shipped, at the corrected width. The native <c>ft8_decode_all</c>/
    ///   <c>ft8_extract_llrs_at</c> <c>monitor_config_t</c> candidate passband widens from
    ///   [200, 3000) Hz to [140, 3075) Hz at both call sites (<c>ft8_shim.c:1472,1872</c>) —
    ///   not the [140, 3030) Hz 20260038 claimed. <c>f_max = 3075</c>, not <c>3030</c>: a
    ///   candidate needs all 8 tones in the waterfall (<c>decode.c:292</c>), so the true top
    ///   base tone the old <c>f_max = 3000</c> already capped at was
    ///   <c>(481-8)*6.25+3.125 = 2959.4</c> Hz — 3000 silently discarded the same 8-tone span
    ///   at the top edge this bump recovers at the bottom. 3075 restores <c>79ea12af</c>'s
    ///   original stated intent (cover REF base tones to 3030 Hz) with that 8-tone span added
    ///   back. Measured: <c>qa/rr-study/2026-09-14-1707-qa-to-architect-passband-140-result.md</c>
    ///   — D(C2) = +1.41pp CI [+0.42,+2.78]pp, D_in(C2) ≈ 0, D(C1') = +0.60pp same sign, both
    ///   cluster schemes, N_BOOT = 2000; the Architect independently re-derived every figure,
    ///   no corrections owed. Recovers real signal WSJT-X already confirms, measured on 20m
    ///   live traffic on this station's own binary and corpus; not independently validated on
    ///   any other band, against any reference other than WSJT-X, or under nhard=60. No ABI or
    ///   struct layout change (48 bytes); no new exported entry points. The bump exists purely
    ///   so the startup ABI check catches a stale (pre-passband-140) native binary.
    /// 20260039 (r0-reproducible-native-build): provenance/reproducibility marker only — no
    ///   ABI, struct layout (48 bytes), or decode-behaviour change. All eleven linked
    ///   translation units now compile from a vendored, version-controlled source tree
    ///   (<c>native/ft8_lib_vendor/</c>) instead of linking nine pre-built, untracked
    ///   <c>.obj</c> files of unknown provenance. Verified byte-identical decode output
    ///   against the previously-shipped 20260038 binary over 250 contiguous cycles (AC-1),
    ///   and byte-identical decode output between two independent clean builds (AC-2). The
    ///   bump exists so the startup ABI check catches a native binary built by the old,
    ///   unreproducible object-linking process. See <c>ft8_shim.h</c>'s matching changelog
    ///   entry for the one genuine finding this rebuild surfaced and fixed (a build-side-only
    ///   compat header restoring the D-006 stpcpy pointer-truncation fix at the source level).
    ///   r0-review-followup, folded into this same 20260039 per the Captain's ruling (this
    ///   build was not yet pushed or merged): silenced <c>monitor.c</c>'s dormant
    ///   <c>LOG_LEVEL LOG_INFO</c>, which R0 made fire for the first time — four lines per
    ///   decode call into the daemon's structured stderr log channel, forever, on a 24/7
    ///   daemon. Re-verified AC-1/AC-2 (zero decode-output differences); DLL SHA256
    ///   <c>897f81dda95b83b24156a905b3aeec4a1cb98c64e5243564e6d0eb6b60643cb3</c>. See
    ///   <c>ft8_shim.h</c>'s matching entry for full detail.
    /// 20260040 (r1-sync-refiner-instrument-validation): adds <c>ft8_refine_candidate</c>
    ///   (surfaced here as <see cref="RefineCandidate"/>) — a new DIAGNOSTIC-ONLY export
    ///   implementing a per-candidate coherent sync-refinement stage (downconvert to complex
    ///   baseband with phase retained, coherent Costas correlation, two-dimensional coarse/
    ///   fine search), implemented in the new <c>native/ft8_lib_vendor/refine/sync_refiner.c</c>
    ///   (OpenWSFZ-original, clean-room — no WSJT-X source was consulted). No production call
    ///   site: unreachable from <see cref="DecodeAll"/> or any other production entry point;
    ///   callable only from the validation harness and test code this change adds.
    ///   <see cref="DecodeAll"/>, <see cref="GetLastPassCounts"/>, and
    ///   <see cref="SetDecodeParams"/> all remain byte-for-byte unchanged. No struct layout
    ///   change (<see cref="Ft8NativeResult"/> stays 48 bytes) — the bump exists purely so the
    ///   startup ABI check catches a binary built without the new export.
    /// 20260041 (r1b-sync-refiner-instrument-correction): <see cref="RefineCandidate"/> gains
    ///   two new output values — <c>CoarseDtSamp</c> (Stage A+B's own coarse-time selection,
    ///   @200 Hz, range [-12, 12]) and <c>FineDtSamp</c> (Stage C's own fine-time selection,
    ///   @2000 Hz, range [-20, 20]) — exposing the (coarse, fine) decomposition that
    ///   previously left the native shim only as the summed <c>DeltaTimeS</c>. Pure
    ///   instrumentation of the existing search in
    ///   <c>native/ft8_lib_vendor/refine/sync_refiner.c</c>: no algorithm change, and the
    ///   three pre-existing outputs (<c>DeltaFreqHz</c>, <c>DeltaTimeS</c>, <c>SyncScore</c>)
    ///   remain byte-for-byte identical to the 20260040 build. <see cref="DecodeAll"/>,
    ///   <see cref="GetLastPassCounts"/>, and <see cref="SetDecodeParams"/> are unaffected.
    ///   No struct layout change (<see cref="Ft8NativeResult"/> stays 48 bytes) — the bump
    ///   exists purely so the startup ABI check catches a binary built without the two new
    ///   out-parameters.
    /// 20260042 (n1-extract-llrs-at-position): adds <c>ft8_extract_llrs_at</c> — a new
    ///   DIAGNOSTIC-ONLY native export that runs the existing, unmodified
    ///   <c>ft8_extract_likelihood()</c> extraction path at a caller-supplied
    ///   <c>(freq_hz, time_offset_s)</c> position instead of one <c>ftx_find_candidates()</c>
    ///   already located, snapped to the same <c>K_FREQ_OSR</c>/<c>K_TIME_OSR</c> lattice every
    ///   existing candidate already lives on. Returns raw, pre-normalisation LLRs
    ///   (<c>ftx_normalize_logl</c> is deliberately not applied). No production call site:
    ///   reachable only from test code and QA harnesses invoking it directly (e.g. Python
    ///   <c>ctypes</c>) — deliberately NOT wired into this managed
    ///   <see cref="Ft8LibInterop"/>/<c>IFt8NativeInterop</c> surface (design.md D5 of the
    ///   n1-extract-llrs-at-position change: no managed consumer exists or is proposed).
    ///   <see cref="DecodeAll"/>, <see cref="GetLastPassCounts"/>, <see cref="SetDecodeParams"/>,
    ///   and <see cref="RefineCandidate"/> all remain byte-for-byte unchanged. No struct layout
    ///   change (<see cref="Ft8NativeResult"/> stays 48 bytes) — the bump exists purely so the
    ///   startup ABI check catches a binary built without the new export.
    /// 20260043 (r2-coherent-llr-instrument, Route B2 Phase 1): adds
    ///   <c>ft8_coherent_llr_at</c> (surfaced here as <see cref="CoherentLlrAt"/>) — a new
    ///   DIAGNOSTIC-ONLY export forming 174 coherent per-bit LLRs at a candidate's
    ///   EXISTING, UNREFINED grid position (design.md D1: NEVER calls
    ///   <c>ft8_refine_candidate</c>/<see cref="RefineCandidate"/> internally — Route B2's
    ///   limb 1, candidate position refinement, is dead three times over, so limb 2
    ///   (coherent multi-symbol LLR formation) is tested in isolation). Same physical-unit
    ///   position convention as <c>ft8_extract_llrs_at</c> (<c>freq_hz</c>,
    ///   <c>time_offset_s</c>) so the Phase 1 gate harness satisfies the candidate-identity
    ///   requirement by calling both with the identical two values. Implemented in the new
    ///   <c>native/ft8_lib_vendor/refine/coherent_llr.c</c> (OpenWSFZ-original,
    ///   clean-room — no WSJT-X source was consulted); reuses
    ///   <c>sync_refiner.c</c>'s own downconversion via the new
    ///   <c>native/ft8_lib_vendor/refine/refine_common.h</c> (a linkage-only change to
    ///   <c>sync_refiner.c</c> — two functions lost their <c>static</c> qualifier, no
    ///   algorithm/logic change). No production call site: reachable only from test code
    ///   and the Phase 1 gate harness this change's own <c>tasks.md</c> §4.3 will build.
    ///   <see cref="DecodeAll"/>, <see cref="GetLastPassCounts"/>,
    ///   <see cref="SetDecodeParams"/>, and <see cref="RefineCandidate"/> all remain
    ///   byte-for-byte unchanged — <c>decode.c</c> has ZERO edits from this change. No
    ///   struct layout change (<see cref="Ft8NativeResult"/> stays 48 bytes) — the bump
    ///   exists purely so the startup ABI check catches a binary built without the new
    ///   export. UNVALIDATED: a new correlator with no prior measurement — Phase 1's own
    ///   ROW 0c (a mandatory two-sided sign unit test, run once by the gate harness) is
    ///   the guard against a sign or bit-attribution defect.
    /// </summary>
    /// <remarks>
    /// r2-coherent-llr-instrument Phase B + Amendment 1 (shim 20260044, task 10.1): B1/B2
    /// correct <see cref="CoherentLlrAt"/>'s underlying native values in place (origin
    /// unit-conversion, cross-window fusion normalisation) -- no signature change, no new
    /// export for either. Amendment 1's B4 adds a wholly new diagnostic-only native
    /// export, <c>ft8_ldpc_decode_llrs</c> -- no C# <see cref="IFt8NativeInterop"/>
    /// binding is added for it (design.md D10): the consumer is a Python QA harness and
    /// native/Python smoke tests, not managed code. The bump exists purely so this ABI
    /// self-test catches a binary built without B4's new export or B1/B2's fix --
    /// <see cref="DecodeAll"/>, <see cref="GetLastPassCounts"/>,
    /// <see cref="SetDecodeParams"/>, <see cref="RefineCandidate"/> and
    /// <see cref="CoherentLlrAt"/>'s own signature all remain byte-for-byte unchanged. No
    /// struct layout change (<see cref="Ft8NativeResult"/> stays 48 bytes).
    /// </remarks>
    /// <remarks>
    /// Amendment 2 (corrected by Amendment 3), shim 20260045, task 16.1: two changes in
    /// one rebuild. (1) Widens the degenerate-variance guard inside <c>decode.c</c>'s
    /// <c>ftx_ldpc_decode_llrs</c> (added by B4) from exact-equality <c>variance ==
    /// 0.0f</c> to <c>!(variance &gt; 0.0f)</c>, matching <c>coh_window_scale</c>'s own
    /// guard -- catches a float-cancellation negative variance the exact-equality check
    /// would miss (B4-d re-run confirms: still negative rc, no crash, no NaN). This
    /// export has no C# binding and the guard is provably off the production decode
    /// path (<c>ftx_ldpc_decode_llrs</c> is called only from the diagnostic export,
    /// never from <see cref="DecodeAll"/>'s own native path). (2) Adds
    /// <see cref="GetLastSnrTerms"/> -- a new diagnostic-only TLS getter exposing the two
    /// terms (<c>signal_db</c>, <c>local_noise_db</c>) of the per-signal SNR formula for
    /// every decode from the most recent <see cref="DecodeAll"/> call, index-aligned with
    /// its results. Read-only: no control-flow, ordering, or value change to any existing
    /// decode-path computation. <see cref="DecodeAll"/>, <see cref="GetLastPassCounts"/>,
    /// <see cref="SetDecodeParams"/>, <see cref="RefineCandidate"/>, and
    /// <see cref="CoherentLlrAt"/> all remain byte-for-byte unchanged in ABI. No struct
    /// layout change (<see cref="Ft8NativeResult"/> stays 48 bytes).
    /// </remarks>
    /// <remarks>
    /// fix-negative-time-offset-snr-collapse, shim 20260046: corrects a defect in
    /// <see cref="DecodeAll"/>'s underlying native <c>signal_db</c> loop (the SNR
    /// formula's numerator). For any candidate whose sync position precedes the decode
    /// window (<c>time_offset &lt; 0</c>, an ordinary outcome of the native candidate
    /// search's <c>-10..+19</c> range), the per-block symbol index used to read the
    /// candidate's own re-encoded tones was derived from <c>time_offset</c> clamped to a
    /// non-negative floor instead of the true, unclamped value -- silently re-anchoring
    /// every averaged sample to the wrong tone bin and under-reporting SNR by roughly
    /// 15-20 dB. Fix: the symbol index (and the loop's own upper bound, narrowed to
    /// match) is now derived from the unclamped <c>time_offset</c>, matching the vendored
    /// decoder's own out-of-range convention (skip, never re-anchor). Confirmed
    /// mechanically: <c>qa/rr-study/2026-08-22-1454-qa-to-architect-b-dt-c3-results.md</c>
    /// (a 17.4 dB step co-located exactly with the sign change). No change to
    /// <see cref="DecodeAll"/>'s signature or any other exported entry point's ABI. No
    /// struct layout change (<see cref="Ft8NativeResult"/> stays 48 bytes). No new export.
    /// </remarks>
    /// <remarks>
    /// f001-sup-b-instrumented-suppression-sizing, shim 20260047: adds three new
    /// exported read-only getters -- <see cref="GetH12DisplayingCount"/>,
    /// <see cref="GetH12AmbiguousCount"/>, <see cref="GetH12DivergentCount"/> --
    /// counting how many EMITTED decodes resolved via the 12-bit nonstandard-callsign
    /// hash path, how many of those hit an ambiguous (&gt;=2-entry) probe chain, and
    /// how many of THOSE had their most-recently-announced match differ from the
    /// first (displayed) one. MEASURE-ONLY: <see cref="DecodeAll"/>'s hash-table
    /// lookup return value and the callsign it writes are byte-for-byte unchanged;
    /// the new counting walk is a separate, read-only native function. No struct
    /// layout change visible across the ABI boundary (the native-only
    /// <c>announce_stamp</c> field is never marshalled to C#). No change to the
    /// 4096-slot capacity or eviction policy.
    /// </remarks>
    /// <remarks>
    /// f001-sup-b-amendment-2-cluster-instrumentation, shim 20260048: adds one new exported
    /// read-only getter, <c>ft8_get_h12_by_code</c>, returning a 4096-row per-code breakdown of
    /// the three shim-20260047 scalars. This binding is DELIBERATE: <c>ft8_get_h12_by_code</c>
    /// is NOT added to <see cref="IFt8NativeInterop"/>, has no <c>DllImport</c> here, and no C#
    /// caller anywhere. The reading that needs it (spec Sec.6.2's clustered bootstrap) is
    /// produced by the Python/ctypes replay harness driving the native DLL directly, the same
    /// route the three 20260047 scalars already use for that purpose — a 4096-row table has no
    /// place in an FR-019 log line, which is the only thing the managed counters serve. This
    /// bump exists solely as the ABI self-test: <see cref="ExpectedShimVersion"/> must track
    /// <c>FT8_SHIM_VERSION</c> on every native change regardless of whether the new export gets
    /// a managed binding, per the pattern every prior entry in this file follows.
    /// </remarks>
    /// <remarks>
    /// f001-h12-unique-match-suppression, shim 20260049: implements the Option A decision — a
    /// 12-bit callsign-hash lookup whose probe chain holds ≥2 matching entries now renders the
    /// existing "&lt;...&gt;" placeholder instead of a (possibly wrong) name. UNLIKE every prior
    /// entry in this changelog, this bump changes decode OUTPUT, not just diagnostics. Adds one
    /// new exported read-only getter, <see cref="GetH12SuppressedCount"/>, bound below.
    /// </remarks>
    /// <remarks>
    /// f001-l3-unresolved-by-code-export, shim 20260050: MEASURE-ONLY, like 20260047/20260048 —
    /// changes no decode output. Adds one new native export,
    /// <c>ft8_get_h12_unresolved_by_code</c>, the complement of <c>ft8_get_h12_by_code</c>
    /// (20260048): a complete 4096-row per-code breakdown of 12-bit hash-path lookups that found
    /// NO matching table entry at all. Like <c>ft8_get_h12_by_code</c>, this export gets
    /// deliberately NO managed binding here (design.md Decision D2, mirroring
    /// f001-sup-b-instrumented-suppression-sizing Decision D5) — its only caller is QA's own
    /// Python/ctypes replay harness, driving the native library directly. This bump exists
    /// solely as the ABI self-test: <see cref="ExpectedShimVersion"/> must track
    /// <c>FT8_SHIM_VERSION</c> on every native change regardless of whether the new export gets
    /// a managed binding, per the pattern every prior entry in this file follows.
    /// </remarks>
    /// <remarks>
    /// decode-early-batch-panel (#122 step 4, phase 4a), shim 20260058: adds three exports,
    /// <c>ft8_hash_state_size</c>, <c>ft8_hash_state_save</c> and <c>ft8_hash_state_restore</c>
    /// (bound as <see cref="HashStateSize"/>, <see cref="HashStateSave"/>, <see cref="HashStateRestore"/>), which copy
    /// the whole process-global decode state to and from a caller-supplied buffer. Used only by the early decode
    /// (<c>Ft8Decoder.DecodeEarlyAsync</c>) so that it leaves nothing behind that could change the final decode of the
    /// same window. Changes NO decode output and no existing export.
    /// </remarks>
    /// <remarks>
    /// osd-sign-fix (#215), shim 20260060: <c>osd_decode</c> read positive = bit 0 while the extractor and BP produce
    /// positive = bit 1; the LLRs are now negated in place before OSD and its acceptance gate (which read the same array).
    /// Adds <c>ft8_set_osd_sign_fix</c> / <c>ft8_get_osd_sign_fix</c> (bound as <see cref="SetOsdSignFix"/> / <see cref="GetOsdSignFix"/>).
    /// </remarks>
    /// <remarks>
    /// sub-feas-speed-redesign Stage B item B2, shim 20260059: a pruned frequency search inside the native fit
    /// (<c>subfeas_fit.c</c>'s <c>freq_search</c>). Numerics-changing (accepted by E2 and E3, not by bit-identity); no new or
    /// changed export, so this binding file changes only the expected version.
    /// </remarks>
    /// <remarks>
    /// sub-feas-stage-b B2 merged with main (origin/main 76aa48cd, shim 20260060; B2 branch aab18b75, shim 20260059), shim 20260062:
    /// brings the pruned frequency search onto the 20260060 line. No new or changed export and no ABI change, so this binding
    /// file changes only the expected version. 20260061 is held by <c>decoding_improvement</c>.
    /// </remarks>
    /// <remarks>
    /// COH-FALLBACK (A' step 3) Stage 1, shim 20260066: two new DIAGNOSTIC-ONLY exports (<c>ft8_coherent_fallback_at</c>,
    /// <c>ft8_coherent_fallback_cycle</c>) and a thread-local retention of the last decode's candidate list. No managed binding
    /// yet (Stage 2 wires the product), no existing export or struct changes.
    /// </remarks>
    /// <remarks>
    /// COH-FALLBACK Stage 1 Amendment 3, shim 20260067: the diagnostic cycle export defaults to the output-first order and its
    /// stats/row structs grew. Still no managed binding and no change to any existing export or struct.
    /// </remarks>
    /// <remarks>
    /// COH-FALLBACK Stage 2, shim 20260068: three new exports bound below (<c>ft8_coherent_fallback_snapshot_size</c>, <c>_snapshot</c>,
    /// <c>_run</c>, <c>_unpack</c>) and a new coherent-SNR function in the fallback core; no existing export or struct changes.
    /// </remarks>
    /// <remarks>
    /// COH-FALLBACK step 4, shim 20260069: four new exports bound below (<c>ft8_coherent_fallback_plan</c>, <c>_ctx_new</c>, <c>_ctx_free</c>,
    /// <c>_process</c>) for the parallel cycle; no existing export or struct changes.
    /// </remarks>
    /// <remarks>
    /// COH-MULTISET Stage 1, shim 20260071: two new DIAGNOSTIC exports bound below (<c>ft8_coherent_fallback_sets_at</c>,
    /// <c>ft8_coherent_fallback_set_groups</c>) with the new structs <c>FT8CohSetOutcome</c> and <c>FT8CohSetsResult</c>; nothing in the
    /// decode path calls them, no existing export or struct changes.
    /// </remarks>
    private const int ExpectedShimVersion = 20260084;

    /// <summary>
    /// The native shim's actual loaded ABI version, as read once by the startup ABI
    /// self-test in <see cref="LoadAndVerify"/> (f-004-operator-visibility-improvements,
    /// design.md Decision 1). Always equal to <see cref="ExpectedShimVersion"/> once set —
    /// <see cref="LoadAndVerify"/> throws before returning if the two differ — but is
    /// retained separately (rather than just discarded after the comparison) so it can be
    /// read back out and surfaced on <c>GET /api/v1/status</c> for operator diagnosis.
    /// Reading <see cref="LoadedShimVersion"/> triggers the same lazy initialisation as any
    /// other public member of this class.
    /// </summary>
    private static int _loadedShimVersion;

    /// <summary>
    /// The native shim's actual loaded ABI version. Triggers lazy initialisation
    /// (native library load + ABI self-test) as a side effect if it has not already run.
    /// Stable for the remainder of the process lifetime once set.
    /// </summary>
    internal static int LoadedShimVersion
    {
        get
        {
            EnsureInitialized();
            return _loadedShimVersion;
        }
    }

    /// <summary>
    /// Maximum number of decoded messages per two-pass decode cycle.
    /// Sized to the two-pass output capacity: K_MAX_CANDIDATES (pass 0, 140)
    /// + K_MAX_CANDIDATES_PASS2 (pass 1, 200) = 340.
    /// The <c>results[..count]</c> slice in <see cref="DecodeAll"/> returns only the
    /// populated portion.
    /// </summary>
    private const int MaxResults = 340;  // 140 + 200 (two-pass capacity)

    /// <summary>
    /// Number of decode passes executed by the native shim per cycle.
    /// Mirrors <c>K_MAX_PASSES</c> in <c>ft8_shim.c</c>; both are owned here
    /// so callers do not need to hard-code the pass count separately.
    /// Pass 0: full waterfall (unchanged).
    /// Pass 1: spectrogram-suppressed — for each pass-0 decoded signal the shim
    ///   attenuates that signal's energy in the waterfall using soft SNR-scaled tile
    ///   suppression (<c>suppress_candidate_tiles</c>) before re-running candidate
    ///   search and decode (shim 20260010, H4: ramp [−5, +15]; 25% suppression at 0 dB).
    /// </summary>
    internal const int MaxDecodePasses = 2;

    /// <summary>
    /// Number of tone indices produced by <see cref="EncodeMessage"/> / the native
    /// <c>ft8_encode_message</c> function (fixed by the FT8 specification: 79 symbols).
    /// </summary>
    public const int EncodedToneCount = 79;

    private static readonly object _initLock = new();
    private static volatile bool _initialized;
    // Resolver registration is a one-shot per-assembly operation.  Tracked
    // separately so that a failed verification attempt does not prevent the
    // resolver from being usable on the next retry (SetDllImportResolver throws
    // InvalidOperationException if called a second time on the same assembly).
    private static bool _resolverRegistered;

    // ── P/Invoke declarations ────────────────────────────────────────────

    /// <summary>
    /// ABI sentinel. Returns <see cref="ExpectedShimVersion"/> if the loaded DLL
    /// was compiled from the expected shim source.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_lib_version_check", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeVersionCheck();

    /// <summary>
    /// Decode all FT8 signals in a 15-second PCM buffer.
    /// </summary>
    /// <param name="pcm">Float32 samples, 12 kHz mono, normalised to [-1, 1].</param>
    /// <param name="pcmLen">Must be 180 000.</param>
    /// <param name="results">Caller-allocated output buffer.</param>
    /// <param name="maxResults">Size of the <paramref name="results"/> buffer.</param>
    /// <returns>
    /// Number of unique messages written (0..maxResults), or -1 if
    /// <paramref name="pcmLen"/> ≠ 180 000, or -2 if an access violation
    /// was caught by the native SEH wrapper (MSVC / Windows only).
    /// The public <see cref="DecodeAll"/> method translates -2 into
    /// <see cref="NativeAccessViolationException"/>.
    /// </returns>
    [DllImport("libft8.dll", EntryPoint = "ft8_decode_all", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeDecodeAll(
        [In] float[]            pcm,
        int                     pcmLen,
        [Out] Ft8NativeResultWire[] results,
        int                     maxResults);

    /// <summary>
    /// DR-2 step 2a (shim 20260073): the lean engine's one native call per cycle (<c>native/ftz_decoder/ftz_decoder.h</c>). Returns the number of
    /// results (&gt;= 0) or a negative error code; the call never raises, and the statistics (also on an error) say how many results are valid.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ftz_decode_cycle", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzDecodeCycle(
        [In] float[]            pcm,
        int                     pcmLen,
        ref FtzParamsWire       parameters,
        [Out] Ft8NativeResultWire[] results,
        int                     maxResults,
        [Out] byte[]            tiers,
        [Out] byte[]            rounds,
        ref FtzStatsWire        stats);

    /// <summary>DR-2 step 2a: stops and frees the lean engine's worker pool (the next <c>ftz_decode_cycle</c> re-creates it).</summary>
    [DllImport("libft8.dll", EntryPoint = "ftz_shutdown", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeFtzShutdown();

    /// <summary>
    /// cq-ap (shim 20260072): sets the per-thread CQ a-priori flag of the next <see cref="NativeDecodeAll"/> calls on this thread.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_set_cq_ap", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetCqAp(int enabled);

    /// <summary>cq-ap: apKind (0 none, 1 cq) of each decode of the most recent <see cref="NativeDecodeAll"/> on this thread, index-aligned with its results.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_ap_kinds", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastApKinds([Out] byte[] kinds, int capacity);

    /// <summary>cq-ap: CQ-AP attempts, decodes and OSD entries of the most recent <see cref="NativeDecodeAll"/> on this thread.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_cq_ap_stats", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeGetLastCqApStats(out int attempts, out int decodes, out int osdEntries);

    /// <summary>cq-ap (test export): the CQ-AP forcing pattern, 174 bytes (0 = not forced, 1 = forced to bit 0, 2 = forced to bit 1); returns the forced count or -1.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_cq_ap_pattern", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCqApPattern([Out] byte[] force174);

    /// <summary>cq-ap (test export): the CQ-AP core on a raw 174-LLR vector.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_cq_ap_probe_llrs", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCqApProbeLlrs(
        [In] float[]  rawLlr174,
        int           maxIters,
        int           allowOsd,
        int           flipSign,
        [Out] float[] outFinalLlr174,
        [Out] byte[]  outA91,
        out int       outLdpcErrors);

    /// <summary>QSO-AP (test export): the force pattern of a MyCall / HisCall pair (Pack28's four bytes each).</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_qso_ap_pattern", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeQsoApPattern([In] byte[] mycall4, [In] byte[] hiscall4, [Out] byte[] force174);

    /// <summary>QSO-AP (test export): the QSO-AP core on a raw 174-LLR vector, then the consistency guard.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_qso_ap_probe_llrs", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeQsoApProbeLlrs(
        [In] float[] rawLlr174, [In] byte[] mycall4, [In] byte[] hiscall4, int maxIters,
        [Out] float[] outFinalLlr174, [Out] byte[] outA91, out int outLdpcErrors, out int outGuardOk);

    /// <summary>QSO-AP (test export): the consistency guard's predicate, pure.</summary>
    [DllImport("libft8.dll", EntryPoint = "ftz_qso_guard_ok", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeQsoGuardOk([In] byte[] payload10, [In] byte[] force174);

    /// <summary>
    /// Return per-pass new-decode counts from the most recent
    /// <see cref="NativeDecodeAll"/> call on this thread.
    /// </summary>
    /// <param name="counts">Caller-allocated output array.</param>
    /// <param name="capacity">Size of <paramref name="counts"/>.</param>
    /// <returns>Number of passes actually executed (≤ <paramref name="capacity"/>).</returns>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_pass_counts", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastPassCounts(
        [Out] int[] counts,
        int         capacity);

    /// <summary>
    /// Return per-pass candidate counts from the most recent
    /// <see cref="NativeDecodeAll"/> call on this thread.
    /// </summary>
    /// <param name="counts">Caller-allocated output array.</param>
    /// <param name="capacity">Size of <paramref name="counts"/>.</param>
    /// <returns>Number of passes actually executed (≤ <paramref name="capacity"/>).</returns>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_candidate_counts", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastCandidateCounts(
        [Out] int[] counts,
        int         capacity);

    /// <summary>
    /// Return per-pass LLR statistics (redesigned at shim 20260020):
    /// mean abs(LLR), pre-normalisation variance, and fail count for
    /// LDPC-failing candidates from the most recent <see cref="NativeDecodeAll"/>
    /// call on this thread.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_llr_stats",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastLlrStats(
        [Out] float[] outMeanAbs,
        [Out] float[] outPrenormVariance,
        [Out] int[]   outFailCount,
        int           capacity);

    /// <summary>
    /// Return the two terms of the per-signal SNR formula for every decode
    /// returned by the most recent <see cref="NativeDecodeAll"/> call on this
    /// thread (Amendment 2, corrected by Amendment 3, shim 20260045). See
    /// <c>ft8_shim.h</c>'s <c>ft8_get_last_snr_terms</c> doc comment for the
    /// full contract (NULL/both-NULL/negative-capacity handling, index
    /// alignment with <c>results[]</c>).
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_snr_terms",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastSnrTerms(
        [Out] float[] outSignalDb,
        [Out] float[] outLocalNoiseDb,
        int           capacity);

    /// <summary>
    /// Supply known AP bit constraints for the next decode cycle
    /// (H6 directed AP decode, shim 20260020).
    /// Bits are packed MSB-first; pass <paramref name="numMycallBits"/>==0 to disable.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_set_ap_bits",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetApBits(
        [In] byte[] mycallBits,   int numMycallBits,
        [In] byte[] hiscallBits,  int numHiscallBits);

    /// <summary>
    /// Update the three runtime-configurable OSD gate parameters
    /// (decoder-settings-page, shim 20260030).
    /// Values take effect on the next <see cref="NativeDecodeAll"/> call.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_set_decode_params",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetDecodeParams(
        int   kMinScorePass2,
        float osdCorrThreshold,
        int   osdNhardMax);

    /// <summary>osd-sign-fix (shim 20260060): set the OSD sign switch (1 = corrected, 0 = previous behaviour).</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_set_osd_sign_fix",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetOsdSignFix(int enabled);

    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_osd_diag",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetLastOsdDiag(
        int capacity,
        [Out] int[] nhard, [Out] float[] corrNorm, [Out] int[] depth, [Out] int[] batch,
        out int totalAccepts, [Out] int[] rejectNhard, [Out] int[] rejectCorr, int passCapacity);

    /// <summary>osd-sign-fix (shim 20260060): read the OSD sign switch.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_osd_sign_fix",
               CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetOsdSignFix();

    /// <summary>
    /// Return the compile-time <c>K_MAX_PASSES</c> constant from the native shim.
    /// Used at initialisation time to detect drift between the C and C# pass-count
    /// constants before any decode call is attempted.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_max_passes", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetMaxPasses();

    /// <summary>
    /// Return the histogram-median waterfall noise floor (dB) from the most recent
    /// <see cref="NativeDecodeAll"/> call on this thread.
    /// Value is <c>median_uint8 * 0.5f − 120.0f</c>, matching the noise_floor_db
    /// used in the SNR formula: <c>SNR = signal_db − noise_floor_db − 26</c>.
    /// Returns 0.0f if <see cref="NativeDecodeAll"/> has not yet been called on this thread.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_last_noise_floor_db", CallingConvention = CallingConvention.Cdecl)]
    private static extern float NativeGetLastNoiseFloorDb();

    /// <summary>
    /// Return the process-lifetime count of Type 4 callsign announcements discarded because
    /// the session-scoped hash table was already at its 4096-slot capacity
    /// (f-005-hash-table-saturation-diagnostic, shim 20260032; capacity raised from 256
    /// to 4096 at shim 20260038, g2-hash-table-sizing-and-candidate-passband).
    /// <para>
    /// Unlike the per-thread getters above, this reflects a <b>process-global</b> counter and
    /// may be read from any thread — including the daemon shutdown path — regardless of which
    /// thread last called <see cref="NativeDecodeAll"/>.  Read-only: reading never resets the
    /// counter or alters the hash table.  Returns 0 if the table has never reached capacity.
    /// </para>
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_hash_table_reject_count", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetHashTableRejectCount();

    /// <summary>
    /// SUP-B (shim 20260047): process-lifetime count of EMITTED decodes whose display
    /// resolved via the 12-bit nonstandard-callsign hash path. See
    /// <see cref="IFt8NativeInterop.GetH12DisplayingCount"/> for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_h12_displaying_count", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetH12DisplayingCount();

    /// <summary>
    /// SUP-B (shim 20260047): of <see cref="NativeGetH12DisplayingCount"/>, how many resolved
    /// against an ambiguous (≥2-entry) probe chain. See
    /// <see cref="IFt8NativeInterop.GetH12AmbiguousCount"/> for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_h12_ambiguous_count", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetH12AmbiguousCount();

    /// <summary>
    /// SUP-B (shim 20260047): of <see cref="NativeGetH12DisplayingCount"/>, how many had their
    /// most-recently-announced matching entry differ from the first (displayed) one. See
    /// <see cref="IFt8NativeInterop.GetH12DivergentCount"/> for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_h12_divergent_count", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetH12DivergentCount();

    /// <summary>
    /// f001-h12-unique-match-suppression (shim 20260049). See
    /// <see cref="IFt8NativeInterop.GetH12SuppressedCount"/> for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_get_h12_suppressed_count", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeGetH12SuppressedCount();

    /// <summary>
    /// Encode a text message to 79 tone indices via <c>ft8_encode_message</c> in the native shim.
    /// </summary>
    /// <param name="message">FT8 message text string.</param>
    /// <param name="tonesOut">Caller-allocated output buffer; must have length ≥ 79.</param>
    /// <param name="tonesCapacity">Length of <paramref name="tonesOut"/>; must be ≥ 79.</param>
    /// <returns>
    /// 79 on success; -1 if capacity &lt; 79; -2 if the message text could not be packed.
    /// </returns>
    [DllImport("libft8.dll", EntryPoint = "ft8_encode_message", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeEncodeMessage(
        [MarshalAs(UnmanagedType.LPStr)] string message,
        [Out] byte[] tonesOut,
        int          tonesCapacity);

    /// <summary>
    /// Diagnostic-only per-candidate coherent sync refinement
    /// (r1-sync-refiner-instrument-validation, shim 20260040; extended with the
    /// coarse/fine time-search decomposition at r1b-sync-refiner-instrument-correction,
    /// shim 20260041). See <c>ft8_shim.h</c>'s <c>ft8_refine_candidate</c> doc comment
    /// for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_refine_candidate", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeRefineCandidate(
        [In] float[] pcm, int pcmLen,
        int           coarseFreqHz, float coarseTimeOffsetS,
        out float     outDeltaFreqHz,
        out float     outDeltaTimeS,
        out float     outSyncScore,
        out int       outCoarseDtSamp,
        out int       outFineDtSamp);

    /// <summary>
    /// Diagnostic-only per-candidate coherent multi-symbol LLR formation
    /// (r2-coherent-llr-instrument, Route B2 Phase 1, shim 20260043). See
    /// <c>ft8_shim.h</c>'s <c>ft8_coherent_llr_at</c> doc comment for the full contract.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_llr_at", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCoherentLlrAt(
        [In] float[] pcm, int pcmLen,
        float         freqHz, float timeOffsetS,
        [Out] float[] outLog174);

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055). See <c>ft8_shim.h</c>'s
    /// <c>ft8_subfeas_compute_analytic</c> doc comment for the full contract. No
    /// production call site yet at this shim version.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_compute_analytic", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeSubfeasComputeAnalytic(
        [In] float[]  pcm,
        [Out] float[] outRe,
        [Out] float[] outIm);

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055). See <c>ft8_shim.h</c>'s
    /// <c>ft8_subfeas_fit_signal</c> doc comment for the full contract. No
    /// production call site yet at this shim version.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_fit_signal", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeSubfeasFitSignal(
        [In] float[]   xARe,
        [In] float[]   xAIm,
        [In] byte[]    tones,
        float          decodedDtS,
        float          decodedFreqHz,
        [Out] float[]  outShat,
        IntPtr         cancelFlag);

    /// <summary>
    /// sub-feas-speed-redesign A3 (shim 20260056): bound and (re)open the native fit-workspace pool.
    /// See <c>ft8_shim.h</c>'s <c>ft8_subfeas_pool_configure</c>.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_pool_configure", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSubfeasPoolConfigure(int bound);

    /// <summary>sub-feas-speed-redesign A3: free the native fit-workspace pool (leased workspaces are freed as they return).</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_pool_shutdown", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSubfeasPoolShutdown();

    /// <summary>sub-feas-speed-redesign A3: pool counters; <c>out</c> receives <see cref="SubfeasPoolStatsLength"/> ints.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_pool_get_stats", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSubfeasPoolGetStats([Out] int[] stats);

    /// <summary>
    /// sub-feas-speed-redesign M2 (shim 20260056): per-thread switch for the LDPC-failure LLR-statistics
    /// accumulation. See <c>ft8_shim.h</c>'s <c>ft8_set_diagnostics_enabled</c>.
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_set_diagnostics_enabled", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSetDiagnosticsEnabled(int enabled);

    // ── COH-FALLBACK Stage 2 (shim 20260068) ─────────────────────────────────────────────────────────────

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_snapshot_size", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackSnapshotSize();

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_snapshot", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackSnapshot([Out] byte[] buf, int cap);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_run", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackRun(
        [In] float[] pcm, int pcmLen, [In] byte[] snapshot, int snapshotLen, int flags, double budgetMs,
        IntPtr cancel, out CohFallbackStatsNative stats, [Out] CohFallbackOutNative[] rows, int rowsCap);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_unpack", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackUnpack([In] byte[] payload, [Out] byte[] textOut, int cap);

    // ── COH-FALLBACK step 4 (shim 20260069) ──────────────────────────────────────────────────────────────

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_plan", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackPlan(
        [In] byte[] snapshot, int snapshotLen, [Out] int[] candIndex, [Out] CohFallbackOutNative[] rows, int cap, out CohFallbackStatsNative stats);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_ctx_new", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr NativeCohFallbackCtxNew();

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_ctx_free", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeCohFallbackCtxFree(IntPtr ctx);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_ctx_set_flags", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackCtxSetFlags(IntPtr ctx, int flags);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_process", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackProcess(
        IntPtr ctx, [In] float[] pcm, int pcmLen, [In] byte[] snapshot, int snapshotLen, int candIndex,
        out CohFallbackOutNative row, ref CohFallbackStatsNative acc);

    // ── COH-MULTISET Stage 1 (shim 20260071): the diagnostic export ──────────────────────────────────────

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_sets_at", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackSetsAt(
        [In] float[] pcm, int pcmLen, double freqHz, double timeOffsetS, int flags, out CohSetsResultNative res, [Out] double[]? outRaw);

    [DllImport("libft8.dll", EntryPoint = "ft8_coherent_fallback_set_groups", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeCohFallbackSetGroups(int groupSize, [Out] int[] firstK, [Out] int[] nSyms, int cap);

    /// <summary>decode-early-batch-panel (shim 20260058): bytes the caller must supply to <see cref="NativeHashStateSave"/>.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_hash_state_size", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeHashStateSize();

    /// <summary>decode-early-batch-panel (shim 20260058): copy the process-global decode state into <paramref name="buf"/>.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_hash_state_save", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeHashStateSave([Out] byte[] buf, int cap);

    /// <summary>decode-early-batch-panel (shim 20260058): put a saved image back.</summary>
    [DllImport("libft8.dll", EntryPoint = "ft8_hash_state_restore", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeHashStateRestore([In] byte[] buf, int len);

    // ── Public API ───────────────────────────────────────────────────────

    /// <summary>
    /// Decode all FT8 signals from a 180 000-sample PCM buffer.
    /// Performs <c>K_MAX_PASSES</c> (currently 2) decode passes internally:
    /// pass 0 on the full waterfall; pass 1 on a waterfall with spectrogram-domain
    /// soft-SNR tile suppression applied — each pass-0 decoded signal's tile energy
    /// is attenuated in the waterfall via <c>suppress_candidate_tiles</c> before
    /// pass 1 candidate search begins
    /// (shim version 20260010, H4 suppression ramp [−5, +15]; 25% suppression at 0 dB SNR).
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1].</param>
    /// <returns>Array of decoded results (may be empty; never null).</returns>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="pcm"/> does not contain exactly 180 000 samples.
    /// </exception>
    /// <exception cref="NativeAccessViolationException">
    /// Thrown when the native shim catches an access violation (-2 return code,
    /// Windows only).  Callers should catch this, log at WARNING, and skip the cycle.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown if the native DLL cannot be loaded, the ABI version check fails,
    /// or the native shim returns an unexpected negative code other than -2.
    /// </exception>
    public static Ft8NativeResult[] DecodeAll(float[] pcm)
    {
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException(
                $"PCM buffer must be exactly 180 000 samples (15 s × 12 kHz). Got {pcm.Length}.",
                nameof(pcm));

        EnsureInitialized();

        var wire = new Ft8NativeResultWire[MaxResults];
        int count = NativeDecodeAll(pcm, pcm.Length, wire, MaxResults);

        // -2 = access violation caught by the SEH wrapper in ft8_decode_all
        //      (MSVC / Windows only).  Throw NativeAccessViolationException so
        //      the caller (Ft8Decoder) can log a WARNING and skip the cycle.
        //      DO NOT call GetLastPassCounts / GetLastNoiseFloorDb after this —
        //      TLS state is unreliable after an AV (R-1 guard).
        if (count == -2)
            throw new NativeAccessViolationException();

        if (count < 0)
            throw new InvalidOperationException(
                $"ft8_decode_all returned {count} — unexpected error from native shim.");

        if (count == 0) return [];

        // cq-ap (shim 20260072): the apKind of each decode comes from the index-aligned TLS getter, read here on the thread that
        // made the call (same-thread contract, as the other ft8_get_last_* getters). It is all zero with the flag off.
        var kinds = new byte[count];
        int kindCount = NativeGetLastApKinds(kinds, count);
        if (kindCount != count)
            throw new InvalidOperationException(
                $"ft8_get_last_ap_kinds returned {kindCount} entries for {count} decodes — the count contract is broken.");

        var results = new Ft8NativeResult[count];
        for (int i = 0; i < count; i++)
        {
            results[i] = new Ft8NativeResult
            {
                FreqHz  = wire[i].FreqHz,
                Dt      = wire[i].Dt,
                Snr     = wire[i].Snr,
                Message = wire[i].Message,
                ApKind  = kinds[i] == (byte)ApKind.Cq ? ApKind.Cq : ApKind.None,
            };
        }
        return results;
    }

    /// <summary>
    /// DR-2 step 2a: decodes one cycle with the lean engine (<c>ftz_decode_cycle</c>): spectrogram, candidates, tier A, unpack, sorted. Any native
    /// error code is reported in the returned statistics (never thrown) together with whatever results the call had already written, so the
    /// caller can log it, publish what there is and carry on with the next cycle (D3). The call does not read or write the classic
    /// decode's thread-local state.
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, at most 180 000 samples are read.</param>
    /// <param name="request">Worker count, CQ-AP switch, budget and candidate cap.</param>
    public static LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request) => DecodeLeanCycle(pcm, request, null);

    /// <summary>The native round-0 hand-off (<c>ftz_round0_fn</c>): <c>void (*)(void* ctx, int n, const void* results, const uint8_t* tiers)</c>.</summary>
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void FtzRound0Native(IntPtr ctx, int n, IntPtr results, IntPtr tiers);

    /// <summary>
    /// DR-2 step 2d: as <see cref="DecodeLeanCycle(float[], LeanCycleParams)"/>, with the round-0 hand-off: <paramref name="onRound0"/> (may be null) is called once on
    /// the calling thread, from inside the native call, right after round 0 is unpacked and before round 1 starts, with a copy of round 0's results. The native call goes
    /// on when it returns, so it must only hand the copy over (it must not call any native function and must return quickly). An exception it throws is swallowed here (an
    /// exception must never cross the native boundary); the cycle's outcome still carries every result.
    /// </summary>
    public static LeanCycleOutcome DecodeLeanCycle(float[] pcm, LeanCycleParams request, Action<LeanRound0>? onRound0)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        EnsureInitialized();

        var tiers = new byte[MaxResults];
        var rounds = new byte[MaxResults];
        float[]? residual = request.WantResidual ? new float[PcmSampleCount] : null;
        GCHandle residualPin = default;
        FtzRound0Native? callback = null;   // kept alive (and referenced after the call) so the thunk the native side holds cannot be collected mid-call

        var parameters = new FtzParamsWire
        {
            StructSize    = Marshal.SizeOf<FtzParamsWire>(),
            Threads       = request.Threads,
            MaxCandidates = request.MaxCandidates,
            Flags         = (request.CqAp ? FtzParamsWire.FlagCqAp : 0) | (request.BudgetMs.HasValue ? FtzParamsWire.FlagBudget : 0)
                          | (request.Rounds ? FtzParamsWire.FlagRounds : 0)
                          | (request.ResidualUngated ? FtzParamsWire.FlagResidualUngated : 0)
                          | (request.ResidualCandidates ? FtzParamsWire.FlagResidualCandidates : 0)
                          | (request.NoTierB ? FtzParamsWire.FlagNoTierB : 0)
                          | (request.SkipFits ? FtzParamsWire.FlagSkipFits : 0)
                          | (request.Probe ? FtzParamsWire.FlagProbe : 0)
                          | (request.QsoAp ? FtzParamsWire.FlagQsoAp : 0),
            BudgetMs      = request.BudgetMs.GetValueOrDefault(),
            MaxRounds     = request.MaxRounds,
            ExpireRound   = request.ExpireRound,
            InjectErrorRound = request.InjectErrorRound,
            Thin          = request.Thin ? 1 : 0,
            TimeOsr       = request.TimeOsr,
            FreqOsr       = request.FreqOsr,
            ApMycall      = request.QsoAp ? FtzParamsWire.WordOf(request.QsoApMycall) : 0u,
            ApHiscall     = request.QsoAp ? FtzParamsWire.WordOf(request.QsoApHiscall) : 0u,
        };
        if (onRound0 is not null)
        {
            callback = (_, n, resultsPtr, tiersPtr) =>
            {
                try
                {
                    n = Math.Clamp(n, 0, MaxResults);
                    var copy = n == 0 ? [] : new Ft8NativeResult[n];
                    var tierCopy = new byte[n];
                    int stride = Marshal.SizeOf<Ft8NativeResultWire>();
                    for (int i = 0; i < n; i++)
                    {
                        var w = Marshal.PtrToStructure<Ft8NativeResultWire>(resultsPtr + i * stride);
                        byte tier = tiersPtr == IntPtr.Zero ? LeanTier.A : Marshal.ReadByte(tiersPtr, i);
                        tierCopy[i] = tier;
                        copy[i] = new Ft8NativeResult { FreqHz = w.FreqHz, Dt = w.Dt, Snr = w.Snr, Message = w.Message, ApKind = LeanTier.ToApKind(tier) };
                    }
                    onRound0(new LeanRound0(copy, tierCopy));
                }
                catch
                {
                    // Nothing may cross the native boundary. A hand-off that failed is seen by the caller as "never delivered": it then publishes batch 1 from the outcome.
                }
            };
            parameters.Round0Callback = Marshal.GetFunctionPointerForDelegate(callback);
        }
        if (residual is not null)
        {
            residualPin = GCHandle.Alloc(residual, GCHandleType.Pinned);
            parameters.OutResidual = residualPin.AddrOfPinnedObject();
        }

        // SUB-PROBE (test-only): the caller-sized row buffer, pinned for the call; read back after it. Never allocated unless asked.
        FtzProbeRowWire[]? probeRows = null;
        GCHandle probeRowsPin = default, probePin = default;
        FtzProbeWire probeWire = default;
        if (request.Probe)
        {
            probeRows = new FtzProbeRowWire[Math.Max(1, request.ProbeCapacity)];
            probeRowsPin = GCHandle.Alloc(probeRows, GCHandleType.Pinned);
            probeWire = new FtzProbeWire { StructSize = Marshal.SizeOf<FtzProbeWire>(), Cap = request.ProbeCapacity, Rows = probeRowsPin.AddrOfPinnedObject() };
            probePin = GCHandle.Alloc(probeWire, GCHandleType.Pinned);
            parameters.Probe = probePin.AddrOfPinnedObject();
        }

        var stats = new FtzStatsWire { StructSize = Marshal.SizeOf<FtzStatsWire>() };
        var wire  = new Ft8NativeResultWire[MaxResults];
        int rc;
        try
        {
            rc = NativeFtzDecodeCycle(pcm, pcm.Length, ref parameters, wire, MaxResults, tiers, rounds, ref stats);
        }
        finally
        {
            if (residualPin.IsAllocated) residualPin.Free();
            GC.KeepAlive(callback);
        }
        LeanProbeRow[] probeOut = [];
        bool probeOverflow = false;
        if (request.Probe)
        {
            try
            {
                var back = (FtzProbeWire)probePin.Target!;                 // the native side wrote n and overflow into the pinned copy
                int n = Math.Clamp(back.N, 0, Math.Min(request.ProbeCapacity, probeRows!.Length));
                probeOut = new LeanProbeRow[n];
                for (int i = 0; i < n; i++) probeOut[i] = LeanProbeRow.From(in probeRows[i]);
                probeOverflow = back.Overflow != 0;
            }
            finally
            {
                probePin.Free();
                probeRowsPin.Free();
            }
        }
        stats.Error = rc < 0 ? rc : stats.Error;

        int count = rc >= 0 ? rc : stats.NResults;
        count = Math.Clamp(count, 0, MaxResults);
        var results = count == 0 ? [] : new Ft8NativeResult[count];
        for (int i = 0; i < count; i++)
        {
            results[i] = new Ft8NativeResult
            {
                FreqHz  = wire[i].FreqHz,
                Dt      = wire[i].Dt,
                Snr     = wire[i].Snr,
                Message = wire[i].Message,
                ApKind  = LeanTier.ToApKind(tiers[i]),
            };
        }
        return new LeanCycleOutcome(results, LeanCycleStats.From(in stats))
        {
            Tiers = count == 0 ? [] : tiers[..count],
            Rounds = count == 0 ? [] : rounds[..count],
            Residual = stats.HasResidual != 0 ? residual : null,
            ProbeRows = probeOut,
            ProbeOverflow = probeOverflow,
        };
    }

    /// <summary>
    /// XC-ROUND (shim 20260082): the native entry that runs ONE more subtract-and-retry round after the managed cross-cycle stage (<c>ftz_xc_round</c>,
    /// <c>native/ftz_decoder/ftz_decoder.h</c>).
    /// </summary>
    [DllImport("libft8.dll", EntryPoint = "ftz_xc_round", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzXcRound(
        [In] float[]            pcm,
        int                     pcmLen,
        ref FtzParamsWire       parameters,
        ref FtzXcWire           xc,
        [Out] Ft8NativeResultWire[] results,
        int                     maxResults,
        [Out] byte[]            tiers,
        [Out] byte[]            rounds,
        ref FtzStatsWire        stats);

    /// <summary>
    /// XC-ROUND: fits and subtracts each of <paramref name="detections"/> on <paramref name="residual"/> (the buffer the cycle returned; read only here), re-computes the
    /// residual's spectrogram, searches and decodes only in the patch windows of what it subtracted, and returns the new results (sorted by the native side; every
    /// result carries round 4). <paramref name="pcm"/> must be the SAME normalised capture the cycle decoded. <paramref name="request"/> carries the cycle's flags
    /// (threads, CQ-AP, residual rules, probe) and the budget left. A native error is reported in the statistics, never thrown. The stats of the round itself are in
    /// <c>Stats.Rounds[1]</c>.
    /// </summary>
    public static LeanCycleOutcome DecodeLeanXcRound(float[] pcm, LeanCycleParams request, float[] residual, IReadOnlyList<LeanXcDetection> detections)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        ArgumentNullException.ThrowIfNull(residual);
        ArgumentNullException.ThrowIfNull(detections);
        if (residual.Length < PcmSampleCount) throw new ArgumentException($"The residual must hold {PcmSampleCount} samples.", nameof(residual));
        EnsureInitialized();

        int nDet = detections.Count;
        var tones = new byte[Math.Max(1, nDet) * 79];
        var freq = new float[Math.Max(1, nDet)];
        var time = new float[Math.Max(1, nDet)];
        for (int i = 0; i < nDet; i++)
        {
            if (detections[i].Tones.Length != 79) throw new ArgumentException("A detection needs exactly 79 tones.", nameof(detections));
            Array.Copy(detections[i].Tones, 0, tones, i * 79, 79);
            freq[i] = detections[i].FreqHz;
            time[i] = detections[i].Dt;
        }

        var parameters = new FtzParamsWire
        {
            StructSize    = Marshal.SizeOf<FtzParamsWire>(),
            Threads       = request.Threads,
            MaxCandidates = request.MaxCandidates,
            Flags         = (request.CqAp ? FtzParamsWire.FlagCqAp : 0) | (request.BudgetMs.HasValue ? FtzParamsWire.FlagBudget : 0)
                          | (request.ResidualUngated ? FtzParamsWire.FlagResidualUngated : 0)
                          | (request.ResidualCandidates ? FtzParamsWire.FlagResidualCandidates : 0)
                          | (request.NoTierB ? FtzParamsWire.FlagNoTierB : 0)
                          | (request.Probe ? FtzParamsWire.FlagProbe : 0)
                          | (request.QsoAp ? FtzParamsWire.FlagQsoAp : 0),
            BudgetMs      = request.BudgetMs.GetValueOrDefault(),
            ExpireRound   = request.ExpireRound,
            InjectErrorRound = request.InjectErrorRound,
            Thin          = request.Thin ? 1 : 0,
            TimeOsr       = request.TimeOsr,
            FreqOsr       = request.FreqOsr,
            ApMycall      = request.QsoAp ? FtzParamsWire.WordOf(request.QsoApMycall) : 0u,
            ApHiscall     = request.QsoAp ? FtzParamsWire.WordOf(request.QsoApHiscall) : 0u,
        };

        FtzProbeRowWire[]? probeRows = null;
        GCHandle probeRowsPin = default, probePin = default;
        FtzProbeWire probeWire = default;
        if (request.Probe)
        {
            probeRows = new FtzProbeRowWire[Math.Max(1, request.ProbeCapacity)];
            probeRowsPin = GCHandle.Alloc(probeRows, GCHandleType.Pinned);
            probeWire = new FtzProbeWire { StructSize = Marshal.SizeOf<FtzProbeWire>(), Cap = request.ProbeCapacity, Rows = probeRowsPin.AddrOfPinnedObject() };
            probePin = GCHandle.Alloc(probeWire, GCHandleType.Pinned);
            parameters.Probe = probePin.AddrOfPinnedObject();
        }

        var tonesPin = GCHandle.Alloc(tones, GCHandleType.Pinned);
        var freqPin = GCHandle.Alloc(freq, GCHandleType.Pinned);
        var timePin = GCHandle.Alloc(time, GCHandleType.Pinned);
        var residualPin = GCHandle.Alloc(residual, GCHandleType.Pinned);
        var outTiers = new byte[MaxResults];
        var outRounds = new byte[MaxResults];
        var stats = new FtzStatsWire { StructSize = Marshal.SizeOf<FtzStatsWire>() };
        var wire  = new Ft8NativeResultWire[MaxResults];
        int rc;
        try
        {
            var xc = new FtzXcWire
            {
                StructSize = Marshal.SizeOf<FtzXcWire>(), NDet = nDet,
                Tones = tonesPin.AddrOfPinnedObject(), FreqHz = freqPin.AddrOfPinnedObject(), TimeS = timePin.AddrOfPinnedObject(), Residual = residualPin.AddrOfPinnedObject(),
            };
            rc = NativeFtzXcRound(pcm, pcm.Length, ref parameters, ref xc, wire, MaxResults, outTiers, outRounds, ref stats);
        }
        finally
        {
            tonesPin.Free(); freqPin.Free(); timePin.Free(); residualPin.Free();
        }

        LeanProbeRow[] probeOut = [];
        bool probeOverflow = false;
        if (request.Probe)
        {
            try
            {
                var back = (FtzProbeWire)probePin.Target!;
                int n = Math.Clamp(back.N, 0, Math.Min(request.ProbeCapacity, probeRows!.Length));
                probeOut = new LeanProbeRow[n];
                for (int i = 0; i < n; i++) probeOut[i] = LeanProbeRow.From(in probeRows[i]);
                probeOverflow = back.Overflow != 0;
            }
            finally
            {
                probePin.Free();
                probeRowsPin.Free();
            }
        }
        stats.Error = rc < 0 ? rc : stats.Error;

        int count = rc >= 0 ? rc : stats.NResults;
        count = Math.Clamp(count, 0, MaxResults);
        var results = count == 0 ? [] : new Ft8NativeResult[count];
        for (int i = 0; i < count; i++)
        {
            results[i] = new Ft8NativeResult
            {
                FreqHz  = wire[i].FreqHz,
                Dt      = wire[i].Dt,
                Snr     = wire[i].Snr,
                Message = wire[i].Message,
                ApKind  = LeanTier.ToApKind(outTiers[i]),
            };
        }
        return new LeanCycleOutcome(results, LeanCycleStats.From(in stats))
        {
            Tiers = count == 0 ? [] : outTiers[..count],
            Rounds = count == 0 ? [] : outRounds[..count],
            ProbeRows = probeOut,
            ProbeOverflow = probeOverflow,
        };
    }

    /// <summary>DR-2 step 2a: frees the lean engine's native worker pool. Does nothing if the library was never loaded.</summary>
    public static void LeanShutdown()
    {
        if (!_initialized) return;
        NativeFtzShutdown();
    }

    [DllImport("libft8.dll", EntryPoint = "ft8_subfeas_set_reference_mode", CallingConvention = CallingConvention.Cdecl)]
    private static extern void NativeSubfeasSetReferenceMode(int on);

    /// <summary>DR-2 step 2e (test seam): 1 runs the fit exactly as before the exact speedups, 0 (default) the fast path; the two are bit-identical. Call with no fit in flight.</summary>
    internal static void SubfeasSetReferenceMode(bool on)
    {
        EnsureInitialized();
        NativeSubfeasSetReferenceMode(on ? 1 : 0);
    }

    [DllImport("libft8.dll", EntryPoint = "ftz_fit_needed", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzFitNeeded(float resultHz, [In] float[] failedHz, int nFailed);

    /// <summary>DR-2 step 2e (test export): the fit-skip rule: whether a result at <paramref name="resultHz"/> is worth fitting given the round's failed candidates.</summary>
    internal static bool LeanFitNeeded(float resultHz, float[] failedHz)
    {
        EnsureInitialized();
        return NativeFtzFitNeeded(resultHz, failedHz, failedHz.Length) != 0;
    }

    [DllImport("libft8.dll", EntryPoint = "ftz_test_thin", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzTestThin([In] int[] cands, int n, int cap, int timeOsr, int freqOsr, [Out] int[] output);

    [DllImport("libft8.dll", EntryPoint = "ftz_test_waterfall", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzTestWaterfall([In] float[] pcm, int n, int timeOsr, int freqOsr, int windowLen, [Out] byte[] output, int outCap, [Out] int[] dims);

    /// <summary>
    /// FINE-GRID test export: THIN's rule on a caller-built candidate list (five integers each: score, time offset, time sub, frequency offset, frequency sub), in THIN's order, at most
    /// <paramref name="cap"/> survivors. Throws on a malformed list.
    /// </summary>
    internal static int[][] FtzTestThin(IReadOnlyList<int[]> candidates, int cap, int timeOsr, int freqOsr)
    {
        EnsureInitialized();
        var flat = new int[Math.Max(1, candidates.Count * 5)];
        for (int i = 0; i < candidates.Count; i++) Array.Copy(candidates[i], 0, flat, i * 5, 5);
        var output = new int[Math.Max(1, candidates.Count * 5)];
        int rc = NativeFtzTestThin(flat, candidates.Count, cap, timeOsr, freqOsr, output);
        if (rc < 0) throw new ArgumentException($"ftz_test_thin returned {rc}.");
        return Enumerable.Range(0, rc).Select(i => output[(i * 5)..(i * 5 + 5)]).ToArray();
    }

    /// <summary>
    /// FINE-GRID test export: the waterfall the lean cycle builds for <paramref name="pcm"/> at the given grid (layout [block][time_sub][freq_sub][bin]); <paramref name="windowLen"/> 0 is the
    /// original window (the whole FFT). Returns the bytes and <c>{ blocks, time_osr, freq_osr, bins }</c>.
    /// </summary>
    internal static (byte[] Mag, int[] Dims) FtzTestWaterfall(float[] pcm, int timeOsr, int freqOsr, int windowLen)
    {
        EnsureInitialized();
        var buffer = new byte[2_000_000];
        var dims = new int[4];
        int rc = NativeFtzTestWaterfall(pcm, pcm.Length, timeOsr, freqOsr, windowLen, buffer, buffer.Length, dims);
        if (rc < 0) throw new InvalidOperationException($"ftz_test_waterfall returned {rc}.");
        return (buffer[..rc], dims);
    }

    [DllImport("libft8.dll", EntryPoint = "ftz_patch_keep", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzPatchKeep(float baseHz, [In] float[] subHz, int nSub);

    [DllImport("libft8.dll", EntryPoint = "ftz_payload_same_qso", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzPayloadSameQso([In] byte[] known, [In] byte[] candidate);

    [DllImport("libft8.dll", EntryPoint = "ftz_dedup_select", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzDedupSelect(int round, int n, [In] byte[] payloads, [In] int[] scores, [In, Out] byte[] drop);

    [DllImport("libft8.dll", EntryPoint = "ftz_text_replace_wins", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzTextReplaceWins(int newScore, int oldScore);

    [DllImport("libft8.dll", EntryPoint = "ftz_residual_b_accept", CallingConvention = CallingConvention.Cdecl)]
    private static extern int NativeFtzResidualBAccept(int f1bPassed, int publishedFreqHz, int ungatedOn, int rescandOn, out int ungatedOut);

    /// <summary>DR-2 step 2c (test export): whether a residual candidate at <paramref name="baseHz"/> lies in [f - 50, f + 100] Hz of any signal subtracted in the round.</summary>
    internal static bool LeanPatchKeep(float baseHz, float[] subtractedHz)
    {
        EnsureInitialized();
        return NativeFtzPatchKeep(baseHz, subtractedHz, subtractedHz.Length) != 0;
    }

    /// <summary>DR-2 step 2c (test export): the native twin of <c>SubfeasPayload.SameQso</c> on two 10-byte (77-bit) payloads.</summary>
    internal static bool LeanPayloadSameQso(byte[] known, byte[] candidate)
    {
        EnsureInitialized();
        return NativeFtzPayloadSameQso(known, candidate) != 0;
    }

    /// <summary>
    /// DR-3 (test export): the lean engine's selection among the same-payload hits of ONE round. <paramref name="payloads"/> are the hits' 10-byte payloads in published
    /// order, <paramref name="scores"/> their candidate sync scores; returns, per hit, whether it was dropped (the hit with the highest score survives; equal scores keep the earlier).
    /// </summary>
    internal static bool[] LeanDedupSelect(int round, byte[][] payloads, int[] scores)
    {
        EnsureInitialized();
        var flat = new byte[payloads.Length * 10];
        for (int i = 0; i < payloads.Length; i++) Array.Copy(payloads[i], 0, flat, i * 10, 10);
        var drop = new byte[payloads.Length];
        NativeFtzDedupSelect(round, payloads.Length, flat, scores, drop);
        return drop.Select(d => d != 0).ToArray();
    }

    /// <summary>DR-3 (test export): whether a same-text result of the same round with <paramref name="newScore"/> replaces one with <paramref name="oldScore"/> (strictly higher only).</summary>
    internal static bool LeanTextReplaceWins(int newScore, int oldScore)
    {
        EnsureInitialized();
        return NativeFtzTextReplaceWins(newScore, oldScore) != 0;
    }

    /// <summary>DR-2 step 2c (test export): the residual tier-B accept rule; <paramref name="ungated"/> is true when the row is published only by the ungating.</summary>
    internal static bool LeanResidualBAccept(bool f1bPassed, int publishedFreqHz, bool ungatedOn, bool rescandOn, out bool ungated)
    {
        EnsureInitialized();
        int accepted = NativeFtzResidualBAccept(f1bPassed ? 1 : 0, publishedFreqHz, ungatedOn ? 1 : 0, rescandOn ? 1 : 0, out int u);
        ungated = u != 0;
        return accepted != 0;
    }

    /// <summary>
    /// cq-ap (shim 20260072): sets the per-thread CQ a-priori flag for the next <see cref="DecodeAll"/> calls on the calling thread.
    /// Call it on the decoding thread right before every <see cref="DecodeAll"/> (as <see cref="SetApBits"/>), and clear it where the thread is reused.
    /// </summary>
    public static void SetCqApEnabled(bool enabled)
    {
        EnsureInitialized();
        NativeSetCqAp(enabled ? 1 : 0);
    }

    /// <summary>cq-ap: the CQ-AP counters of the most recent <see cref="DecodeAll"/> on this thread: attempts, decodes reaching the results, OSD entries from the CQ-AP path (0 in production).</summary>
    public static (int Attempts, int Decodes, int OsdEntries) GetLastCqApStats()
    {
        EnsureInitialized();
        NativeGetLastCqApStats(out int attempts, out int decodes, out int osd);
        return (attempts, decodes, osd);
    }

    /// <summary>
    /// cq-ap (test export): the CQ-AP forcing pattern, one entry per codeword position (0 = not forced, 1 = forced to bit 0, 2 = forced to
    /// bit 1). Throws if the native encoder rejects the pattern message.
    /// </summary>
    internal static byte[] CqApPattern()
    {
        EnsureInitialized();
        var force = new byte[FtxLdpcN];
        if (NativeCqApPattern(force) < 0)
            throw new InvalidOperationException("ft8_cq_ap_pattern failed (the encoder rejected the pattern message).");
        return force;
    }

    /// <summary>
    /// cq-ap (test export): the CQ-AP core (normalise, force, BP) on a RAW 174-LLR vector (bit 1 = positive).
    /// <paramref name="flipSign"/> forces the opposite sign at every forced position; <paramref name="allowOsd"/> lets the attempt fall back to
    /// OSD (the OSD counter's sensitivity hook; production never sets it).
    /// </summary>
    internal static (bool Decoded, float[] FinalLlr, byte[] A91, int LdpcErrors) CqApProbeLlrs(
        float[] rawLlr174, int maxIters, bool allowOsd, bool flipSign)
    {
        EnsureInitialized();
        var final = new float[FtxLdpcN];
        var a91   = new byte[Ft8NativeA91Bytes];
        int rc = NativeCqApProbeLlrs(rawLlr174, maxIters, allowOsd ? 1 : 0, flipSign ? 1 : 0, final, a91, out int errors);
        if (rc < 0)
            throw new InvalidOperationException("ft8_cq_ap_probe_llrs rejected its arguments.");
        return (rc == 1, final, a91, errors);
    }

    /// <summary>
    /// QSO-AP (test export): the force pattern for MyCall and HisCall (Pack28's four bytes each), one entry per codeword position
    /// (0 = not forced, 1 = forced to bit 0, 2 = forced to bit 1): payload bits 0-27 and 29-56.
    /// </summary>
    internal static byte[] QsoApPattern(byte[] mycall4, byte[] hiscall4)
    {
        EnsureInitialized();
        var force = new byte[FtxLdpcN];
        if (NativeQsoApPattern(mycall4, hiscall4, force) < 0)
            throw new InvalidOperationException("ft8_qso_ap_pattern rejected its arguments.");
        return force;
    }

    /// <summary>
    /// QSO-AP (test export): normalise, force the 56 positions, BP only, CRC, on a RAW 174-LLR vector; <c>GuardOk</c> says whether a CRC-valid word carries the forced values
    /// (a <c>false</c> is a mismatch the decoder drops and counts).
    /// </summary>
    internal static (bool Decoded, bool GuardOk, float[] FinalLlr, byte[] A91, int LdpcErrors) QsoApProbeLlrs(float[] rawLlr174, byte[] mycall4, byte[] hiscall4, int maxIters)
    {
        EnsureInitialized();
        var final = new float[FtxLdpcN];
        var a91   = new byte[Ft8NativeA91Bytes];
        int rc = NativeQsoApProbeLlrs(rawLlr174, mycall4, hiscall4, maxIters, final, a91, out int errors, out int guard);
        if (rc < 0)
            throw new InvalidOperationException("ft8_qso_ap_probe_llrs rejected its arguments.");
        return (rc == 1, guard != 0, final, a91, errors);
    }

    /// <summary>QSO-AP (test export): the consistency guard on a 10-byte payload and a force pattern.</summary>
    internal static bool QsoGuardOk(byte[] payload10, byte[] force174)
    {
        EnsureInitialized();
        return NativeQsoGuardOk(payload10, force174) != 0;
    }

    /// <summary>Codeword length (FTX_LDPC_N).</summary>
    internal const int FtxLdpcN = 174;

    /// <summary>Packed codeword length (FTX_LDPC_K_BYTES).</summary>
    private const int Ft8NativeA91Bytes = 12;

    /// <summary>
    /// Return per-pass new-decode counts from the most recent
    /// <see cref="DecodeAll"/> call on this thread.
    /// Must be called on the same thread that called <see cref="DecodeAll"/>.
    /// </summary>
    /// <param name="maxPasses">Maximum number of passes to query (array capacity).</param>
    /// <returns>
    /// Array of length equal to the number of passes actually executed,
    /// where <c>result[i]</c> is the number of new (non-duplicate) messages
    /// decoded in pass <c>i</c> (0-indexed). Sum equals the total returned
    /// by <see cref="DecodeAll"/>.
    /// </returns>
    public static int[] GetLastPassCounts(int maxPasses)
    {
        EnsureInitialized();

        var counts = new int[maxPasses];
        int numPasses = NativeGetLastPassCounts(counts, maxPasses);
        if (numPasses <= 0) return [];
        return counts[..numPasses];
    }

    /// <summary>
    /// Return per-pass candidate counts from the most recent
    /// <see cref="DecodeAll"/> call on this thread.
    /// <para>
    /// <c>result[i]</c> is the number of candidates returned by
    /// <c>ftx_find_candidates</c> in pass <c>i</c>, before any LDPC decode
    /// attempt.  Compare with <see cref="GetLastPassCounts"/> to distinguish
    /// candidate-generation failure (result[i] is low) from LDPC convergence
    /// failure (result[i] is high but GetLastPassCounts[i] is zero).
    /// </para>
    /// Must be called on the same thread that called <see cref="DecodeAll"/>.
    /// </summary>
    public static int[] GetLastCandidateCounts(int maxPasses)
    {
        EnsureInitialized();

        var counts = new int[maxPasses];
        int numPasses = NativeGetLastCandidateCounts(counts, maxPasses);
        if (numPasses <= 0) return [];
        return counts[..numPasses];
    }

    /// <summary>
    /// Return per-pass LLR statistics from the most recent <see cref="DecodeAll"/>
    /// call on this thread (redesigned at shim 20260020).
    /// <para>
    /// <c>MeanAbs[i]</c> — post-normalisation mean absolute LLR across LDPC-failing
    /// candidates in pass <c>i</c>.  Returns 0.0f for passes with no failing candidates.
    /// </para>
    /// <para>
    /// <c>PrenormVariance[i]</c> — pre-normalisation variance of the raw log174 array,
    /// averaged across failing candidates in pass <c>i</c>.  A small value (≪1) confirms
    /// the D-001 root cause: near-zero LLRs due to equal-SNR mutual interference that
    /// cannot be rescued by normalisation (hypothesis H_LLR, inconclusive at post-norm
    /// mean; pre-norm variance is the correct discriminant).
    /// </para>
    /// <para>
    /// <c>FailCount[i]</c> — number of LDPC-failing candidates in pass <c>i</c>.
    /// </para>
    /// Must be called on the same thread that called <see cref="DecodeAll"/>.
    /// </summary>
    public static (float[] MeanAbs, float[] PrenormVariance, int[] FailCount) GetLastLlrStats(int maxPasses)
    {
        EnsureInitialized();

        var meanAbs         = new float[maxPasses];
        var prenormVariance = new float[maxPasses];
        var failCount       = new int[maxPasses];
        int numPasses       = NativeGetLastLlrStats(meanAbs, prenormVariance, failCount, maxPasses);

        if (numPasses <= 0)
            return ([], [], []);

        return (meanAbs[..numPasses], prenormVariance[..numPasses], failCount[..numPasses]);
    }

    /// <summary>
    /// Return the two terms of the per-signal SNR formula for every decode
    /// returned by the most recent <see cref="DecodeAll"/> call on this thread
    /// (Amendment 2, corrected by Amendment 3, shim 20260045).
    /// <para>
    /// <c>snr = signal_db - local_noise_db - 26.5f</c>. <c>SignalDb[i]</c> /
    /// <c>LocalNoiseDb[i]</c> correspond to the <c>i</c>-th result from that
    /// same <see cref="DecodeAll"/> call — INDEX-ALIGNED, same order.
    /// </para>
    /// Must be called on the same thread that called <see cref="DecodeAll"/>.
    /// </summary>
    /// <param name="maxDecoded">Maximum number of decodes to query (array capacity).</param>
    /// <returns>
    /// Arrays trimmed to the actual returned count, which must equal the
    /// count <see cref="DecodeAll"/> itself returned for the same call
    /// (AC-N3, the count contract).
    /// </returns>
    public static (float[] SignalDb, float[] LocalNoiseDb) GetLastSnrTerms(int maxDecoded)
    {
        EnsureInitialized();

        var signalDb     = new float[maxDecoded];
        var localNoiseDb = new float[maxDecoded];
        int numDecoded    = NativeGetLastSnrTerms(signalDb, localNoiseDb, maxDecoded);

        if (numDecoded <= 0)
            return ([], []);

        return (signalDb[..numDecoded], localNoiseDb[..numDecoded]);
    }

    /// <summary>
    /// Supply known AP bit constraints for the next decode cycle (H6 directed AP decode,
    /// shim 20260020).
    /// <para>
    /// Bits are 28-bit packed callsign fields, MSB-first.  Pass an empty array for either
    /// parameter to disable that constraint.  Pass both empty to disable AP entirely
    /// (the default state; behaves identically to shim 20260019).
    /// </para>
    /// <para>
    /// The constraints are applied only during pass 0 (the primary decode pass).
    /// Pass 1 (spectrogram-suppressed) always uses waterfall-derived LLRs unchanged.
    /// </para>
    /// <para>
    /// <b>Note:</b> the <see cref="Ft8Decoder"/> caller integration is deferred to a
    /// follow-on change.  This method exposes the interop seam; calling it with non-empty
    /// arrays enables the native AP path.
    /// </para>
    /// </summary>
    /// <param name="mycallBits">28-bit packed mycall bits, MSB-first (4 bytes); empty to disable.</param>
    /// <param name="hiscallBits">28-bit packed hiscall bits, MSB-first (4 bytes); empty to disable.</param>
    public static void SetApBits(byte[] mycallBits, byte[] hiscallBits)
    {
        EnsureInitialized();

        int numMycall  = Math.Min(mycallBits.Length  * 8, 28);
        int numHiscall = Math.Min(hiscallBits.Length * 8, 28);

        // Ensure the arrays are at least 1 byte so the P/Invoke pointer is non-null.
        // If the caller passes an empty array we pass 0 for the bit count (AP disabled).
        byte[] mc = mycallBits.Length  > 0 ? mycallBits  : [0];
        byte[] hc = hiscallBits.Length > 0 ? hiscallBits : [0];

        NativeSetApBits(mc, numMycall, hc, numHiscall);
    }

    /// <summary>
    /// Update the three runtime-configurable OSD gate parameters (decoder-settings-page,
    /// shim 20260030).  Values take effect on the next <see cref="DecodeAll"/> call.
    /// <para>
    /// Calls <see cref="EnsureInitialized"/> internally before setting the native statics,
    /// so it is safe to call before the first <see cref="DecodeAll"/> invocation.
    /// </para>
    /// </summary>
    /// <param name="kMinScorePass2">Pass-1 candidate score floor (default 10, valid [5, 30]).</param>
    /// <param name="osdCorrThreshold">OSD normalised correlation gate (default 0.10f, valid [0.05, 0.40]).</param>
    /// <param name="osdNhardMax">OSD maximum Hamming-distance gate (native default 60; the daemon passes its managed default 24 and enforces [24, 100] in the config API).</param>
    public static void SetDecodeParams(int kMinScorePass2, float osdCorrThreshold, int osdNhardMax)
    {
        EnsureInitialized();
        NativeSetDecodeParams(kMinScorePass2, osdCorrThreshold, osdNhardMax);
    }

    /// <summary>osd-sign-fix (#215, shim 20260060): sets the process-global OSD sign switch (1 = corrected, 0 = previous behaviour). Replay-harness use only; the daemon never calls it.</summary>
    public static void SetOsdSignFix(int enabled)
    {
        EnsureInitialized();
        NativeSetOsdSignFix(enabled);
    }

    /// <summary>Capacity of the per-accept arrays <see cref="GetLastOsdDiag"/> reads (the native store holds 256).</summary>
    public const int OsdDiagCapacity = 256;

    /// <summary>
    /// osd-sign-fix R6 (shim 20260060): OSD gate diagnostics of the last <c>DecodeAll</c> on this thread, numbers only.
    /// An accept is a candidate that passed the OSD gate; <c>RejectNhard</c> / <c>RejectCorr</c> are per decode pass.
    /// </summary>
    public static (int[] Nhard, float[] CorrNorm, int[] Depth, int[] Batch, int TotalAccepts, int[] RejectNhard, int[] RejectCorr)
        GetLastOsdDiag(int passCapacity)
    {
        EnsureInitialized();
        var nhard = new int[OsdDiagCapacity]; var cn = new float[OsdDiagCapacity];
        var depth = new int[OsdDiagCapacity]; var batch = new int[OsdDiagCapacity];
        var rn = new int[passCapacity]; var rc = new int[passCapacity];
        int n = NativeGetLastOsdDiag(OsdDiagCapacity, nhard, cn, depth, batch, out int total, rn, rc, passCapacity);
        Array.Resize(ref nhard, n); Array.Resize(ref cn, n); Array.Resize(ref depth, n); Array.Resize(ref batch, n);
        return (nhard, cn, depth, batch, total, rn, rc);
    }

    /// <summary>osd-sign-fix (#215, shim 20260060): reads the OSD sign switch (1 or 0).</summary>
    public static int GetOsdSignFix()
    {
        EnsureInitialized();
        return NativeGetOsdSignFix();
    }

    /// <summary>
    /// Return the histogram-median waterfall noise floor (dB) from the most recent
    /// <see cref="DecodeAll"/> call on this thread.
    /// <para>
    /// Value is <c>median_uint8 * 0.5f − 120.0f</c>, matching the <c>noise_floor_db</c>
    /// used in the native SNR formula: <c>SNR = signal_db − noise_floor_db − 26.5</c>.
    /// Logging this value per cycle allows D-003 (intermittent ~15 dB SNR under-report)
    /// to be diagnosed: if D-003 is caused by a noise-floor estimator anomaly, affected
    /// cycles will show this value elevated by ~15 dB relative to neighbouring cycles.
    /// </para>
    /// Must be called on the same thread that called <see cref="DecodeAll"/>.
    /// Returns 0.0f if <see cref="DecodeAll"/> has not yet been called on this thread.
    /// </summary>
    public static float GetLastNoiseFloorDb()
    {
        EnsureInitialized();
        return NativeGetLastNoiseFloorDb();
    }

    /// <summary>
    /// Return the process-lifetime count of Type 4 callsign announcements discarded because
    /// the native session-scoped callsign hash table was already at its 4096-slot capacity
    /// (f-005-hash-table-saturation-diagnostic, shim 20260032; capacity raised from 256 to
    /// 4096 at shim 20260038, g2-hash-table-sizing-and-candidate-passband).
    /// <para>
    /// This is a process-global counter (not thread-local): it may be read from any thread,
    /// including the daemon's graceful-shutdown path, regardless of which thread last called
    /// <see cref="DecodeAll"/>.  A non-zero value means the 4096-slot table filled during the
    /// session and one or more nonstandard-callsign announcements could not be stored — the
    /// exact saturation condition F-001's design flagged as a risk.  Reading the value has no
    /// side effects: it never resets the counter nor alters hash resolution behaviour.
    /// Returns 0 if the table never reached capacity this session.
    /// </para>
    /// </summary>
    public static int GetHashTableRejectCount()
    {
        EnsureInitialized();
        return NativeGetHashTableRejectCount();
    }

    /// <summary>
    /// SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12DisplayingCount"/>.
    /// </summary>
    public static int GetH12DisplayingCount()
    {
        EnsureInitialized();
        return NativeGetH12DisplayingCount();
    }

    /// <summary>
    /// SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12AmbiguousCount"/>.
    /// </summary>
    public static int GetH12AmbiguousCount()
    {
        EnsureInitialized();
        return NativeGetH12AmbiguousCount();
    }

    /// <summary>
    /// SUP-B (shim 20260047). See <see cref="IFt8NativeInterop.GetH12DivergentCount"/>.
    /// </summary>
    public static int GetH12DivergentCount()
    {
        EnsureInitialized();
        return NativeGetH12DivergentCount();
    }

    /// <summary>
    /// f001-h12-unique-match-suppression (shim 20260049). See
    /// <see cref="IFt8NativeInterop.GetH12SuppressedCount"/>.
    /// </summary>
    public static int GetH12SuppressedCount()
    {
        EnsureInitialized();
        return NativeGetH12SuppressedCount();
    }

    /// <summary>
    /// Encodes an FT8 message string to exactly <see cref="EncodedToneCount"/> (79) tone indices.
    /// </summary>
    /// <param name="message">FT8 message text, e.g. <c>"Q1OFZ Q1TST JO33"</c>.</param>
    /// <param name="tonesOut">
    /// Caller-allocated byte array; must have <see cref="Array.Length"/> ≥ 79.
    /// On success the first 79 elements are filled with tone indices in [0, 7].
    /// </param>
    /// <exception cref="ArgumentException">
    /// Thrown when <paramref name="tonesOut"/> has fewer than 79 elements.
    /// </exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the native encoder rejects <paramref name="message"/> (invalid format,
    /// too long, unpackable callsign, etc.).
    /// </exception>
    public static void EncodeMessage(string message, byte[] tonesOut)
    {
        if (tonesOut.Length < EncodedToneCount)
            throw new ArgumentException(
                $"tonesOut must have at least {EncodedToneCount} elements; got {tonesOut.Length}.",
                nameof(tonesOut));

        EnsureInitialized();

        int rc = NativeEncodeMessage(message, tonesOut, tonesOut.Length);

        if (rc == -2)
            throw new InvalidOperationException(
                $"ft8_encode_message could not pack message '{message}'. " +
                "Check message format (max 35 chars, valid FT8 syntax).");

        if (rc != EncodedToneCount)
            throw new InvalidOperationException(
                $"ft8_encode_message returned unexpected code {rc} for message '{message}'.");
    }

    /// <summary>
    /// Diagnostic-only per-candidate coherent sync refinement
    /// (r1-sync-refiner-instrument-validation, shim 20260040).
    /// <para>
    /// Given the cycle's PCM and a candidate's coarse <c>(freq_hz, dt)</c> position (the same
    /// physical-unit convention <see cref="DecodeAll"/> already reports), returns a refined
    /// <c>(Δf, Δt)</c> RELATIVE TO that coarse position — add them back to the coarse values for
    /// the refined estimate — plus a sync quality score (larger = stronger coherent Costas
    /// correlation; not calibrated against any existing score, diagnostic use only).
    /// </para>
    /// <para>
    /// Reachable only from the validation harness and test code introduced by this change —
    /// no production call site in <see cref="DecodeAll"/> or elsewhere invokes it.
    /// </para>
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1]; must be exactly 180 000 samples.</param>
    /// <param name="coarseFreqHz">Coarse candidate frequency (Hz) — tone 0's estimated frequency.</param>
    /// <param name="coarseTimeOffsetS">Coarse candidate time offset (s) from cycle start.</param>
    /// <returns>
    /// The refined <c>(Δf, Δt)</c> correction, the sync quality score, and the two
    /// coarse/fine time-search selections whose sum (<c>CoarseDtSamp / 200.0 +
    /// FineDtSamp / 2000.0</c>) equals <c>DeltaTimeS</c> to within float32 rounding
    /// tolerance (r1b-sync-refiner-instrument-correction, shim 20260041).
    /// </returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="pcm"/> is not exactly 180 000 samples.</exception>
    /// <exception cref="InvalidOperationException">Thrown when the native shim returns a negative status code.</exception>
    public static (float DeltaFreqHz, float DeltaTimeS, float SyncScore, int CoarseDtSamp, int FineDtSamp) RefineCandidate(
        float[] pcm, int coarseFreqHz, float coarseTimeOffsetS)
    {
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException(
                $"PCM buffer must be exactly 180 000 samples (15 s × 12 kHz). Got {pcm.Length}.",
                nameof(pcm));

        EnsureInitialized();

        int rc = NativeRefineCandidate(pcm, pcm.Length, coarseFreqHz, coarseTimeOffsetS,
            out float deltaFreqHz, out float deltaTimeS, out float syncScore,
            out int coarseDtSamp, out int fineDtSamp);

        if (rc != 0)
            throw new InvalidOperationException(
                $"ft8_refine_candidate returned {rc} — unexpected error from native shim.");

        return (deltaFreqHz, deltaTimeS, syncScore, coarseDtSamp, fineDtSamp);
    }

    /// <summary>
    /// Number of per-bit LLRs <see cref="CoherentLlrAt"/> returns (FTX_LDPC_N — the FT8
    /// LDPC(174,91) codeword length: 77 payload bits + 83 CRC/parity bits, same constant
    /// production's <c>log174</c> array uses).
    /// </summary>
    public const int CoherentLlrCount = 174;

    /// <summary>
    /// Diagnostic-only per-candidate coherent multi-symbol LLR formation
    /// (r2-coherent-llr-instrument, Route B2 Phase 1, shim 20260043).
    /// <para>
    /// Given the cycle's PCM and a candidate's EXISTING, UNREFINED grid position (the same
    /// physical-unit <c>(freq_hz, time_offset_s)</c> convention <see cref="DecodeAll"/> and
    /// the native-only <c>ft8_extract_llrs_at</c> already use), returns 174 coherent
    /// per-bit LLRs, normalised to the same scale production's <c>log174</c> uses.
    /// </para>
    /// <para>
    /// NEVER calls <c>ft8_refine_candidate</c>/<see cref="RefineCandidate"/> internally
    /// (design.md D1) — the position given is used as-is. Calling this with the SAME
    /// <c>(freqHz, timeOffsetS)</c> passed to the (native-only) <c>ft8_extract_llrs_at</c>
    /// guarantees both extractions ran at the identical candidate position (the Phase 1
    /// gate's own candidate-identity requirement), with no extra bookkeeping.
    /// </para>
    /// <para>
    /// Reachable only from test code and the Phase 1 gate harness this change's own
    /// <c>tasks.md</c> §4.3 will build — no production call site in <see cref="DecodeAll"/>
    /// or elsewhere invokes it.
    /// </para>
    /// <para>
    /// UNVALIDATED: a new correlator with no prior measurement. See this class's
    /// <see cref="ExpectedShimVersion"/> changelog entry (20260043) for the validity
    /// caveat — Phase 1's own two-sided sign unit test is the guard.
    /// </para>
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1]; must be exactly 180 000 samples.</param>
    /// <param name="freqHz">Candidate grid frequency (Hz) — tone 0's frequency, unrefined.</param>
    /// <param name="timeOffsetS">Candidate grid time offset (s) from cycle start, unrefined.</param>
    /// <returns>174 coherent per-bit LLRs (<see cref="CoherentLlrCount"/>), normalised.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="pcm"/> is not exactly 180 000 samples.</exception>
    /// <exception cref="InvalidOperationException">
    /// Thrown when the native shim returns a negative status code (-1: invalid input;
    /// -2: allocation failure; -3: the resolved frequency bin falls outside the valid
    /// passband — rejected, not silently clamped, since a caller-supplied position carries
    /// no <c>ftx_find_candidates()</c>-style in-band guarantee).
    /// </exception>
    public static float[] CoherentLlrAt(float[] pcm, float freqHz, float timeOffsetS)
    {
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException(
                $"PCM buffer must be exactly 180 000 samples (15 s × 12 kHz). Got {pcm.Length}.",
                nameof(pcm));

        EnsureInitialized();

        var log174 = new float[CoherentLlrCount];
        int rc = NativeCoherentLlrAt(pcm, pcm.Length, freqHz, timeOffsetS, log174);

        if (rc != 0)
            throw new InvalidOperationException(
                $"ft8_coherent_llr_at returned {rc} — unexpected error from native shim " +
                "(-1 invalid input, -2 allocation failure, -3 frequency out of the valid passband).");

        return log174;
    }

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055): Hilbert-transforms a 180 000-sample
    /// PCM buffer to its analytic signal — ONE call per cycle, shared read-only input to
    /// every subsequent <see cref="SubfeasFitSignal"/> call for that cycle. No production
    /// call site yet.
    /// </summary>
    /// <param name="pcm">12 kHz mono float32 PCM, normalised to [-1, 1]; exactly 180 000 samples.</param>
    /// <returns>Analytic signal's (real, imaginary) parts, 180 000 samples each.</returns>
    /// <exception cref="ArgumentException">Thrown when <paramref name="pcm"/> is not exactly 180 000 samples.</exception>
    /// <exception cref="NativeAccessViolationException">
    /// Thrown when the native shim's SEH wrapper catches an access violation (Windows only) —
    /// same containment discipline as <see cref="DecodeAll"/>.
    /// </exception>
    /// <exception cref="InvalidOperationException">Thrown on any other negative return code.</exception>
    public static (float[] Re, float[] Im) SubfeasComputeAnalytic(float[] pcm)
    {
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException(
                $"PCM buffer must be exactly 180 000 samples (15 s × 12 kHz). Got {pcm.Length}.",
                nameof(pcm));

        EnsureInitialized();

        var re = new float[PcmSampleCount];
        var im = new float[PcmSampleCount];
        int rc = NativeSubfeasComputeAnalytic(pcm, re, im);

        if (rc == -2)
            throw new NativeAccessViolationException();
        if (rc != 0)
            throw new InvalidOperationException(
                $"ft8_subfeas_compute_analytic returned {rc} — unexpected error from native shim.");

        return (re, im);
    }

    /// <summary>
    /// sub-feas-native-subtraction (shim 20260055): fits and synthesizes one signal's
    /// subtraction waveform against a cycle's precomputed analytic signal. Self-contained —
    /// safe to call concurrently from multiple threads (design.md's Decision 2 addendum). No
    /// production call site yet.
    /// </summary>
    /// <param name="xARe">Analytic signal real part from <see cref="SubfeasComputeAnalytic"/>, 180 000 long.</param>
    /// <param name="xAIm">Analytic signal imaginary part, 180 000 long.</param>
    /// <param name="tones">79 tone indices, each in [0,7], from <see cref="EncodeMessage"/>.</param>
    /// <param name="decodedDtS">The signal's decoded DT (seconds).</param>
    /// <param name="decodedFreqHz">The signal's decoded frequency (Hz).</param>
    /// <param name="cancelFlag">
    /// sub-feas-speed-redesign A5: <see cref="IntPtr.Zero"/> (no deadline) or a pointer to an int the
    /// caller owns for the whole call and sets non-zero (volatile write) to cancel the fit.
    /// </param>
    /// <returns>
    /// <c>(0, shat)</c> on success — <c>shat</c> is the full-cycle-length subtraction waveform.
    /// <c>(-3, zeroArray)</c> if every fit candidate ran off the buffer edge (a normal outcome
    /// for a signal near a cycle boundary — caller treats this signal as contributing nothing,
    /// NOT as a cycle-wide failure). <c>(-4, zeroArray)</c> if the cancellation flag was set: a
    /// DEADLINE outcome, not an error, and never thrown.
    /// </returns>
    /// <exception cref="NativeAccessViolationException">
    /// Thrown when the native shim's SEH wrapper catches an access violation (Windows only). Per
    /// design.md Decision 4, the caller must treat this as a WHOLE-CYCLE fallback signal (abandon
    /// the residual pass entirely), not a per-signal skip.
    /// </exception>
    /// <exception cref="InvalidOperationException">Thrown on any other negative return code (-1: bad arguments).</exception>
    public static (int ReturnCode, float[] Shat) SubfeasFitSignal(
        float[] xARe, float[] xAIm, byte[] tones, float decodedDtS, float decodedFreqHz,
        IntPtr cancelFlag = default)
    {
        EnsureInitialized();

        var shat = new float[PcmSampleCount];
        int rc = NativeSubfeasFitSignal(xARe, xAIm, tones, decodedDtS, decodedFreqHz, shat, cancelFlag);

        if (rc == -2)
            throw new NativeAccessViolationException();
        // -3: no valid fit (normal). -4: cancelled by the deadline (normal, sub-feas-speed-redesign D4).
        if (rc != 0 && rc != SubfeasRcNoFit && rc != SubfeasRcCancelled)
            throw new InvalidOperationException(
                $"ft8_subfeas_fit_signal returned {rc} — unexpected error from native shim.");

        return (rc, shat);
    }

    /// <summary><c>ft8_subfeas_fit_signal</c> return code: every fit candidate ran off the buffer edge.</summary>
    internal const int SubfeasRcNoFit = -3;

    /// <summary><c>ft8_subfeas_fit_signal</c> return code: cancelled by the deadline flag (a deadline outcome, not an error).</summary>
    internal const int SubfeasRcCancelled = -4;

    /// <summary>Number of ints <c>ft8_subfeas_pool_get_stats</c> writes.</summary>
    internal const int SubfeasPoolStatsLength = 7;

    /// <summary>Bounds and (re)opens the native fit-workspace pool (sub-feas-speed-redesign A3). Call with no fit in flight.</summary>
    public static void SubfeasPoolConfigure(int bound)
    {
        EnsureInitialized();
        NativeSubfeasPoolConfigure(bound);
    }

    /// <summary>
    /// Frees the native fit-workspace pool (idle workspaces now, leased ones as they return). Does nothing if
    /// the library was never loaded: shutting down must not be the thing that loads a native library.
    /// </summary>
    public static void SubfeasPoolShutdown()
    {
        if (!_initialized) return;
        NativeSubfeasPoolShutdown();
    }

    /// <summary>
    /// Pool counters: <c>[bound, live, idle, leased, peakLeased, refusals, bytesPerWorkspace]</c>.
    /// </summary>
    public static int[] SubfeasPoolGetStats()
    {
        EnsureInitialized();
        var stats = new int[SubfeasPoolStatsLength];
        NativeSubfeasPoolGetStats(stats);
        return stats;
    }

    /// <summary>
    /// sub-feas-speed-redesign M2: switches the calling thread's per-pass LDPC-failure LLR-statistics
    /// accumulation on or off for subsequent <see cref="DecodeAll"/> calls on that thread. Decode output does not
    /// depend on it. MUST be called on the same thread as the decode it governs, and restored afterwards.
    /// </summary>
    public static void SetDiagnosticsEnabled(bool enabled)
    {
        EnsureInitialized();
        NativeSetDiagnosticsEnabled(enabled ? 1 : 0);
    }

    /// <summary>
    /// decode-early-batch-panel: the size in bytes of the native process-global decode-state image
    /// (about 150 KB). Allocate the buffer on the heap, once, and reuse it.
    /// </summary>
    public static int HashStateSize()
    {
        EnsureInitialized();
        return NativeHashStateSize();
    }

    /// <summary>
    /// decode-early-batch-panel: copies the whole process-global decode state (session hash table, reject count,
    /// announce clock, <c>g_h12_*</c> counters) into <paramref name="buffer"/>, which must be at least
    /// <see cref="HashStateSize"/> bytes. Two saves of an identical state are byte-identical.
    /// </summary>
    /// <exception cref="InvalidOperationException">The native call rejected the buffer (too small).</exception>
    public static void HashStateSave(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        EnsureInitialized();
        if (NativeHashStateSave(buffer, buffer.Length) < 0)
            throw new InvalidOperationException(
                $"ft8_hash_state_save rejected a {buffer.Length}-byte buffer (needs {NativeHashStateSize()}).");
    }

    /// <summary>
    /// decode-early-batch-panel: puts an image written by <see cref="HashStateSave"/> back.
    /// </summary>
    /// <exception cref="InvalidOperationException">The native call rejected the image (wrong length).</exception>
    public static void HashStateRestore(byte[] buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        EnsureInitialized();
        if (NativeHashStateRestore(buffer, buffer.Length) != 0)
            throw new InvalidOperationException(
                $"ft8_hash_state_restore rejected a {buffer.Length}-byte image (needs exactly {NativeHashStateSize()}).");
    }

    /// <summary>
    /// COH-FALLBACK Stage 2: copies the candidate list and decoded payloads retained by the last <see cref="DecodeAll"/> call
    /// ON THE CALLING THREAD into a fresh buffer. Call it on the thread that ran <see cref="DecodeAll"/>, with no native decode between.
    /// </summary>
    public static byte[] CohFallbackSnapshot()
    {
        EnsureInitialized();
        var buf = new byte[NativeCohFallbackSnapshotSize()];
        if (NativeCohFallbackSnapshot(buf, buf.Length) != buf.Length)
            throw new InvalidOperationException("ft8_coherent_fallback_snapshot rejected its buffer.");
        return buf;
    }

    /// <summary>
    /// COH-FALLBACK Stage 2: runs the fallback over a snapshot taken by <see cref="CohFallbackSnapshot"/>, on any thread, touching no
    /// shared native state. <paramref name="budgetMs"/> &lt; 0 = no deadline; otherwise no candidate is started after the budget has
    /// passed (it is counted as abandoned). Cancelling <paramref name="ct"/> has the same effect for the candidates not yet started.
    /// </summary>
    /// <exception cref="NativeAccessViolationException">An access violation was contained by the native SEH wrapper.</exception>
    public static CohFallbackRunResult CohFallbackRun(float[] pcm, byte[] snapshot, double budgetMs, CancellationToken ct)
        => CohFallbackRun(pcm, snapshot, budgetMs, multiSet: false, ct);

    /// <summary>COH-MULTISET: as above, with the per-call multi-set bit (<c>FT8_COH_RUN_MULTISET</c> in the native flags; never a process global).</summary>
    public static CohFallbackRunResult CohFallbackRun(float[] pcm, byte[] snapshot, double budgetMs, bool multiSet, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException($"PCM buffer must be exactly {PcmSampleCount} samples. Got {pcm.Length}.", nameof(pcm));
        EnsureInitialized();

        // The candidate count bounds the row count; the snapshot's first int32 is that count.
        int nCands = BitConverter.ToInt32(snapshot, 0);
        var rows = new CohFallbackOutNative[Math.Max(nCands, 1)];
        IntPtr cancel = Marshal.AllocHGlobal(sizeof(int));
        Marshal.WriteInt32(cancel, 0);
        try
        {
            using var reg = ct.Register(static p => Marshal.WriteInt32((IntPtr)p!, 1), cancel);
            int n = NativeCohFallbackRun(pcm, pcm.Length, snapshot, snapshot.Length, multiSet ? CohRunMultiSet : 0, budgetMs, cancel, out var stats, rows, rows.Length);
            if (n == -2) throw new NativeAccessViolationException();
            if (n < 0) throw new InvalidOperationException($"ft8_coherent_fallback_run returned {n}.");
            var list = new List<CohFallbackRow>(n);
            for (int i = 0; i < n; i++) list.Add(CohFallbackRow.From(in rows[i]));
            return new CohFallbackRunResult(CohFallbackStats.From(in stats), list);
        }
        finally
        {
            // The registration is disposed before the memory is freed (using declared after the try's allocation order): the callback
            // can no longer run once Dispose has returned.
            Marshal.FreeHGlobal(cancel);
        }
    }

    /// <summary>
    /// COH-FALLBACK step 4: the eligible candidates of a snapshot (<see cref="CohFallbackSnapshot"/>), in candidate order, with every row
    /// pre-filled as abandoned. Touches no shared state; callable from any thread.
    /// </summary>
    public static CohFallbackPlan CohFallbackMakePlan(byte[] snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        EnsureInitialized();
        int nCands = BitConverter.ToInt32(snapshot, 0);
        int cap = Math.Max(nCands, 1);
        var idx = new int[cap];
        var rows = new CohFallbackOutNative[cap];
        int n = NativeCohFallbackPlan(snapshot, snapshot.Length, idx, rows, cap, out var stats);
        if (n < 0) throw new InvalidOperationException($"ft8_coherent_fallback_plan returned {n}.");
        var list = new List<CohFallbackRow>(n);
        var order = new List<int>(n);
        for (int i = 0; i < n; i++) { list.Add(CohFallbackRow.From(in rows[i])); order.Add(idx[i]); }
        return new CohFallbackPlan(CohFallbackStats.From(in stats), order, list);
    }

    /// <summary>COH-MULTISET Stage 2: <c>FT8_COH_RUN_MULTISET</c>, the native per-call / per-context multi-set bit.</summary>
    internal const int CohRunMultiSet = 1;

    /// <summary>
    /// COH-MULTISET Stage 2: sets the multi-set walk bit on a scratch context made by <see cref="CohFallbackNewContext"/>. A new context is OFF;
    /// the caller sets it before each cycle's <see cref="CohFallbackProcess"/> calls.
    /// </summary>
    internal static void CohFallbackSetContextMultiSet(IntPtr ctx, bool on)
    {
        int rc = NativeCohFallbackCtxSetFlags(ctx, on ? CohRunMultiSet : 0);
        if (rc != 0) throw new InvalidOperationException($"ft8_coherent_fallback_ctx_set_flags returned {rc}.");
    }

    /// <summary>COH-MULTISET Stage 1: <c>ft8_coherent_fallback_sets_at</c> flag, TEST ONLY: J2, J3 and N1 use the identity tone map.</summary>
    internal const int CohSetsIdentityGray = 1;

    /// <summary>Number of raw vectors <c>ft8_coherent_fallback_sets_at</c> returns (V3, C1, J2, J3, N1) and their length.</summary>
    internal const int CohSetsRawVectors = 5, CohSetsRawLength = 174;

    /// <summary>
    /// COH-MULTISET Stage 1 (diagnostic, nothing in the product calls it): at the anchor (<paramref name="freqHz"/>, <paramref name="timeOffsetS"/>),
    /// candidate convention) the fine-sync estimate, V3's BP outcome and, for each of C1, J2, J3, N1, its 174 raw values and BP-only outcome,
    /// computed for every set whatever the walk would do, plus the walk's result.
    /// </summary>
    internal static CohSetsResult CohFallbackSetsAt(float[] pcm, double freqHz, double timeOffsetS, int flags = 0)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        EnsureInitialized();
        var raw = new double[CohSetsRawVectors * CohSetsRawLength];
        int rc = NativeCohFallbackSetsAt(pcm, pcm.Length, freqHz, timeOffsetS, flags, out var n, raw);
        if (rc != 0) throw new InvalidOperationException($"ft8_coherent_fallback_sets_at returned {rc}.");
        var payload = new byte[12];
        BinaryPrimitives.WriteUInt64LittleEndian(payload.AsSpan(0, 8), n.WalkA910);
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(8, 4), n.WalkA911);
        var vectors = new double[CohSetsRawVectors][];
        for (int v = 0; v < CohSetsRawVectors; v++) vectors[v] = raw.AsSpan(v * CohSetsRawLength, CohSetsRawLength).ToArray();
        return new CohSetsResult(n.EstDfHz, n.EstDtS, n.Peak, n.DtStep, n.Edge != 0, n.WalkEntered != 0, n.WalkSet, payload,
            CohSetOutcome.From(in n.V3),
            new[] { CohSetOutcome.From(in n.C1), CohSetOutcome.From(in n.J2), CohSetOutcome.From(in n.J3), CohSetOutcome.From(in n.N1) },
            vectors);
    }

    /// <summary>COH-MULTISET Stage 1: the (first data symbol, length) groups of J2 (<paramref name="groupSize"/> 2) or J3 (3), as the native code makes them.</summary>
    internal static IReadOnlyList<(int FirstK, int Length)> CohFallbackSetGroups(int groupSize)
    {
        EnsureInitialized();
        var first = new int[30];
        var len = new int[30];
        int n = NativeCohFallbackSetGroups(groupSize, first, len, first.Length);
        if (n < 0) throw new ArgumentOutOfRangeException(nameof(groupSize), $"ft8_coherent_fallback_set_groups returned {n}.");
        var list = new List<(int, int)>(n);
        for (int i = 0; i < n; i++) list.Add((first[i], len[i]));
        return list;
    }

    /// <summary>COH-FALLBACK step 4: a new native scratch context for ONE worker thread. Free it with <see cref="CohFallbackFreeContext"/>.</summary>
    public static IntPtr CohFallbackNewContext()
    {
        EnsureInitialized();
        var ctx = NativeCohFallbackCtxNew();
        if (ctx == IntPtr.Zero) throw new OutOfMemoryException("ft8_coherent_fallback_ctx_new returned NULL.");
        return ctx;
    }

    /// <summary>COH-FALLBACK step 4: frees a context made by <see cref="CohFallbackNewContext"/>.</summary>
    public static void CohFallbackFreeContext(IntPtr ctx) => NativeCohFallbackCtxFree(ctx);

    /// <summary>
    /// COH-FALLBACK step 4: runs ONE eligible candidate (snapshot index <paramref name="candidateIndex"/>) on the calling thread with that
    /// thread's own <paramref name="ctx"/>, adding its counts to <paramref name="acc"/>. Reads only the snapshot and PCM.
    /// </summary>
    /// <exception cref="NativeAccessViolationException">An access violation was contained by the native SEH wrapper.</exception>
    public static CohFallbackRow CohFallbackProcess(
        IntPtr ctx, float[] pcm, byte[] snapshot, int candidateIndex, ref CohFallbackStatsNative acc)
    {
        ArgumentNullException.ThrowIfNull(pcm);
        ArgumentNullException.ThrowIfNull(snapshot);
        if (pcm.Length != PcmSampleCount)
            throw new ArgumentException($"PCM buffer must be exactly {PcmSampleCount} samples. Got {pcm.Length}.", nameof(pcm));
        int rc = NativeCohFallbackProcess(ctx, pcm, pcm.Length, snapshot, snapshot.Length, candidateIndex, out var row, ref acc);
        if (rc == -2) throw new NativeAccessViolationException();
        if (rc != 0) throw new InvalidOperationException($"ft8_coherent_fallback_process returned {rc}.");
        return CohFallbackRow.From(in row);
    }

    /// <summary>
    /// COH-FALLBACK Stage 2: the message text of a 77-bit payload (the first 10 bytes of <paramref name="payload"/>) through the ordinary
    /// message decode, or <c>null</c> when it does not decode. Touches the session hash table like any decode: the caller must hold the
    /// decode gate and run no other native decode at the same time.
    /// </summary>
    public static string? CohFallbackUnpack(byte[] payload)
    {
        ArgumentNullException.ThrowIfNull(payload);
        EnsureInitialized();
        var text = new byte[CohFallbackTextBytes];
        int rc = NativeCohFallbackUnpack(payload, text, text.Length);
        if (rc == -3) throw new NativeAccessViolationException();
        if (rc == -2) return null;
        if (rc != 0) throw new InvalidOperationException($"ft8_coherent_fallback_unpack returned {rc}.");
        int len = Array.IndexOf(text, (byte)0);
        return System.Text.Encoding.ASCII.GetString(text, 0, len < 0 ? text.Length : len);
    }

    /// <summary>Output buffer size for <see cref="CohFallbackUnpack"/> (FTX_MAX_MESSAGE_LENGTH + 1 = 36, with headroom).</summary>
    private const int CohFallbackTextBytes = 64;

    // ── Lazy initialisation ──────────────────────────────────────────────

    private static void EnsureInitialized()
    {
        if (_initialized) return;

        lock (_initLock)
        {
            if (_initialized) return;
            LoadAndVerify();
            _initialized = true;
        }
    }

    private static void LoadAndVerify()
    {
        // Step 1: register the DllImportResolver BEFORE any P/Invoke call fires.
        // The resolver intercepts the "libft8.dll" token and redirects it to the
        // platform-appropriate filename loaded from AppContext.BaseDirectory.
        //
        // NativeLibrary.SetDllImportResolver throws InvalidOperationException if
        // called a second time on the same assembly.  We guard with _resolverRegistered
        // (written inside _initLock) so that a failed verification attempt on a first
        // call does not prevent the resolver from remaining active on a retry — the
        // double-checked lock alone is insufficient because it resets when an exception
        // escapes LoadAndVerify() before _initialized is set.
        if (!_resolverRegistered)
        {
            NativeLibrary.SetDllImportResolver(
                typeof(Ft8LibInterop).Assembly,
                static (libraryName, assembly, searchPath) =>
                {
                    if (libraryName != "libft8.dll") return IntPtr.Zero;

                    string fileName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "libft8.dll"
                                    : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)     ? "libft8.dylib"
                                    : "libft8.so";

                    string fullPath = Path.Combine(AppContext.BaseDirectory, fileName);
                    return NativeLibrary.Load(fullPath);
                });
            _resolverRegistered = true;
        }

        // Step 2: existence check for the platform-appropriate binary.
        string libFileName = RuntimeInformation.IsOSPlatform(OSPlatform.Windows) ? "libft8.dll"
                           : RuntimeInformation.IsOSPlatform(OSPlatform.OSX)     ? "libft8.dylib"
                           : "libft8.so";

        string libPath = Path.Combine(AppContext.BaseDirectory, libFileName);

        if (!File.Exists(libPath))
            throw new DllNotFoundException(
                $"Native library not found at '{libPath}'. " +
                "Ensure the project was built and the native binary for this platform is present.");

        // Step 3: ABI self-test — resolver is now active, DllImport call is safe.
        int actual   = NativeVersionCheck();
        int expected = ExpectedShimVersion;
        if (actual != expected)
            throw new InvalidOperationException(
                $"Native library ABI mismatch at '{libPath}'. " +
                $"Expected FT8_SHIM_VERSION={expected}, got {actual}. " +
                "Rebuild the native library from the committed shim source (see src/OpenWSFZ.Ft8/Native/BUILD.md).");

        // Retain the actual version so it can be read back via LoadedShimVersion
        // (f-004-operator-visibility-improvements) — set only after the mismatch
        // check above passes, so a caller can never observe a stale or wrong value.
        _loadedShimVersion = actual;

        // Step 3b: K_MAX_PASSES / MaxDecodePasses drift check.
        // If the native shim is ever rebuilt with a different K_MAX_PASSES while
        // the managed constant stays at its old value, pass-count data would be
        // silently truncated or over-read.  Catch this mismatch immediately.
        int nativeMaxPasses = NativeGetMaxPasses();
        if (nativeMaxPasses != MaxDecodePasses)
            throw new InvalidOperationException(
                $"Native K_MAX_PASSES ({nativeMaxPasses}) does not match managed " +
                $"MaxDecodePasses ({MaxDecodePasses}). " +
                "Rebuild the native library or update the managed constant.");

        // Step 4: verify managed struct size matches native. Runs exactly once during lazy init
        // so the reflection cost (Marshal.SizeOf uses internal caching, not a compile-time
        // constant) is paid only at first load, not on every decode call.
        int managedSize = Marshal.SizeOf<Ft8NativeResultWire>();
        if (managedSize != Ft8NativeResultWire.ExpectedNativeSizeBytes)
            throw new InvalidOperationException(
                $"Ft8NativeResultWire managed struct size ({managedSize}) does not match " +
                $"native FT8Result size ({Ft8NativeResultWire.ExpectedNativeSizeBytes}). " +
                "This is a build configuration error — recheck [StructLayout].");
    }
}
