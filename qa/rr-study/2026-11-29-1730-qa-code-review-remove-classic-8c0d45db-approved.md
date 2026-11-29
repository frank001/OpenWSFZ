# HK-039 review, second pass: REMOVE-CLASSIC (feat/remove-classic, tip `8c0d45db`)

Reviewed-commit: 8c0d45db78f81828f6c8790df3096f3e1d204621
Verdict: APPROVED

Follows `2026-11-29-1700-qa-code-review-remove-classic-6ea8537b.md` (RETURNED). Commit C `8c0d45db` (tests only: `tests/OpenWSFZ.Ft8.Tests/LeanEngineXcStageTests.cs`, 28 tests, +743 lines; no other file changed against `6ea8537b`) answers the required change:

- The XC-stage rules named in the return are ported through the lean entry with the same expected values (counts-only log line, 13 s budget less 250 ms reserve, banker's rounding, gap rule, band change, position window, sink, T_P rule). Engine-defined numbers differ and are stated (stage batch 3, priors from batches 1 and 2, no late round). No sleeps or fixed-delay waits (grep 0).
- Developer's table of deleted rule against lean test accepted. Not carried and accepted: the 1097 Hz gate and third run (removed by lean step 2e), the late round, early decode.
- FR-103 no longer promises a `cq-ap:` line; the 1.66 history row stays as history.

**R4:** `python tools/pre_merge_check.py --skip-wsl` from a clean checkout of `8c0d45db`: PASS WITH WARNINGS. Build, full test suite, G3, G8, G9a, G9b, G10, UDP margin lint, self-contained publish PASS. WARN 1: osx-arm64 `.dylib` stale (CI owns it). WARN 2: AOT publish not runnable here (`vswhere.exe` missing; environment). R5 (`native-asan-weekly`) waits for the push go.

**Still QA's:** the `qa/` replay harness (`sub-feas/replay81`) calls removed APIs and needs an arm-B build; the endurance and status scripts that read `thirdPass` need updating.
