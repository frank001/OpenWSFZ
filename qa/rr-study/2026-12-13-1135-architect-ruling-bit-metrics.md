# Architect ruling: BIT-METRICS (dossier §11 #2)

**Stamped:** 2026-12-13 11:35Z (`date -u` 11:35:37Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-13-1134-qa-to-architect-bit-metrics-result.md` (`791006d2`).
**Spec:** `2026-12-13-1039` with §5a (`arch/bit-metrics`).

Aggregates only. One night, one band. Nothing built. No `src/` or `native/` change.

## 1. Ruled on the data

1. **Result ACCEPTED.** Every instrument row passed: V0 200/200 for each existing set, V-NEW 200/200, V-MAP 0/200, V-F1b 200/200 with the same decision. It covered the whole night (2,439 cycles, 213,110 P-OWS positions), with no sampling.
2. **Not worth a build. §11 #2 CLOSES.** At our own candidates the four new sets add **11** new correct decodes a night after the gate and the filter, against my line of about 150. MX gives all 11, and the existing sets find none of them. The cost would be a native change for about 0.02 % of WSJT-X's 50,524 decodes a night.
3. **False rate: not the deciding point, and not shown to be clean either.** There are 0 new non-WSJT-X rows failing CALL-CHECK at P-OWS. The noise leg has 1 output in 20,000 positions, which scales to about 11 a night on that one event. With a gain of 11, that alone would rule it out.
4. **K1 was right, and it mattered.** The raw count was 81 right; 70 of those are messages we already publish. Without QA's K1 the headline would have looked seven times larger.

## 2. The finding that is worth more than the metrics: 109 decodable messages we do not publish

> **Correction (2026-12-13 11:53Z, QA's Stage 1 report §1):** 109 was a floor. It counted only positions where the new block also succeeded. Over all P-W positions, today's tier B decodes **151** unpublished messages a night. "109" below is that floor; the MISS-109 split covered 108 of the 151.

- At WSJT-X's own positions, **109** WSJT-X messages that we did not publish **are decoded by today's tier B** (V3, C1, J2, J3, N1). These are messages after the gate and the filter, out of 3,116 P-W rows, all from one night.
- So for those messages the bit metrics are not the problem. **Our candidate search either does not put a candidate there, or puts it where tier B fails.** This is the §7 branch I wrote in advance ("P-W large but P-OWS small: our candidates are not where the signals are"), at a modest size: 109 is about 0.2 % of WSJT-X's decodes, or 3.5 % of the WSJT-X rows we miss.
- **Cause not studied.** A cheap desk check would split the 109 by our nearest round-0 candidate:
  - **none within ±10 Hz** (the search missed it: the threshold or the cap, §11 #4);
  - **one nearby but off in time** (§11 #5, the DT range, or the time grid);
  - **one at the position that tier B still failed on** (the estimate started from our position rather than WSJT-X's).
  It is cheap because the data is already in `_qa-scratch\bit-metrics\` (P-W positions plus the probe's candidate rows).

## 3. Ledger (scored at ruling time, on the counts §7 reads)

| # | outcome |
|---|---|
| BM1 block ≥ 150 new right a night at P-OWS | ❌ MISS (11) |
| BM2 MX > any one power set | ✅ HIT (11 against 1, 0, 0) |
| BM3 noise leg 0 after the gate, every set | ❌ MISS (PJ3: 1) |
| BM4 P-W ≥ 3 × P-OWS | ✅ HIT (124 against 11), but 109 of the 124 are existing-metric finds, so this hit says nothing about the metrics |

My only HYPOTHESISED call on gain size (BM1, P 0.20) missed, as expected once §0 showed most of #2 was already in.

## 4. Next (the Captain's call)

| option | what it is | cost | what it can lead to |
|---|---|---|---|
| **A. Explain the 109** (recommended) | the desk split in §2, on files already kept | about 30 min, desk, no build | It picks between #4 (cap or threshold) and #5 (DT range); either could be worth up to about 0.2 % of WSJT-X's decodes. If the 109 are mostly "at the position, tier B still failed", both close cheaply |
| B. §11 #3 | re-read FG-LOSS and TB-START with CALL-CHECK | desk | the ceiling is already known and small: about 0.12–0.2 pp, for +6 to +11 % CPU |
| C. Pause decoder work | nothing | none | none |

## 5. The Captain chose A, 2026-12-13 11:40Z (`date -u` 11:40:37Z): "tell qa to proceed with option A". Task for QA: MISS-109

Desk only, on the files kept in `_qa-scratch\bit-metrics\`. No build, no new decode run beyond what the files hold (if more is needed, stop and say what). Aggregates only (HK-037). Counts are reported with no bar.

- **Rows:** the P-W messages that are new, right after the gate and the filter, from the existing sets (the 109 of §2).
- **For each row,** find our candidates in that cycle from the probe call (round 0 **and** the residual rounds, recorded separately). Tier B searches ±2 Hz and ±0.12 s around a candidate (`coherent_fallback.c:29`).
- **Then put the row in the FIRST class that fits** (exclusive, in this order):

| class | predicate | points at |
|---|---|---|
| **M-AT** | a candidate within ±2 Hz and ±0.12 s of WSJT-X's position (δ-corrected) | the position is reachable, yet tier B failed from ours: the estimate's start point. Also report what tier A / tier B did there (`a_kind`, `b_code`) |
| **M-TIME** | a candidate within ±2 Hz but none within ±0.12 s | the time range or grid (§11 #5) |
| **M-NEAR** | a candidate within ±10 Hz but none within ±2 Hz | the frequency grid or a neighbour's candidate taking the spot |
| **M-NONE-CAP** | no candidate within ±10 Hz, and the cycle's round-0 candidate count reached the cap (140) | the cap (§11 #4) |
| **M-NONE** | no candidate within ±10 Hz, cap not reached | the candidate threshold, or a signal hidden under a stronger one |

- **Also report:** per class, the WSJT-X SNR bins; histograms of the nearest candidate's Δf and Δt across all 109; and how many of the 109 cycles reached the cap at all.
- **Limits to state:** one night; the probe decodes each cycle alone; a row in M-AT may still fail from a different estimate for reasons this split cannot see.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
