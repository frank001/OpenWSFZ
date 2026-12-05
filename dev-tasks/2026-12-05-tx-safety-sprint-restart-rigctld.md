# Developer task: a restart or a live CAT switch must not leave CAT dead

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("include the restart problem in the sprint").
**Spec:** Architect, **section 12** (Part G) of
`qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md` (evidence and code lines
included).

## Branch

`feat/tx-safety-sprint`. Merge `qa/sprint-tx-safety` (the commit holding this file) into it, after your current work
(stale settings page, release window, live CAT status). Commit locally. Do not push.

## Do

G1, G2 and G3 with tests T27 to T30 (fake clock, fake port probe, fake process; no real delay). Add one requirement row
(FR-140) to `REQUIREMENTS.md` under the same history row. `openspec/specs/rig-control/spec.md` is already updated by
QA.

## Rules and hand-back

As before: fakes only, no serial port, no rigctld against the station's port, no daemon on the station config,
`check_test_delay_sync.py`, full unfiltered suite. Report SHAs and test counts for everything outstanding.
