## Context

The build must be what the desk measured (GATE-WIDE arm W-COH): spec `2026-12-13-1513` §1. A build that differs is not what was measured. Code anchors below are from that spec, checked by QA.

## Decisions

**D1. The LLRs are tier B's own.** `ftz_tier_b_item` passes `NULL` as `llr_out` to `cf_process_one` (`ftz_decoder.c:480`). With the flag on, pass a per-candidate buffer of 174 floats. `cf_run_bp` copies the raw V3 LLRs into it before BP, and the four later sets pass `NULL`, so it holds V3 only. No conversion, no normalisation.

**D2. Eligibility.** Round 0 of an ordinary cycle; no tier gave a result (tier A, START-CUT, QSO-AP, CQ-AP); tier B state `FTZ_B_NO_CRC` with `c3_ran`; sync score below `FTZ_START_RETRY_MIN_SCORE`. Never a candidate OSD-RESCUE is tried on.

**D3. One OSD, then the two checks.** `ftz_osd_decode` on the held vector (it returns only CRC-14-valid, non-zero words); then the same CRC-14 and non-zero handling as `ftz_osd_rescue_llr` (`:597-607`). No start variants, no BP retry.

**D4. Same result path as OSD-RESCUE**, tier `FTZ_TIER_OSD`, so every OSD-RESCUE rule (FR-171, FR-173, FR-175) applies unchanged and the managed gate needs no new code. Round-0 de-duplication keeps the stronger score, so an OSD-RESCUE row wins a tie without special code.

**D5. Position of the row:** tier B's refined `b_freq` / `b_dt`, not the candidate's `pos_f` / `pos_t` that OSD-RESCUE publishes: it is where the LLRs were taken, and what the desk used.

**D6. The two OSD keys are independent.** `osdWeak` works with `osdRescue` off; the result path and its allocations run when either flag is set. The flag is never set on the partial pass or the cross-cycle call. Under `effort: fast` tier B does not run, so it does nothing. An absent key reads **true**, as for `osdRescue`; an explicit false stays off (the Captain's "Default ON", 2026-12-13, spec amendment 2; built as default off).

**D7. Counters:** a new 32-byte block in the stats (`reserved_osd` is a 4-byte spare and cannot hold them): `n_osdw_attempts`, `n_osdw_crc`, `osdw_cpu_us`. `total_cpu_us` includes it. The `published` / `osd_gated_out` counts stay combined for tier OSD; say so in the log line's comment.

**D8. Budget:** same job style and deadline check as `ftz_osd_item`; a candidate the budget leaves out is only left out, the cycle is not marked abandoned.

## Risks

- A dead feature passes every "nothing changed" test: hence the positive test (FR-178).
- The words are wrong more often than strong ones; only the gate stands between them and the panel. Hence built default off, with one replay before he decided; after it he chose default on, and the first live night is the check.
