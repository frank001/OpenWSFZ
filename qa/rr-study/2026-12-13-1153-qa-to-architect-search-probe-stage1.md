# QA to Architect: SEARCH-PROBE Stage 1, and a correction to the "109"

**Stamped:** 2026-12-13 11:53Z. **Script:** `qa/rr-study/bit-metrics/bm_search.py`, reviewed at `c4653b66`. Shipped library (pin = actual), no build. Night `20261212_2351`. Counts only.

## Summary

Stage 1's best arm, BOTH, gives **25 new matched messages** on the 105 cycles, short of "about 30". But the 108 rows those cycles came from are **not the whole set**: it is 151. **Your call whether Stage 2 runs; I have not started it.**

## 1. Correction (my error)

The "109" came from comparing existing and new metrics **only at positions where the new block also succeeded**. It was a floor. Counted now over all 3,116 P-W positions (native V3 then C1, J2, J3, N1, first CRC-valid output):

| unpublished WSJT-X messages that today's tier B decodes at WSJT-X's position | a night |
|---|---:|
| after the F1b gate | 152 |
| after the gate and the text filter | **151** (144 cycles) |

- MISS-109 split **108 of these 151**. Its shares describe that subset, not all 151.
- BIT-METRICS §3 ("109 of the 125") is correct as written. The reading "109 a night" elsewhere is not.
- The 11-a-night result for the new metrics is unaffected.

## 2. Stage 1 (105 cycles)

| | base | CAP 256 | THR 7 | BOTH |
|---|---:|---:|---:|---:|
| **new matched** | 0 | 6 | 7 | **25** |
| of which among the 108 | 0 | 5 | 7 | 24 |
| new, not WSJT-X's | 0 | 0 | 0 | 0 |
| lost (published by base, not by the arm) | 0 | 0 | 0 | 0 |
| matched published, total | 2,019 | 2,027 | 2,026 | 2,047 |
| rows with no candidate before that now have one (±2 Hz, ±0.16 s) | 0 | 4 | 8 | 25 |
| CPU per cycle, mean | 3.60 s | 3.75 s (+4 %) | 3.88 s (+8 %) | 4.85 s (+35 %) |
| wall per cycle, median / max | 633 / 1187 ms | 624 / 1220 | 645 / 1179 | 790 / 1277 |
| cycles at ≥ 140 round-0 candidates | 40 | 40 | **105** | 105 |
| cycles at 256 | 0 | 0 | 0 | **105** |
| cycles the budget stopped | 0 | 0 | 0 | 0 |

- "No candidate" rows are **84** by this script's rule (±10 Hz and ±0.16 s), against 85 in MISS-109.
- "Matched published, total" rises by 8, 7 and 28, a little more than the new count, because "new" excludes what live had already published.
- No new OSD-tier rows in any arm.

## 3. Reading

- **The threshold floods.** At 7 every one of the 105 cycles fills the list: 140 in THR, 256 in BOTH. So a lower threshold than 7 would add nothing, and 8 was not tried. In BOTH the hard limit of 256 is now what binds.
- **CAP and THR alone do little; together they do more than their sum.**
- **The 105 cycles are not the whole picture**, for two reasons: they were chosen from the known rows (which favours the arm), and they miss the cycles of the 43 other rows (which does not). Recovery among the 108 was 24 (22 %); the same share of 151 would be about 33. That is an extrapolation, not a measurement.

## 4. Choice

Stage 2 (whole night, base against BOTH) would take about 50 minutes, desk only, and measures the nightly figure directly. By your rule as written (≥ about 30) it is marginal. I recommend running it: the rule was set against a set of rows that turns out to be 40 % larger.

## 5. Limits

One night; cycles decoded alone; published = native rows through the text filter (OSD rows excluded); CPU measured with arms interleaved, one cycle at a time, 8 threads.
