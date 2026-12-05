# Developer task: the release read-back waits for the radio to come back

**From:** QA, 2026-12-05. **Authorised by:** the Captain's sprint go; follows his live test of `20d828dc`.
**Spec:** Architect, **section 11** of
`qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md`.

## Branch

`feat/tx-safety-sprint`. Merge `qa/sprint-tx-safety` (the commit holding this file) into it; your stale-settings-page
fix stays on the same branch. Commit locally. Do not push.

## Do

Section 11, A11.1 to A11.4, with test T26 (fake clock and port; no real delay in tests). It replaces the single
release read of B5 and the immediate retry of A10.3. `openspec/specs/cat-control/spec.md` is already updated by QA;
update `REQUIREMENTS.md` FR-135 wording.

## Rules and hand-back

As before: fakes only, no serial port, no daemon on the station config, `check_test_delay_sync.py`, full unfiltered
suite. Report the SHA and test counts for both pieces of work.
