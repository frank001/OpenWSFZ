/*
 * ftz_decoder.h -- the lean decoder engine's native ABI (DR-2 step 2a, shim 20260073).
 *
 * PROVENANCE: OpenWSFZ-original, written 2026-11-24 for the decoder rebuild (docs/decoder-rebuild/spec-dr2-lean-decoder.md
 * on arch/decoder-rebuild). It reuses, unchanged in meaning, the building blocks of ft8_lib (MIT, Karlis Goba): the
 * waterfall (monitor.c, KISS FFT), ftx_find_candidates, the magnitude likelihood extraction, ldpc.c, crc.c, message.c.
 * No line of WSJT-X is copied or ported. See native/ft8_lib_vendor/PROVENANCE.md for the vendored sources.
 *
 * One call per 15 s cycle: spectrogram, candidate search, tier A (magnitude LLRs, belief propagation, CRC), tier B, CQ-AP, unpack
 * (round 0, steps 2a and 2b); then, with FTZ_FLAG_ROUNDS, up to three subtract-and-retry rounds (step 2c, shim 20260075): subtract what
 * was found, re-compute the residual's spectrogram, search only where the subtraction happened, decode those candidates the same way.
 * With FTZ_FLAG_OSD_RESCUE (off by default), last in round 0: an ordered-statistics rescue of strong candidates nothing decoded (ftz_osd.c).
 * With FTZ_FLAG_OSD_WEAK (off by default), after it: one ordered-statistics decode of tier B's likelihoods at weak candidates nothing decoded.
 */
#ifndef FTZ_DECODER_H
#define FTZ_DECODER_H

#include <stddef.h>   /* offsetof: the params size a version-8 caller has */
#include <stdint.h>

