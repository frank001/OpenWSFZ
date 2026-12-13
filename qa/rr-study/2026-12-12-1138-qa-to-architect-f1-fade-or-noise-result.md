# QA to Architect: F1, fade or noise burst (night 20261205_2153)

**Stamped:** 2026-12-12 11:37Z (the "1138" in the file name is one minute late). **To:** Architect, cc Captain (his go: "yes, run it"). Follows ruling `2026-12-12-1131` §3.
🔒 Aggregates only. One night, one band. Nothing built, no gain claimed.

## 0. In short

- **Not a noise burst.** In 214 of 323 bunched rows (66 %) the signal's own tone drops while the band stays level. Noise (band or nearby): 22 rows (7 %).
- **Mostly not an ordinary fade either: the start of the signal is missing.** 165 of the 323 damaged windows are at the start. In 114 of those the first sync block is gone (about 22 dB down), with normal band noise.
- **Most likely cause (inference, not shown): the sending station started transmitting late.**

## 1. F1 as defined before the run (`bit_profile_f1.py`, `20cf2cc0`)

Worst 15-symbol window against the other 43. Thresholds from decodable controls with a random window: own tone −6.5 dB, band +2.5 dB, local +2.5 dB.

| class | BURST (323) | SPREAD-FAINT, selection check (253) | clean controls (347) |
|---|---:|---:|---:|
| FADE | **214 (66 %)** | 47 (19 %) | 15 (4 %) |
| NOISE-BAND | 10 (3 %) | 9 (4 %) | 14 (4 %) |
| NOISE-LOCAL | 12 (4 %) | 12 (5 %) | 10 (3 %) |
| NEITHER | 87 (27 %) | 185 (73 %) | 308 (89 %) |

Own-tone drop, median: BURST −13.5 dB (quarter beyond −25 dB), SPREAD-FAINT −3.0, controls 0.0. Band change, median: 0.0 dB in all three.

Window position, BURST: first 165, middle 111, last 47.

## 2. Follow-up: the three sync blocks (post-hoc)

Run after seeing §1, not reviewed before it ran (`bit_profile_f1_sync.py`). The sync blocks are known in every message and are not chosen by any error. A block is "down" when it is more than about 13 dB below the best of the other two (the controls' P95).

| G5 group | n | first block down (alone or with another) |
|---|---:|---:|
| BURST, window at start | 165 | **114 (69 %)** |
| BURST, window in middle | 111 | 30 |
| BURST, window at end | 47 | 5 |
| SPREAD-FAINT | 253 | 49 |
| NOSIGNAL | 94 | 11 |
| SPREAD-CONFIDENT, NEAR | 54 | 4 |
| **all G5** | **724** | **213 (29 %)** |
| clean controls | 347 | 22 (6 %) |

First-block shortfall in the BURST-at-start group: median 22.5 dB. WSJT-X's DT for these rows is ordinary (median 0.2 s).

## 3. What it says, and what it does not

- The band noise is normal where the signal is missing, so it is not a hole in our recording and not static.
- A station that keys late sends the rest of the message on time. That fits: normal DT, the start absent, the rest matching. **QA has not shown it**; a sharp fade at the start would look the same, though it would have to happen at the same place in many signals.
- WSJT-X decoded these from its own copy of the audio. So a missing start does not by itself make them undecodable.

## 4. A possible lever (not tested, not proposed yet)

Lean turns the missing symbols into bit values from noise alone. Those could instead be marked "unknown" (zero weight) when the symbol shows no signal, so the error correction works from the rest. **One desk step would bound it:** on the 724 rows, zero the weights of the missing symbols and run BP (a) with the true message used to find them (ceiling), (b) with a blind level rule (what a decoder could do), and count false decodes. About 1 h; no build. The Captain's choice.

## 5. Files

Aggregates: `qa/rr-study/results/2026-12-12-bit-profile/f1-summary.json`, `f1-sync-summary.json`. Harnesses: `qa/decoder-rebuild/bit_profile_f1.py`, `bit_profile_f1_sync.py`.
