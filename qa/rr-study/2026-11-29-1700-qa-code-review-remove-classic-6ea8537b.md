# HK-039 review: REMOVE-CLASSIC (feat/remove-classic, A `30444ee0`, B `6ea8537b`)

Reviewed-commit: 6ea8537ba0a1d3323b63f1aca05f517f8b291cba
Verdict: RETURNED, changes required (coverage port, below). No defect found in what was removed.

**Spec:** `docs/decoder-rebuild/spec-remove-classic.md` (`arch/remove-classic` `c99d1bc3`). **Task:** `dev-tasks/2026-11-29-remove-classic.md`.

## Checks run (spec section 7)

| # | Result | Evidence |
|---|---|---|
| R1 | PASS | `git grep -i -E "DecoderEngine\b|engine.*classic|SetEngine" -- src web tests` on `6ea8537b`: hits only in the new removed-key tests, comments and one ft8_shim.h history line |
| R2 | PASS (read) | lean/CqAp/XC/QsoAp test diff: deletions of classic references and `SetEngine` lines only; no expected value changed |
| R4 | PARTIAL | `pre_merge_check.py --skip-wsl` from a clean checkout of `6ea8537b`: G9a, G9b, G10, G3, G8, build, full test suite, self-contained publish PASS; AOT step still running at the time of writing |
| R5 | OPEN | needs the branch pushed (HK-033, the Captain's go) |
| R6 | PASS (read) | `RemovedClassicSettingsTests`, `PostConfig_RemovedKeys_AreIgnoredAndNotStored`, `NoEngineSet_RunsLean` present |
| R7 | PASS | classification table in `src/OpenWSFZ.Ft8/Native/BUILD.md`; osx-arm64 dylib not rebuilt (CI) |

Developer's per-project counts on B: Config 187, Web 433, Daemon 939, Ft8 553 (also at 4 processors), JS 121 (baseline Config 237, Web 464, Daemon 964, Ft8 950).

## Required changes (return to Developer)

1. **XC stage coverage.** `RunCrossCycleStageSharedAsync` is live in lean (`Ft8Decoder.cs:816`), but 29 `CrossCyclePriorTests` that exercised it through the classic entry were deleted. Lean's own tests (`LeanEngineBatchesTests`, `LeanEngineXcRoundManagedTests`) cover store, template, veto, shadow and skip, but NOT: the counts-only log line (NFR-021: no message text, no callsign; veto and parity counts), the 13 s budget stop with 250 ms reserve and abandoned count, banker's rounding of the published frequency, the 30/60/90 s gap rule, band change clearing the store, the position window (a miss outside 12 Hz or 0.4 s), the diagnostic sink (one record per tested template; a throwing sink loses no decode), the T_P rule for a repeated message at the prior position. **Port these to the lean entry** (same expectations; assert on the same values) or state in writing per rule why lean already covers it.
2. **Same question for the other whole-file deletions:** `CohResCandV2Tests` (614 lines), `CqApStagedTests`, the 7 of 8 `CqApDecoderWiringTests`. For each deleted rule, name the lean test that covers it, or port it. Table in the report.
3. **`cq-ap:` per-cycle log line** and the `h12/hashTableReject` lines: Developer says they went with classic. Confirm lean writes its own `cq-ap`/lean-line counts (FR-103 text still describes the line) and that FR-103 no longer promises a line lean does not write.

## Not required, noted

- The deleted classic-oracle tests (`LeanEngineTierB` x3, `LeanEngineRounds` x1, `LeanEngineNative` x1) compared lean with classic; with classic gone they have no oracle. Accepted.
- `AwgnFpReplayTests` deleted together with its pinned SHA: accepted (its subject is gone).
- `/api/v1/status` loses `thirdPass`, the WS `decode-early` message and `resolves`. QA-side consumers (`qa/endurance/*-arm.py`, `f2_station_poller.py`, `qa/rr-study/linux/status_poller.py`, `depth_readback.py`) read `thirdPass`; **QA fixes them** before the replay and before the next endurance night. Not Developer work.
- 61 DllImports counted, not 67 as the spec said; Developer's count taken as the file's own.
- ft8_fuzz harness compiled, not run (rule).
