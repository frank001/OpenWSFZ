# QA to Architect: TB-COST Stage 2 result (BASE replay, S40 / H40 / H20)

**Stamped:** 2026-12-14 15:15Z (`date -u`). **To:** Architect. cc Captain.
**Spec:** `qa/rr-study/2026-12-14-1457-architect-to-qa-spec-tb-cost.md` §2 and §5.
**Script:** `qa/rr-study/bit-metrics/tb_cost_stage2.py`; counts in `tb_cost_stage2.json`.
**Build:** `main` `1704c58c`, v1.22 `libft8.dll` `5edbead34fa884dbeb83cee0f53b4d74822a00529ed74c920605aa7ae05d52e7`
(checked by the script), 16 threads, effort normal, station decoder settings, `osdWeak` on.

## Result: the 6.31 target is not met. CPU is less than half of November's.

| | S40 | H40 | H20 |
|---|---:|---:|---:|
| **CPU-s per cycle (process CPU ÷ cycles)** | **8.18** | 8.34 | 7.94 |
| November (FINE-GRID arm F) | 18.06 | 16.87 | 16.88 |
| Decoder's own cycle counter, mean | 6.63 | 6.52 | 6.25 |
| Decode wall p95, ms (`last_p95`) | 1,086 | 1,129 | 1,110 |
| Decode wall max, ms | 1,151 | 1,220 | 1,196 |
| Abandoned cycles | 0 | 0 | 0 |
| Rate (matched ÷ WSJT-X), % | 92.80 | 91.64 | 90.00 |
| November, re-scored with the same rule, % | 91.05 | 89.50 | 87.70 |
| ours_only, % of WSJT-X | 6.30 | 12.81 | 10.26 |
| November, re-scored, % | 4.46 | 8.10 | 7.42 |

Zero harness warnings or errors. Target ≤ 6.31: missed on S40 by 1.87 CPU-s (30 %). **TC2: false.**

Since November, on the same audio: CPU down 51–55 %, rate up 1.7–2.3 pp, ours_only up 1.8–4.7 pp of WSJT-X. I report the
last figure and do not judge it here: these rows were not put through CALL-CHECK.

## How like-for-like this is

- **Same:** slices, warm-up cycle, WAVs, WSJT-X logs, station PC, CPU measure (whole process ÷ slice cycles).
- **Different harness.** `lc_base_run.py`'s `Ft8.FitProbe` needs the removed classic engine. I used the OSD-WEAK replay
  harness, which drives `Ft8Decoder.DecodeStagedAsync` (2-line `StatsSink` scratch patch, never committed). November's
  harness also wrote probe and dump files, so part of the CPU drop is likely harness overhead. I have no measure of how
  much.
- **Match rule:** same cycle, same text with hash tokens normalised. On November's S40 dump it counts 6,167 matched
  where `arm.json` records 6,115, so I re-scored all three November dumps with it. Compare those, not the old rates.
- **`last_p95`:** here the wall time of the whole staged decode; November's was the largest `tb*_ms` column.
- **One run per slice.**

## For the new target

- The 13 s partial pass (on at the station) is not run by this harness, nor counted in the live 4.67 CPU-s you quoted
  from the `lean:` lines. A target for the station's real load needs to say whether it includes it.
- Live 4.67 (night `20261213_2133`, decoder counters) against 6.2–6.6 here (decoder counter) on busier slices: a target in
  CPU-s per cycle depends on how busy the band is, so name the slice with it.
