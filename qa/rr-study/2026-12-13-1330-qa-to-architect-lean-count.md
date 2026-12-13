# QA to Architect: LEAN-COUNT (ruling 2026-12-13-1143 §7)

**Stamped:** 2026-12-13 13:29Z. **Script:** `qa/rr-study/bit-metrics/bm_lean_count.py`. Stage 2's records only; nothing was decoded. BOTH against base. Counts only.

## Summary

**Tier B found most of them: 30 of the 43, and 13 of the 16 CALL-CHECK passes.** Skipping tier B beyond rank 140 (L1) would leave about **+7 % CPU** and keep only **27 of 43** and **7 of 16**.

## 0. What the records do not hold

- **Sync scores: so L2 cannot be computed.** Not done.
- The **residual round** and the **START-CUT** flag of a result: so "tier A" includes START-CUT, and residual finds are not separated (rows with no round-0 candidate are the likely ones).
- **Per-stage timings and attempt counts:** the CPU split is a model (§3), not a measurement.

A rerun with the probe rows and stats kept would give all three (about 1.5 h for the whole night with two arms plus records). Not made.

## 1 and 2. Tier and candidate rank

Rank = position in BOTH's round-0 list (it is score-ordered). Source candidate = one within ±2 Hz and ±0.16 s of the result; the best rank of those.

| tier, source candidate | matched (43) | passes (16) |
|---|---:|---:|
| **B, rank 141–256** | **16** | **9** |
| B, rank ≤ 140, base had none there | 6 | 3 |
| B, rank ≤ 140, base had one there | 3 | 0 |
| B, no round-0 candidate | 5 | 1 |
| A, rank 141–256 | 6 | 0 |
| A, rank ≤ 140, base had none there | 3 | 2 |
| A, rank ≤ 140, base had one there | 2 | 0 |
| A, no round-0 candidate | 1 | 0 |
| CQ-AP, rank ≤ 140, base had none there | 1 | 1 |
| QSO-AP, OSD-RESCUE | 0 | 0 |

## 3. CPU per cycle (model)

- Measured: base 3.393 s, BOTH 4.616 s, **extra 1.222 s**.
- Round-0 candidates a cycle: 102.5 → 252.1 (**+149.7**; 114.0 of them beyond rank 140, the rest filled in under 140 by the lower threshold).
- Tier B at 8.54 ms per attempted candidate (BIT-METRICS probe stats) × 149.7 = **1.278 s**, which is as much as the whole extra. So the model says tier B on the extra candidates is **nearly all** of it (your 80 % is if anything low), and it slightly overstates the per-attempt cost or the attempts. It cannot split tier A, CQ-AP or the residual rounds.

## 4. L1 (estimate)

| | BOTH | L1: no tier B beyond rank 140 |
|---|---:|---:|
| CPU per cycle | 4.62 s (+36 %) | **about 3.64 s (+7 %)** |
| matched new kept | 43 | **27** |
| CALL-CHECK passes kept | 16 | **7** |

L2: not computable from these records.
