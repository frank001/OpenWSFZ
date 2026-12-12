# Developer task: retry a strong failed candidate with the start of its message blanked (decoder.startCutRetry)

**From:** QA, 2026-12-12. **Authorised by:** the Captain ("spec the start-cut retry", relayed by the Architect's spec `qa/rr-study/2026-12-12-1310-architect-to-qa-spec-start-cut-retry.md`).

## Branch

`feat/start-cut-retry`, from `qa/sprint-bit-profile` (local, unpushed: today's study records, the spec, the OpenSpec change and this file). Commit locally. Do not push. One combined PR; QA opens it.

## Read, in this order

1. The spec above: section 0 (the code, with file and line), section 1 (R1 to R5), section 2 (tests).
2. `openspec/changes/start-cut-retry/`: `design.md` (QA's (k): **D3, the all-zero word is not a result**; D5, a pure eligibility function for T3), `specs/`, and `tasks.md` (sections 1 and 2 are your checklist).
3. The pattern to copy for the config key and wiring: `dev-tasks/2026-12-06-t1-round0.md` and `openspec/changes/t1-round0-ungated/`.

## Rules

- Flag off: round 0 byte-identical to today. Round 0 only. Nothing else in the decoder changes.
- The key `decoder.startCutRetry` defaults to **false**. No UI.
- **Do NOT run ASan/UBSan/fuzz locally** (Captain, 2026-11-27). No bare delays in tests.
- `Q`-prefix calls only; no radio maker or model name.
- **The station daemon is stopped but is the Captain's:** do not start it, touch its config directory, or open a serial port or audio device.
- You do not need anything under `qa/decoder-rebuild/bit_profile*.py`; it is the desk study, not product code.
- If a requirement cannot be met as written (T2's level, where tier A fails with the flag off and succeeds with it on, is the likely one), stop and tell QA.

## Acceptance

The new tests green, the full unfiltered suite green, `tools/check_version_docs.py` and `check_native_version.py` OK.

## Hand-back

To the QA session: commit SHAs, test counts, how T2 was built and at what level, the shim number, and anything done differently.
