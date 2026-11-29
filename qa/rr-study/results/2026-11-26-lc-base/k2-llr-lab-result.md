# K2-LLR-LAB result (QA, 2026-11-28/29)

Spec: `docs/decoder-rebuild/spec-k2-llr-lab.md` (arch/k2-llr-lab `1d2402be`, incl. §6a rulings). Offline lab on the fgF probe runs and their WAVs; no `src/` or `native/` change, no build, no replay, no HK-039 record.
Scripts: `qa/decoder-rebuild/k2_llr_lab.py` (population, L1, L2, controls), `qa/decoder-rebuild/k2_llr_lab2.py` (L3, L4, L5, report). Numbers: `k2_llr_lab.json` (this folder; aggregates only).
Binary: `libft8.dll` SHA-256 actual = pin `0ef023d55a381db9da5ccd209d4b720f1b902ed1e1e55b9c8ea6cfd114d1d77b` (fgF), shim 20260083. No dotnet filter (offline; nothing filtered). Seed 20261128.
Privacy (HK-037 / NFR-021): message text is read only inside `truth_payloads()` / `cycle_info()`, which return payload bits and tones held in memory; this note and the JSON hold aggregates only.

## 1. Controls (read first)

| Check | Result | Bar | Verdict |
|---|---|---|---|
| C4 population | K2 317/458/533 = 1,308; K2-iso 334; NOISE 2,000 and DEC 500 drawn | sizes as spec | PASS |
| C0 anchor | DT offset (probe time − WSJT-X DT) median 0.68 s on S40/H40/H20; p10–p90 0.64–0.74 | median equal within 0.02 s (spread reported; the original ±0.02 s spread bar was an Architect error, WSJT-X DT is logged in 0.1 s steps) | PASS |
| C1a DEC reproduced | **first run 446/472 = 94.5 %** (26 failures = 5.5 %, over the 5 % STOP line): of 19 CRC-valid wrong payloads, 16 were another WSJT-X decode of the cycle within 3.2 Hz of T, 7 had no CRC. Cause: the DEC rule did not attribute a row nearer to another WSJT-X decode to that decode (K2 already did). **After the definition fix (same attribution rule as K2): 454/465 = 97.6 %** (7 no CRC, 4 CRC-valid with another payload) | ≥ 95 % | PASS (definition correction, bar not moved) |
| C1b | 297/297 = 100 % of round-0 K2 fail in L1 on ORIG | ≥ 90 % | PASS |
| C2 | FALSE_N 0/2,000 (L1, ORIG) | ≤ 2 | PASS |
| C3 | Python reference vs native V3: ρ median 1.0000, min 1.0000, 59/59 estimates equal (pilot); V3 from the reference matches `CG.coherent_llrs` exactly (max abs diff 0.0) | ρ ≥ 0.99 | PASS, T3/T4 kept |

Texts the encoder cannot pack (no truth boolean): K2 97, K2-iso 24, DEC 35. They are excluded from RESCUED / NEIGHBOUR / FALSE_T denominators and a CRC-valid output there is UNKNOWN.

## 2. L1 and L2 (tier B as lean runs it, ORIG, BP)

- RESCUED: K2 **0 / 1,211**, K2-iso 2 / 310. K2: NEIGHBOUR 25, FALSE_T 2 (the first-pass "FALSE_T 27" split: 25 payloads were another WSJT-X decode of the cycle).
- Unsat (median, p25–p75): V3 K2 19 (14–25), best-of-5 7 (4–9); K2-iso 18 / 6. Round-0 K2 like for like (n = 297): probe tier A 9, probe tier B 16, lab V3 16, lab best-of-5 6; best-of-5 ≤ probe A in 72.1 %, V3 ≤ A in 24.2 %.
- **NOISE control (2,000, ORIG): V3 23 (17–30), best-of-5 7 (5–10), median gap 15 (K2: 12); share with best-of-5 ≤ 6: NOISE 40.0 %, K2 48.6 %.** The fall from V3 to best-of-5 is mostly the min-of-5 order statistic; "best-of-5 reaches tier A's level" does not separate K2 from noise.
- L2 placement (|estimate − WSJT-X position|): K2 |ΔF| p10/p50/p90 = 0.10 / 0.48 / 1.81 Hz, |Δt| 0.005 / 0.04 / 0.105 s; DEC 0.06 / 0.31 / 0.72 Hz. Estimate nearer N than T in 3.0 % of K2 (|dF| < 3.2 Hz: 19.4 % of 175; 3.2–6.4: 2.8 %; 6.4–12.5: 0.7 %; beyond: 0 %). Edge flag 5.4 % (DEC 0.2 %).

