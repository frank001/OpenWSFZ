# QA to Architect: BIT-PROFILE (#347) and XC-REACH, night 20261205_2153

**Stamped:** 2026-12-12 11:30Z. **To:** Architect, cc Captain. **Spec:** `2026-12-12-1031-architect-to-qa-spec-bit-profile-xc-reach.md` with §3a (k1 to k3) and §3b (lean instrument).
🔒 Aggregates only. One night, one band, our capture, never pooled. No gates, no gain claimed, no `src/` or `native/` change.

## 0. In short

- **BIT-PROFILE, registered reading on G5: R-FADE** (BURST 56 %, bar 50 %).
- 🔴 **That reading does not survive a fairer null.** With wrong bits shuffled by whole symbol, BURST is 45 % and **no line holds (MIXED)**. This check is mine, made after seeing the result; §1.4. Your ruling.
- Either way, bunching in time is real: 45 % to 56 % of G5 rows against a 5 % chance level.
- **XC-REACH:** the largest class is **X1 (never fed), 388 of 927**, then X4 268, X2 175. The prior's 0.6 s DT conversion is about 0.1 s off for lean; small effect (§2.3).

## 1. BIT-PROFILE

### 1.1 The stop, and the instrument

The first run fired **V0 (260 of 463)** and no class was read. `ft8_extract_llrs_at` reads a 2x2 grid; lean decodes on 4x4 (`Ft8Decoder.cs:232`, `:235` at `b9ac3af1`). Ruled instrument (§3b): lean's own spectrogram (`ftz_test_waterfall` 4, 4, 3840 on normalised audio) plus `decode.c`'s symbol step ported; BP 50, no OSD. The stopped run printed TW error figures from the wrong grid; they are not used.

### 1.2 Instrument checks

| row | bar | reading | verdict |
|---|---|---|---|
| V0 | ≥ 95 % of CW | 460 of 463 = 99.4 % | holds |
| V1 | CW P95 < NW P5 | 15 < 69 | holds |
| V2 | CW median E ≤ 2 | 0 | holds |
| V3 | NW median E ≥ 60 | 78 | holds |

**Path split (k1), strong matched rows:** tier A round 0 42,146; tier A residual 10,159; tier B residual 2,167; tier B round 0 1,844; CQ-AP 409; no published candidate near (cross-cycle or position) 1,259. CW was drawn from the first group.

**Excluded (encoder cannot pack):** TW 167 of 1,712 (hashed 148, other unpackable 19); CW 37 of 500. Scored: TW 1,545 (G5 724, G3+G4 821), CW 463, NW 500.

### 1.3 Errors and classes

E (hard-bit errors of 174), median [P5, P95]:

| set | at the probe point | best of 25 | E_coh, best of 25 (2x2 grid) |
|---|---:|---:|---:|
| CW | 0 [0, 18] | 0 [0, 15] | 5 [0, 38] |
| TW | 54 [22, 89] | 48 [19, 80] | 58 [24, 78] |
| NW | 87 [76, 97] | 78 [69, 85] | 76 [68, 83] |

E_coh is higher than E on TW. It cannot sit on lean's positions, so this does not show that the coherent metric is worse.

Classes as registered:

| class | G5 (724) | G3+G4 (821, descriptive) | all (1,545) |
|---|---:|---:|---:|
| NOSIGNAL | 94 (13.0 %) | 305 (37.2 %) | 399 (25.8 %) |
| NEAR | 24 (3.3 %) | 2 (0.2 %) | 26 (1.7 %) |
| **BURST** | **405 (55.9 %)** | 246 (30.0 %) | 651 (42.1 %) |
| SPREAD-CONFIDENT | 21 (2.9 %) | 73 (8.9 %) | 94 (6.1 %) |
| SPREAD-FAINT | 180 (24.9 %) | 195 (23.8 %) | 375 (24.3 %) |

BURST share of G5 by WSJT-X SNR: −10..−5 42 % (of 271); −5..0 56 % (220); 0..5 67 % (132); 5..10 73 % (60); > 10 dB 83 % (41).

