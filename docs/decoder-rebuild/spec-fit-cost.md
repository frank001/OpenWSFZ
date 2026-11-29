# FIT-COST: make the lean decoder's signal fit cheaper

**To:** QA (turn §2–§4 into one Developer task; QA owns §5–§7)
**From:** Architect, 2026-11-29
**Approved:** Product Owner, 2026-11-29: "let's look at the cpu usage and see if we can improve the lean decoder in that aspect", then "go with your recommendations, all 3 together" (F1 + F2 + F3 in one change, one replay).
**Why:** the fit is two thirds of the decoder's CPU (§1). It is a brute-force search over 201 + 41 + 201 full-length template evaluations plus six large FFTs per decoded signal. Earlier speed-ups (DR-2e D2 and the sub-feas speed redesign) were held to bit-identical output. This change drops that requirement: the fit's answers may differ in the last digits, and the decoder's output may change slightly. The replay (§6) measures by how much, and the Captain decides.
**Scope:** CPU only. The decoder pause stands for every other kind of decoder work.

**Process:**
- `native/` changes, so the work needs a separate Developer session (HK-011), and the Developer does NOT run ASan, UBSan or fuzz locally.
- QA reviews under HK-039 before the replay and runs `pre_merge_check.py` before the push (HK-006).
- QA starts `native-asan-weekly.yml` by hand on the branch before merge.
- Minimal test rule (2026-11-24): unit tests, review, one replay, and the Captain decides.
- One branch, one PR (sprint rule).

## 1. Where the CPU goes today (Architect, from data on file)

**Source:** QA's REMOVE-CLASSIC replay, arm B (`feat/remove-classic` `8c0d45db`, the code now on `main` `befff52d`), `lean.csv` per-stage columns. Run folders: `D:\Projects\claude\_qa-scratch\lc-base\runs\rcB_{S40_L_n170,H40_L_n240,H20_L_n240}`. Lean at 16 threads, defaults (thin, osr 4 × 4), probe on.

| CPU-s per cycle | S40 | H40 | H20 |
|---|---:|---:|---:|
| **Fits** (`fit_cpu_ms`, rounds 1–3) | **12.21** | **11.35** | **10.34** |
| Residual decode (`decode_cpu_ms`) | 2.85 | 2.85 | 2.57 |
| Residual search + other | 0.10 | 0.10 | 0.10 |
| XC round (`xr_cpu_ms`, includes its own fits) | 0.67 | 1.04 | 1.21 |
| Round 0, .NET host, probe (process total minus the above) | 2.49 | 2.58 | 2.56 |
| **Process total** (`arm.json` `cpu_s_per_cycle`) | **18.33** | **17.93** | **16.78** |
| Fits as a share of the total | 67 % | 63 % | 62 % |

**CPU noise of one replay** (for §6): arms A and B of REMOVE-CLASSIC published the same rows to within one, yet their CPU per cycle differed by −2.6 / +0.7 / −2.7 %.

## 2. Where the fit spends it (code at `main` `befff52d`, `native/ft8_lib_vendor/subfeas/subfeas_fit.c`)

`fine_fit_with_drift` and `lp_envelope`, per signal, N_TX = 151,680 samples:

| Step | What it does | Work per fit |
|---|---|---|
| 1 (`:612–638`) | Δt search: 201 offsets (±100 ms, 1 ms steps), each a full-length mix + decimation + 4,096-point FFT | 201 full passes |
| 2 (`:653–672`) | ḟ search: 41 drift values, each rebuilds the template with `r_fit_drift` (about 303,000 `cos`/`sin` calls), shifts it, and mixes + decimates the full length | 41 full passes, about 12.4 million trig calls |
| 3 (`:684–740`) | Δt refined again: the same 201 offsets, direct full-length correlation | 201 full passes |
| Template | `compute_smoothed_track`: one 262,144-point FFT convolution (2 large FFTs) | 2 large FFTs |
| Envelope | `lp_envelope`: two FFT convolutions, `num` and `den` (4 large FFTs) | 4 large FFTs |

**Architect's operation count (an estimate, not a measurement):** step 2's trig is the largest item, then step 1, then step 3, then the six large FFTs. F1–F3 together remove roughly 70–85 % of the fit's operations. Section 7 records the prediction; the replay measures it.

