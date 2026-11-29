# TB-START result: why is tier B knife-edge in its start frequency?

**Spec:** `docs/decoder-rebuild/spec-tb-start.md` (`arch/tb-start` 8c1b7722), From: Architect, To: QA, 2026-11-29; lifts the pause for this arm only. **Run by:** QA, 2026-11-29. Offline, original audio, populations on disk; **no `src/` or `native/`, no build, no replay, no HK-039 record.** Script `qa/decoder-rebuild/tb_start.py` (+ `tb_start_report.py`); numbers in `tb_start.json`; working rows in `D:\Projects\claude\_qa-scratch\tb-start\` (kept). Message text is never read; truth is a payload boolean computed inside (HK-037). libft8 pin `0ef023d5…` (fgF's, as lean runs it); no filter. Run cost: 148 s for 4,188 targets on 14 processes.

**Instrument.** The Python surface is QA's clean-room reference of native `cf_surface_accumulate` (`coherent_fallback.c:256–300`): the objective of `fine_sync.objective_surface` generalised to any df grid, evaluated on df ±2 Hz in 0.005 Hz steps (801 points; the native 0.1 Hz grid is every 20th point) by the native 49 dt steps. The LLR stage is the C3-validated Python V3 at the new position, then BP-only (`osd_depth` −1, 50 iterations, as lean's tier B). **Added beyond the spec, and said so:** (a) an ORACLE surface (all 79 true tones, same grid) to locate where the signal really is, because the Costas-only fine argmax is not the truth; (b) the sets walk (V3 + C1/J2/J3/N1, Python port) beside V3-only, checked against native first; (c) a decode-against-df-offset profile around the true position.

## 1. Checks and the false-decode reference (first)

| Check | Result |
|---|---|
| **C9** comb spacing within 10 % of 0.1736 Hz (1 / 5.76 s) | **PASS**: DEC median spacing from the main tooth to the nearest grating lobe **0.165 Hz** (−5.0 %), 500 of 500 with a lobe; p10 0.08, p90 0.175. (A lobe counts at ≥ 60 % of the main peak; at 25 % the array's 1/3-height sidelobes at 0.087 Hz are caught instead.) |
| **C10** Python on the 0.1 Hz grid gives native's argmax | **PASS**: 500 / 500 DEC (100 %, df and dt equal). |
| **C11** E0 reproduces native, V3 only | **PASS**: P46 at X 10 against native V3 10, at F 0 against 0; DEC 319 against 319; **no per-target disagreement** on any of the three. |
| **C11, sets walk** (my addition) | **PASS**: E0 with the sets 31 against native tier B 31 (X), 0 against 0 (F), DEC 454 against 454; no per-target disagreement. So the Python sets walk equals native tier B on every target tested. |

**False-decode reference, before any bar (lesson E223):** E0 from X on P46: **FALSE_T 1** (V3) and **4** (sets); E0 from F: 0 and 0. NOISE (2,000, start = the probe row): **FALSE_N 0** for E0, E1, E2, E3 with V3 and with the sets, and 0 for native V3 and native tier B. By arm, FALSE_T on P46 (X / F): V3 E0 1/0, E1 1/1, E2 1/0, E3 0/1; sets E0 4/0, E1 3/3, E2 4/1, E3 2/3.

## 2. S1: the surface (P46 = the 46 round-0 L-TRIED; X = xn's lattice point, F = fgF's failed candidate)

- **Native argmax against the fine argmax of its own Costas-only surface** (spec classes, tooth = 0.165 Hz from C9): X: SAME 21, TOOTH 25, FAR 0; F: SAME 13, TOOTH 31, FAR 2. DEC (500): SAME 186 (37 %), TOOTH 289 (58 %), FAR 25 (5 %). NOISE: 650 / 871 / 479; K2 (1,308): 398 / 703 / 207. **The comb is real: the native 0.1 Hz grid lands on a neighbouring tooth of the fine argmax in more than half of all targets.**
- Native peak over fine peak: median **0.944** (X; p10 0.856, p90 0.986), 0.931 (F), DEC 0.939. The grid samples the comb well: some tooth is always near a grid point, so the grid phase decides **which** tooth wins, not how high the peak is. The model's "down to 0.18 at 0.05 Hz off" applies to one tooth; neighbouring teeth are nearly as tall and one of them is near a grid point.
- **F against X:** the two starts' fine argmax is the same peak (≤ 0.05 Hz, ≤ 0.005 s) in 34 of 46 (median difference 0.0025 Hz, p90 1.18 Hz); F's native argmax against X's fine argmax: SAME 9, TOOTH 25, FAR 12. So F's surface is mostly the same surface, sampled differently.
- **Mechanism rule (spec §4):** C9 holds; **F-start failures that are TOOTH or FAR: 33 of 46 = 71.7 %** (bar 70 %, met by 2 targets); **X-start rescues that are SAME: 15 of 31 = 48.4 %** (bar 70 %, not met). **Mechanism not confirmed as written.** In particular 16 of the 31 X rescues decode from a native argmax that is on a different tooth than the Costas fine argmax.

### Where the signal actually is (ORACLE, 41 of the 46 P46 have re-encodable tones; DEC 465 with truth)

| | native argmax at the true position (≤ 0.05 Hz, 0.005 s) | another tooth (k × 0.165 ± 0.03 Hz) | far | median / p90 \|df error\| of the native argmax |
|---|---|---|---|---|
| DEC (465; 454 decode) | 125 (27 %) | 213 | 127 | 0.165 / 0.355 Hz |
| P46 at X (41; 31 decode) | 11 | 18 | 12 | 0.170 / 0.360 Hz |
| P46 at F (41; 0 decode) | 14 | 15 | 12 | 0.175 / **0.870** Hz |
| K2 (1,211; 0 decode) | 195 | 409 | 607 | 0.220 / 1.635 Hz |

- The **Costas-only fine argmax** is at the true position in 52 % of DEC (244 of 465), 18 of 41 (X). The Costas surface alone does not identify the true tooth, so a finer grid picks the tallest tooth, not the right one.
- Of the 14 F starts whose native argmax is at the true position, **all 14 still fail** (1 decodes when tier B is run at the oracle position). The oracle position itself decodes **20 of 41 with the sets (V3 only 9)** from the X-derived run and 14 of 41 from F, DEC 435 of 465 (V3 320), K2 3. That is **below native tier B from X (31 of 41; DEC 454)**: 12 targets decode at the native estimate and not at the oracle position, though the two differ by a median 0.15 Hz in df and at most 0.005 s in dt. **The best start for tier B is not the coherent all-symbols peak.**
- **Decode against df offset from the true position (profile, dt at the oracle's; P46 at X 41 targets, DEC every 5th 94):** each target that decodes does so over **one contiguous interval of df** (median 1 run). P46 with the sets: 25 of 41 decode somewhere within ±0.4 Hz, **median span 0.50 Hz** (p10 0.28, p90 0.82); aggregate decoded count 20 at 0, 19 / 18 at ±0.1, 16 / 15 at ±0.2, 15 at ±0.3, 13 at ±0.4; V3 only 8 to 10 across the range. DEC: 91 of 94 at 0, 86 / 86 at ±0.2, 82 / 83 at ±0.3, 75 / 77 at ±0.4. **Tier B tolerates a df error of about ±0.25 Hz on these weak signals (±0.4 or more on strong ones); the teeth at ±0.174 Hz are inside that window, the teeth at ±0.35 Hz and the far peaks are outside it.** That is why 73 % of DEC have a native argmax off the true tooth and 98 % still decode.

## 3. S2: grid-phase sweep (native `ft8_coherent_fallback_sets_at`, tier B as lean runs it; start + 0.00 … 0.09 Hz, t unchanged; 46 targets)

| Offset (Hz) | 0.00 | 0.01 | 0.02 | 0.03 | 0.04 | 0.05 | 0.06 | 0.07 | 0.08 | 0.09 | best of 10 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| from **X** rescued | 31 | 24 | 22 | 15 | 9 | 10 | 11 | 17 | 19 | 25 | **33** |
| from **F** rescued | 0 | 9 | 9 | 14 | 16 | 19 | 19 | 12 | 12 | 8 | **27** |
| from F, FALSE_T | 0 | 0 | 1 | 4 | 3 | 3 | 4 | 4 | 3 | 2 | |

Rescue depends smoothly on the grid phase (period 0.1 Hz) and not on the distance from the start. X's and F's curves are complementary: X is best at 0.00 and worst at 0.04 to 0.05, F is worst at 0.00 and best at 0.05 to 0.06. **Reading, which matters for FG-LOSS:** P46 was chosen as "xn decoded it, fgF did not", so X's 31 at phase 0.00 is selected, and F's 0 at 0.00 is the mirror of that selection. At the other nine phases the rescue from either start is **8 to 25 of 46 (mean 16.9 from X, 13.1 from F)**. The loss and the gain are two draws of the same grid-phase lottery: for these targets the decode probability from an arbitrary start is roughly a quarter to a half, which is the same mechanism that produced FINE-GRID's 185 / 226 / 203 gains. The 44 / 101 / 148 losses are therefore not evidence of a defect in the fine grid, and a fix has to be judged on an unselected population.

## 4. S3: estimator swap, then LLRs as they are at the new position (P46 from X and from F; DEC, NOISE, K2, ISO from the probe row)

V3 only (as the spec states; E0 is the like-for-like reference), rescued with truth:

| | P46 X (46) | P46 F (46) | DEC (465) | K2 (1,211) | ISO (310) | NOISE FALSE_N / 2,000 |
|---|---|---|---|---|---|---|
| native V3 | 10 | 0 | 319 | 0 | 1 | 0 |
| native tier B (V3 + sets) | 31 | 0 | 454 | 0 | 2 | 0 |
| **E0** native estimate | 10 | 0 | 319 | 0 | 1 | 0 |
| **E1** fine argmax (oracle of the estimator) | 9 | **5** | 327 | 1 | 9 | 0 |
| **E2** native grid + ±0.05 Hz refinement | 11 | **1** | 317 | 0 | 2 | 0 |
| **E3** 0.05 Hz grid | 8 | **3** | 324 | 0 | 6 | 0 |

With the sets walk (my addition; E0 equals native tier B exactly):

| | P46 X | P46 F | DEC | K2 | ISO | NOISE FALSE_N |
|---|---|---|---|---|---|---|
| **E0** | 31 | 0 | 454 | 0 | 2 | 0 |
| **E1** | 20 | **14** | 444 | 2 | 16 | 0 |
| **E2** | 28 | **2** | 449 | 0 | 4 | 0 |
| **E3** | 23 | **10** | 446 | 1 | 12 | 0 |

**Cost per call.** Native tier B mean 0.0096 CPU-s per call (4,234 calls; the Windows process clock ticks at 15.6 ms, so only means are usable). E2 and E3 cannot be run natively without `src/`. In the native surface each df point costs the same (the phase ramp over three regions plus 21 prefix sums), so **E3 (81 points) is 1.98× and E2 (41 + 21 refinement points) 1.51× the surface cost**; my Python reference, with its fixed per-call overhead, measures E3 at 1.63× and E2 at 1.75× the 41-point surface. The surface's share of a native tier-B call is not separable without `src/`; so E3 costs at most +100 % of tier B's surface and E2 at most +51 %.

## 5. Reading rule (the Architect rules)

- **Mechanism:** not confirmed as written (X rescues SAME 48.4 %, bar 70 %; F failures TOOTH or FAR 71.7 %, bar 70 %). What the data do support: the comb is real (C9); the native argmax is often a neighbouring tooth or a far peak; tier B tolerates about ±0.25 Hz (weak) and ±0.4 Hz or more (strong), so only an error beyond about two teeth or a far peak breaks the decode; and the decode outcome from a given start flips with the grid phase at the 0.01 Hz scale (S2).
- **Lever (E2 or E3 from F ≥ 25 of 46):** **no.** V3 only: E2 1, E3 3. With the sets: E1 14, E2 2, E3 10. None reaches 25, and none reproduces X's 31. The other three conditions: FALSE_T ≤ E0-at-X + 2: met for E2 and E3 (V3: E0-at-X 1; sets: 4); FALSE_N ≤ E0 + 2: met (0 against 0); DEC ≥ E0 − 5: V3 met (317 and 324 against 319); sets **not met for E1 and E3** (444 and 446 against 454), met for E2 (449). On the unselected DEC population the sets-walk arms lose 5 to 10 decodes against E0; the surface refinements do not help where tier B already works.
- **S2 best-of-10 from F:** **27 of 46** (≥ 25), with FALSE_T up to 4 per offset; from X 33.
- **Side result, K2 (data only; K2 is closed):** E1 / E2 / E3 minus E0 on 1,211 with truth: V3 +1 / 0 / 0; with the sets +2 / 0 / +1 (E0 0). Nowhere near 65. ISO (isolated misses, 310) is the only population where a fix shows anything: E1 with the sets 16 against 2 (+14), E3 12 (+10), E2 4 (+2); that is 4.5 % of ISO, a data point and not a result.
- **Predictions, data for your ledger:** TS-1 C9 holds (0.165 against 0.174). TS-2 mechanism confirmed: no (48.4 % / 71.7 %). TS-3 E2 or E3 a lever: no (3 and 10 at most, against 25). TS-4 S2 best-of-10 from F ≥ 25: yes (27). TS-5 best of E1 to E3 rescues ≥ 65 K2 more than E0: no (+1, sets +2).

## 6. What this means, in plain terms, and the caveats

- **Why a start of 1.5625 Hz changes the outcome:** the Costas-only objective is a comb of near-equal teeth 0.174 Hz apart; the 0.1 Hz grid, anchored on the start, decides which tooth wins; tier B tolerates only about a quarter-hertz of df error, so some grid phases land the winning tooth within the window and others do not. Neighbouring teeth are inside the window, so the failure needs a miss of two or more teeth or a far peak, and each target has its own phase at which it works. The hypothesis's grid-phase effect on the true tooth's sampled height is not what drives it (native over fine peak median 0.94).
- **No cheap estimator fix emerges from this arm.** Refining or finer-sampling the Costas surface selects the tallest tooth, which is the true one in only about half the targets, and it costs DEC decodes with the sets walk. The oracle position is not the best start either (12 targets decode at the native estimate and not at the oracle position), so "find the true frequency" is not the target; the decode window is centred elsewhere.
- **Selection:** P46 is a selected population (xn decoded it from X); its X and F numbers are the two ends of a draw, and S2's other nine phases are the unselected reference (8 to 25 of 46). The decisive unselected populations are DEC (E0 454; no fix helps), ISO and K2 (small effect).
- **Limits:** P46 is 46 round-0 cases on original audio (rounds ≥ 1 untested; their audio is the residual and is not on disk); 5 of the 46 have no re-encodable tones, so the oracle rows use 41; V3 only and the Python sets walk are used for E-arms (the Python sets equal native tier B on every target tested, C11-sets); the cost of E2/E3 is a model plus a Python measurement; the lobe threshold (60 %) was chosen after seeing that 25 % catches sidelobes, and the choice is stated.

## 7. Second phase (spec §5b, `arch/tb-start` 4bf325b2; Captain: "let qa try the second grid position"): pricing a second tier-B call at f0 + 0.05 Hz (`tb_start_p2.py`; block `second_phase` in `tb_start.json`)

Offline, original audio, round 0, native `ft8_coherent_fallback_sets_at` as lean runs it (fgF binary, pin `0ef023d5…`), no `src/`, no replay. Run cost 145 s for 1,278 jobs on 14 processes. **Predicate:** when tier B fails on a kept round-0 candidate at (f0, t0), call it once more at (f0 + 0.05 Hz, t0). A first-call decode is unaffected, so nothing can be lost.

**Population (unselected):** every kept round-0 fgF candidate whose final round-0 outcome is a failure, all three slices: **S40 19,502, H40 27,867, H20 27,829 = 75,198 second calls** (6 of them had no first tier-B run, B_SKIP or B_NOC3; they are included and counted). A **target** is such a candidate within ±3.2 Hz and ±0.16 s of the WSJT-X decode that is nearest to it in frequency (the K2-LLR-LAB nearer-decode attribution), when lean never published that decode in that cycle (`matched.csv`): **1,822 target candidates (403 / 637 / 782), for 1,821 distinct unpublished WSJT-X decodes** (402 / 637 / 782). The other 73,376 are non-targets.

### 7.1 Results at +0.05 Hz (the predicate)

| | S40 | H40 | H20 | Pooled |
|---|---|---|---|---|
| second calls | 19,502 | 27,867 | 27,829 | 75,198 |
| target candidates | 403 | 637 | 782 | 1,822 |
| **RESCUED** (target decodes, de-duplicated per WSJT-X decode) | **4** | **18** | **27** | **49** |
| projected gain, pp of the slice's WSJT-X decodes (6,773 / 8,983 / 9,154; 24,910) | 0.059 | 0.200 | 0.295 | **0.197** |
| CRC-valid outputs with other text on targets (FALSE_T, spec item 1): another WSJT-X decode / lean already published / unknown | 0 / 0 / 1 | 0 / 0 / 0 | 0 / 0 / 7 | 0 / 0 / 8 |
| CRC-valid outputs on non-targets (spec item 2): of a published WSJT-X decode / of a decode lean published / **unknown text** | 24 / 1 / 6 | 56 / 7 / 6 | 72 / 5 / 7 | 152 / 13 / **19** |
| NOISE (K2-LLR-LAB's 2,000), second call at +0.05 Hz | | | | **0 CRC-valid outputs of 2,000** |

- **Gain is a round-0 lower bound** (rounds ≥ 1 are untested: their audio is the residual and is not on disk). The 49 rescues are 2.7 % of the 1,821 unpublished WSJT-X decodes that have a failed round-0 candidate, and 19 % of the 264 L-TRIED losses of FG-LOSS (1.06 pp). No rescue came from a non-target candidate or from a different decode than the target's.
- **False outputs.** Strict (text equal to no WSJT-X decode of the cycle and to no decode lean published): **27** (19 on non-targets, 8 on targets). Broad, as item 2 is literally worded (every CRC-valid output on a non-target) plus item 1's FALSE_T: **192**, of which 165 are copies of decodes that are already published, which lean's existing duplicate rule drops. The 27 unknown-text outputs might include real signals that WSJT-X did not list; I have not checked (a repeat check over the next cycles would say). The NOISE count of 0 / 2,000 is the C2 comparator (bar 2).
- **Cost.** 114.7 / 116.1 / 116.0 second calls per cycle at a mean of **0.00859 CPU-s per call** (batch-measured over 75,198 calls) is **0.99 / 1.00 / 1.00 CPU-s per cycle, 5.5 / 5.9 / 5.9 % of fgF's 18.06 / 16.87 / 16.88 CPU-s per cycle** (about +5.8 %). The earlier 8-neighbour price was +150 %.

### 7.2 Sensitivity, post hoc (read only as "is 0.05 a fair choice"; not a choice made after the look)

| Offset | RESCUED (de-dup) | pp pooled | strict false | broad false | NOISE 2,000 |
|---|---|---|---|---|---|
| +0.03 Hz | 38 (6 / 14 / 18) | 0.153 | 29 | 184 | 0 |
| **+0.05 Hz** | **49 (4 / 18 / 27)** | **0.197** | **27** | **192** | **0** |
| +0.07 Hz | 27 (3 / 10 / 14) | 0.108 | 28 | 174 | 0 |

+0.05 Hz, the phase furthest from the first call, is the best of the three: **0.05 is a fair choice**. The three offsets reach partly different decodes: the union of the three is 67 (0.269 pp), of which 17 are reached only at +0.05 and 18 only at +0.03 or +0.07. A 3-phase union would cost three second calls per candidate (about +17 % of fgF's CPU); that is a post hoc number, flagged, and not a recommendation.

### 7.3 Reading rule (frames, gates nothing; the Captain decides)

- **Gain ≥ 0.26 pp pooled: no, 0.197 pp** (H20 alone 0.295 pp; H40 0.200; S40 0.059). Round 0 only, so a lower bound; the bar is not met by 0.063 pp, or 16 decodes.
- **False ≤ 0.1 × RESCUED: no.** Strict 27 against 49 rescued is 0.55; broad 192 is 3.9. Even on the strict count the false outputs are over half the rescues.
- **A build spec does not follow under the rule.** TS-6 (pooled gain ≥ 0.26 pp): no. TS-7 (false ≤ 0.1 × RESCUED): no.
- **Caveats:** round 0 only; "target" depends on the nearest-decode attribution and on `matched.csv`; the unknown-text outputs are not checked against later cycles; the 6 calls without a first tier-B run are not separated in the rescue count; the offset sensitivity is post hoc.
