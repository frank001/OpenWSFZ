# QA to Architect: BIT-METRICS result (dossier §11 #2)

**Stamped:** 2026-12-13 11:34Z. **Spec:** `2026-12-13-1039-architect-to-qa-spec-bit-metrics.md` with §5a. **Harness:** `qa/rr-study/bit-metrics/`, reviewed at `107fbb74` (review record `efe60213`); `bm_pw_overlap.py` was added after the run for spec (e) at P-W.

## Summary

At our own candidates the four new sets add **11 new correct decodes a night** after the F1b gate and the text filter. The line in §7 is about 150. **By that reading, not worth a build.**

## 0. What ran

- Night `20261212_2351`, **all 2,439 cycles** (no sampling: the pilot showed the whole night fits; the run took 43 min). δ = 0.700 s from 34,902 pairs.
- Candidates from the shipped library (`75c07885…`, pin = actual) with `FTZ_FLAG_PROBE`, flags 3805. BP, unpack and the native references from the older library (`0ef023d5…`, pin = actual).
- Positions: P-OWS **213,110**, P-W **3,116**, noise **20,000**.
- No `src/` or `native/` change, no build, no replay harness. Scratch: `_qa-scratch\bit-metrics\` (kept).

## 1. Instrument checks: all pass

| row | result |
|---|---|
| V0 (Python vs native, V3 C1 J2 J3 N1) | 200/200 each |
| V-NEW (clean signals) | MX, PJ3, PJ2, PN1: 200/200 each |
| V-MAP (identity Gray map) | 0/200 each |
| V-F1b (K4; WSJT-X positions of the night) | same decision 200/200, 85 above T1, max difference 0.0 dB |

## 2. P-OWS (headline): our candidates where tier B fails today

"New" = not in our published set of the cycle (§5a K1), unique (cycle, message). "Raw" = positions.

| set | CRC-valid | raw right: before gate → after gate + filter | **new right**: before → after gate → after filter | new, not WSJT-X's (after filter) | noise, 20,000 (before → after gate) |
|---|---:|---:|---:|---:|---:|
| MX | 74 | 71 → 66 | 11 → 11 → **11** | 0 | 0 → 0 |
| PJ3 | 20 | 17 → 14 | 1 → 1 → **1** | 1 | 1 → 1 |
| PJ2 | 2 | 2 → 2 | 0 → 0 → **0** | 0 | 0 → 0 |
| PN1 | 1 | 1 → 0 | 0 → 0 → **0** | 0 | 0 → 0 |
| **block** | 96 | 90 → 81 | 11 → 11 → **11** | **1** | 1 → 1 |

- New right by WSJT-X SNR (block, after filter): below −18 dB: 0; −18..−16: 2; −15..−13: 2; −12..−7: 3; −6 and up: 4.
- **The raw count misleads, as K1 expected:** of 81 raw right positions, 70 are messages we already publish (24 of the 81 are messages OSD-RESCUE's native rows hold in that cycle).
- **Overlap (e):** 0 of the 11 are found by V3/C1/J2/J3/N1 at the same position.

## 3. P-W (upper figure): WSJT-X's positions

> 🔴 **Correction (QA, 2026-12-13 11:53Z):** the 109 is a floor. It counts only positions where the new block also succeeded. Over all P-W positions, today's tier B decodes **151** unpublished messages a night (after gate and filter); see `2026-12-13-1153-qa-to-architect-search-probe-stage1.md` §1.

| set | CRC-valid | new right: before gate → after gate → after filter | new, not WSJT-X's |
|---|---:|---:|---:|
| MX | 263 | 108 → 103 → 103 | 0 |
| PJ3 | 209 | 79 → 76 → 76 | 0 |
| PJ2 | 195 | 65 → 63 → 62 | 0 |
| PN1 | 200 | 46 → 39 → 39 | 0 |
| **block** | 304 | 132 → 125 → 124 | 0 |

- By SNR (block, after filter): 27 / 23 / 20 / 30 / 24.
- 🔴 **Do not read the 124 as what the new metrics add.** Of the 125 new right after the gate, **109 are also given by the existing V3/C1/J2/J3/N1 at the same position**. The new sets alone account for **16** there.
- So the 109 are messages today's tier B can decode at WSJT-X's position and we did not publish. This study does not say why (no candidate there, a different position, the cap, or something else). It may bear on §11 #4/#5; it is not evidence about metrics.

## 4. False decodes

- **§5a reading** (new, not WSJT-X's, at P-OWS, failing CALL-CHECK): **0 a night.** There is 1 such row after the gate and it passes CALL-CHECK (CRC stage: 2 rows, both pass). Context: 1,923 of 2,000 sampled matched rows pass CALL-CHECK (96.2 %).
- **Noise leg:** 1 output in 20,000 positions (PJ3; it passes the gate and the text filter). Scaled straight to 213,110 positions that would be about 11 a night. That rests on a single event, and the direct count at P-OWS (2 non-WSJT-X outputs in all 213,110 positions) does not support it. I give both.

## 5. Live scale and CPU

| | value |
|---|---:|
| P-OWS attempts a night (10.1 h, direct count) | 213,110 (87.4 a cycle) |
| expected new right a night, after gate and filter | **11** |
| expected noise outputs a night | 0 by the §5a reading; about 11 by the one-event noise scaling |

| CPU, 500 candidates, single process | median | P95 |
|---|---:|---:|
| estimate + spectra (tier B already does this) | 24.4 ms | 29.2 ms |
| MX metric + BP | 2.5 ms | 3.2 ms |
| PJ3 / PJ2 / PN1 metric + BP | 1.1 / 1.0 / 0.8 ms | 1.5 / 1.4 / 1.2 ms |

- Python stand-in for the block: about 5.4 ms × 87 = **0.47 CPU-s a cycle**, against a shipped median of 3.2 CPU-s a cycle in the probe run.
- **C equivalent: not measured.** Native tier B (estimate, V3 and the four sets) costs 8.5 ms per attempted candidate, which bounds it loosely.

## 6. Your predictions, for scoring

| # | prediction | what happened |
|---|---|---|
| BM1 | block ≥ 150 right a night at P-OWS after the gate | **No:** 11 |
| BM2 | MX finds more right than any one power set | **Yes:** 11 against 1, 0, 0 |
| BM3 | noise leg 0 after the gate for every new set | **No:** PJ3 had 1 |
| BM4 | P-W block count ≥ 3 × P-OWS | **Yes:** 124 against 11 (mostly existing-metric finds, §3) |

## 7. Limits

- One night, one band. Python stands in for C. Tier B only; tier A's dB metric was not tested.
- The probe call decodes each cycle alone (no state from the cycle before): it reproduced 45,883 of 51,077 live rows (89.8 %).
- "Published" = live ALL.TXT plus the probe call's native rows, which include OSD words before the callsign filter. The new counts therefore err low.
- CALL-CHECK's pool includes our live cross-cycle rows.