G5 profile medians: burst share 0.50 (its bit null's P95 0.44; NW 0.32); confident-wrong share 0.28 (NW 0.53, CW 0.00); edge share 0.35 (uniform is 0.34, so not edge-heavy).

**Rescue counts** (CRC-valid and equal to WSJT-X's message, at the best point): magnitude 19 of 1,545 (G5 9); coherent 2.

### 1.4 The sensitivity check: the spec's null counts bit clustering as time bunching

One wrong symbol damages up to 3 adjacent bits. The registered null scatters bits one at a time, so it sets the bar too low. My check keeps each row's per-symbol error counts and shuffles their order over the 58 data symbols (2,000 draws, same seeds). Harness `qa/decoder-rebuild/bit_profile_burst_sym.py`; **post-hoc, not pre-registered, no review record before it ran.**

| G5 (724) | registered null | symbol null |
|---|---:|---:|
| BURST | 405 (55.9 %) | **323 (44.6 %)** |
| SPREAD-FAINT | 180 (24.9 %) | 253 (34.9 %) |
| SPREAD-CONFIDENT | 21 (2.9 %) | 30 (4.1 %) |
| NEAR, NOSIGNAL | unchanged | unchanged |
| reading | **R-FADE** | **MIXED** |

QA's view: the registered bar is met only because of the clustering the null left out. I would not close #347 as "fades, nothing cheap" on this margin. It also does not point at the bit metric (SPREAD-FAINT 35 %, bar 50 %). "Time-limited damage in about half the rows, cause not shown" is what the data supports; a fade and a short burst of interference look the same here.

### 1.5 Limits

- Hard bits before BP. Original audio, so G3+G4 carry their neighbour.
- **The position may be wrong for some rows.** 107 of 724 G5 best points sit on the edge of the 25-point square, and 49 of the 94 NOSIGNAL rows are among them. Recovering those could not lower the BURST count below its present rows, but it could change the shares of the others.
- 683 of 724 G5 positions are round 0.

## 2. XC-REACH

### 2.1 Data

One replay of the whole night (k3): 94,336 of 94,336 rows identical to the kept R-OWS, 0 warnings, 2,910 cycles.

**Population:** 927 rows (0.97 pp of WSJT-X's 95,635): 30 s 615, 60 s 181, 90 s 131. The plan's 0.68 pp is exactly the 30 or 60 s rows **without** hashed text (655); the table below includes hashed rows and 90 s.

### 2.2 The prior's rules at `b9ac3af1`

| rule | value | where |
|---|---|---|
| ages | 2, 4, 6 cycles; 6 kept | `CrossCyclePriorStore.cs:66`, `:63` |
| fed | publishes of lean batches 1 and 2 only | `Ft8Decoder.cs:656` |
| excluded | published this cycle, hashed, encoder refusal | `CrossCycleTemplateStage.cs:53` |
| window | ±3.0 Hz; ±0.12 s around prior DT − 0.6 s | `CrossCycleTemplateDetector.cs:69`, `:72`; `CrossCycleTemplateStage.cs:16` |
| accept | S* ≥ 2.1532, S_P ≥ 2.2220; veto ±3.125 Hz, ±0.2 s | `Ft8Decoder.cs:242`, `:276`; `CrossCycleTemplateStage.cs:19`, `:22` |
| budget | no template starts after the cycle budget less the publish reserve | `Ft8Decoder.cs:1036` |

### 2.3 Classes

| class | all | 30 s | 60 s | 90 s | detail |
|---|---:|---:|---:|---:|---|
| X1 NOT-FED | 388 | 215 | 103 | 70 | earlier publish was XC's own, so not fed 228; hashed 160 |
| X2 WINDOW | 175 | 113 | 40 | 22 | DT 105, frequency 63, both 7 |
| X3 SKIPPED | 0 | 0 | 0 | 0 | |
| X4 TRIED-FAILED | 268 | 220 | 20 | 28 | S_P below T_P 199; S* below T_E 69 |
| X5 TAKEN | 71 | 53 | 12 | 6 | vetoed 71 |
| X6 OTHER | 11 | 6 | 2 | 3 | tested list has no record |
| no prior in this replay / replay decoded it | 14 | 8 | 4 | 2 | outside X1 to X6 |

Drift, median / P90: X2 1 Hz / 908 Hz and 0.2 / 0.7 s; X4, X5, X6 0 to 1 Hz and 0 to 0.1 s. X2's large frequency P90 is the same text somewhere else in the band.

By SNR (X1 / X2 / X4 / X5): ≤ −15 dB 164 / 56 / 101 / 22; −15..−10 91 / 38 / 82 / 23; −10..−5 71 / 40 / 46 / 18; above −5 dB 62 / 41 / 39 / 8.

**The DT conversion.** Lean's published DT runs 0.7 s above WSJT-X's (median, batches 1 and 2), and the prior subtracts 0.6 s (unchanged on `main`). Its 7,358 accepted templates peak at −0.02 to −0.12 s from the centre, cut off at the window edge. Centring at 0.7 s would bring 28 missed rows into the window and push 5 out: **net 23 rows, about 0.02 pp, a ceiling** (inside the window is not decoded). Its effect on X4 is not measured. A one-constant change if ever wanted; not proposed as a lever.

**What is large here is by design:** 228 rows were decodable a slot earlier only by XC itself, which does not chain. Any change there needs its own false-decode measurement.

## 3. Predictions (ledger)

| # | QA's scoring |
|---|---|
| BP1 V0 to V3 hold | **MISS** on the specified export (V0 failed); they hold on the ruled instrument. Your call. |
| BP2 NOSIGNAL < 10 % of G5 | **MISS** (13.0 %) |
| BP3 BURST largest in G5 | HIT (both nulls) |
| BP4 R-METRIC | did not hold |
| BP5 R-NEAR | did not hold |
| BP6 | voided (§3b) |
| XR1 X2 largest | **MISS** (X1) |

## 4. Files

Aggregates: `qa/rr-study/results/2026-12-12-bit-profile/`. Harnesses: `qa/decoder-rebuild/bit_profile*.{py,cs}`. Working files (kept): `_qa-scratch\bit-profile\`, including the stopped run's `*-v1-wrong-grid.*`. Callsign scan of report and aggregates: see the commit.
