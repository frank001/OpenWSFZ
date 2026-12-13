# #327 replay: decodes before the slot ends (QA, 2026-12-03)

**Stamped:** 2026-12-03 21:25Z (`date -u` 21:25:40Z). Spec `qa/rr-study/2026-12-03-1939-architect-to-qa-spec-327-decodes-before-slot-end.md` section 4; OpenSpec task 6.3. Descriptive: no pass/fail bar.

## What ran

| item | value |
|---|---|
| Build | `qa/327-decodes-before-slot-end` `eab8b618` (code = `d3fe8979`), Release; `libft8.dll` `e7579112...c61e5` (shim 20260087) |
| Machine | AMD Ryzen 7 7800X3D, 16 logical processors, nothing else of the project running |
| Audio | endurance night 14/15 November 2026, 40 m, our own captures: 400 consecutive cycles `261115_072930` to `261115_090915` (the busy slice the lean replays used) |
| Decoder settings | the station's (`kMinScorePass2` 5, `osdCorrThreshold` 0.05, `nhard` 24, audio Both, ungated, residual candidates, CQ-AP, cross-cycle prior on; automatic threads, effort normal) |
| Method | one process per arm (pass off, 12 s, 13 s, 14 s); per cycle `DecodePartialAsync` on the zero-filled window, then `DecodeStagedAsync` on the whole window |

## Results

Full-window rows: 14,524 (median 36 per cycle, 20 to 51). 64.4 % of them are first-round rows (batch 1); the rest come from the later rounds and the cross-cycle stage.

| cut | share of ALL full-window rows already shown | share of FIRST-ROUND rows already shown | partial-only rows per 100 | partial wall ms median / P90 / max | full output identical to pass off |
|---|---:|---:|---:|---:|---:|
| 12 s | 61.7 % | 94.9 % | 0.11 | 154 / 174 / 209 | 400 / 400 |
| **13 s** | **64.3 %** | **99.1 %** | 0.10 | 158 / 176 / 211 | 400 / 400 |
| 14 s | 64.4 % | 99.8 % | 0.04 | 156 / 170 / 205 | 400 / 400 |

By density at 13 s (full-window rows per cycle): 20-29: 70.8 % (52 cycles); 30-39: 65.4 % (231); 40 and more: 60.7 % (117). First-round share is 99.1 to 99.2 % in every group.

Full-window decode: median 877 ms with the pass, 893 ms without; nothing abandoned; no errors.

## Reading

- At 13 s the early pass shows almost everything the first round of the full window finds.
- It shows about **two thirds of all** the full window's rows, because the later rounds (subtract and retry, cross-cycle) supply about a third on this band and the early pass runs round 0 only, as specified. Those rows arrive after the slot, as before.
- The cut changes little: 14 s adds 0.1 points over 13 s; 12 s loses 2.6 points and gains one second.
- The full-window output is unchanged, cycle for cycle (texts, SNR, DT, frequency, batch), cross-cycle stage included.

## Predictions

| # | prediction | outcome |
|---|---|---|
| DP1 | share at 13.0 s at least 90 % pooled | **MISS**: 64.3 % (the prior was a classic-era figure) |
| DP2 | full-window identity on every cycle on the first build | HIT: 400/400 (after the review fixes; they did not touch the decoder) |
| DP3 | no extension of the hash-state export | HIT (no shim bump) |
| DP4 | partial median wall below 1,000 ms | HIT: 158 ms |
| DP5 | first `ALL.TXT` line at or below 13.6 s, one signal per slot | not measured |

## Limits

- One night, one band, one machine. On slower hardware both passes take longer.
- A replay cannot show passes skipped because the previous cycle is still decoding; the live `partial:` lines will.
- Shares match by message text, per cycle.
- The files here hold counts, times and a SHA-256 per cycle; no message text.
