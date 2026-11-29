# FIT-COST: the one A/B replay (spec `docs/decoder-rebuild/spec-fit-cost.md` section 6)

**Result: CPU per cycle falls to 0.45 of arm A on every slice; the decoder's output is unchanged to within 1 row gained and 6 rows changed in 23,944.** Recommendation line (rate B - A >= -0.30 pp, ours_only B - A <= +0.20 pp on every slice): **met on all three** (+0.014 / 0.000 / 0.000 pp and 0.000 on ours_only). The Captain decides.

**Builds and runs (HK-022).** Arm A = `main` `befff52d` (`libft8.dll` `efe4c5245c72044b...`, shim 20260085). Arm B = `qa/sprint-fit-cost` `72bcc0da` = Developer commit `8f304942` plus QA's review record (`libft8.dll` `a7a4f2785867e747...`, shim 20260086). Both runs are `lc_base_run.py <slice> L <n> --tag fcA|fcB --bin <dir> --pin <sha256> --probe --grid 1:4:4` (16 threads, effort normal), asserted by the runner against the pin before and after each run. Same harness source (`Replay81`, `NoClassic=true`) built against each tree (managed `OpenWSFZ.Ft8.dll` expects 20260085 in A, 20260086 in B, checked in the bytes). Slices S40 (170 cycles), H40 and H20 (240 each); one session, 19:26Z to 19:59Z, A then B per slice, PC idle (build servers shut down first, the runner refuses to start with competitors up). 0 abandoned cycles and 0 error cycles in all six runs. Script `qa/decoder-rebuild/fit_cost_ab.py`; aggregates in `D:\Projects\claude\_qa-scratch\fit-cost-ab\ab.json`. Rows are keyed on cycle and message text inside the script only (HK-037).

**A reproduces the REMOVE-CLASSIC arm B** (same code): rows 6,469 / 8,768 / 8,707 as `rcB_*`; CPU per cycle 17.998 / 17.469 / 16.860 against 18.33 / 17.93 / 16.78 (the repeat noise of that note was -2.6 to +0.7 %).

| Slice | Rows A / B | Lost | Gained | Changed (freq, dt, snr) | Matched A / B (of WSJT-X) | Rate A / B | ours_only A / B |
|---|---|---:|---:|---:|---|---|---|
| S40 (170) | 6,469 / 6,470 | 0 | 1 (matched) | 3 | 6,116 / 6,117 (6,773) | 90.300 / 90.314 | 5.212 / 5.212 |
| H40 (240) | 8,768 / 8,768 | 0 | 0 | 2 | 8,021 / 8,021 (8,983) | 89.291 / 89.291 | 8.316 / 8.316 |
| H20 (240) | 8,707 / 8,707 | 0 | 0 | 1 | 7,953 / 7,953 (9,154) | 86.880 / 86.880 | 8.237 / 8.237 |

Reference for "no change" (HK-038): the same-build pair `xn` / `xr` lost 0 / 0 / 0 and gained 4 / 9 / 20 on these slices. B's 0 lost and 1 gained is inside it. The 6 changed rows are the fit's last-digit differences reaching a published frequency, dt or SNR (not counted further).

| CPU-s per cycle | S40 A / B | H40 A / B | H20 A / B |
|---|---|---|---|
| Process total | 17.998 / 8.026 (0.446) | 17.469 / 8.017 (0.459) | 16.860 / 7.572 (0.449) |
| Fits (`fit_cpu_ms`) | 11.865 / 2.254 (0.190) | 10.901 / 2.043 (0.187) | 10.350 / 1.872 (0.181) |
| Residual decode | 2.876 / 2.882 | 2.873 / 2.896 | 2.552 / 2.562 |
| XC round (`xr_cpu_ms`, own fits) | 0.696 / 0.305 | 1.029 / 0.443 | 1.278 / 0.502 |
| `last_p95` ms | 2,436 / 1,079 (0.443) | 2,462 / 1,115 (0.453) | 2,428 / 1,070 (0.441) |
| `last_median` ms | 1,946 / 861 | 1,945 / 874 | 1,968 / 853 |

The residual decode is untouched (as designed). The fit's share of the total falls from 66 / 62 / 61 % to 28 / 25 / 25 %.

**C1 re-run by QA** (clean checkout of `72bcc0da`, `dotnet test tests/OpenWSFZ.Ft8.Tests -c Release --filter "FullyQualifiedName~LeanEngineFitCostTests|FullyQualifiedName~SubfeasFitCostSelfTests"`; Passed: 10 of 10, none filtered out silently): 35 of 38 fit, max |dt| 0.000 ms, max |df| 0.0000 Hz, max |fdot| 0.0000 Hz/s, worst residual 0.0000 dB. C2 |k3-k1|: 0:19, 1:11, 2:3, 3:1, 5:1, cases >= 8: 0. Per-fit wall 183 ms (reference) against 32 ms. Same as the Developer's report.

**Predictions (Architect's ledger, scored by QA):** FC-1 (fit CPU B/A <= 0.45): 0.190 / 0.187 / 0.181, HIT. FC-2 (process CPU B/A <= 0.70): 0.446 / 0.459 / 0.449, HIT. FC-3 (rate >= -0.30 pp): HIT. FC-4 (ours_only <= +0.20 pp): HIT. FC-5 (|rate B - A| <= 0.22 pp): 0.014 / 0 / 0, HIT. FC-6 (p95 B <= 0.85 A): 0.443 / 0.453 / 0.441, HIT. FC-7 (C1 passes at the first full run, no bar changed): per the Developer, HIT; QA's re-run agrees.

**Era:** the rate moves by no more than the same-build churn on every slice, so this is not a new era (spec section 6): live figures pool across it. Not done, as specified: no second replay, no live-station run. The thread default (spec section 8) is untouched and waits for the Captain.