## 3. The change (Developer; one commit or one per item, his choice)

### F1: the drift search without the trig

**The maths.** `instantaneous_phase` adds the drift term `drift_hz · (t/T − 0.5)` to the instantaneous frequency, with `drift_hz = ḟ · T`, `T = 12.64 s`. Its contribution to the phase at sample i is

  φ_d(i) = (2π/FS) · drift_hz · [ i(i+1) / (2·FS·T) − (i+1)/2 ],

a fixed quadratic in i scaled by ḟ. The template therefore factors as r(ḟ)[i] = r(0)[i] · e^{jφ_d(i)}, and the step-2 product at the fixed offset is

  x[i] · conj(r(ḟ)[i]) = P0[i] · e^{−jφ_d(i)},  with P0 = x · conj(r_base(0)) at step 1's best offset.

**The change.**
1. Compute the **decimated** P0 once. This is the 2,371-sample image Y0 that `freq_search_fused` already builds for step 1's best offset: keep it from step 1, or recompute it once.
2. For each of the 41 ḟ values, multiply Y0[m] by e^{−jφ_d(64·m)}, the chirp at the decimation kernel's centre sample 64·m (see `freq_search`'s kernel description, `:494–497`). Then run `freq_search_finish` (the 4,096-point FFT, the droop correction and the argmax) unchanged.
3. Cost per ḟ value: 2,371 complex multiplies and one small FFT, instead of a full template rebuild and a full-length pass. The 41 × 2,371 chirp values may be computed with `cos`/`sin` (about 97,000 calls per fit, against 12.4 million today) or from a table built once per workspace. Note that φ_d for ḟ = k·step is k times φ_d for one step.
4. The final template at (ḟ*, Δf*) is built once, as today (`:678–681`).

