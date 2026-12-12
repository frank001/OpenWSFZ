# Developer task: `decoder.startCutRetry` on by default

**From:** QA, 2026-12-12. **Authorised by:** the Captain ("yes, bring the retry back with it on by default"). Evidence: the OFF/ON replay (`qa/rr-study/2026-12-12-1508-qa-to-architect-start-cut-replay-result.md`), CALL-CHECK and T-GRID (ruling in spec `2026-12-12-1535` §2a).

## Branch

`feat/start-cut-default-on`, from `qa/sprint-bit-profile` (local; it carries your `7ddbc2c5` again). Commit locally. Do not push.

## Change

- The default of `decoder.startCutRetry` becomes **true**: absent key reads true, a missing `decoder` section too; an explicit `false` stays off. Follow what FR-152 did for `coherentFallbackPrimaryUngated` (constructor default and property, real deserialisation checked).
- Update FR-168 and the version-history row in `REQUIREMENTS.md`, the OpenSpec change `start-cut-retry` (spec, proposal, tasks), and the doc comments that say "default false" (`src/OpenWSFZ.Abstractions/DecoderConfig.cs`).
- Update the tests that pin the default. The flag, the native code and the shim number do not change; `VERSION` stays 1.18.

## Rules

- **Do not build or run tests until QA says the replay now running has finished** (about half an hour from now): it is timing-sensitive. Edit in the meantime.
- Do NOT run ASan/UBSan/fuzz locally. `Q`-prefix calls only. The station daemon is stopped and is the Captain's.

## Acceptance and hand-back

The full unfiltered suite green, `tools/check_version_docs.py` OK. Tell QA the commit SHA and test counts.
