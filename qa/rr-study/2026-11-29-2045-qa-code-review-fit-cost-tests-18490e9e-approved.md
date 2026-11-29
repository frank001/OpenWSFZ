# HK-039 review: FIT-COST follow-up, the lease/cancel tests and a park seam (feat/fit-cost-tests, `18490e9e`, one commit on `qa/sprint-fit-cost` `00dc40ff`)

Reviewed-commit: 18490e9e7d7e0f781eb1f8f32d43be09b30d874e
Verdict: APPROVED

Follows `2026-11-29-2030-qa-code-review-fit-cost-8f304942-approved.md`. PR #318's macOS leg failed in three `SubfeasNativeSpeedTests` (8.2 mid-fit cancel, 8.7 shutdown while leased, 8.7a pool bound): they poll `Pool().Leased` every 10 ms (`WaitForLeased`) for a fit that FIT-COST made about 30 ms long (183 ms before; shorter still on arm64). QA's miss: the tests' premise ("a fit is about 1.2 s long") was in their comments and the first review did not read the tests that wait on a fit's duration.

## The change

- **Native, `subfeas_fit.c` only (17 lines):** `ft8_subfeas_set_test_park(on)`. While on, a fit that has leased a workspace waits (1 ms sleeps) before its first step until the seam is turned off or its cancel flag is set. It sits in `ft8_subfeas_fit_signal_ex` after the lease and before the `__try`, so a parked fit holds its lease and the pool counts it. Off by default; with it off the cost is one volatile read per fit. The rest of the fit is byte-for-byte the code reviewed in `8f304942` (`git diff 8f304942..18490e9e -- subfeas_fit.c` is this seam only). Export added to `rebuild_shim.bat` and `BUILD.md`; managed `SubfeasSetTestPark`; shim 20260087 (`ft8_shim.h`, `Ft8LibInterop.ExpectedShimVersion`, version.txt CURRENT block). `monitor.h` not touched.
- **Tests:** five tests (8.2 mid-fit cancel, the cancel-one-fit-others-undisturbed test, 8.7a lease returned, 8.7a bound, 8.7 shutdown while leased) park the fit and wait on the lease as a fact. `Fresh()` clears the park; `Park` is `IDisposable` (try/finally by `using`). `LeanEngineFitCostTests` joins the `subfeas-native-pool` collection.

## Checked

- No fixed delay added to a test; the only sleep is inside the test seam. Waiting is on a positive condition (`Pool().Leased`), now reliable because the fit cannot end first. This is TESTING_STRATEGY section 11.
- The production path is untouched: the QSO-AP golden full hashes (Windows x64) re-recorded at `8f304942` still pass at `18490e9e` (Developer: Ft8 582, also at 4 processors; Daemon 939), which is a bit-level check of the fit's output across this commit.
- The collection change is harmless but its comment is wrong: the Ft8 test assembly already sets `DisableTestParallelization = true` (`AssemblyInfo.cs:12`), so collections do not run in parallel there.
- The sites the Developer left alone: `WaitForLeased` at `:180` (8.6 mode-1 raiser) tolerates a cancel that misses, by design.

## Notes (none blocking)

1. **Two tests assert less than their names say.** 8.2 "...WithinOneIteration" now asserts that a cancel raised while the lease is held stops the fit and returns the lease; it no longer measures the per-step check granularity (the 300 ms bound remains, over the park-exit to first check). The "others undisturbed" test now cancels one parked fit while two others are also parked, so the others are not computing when the cancel arrives. Accepted: by reading `subfeas_fit.c` the cancel flag is checked in every loop of steps 1 to 3 (reviewed in `8f304942`), and `fit_cost_selftest` covers the coarse-to-fine search's cancel. A mid-step cancel on the production path has no deterministic managed test now. Suggest renaming 8.2's DisplayName at the next touch.
2. The collection comment should not claim parallel collections (above).
3. The park is process-global like the reference flag; `Fresh()` clearing it makes a failed test unable to leave it on for the next.

## Next (QA)

`pre_merge_check` from a clean checkout of the tip (HK-006). No second replay: the fit's output is provably unchanged by this commit (seam only; golden hashes), so the replay of `8f304942` still describes the production path. The Captain decides if he wants one anyway. Push needs his go because native changed. macOS CI is the real test.
