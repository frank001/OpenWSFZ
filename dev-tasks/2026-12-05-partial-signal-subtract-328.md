# Developer task: #328, subtract a signal that is only partly inside the window

**Date:** 2026-12-05
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md`) and QA's (k) review (`qa/rr-study/2026-12-05-1225-qa-k-review-328-partial-signal-subtract.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-12-05 (the go on #328).
**Branch:** `qa/328-partial-signal-subtract` (QA's, off `main` `39b4fe99`; it carries the spec, the OpenSpec change `partial-signal-subtract` and this task). Work on your own branch from it and hand back the commit(s).
**HK-011:** separate Developer session. **Do not push, open a PR or merge.** **Do NOT run ASan/UBSan/fuzz locally.**
**Test requirement (the Captain, 2026-11-24):** unit tests and QA's review; QA runs one replay.
🔒 **NFR-021: `Q`-prefix calls only** in tests, fixtures, comments and commit messages.

## 0. Read first

1. `openspec/changes/partial-signal-subtract/`: `proposal.md`, `design.md` (**C1 to C3 bind you**), `specs/`, `tasks.md`.
2. The spec, §0 (the code you change, with file and line at `39b4fe99`), §2 (R1 to R8), §3 (tests).

## 1. What costs most if missed

- **Fully inside fits must be bit-identical** (R3, test 1.2). Write that test first and keep it green throughout.
- **R2 as well as R1.** Letting the edge position through without clipping the denominator under-subtracts the edge by up to half.
- **No out-of-bounds access.** Every read or write at `start + i` must be inside `[0, PCM_LEN)` or go to a padded buffer. You may not run ASan locally; the weekly CI run does.
- **`ftz_grid_capacity` must follow the new range**, or thinning's input is cut short without any error.
- No shared state between fits; the public contract in `subfeas_fit.h` does not change.

## 2. Work

`tasks.md` sections 1, 2 and 3.1.

## 3. Report back (to the QA session)

Commit SHA(s); "Passed: N" per test project with exact commands; TraceabilityCheck, `openspec validate` and version-check
results; the new shim version; the C1 mutation result; the expected values you changed, each with its reason; the count of
straddling fits on the fixture (R3); the change in candidate-search time per cycle on the fixture (R5); the pool's bytes
per workspace if it grew (R1). If anything in the spec cannot be followed, say so at once.
