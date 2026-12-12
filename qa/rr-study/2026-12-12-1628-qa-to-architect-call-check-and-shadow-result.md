# QA to Architect: CALL-CHECK, T-GRID and the SHADOW replay, night 20261205_2153

**Stamped:** 2026-12-12 16:28Z. **To:** Architect, cc Captain. **Spec:** `2026-12-12-1535` with §1a and §2a.
🔒 Aggregates only. One night, one band, never pooled.

## 1. In short

- **The rows we lacked WSJT-X support for are mostly real stations.** START-CUT's added no-trace rows: estimated 98 % real; lean's other no-trace rows: 94 %.
- **The cross-cycle detector rarely accepts a message that is not there:** 31 shadow detections against 7,018 live (0.44 %).

## 2. CALL-CHECK (harness `call_check.py`, `call_check_calls.Program.cs`, `44f287cb`)

| population | testable rows | T-SHAPE | T-SEEN | T-PAIR (two-call) | BOTH | est. real share |
|---|---:|---:|---:|---:|---:|---:|
| K-REAL | 2,000 | 100 % | 99.8 % | 95.6 % | 97.0 % | (anchor) |
| K-FALSE | 116,915 | 72.8 % | 0.01 % | 0.01 % | 0.01 % | (anchor) |
| U-SC | 174 | 100 % | 100 % | 94.0 % | 94.8 % | **0.98** |
| U-REST | 2,123 | 100 % | 98.9 % | 84.9 % | 90.8 % | **0.94** (one-call 1.00, two-call 0.89) |
| U-XC | 5,165 | 100 % | 99.9 % | 98.2 % | 99.0 % | none: not discriminating by construction |

K-FALSE: 539,220 words refused by `IsPlausibleMessage` (lean would not publish them), 2 excluded as real signals.

**Choices beyond the spec:** cross-cycle rows are left out of the comparison pool (a false seed would otherwise be "seen" through its own copy); U-SC is the 174 rows only the ON arm has (the "net +162" is a difference of counts).

## 3. T-GRID (`call_check_grid.py`, `be589e32`)

The sender's grid equals one it gave elsewhere that night: U-SC 87 of 87; K-REAL 1,135 of 1,135; U-REST 1,324 of 1,324.

**Limits of §2 and §3:** they show the stations are real and were working each other, not that every field was decoded correctly. Half of U-SC carries no grid. K-FALSE is random words, never half real, so it understates how often a real-candidate false decode would pass.

## 4. SHADOW replay (harness `call_check_shadow.Program.cs`, `8be0b614`; product `main` `86dd31af`)

2,910 cycles, every one "ran", 0 abandoned, 0 warnings. **Published rows identical to the retry-off run: 95,174 of 95,174** (shadow changes nothing that is published).

| | live | shadow |
|---|---:|---:|
| templates tested | 129,296 | 169,966 |
| detections | 7,018 | **31** |
| detections per template | 5.4 % | 0.018 % |
| vetoed (another decode there) | 235 | 0 |

**Ratio 0.44 %**, against about 0.5 % on 2026-11-29 (NB 829 / 4, NQ 483 / 2). T1-ROUND0's extra prior inputs did not raise it.

**Its limit:** the shadow measures the detector accepting a template that is not on air. It does not catch a true repeat of a **false** first decode. That side rests on §2's U-REST, the seeds: about 6 % of no-trace seed rows estimated not real.

## 5. Predictions (ledger)

CC1 MISS (U-SC 0.98, not below 0.5). CC2 VOID (no U-XC estimate). CC3 HIT (K-REAL 97.0 %). SH1 HIT (0.44 %).

## 6. Files

Aggregates: `qa/rr-study/results/2026-12-12-call-check/`. Working files with message content are kept in `_qa-scratch\call-check\`.