#ifdef __cplusplus
extern "C" {
#endif

/* Error codes: ftz_decode_cycle returns the number of results (>= 0) or one of these (< 0). On an error the call
 * has already published nothing it cannot stand behind: results[0 .. *n_valid) in the stats are valid. */
#define FTZ_OK            0
#define FTZ_ERR_ARG      (-1)   /* a NULL pointer, a negative length, an undersized struct, a zero capacity            */
#define FTZ_ERR_NOMEM    (-2)   /* an allocation (spectrogram, candidate list, worker pool) failed                      */
#define FTZ_ERR_FAULT    (-3)   /* an access violation was caught by the SEH wrapper (MSVC builds only)                 */
#define FTZ_ERR_BADAUDIO (-4)   /* a sample is NaN, infinite or beyond +-FTZ_MAX_ABS_SAMPLE: not decodable audio        */
#define FTZ_ERR_PARAM    (-5)   /* FINE-GRID: thin is not 0 or 1, or time_osr / freq_osr is not 0, 2 or 4 (nothing was run)  */

#define FTZ_PARAMS_VERSION   9
#define FTZ_MIN_THREADS      1
#define FTZ_MAX_THREADS      16
#define FTZ_DEFAULT_THREADS  2
#define FTZ_MAX_ABS_SAMPLE   1.0e6f

/* ftz_params_t.flags */
#define FTZ_FLAG_CQ_AP   1   /* run the CQ a-priori attempt (FR-103) on candidates that failed tier A and tier B                   */
#define FTZ_FLAG_BUDGET  2   /* budget_ms is a real wall-clock budget (0 then means "none left"); without it there is no budget  */
#define FTZ_FLAG_ROUNDS  4   /* step 2c: run the subtract-and-retry rounds after round 0 (without it the call is the step-2b call)   */
#define FTZ_FLAG_RESIDUAL_UNGATED 8    /* a residual tier-B row whose F1b is above T1 is published (decoder.coherentFallbackResidualUngated)   */
#define FTZ_FLAG_RESIDUAL_CANDS   16   /* ACCEPTED AND IGNORED since step 2e: a residual tier-B row is published when F1b-passed, or when the ungating is on, at any frequency */
#define FTZ_FLAG_NO_TIER_B        32   /* step 2d, decoder.effort = fast: tier B is not run in any round (CQ-AP still is, if asked)                   */
#define FTZ_FLAG_SKIP_FITS        64   /* step 2e (D3): a round-r result is fitted only if a candidate of round r that did NOT decode lies in its patch window (ftz_fit_needed) */

#define FTZ_FLAG_PRIMARY_UNGATED  512  /* T1-ROUND0 (FR-151): round 0 also publishes a tier-B row whose F1b is above T1, as FTZ_FLAG_RESIDUAL_UNGATED does for a residual round (decoder.coherentFallbackPrimaryUngated) */
#define FTZ_FLAG_START_RETRY      1024 /* START-CUT (FR-167, #347): round 0 only, a candidate with sync score at or above FTZ_START_RETRY_MIN_SCORE on which tier A failed is retried with its first 4 to 20 data symbols' LLRs zeroed (decoder.startCutRetry) */
#define FTZ_START_RETRY_MIN_SCORE 14   /* about the 10th percentile of the sync score of the isolated strong misses the retry is meant for (night 20261205_2153) */
#define FTZ_FLAG_OSD_RESCUE       2048 /* OSD-RESCUE (FR-170, #347): last in round 0, a candidate with sync score at or above FTZ_START_RETRY_MIN_SCORE that no tier decoded is retried with amplitude likelihoods, belief propagation and an order-2 OSD. The result is RETURNED ONLY: native does nothing else with it (decoder.osdRescue) */
#define FTZ_FLAG_OSD_WEAK         4096 /* OSD-WEAK (FR-176): last in round 0, after the OSD rescue, a candidate with sync score BELOW FTZ_START_RETRY_MIN_SCORE that no tier decoded and on which tier B ran V3's belief propagation without a CRC-valid word gets ONE order-2 OSD of those V3 likelihoods. Same return-only rows and tier (FTZ_TIER_OSD) as the rescue, at tier B's refined frequency and time; independent of FTZ_FLAG_OSD_RESCUE (decoder.osdWeak) */
#define FTZ_FLAG_OSD_RESCUE_ORDER3 8192 /* OSD-RESCUE3 (FR-185): with FTZ_FLAG_OSD_RESCUE, the rescue's OSD searches order 3 instead of order 2; without it, nothing. OSD-WEAK ignores it (decoder.osdRescueOrder3) */
#define FTZ_FLAG_QSO_AP           256  /* QSO-AP (params version 8): one extra BP-only attempt per eligible candidate with MyCall (payload bits 0-27) and HisCall (29-56) forced, before CQ-AP; params.ap_mycall / ap_hiscall */
#define FTZ_FLAG_PROBE            128  /* SUB-PROBE (params version 6): test-only diagnostic; fill the caller's ftz_probe_t. OFF: nothing is allocated or computed. ON: the published decodes are byte-identical */

#define FTZ_MAX_ROUNDS            3      /* rounds after round 0                                                                 */
#define FTZ_PATCH_BELOW_HZ        50.0f  /* a residual candidate is searched only within [f - 50, f + 100] Hz of a signal subtracted in the round */
#define FTZ_PATCH_ABOVE_HZ        100.0f
#define FTZ_RESIDUAL_RUN_MAX_HZ   1097   /* CohFallbackAudioSelector.ResidualRunMaxFreqHz                                         */
#define FTZ_RESIDUAL_RESERVE_MS   1500   /* SubtractionPass.SubtractionResidualDecodeReserve: a round is not started with less left */

/* What the tier does not say about a result (params.out_origin, PATH-LOG, shim 20260095). */
#define FTZ_ORIGIN_NONE       0   /* the tier says it all                                                  */
#define FTZ_ORIGIN_START_CUT  1   /* tier A, from the retry with the message start blanked (FR-167)         */
#define FTZ_ORIGIN_OSD_RESCUE 2   /* tier OSD, the rescue of a strong candidate (FR-170)                    */
#define FTZ_ORIGIN_OSD_WEAK   3   /* tier OSD, the one decode of a weak candidate (FR-176)                  */
#define FTZ_ORIGIN_OSD_RESCUE3 4  /* tier OSD, a rescue word that needed exactly three flipped basis bits (FR-186) */

/* Which tier produced a result (the optional out_tiers array of ftz_decode_cycle). */
#define FTZ_TIER_A   0
#define FTZ_TIER_B   1
#define FTZ_TIER_CQ  2
#define FTZ_TIER_QSO 3   /* QSO-AP (shim 20260084); hit precedence A, B, QSO, CQ */
#define FTZ_TIER_OSD 4   /* OSD-RESCUE (FR-170): after every other tier; never replaces one. Round 0 rows, placed after round 0's other rows; NOT subtracted, de-duplicated on, counted as decoded or saved in the callsign table. The caller's gate decides what becomes of them */

/* Step 2d: the round-0 hand-off. Called once, on the thread that runs ftz_decode_cycle, while the call still holds its lock, right after round 0's results are
 * unpacked and BEFORE round 1 starts (also with n = 0: an empty batch 1 is a real cycle). results points at n FT8Result (48 bytes each) and tiers at n bytes
 * (FTZ_TIER_*; NULL if the caller passed no out_tiers); both are valid only for the duration of the call, so the callee copies them. The callee MUST NOT call
 * any ftz_* function or any other function of this library, MUST NOT throw, and SHOULD return quickly (hand the copy to another thread and return): the cycle's
 * remaining rounds wait for it. It is not called when the cycle fails before round 0 is unpacked (the caller then has every result in the return value). */
typedef void (*ftz_round0_fn)(void* ctx, int n, const void* results, const uint8_t* tiers);

/* Input parameters. Zero in a field means "today's primary value" (min_score 10, max_candidates 140, ldpc_iterations 50,
 * threads 2, no CQ-AP, no budget). struct_size is sizeof(ftz_params_t) as the caller compiled it; a shorter struct reads zero for the rest. */
typedef struct
{
    int32_t struct_size;
    int32_t threads;          /* worker count, clamped to [1, 16]; 0 = 2                                                  */
    int32_t min_score;        /* ftx_find_candidates min score; 0 = 10 (the primary pass today)                           */
    int32_t max_candidates;   /* candidate cap, clamped to [1, FTZ_MAX_CANDIDATES]; 0 = 140 (the primary pass today)       */
    int32_t ldpc_iterations;  /* belief-propagation iterations; 0 = 50                                                    */
    int32_t flags;            /* FTZ_FLAG_*                                                                               */
    int32_t budget_ms;        /* with FTZ_FLAG_BUDGET: wall-clock ms the cycle may still spend; tier B and CQ-AP stop at it */
    int32_t reserved;
    int32_t max_rounds;       /* with FTZ_FLAG_ROUNDS: rounds after round 0, clamped to [1, 3]; 0 = 3                       */
    int32_t expire_round;     /* TEST HOOK: the round (1 to 3) at whose decode stage the budget is treated as gone; 0 = none */
    /* Step 2d (params version 4); a caller built against version 3 has struct_size 40 and reads NULL for all three. */
    ftz_round0_fn round0_cb;  /* NULL, or called ONCE on the calling thread right after round 0 is unpacked, BEFORE round 1 starts (see ftz_round0_fn) */
    void*   round0_ctx;       /* passed back to round0_cb                                                                    */
    float*  out_residual;     /* NULL, or FT8_EXPECTED_SAMPLES floats that receive the residual as of the last subtraction made (stats.has_residual) */
    /* Step 2e (params version 5). */
    int32_t inject_error_round;   /* TEST HOOK: the round (1 to 3) whose fits end, after the first chunk, in a simulated allocation failure (FTZ_ERR_NOMEM); 0 = none */
    int32_t reserved2;
    /* SUB-PROBE (params version 6); a caller built against version 5 has struct_size 72 and reads NULL. */
    struct ftz_probe* probe;      /* NULL, or (with FTZ_FLAG_PROBE) the caller's probe buffer; see ftz_probe_t */
    /* FINE-GRID (params version 7); a caller built against version 6 has struct_size 80 and reads zero for all of these: today's search, bit-identical. Any other value than
     * those listed returns FTZ_ERR_PARAM before anything is allocated or run. */
    int32_t thin;             /* 0 = off (today's candidate list); 1 = THIN: a candidate is dropped when an ALREADY KEPT candidate (taken in score order) lies within 6.25 Hz and 0.16 s */
    int32_t time_osr;         /* search grid time oversampling: 0 = 2 (today), 2 or 4                                                                                              */
    int32_t freq_osr;         /* search grid frequency oversampling: 0 = 2 (today), 2 or 4 (4 is made by zero-padding the 2-symbol window; the window is not stretched)             */
    int32_t reserved3;
    /* QSO-AP (params version 8); a caller built against version 7 has struct_size 96 and reads zero, and the flag as off. Pack28's four bytes (MSB-first, 28 bits used from the top)
     * of MyCall and HisCall, read only with FTZ_FLAG_QSO_AP. 104 bytes in all. */
    uint8_t ap_mycall[4];
    uint8_t ap_hiscall[4];
    /* PATH-LOG (params version 9, FR-183); a caller built against version 8 has struct_size 104 and reads NULL. NULL, or cap bytes that receive the FTZ_ORIGIN_* of each
     * result, index-aligned with out_results (also in place when round0_cb is called, for the rows handed over). Written only; nothing reads it. 112 bytes in all. */
    uint8_t* out_origin;
} ftz_params_t;

/* ── SUB-PROBE: a test-only diagnostic, numbers only (no message text, no payload; HK-037). Read-only on decoder state. ──────────────────────────────────────
 * With FTZ_FLAG_PROBE and params.probe set, the call fills probe->rows[0 .. probe->n) with one 64-byte ftz_probe_row_t per record, in the order written (round by round:
 * round 0 CAND rows; then for each round 1 to 3: SUB rows, LOW rows, CAND rows). cap rows fit; a row that does not fit sets probe->overflow = 1 and is dropped (nothing is
 * ever written past rows[cap - 1]). Worst case without overflow: FTZ_PROBE_MAX_ROWS (4 x 256 CAND + 3 x 400 LOW + 1024 SUB = 3248, rounded up). */
#define FTZ_PROBE_MAX_ROWS 3300

#define FTZ_PROBE_SUB  1   /* a signal subtracted: round, freq_hz, time_s, amp (the fit's amplitude), supp_db                                                              */
#define FTZ_PROBE_CAND 2   /* a candidate ftx_find_candidates returned (before any filter): round, freq_hz, time_s, score, kept, outcome, and the stage columns            */
#define FTZ_PROBE_LOW  3   /* rounds 1 to 3: a candidate of the extra floor-0, cap-400 search on the round's residual (never decoded): freq_hz, time_s, score, kept = reason */

/* CAND outcome (one exclusive code per candidate; the last stage that ended its journey). 0 = UNSET (the round ended early: budget, error). */
#define FTZ_PO_UNSET          0
#define FTZ_PO_A_OK           1   /* tier A decoded and the result was published                                                                                */
#define FTZ_PO_A_BP           2   /* tier A failed in belief propagation (a_unsat = unsatisfied parity checks; -1 = degenerate LLRs); final only when tier B is off (effort fast) */
#define FTZ_PO_A_CRC          3   /* tier A: BP converged but the CRC failed; final only when tier B is off                                                      */
#define FTZ_PO_B_NE           4   /* failed tier A and was not eligible for tier B (a duplicate position)                                                         */
#define FTZ_PO_B_OK           5   /* tier B decoded and the result was published                                                                                */
#define FTZ_PO_B_BP           6   /* tier B ran and failed in belief propagation (b_unsat; -1 = degenerate LLRs)                                                  */
#define FTZ_PO_B_CRC          7   /* tier B: BP converged, CRC failed                                                                                             */
#define FTZ_PO_CQ_OK          8   /* CQ-AP decoded and the result was published                                                                                  */
#define FTZ_PO_CQ_FAIL        9   /* CQ-AP was attempted and failed                                                                                               */
#define FTZ_PO_DUP           10   /* decoded but not published: the same payload, transmission or text as another (the DR-3 rule), or a payload tier A already produced */
#define FTZ_PO_GATE          11   /* decoded but not published by an accept gate; the gate is in the gate column (FTZ_PG_*)                                         */
#define FTZ_PO_NOT_KEPT_PATCH 12  /* a residual candidate outside every [f - 50, f + 100] Hz patch of the round's subtractions                                      */
#define FTZ_PO_NOT_KEPT_CAP   13  /* RESERVED, never written on a CAND row: the cap cuts before ftx_find_candidates returns; see the LOW rows' reason 2              */
#define FTZ_PO_B_SKIP         14  /* eligible for tier B, the budget ran out before it was attempted                                                              */
#define FTZ_PO_QSO_OK         16  /* QSO-AP decoded and the result was published                                                                                 */
#define FTZ_PO_QSO_FAIL       17  /* QSO-AP was attempted and failed (or its CRC-valid word broke the consistency guard), and the candidate did not go on to CQ-AP       */
#define FTZ_PO_B_NOC3         15  /* tier B ran its estimate only: the coherent LLR stage (C3) and BP did not run                                                  */

/* GATE codes (the gate column of a CAND row with outcome FTZ_PO_GATE). */
#define FTZ_PG_NONE            0
#define FTZ_PG_UNPACK          1  /* the payload does not unpack (for example a hash not yet known)                                                                */
#define FTZ_PG_F1B             2  /* round 0: a CRC-valid new tier-B payload whose F1b is above T1                                                                 */
#define FTZ_PG_F1B_RESIDUAL    3  /* a residual round: a CRC-valid new tier-B payload rejected by the residual accept rule (ftz_residual_b_accept)                  */
#define FTZ_PG_CAPACITY        4  /* the caller's results array was full                                                                                           */

/* Stage columns of a CAND row. a_code: 0 not run, 1 CRC-valid, 2 BP failed, 3 CRC failed, 4 degenerate LLRs. b_code: 0 not run (not eligible), 1 skipped by the budget,
 * 2 estimate only (no C3), 3 degenerate LLRs, 4 BP failed, 5 CRC failed, 6 CRC-valid. cq_code: 0 not attempted, 1 failed, 2 CRC-valid. *_unsat: unsatisfied parity checks, -1 n/a. */

/* One probe row, 72 bytes (18 x 32 bits; 64 bytes up to shim 20260082). Fields a record does not use are 0 (supp_db of a SUB row whose footprint is outside the waterfall, or whose round ended
 * before the residual's spectrogram, is -999). For a LOW row, kept is the reason: 0 also in the round's CAND list, 1 below the floor (kMinScorePass2), 2 cut by the cap. */
typedef struct
{
    int32_t kind;        /* FTZ_PROBE_*                                                        */
    int32_t round;       /* 0 to 3                                                             */
    float   freq_hz;
    float   time_s;
    float   amp;         /* SUB: the fit's amplitude (sqrt(2 * mean square of the fitted signal over its 79 symbols)) */
    float   supp_db;     /* SUB: 10 log10(footprint power before / after the round's subtraction)  */
    int32_t score;       /* CAND, LOW: ftx_candidate_t.score                                   */
    int32_t kept;        /* CAND: 1 passed the round's patch filter (round 0: all); LOW: reason */
    int32_t outcome;     /* CAND: FTZ_PO_*                                                     */
    int32_t gate;        /* CAND: FTZ_PG_* when outcome is FTZ_PO_GATE                         */
    int32_t a_code;
    int32_t a_unsat;
    int32_t b_code;
    int32_t b_unsat;
    int32_t cq_code;
    int32_t cq_unsat;
    int32_t time_sub;    /* CAND, LOW: the candidate's time sub-position on the search grid (0 to time_osr - 1)       */
    int32_t freq_sub;    /* CAND, LOW: the candidate's frequency sub-position (0 to freq_osr - 1)                     */
} ftz_probe_row_t;

/* The caller's probe buffer. struct_size = sizeof(ftz_probe_t), cap = rows allocated; n and overflow are outputs. */
typedef struct ftz_probe
{
    int32_t struct_size;
    int32_t cap;
    int32_t n;
    int32_t overflow;
    ftz_probe_row_t* rows;
} ftz_probe_t;

/* Per-round aggregates (step 2c). Counts, then microseconds: wall, and CPU summed over the threads that worked on the stage.
 * Ten 32-bit fields and nine 64-bit times: 40 + 72 = 112 bytes. Round 0 fills only the counts that apply to it. */
typedef struct
{
    int32_t n_fits;             /* signals handed to the fit (the re-encodable results of the previous round)               */
    int32_t n_subtracted;       /* of those, fits that answered 0 and were subtracted                                       */
    int32_t n_fit_none;         /* fits that answered -3 ("no valid fit"): contribute zero                                  */
    int32_t n_found;            /* candidates ftx_find_candidates returned                                                  */
    int32_t n_kept;             /* of those, kept by the patch rule (round 0: all)                                          */
    int32_t n_tier_a;           /* kept candidates whose tier A attempt produced a CRC-valid payload                        */
    int32_t n_results;          /* results this round published                                                             */
    int32_t n_ungated;          /* tier-B rows this round published only because of the ungating                            */
    int32_t n_fit_skipped;      /* re-encodable results the fit-skip rule left unfitted (step 2e)                           */
    int32_t n_fit_edge;         /* #328: fits that answered 0 at an edge position (the signal starts before or ends after the window) */
    int64_t sub_wall_us;        /* the whole subtract step: the fits and the sum into the residual                          */
    int64_t fit_cpu_us;         /* CPU of the fits, summed over the workers                                                  */
    int64_t sum_cpu_us;         /* CPU of the sum into the residual (calling thread)                                         */
    int64_t spec_wall_us, spec_cpu_us;       /* the residual's spectrogram (round 0: the first spectrogram)                  */
    int64_t search_wall_us, search_cpu_us;   /* ftx_find_candidates and the patch rule                                       */
    int64_t decode_wall_us, decode_cpu_us;   /* tier A, tier B, CQ-AP and unpack                                              */
} ftz_round_stats_t;

/* Output statistics (aggregates only, never message text). Times are microseconds: wall per stage, and CPU summed over the
 * threads that worked on the stage. The counts and stage times of the first part are CUMULATIVE over all rounds (with the loop
 * off they are round 0's, as in step 2b). Twenty 32-bit fields and fourteen 64-bit times (80 + 112 = 192 bytes), then four
 * ftz_round_stats_t (448 bytes): 640 bytes, then the QSO-AP block (32 bytes, shim 20260084): 672 bytes, then the OSD-RESCUE block (32 bytes, shim 20260093): 704 bytes, then the OSD-WEAK block (32 bytes, shim 20260094): 736 bytes. */
typedef struct
{
    int32_t struct_size;
    int32_t error;              /* the return code of the call (FTZ_OK or an FTZ_ERR_*)                                    */
    int32_t n_candidates;       /* candidates ftx_find_candidates returned                                                  */
    int32_t n_tier_a;           /* candidates whose tier A attempt produced a CRC-valid payload                             */
    int32_t n_results;          /* results written to the output array                                                      */
    int32_t threads;            /* the effective worker count used                                                          */
    int32_t abandoned;          /* 1 if the budget stopped tier B or CQ-AP, or the output array was too small; else 0       */
    int32_t n_rounds;           /* subtract-and-retry rounds run (0 to 3): 0 when the loop is off or round 0 left nothing to subtract */
    int32_t n_b_eligible;      /* candidates that failed tier A, not a duplicate position                                  */
    int32_t n_b_attempted;      /* of those, run through the coherent estimate + LLRs + BP (not skipped by the budget)      */
    int32_t n_b_crc_valid;      /* attempted with a CRC-valid output                                                        */
    int32_t n_b_f1b;            /* CRC-valid with a payload tier A did not produce: F1b computed                            */
    int32_t n_b_gated;          /* of those, F1b <= T1 (17.552446 dB)                                                       */
    int32_t n_b_published;      /* tier-B rows in the output                                                                */
    int32_t n_b_edge;           /* attempted rows whose estimate sits on a window edge                                      */
    int32_t n_b_skipped;        /* eligible candidates the budget kept tier B from attempting                               */
    int32_t n_cq_attempts;      /* CQ-AP attempts (candidates that failed tier A and tier B)                                */
    int32_t n_cq_decodes;       /* CQ-AP rows in the output                                                                 */
    int32_t n_ungated;          /* residual tier-B rows published only because the ungating is on (F1b above T1)           */
    int32_t has_residual;       /* 1 if params.out_residual was written: the buffer as of the last subtraction made (0: nothing was subtracted, a fit round was stopped, or no buffer given) */
    int64_t spectrogram_wall_us, spectrogram_cpu_us;
    int64_t candidates_wall_us, candidates_cpu_us;
    int64_t tier_a_wall_us,     tier_a_cpu_us;
    int64_t tier_b_wall_us,     tier_b_cpu_us;
    int64_t cq_ap_wall_us,      cq_ap_cpu_us;
    int64_t unpack_wall_us,     unpack_cpu_us;
    int64_t total_wall_us,      total_cpu_us;
    ftz_round_stats_t rounds[FTZ_MAX_ROUNDS + 1];   /* [0] = round 0 (the step-2b work), [1..3] = the subtract-and-retry rounds */
    /* QSO-AP (shim 20260084), counts and times only: attempts, rows in the output, CRC-valid words the consistency guard dropped. total_cpu_us includes qso_ap_cpu_us. 32 bytes. */
    int32_t n_qso_attempts;
    int32_t n_qso_decodes;
    int32_t n_qso_mismatch;
    int32_t n_start_retry;      /* START-CUT (FR-169): published decodes that came from the retry (round 0 only). Took the reserved int after n_qso_mismatch: the struct size is unchanged */
    int64_t qso_ap_wall_us, qso_ap_cpu_us;
    /* OSD-RESCUE (FR-170, shim 20260093), counts and times only: candidates tried, candidates that gave a CRC-valid non-zero word, rows returned (after the
     * payload rules), a spare. total_cpu_us includes osd_cpu_us. 32 bytes. */
    int32_t n_osd_attempts;
    int32_t n_osd_crc;
    int32_t n_osd_rows;
    int32_t reserved_osd;
    int64_t osd_wall_us, osd_cpu_us;
    /* OSD-WEAK (FR-177, shim 20260094), counts and times only: candidates tried, candidates that gave a CRC-valid non-zero word, two spares. total_cpu_us includes
     * osdw_cpu_us. n_osd_rows counts the rows of both OSD steps. 32 bytes. */
    int32_t n_osdw_attempts;
    int32_t n_osdw_crc;
    int32_t reserved_osdw[2];
    int64_t osdw_wall_us, osdw_cpu_us;
} ftz_stats_t;

#define FTZ_MAX_CANDIDATES 256

/* ── XC-ROUND (shim 20260082): ONE more subtract-and-retry round after the managed cross-cycle stage ─────────────────────────────────────────────────────────────
 * The cycle's native state is not kept between calls, so everything is passed back in. ftz_xc_round fits each detection (79 tones, frequency, time) on the residual
 * the cycle returned, subtracts it, re-computes the residual's spectrogram and searches and decodes ONLY inside the patch windows [f - 50, f + 100] Hz of the signals it
 * subtracted, with the same candidate floor, tiers, accept rules and duplicate rule as a round 1 to 3. Every detection is fitted (no step-2e skip: there is no failed-
 * candidate list for them). The new results come back sorted (frequency, time, payload) before anything touches the callsign table. Not started with less than
 * FTZ_RESIDUAL_RESERVE_MS of the budget left; cancelled on the deadline, all or nothing (nothing published, stats.abandoned = 1). With FTZ_FLAG_PROBE the probe rows
 * (a separate buffer from the cycle's) carry round = FTZ_XC_PROBE_ROUND; out_rounds also says 4. The stats are the existing form: the round's own are in rounds[1]
 * (n_rounds is 0 or 1; the totals are the call's). */
#define FTZ_XC_PROBE_ROUND 4

typedef struct
{
    int32_t         struct_size;   /* sizeof(ftz_xc_t)                                                                                          */
    int32_t         n_det;         /* detections to fit; clamped to the results capacity; 0 = nothing to do (returns 0)                            */
    const uint8_t*  tones;         /* n_det * 79 tone indices (0 to 7), one detection after the other                                              */
    const float*    freq_hz;       /* n_det base frequencies, Hz                                                                                    */
    const float*    time_s;        /* n_det start times, s (the dt the cycle's fit takes: ftz results' dt)                                         */
    const float*    residual;      /* FT8_EXPECTED_SAMPLES floats: the residual the cycle returned (ftz_params_t.out_residual); read only          */
} ftz_xc_t;

/*
 * ftz_xc_round -- one residual round for the cross-cycle detections.
 *   pcm, n       the SAME normalised capture the cycle decoded (the fit reads its analytic signal, computed once here).
 *   params       as ftz_decode_cycle's (threads, flags: CQ_AP, NO_TIER_B, RESIDUAL_UNGATED, PROBE; budget_ms = what is left of the cycle's budget with FTZ_FLAG_BUDGET).
 *                FTZ_FLAG_ROUNDS and max_rounds are not read. out_residual and the round-0 hand-off are ignored.
 *   xc           see above; NULL is an error.
 *   out_results, out_tiers, out_rounds, out_stats   as ftz_decode_cycle's.
 * Returns the number of new results (>= 0) or an FTZ_ERR_* (< 0).
 */
int ftz_xc_round(const float* pcm, int n, const ftz_params_t* params, const ftz_xc_t* xc, void* out_results, int cap, uint8_t* out_tiers, uint8_t* out_rounds, ftz_stats_t* out_stats);

/*
 * ftz_decode_cycle -- decode one cycle.
 *   pcm          n float samples, 12 kHz mono; n may be anything from 0 up (a buffer longer than 180 000 samples is read
 *                to its first 180 000; a shorter or truncated one just has fewer symbols).
 *   params       see above; NULL is an error.
 *   out_results  caller-allocated array of FT8Result (ft8_shim.h, 48 bytes each), capacity cap.
 *   out_tiers    may be NULL; else cap bytes, the tier (FTZ_TIER_*) of each result.
 *   out_stats    may be NULL.
 *   out_rounds   may be NULL; else cap bytes, the round (0 to 3) in which each result was found.
 * Returns the number of results, round by round, each round sorted by frequency, then time, then payload (a hash-free stand-in for the
 * text, so that nothing touches the callsign table before the order is fixed). The same audio and the same starting callsign-table
 * state give the same bytes for every thread count. Returns FTZ_ERR_* (< 0) on an error; never raises.
 */
int ftz_decode_cycle(const float* pcm, int n, const ftz_params_t* params, void* out_results, int cap, uint8_t* out_tiers, uint8_t* out_rounds, ftz_stats_t* out_stats);

/* Test exports: the accept rules of step 2c as pure functions, which the cycle itself calls. */

/* 1 if a residual candidate with this base frequency lies in [f - 50, f + 100] Hz of any of the n_sub signals subtracted in the round. */
int ftz_patch_keep(float base_hz, const float* sub_hz, int n_sub);

/* 1 if candidate (a 10-byte, 77-bit payload) is the SAME transmission as known: bit-identical, or known carries the standard RR73 sentinel
 * and candidate the on-air one with the same two calls (SubfeasPayload.SameQso). */
int ftz_payload_same_qso(const uint8_t* known, const uint8_t* candidate);

/* DR-3 duplicate rule (the lean engine's selection among duplicates of ONE round, pure, called by the cycle itself). ftz_dedup_select: payloads is n * 10 bytes
 * in published order (ascending frequency), scores the candidates' sync scores (ftx_candidate_t.score, higher = more likely); of hits with the same payload
 * (round 0) or the same transmission (a residual round) the HIGHEST score survives, equal scores keep the earlier hit; losers are marked in drop[]; returns
 * the number newly dropped. ftz_text_replace_wins: 1 when a same-text result of the same round with score new_score replaces one with old_score (strictly higher). */
int ftz_dedup_select(int round, int n, const uint8_t* payloads, const int32_t* scores, uint8_t* drop);
/* FINE-GRID test exports (see ftz_decoder.c): THIN's rule on a caller-built list, and the waterfall of a grid. Not used by the decoder. */
int ftz_test_thin(const int32_t* cands, int n, int cap, int time_osr, int freq_osr, int32_t* out);
int ftz_test_waterfall(const float* pcm, int n, int time_osr, int freq_osr, int window_len, uint8_t* out, int out_cap, int32_t* dims);
int ftz_text_replace_wins(int new_score, int old_score);
/* QSO-AP test exports. ftz_qso_ap_build_force: force174 (174 bytes) gets 0 / 1 / 2 (not forced / bit 0 / bit 1) at payload bits 0-27 (MyCall) and 29-56 (HisCall) from Pack28's four bytes;
 * returns 56, or -1 on a NULL argument. ftz_qso_guard_ok: 1 if a 10-byte payload carries the forced value at every forced position (the consistency guard, pure). */
int ftz_qso_ap_build_force(const uint8_t* mycall, const uint8_t* hiscall, uint8_t* force174);
int ftz_qso_guard_ok(const uint8_t* payload, const uint8_t* force174);

/* START-CUT (FR-167) test exports. ftz_start_retry_eligible: 1 when a candidate with this sync score in this round is retried (flag_on: FTZ_FLAG_START_RETRY), pure; the cycle
 * itself calls it. ftz_test_start_retry: the retry on a caller-built 174-LLR vector (positive = bit 1, as ft8_extract_likelihood writes it); returns the n that succeeded (4 to 20)
 * and writes payload10 (10 bytes), or 0. */
int ftz_start_retry_eligible(int flag_on, int round, int score);
int ftz_test_start_retry(const float* llr174, int max_iterations, uint8_t* payload10);

/* OSD-RESCUE (FR-170) test exports, on caller-built 174-LLR vectors (positive = bit 1). ftz_test_osd: the order-2 OSD alone; writes the codeword (one byte per
 * bit) to plain174 and returns 1, or 0. ftz_test_osd_rescue: the whole rescue (start variants, belief propagation, OSD); returns the number of symbols blanked at the
 * start by the variant that succeeded (0, 4, 8, 12, 16, 20) and writes payload10, or -1. */
int ftz_test_osd(const float* llr174, uint8_t* plain174);
int ftz_test_osd_rescue(const float* llr174, int max_iterations, uint8_t* payload10);

/* OSD-RESCUE3 (FR-185, FR-186) test exports. ftz_test_osd3: the order-<=3 decode alone, returns 1 or 0 as ftz_test_osd does; flips receives the basis bits flipped
 * (0 to 3). ftz_test_osd_rescue3: ftz_test_osd_rescue with the order-3 OSD; origin receives FTZ_ORIGIN_OSD_RESCUE or FTZ_ORIGIN_OSD_RESCUE3. */
int ftz_test_osd3(const float* llr174, uint8_t* plain174, int* flips);
int ftz_test_osd_rescue3(const float* llr174, int max_iterations, uint8_t* payload10, uint8_t* origin);

/* OSD-WEAK (FR-176) test exports. ftz_osd_weak_eligible: 1 when the cycle would try this candidate (pure; the cycle itself calls it): the flag, an ordinary cycle's
 * round 0, no tier result, tier B's V3 run held without a CRC-valid word, and a sync score below FTZ_START_RETRY_MIN_SCORE. ftz_test_osd_weak: the one order-2 OSD on
 * a caller-built 174-LLR vector plus the CRC-14 and non-zero checks (no start variants, no belief propagation); returns 1 and writes payload10, or 0.
 * ftz_test_payload_from_codeword: the same CRC-14 and non-zero check on a codeword (one byte per bit, message bits first); returns 1 and writes payload10, or 0. */
int ftz_osd_weak_eligible(int flag_on, int round, int decoded, int v3_no_crc, int score);
int ftz_test_osd_weak(const float* llr174, uint8_t* payload10);
int ftz_test_payload_from_codeword(const uint8_t* codeword174, uint8_t* payload10);
/* The V3 likelihoods the step is fed, by the cycle's own call: pcm is 180000 floats, (freq_hz, time_s) the coarse position. 1: V3 itself decoded (llr174 and payload10
 * written); 0: it did not; -1: bad argument or no memory. */
int ftz_test_v3_llr(const float* pcm, float freq_hz, float time_s, float* llr174, uint8_t* payload10);

/* 1 if a CRC-valid, new tier-B row of a residual round is published. f1b_passed: F1b <= T1. Since step 2e: an F1b-passed row, or (ungated on) any row, at any
 * frequency; rescand_on (decoder.coherentFallbackResidualCandidates) is accepted and has NO effect in the lean engine (the faithful union of classic's residual run
 * and its residual-candidates run). *ungated_out (may be NULL) is set to 1 when the row is published ONLY because of the ungating. */
int ftz_b_take_rule(int round, int f1b_passed, int residual_ungated_on, int primary_ungated_on, int* ungated_out);
int ftz_gated_out_decoded(int round, int residual_ungated_on, int primary_ungated_on);
int ftz_residual_b_accept(int f1b_passed, int published_freq_hz, int ungated_on, int rescand_on, int* ungated_out);

/* Step 2e (D3): 1 if a result published at result_hz is worth fitting and subtracting: some candidate of the same round that did NOT decode (failed_hz, base
 * frequencies, n_failed of them) lies in the result's patch window [f - 50, f + 100] Hz, i.e. something may be hiding there. A signal with no failed candidate near it
 * cannot unmask anything that round's search would find. */
int ftz_fit_needed(float result_hz, const float* failed_hz, int n_failed);

/* Stops and frees the worker pool. Safe to call at any time (also when there is none) and to call twice; the pool is
 * re-created by the next ftz_decode_cycle. The daemon calls it on shutdown. */
void ftz_shutdown(void);

#ifdef __cplusplus
}
#endif

#endif /* FTZ_DECODER_H */
