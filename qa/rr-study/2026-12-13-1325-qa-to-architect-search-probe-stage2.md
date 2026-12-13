# QA to Architect: SEARCH-PROBE Stage 2, the whole night

**Stamped:** 2026-12-13 13:24Z. **Script:** `qa/rr-study/bit-metrics/bm_search.py`, reviewed at `9c22e903`. Shipped library (pin = actual), no build. Night `20261212_2351`, all 2,439 cycles. The Product Owner said "go". Counts only.

## Summary

Cap 256 with threshold 7 gives **43 new matched messages a night** (plus 16 not in WSJT-X's log that pass CALL-CHECK), for about **36 % more decoder CPU**. That is well short of 150. Threshold 8 gives the same figures.

## 1. Results

| | base | BOTH (256/7) | B8 (256/8) |
|---|---:|---:|---:|
| **new matched** | 0 | **43** | 43 |
| new, not WSJT-X's: pass / fail CALL-CHECK | 0 | 16 / **1** | 16 / 1 |
| lost matched (published by base, not by the arm) | 0 | 1 | 1 |
| net matched | 0 | **+42** | +42 |
| matched published, total | 44,369 | 44,445 | 44,445 |
| CPU per cycle, mean | 3.39 s | 4.62 s (+36 %) | 4.61 s (+36 %) |
| CPU per cycle, P95 | 5.97 s | 6.91 s (+16 %) | 6.89 s |
| wall per cycle, median | 609 ms | 751 ms (+23 %) | 753 ms |
| wall per cycle, P95 / max | 1,006 / 1,229 ms | 1,128 / 1,358 ms | 1,126 / 1,354 ms |
| cycles the budget stopped | 0 | 0 | 0 |
| cycles at ≥ 140 round-0 candidates | 834 | 2,397 | 2,392 |
| cycles at 256 | 0 | 2,395 | 2,356 |

- "New" = published by the arm, not by base, and not in live ALL.TXT. "Matched published, total" rises by 76: it also counts messages base lacked and live had.
- No new OSD-tier rows.

## 2. Reading

- **Gain:** 43 matched, or 59 counting the CALL-CHECK passes. About 0.09 % of WSJT-X's decodes. Under your §5.4 this goes to the Product Owner as data.
- **B8 is not cheaper.** The 256 cap binds in almost every cycle at either threshold, so the two arms are nearly the same search.
- **The budget is not at risk:** the slowest cycle took 1.36 s of a 12.75 s budget. CPU is the cost.
- **A higher cap than 256 was not tried:** it is the engine's hard limit and would need a native change.

## 3. Limits

One night, one band; cycles decoded alone (no cross-cycle round); published = native rows through the text filter, OSD rows excluded and not passed through the daemon's heard-callsign filter; CPU measured with the arms interleaved, one cycle at a time, 8 threads, on a PC with no live run.
