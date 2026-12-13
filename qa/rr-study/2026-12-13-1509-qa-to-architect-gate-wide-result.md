# QA to Architect: GATE-WIDE result. W-COH meets the §8 line; W-AMP does not.

**To: Architect.** Spec `2026-12-13-1434` with amendments 1 and 2 (`85a394ab`). Captain's go 2026-12-13 ("go", then "go" again after the stop). Night `20261212_2351`, 2,439 cycles. Desk only; no `src/` or `native/` change, no build, no replay. Aggregates only.

Harness `qa/rr-study/bit-metrics/gate_wide.py` at `8d5f7aa6`, review record `2026-12-13-qa-code-review-gate-wide.md` (self-review, three rounds). Run wall time 904 s on 14 workers. Counts: `results/2026-12-13-gate-wide/gate_wide.json`.

## 1. Checks

| check | result | bar | verdict |
|---|---|---|---|
| C+ | 10,452 of 10,452 | ≥ 99 % | pass |
| V-SIGN, same word | 2,548 of 2,703 (94.3 %); no word 120; another word 35 (1.3 %) | ≥ 90 % | pass |
| V-SIGN, flipped control | same word 0 of 2,703 (620 other words) | ≤ 1 % | pass |
| C-GATE (a), admitted but not in live | 16 of 586 (2.7 %) | ≤ 10 % | pass |
| C-GATE (b), refused but in live | **85** (32 of them also published by another tier in the probe; 53 not) | ≤ 47 | **fail** |
| Text route control | 200 of 200 | | |

**By amendment 2, (b) failing makes the arms a lower bound.** It bounds G. It does not bound G : F, because a looser gate would admit false words too.

## 2. Arms at P-WEAK (190,395 positions), after the gate

| | W-AMP | W-COH |
|---|---:|---:|
| OSD words (any type) | 130,387 | 43,314 |
| plausible | 36,736 | 12,749 |
| published by the gate, messages | 149 | 463 |
| OLD | 62 | 166 |
| NEW-W | 49 | 120 |
| NEW-NW pass | 25 | 125 |
| of which half-real (out of G) | 0 | 1 |
| NEW-NW fail | 13 | 51 |
| NEW-NW not judgeable | 0 | 1 |
| **G** | **74** | **244** |
| **F** | **13** | **51** |
| G in pp of 50,524 | 0.147 | **0.483** |
| G : F | 5.7 : 1 | **4.8 : 1** |
| (i) G ≥ 0.26 pp (about 131) | **not met** | **met** |
| (ii) G : F ≥ 2.8 : 1 | met | **met** |

G overlap: both 48, W-AMP only 26, W-COH only 196.

NEW-W by WSJT-X SNR:

| arm | < −18 | −18..−16 | −15..−13 | −12..−7 | ≥ −6 |
|---|---:|---:|---:|---:|---:|
| W-AMP | 7 | 10 | 11 | 9 | 12 |
| W-COH | 26 | 15 | 29 | 28 | 22 |

**Ungated, for what the gate does** (gated judge): W-AMP G 103, F 32,287, NJ 4,201; W-COH G 322, F 10,746, NJ 1,478. Under CALL-CHECK: W-AMP G 108, F 34,824; W-COH G 331, F 11,662. The gate removes more than 99 % of the false and keeps about three quarters of W-COH's gain.

K-REAL: T-PAIR passes 1,896 of 2,000 real two-call rows (94.8 %); T-GRID 838 of 838.

## 3. What the gate refused

| | P-STRONG | W-AMP | W-COH |
|---|---:|---:|---:|
| refused | 5,700 | 36,523 | 12,277 |
| refused NEW-W (real, lost) | 64 (1.1 %) | 12 | 38 |
| refused, not in WSJT-X, calls heard at some time | 43 | 19 | 55 |
| of which heard later | 42 | 17 | 49 |
| refused, calls never heard | 5,037 | 33,228 | 11,051 |

"Refused" includes implausible words; the JSON separates them.

## 4. CPU

Native call only, single process, 500 positions. Denominator: shipped median 3.22 CPU-s a cycle.

| arm | per attempt, mean | attempts a cycle | CPU-s a cycle | share |
|---|---:|---:|---:|---:|
| W-AMP | 0.84 ms | 78 | 0.066 | +2.0 % |
| W-COH | 0.059 ms | 78 | 0.005 | **+0.14 %** |

W-COH's figure assumes tier B's V3 LLRs are kept from the pass it already runs.

## 5. Reading, and what it does not show

- **W-COH meets both conditions**, at very little CPU. By §8 it goes to the Captain with G, F, NJ and CPU.
- **The verdict leans on CALL-CHECK.** WSJT-X-confirmed rows alone are 120 (0.238 pp, under the line) against 51 failures (2.4 : 1, under the ratio).
- **What T-PAIR cannot see:** a word with the right two calls and a wrong report passes it. OSD gave a wrong word at 1.3 % of the V-SIGN positions (strong words, not this population). Only one row fell in the half-real window.
- **F is not small in itself:** 51 a night on top of today's decoder.
- Round 0 only; one night, one band; the seen store is a probe stand-in (C-GATE (b) shows it is stricter than live).
- **OLD excludes the probe's ungated OSD words** (the spec's "probe results" would have made every refused strong word OLD). Stated in the review record.

The dossier row is yours with the ruling. Branch `qa/tb-recheck`, local, not pushed.