## 3. Table A: RESCUED (BP / OSD columns), ORIG audio

n with truth: K2 1,211, K2-iso 310, DEC 465, NOISE 2,000. FALSE_N per 2,000. Neighbour = payload equals another WSJT-X decode of the cycle.

| Family | K2 | K2-iso | DEC | K2 NEIGH | K2 FALSE_T | FALSE_N |
|---|---|---|---|---|---|---|
| L1 (native, BP) | 0 | 2 | 454 | 25 | 2 | 0 |
| L3a grid as-is, V3 + 4 sets | 0 / 0 | 0 / 0 | 17 / 17 | 2 | 0 / 0 | 0 / 0 |
| L3b 4×4 FINE-GRID, all | 3 / 3 | 12 / 14 | 184 / 184 | 16 | 1 / 4 | 0 / 1 |
| L3c WSJT-X ±1 Hz × ±0.05 s (99), V3 only | 4 / 4 | 24 / 26 | 280 / 280 | 8 | 1 / 1 | 0 / 2 |
| L3c, V3 + 4 sets | **12 / 12** | **50 / 52** | 362 / 362 | 15 | 1 / 4 | 0 / 4 |
| L4 est T1 clip 2σ | 1 | 7 | 337 | 17 | 2 | 0 / 1 |
| L4 est T1 clip 3σ | 0 | 2 | 322 | 17 | 2 | 0 / 1 |
| L4 est T2 (classic proxy + V3) | 0 | 13 | 217 | 21 | 1 | 0 / 1 |
| L4 est T3 (per-symbol weight) | 1 | 5 / 6 | 112 | 9 | 1 | 0 / 0 |
| L4 est T4 (erasure) | 0 | 0 | 189 / 190 | 16 | 1 | 0 / 1 |
| L4 best-position T1 2σ | 4 | 26 | 286 | 8 | 1 | 0 / 0 |
| L4 best-position T2 / T3 / T4 | 0 / 0 / 1 | 13 / 3 / 5 | 143 / 48 / 94 | 8 / 3 / 7 | 0 / 0 / 0 | 0 |

Every other family and both columns are in `k2_llr_lab.json`. **Reading rule (§4 i–iii): no ORIG family is a build candidate** (best K2 RESCUED = 12, bar 65). L3c V3+sets in the OSD column also fails (ii) (FALSE_N 4/2,000 → 0.8 false per cycle against 0.018 gain) and (iii).

L3 by |dF| band (K2, L3c V3+sets, ORIG): < 3.2 Hz 0 of 163; 3.2–6.4: 0 of 105; 6.4–12.5: 0 of 262; 12.5–25: 1 of 288; 25–50: 11 of 393. Position does not help in the < 3.2 Hz band where L2 found displacement. Distance of the rescuing L3c position from tier B's estimate (|ΔF| Hz + |Δt|/0.1 s): median 0.25, p90 0.61 (64 rescues, K2 + iso).

Caveat on L3c coverage: the DEC reference under the same search recovers 362/465 = 77.8 % (L1 gets 97.6 % at its own estimate), because WSJT-X's DT is rounded to 0.1 s and the offset itself spreads 0.64–0.74 s, wider than the ±0.05 s window. L3c numbers are therefore a lower bound on "tier B placed at the true position" by about a factor 1.3.

## 4. L5, oracle residual (ORES; never a build candidate)

ORES removes every WSJT-X decode within ±60 Hz except T with the product fitter (median 2 fitted; 5.9–8.0 % of neighbours unpackable and not removed).