**Error (Architect's bound, for the Developer to check, not to take on trust).**
- Within the 128-sample kernel support, the chirp's local frequency is at most `drift_hz/2` ≤ 0.632 Hz. The phase across the support therefore moves by at most 2π · 0.632 · 64 / 12,000 ≈ 0.021 rad.
- The signal part of P0 is near DC and smooth over the block, so the kernel is symmetric about the centre and the first-order term cancels. What is left is about 1e-4 of the peak value.
- The curvature term is about 9e-6 rad.
- **The §5 tolerance test is the check.**

### F2: coarse-to-fine time search (steps 1 and 3)

The correlation peak in Δt is about a symbol wide (160 ms: a misaligned template meets the wrong tone over a fraction |τ|/160 ms of each symbol). A 4 ms grid therefore cannot step over it.

- **Step 1.**
  - Evaluate k ∈ {−100, −96, …, +100} (51 values), with the same buffer-edge validity rule as today.
  - Take the best coarse k_c. Then evaluate k ∈ [k_c − 3, k_c + 3] that are not yet evaluated (6 more).
  - The answer is the maximum over all evaluated k. **On an exact tie the lowest k wins**, which is today's rule: the first strictly greater value wins while scanning k upwards.
  - If no coarse k is valid (the valid range is narrower than 4 ms), fall back to today's full scan.
- **Step 3.**
  - Evaluate only k ∈ [k1 − 10, k1 + 10] (21 values, ±10 ms) around step 1's answer k1, with the same validity rule and tie rule.
  - The existing four-at-a-time scoring loop is kept.
  - If none is valid, return 0 as today.
- **Evidence the window is wide enough** (HK-026: check that the boundary is not where the data sits). The §5 test also reports, for the reference path on the fixtures, the distribution of |k3 − k1| (step 3's answer minus step 1's). **Any case with |k3 − k1| ≥ 8 is reported to QA**, because it would mean ±10 ms is close to the edge.

### F3: the envelope and the tone smoothing without four of the six large FFTs

- **(a) `den` is known in advance.** The fitted template has unit modulus: `r_base_final` is a unit-amplitude template times a frequency shift. So `den[i] = |r_seg[i]|²` is 1 to within float rounding, and `den_c` is the Hann window's 'same'-mode sum over the in-range samples.
  - Compute it **once per workspace**, in `workspace_init_constants`, from prefix sums of `hann_d` in double, with exactly `fft_convolve_same`'s index convention (`start = (W − 1)/2`, `out[i] = Σ_j b[j]·a[start + i − j]`, a = 1 on [0, N_TX)).
  - Use that table in place of the second convolution. The `> 1e-12f` guard stays: its smallest value is about W/4 ≈ 960, so it never fires.
- **(b) The smoothed tone track in closed form.** `tone_arr` is constant over each of the 79 symbols and zero outside. Its 'same' convolution with the Gaussian pulse is therefore
  - `out[i] = Σ_s tone_s · (S(n − s·SPS) − S(n − (s+1)·SPS))`, with n = start + i, start = (GAUSS_TAPS − 1)/2;
  - S is the cumulative sum of `pulse` (S(n < 0) = 0, S(n ≥ GAUSS_TAPS − 1) = the full sum), built once per workspace in double;
  - at most four symbols contribute to any sample;
  - the result is stored as `cf32` real parts, the precision today's code holds it at.
- **(c) Kept:** the `num` convolution (2 large FFTs) stays as it is. A running-sum Hann is possible, but it is not in this change.
- Buffers that the production path no longer touches (`pulse_spec`, `tone_arr`, `den_cf`, and `den_c` if replaced) may be dropped from the workspace. **That is the Developer's choice; it is not required.**

### What stays exactly as it is

- The search ranges (±100 ms, ±0.10 Hz/s at 0.005 steps, ±2.0 Hz).
- The envelope window (0.32 s).
- The fit-skip rule, the call sites in `ftz_decoder.c`, the workspace pool, and the cancel-flag checks: every loop of the new code checks the flag at least as often per unit of work as today.
- The thread count and every decoder default.

### Reference mode

`ft8_subfeas_set_reference_mode(1)` today selects the pre-D2 code, which is bit-identical to the D2 fast path. After this change, **the reference path is today's production path (D2)**, kept as test-only code so §5 can compare against it in one process. The pre-D2 branches inside it may be removed, because D2 is proven byte-identical to them (`LeanEngineFitCostTests.FastFit_IsBitIdenticalToTheReferenceFit`).

### Shim

Bump `libft8.version.txt` and rebuild the three binaries as `src/OpenWSFZ.Ft8/Native/BUILD.md` describes. Bump the version as `check_version_bump.py` requires.

## 4. Tests

- **Replace** `FastFit_IsBitIdenticalToTheReferenceFit` with a tolerance test on the same 38 signals plus the step 2c fixture (§5 check C1).
- **Expected values that change.** Tests that pin a fit-dependent digest or value are re-recorded, and the Developer lists each one, **with old and new values, in the commit message for QA**. They are not edited silently. Known candidates:
  - `RuleOff_RestoresStep2d_ByteForByte`: its in-process half compares the reference fit with the fast fit, so it now needs the tolerance comparison or a re-recorded digest;
  - `LeanEngineQsoApUnarmedGoldenTests`;
  - `SubfeasNativeSpeedTests`.
- **Must pass unchanged:** `SixteenThreads_ByteIdentical_AndEffective` (determinism across thread counts), the fit-skip rule tests, `ErrorAfterFirstChunk_ExportsNoResidual`, the cancel and AV-containment tests, and `freq_search_selftest.c`.
- **Reported, not asserted:** per-fit wall time, reference path against new path, from the existing timing harness (`tests/Ft8.FitProbe` `FitProfile` / `phase_timing.c`), on the 38 signals.

## 5. Checks (mechanical; QA runs them; each states its source)

| # | Check | Pass | Where the bar comes from |
|---|---|---|---|
| C1 | Tolerance test, new fit against reference fit, 38 signals + 2c fixture | Same return code for every signal. Where both fit: \|Δt\| ≤ 1 ms, \|Δf\| ≤ 1 bin (0.0458 Hz), \|Δḟ\| ≤ 1 step (0.005 Hz/s). Residual energy Σ(pcm − ŝ)² over the signal's span within 0.1 dB of the reference's. | The step bars are one grid step of the method's own searches (§3 constants). 0.1 dB is the Architect's judgement of "the same subtraction" (2.3 % of residual energy), not drawn from data. A failure is reported to QA, never loosened silently. |
| C2 | \|k3 − k1\| distribution, reference path, same signals (§3 F2) | Reported. Any case ≥ 8 is listed. | HK-026 |
| C3 | The §4 "must pass unchanged" tests | Green, with expected values unchanged | Determinism and safety are not in scope for change |
| C4 | Full `dotnet test` and the web JS tests, three OSes in CI | Green | Standing rule |
| C5 | `pre_merge_check.py` from a clean checkout of the tip | PASS | HK-006 |
| C6 | `native-asan-weekly.yml` started by hand on the branch | Green | Standing rule (2026-11-28) |
| C7 | The re-recorded expectations are listed with old and new values | Yes | §4 |

## 6. Replay (one; numbers reported; the Captain decides)

- **Corpus and runner:** the REMOVE-CLASSIC A/B setup, unchanged: `qa/decoder-rebuild/lc_base_run.py`, slices S40 (170 cycles), H40 and H20 (240 each), the same flags (`--probe --grid 1:4:4`, 16 threads).
- **Arms:** A = `origin/main` at the branch point. B = the branch tip.
  - **Both are run in the same session, one after the other, on an otherwise idle PC,** because CPU is the measure and machine state moves it by about ±3 % (§1).
  - A's rows may be checked against `rcB_*`: they should match to within the repeat churn.
- **Report, per slice:**
  - rate, ours_only and matched;
  - rows lost, gained and changed (frequency, DT, SNR, tier), keyed on cycle and message text, by code only (HK-037; aggregates in the report);
  - CPU-s per cycle, total and per stage (fit, residual decode, XC round), A against B;
  - `last_p95`, and abandoned and error cycles.
- **Reference for "no change":** a same-build pair (FG-LOSS `xn` and `xr`) lost 0/0/0 and gained 4/9/20 rows on these slices: up to 0.22 pp of H20's 9,154 WSJT-X decodes. QA used it as the reference in REMOVE-CLASSIC.
- **Architect's recommendation line** (the Captain decides, not a gate):
  - **ship if, on every slice, rate B − A ≥ −0.30 pp and ours_only B − A ≤ +0.20 pp.** −0.30 pp is about 1.4 × that largest same-build churn. +0.20 pp is the same judgement applied to extra decodes.
  - Outside that line, the Captain weighs the CPU saving against the loss.
- **Era:** if the rate moves by no more than the same-build churn on every slice, this is not a new era. Otherwise the Captain rules on the era with the merge.

## 7. Predictions (Architect, priced before any data; for the ledger)

| # | Prediction | P | Class |
|---|---|---:|---|
| FC-1 | Fit CPU per cycle, B/A ≤ 0.45 on every slice | 0.70 | C |
| FC-2 | Process CPU per cycle, B/A ≤ 0.70 on every slice | 0.65 | C |
| FC-3 | rate B − A ≥ −0.30 pp on every slice | 0.80 | C |
| FC-4 | ours_only B − A ≤ +0.20 pp on every slice | 0.80 | C |
| FC-5 | \|rate B − A\| ≤ 0.22 pp on every slice (inside the same-build churn) | 0.55 | C |
| FC-6 | `last_p95` B ≤ 0.85 × A on every slice | 0.60 | C |
| FC-7 | C1 passes at the Developer's first full run, with no tolerance changed | 0.70 | C |

## 8. Not in this change

- **The thread default.** 16 threads cost about +35 % CPU over 2 threads for the same decodes (DR-2e). Once the fits are cheaper, the latency and CPU trade-off changes. Revisit with this change's replay numbers, on the Captain's word.
- AVX2 or other compiler flags (the generic Linux build and `sol` cannot use AVX2).
- Skipping or simplifying fits for weak signals (that changes decodes by design).
- The residual decode (2.6–2.9 CPU-s) and round 0: the next items if the Captain wants more.
- Narrowing the inherited search ranges themselves.

## 9. Hand-off

- Architect → QA (this spec), QA → Developer (the task).
- The Developer works on a `feat/fit-cost` branch off `origin/main` and tells QA it is ready.
- QA reviews (HK-039), runs C1–C7 and the replay, and opens one PR.
- The Captain merges.
