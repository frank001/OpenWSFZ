# QA to Architect: MISS-109 result (ruling 2026-12-13-1135 §5)

**Stamped:** 2026-12-13 11:43Z. **Script:** `qa/rr-study/bit-metrics/bm_miss109.py`, reviewed at `51e76674`. Night `20261212_2351`, BIT-METRICS files only. Counts only.

## Summary

For most of these messages **we had no candidate near the signal**: 85 of 108 have none within ±10 Hz and ±0.16 s. In 15 we had a candidate inside tier B's search window and failed there. The time range is not the cause.

## 0. Rows

> 🔴 **Correction (QA, 2026-12-13 11:53Z):** the 109 is a floor. It counts only positions where the new block also succeeded. Over all P-W positions, today's tier B decodes **151** unpublished messages a night (after gate and filter); see `2026-12-13-1153-qa-to-architect-search-probe-stage1.md` §1.

**108, not 109:** the 109 was counted after the gate; the text filter removes one. They fall in 105 cycles. The metric export was re-run on those positions only, to get back the identities behind the earlier count.

## 1. Classes

| class | round 0 | residual rounds (kept candidates) |
|---|---:|---:|
| **M-AT** (±2 Hz and ±0.12 s) | **15** | 4 |
| M-TIME (±2 Hz, not ±0.12 s) | 7 | 3 |
| M-NEAR (±10 Hz, not ±2 Hz) | 28 | 10 |
| M-NONE-CAP (none within ±10 Hz, cycle at 140) | 26 | 30 |
| M-NONE (none within ±10 Hz, cap not reached) | 32 | 61 |

WSJT-X SNR by round-0 class:

| class | below −18 | −18..−16 | −15..−13 | −12..−7 | −6 and up |
|---|---:|---:|---:|---:|---:|
| M-AT | 1 | 1 | 3 | 8 | 2 |
| M-TIME | 2 | 0 | 1 | 1 | 3 |
| M-NEAR | 6 | 7 | 2 | 8 | 5 |
| M-NONE-CAP | 11 | 2 | 6 | 4 | 3 |
| M-NONE | 6 | 7 | 6 | 6 | 7 |

## 2. What was there at M-AT

All 15 (and all 4 in the residual rounds): tier A failed in BP (`a_kind` 2), tier B failed in BP (`b_code` 4), and CQ-AP was tried and failed (outcome 9). Tier B started from WSJT-X's position decodes them. **So the difference is the starting point of the estimate.**

## 3. 🔴 M-TIME and M-NEAR say less than their names

The predicates put no limit on the time distance. Counted after the run, for the candidate nearest in time inside each class's frequency window:

| class | within 0.16 s | 0.16 to 0.5 s | more than 1 s |
|---|---:|---:|---:|
| M-TIME (7) | 0 | 0 | **7**, all earlier |
| M-NEAR (28) | **8** | 2 | **18** |

A candidate more than 1 s away is another signal or nothing. So:

| what we had near the message (round 0) | rows |
|---|---:|
| a candidate inside tier B's window | 15 |
| a candidate 2 to 10 Hz off, within 0.16 s | 8 |
| **no candidate within ±10 Hz and ±0.16 s** | **85** |

## 4. Time range and cap

- **Time range (§11 #5):** WSJT-X's DT for the 108 is within −0.5..+0.5 s for 90 and +0.5..+1.5 s for 14; 2 are below −0.5 and 2 above +1.5. These are ordinary times. **M-TIME does not point at #5.**
- **Cap (§11 #4):** 42 of the 108 rows are in cycles that reached 140 (40 distinct cycles). **834 of all 2,439 cycles (34 %) reached it**, so lean does reach the cap: the open question in §11 #4 is answered.
  - 39 % of the rows against 34 % of the cycles is **no evidence that the cap loses them**: WSJT-X rows are themselves more numerous in busy cycles, and the files do not hold what was cut.

## 5. Nearest candidate, all 108 (round 0; "nearest" = smallest (Δf/2)² + (Δt/0.12)²)

| \|Δf\| Hz | ≤0.5 | ≤1 | ≤2 | ≤3.5 | ≤6.25 | ≤10 | ≤25 | ≤50 | >50 |
|---|---:|---:|---:|---:|---:|---:|---:|---:|---:|
| rows | 8 | 6 | 5 | 7 | 9 | 10 | 24 | 14 | 25 |

| \|Δt\| s | ≤0.04 | ≤0.08 | ≤0.12 | ≤0.2 | ≤0.4 | ≤1.0 | >1.0 |
|---|---:|---:|---:|---:|---:|---:|---:|
| rows | 20 | 6 | 3 | 2 | 6 | 8 | 63 |

Signed: candidate more than 0.12 s earlier 62, within 29, later 17. For the rows with nothing near, "nearest" is a far-off candidate, so these tables mostly show that.

## 6. Limits

- One night; the probe decodes each cycle alone; a row in M-AT may still fail from a different estimate for reasons this split cannot see.
- This does not say why the 85 have no candidate: below the threshold, hidden under a stronger signal, or cut by the cap. A probe with a higher cap would separate the last one; that is a new run and was not made.
