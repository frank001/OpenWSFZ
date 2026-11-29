# TB-START: why is tier B knife-edge in its start frequency? (offline measurement)

**To:** QA (QA tooling only; no Developer task)
**From:** Architect, 2026-11-29
**Approved:** Product Owner, 2026-11-29 ("let's investigate that start-frequency sensitivity in tier B"). This lifts the decoder pause for this arm only.
**Why:** FG-LOSS (`spec-fg-loss.md` §5a–§5b; QA `fg-loss-result.md` §6–§7) showed the following. On 46 round-0 decodes that `fgF` lost, with the same code and the same audio, tier B decodes 31 when it starts from `xn`'s lattice point and 0 when it starts from `fgF`'s candidate, 1.5625 Hz away. A start change of 0.005 Hz flips about 2 of 46. Starting ±0.04 s away in time changes nothing. The cause is unknown, and it sits inside tier B. It may also matter beyond FINE-GRID's losses: tier B is the tier that fails on K2.

**Process:** offline, on the original audio and the populations already on disk. No `src/` or `native/` change, no build, no replay, no HK-039 record. Under 2 h, so no go is needed. QA's clean-room Python reference (validated against native V3 by K2-LLR-LAB C3) may be used. HK-037 / NFR-021 as before. Working files go to `D:\Projects\claude\_qa-scratch\tb-start\` and are kept.

## 0. The hypothesis, from the code (`native/ft8_lib_vendor/refine/coherent_fallback.c` at `ea2c1d14`, unchanged on `main`)

- **The estimator's objective** (`cf_surface_accumulate`, `:256–300`) is |Σ over all 21 Costas symbols of the symbol's correlation × exp(−j 2π df i / 2000)|, with `i` the absolute decimated sample index (`:268–276`). It is a single coherent sum over the three Costas blocks at symbols 0, 36 and 72 (`kCostasStart`, `:80`).
- **In df, that surface is an array pattern.** Three blocks spaced D = 36 × 0.16 s = 5.76 s give:
  - teeth repeating every 1 / D ≈ **0.174 Hz** (grating lobes);
  - a first null at 1 / (3D) ≈ **0.058 Hz** from each tooth;
  - an envelope from the 1.12 s blocks of about ±0.9 Hz.
- **The surface is sampled at 0.1 Hz** (`CF_DF_STEP_HZ`, `:69`; DF grid `:269`), anchored on the start f0 (`cf_set_carrier`, `cf_estimate` `:338–351`).
  - At 0.05 Hz from a tooth, the three-block pattern is down to about 0.18 of its peak.
  - So how well the true tooth is sampled depends on frac((f_true − f0) / 0.1 Hz).
  - A start 1.5625 Hz away moves that fraction by 0.0625 Hz, about one tooth width. A time shift does not move it.
  - That fits all three observations.
- **The LLR stage** (`cf_v3_llrs`, `:402–480`) uses per-symbol 320-sample DFTs plus coherent sums over 2–3 adjacent symbols at `f0 + est_df`. It is fairly tolerant of a df error of 0.1–0.2 Hz (about 10° per symbol at 0.174 Hz). So if the hypothesis holds, the damage probably comes through the argmax choosing a **wrong tooth with a wrong dt, or a far peak**, not through a small df error. §2 S1 tells these apart.

This is a hypothesis. The arm measures it; it does not assume it.

## 1. Populations

- **P46:** the 46 round-0 L-TRIED decodes of FG-LOSS §6–§7. Two starts each: `xn`'s lattice point (X) and `fgF`'s failed candidate (F), both snapped as in FG-LOSS §7.
- **DEC:** K2-LLR-LAB's 500, start = the probe row. **NOISE:** its 2,000, same.
- **K2 (secondary, read only as a side result):** K2-LLR-LAB's 1,211 packable K2 targets, start = the probe row.

## 2. Measures and arms

**S1, surface anatomy** (Python reference; same objective as native, evaluated on a fine grid: df ±2 Hz in 0.005 Hz × the native 49 dt steps). For each target × start, report:
- the fine-grid argmax (df*, dt*) and the native 0.1 Hz-grid argmax (df_n, dt_n);
- the ratio of the native peak to the fine peak;
- a **class**, exclusive and in this order:
  - **SAME:** |df_n − df*| ≤ 0.05 Hz and |dt_n − dt*| ≤ 0.005 s;
  - **TOOTH:** df_n lies within 0.03 Hz of df* ± k × the measured tooth spacing, k = 1 or 2;
  - **FAR:** everything else.
- the same classes, with (df*, dt*) taken from the X start's fine surface, for the F start: is F's fine surface the same surface, merely sampled differently?

**S2, grid-phase sweep** (native `ft8_coherent_fallback_sets_at`, as lean runs it). From F, starts at f0 + 0.00, 0.01, …, 0.09 Hz, with t unchanged (10 starts). Report RESCUED per offset and best-of-10. If the hypothesis holds, rescue depends on the grid phase and not on the distance, and best-of-10 approaches X.

