# QA code review: 3b063ea0 (T1-ROUND0, default ON; follow-up to a92960a9 and 63d77f1c)

**Stamped:** 2026-12-06 18:29Z (`date -u` 18:29:08Z at the start of writing). **Reviewer:** QA. **Decision it implements:** the Captain, 2026-12-06, "option 1" (switch `decoder.coherentFallbackPrimaryUngated` ON as built) after the whole-night OFF/ON replay (`2026-12-06-1822-qa-to-architect-t1-round0-replay-result.md`).

Reviewed-commit: 3b063ea0de8f765717698aedbe836574af3c0277
Verdict: APPROVED. Nothing returned to the Developer. `pre_merge_check` on the merged branch follows.

## What was read

The whole diff against `59f96d4c` (6 files, +32 −21): `DecoderConfig.cs`, `Program.cs` (a comment), `REQUIREMENTS.md` (FR-152 row and the 1.98 revision row), and the three test files named in the hand-back. The tests were read at the level of what they assert (see below); QA ran none (the Developer's run: Config 209, Web 556, Daemon 1169/2 skip, Ft8 PrimaryUngated + LeanEngineWiring 23; the whole 5-minute Ft8 suite was not re-run for one test's wording, and QA's `pre_merge_check` does run it).

## Findings

| point | finding |
|---|---|
| the default | `DecoderConfig`: the constructor default and the `init` default of `CoherentFallbackPrimaryUngated` are both **true**, as for the sibling `CoherentFallbackResidualUngated` (a constructor default alone is not enough for an absent key on a deserialised object, and an `init` default alone is not enough for the constructor; both are set). |
| the upgrade | a config file without the key, or without a `decoder` section, now reads true; explicit `false` stays off. Tests: absent key, missing section, stored section without the key (loads true and is saved back with the key true: the upgrade case), explicit true and false round-trips; Web wire format absent = true, explicit false = false; the overlay test keeps an explicit false when a POST omits the key. This is the behaviour the Captain chose for his own station. |
| wiring | `Program.cs` already reads the config value into the decoder at start and on each change, so a start with no key now sends true; only a comment changed. The bare `Ft8Decoder` object still starts false until `SetCoherentFallbackPrimaryUngated` is called, which is the sibling's pattern and is what the kept wiring test asserts (reworded). |
| requirements | FR-152 and the revision row say on by default and that explicit false stays off. |
| unchanged | no native change, no shim bump (20260090), no `VERSION` change (1.12 is unreleased in this PR). |

## Notes (none blocks)

1. **No end-to-end test boots the daemon with no key** and proves the flag reaches the request (the Developer said so). It is covered by the config default (true), the setter wiring and the request-flag test; the whole-night replay of the ON arm (`a92960a9`) already proved the flag works end to end.
2. The default change is what the replay measured as the ON arm: net +423 matched rows, +153 rows WSJT-X has no trace of (139 at −10 dB or lower), +1.3 % decoder CPU, no slower decode. The Architect's ruling put an SNR floor to the Captain as option 3; he chose option 1.

## Still to run (QA)

The full `pre_merge_check` on the exact merged commit (it touches `src/` and tests, so the earlier docs-only shortcut does not apply); then the Captain's go for the one combined PR.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
