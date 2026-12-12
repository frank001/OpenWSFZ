# Architect to QA: START-CUT retry. Retry a strong candidate that failed tier A with the start of its message blanked (#347)

**Stamped:** 2026-12-12 13:10Z (`date -u` 13:10:30Z, when drafting began). **To: QA.**
- This is a **Developer change**. QA writes the OpenSpec change, `tasks.md` and the Developer handoff (HK-015, HK-000). The Developer implements it in a separate session (HK-011). QA does the HK-039 review, `pre_merge_check`, the replay and the push.

Branch `arch/bit-profile` (the #347 workstream; docs only). It rides in the sprint's ONE combined PR, with today's rulings.

**The Captain, 2026-12-12:** *"spec the start-cut retry"* (option B of ruling `2026-12-12-1306`).

🔴 **NFR-021 / HK-037:** aggregates only. Tests use `Q`-calls only.
🔴 **Minimal-test rule:** unit tests plus QA's review, and **one** replay (§3). Its numbers are reported, not gated. **The Captain sets the default**, as he did for T1-ROUND0.
🛑 **Developer: do NOT run ASan/UBSan/fuzz locally** (2026-11-27).

## 0. Evidence (code on `main` `86dd31af`)

**The desk result this rests on** (rulings `2026-12-12-1145`, `-1235` and `-1306`; night `20261205_2153`):
- Zeroing the LLRs of the first 4/8/12/16/20 data symbols and retrying BP recovers **54 of 724** isolated strong misses at lean's own probe position.
- False decodes: an upper figure of 6–12 a night on a strong-only retry, from 2 events in 20,000 noise positions. Lean's `IsPlausibleMessage` does not change it.

**Lean's tier A:**
- `native/ftz_decoder/ftz_decoder.c:396-403`, `ftz_tier_a_item`: one call per candidate of `ftx_decode_candidate_tier_a` (`native/ft8_lib_build/patched/ft8/decode.c:825-855`).
- That function runs `ft8_extract_likelihood`, then a degenerate guard, then `ftx_normalize_logl`, then BP (no OSD), then CRC-14.

**The LLR layout:** `ft8_extract_likelihood` (`decode.c` ~`:398-415`) writes data symbol `k` (0..57) to bits `3k .. 3k+2`. Data symbol `k < 29` is on-air symbol `k + 7`, just after the first Costas block. So **"the first n data symbols" are LLR bits `0 .. 3n-1`**.

**The flags** (`ftz_decoder.h:39-50`): in use are 1, 2, 4, 8, 16, 32, 64, 128 (PROBE), 256 (QSO_AP) and 512 (PRIMARY_UNGATED). The next free bit is **1024**.

## 1. Requirements

- **R1. The native retry.** Add `FTZ_FLAG_START_RETRY = 1024`. When it is set, and **only in round 0**, a candidate on which tier A failed and whose `cands[i].score ≥ FTZ_START_RETRY_MIN_SCORE` is retried, in this order, for n = 4, 8, 12, 16, 20:
  - extract the likelihoods exactly as tier A does; set LLR bits `0 .. 3n-1` to 0; then **apply the degenerate guard, normalise, run BP with tier A's iteration count, and check the CRC**. That is the same sequence as `ftx_decode_candidate_tier_a`, with the zeroing inserted **before** the normalisation, which is how the desk did it.
  - The **first** CRC-valid word is the candidate's tier-A result: `ok_a[i] = 1`, the payload in `msgs[i]`.
  - From then on it is treated exactly as a tier-A decode: de-duplication, the `known` list for tier B, SNR through `ftz_snr_db`, publishing.
- **R2. The threshold.** `FTZ_START_RETRY_MIN_SCORE = 14`, a compile-time constant beside the flag.
  - Source (HK-038): QA's measured 10th percentile of the G5 targets' candidate sync score (GATE-SEP / STRONG-RESCUE live-scale tables, 2026-12-12). It keeps about 90 % of the targets and cuts the retries to the strong-only set (62,510 of 337,472 round-0 failures on the night).
  - QA's (k) confirms that the probe CAND score and `cands[i].score` are the same quantity and scale. If they are not, QA states the equivalent value.
- **R3. Accounting.** A start-retry decode is marked, so the replay can count it: a stats counter (`n_start_retry`, published decodes only) and the probe outcome, where the probe already distinguishes tiers.
  - No new UI and no change to the published row format.
- **R4. The config key.** Add `decoder.startCutRetry` (bool, **default false**), wired like `decoder.coherentFallbackPrimaryUngated`: `DecoderConfig`, the `Ft8Decoder` setter and read-back, the `Program.cs` wiring at start and on config change, and the flag at both lean call sites.
  - QA's (k) confirms the call sites at the stated commit (the full-window cycle and the partial pass both run round 0, so both carry the flag).
- **R5. Nothing else changes.** Flag off: round 0 is **byte-identical** to today. T1, tier B, CQ-AP, QSO-AP, the residual rounds and the cross-cycle stage are untouched. Bump the shim number.

## 2. Tests (unit only; the Developer writes them)

- **T1.** Flag off: the outputs are byte-identical to the current build on the existing test vectors (the existing tests stay green).
- **T2.** A synthetic `Q`-call FT8 signal whose first 12 data symbols are replaced by noise, at a level where tier A fails:
  - flag off: not decoded;
  - flag on: decoded, with the true message, counted in `n_start_retry`.
  - QA's review checks that the off case really fails tier A. Otherwise the test proves nothing.
- **T3.** The same signal with its candidate score forced below 14 (or a weaker copy): flag on, not retried, not decoded.
- **T4.** Flag on, with a signal that tier A decodes anyway: the result and the counter are unchanged (`n_start_retry` = 0). No duplicate is published.
- **T5.** Config: key absent → false; true and false round-trip; a config change reaches the decoder before the next cycle (mirror the T1-ROUND0 tests).

## 3. The one replay (QA tooling, under 2 h, no go needed)

The whole night `20261205_2153` on **our capture**, in order, with the night's settings, the new build, **flag OFF** and **flag ON**. This is the same harness as T1-ROUND0's replay (`2026-12-06-1822`). Report, as counts:
- matched gained and lost, all SNRs and above −10 dB;
- the ours-only rise, split into (i) text WSJT-X decoded anywhere in that cycle, and (ii) **no trace** in WSJT-X's cycle;
- `n_start_retry` published;
- CPU-s per cycle and `last_p95`, both arms;
- **reference figures:** the desk expects about +54 on isolated strong rows (more if crowded rows gain; not measured), and a no-trace rise of at most about 6–12. **No bar:** the Captain decides from the numbers. For context, T1-ROUND0 was set ON at +423 matched against +153 no-trace.

## 4. QA steps

1. (k) on §0 and §1 before the handoff: the score scale, the call sites, the flag bit, and whether the tier-A item knows the round.
2. HK-039 review record.
3. `pre_merge_check` once, in a new scratch worktree.
4. §3's replay.
5. The combined PR with today's rulings. The Captain sets the default from the replay.

## 5. Predictions (blind; ledger section "START-CUT")

| # | prediction | P | class |
|---|---|---:|:---:|
| SC1 | the ON arm's net matched gain is ≥ +54 | 0.55 | H |
| SC2 | the ON arm's no-trace ours-only rise is ≤ 15 | 0.60 | C |
| SC3 | CPU per cycle changes by under 2 % | 0.75 | C |
| SC4 | `n_start_retry` published is ≥ 100 | 0.45 | H |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