| Family (ORES) | K2 | K2-iso | DEC | K2 NEIGH | K2 FALSE_T | FALSE_N |
|---|---|---|---|---|---|---|
| L1 (native) | **55** (4.5 %) | 10 | 448 | 0 | 7 | 0 |
| L3a all | 9 / 9 | 0 | 166 | 0 | 1 | 0 |
| L3b all | 56 / 56 | 16 / 18 | 372 | 0 | 6 / 7 | 0 |
| L3c V3 + sets | **130 / 131** (10.7 %) | 56 / 58 | 426 | 0 | 8 / 9 | 3 / 6 |
| L4 best T1 2σ | 68 / 69 | 31 | 377 | 0 | 6 | 2 |
| L4 est T1 2σ / T2 | 41 / 41 | 14 / 17 | 420 / 391 | 0 | 6 | 1 / 0 |
| L4 est T3 / T4 | 22 / 18 | 6 / 1 | 299 / 365 | 0 | 4 | 0 |

Even with every neighbour decode oracle-removed, L1 rescues 4.5 % of K2 and the best family 10.7 %. Interference from the WSJT-X-decoded neighbours is a minor part of K2; the rest is not recoverable by subtraction alone at tier B's present LLR quality. K2-iso behaves like K2 here (L3c 18.7 % ORES against 16.1 % ORIG).

## 5. What the numbers say

