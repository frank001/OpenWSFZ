# Developer task: #327, decodes before the slot ends, and a clicked reply queued for the next TX window

**Date:** 2026-12-03
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-12-03-1939-architect-to-qa-spec-327-decodes-before-slot-end.md`, with amendment 1) and QA's (k) review (`qa/rr-study/2026-12-03-1950-qa-k-review-327-decodes-before-slot-end.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-12-03 ("yes, write the spec"; the queued-click decision is his).
**Branch:** `qa/327-decodes-before-slot-end` (QA's, off `main` `37897ef3`; it carries the spec, the OpenSpec change `decodes-before-slot-end` and this task). Work on your own branch from it and hand back the commit(s).
**HK-011:** separate Developer session. **Do not push, open a PR or merge.** **Do NOT run ASan/UBSan/fuzz locally.**
**Test requirement (the Captain, 2026-11-24):** unit tests and QA's review; QA runs one replay.
🔒 **NFR-021: `Q`-prefix calls only** in tests, fixtures, comments and commit messages.
🔴 **Report back as soon as you are done and your checks are green.** If anything in `design.md` cannot be followed, tell QA at once.

## 0. Read first

1. `openspec/changes/decodes-before-slot-end/`: `proposal.md`, `design.md` (**C1 to C6 bind you**), `specs/`, `tasks.md`.
2. The spec, §0 (the code you change), §2 (R1 to R11), §3, §9 (R12). Where `design.md` differs, `design.md` wins.
3. Code: `DecodePump.cs`, `CycleFramer.cs`, `Ft8Decoder.cs` (`DecodeLeanAsync`, `MapLean`), `DecodeBatch.cs`, `LateBatch.cs`, `QsoAnswererService.cs`, `QsoCallerService.cs`, `Program.cs` (channels), `ft8_shim.c` (state save/restore and its manifest), `native/ftz_decoder/ftz_decoder.c`, `tests/OpenWSFZ.Ft8.Tests/HashStateCompletenessTests.cs`; the removed FR-083 code at `30444ee0^` for mechanics only.

## 1. What costs most if missed

- **C1.** Without it every queued click retransmits in the partner's slot: batch 1 of the slot before your transmission eats the skip guard, and your own TX slot then counts as a missed reply. Write tests 3.7 and 3.8 **first**, see them fail, then fix.
- **The full window must not change** (test 1.3 with its positive control). Dedupe in the pump, never in the decoder.
- **Single writer (C3):** publish before releasing the gate.
- **`PartialBatch = 0` is not `> 1`:** handle it first in both services or it runs as a cycle.
- **C2:** the timer names the target slot; never recompute it from the clock at fire time.
- Never reuse the `earlyDecode*` key names.

## 2. Tests and implementation

`tasks.md` sections 1 to 5. The decode side (1, 2) and the queued click (3, 4) are independent; separate commits.

## 3. Report back

Commit SHA(s); per-project "Passed: N" with exact commands; node and TraceabilityCheck results; VERSION and the G9a/G9b result; whether test 1.2 found any unsaved state (and the shim version if bumped); whether the positive control in 1.3 fired.