**S3, fix emulation.** The estimate is replaced, then the LLRs are taken AS-IS at the new position (`ft8_coherent_llr_at`, V3), then BP (`ft8_ldpc_decode_llrs`):
- **E0:** native estimate (control; it must reproduce native V3's outcome on P46 within 2 targets);
- **E1:** fine-grid argmax (0.005 Hz), the oracle of the estimator;
- **E2:** native grid, then a local refinement of ±0.05 Hz in 0.005 Hz steps around the native argmax (21 extra df points at the argmax's dt ± 1 step). This is the cheap fix;
- **E3:** native surface at 0.05 Hz steps (twice the df points). This is the simple fix.

S3 is V3 only, because the sets walk is not reachable at an off-grid position without src. That is stated in the report, and E0 is the like-for-like reference.

Every S2 / S3 arm is run from both X and F on P46, and from the probe row on DEC, NOISE and K2.

## 3. Checks, before any result is read

- **C9 (the comb is real):** on DEC (X = the probe row), the median spacing between the fine surface's main tooth and its nearest grating lobe is within **10 % of 0.174 Hz** (1 / 5.76 s, from `:80`). If it is not, §0's model is wrong. That is reported, and S1's TOOTH class is dropped (the rest is read as description).
- **C10 (reference equals native):** the Python surface sampled on the native 0.1 Hz grid gives native's argmax on ≥ 98 % of DEC (rounding ties excepted, counted).
- **C11 (E0 reproduces native):** within 2 targets on P46 and within 1 % on DEC.
- **False-decode reference first (lesson E223):** E0's own FALSE_T on P46 and FALSE_N on NOISE are measured before any E1–E3 bar is read. The bars below are stated relative to them.

## 4. Reading rule (mechanical; frames the report, gates nothing; the Captain decides)

- **Mechanism confirmed** if C9 holds and, on P46:
  - ≥ 70 % of F-start failures are TOOTH or FAR;
  - ≥ 70 % of X-start rescues are SAME.
  - The 70 % is a judgement bar; the shares are reported regardless.
- **Lever** if E2 or E3, started from F, meets all of:
  - **≥ 25 of 46** rescued. That is 80 % of X's 31: E0 at X is the reference, and the fix should come close to it;
  - FALSE_T on P46 ≤ E0-at-X's own count + 2;
  - FALSE_N ≤ E0's FALSE_N + 2 per 2,000 (the K2-LLR-LAB C2 denominator);
  - DEC rescued ≥ E0's DEC count − 5 (1 % of 500).

  A lever leads to a small build spec. Since rounds ≥ 1 are untested here, that build is measured by one replay, numbers reported.
- **Side result, K2:** E1–E3 K2 rescues are reported against E0 on K2. They cannot reopen K2 by themselves (the Captain closed it); a large number is reported to him as data.

## 5. Predictions (scored at the ruling, in the ledger)

| ID | Prediction | p | Class |
|---|---|---|---|
| TS-1 | C9 holds (tooth spacing within 10 % of 0.174 Hz) | 0.75 | C |
| TS-2 | Mechanism confirmed per §4 | 0.50 | H |
| TS-3 | E2 or E3 is a lever per §4 | 0.40 | H |
| TS-4 | S2 best-of-10 from F rescues ≥ 25 of 46 | 0.50 | H |
| TS-5 | The best of E1–E3 rescues ≥ 65 K2 more than E0 | 0.15 | H |

## 5a. Ruling (Architect, 2026-11-29; the Captain decides)

QA's `tb-start-result.md`. Checks C9, C10 and C11 PASS; E0's false-decode reference was measured first. TS-1 and TS-4 HIT; TS-2, TS-3 and TS-5 MISS.

**What §0 got right and what it got wrong**
- **Right:** the surface is a comb (spacing 0.165 Hz), and tier B's outcome is periodic in the grid phase with a 0.1 Hz period (S2), not in the distance from the start.
- **Wrong:** "under-sampling lowers the true peak". The 0.1 Hz grid samples the comb well (peak ratio 0.93–0.94). It decides which of several **near-equal teeth** wins.
- **Mechanism rule not met as written** (48.4 % against the 70 % bar).

**What actually governs the decode (QA's oracle additions)**
- The Costas-only argmax is often not the true position: native is right in 27 % of DEC, and even a 0.005 Hz grid in only 52 %.
- Even so, 98 % of DEC decode, because tier B decodes over a contiguous df interval of about ±0.25 Hz on weak signals and ±0.4 Hz or more on strong ones. The ±0.17 Hz teeth fall inside it.
- Starting at the true (all-symbols) position decodes **fewer** P46 targets than native tier B started from X.
- So for weak signals near threshold, whether tier B decodes is a lottery over its start. A better estimator does not remove it: no E1–E3 arm reaches 25 of 46 from F, and E1 and E3 cost DEC decodes with the sets walk.

**Correction to FG-LOSS** (`spec-fg-loss.md` §5b, and plan §0.4's "knife-edge" line)
- P46 was selected as "`xn` decoded it, `fgF` did not". At the other nine grid phases, either start rescues 8–25 of 46, and the X and F curves mirror each other.
- **FINE-GRID's 44 / 101 / 148 losses and its 185 / 226 / 203 gains are draws from the same grid-phase lottery.** They are not a fine-grid defect, and the net gain stands as measured.
- My FG-LOSS reading ("the start position is the cause") was right on the selected set and misleading as a description of the decoder.

**Is there a lever?**
- **None of the planned estimator swaps is a lever.**
- **What the lottery does offer is diversity:** a second tier-B call at a different grid phase (e.g. +0.05 Hz). On P46 the best of 10 phases reaches 27–33.
- That is the same trade as FG-LOSS (B): one more tier-B call per failed candidate (≈ 0.0096 CPU-s × about 400 a cycle ≈ +3.8 CPU-s, about +22 %). Its gain on an **unselected** population is unmeasured.
- **Recommendation: pause** (the Product Owner's standing direction), with the mechanism now understood and filed.
- If he wants it priced, one offline run will do: the union of phases 0.00 and 0.05 on an unselected set of round-0 failed candidates matched to WSJT-X decodes, with NOISE FALSE_N and DEC loss, in about 10 minutes. Nothing else is proposed.

## 5b. Pricing the second grid phase (Product Owner, 2026-11-29: "let qa try the second grid position")

Offline, original audio, round 0 only, native `ft8_coherent_fallback_sets_at` as lean runs it. No src, no replay, about 10 minutes.

**Predicate (what a build would do).** When tier B fails on a kept round-0 candidate at (f0, t0), call it once more at (f0 + 0.05 Hz, t0). The +0.05 Hz offset is half the grid period, so it is the phase furthest from the first call. If the first call decodes, nothing changes, so no existing decode can be lost.

**Population (unselected).** Every kept round-0 candidate in `fgF` (all three slices) whose final round-0 outcome failed. A **target** is such a candidate within ±3.2 Hz and ±0.16 s of a WSJT-X decode that lean never published in that cycle (any round), with the nearer-decode attribution rule of K2-LLR-LAB. Every other failed candidate is a **non-target**.

**Report:**
1. **RESCUED:** targets whose second call gives WSJT-X's text. Also FALSE_T: a CRC-valid output with other text, against a WSJT-X decode or against a decode lean already published.
2. **False on non-targets:** CRC-valid outputs of the second call on all non-target failed candidates. This is a direct count, so no NOISE projection is needed; NOISE 2,000 is reported beside it.
3. **Projected gain:** RESCUED, de-duplicated per WSJT-X decode, in pp of each slice's WSJT-X decodes and pooled. It is round 0 only, a lower bound for the whole loop, and stated as such.
4. **Cost:** second calls per cycle × the measured mean CPU-s per call, as CPU-s per cycle and as % of `fgF`'s CPU per cycle.
5. **Sensitivity, flagged post hoc:** the same at +0.03 and +0.07 Hz. These are read only as "is 0.05 a fair choice", never as a choice made after the look.

**Reading rule (frames, does not gate; the Captain decides):** a build spec follows only if all of these hold:
- the pooled projected gain is **≥ 0.26 pp** (the same bar as K2-LLR-LAB §4 (i): the smallest change shipped so far);
- false outputs (item 2, plus item 1's FALSE_T) are **≤ 0.1 × RESCUED** (K2-LLR-LAB §4 (ii)–(iii), precision ~90 %).

The CPU cost is reported for his decision and is not part of the rule.

**Predictions (ledger at the ruling):**

| ID | Prediction | p | Class |
|---|---|---|---|
| TS-6 | Pooled projected gain ≥ 0.26 pp | 0.35 | H |
| TS-7 | False outputs ≤ 0.1 × RESCUED | 0.55 | H |

## 5c. Ruling on the second phase (Architect, 2026-11-29; the Captain decides)

QA's `tb-start-result.md` §7. The population was unselected: 75,198 failed round-0 candidates, 1,822 targets. NOISE 0 of 2,000.

**At +0.05 Hz**
- **Gain:** 49 rescued, **0.197 pp pooled** (S40 0.06, H40 0.20, H20 0.30). It is a round-0 lower bound.
- **Cost:** **+5.8 % CPU** (about 1.0 CPU-s per cycle).
- **False:** 27 outputs have unknown text, **0.55 × RESCUED**. Another 165 are copies of decodes already published, which lean's DUP rule drops.

**Reading rule: both parts fail.** The gain is short of 0.26 pp, and the false share is far above 0.1. TS-6 and TS-7 MISS. **No build spec follows.**
- **A repeat check of the 27 unknowns would not change this.** Even if every one were real, they would be added unconfirmed (ours_only) decodes, not matched gain, and ours_only is already over its target (5.23 % against 4.27 %).
- **The post-hoc 3-phase union (67, 0.269 pp, about +17 % CPU)** was not part of the predicate and is not read as passing.

**Status: closed.** The decoder work pauses again (Product Owner, 2026-11-29).

## 6. Reported

A note `qa/rr-study/results/2026-11-26-lc-base/tb-start-result.md` (aggregates only; checks C9–C11 and the false-decode reference first), `tb_start.json`, and the script `qa/decoder-rebuild/tb_start.py`. Also run cost per call for E2 and E3 against native. It rides in the sprint PR.