1. **Tier B's walk is not placement-limited on crowded K2.** The estimate lands near T (L2) and a fine search around WSJT-X's position adds 12 of 1,211 (1.0 %).
2. **Best-of-5 unsat 6–7 on K2 is the noise floor of the order statistic**, not a near-miss population: NOISE shows the same fall (23 → 7).
3. **LLR-shape transforms do not help on K2** (all ≤ 4 rescued ORIG); T3/T4 reduce DEC decoding (112 and 189 of 465 against 319 for V3 alone), so they are not gentle.
4. **Isolated misses are placement-limited at the 0.25 Hz / 0.01 s scale:** L3c rescues 50 of 310 K2-iso (16.1 %), L3b 12, L4 at most 26, tier B's own estimate 2. This is an oracle-position result (WSJT-X's position is not available to lean); a blind version (the same search centred on tier B's own estimate) is not measured here.
5. **Cost:** L1 8–9 ms CPU per target; L3 + L4 about 5.2 s CPU per target and condition (ORIG); the whole stage 2 ran about 55 minutes wall on 14 workers.

## 6. Predictions KL-1..6 (data for the ledger; scoring is the Architect's)

| ID | Prediction | Observed |
|---|---|---|
| KL-1 | estimate nearer N than T in ≥ 25 % of K2 | 3.0 % |
| KL-2 | L3c rescues ≥ 10 % of K2 | 12 / 1,211 = 1.0 % |
| KL-3 | an L4 family on ORIG meets the reading rule | none (best K2 RESCUED 4) |
| KL-4 | L1 on ORES rescues ≥ 30 % of K2 | 55 / 1,211 = 4.5 % |
| KL-5 | on K2-iso, L3 rescues more than the best L4 family | L3c 50 against best L4 26 (ORIG) |
| KL-6 | best-of-5 within 2 of V3's median on K2 | gap 12 (19 against 7) |

## 7. Addendum: is ORES a clean oracle? (Architect request, HK-026; scripts `k2_llr_lab3.py`, `k2_llr_lab4.py`)

- **RESCUED by T's WSJT-X SNR band, BP, with truth (K2 | DEC):** at ≥ −10 dB, L1 ORES 14/258 | 230/238; L3c-sets ORES 32/258 | 224/238; L1 ORIG 0/258 | 232/238. Other bands in `k2_llr_lab.json` (stage 3 rows). A clean oracle would bring K2 near DEC; it does not.
- **K2 at ≥ −10 dB that fail L1 on ORES (244 of 258):** 21 % had an unpackable neighbour left in; with complete removal K2 still decodes 13/206 (DEC 195/201). V3 unsat median ORES 20 against ORIG 18.
- **Classic-proxy tier A (`ft8_extract_llrs_at` at the probe row):** K2 ORIG 0/1,211, ORES 9/1,211; DEC ORIG 10/465, ORES 104/465; FALSE_N 0/2,000 both. The proxy is a weak instrument at that position (DEC itself decodes 2 % ORIG), so this does not test lean's real tier A.
- **True-tone presence of T (share of the 79 symbols whose strongest tone is the true one, best of 99 oracle positions, median; chance 0.125):** ≥ −10 dB: K2 ORIG 0.35, ORES 0.62; DEC ORIG 0.75, ORES 0.86; K2-iso ORIG 0.68. 29 % of K2 at ≥ −10 dB sit below 0.25 on ORIG, 5 % on ORES.
- **Removal quality (N's own presence at N's position, 1,227 K2 with a packable N):** ORIG median 0.78, ORES 0.18; 70.7 % fall below 0.25; the same across |dF| bands.
- **Reading:** the fit removes the listed neighbours (about 71 % to chance), yet crowded K2 targets at the same reported SNR as DEC show much weaker tone presence and do not decode. The lab supports "not recoverable by subtracting the WSJT-X-listed neighbours with tier B's LLRs"; it does NOT support "K2 is not recoverable by subtraction". Unexplained: unlisted energy on T, or WSJT-X's SNR inflated for crowded decodes. KL-4's miss is partly unreadable.

## 8. Stage 2 (spec §6b, Captain's option B): is T weaker than its label, or is something else on it? (scripts `k2_llr_lab5.py`, `k2_llr_lab5_report.py`; JSON block `stage5`)

Offline, no filter, no `src/`. libft8 pin `0ef023d5…d77b` (checked by the loader, shim version checked). Stage 1's populations as drawn (K2 1,308, K2-iso 334, DEC 500, NOISE 2,000). Run cost: 1,822 s wall on 14 processes (main run), 100 s (C5, C6), 19 s (repeat rate). Primary rows = T ≥ −10 dB with complete removal (K2 206, DEC 201, K2-iso 79); other bands and "all" rows are in the JSON.

### 8.1 Checks, before anything is read

| Check | Result |
|---|---|
| **C5** M1 slope on synthetic cycles (Q-text, white noise, 20 cycles per level) | **PASS**: slope 0.960 (bar 0.9–1.1). Uncalibrated means at true −20/−15/−10/−5/0 dB: 13.18 / 17.62 / 22.47 / 27.42 / 32.30; spread (sd) 0.32 / 0.20 / 0.14 / 0.07 / 0.06 dB. |
| **C6** I/S rise for an injected neighbour at f + 12.5 Hz, 100 DEC on ORES+ | **PASS**: median error against the expected rise +0.002 / +0.011 / +0.015 dB at −6 / −3 / 0 dB (MAD 0.12–0.15); 100/100 within ±1.5 dB at every level. Expected and measured rises are small (1.3 / 2.4 / 4.0 dB), because I/S carries a noise baseline, so the instrument's range for a −6 dB neighbour is about 1.3 dB. |
| **C7** ORES+ equals ORES bit for bit where nothing extra was removed | **PASS**: 3,722 of 3,722 targets. |
| **C8** per-slice DEC calibration constants within 1.5 dB | **FAIL**: S40 31.04, H40 32.68, H20 34.02 dB (range 2.98). Per the spec M1 is reported per slice and not pooled; each target is calibrated with its own slice's constant. |

Consequence of C8: the pooled M1 medians below are shown for orientation only. Per slice at ≥ −10 dB (ORES+, complete removal), median Δlabel K2 against DEC is +1.23 against +0.18 (S40), −1.31 against −4.80 (H40), −3.98 against −1.94 (H20): K2 minus DEC is +1.05, +3.49 and −2.04 dB, no common sign. M2 and M3 do not use the calibration and are not affected.

Instrument notes: lean's `nc.tsv` carries DT in 0.1 s steps, so each lean result's position was refined to the nearest published probe row (|dF| ≤ 1.5 Hz): 6,128/6,469 (S40), 8,064/8,768 (H40), 7,826/8,707 (H20) matched (94.7 / 92.0 / 89.9 %); the rest use the quantised value. The floor is the 20th percentile over 200–2,800 Hz in the same X units, taken from ORIG audio for every condition.

### 8.2 ORES+ and S50

- **Extra signals removed by ORES+** (lean results within ±60 Hz that WSJT-X did not list and that are not T): K2 3.7 % have at least one (1,259 / 46 / 3 with 0 / 1 / 2); at ≥ −10 dB 4.1 %. K2-iso 4.8 %, DEC 10.4 %, NOISE 15.1 %. 157 lean results near K2 were unpackable (not removable).
- **S50:** DEC's L1 rescue on ORIG is 97.6 % overall and at least 50 % in every band, so S50 is "below the lowest DEC SNR" (−24 dB), and WEAK uses −24 dB (conservative, as the spec says). **Note for reading:** with that S50, WEAK can only fire for a target measured at −24 dB or lower, so the WEAK row is hard to trigger for T ≥ −10 dB by construction; the Δlabel and Δrep rows are the informative evidence on weakness.
- **I90** (DEC ORES+ I/S p90): ≥ −10 −9.34; −10..−15 −8.11; −15..−20 −7.19; < −20 −5.52 dB.

### 8.3 Measures at T ≥ −10 dB, complete removal (median; pooled, see C8 for M1)

| | K2 ORIG | K2 ORES | K2 ORES+ | DEC ORES+ | K2-iso ORES+ |
|---|---|---|---|---|---|
| SNR_meas (calibrated) | −5.56 | −8.68 | −8.68 | −8.98 | −10.34 |
| Δlabel | +0.39 | −2.77 | −2.77 | −2.45 | −5.60 |
| I/S (dB) | −3.54 | −7.96 | −7.96 | −14.42 | −11.16 |
| I/S p90 | −0.22 | −3.23 | −3.23 | −9.41 | −7.14 |
| share O_k > S_k | 0.37 | 0.18 | 0.18 | 0.05 | 0.16 |
| same, thirds | .46/.41/.38 | .19/.15/.15 | .19/.15/.15 | .04/.04/.04 | .31/.11/.04 |

- K2's non-T energy is about 6.5 dB above DEC's at the same reported SNR even after ORES (I/S −7.96 against −14.4) and its median sits above DEC's p90. It is spread over the whole cycle (thirds .19/.15/.15), unlike K2-iso, whose excess is concentrated in the first third (.31/.11/.04, an early-cycle overlap).
- Local-floor Δlabel (ORES+): K2 −2.28, DEC −2.00.

### 8.4 Classes on ORES+ (exclusive: WEAK, then INTERFERED, then NEITHER)

| T ≥ −10 dB, complete removal | n classified | WEAK | INTERFERED | NEITHER |
|---|---|---|---|---|
| **K2** | 206 (30 more have no true tones) | 11 (5.3 %) | **115 (55.8 %)** | 80 (38.8 %) |
| K2-iso | 79 | 6 (7.6 %) | 23 (29.1 %) | 50 (63.3 %) |
| DEC (reference) | 201 | 6 (3.0 %) | 18 (9.0 %) | 177 (88.1 %) |

K2 INTERFERED in the other bands: −10..−15 55.1 %, −15..−20 53.6 %, < −20 48.0 % (DEC 11.0 / 11.8 / 9.1 %).

### 8.5 Rescue on ORES+ against ORES (BP, with truth; Table A cells in the JSON)

| | K2 ≥ −10 complete (n 206): ORES → ORES+ | K2 all (n 1,211): ORES → ORES+ | DEC ≥ −10 complete (201) |
|---|---|---|---|
| L1 (tier B as lean runs it) | 13 → 13 | 55 → 57 | 195 → 196 |
| L3c V3 | 14 → 14 | 64 → 64 | 169 → 170 |
| L3c sets | 30 → 30 | 120 → 121 | 194 → 195 |
| L3c all | 31 → 31 | 130 → 131 | 195 → 195 |

FALSE_T unchanged (3 of 206 at ≥ −10); NOISE FALSE_N of 2,000 (ORES → ORES+): L1 0 → 0, L3c V3 2 → 3, sets 1 → 2, all 3 → 4. L1 is reported as lean runs it (V3 then the walk); the V3-only and best-of-5 views are the unsat medians on ORES+: K2 V3 19, best-of-5 6. ORES+ is an oracle and never a build candidate.

### 8.6 Repeat rate (6b.5 ran: the ALL.TXT cycles are contiguous, 15 s steps; 30 s gaps: 1 in S40, 10 in H20, none in H40; one 45 s gap in H20)

| Band | K2 repeat rate (n standard) | DEC repeat rate | Δrep vs ISOLATED repeat, K2 | DEC |
|---|---|---|---|---|
| ≥ −10 | **0.825** (257 of 291; 34 non-standard excluded) | **0.942** (243 of 262; 19 excluded) | median −2.0 (n 13) | 0.0 (n 25) |
| −10..−15 | 0.757 | 0.925 | −1.0 (n 20) | −2.0 (n 24) |
| −15..−20 | 0.716 | 0.862 | −2.0 (n 22) | −3.0 (n 6) |

Δrep against crowded repeats is 0 at ≥ −10 dB for both. A positive K2 Δrep against isolated repeats would have supported WEAK; it is zero or negative, and the counts against isolated repeats are small.

### 8.7 Reading (rule 6b.7; the Captain decides)

- Main finding at ≥ −10 dB, complete removal: **INTERFERED holds 55.8 % of K2** (one class above 50 %), and **ORES+ rescue is 1.00 × ORES** (13 against 13; bar 2×). By the table in 6b.7 this is the branch "the energy comes from signals nobody decoded": removing lean's own unlisted results frees almost nothing (only 4 % of K2 had one), and only joint multi-signal demodulation could help. The spec's recommendation for that branch is to stop K2.
- Against a WEAK reading: pooled Δlabel K2 against DEC is −0.32 dB; per slice it has no common sign (C8); Δrep against isolated repeats is not positive; WEAK holds 5.3 %.
- Caveats: the INTERFERED margin over the 50 % bar is 5.8 pp and the bar is a judgement call; I/S carries a noise baseline (C6 range); C8 failed, so M1 is not pooled; K2-iso also shows 29 % INTERFERED, so part of the interference excess is not specific to crowding; 13 % of K2 at all bands have an unpackable neighbour (the "all" rows are in the JSON).

### 8.8 Predictions KL-7..11 (data; scoring is the Architect's)

| ID | Data |
|---|---|
| KL-7 WEAK > 50 % of K2 (≥ −10, complete, ORES+) | 5.3 % |
| KL-8 INTERFERED > 50 % | 55.8 % |
| KL-9 ORES+ L1 ≥ 2 × ORES L1 (K2 ≥ −10) | 13 against 13, ratio 1.00 |
| KL-10 K2 median Δlabel ≥ 3 dB below DEC's | −0.32 dB pooled (−2.77 against −2.45); per slice +1.05 / +3.49 / −2.04 dB for K2 minus DEC, so no common sign |
| KL-11 repeat rate within 10 pp of DEC's | 0.825 against 0.942, gap 11.7 pp |

## 8.9 Addendum: is the I/S left by N's own fit? (Architect request 2026-11-29, HK-018 / HK-026; script `k2_llr_lab6.py`, JSON `stage6_report.json` in the scratch folder, block `stage6` in `k2_llr_lab.json`)

Same ORES+ audio and classes as §8. N = the nearest WSJT-X decode attributed to T in stage 1 (K2) or the nearest one within 50 Hz (DEC). N's residual presence = stage 1's true-tone hit share at N's own position on ORES (chance 0.125; "at chance" < 0.25). K2 ≥ −10 dB, complete removal, 206 targets (all have a packable N); all bands: 1,055.

**Correction made inside this run:** the first version of the attribution matched N's tone to T's symbol index k, which is wrong when N and T are not time-aligned. The reported figures use N's symbol index under T's k-th symbol window (mid-symbol rule from the two DTs); symbols where N is not transmitting count as no hit and chance 0. The I/S and class tables did not depend on it.

### 8.9.1 INTERFERED share and median I/S by N's residual on ORES

| K2, ≥ −10 dB complete | n | INTERFERED | median I/S (dB) |
|---|---|---|---|
| all | 206 | 55.8 % | −7.81 |
| **N < 0.25** | **130** | **45.4 %** | −9.34 |
| N ≥ 0.25 | 76 | 73.7 % | −6.03 |
| DEC (reference) | 201 | 9.0 % | −14.42 |

By |dF| (Hz) INTERFERED, N < 0.25 | N ≥ 0.25: < 3.2 61.5 % (13) | 94.1 % (17); 3.2–6.4 20.0 % (5) | 83.3 % (6); 6.4–12.5 48.4 % (31) | 80.0 % (10); 12.5–25 43.6 % (39) | 64.3 % (28); 25–50 42.9 % (42) | 60.0 % (15). All bands: N < 0.25 45.4 % (724), median I/S −7.54; N ≥ 0.25 71.3 % (331), −5.77; DEC 10.0 %, −12.98.

### 8.9.2 N-attribution: share of T's symbols with O_k > S_k whose strongest off-tone bin is N's tone bin (observed / chance, ratio)

| ≥ −10 dB, complete | symbols | ORIG | ORES+ |
|---|---|---|---|
| K2 all | 3,389 (ORES+) | 0.380 / 0.100 = **3.80×** | 0.189 / 0.082 = **2.30×** |
| **K2, N < 0.25** | 1,980 | 0.373 / 0.094 = 3.95× | 0.091 / 0.071 = **1.30×** |
| K2, N ≥ 0.25 | 1,409 | 0.392 / 0.109 = 3.60× | 0.327 / 0.099 = **3.31×** |
| K2 INTERFERED and N < 0.25 | 994 | 0.387 / 0.099 = 3.93× | 0.117 / 0.077 = 1.51× |
| DEC against its nearest neighbour | 1,371 (ORES+) | 0.291 / 0.082 = 3.58× | 0.079 / 0.062 = 1.27× |

By |dF| on ORES+, K2 N < 0.25 (ratio): < 3.2 2.10×, 3.2–6.4 1.14×, 6.4–12.5 1.07×, 12.5–25 1.34×, 25–50 0.80×; K2 N ≥ 0.25: 2.37×, 4.70×, 3.75×, 3.34×, 3.23×. Chance is 1/7 where N's bin falls among T's 7 off-tone bins and 0 otherwise, so it is small (about 0.07–0.10). All bands, ORES+: K2 all 1.99×, N < 0.25 1.20×, N ≥ 0.25 3.25×, DEC 1.08×; ORIG: K2 4.04×, DEC 3.5×.

### 8.9.3 Does a cleaner N removal decode K2? (rescue on ORES+, BP, with truth)

| ≥ −10 dB, complete | K2 N < 0.25 | K2 N ≥ 0.25 | DEC N < 0.25 | DEC N ≥ 0.25 |
|---|---|---|---|---|
| n | 130 | 76 | 180 | 21 |
| L1 rescued | **10 (7.7 %)** | 3 (3.9 %) | 178 (98.9 %) | 18 |
| L3c sets rescued | 24 (18.5 %) | 6 (7.9 %) | 174 (96.7 %) | 21 |

All bands: K2 N < 0.25 L1 46 / 724 (6.4 %), N ≥ 0.25 9 / 331 (2.7 %); DEC N < 0.25 366 / 375.

### 8.9.4 Reading against the Architect's rule (the Architect rules; the Captain decides)

- **Rule as written:** (a) INTERFERED stays ≥ 50 % where N is at chance, and (b) the N-attributed share is within 2× chance. (b) holds where N is at chance (1.30×, DEC 1.27×). **(a) fails narrowly: 45.4 % against 50 %** (130 targets; the bar is a judgement call). Taken literally the rule's "otherwise" clause applies.
- **What the split shows:** two groups. For 37 % of K2 (76 of 206) a clear residue of N remains on ORES; there INTERFERED is 74 % and the attribution is 3.3× chance, so N's fit residue is a real contributor. For 63 % (130) N is at chance; there INTERFERED is still 45 % against DEC's 9 % (five times), and the energy is not attributable to N (1.3×), so it is something else.
- **Ceiling on a better fit:** with N already at chance, K2 still decodes 7.7 % (L1) against DEC's 98.9 % in the same situation. A perfect N removal for the 76 residual targets would, on that evidence, move them toward 7.7 %, a gain of about 3 targets of 206 on L1 (3 → about 6) and about 8 on L3c sets (6 → about 14), not toward DEC's rate. Fit quality is not what separates K2 from DEC.
- **Caveats:** presence and I/S are correlated with crowding (N ≥ 0.25 targets have closer or stronger neighbours), so the split is not a causal test; mid-symbol alignment is approximate where N's and T's symbol boundaries straddle; the attribution only sees N, not other residue.
