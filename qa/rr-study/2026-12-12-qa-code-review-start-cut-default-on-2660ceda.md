# QA code review: START-CUT on by default (#347)

Reviewed-commit: 2660ceda36667a84711a226a779fab931ba8a939

Verdict: APPROVED.

**Read:** the whole diff of `src/`, `tests/`, `REQUIREMENTS.md` and the OpenSpec change against `96ee05dc`. No native change (shim 20260092, `VERSION` 1.18).

- The default is `true` in both the constructor and the property; the real source-generated deserialisation is tested for an absent key and a missing `decoder` section.
- An explicit `false` stays off, and a POST overlay that does not mention the key keeps it.
- An existing config file without the key therefore gets the retry ON at upgrade. That is the Captain's decision of 2026-12-12.
- The decoder object itself starts `false`; the daemon sets the configured value before the first cycle and on every config change.
- The retry's behaviour when on is what the whole-night OFF/ON replay measured (the OFF arm of `7ddbc2c5`, same native build); no new replay.
