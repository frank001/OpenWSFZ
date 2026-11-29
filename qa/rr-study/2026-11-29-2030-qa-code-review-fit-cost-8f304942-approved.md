# HK-039 review: FIT-COST (feat/fit-cost, `8f304942`, one commit on `qa/sprint-fit-cost` `68c9a07d`)

Reviewed-commit: 8f304942b6713535f3f8aa8d87cd539fce1eed54
Verdict: APPROVED

Source read: `native/ft8_lib_vendor/subfeas/subfeas_fit.c` and `.h` in full (diff), the three test files touched, the commit message. Spec `docs/decoder-rebuild/spec-fit-cost.md` §3 to §5.

## What was checked, against the spec

- **F1.** `decimate_product_fused` keeps step 1's image at the held dt; step 2 multiplies it by `z^kf` (`z = e^{-j phi_step(64 m)}`, per-workspace table in double, powers by repeated multiplication, 100 steps at most), then `freq_search_finish` unchanged. Sign checked by hand for kf < 0 (conjugate power). The image buffer is `scratch_a` (N_FFT entries, 4,096 needed); `freq_search_finish` touches only `scratch_search`, so there is no overlap. The final template is built once. `ws->r_base` is read-only through step 1, so it is still the kf = 0 template at step 2.
- **F2.** `dt_search_coarse_to_fine`: 51 coarse, then the unevaluated k within 3 of the best coarse, answer = maximum over all evaluated with the lowest k winning an exact tie, full-scan fallback when no coarse k is valid. Step 3: k1 ± 10, same validity rule, four-at-a-time scoring kept, 0 when none valid. Cancel flag checked before every evaluation and every group of four, as before.
- **F3.** `den_tab` from prefix sums of the Hann window in double with `fft_convolve_same`'s index convention; the `> 1e-12f` guard kept. Closed-form tone track from a cumulative pulse table, at most four symbols per sample, stored as float. The `num` convolution stays. The unit-modulus premise holds: `r_base_final` is `exp(j phase)` shifted by a frequency.
- **Reference mode** is the D2 fit (`fine_fit_with_drift_ref`, FFT tone track, den convolution); pre-D2 branches gone as the spec allows. New export `ft8_subfeas_fit_signal_ex` is a test seam; production calls it with `out_params` NULL.
- Search ranges, fit-skip rule, call sites, pool, threads, defaults: unchanged. No literal passed where a named constant exists (`DT_COARSE_STEP`, `DT_REFINE_HALF`, `DT_STEP3_HALF`, `CHIRP_N`).

## Tests

- C1 test replaces the bit-identical test, same 38 signals + fixture; asserts the spec's bars (1 ms, 1 bin, 1 step, 0.1 dB) with the reference path in-process. No sleeps. Reported: 35 of 38 fit, max |dt| = |df| = |fdot| = 0, residual < 0.0001 dB; |k3-k1| = 0:19, 1:11, 2:3, 3:1, 5:1 (none >= 8, max 5: the ±10 ms window is not at the edge). QA re-runs it.
- New C self-test (F1, F2, F3a, F3b) with its own bars, run by a managed wrapper; fails rather than skips without a compiler.
- Re-recorded expectations all carry old and new values in the commit message (RuleOff digest, 8 QSO-AP full hashes with the 8 portable hashes unmoved, SubfeasNativeSpeedTests 8.7). The third was not on the spec's candidate list; the Developer reported it. Accepted.

## Notes (none blocking)

1. **SubfeasNativeSpeedTests 8.7 loses its cross-build anchor.** It now compares with the in-process single-thread hash only. Accepted: FIT-COST is no longer bit-identical to base `2b39cf18` by design, and the C1 test carries the comparison.
2. **C1's all-zero deltas are plausible, not proof of a vacuous test.** The test compares the production path against the reference flag in one process; the 5.2x per-fit speedup and the changed digests show the two paths differ. QA's replay is the real check of decoder output.
3. **The managed self-test needs a C compiler on all three CI legs.** Push early so the macOS leg answers (TESTING_STRATEGY §11).
4. `VERSION` not bumped (no proposal.md). `check_version_bump.py` G9a/G9b decides; QA runs it in `pre_merge_check`.
5. The osx-arm64 `.dylib` is not rebuilt here (CI's, expected).

## Next (QA)

`pre_merge_check` from a clean checkout of the tip (HK-006), C1 re-run, manual `native-asan-weekly` after the push go, then the ONE A/B replay (spec §6).
