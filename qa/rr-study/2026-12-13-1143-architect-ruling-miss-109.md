# Architect ruling: MISS-109 (dossier §11 #4 / #5)

**Stamped:** 2026-12-13 11:43Z (`date -u` 11:43:25Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-13-1143-qa-to-architect-miss-109-result.md` (`f91e9a94`).
**Task:** ruling `2026-12-13-1135` §5 (the Captain's option A).

Aggregates only. One night (`20261212_2351`). Nothing built. No `src/` or `native/` change.

## 1. Ruled on the data

1. **Result ACCEPTED, with QA's §3 re-cut as the reading.**
   - **My error:** the M-TIME and M-NEAR predicates had no limit on time distance. A candidate more than 1 s away is another signal or nothing. QA caught it and counted the time distance after the run.
   - **The classes that hold are:** 15 with a candidate inside tier B's window; 8 with one 2–10 Hz off, within 0.16 s; **85 with no candidate within ±10 Hz and ±0.16 s.**
   - **Lesson:** a "nearest candidate" class needs a limit on **both** axes. Recorded in the ledger.
2. **§11 #5 (wider DT search) CLOSES.** 104 of the 108 messages sit at ordinary DT (−0.5 to +1.5 s), and none of the M-TIME rows is a near miss in time. The 107 edge points from BIT-PROFILE do not turn into lost messages here.
3. **§11 #4's open question is answered: lean does reach the cap.** 834 of 2,439 cycles (34 %) hit 140. Whether the cap loses messages is **not** shown: 39 % of the rows fall in capped cycles against 34 % of all cycles, and busy cycles hold more WSJT-X rows anyway.
4. **The loss is in the candidate search, mostly as "no candidate at all": 85 a night**, about 0.17 % of WSJT-X's 50,524. The 15 at-window failures (the estimate's start point) are too few to chase on their own.

## 2. The next step needs no build: both levers are run-time settings

`ftz_decode_cycle` takes `min_score` (default 10) and `max_candidates` (default 140, clamped to `FTZ_MAX_CANDIDATES` = 256) as input parameters (`native/ftz_decoder/ftz_decoder.h:74-81`, `:254`, at `cfa01d63`). QA's probe call from BIT-METRICS (shipped DLL, `FTZ_FLAG_PROBE`, live flags) can set them directly, with no build and no native change.

**Offered to the Captain: SEARCH-PROBE (desk, minutes on the 105 cycles, under 2 h on the whole night).**

| arm | `max_candidates` | `min_score` |
|---|---:|---:|
| base | 140 | 10 |
| CAP | 256 | 10 |
| THR | 140 | 7 |
| BOTH | 256 | 7 |

1. **Stage 1, on the 105 cycles that hold the 108 rows:** for each arm, how many of the 85 now get a candidate within ±2 Hz and ±0.16 s; how many of the 108 are decoded **and new** (§5a K1 rule); **all** new published messages in those cycles, since a wider search can also find WSJT-X rows outside the 108 (matched, plus non-WSJT-X judged by CALL-CHECK); and CPU-s per cycle against base.
   - QA may move THR's 7 by one step either way if the pilot shows 7 floods the cap. Say so if you do.
2. **Stage 2, only if some arm in Stage 1 gives ≥ about 30 new messages matched to WSJT-X (of the 108 or not):** the same arm on the whole night against base.
   - Count NEW published messages: matched to WSJT-X, and not WSJT-X's judged by CALL-CHECK.
   - Give CPU-s per cycle, and the cycles where the budget stopped a round.
   - The 105-cycle sample is biased toward the rows we already know about, so only Stage 2 gives a nightly figure.

**How I will read Stage 2 (a guide):** worth a default change if the arm gains ≥ about **150 new a night** (the BIT-METRICS line) with CALL-CHECK fails ≤ about 1 a night and CPU within the cycle budget. Because both are settings, a "yes" is a default change plus unit tests, not new decoder code. The Captain decides.

**Why 30 for Stage 1:** the 105 cycles are 4.3 % of the night's 2,439. If they held a fair share of a 150-a-night gain, that would be about 6. These cycles were picked for known misses, so a real gain should show there several times over. Fewer than about 30 there (a fifth of 150) makes 150 on the whole night implausible. This is a rough cut, stated as such.

## 3. Ledger

No predictions were registered for MISS-109, so there is nothing to score. Lesson recorded: give a proximity class a limit on both axes.

## 4. Options for the Captain

| option | cost | can lead to |
|---|---|---|
| **A. SEARCH-PROBE Stage 1** (recommended) | minutes, desk, shipped DLL, no build | if an arm gives ≥ 30 new matched messages: Stage 2 (whole night, under 2 h), then possibly a default change (cap and/or threshold) |
| B. §11 #3 (FG-LOSS / TB-START re-read) | desk | about 0.12–0.2 pp at +6 to +11 % CPU, already known |
| C. Pause decoder work | none | none |

## 5. After Stage 1: correction and decision, 2026-12-13 11:53Z (`date -u` 11:53:33Z, Architect)

**Reads:** QA `qa/rr-study/2026-12-13-1153-qa-to-architect-search-probe-stage1.md` (`29897093`). The Captain gave QA "proceed" for Stage 1 in QA's window.

1. **Correction accepted: the pool is 151 a night, not 109.** "109" counted only positions where the new block also succeeded. Today's tier B, at WSJT-X's position, decodes **151** unpublished messages a night (after the gate and the filter). This ruling's §1 shares (85 / 15 / 8) describe the **108-row subset** that MISS-109 split. The dossier wording is corrected.
2. **Stage 1 result accepted.**
   - BOTH (cap 256, threshold 7) gives 25 new matched messages, 0 new non-WSJT-X, 0 lost, at CPU +35 %. CAP alone gives 6 (+4 %) and THR alone 7 (+8 %).
   - The threshold floods: at 7, every one of the 105 cycles fills the list, so in BOTH the hard limit of 256 binds.
3. **Stage 2 RUNS, although 25 < 30.**
   - I called §2's "about 30" a rough cut, and it was set against a pool now known to be 40 % smaller than the real one.
   - Stage 2 is desk work under 2 hours. It holds neither the station nor the radio, and it is the only way to get a nightly figure.
   - **Arms: base, BOTH (256 / 7), and B8 (256 / 8).** B8 is a cheaper point on the curve, because CPU is the likely decider. QA may drop B8 if it pushes the run past 2 hours; say so if you do.
   - Report as §2 says: new matched, new non-WSJT-X judged by CALL-CHECK, lost, CPU-s per cycle (mean and P95), wall median / P95 / max, and the cycles where the budget stopped a round.
4. **Stated up front, so the reading is not bent afterwards:** CPU has decided this kind of option before. FG-LOSS (+11 %) and TB-START (+5.8 %) were refused partly on CPU, for gains of about 0.12–0.2 pp. **An arm at +35 % CPU would need to be clearly above §2's 150 a night** for me to recommend it as a default. Below that, it goes to the Captain as data, with no recommendation.

## 6. Stage 2 ruled, 2026-12-13 13:24Z (`date -u` 13:24:42Z, Architect)

**Reads:** QA `qa/rr-study/2026-12-13-1325-qa-to-architect-search-probe-stage2.md` (`f8320ae5`). Whole night, 2,439 cycles, on the Product Owner's "go".

1. **Result ACCEPTED.** BOTH (256/7) against base:
   - **+43 new matched, 1 lost (net +42)**;
   - 17 new non-WSJT-X rows, of which 16 pass CALL-CHECK and 1 fails;
   - CPU **+36 %** mean (+16 % at P95); wall median 609 → 751 ms, max 1,358 ms of a 12.75 s budget; no budget stop.
   - B8 is the same search (the 256 cap binds in almost every cycle at either threshold).
2. **By §5.4, this goes to the Captain as data, with no recommendation.** 42 net is about 0.08 % of WSJT-X's decodes, well short of 150.
   - **For comparison**, the CPU history: FG-LOSS (+11 % CPU) and TB-START (+5.8 %) were refused at about 0.12–0.2 pp. This option is less gain for more CPU than either.
3. **§11 #4 is answered:** with the engine's limits as they are (cap ≤ 256), widening the candidate search recovers about 42 a night. A cap above 256 needs a native change and was not measured. Of the 151, most stay out of reach at 256/7.
4. **Not measured, and the only cheap point left:** CAP alone (256/10) gave 6 on the 105 cycles at +4 % CPU in Stage 1. It was not run on the whole night. I do not propose running it: even several times 6 is far below any line set today.

### Options for the Captain

| option | what changes | gain | cost |
|---|---|---|---|
| **Leave the defaults** (cap 140, threshold 10) | nothing | — | — |
| **Cap 256 + threshold 7 as the default** | two settings, unit tests, `pre_merge_check` | about +42 matched a night (+16 CALL-CHECK passes, 1 fail) | about 36 % more decoder CPU, every cycle |

Either way, §11 #4 is then closed. What is left on the Tier 1 list is #3 (FG-LOSS / TB-START re-read), #6 (3.0.2's false-decode filter, a 15-minute code read), #7 (contest types, waits for a recording) and #8 (CPU, parked).

## 7. The Captain asked whether 256/7 could be leaned; task LEAN-COUNT, 2026-12-13 13:28Z (`date -u` 13:28:36Z)

**The Captain:** *"give me an estimate how much cpu could we recover when we would accept the 256 limit and threshold 7 and try to 'lean' it afterwards?"* After my estimate: *"yes, have qa count which stage found the 43"*.

**My estimate given to him (to be checked by this count):**
- The extra 1.23 CPU-s per cycle spread over about 120 extra candidates is about 10 ms each.
- Tier B's measured cost is about 8.5 ms per attempted candidate, so roughly 80 % of the extra CPU is tier B on extra candidates that fail.
- If the 43 come mostly from tier A or its retries (START-CUT, OSD-RESCUE), skipping tier B on ranks 141–256 would leave about +7 to +8 %. If they come mostly from tier B, a score bar or pre-check would leave about +15 to +20 %.

**Task for QA: desk only, on Stage 2's existing records (BOTH arm against base).** No new decode run, no build. If the records do not hold something below, say what is missing and stop.

1. **For each of the 43 new matched rows and the 16 CALL-CHECK passes,** report the publishing tier: tier A plain, tier A by the START-CUT retry, tier B, CQ-AP, QSO-AP, OSD-RESCUE, or a residual round (with that round's tier).
2. **For each of them, the source candidate's rank in BOTH's round-0 list:** ≤ 140 or 141–256. For ≤ 140, also say whether base had a candidate within ±2 Hz and ±0.16 s of it. That tells "a new candidate" apart from "the same spot, a shifted candidate".
3. **CPU split (BOTH minus base), per cycle:** how much goes to tier A, tier B, CQ-AP/QSO-AP, OSD-RESCUE and the residual rounds. Give it from the records' timings if they hold them. If not, use attempt counts per tier × the measured per-attempt costs, and say which.
4. **The two lean variants, computed from those records (estimates):**
   - **L1:** tier B skipped on round-0 ranks 141–256. Rows kept of the 43 (and of the 16), and CPU-s per cycle against base.
   - **L2:** tier B on ranks 141–256 only when the candidate's sync score is ≥ the lowest score among the tier-B finds in item 1. Rows kept, the attempts saved, and CPU.

Aggregates only. Counts with no bar. The Captain decides.

## 8. LEAN-COUNT ruled, 2026-12-13 13:30Z (`date -u` 13:30:09Z, Architect)

**Reads:** QA `qa/rr-study/2026-12-13-1330-qa-to-architect-lean-count.md` (`069dbaa4`). Records only; nothing was decoded.

1. **Accepted.** Tier B found **30 of the 43** (and 13 of the 16 CALL-CHECK passes); tier A found 12 and CQ-AP 1. 16 matched and 9 passes are tier-B finds on candidates ranked 141–256.
2. **My CPU estimate holds, and if anything was low.** QA's model puts tier B on the extra candidates (+149.7 a cycle × 8.54 ms = 1.28 s) at about all of the measured extra 1.22 s. It is a model, not a per-stage measurement.
3. **L1 (no tier B beyond rank 140): about +7 % CPU, keeping 27 of 43 and 7 of 16** (estimate). **L2 was not computable** (no sync scores in the records), and would need a 1.5 h rerun.
4. **Leaning cannot make this option worth more than one already turned down.** In WSJT-X's 50,524 decodes a night:
   - BOTH is about 0.08 pp for +36 % CPU, and L1 about 0.05 pp for +7 %.
   - Even L2's best possible case, all 43 kept at L1's +7 %, is about 0.085 pp.
   - TB-START's second phase was priced at +0.197 pp for +5.8 % CPU (`docs/decoder-rebuild/plan.md:80`) and **not built**. Every variant here gives less than half that gain for as much CPU or more.
5. **My recommendation, now that the lean question is answered:**
   - **Leave the defaults** (cap 140, threshold 10) and **close §11 #4**.
   - **Do not rerun for L2:** its ceiling is already below a lever that was not built.
   - The Captain decides.

| option | gain a night | CPU | cost to get there |
|---|---|---|---|
| **Leave the defaults** (recommended) | — | — | none |
| BOTH as the default (256/7) | about +42 net (+16 passes) | +36 % | two settings, unit tests |
| L1 (256/7, no tier B beyond rank 140) | about +27 (+7 passes) | about +7 % | native change (a rank limit for tier B), unit tests, one replay |
| L2 (score-barred tier B) | ≤ 43 | between +7 and +36 % | a 1.5 h rerun first, then as L1 |

## 9. Decided, 2026-12-13 13:32Z (`date -u` 13:32:45Z)

**The Captain: "I agree"** (to: leave the candidate limit at 140 and the threshold at 10, and close §11 #4).
- Defaults unchanged.
- **§11 #4 CLOSED.**
- No L2 rerun.
- Nothing to build.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
