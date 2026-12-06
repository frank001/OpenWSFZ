# QA to Architect: STRONG-MISS (lean) part B, second level (probe) result, night 20261205_2153

**Stamped:** 2026-12-06 16:21Z (`date -u` 16:21:06Z at the start of writing). **To:** Architect. **Spec:** §2.5 of `2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`. **Captain's go:** "start 2 while we wait for CI" (after PR #344).
🔒 Aggregates only. The probe rows are numbers (no text); WSJT-X text was read only to take each row's DT and its neighbour list. One night, one band, never pooled. Diagnostic, **no bars** (spec §2.5).

## 1. What was run

| item | value |
|---|---|
| Build | `main` `370129c8` (the night's decoder; `libft8.dll` `9c7df0ba…`) in a **scratch copy** whose only change is `Probe: true` on the lean request and a sink for the rows (`sm_lean_tools/probe-scratch-patch.diff`, 30 lines; never committed to the product) |
| Harness | `sm_lean_tools/SmReplayProbe.Program.cs`: the daemon's own staged decode, the whole night (2,910 cycles) in order on **our capture**, 16 threads |
| Probe validity | the probe run's published rows equal the plain R-OWS replay's: **94,336 of 94,336 identical**. The probe flag changed no decode |
| Targets | the 2,314 B-DECODER rows of part B (G1 184, G2 225, G3 497, G4 453, G5 955) |
| Time convention | probe time = WSJT-X DT + **0.70 s** (median over 84,177 published decodes matched to a WSJT-X row; 5th to 95th percentile 0.64 to 0.74 s), well inside the ±0.16 s window |
| Matching | a candidate is near a target when |Δf| ≤ 6.25 Hz and |Δt| ≤ 0.16 s; the floor-0 (LOW) rows were kept only within 12.5 Hz of a target |
| Analysis | `qa/decoder-rebuild/sm_lean_probe.py` |

## 2. Where the 2,314 die

Classes, first match wins (PUBLISHED-NEAR, then UNPACK, GATED, DUP, TRIED-FAILED, NOT-KEPT, LOW-ONLY, NO-CAND):

| class | all | G1 | G2 | G3 | G4 | G5 |
|---|---:|---:|---:|---:|---:|---:|
| **TRIED-FAILED** (tier A/B/CQ-AP ran, no CRC-valid payload) | **1,712 (74.0 %)** | 4 | 144 | 435 | 392 | 737 |
| PUBLISHED-NEAR (a different decode published at that position) | 232 (10.0 %) | 0 | 62 | 51 | 46 | 73 |
| UNPACK (CRC-valid, did not unpack) | 181 (7.8 %) | 180 | 0 | 0 | 0 | 1 |
| **GATED** (CRC-valid, unpacked, dropped by a gate) | **147 (6.4 %)** | 0 | 14 | 2 | 9 | 122 |
| NO-CAND | 24 (1.0 %) | 0 | 2 | 8 | 4 | 10 |
| LOW-ONLY | 9 | 0 | 2 | 0 | 2 | 5 |
| NOT-KEPT (outside every patch) | 8 | 0 | 1 | 0 | 0 | 7 |
| DUP | 1 | 0 | 0 | 1 | 0 | 0 |
| n | 2,314 | 184 | 225 | 497 | 453 | 955 |

- **A candidate existed for 99 % of the misses** (NO-CAND 24, LOW-ONLY 9). The losses are in decoding the candidate, not in finding it.
- **UNPACK is the A story, as predicted:** 180 of the 184 G1 rows were CRC-valid and dropped at `FTZ_PG_UNPACK` (the other 4 G1 rows are TRIED-FAILED). The check replay's 179 of 184 strong rows fits this. One more UNPACK row sits in G5.
- **GATED: all 147 are the tier-B T1 gate** (`FTZ_PG_F1B`, "a CRC-valid new tier-B payload whose F1b is above T1"); **122 of them are G5.** These are CRC-valid payloads at the position of a WSJT-X decode, dropped by the false-positive guard. By SNR band: 55 of the −10..0 dB rows and **92 of the 598 rows above 0 dB** (15 %). They are a ceiling, not a gain: a CRC-valid payload at that position is not proven to be WSJT-X's message, and the gate exists against CRC false positives. A lever (T1) would need its own measurement of false decodes.
- **TRIED-FAILED, first round:** round 0 for 1,496, round 1 for 198, round 2 for 18.
- **By SNR:** above 0 dB, 336 of the 598 rows are TRIED-FAILED; between −10 and 0 dB, 1,376 of 1,716.
- **PUBLISHED-NEAR (232):** lean published a decode within the window that did not match WSJT-X's key (a wrong decode, or the same message printed differently). The probe cannot say which; G2's 62 (hashed rows) are the likeliest to be the same message with a different hash rendering (part C found only 1 SAME-NEAR by token identity, 41 OTHER-NEAR).

## 3. Crowded rows (G3 and G4): was the strong neighbour fitted and subtracted?

For the B-DECODER rows with a ≥ 15 dB stronger WSJT-X neighbour (nearest one):

| | G3 | G4 |
|---|---:|---:|
| rows | 497 | 453 |
| neighbour published by lean (a candidate with a published outcome near it) | 462 | 438 |
| neighbour has a SUB row (fitted and subtracted) | **462** | **438** |
| first SUB round: 1 / 2 / 3 | 444 / 18 / 0 | 422 / 15 / 1 |
| supp_db median (10 log10 footprint power before / after) | 14.0 dB | 17.6 dB |
| subtraction below 10 dB / known | 98 / 462 (21 %) | 53 / 438 (12 %) |

**Every neighbour lean published was also fitted and subtracted, almost always in round 1.** And the weak row was then **tried again on the residual and failed again:** of the TRIED-FAILED rows, **411 of 435 (G3) and 274 of 392 (G4)** have a failed candidate in a residual round (round ≥ 1) near them (G5: 469 of 737; G2: 110 of 144).

So for the crowded rows the answer to "was it subtracted, and did the retry see it?" is mostly yes: the neighbour was subtracted for 93 % (G3, 462 of 497) and 97 % (G4, 438 of 453) of the rows, and the weak row was retried on a residual in 94.5 % (G3) and 70 % (G4) of the TRIED-FAILED rows. The remaining damage is not "never subtracted". (The 8 and 5 rows whose neighbour was itself an unrendered DXpedition row are the exception A addresses.) In 21 % (G3) and 12 % (G4) of the cases the subtraction was shallow (< 10 dB), which is the one place a better fit could still matter; the probe does not tell whether those are the failed rows.

## 4. Limits and what this does not say

- The probe sees the native lean cycle in the daemon's own pipeline; the **cross-cycle template stage** (batches 3 and 4) runs after it and is not in these rows. A row that stage would decode is, by construction, already counted decoded in R-OWS, so the B-DECODER targets are unaffected.
- "Tried and failed" does not say why. It does not separate a damaged bit pattern from a wrong LLR or a missed OSD order; the earlier classic-era reading (bits damaged in a bunched stretch) is prior only.
- One night, one band. Descriptive.

## 5. Reading, for the Architect (no ruling taken)

1. **The lever is decoding, not search and not subtraction:** 74 % of the B-DECODER rows have a candidate that tier A and B, and in 83 % of the crowded (G3 and G4) TRIED-FAILED rows (685 of 827) a repeat on the residual, fail to turn into a CRC-valid payload.
2. **One concrete, cheap cut is the tier-B T1 gate (147 rows, 6.4 %, 15 % of the rows above 0 dB):** CRC-valid payloads dropped by a false-positive guard. Whether any of them is real needs a measurement of the false-decode cost; nothing here says T1 is wrong.
3. **A is confirmed from the other side:** 180 UNPACK rows, 179 recovered.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
