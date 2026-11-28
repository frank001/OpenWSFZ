# K2-LLR-LAB: why does tier B fail on signals it was handed? (offline measurement)

**To:** QA, who builds and runs it (QA tooling only; no Developer task)
**From:** Architect, 2026-11-28
**Approved:** Product Owner, 2026-11-28 ("go", on the Architect's K2 report after sparring with QA).
**Why:** K2 ("found, tried, failed") is about half of what lean still misses after FINE-GRID: **317 / 458 / 533** cases on S40 / H40 / H20 (`fg_analyze.json`, arm fgF). The sparring with QA on 2026-11-28 found:
- Tier B ran fully (C3 + BP) on **100 %** of K2 targets.
- On the SAME candidates, the best attempt's unsatisfied parity checks are **tier A 6 / 6 / 7 against tier B 14 / 14 / 16** (median; QA, `_qa-scratch\lc-base\k2_spar\`).
- Isolated misses of the same kind show the same gap (A 9 / 7 / 8 against B 19 / 15 / 18), and found-tried-failed is **69 / 88 / 71 %** of isolated misses too.
- **Retry ordering is ruled out:** T was tried on a residual with N already subtracted in 99 % of K2 cases (QA recount, SUB round r = subtracted at the start of round r).
- WSJT-X AP was never enabled at this station (Captain), so WSJT-X decodes all of these without a-priori help.

Both tiers use 50 BP iterations and the same `ftx_normalize_logl` (variance 24). The gap therefore has one of two causes. Either **tier B decodes at a worse place** (its own estimate, ±2 Hz / ±0.12 s argmax, `cf_estimate`; tier A decodes at the grid position), or **its LLRs are worse at the same place** (metric shape or reliability). This lab separates the two on real audio, before any decoder code is written.

**Process:** a measurement on recordings and probe rows already on disk. **No `src/` or `native/` change, no build, no replay, no HK-039 record, no bars on the decoder.** Its result decides whether a build spec follows, and which one. Expected run time under 2 hours, so no go is needed (rule of 2026-11-18). QA pilots **12 targets first** and reads the controls before the full run. If the full run would exceed 2 h, QA subsamples (seed 20261128) and does not ask.

---

## 0. Tools: existing libft8 exports and QA wrappers

| Export | Use here | Existing wrapper (QA) |
|---|---|---|
| `ft8_coherent_fallback_at` | tier B's own path (estimate, V3, BP); returns `est_df_hz`, `est_dt_s`, `bp_ldpc_errors` | `coh-fallback/cf_native.py`, `cf_a2.py` |
| `ft8_coherent_fallback_sets_at` | per-set outcomes and raw LLRs: V3 + C1 / J2 / J3 / N1 | `coh-multiset-build/mb_b1.py` |
| `ft8_coherent_llr_at` | coherent LLRs at a position AS-IS, no search (D1) | to check |
| `ft8_extract_llrs_at` | **classic-A proxy** LLRs at a position (classic's waterfall, 2×2 lattice, no FINE-GRID / THIN) | `coh-gain/cg_common.py`, `coh-multiset/ms_run.py` |
| `ft8_ldpc_decode_llrs` | BP (and optionally OSD) on any caller vector; normalises to variance 24 itself | **to write or check** |
| `ft8_subfeas_compute_analytic`, `ft8_subfeas_fit_signal` | fit and remove WSJT-X decodes offline | `cs-ceil/cc_lib.py` |
| `ft8_encode_message` | tones from text, inside the one reading function (HK-037) | `cq-ap-psk/c28_ghosts.py` |

Known limits, named up front (QA, round 2):
- **The lab's A arm is a classic proxy, not lean's tier A.** Lean's "A 6 against B 14" comes from the probe rows only and is quoted, not reproduced.
- **The original audio reproduces round-0 conditions only.** Most K2 attempts were in residual rounds. §2 L5 approximates the residual; it is not lean's residual.
- **A pure LLR scale cannot be tested.** `ft8_ldpc_decode_llrs` normalises it away. Only transforms that change the LLRs' *shape* are tested (§2 L4).
- **The anchor convention** of `coherent_fallback.c` (`:24-28`, R3) differs from the probe's time column (0.66 s offset to the WSJT-X DT). QA calibrates it from lean's published round-0 tier-B rows before anything else (check C0).

## 1. Population

All from the fgF probe runs (`_qa-scratch\lc-base\runs\fgF_*`, `libft8.dll` pin `0ef023d5…`), with the same classification as `fg_analyze` (QA's assertion of 317 / 458 / 533 must pass):

- **K2:** all **1,308** crowded targets T with their nearest WSJT-X neighbour N.
- **K2-iso:** all **334** isolated misses with a failed kept candidate at T and no WSJT-X decode within ±50 Hz.
- **NOISE:** failed kept CAND rows with no WSJT-X decode and no lean result within ±20 Hz and ±0.5 s, from the same cycles. **2,000 of them, seeded 20261128**, drawn in proportion to the slices' candidate counts.
- **DEC (positive control):** **500** crowded WSJT-X decodes that lean's tier B decoded in round 0, seeded 20261128.

For every target the run records the slice, the cycle and T's position: the grid position of the best failed CAND row, plus WSJT-X's frequency and DT read inside the one function. For K2 it also records N's position and the dSNR and |dF| band (CS-MAP's bands). **No message text leaves the reading function; it returns tones, positions, SNR and a boolean "same text as WSJT-X" only (HK-037, NFR-021).** Working files go to `D:\Projects\claude\_qa-scratch\k2-llr-lab\` and are kept.

## 2. Arms (per target)

Each arm is run on two audio conditions:
- **ORIG:** the cycle's WAV as the harness reads it.
- **ORES ("oracle residual", best case):** ORIG with **every WSJT-X decode within ±60 Hz except T** fitted and removed with `ft8_subfeas_fit_signal`. This also removes decodes lean never made, so it is an upper bound, not lean's residual. NOISE and K2-iso get it too, for parity; for them it removes their ±60 Hz WSJT-X neighbours if any.

| Arm | What | Answers |
|---|---|---|
| **L1** | Tier B as lean runs it: `ft8_coherent_fallback_at` at the grid position, then the multi-set walk (`sets_at`). Report V3 alone AND best-of-5. | Does the lab reproduce lean? Is V3's unsat representative of the walk? |
| **L2** | Tier B's estimate `(f0 + est_df, t0 + est_dt)` against T's WSJT-X position and against N's position. Distances reported as **distributions**, never one threshold (WSJT-X resolution: 1 Hz, 0.1 s). Also the estimate's edge flag. | **Placement:** does tier B's argmax leave T, and where does it go? |
| **L3** | Coherent LLRs AS-IS (`ft8_coherent_llr_at`) at **(a)** the grid position, **(b)** the 4 × 4 FINE-GRID sub-positions around it, **(c)** a fine search around WSJT-X's position: ±1.0 Hz in 0.25 Hz steps × ±0.05 s in 0.01 s steps (99 positions). For each: V3 and the 4 sets, then BP. | Does T decode when tier B is put in the right place? |
| **L4** | LLR shape transforms at tier B's own estimate AND at L3(c)'s best-unsat position, applied before BP: **T1** clip at ±2σ and ±3σ of the vector; **T2** classic-A proxy (`ft8_extract_llrs_at`) + V3, each normalised first, summed (diversity); **T3** per-symbol reliability weight: each data symbol's 3 LLRs × 1/(median off-hypothesis tone power of that symbol), normalised by the median weight; **T4** symbol erasure: zero the 3 LLRs of data symbols whose largest off-hypothesis tone exceeds the chosen tone. | Are the LLRs, not the place, the defect? |
| **L5** | L1, L3 and L4 again on ORES. | How much is interference that a better subtraction could remove? |

T3 and T4 need the per-symbol tone amplitudes, which no export returns. QA computes them with its own clean-room Python coherent reference (the source `coherent_fallback.c` was ported from), at the native estimate. **Check C3 must first show that reference reproduces the native V3 LLRs.** If C3 fails, drop T3 and T4, report it, and do not repair them.

**Decoding rules (every arm):**
- BP only, 50 iterations, in the primary column. OSD (depth 2) goes in a separate column, never pooled with BP.
- A K2 / K2-iso target counts as **RESCUED** only if a CRC-valid output's text **equals WSJT-X's** at T (one boolean, computed inside the reading function).
- A CRC-valid output with **any other text** at a K2 / K2-iso target counts as **FALSE_T**. Any CRC-valid output on a NOISE target counts as **FALSE_N**.
- 🔴 **Search-breadth parity (QA round 2).** NOISE and DEC get **exactly** the same positions, sets, transforms and audio conditions as K2. A family (arm × transform × condition × BP / OSD) is "rescued" or "false" for a target if ANY of its attempts is. Counts are per target, per family.

## 3. Checks, before any result is read

- **C0 (anchor):** the time offset between lean's published round-0 tier-B rows and the export's anchor convention is calibrated on DEC (median and p10–p90 reported). A spread wider than ±0.02 s STOPs the run and gets a report.
- **C1 (instrument reproduces lean):**
  - **C1a:** L1 on ORIG decodes **≥ 95 %** of DEC (lean decoded them with the same code).
  - **C1b:** on K2 targets whose best failed attempt was in **round 0**, L1 on ORIG fails in **≥ 90 %**.
  - Bars: 95 % comes from "same code, same audio, same position modulo calibration", allowing 5 % for anchor rounding. 90 % allows for the candidate-position mismatch between the probe's grid and the export's lattice snap. Both are new (HK-038); the pilot measures them and QA reports them before the full run.
  - If C1a fails, the run STOPs (wrong anchor or wrapper). If only C1b fails, it is reported and the run continues; L1 results are then read only as "the lab's tier B", not lean's.
- **C2 (FALSE_N floor):** L1 on ORIG over NOISE must give FALSE_N ≤ 2 in 2,000. Lean's own tier B passed these exact candidates without a decode; a higher count means the wrapper differs.
- **C3 (Python reference):** on DEC, the Python V3 LLRs correlate with the native V3 at ρ ≥ 0.99 (median per target). Otherwise T3 and T4 are dropped (§2).
- **C4:** K2 assertion 317 / 458 / 533 passes, and NOISE / DEC sizes are as drawn.

## 4. What is reported

Per slice and pooled, separately for K2, K2-iso, NOISE and DEC:

1. **Table A, the main one:** per family, **RESCUED (n, % of targets), FALSE_T, FALSE_N per 1,000 NOISE targets**, BP and OSD columns.
2. L1: unsat distribution, V3 against best-of-5, ORIG against ORES; and the share of K2 whose walk would have changed the probe's "B 14".
3. L2: distributions of |estimate − T| and |estimate − N| in Hz and s, by |dF| band and dSNR band; share of K2 where the estimate is nearer N than T; the same against DEC as the reference shape.
4. L3: RESCUED by position source (grid / FINE-GRID sub-positions / WSJT-X search); for rescued targets, the distance of the rescuing position from tier B's estimate.
5. L5 against L1 / L3 / L4: the interference share.
6. Run cost (CPU-s per target per arm), pilot and full.

**The reading rule (mechanical; HK-021).** It frames the report and does not gate anything: the numbers are reported, the Captain decides (minimal-test rule, 2026-11-24). A family is a **build candidate** only if ALL of these hold:
- (i) **RESCUED ≥ 65 K2 targets pooled.** That is 5 % of the 1,308 K2 targets, ≈ 0.26 pp of the 24,910 WSJT-X decodes on the three slices. 0.26 pp is the size of the smallest change shipped so far in the rebuild: FINE-GRID H20 +0.60 pp; payload-fit H40 +0.97 pp. A smaller lever is not worth a native build at today's CPU (18 against the 6.31 target).
- (ii) **Projected false ≤ 0.1 × projected gain per cycle**, i.e. precision ≥ ~90 %:
  - projected false per cycle = (FALSE_N / 2,000) × the slice's failed kept candidates per cycle in fgF (QA counts them from the probe rows; the xn figures were 45,322 / 69,543 / 70,117 over 170 / 240 / 240 cycles);
  - projected gain per cycle = RESCUED / cycles.
  - The 90 % comes from the plan's K2 lesson (a union whose gains were 90 % false was rejected). Its precision is stated, not assumed.
- (iii) **FALSE_T ≤ 0.1 × RESCUED.**

L5 (ORES) families can never be build candidates, since ORES is an oracle. They are read only as "how much a better subtraction could buy".

## 5. Predictions (scored at the ruling, in the ledger)

| ID | Prediction | p |
|---|---|---|
| KL-1 | L2: tier B's estimate is nearer N than T in ≥ 25 % of crowded K2 targets | 0.35 |
| KL-2 | L3(c) (WSJT-X-position search, ORIG, BP) rescues ≥ 10 % of K2 | 0.40 |
| KL-3 | At least one L4 family on ORIG meets the reading rule (§4 i–iii) | 0.30 |
| KL-4 | L5: tier B as-is (L1) on ORES rescues ≥ 30 % of crowded K2 | 0.50 |
| KL-5 | On K2-iso, L3 rescues more targets than the best L4 family | 0.40 |
| KL-6 | Best-of-5 unsat is within 2 checks of V3's median on K2 (the walk does not hide a near-miss) | 0.60 |

Calibration note: the ledger shows "findable localised defect" calls running high, so KL-1 to KL-3 are deliberately below 0.5.

## 6. Out of scope

- Any decoder change.
- A lean-tier-A export or a probe column for tier B's estimate (src changes, HK-011); they follow only if this lab names a lever.
- The synthetic two-signal study.
- OSD as a lever on its own (classic K5, only reported as a column here).
- Retry ordering (ruled out, 99 % retried).

## 6a. Rulings on QA's pilot (2026-11-28)

The pilot used 12 K2, 40 round-0 K2, 60 DEC and 200 NOISE targets; `libft8.dll` = pin `0ef023d5…`.

1. **C0 corrected (Architect error, HK-038).** The ±0.02 s spread bar ignored that WSJT-X logs DT in 0.1 s steps, so its p10–p90 can never be narrower than about 0.1 s. New C0: **the median offset is the same on all three slices to within 0.02 s; the spread is reported.** Pilot: 0.68 / 0.68 / 0.68 s, p10–p90 0.64–0.74: passes. Only L3(c) uses WSJT-X's DT, and its ±0.05 s search covers the quantisation.
2. **Texts the encoder cannot pack** (hashed calls and similar): excluded from the RESCUED / FALSE_T denominators and counted per population. A CRC-valid output at such a target is reported as **UNKNOWN**, never as rescued or false.
3. **C1b population:** K2 targets whose best failed attempt was in round 0, as QA drew them. Confirmed.
4. **C1a** is decided on the full DEC (500), not on the pilot (56 / 59).
   - Text-equivalence misses (the same payload written differently) may be fixed by comparing in a normalised form inside the reading function. The bar is not moved.
   - If, after that, more than 5 % of DEC fail for any other reason (no CRC, or a different payload), the run STOPs and QA reports.
5. **Order:** L1 + L2 on the full populations first, then C1a / C2 at full size go to the Architect, then L3–L5.
6. **Noted, not scored:** on the 11 pilot K2, V3's median unsat is 23 against **7 for the best of the 5 sets**. If that holds at full size, the probe's tier-B "14" mostly reflects V3 (`b_err` is V3 only), and the A-against-B gap is smaller than it looked. KL-6 is scored at full size only.

## 7. Deliverable

A result note `qa/rr-study/results/2026-11-26-lc-base/k2-llr-lab-result.md` plus `k2_llr_lab.json` and the scripts under `qa/decoder-rebuild/` (`k2_llr_lab.py`, `k2_llr_lab_report.py`). The note holds aggregates only and names the controls' outcomes first. It rides in the next sprint PR.
