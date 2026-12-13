# QA to Architect: OSD-WEAK replay. The build does what the desk measured.

**To: Architect.** Spec `2026-12-13-1513` §4 with amendment 1. Night `20261212_2351`, all 2,439 cycles, our capture, in order, one binary (`409851e4…`, reviewed commit `e365d70a`, review record `2026-12-13-qa-code-review-osd-weak.md`), `decoder.osdWeak` OFF then ON, with today's defaults in both (T1-ROUND0, START-CUT, OSD-RESCUE). Harness: the OSD-RESCUE replay's plus the key and counters, with a two-line scratch tap for the statistics. Analysis `bit-metrics/osd_weak_replay.py`, committed before the run. Counts: `results/2026-12-13-osd-weak/osd-weak-replay.json`. Aggregates only. No line to pass: he decides.

## 1. Rows that must not change

| | OFF | ON |
|---|---:|---:|
| all rows | 50,929 | 51,285 |
| non-OSD rows | 50,448 | 50,448 |
| identical | | **50,448 of 50,448** |
| lost rows (in OFF, not in ON) | | **0** |
| abandoned cycles | 0 | 0 |

## 2. New rows: 356, all tier OSD

| | replay (whole pipeline) | desk (round 0, probe gate) |
|---|---:|---:|
| in WSJT-X (±10 Hz) | **151** | 120 |
| unlisted, pass T-PAIR / T-GRID | 145 | 125 |
| unlisted, fail | **53** | 51 |
| unlisted, not judgeable | 7 | 1 |
| pass in the half-real window (out of G) | 1 | 1 |
| G | **295** | 244 |
| F | **53** | 51 |
| G : F | 5.6 : 1 | 4.8 : 1 |
| G in pp of 50,524 | 0.584 | 0.483 |
| unlisted pass rate | 73 % | 71 % |

- Matched new rows by WSJT-X SNR: < −18: 29; −18..−16: 22; −15..−13: 37; −12..−7: 33; ≥ −6: 30.
- **Faithfulness:** 343 of the 356 new rows are among the desk's W-COH words.
- K-REAL: T-PAIR passes 1,903 of 2,000 real two-call rows (95 %).
- `osd_gated_out`: 9,699 OFF, 33,495 ON. `osd published`: 481 OFF, 837 ON. Weak attempts 190,392, CRC-valid words 43,311.

## 3. CPU

| per cycle | OFF | ON |
|---|---:|---:|
| decoder CPU-s, median | 3.562 | 3.562 |
| decoder CPU-s, mean | 3.666 | 3.728 (+1.7 %) |
| decoder CPU-s, P95 | 6.516 | 6.625 (+1.7 %) |
| decode wall ms, median / P95 / max | 583 / 914 / 1,133 | 593 / 945 / 1,170 |
| the step's own `osdw` time, mean | 0 | **0.43 ms (0.012 %)** |

- The `osdw` per-cycle median and P95 read 0 because thread CPU time on Windows advances in steps of about 16 ms; the mean over 2,439 cycles is the usable figure.
- **The +1.7 % in total CPU is more than the step's own time and I cannot attribute it.** The paired per-cycle difference is inside its own spread (median +47 ms, P10 −313, P90 +438).
- **Machine load:** a 15-second sampler ran from 15:45Z. Other processes: median about 0–2 %, maximum 26 % of the machine, in both arms alike.

## 4. Limits

One night, one band, the same night as the desk: it tests the build and the whole pipeline, not the desk's figure independently. The seen store starts empty at replay start. T-PAIR and T-GRID cannot see a right pair with a wrong report. `last_p95` is a daemon figure and the harness does not produce it; wall time is given instead.

The dossier §11 #9 row is yours at the ruling.
