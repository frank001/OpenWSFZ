# QA code review: OSD-RESCUE (FR-170..FR-174)

Reviewed-commit: e0af38c0d355659afd16581855dfad60f894a9a9

Verdict: APPROVED for `pre_merge_check` and the one replay.

Read against `openspec/changes/osd-rescue` and the build spec (§4a). Diff `b0daa0e8..e0af38c0`.

**Checked by reading**

- **Unacted on (FR-171).** OSD rows are built after the ordinary rows are settled, in their own array, and are added only to the round-0 hand-off and the return. They reach neither `seen_payloads`, `texts`, the fit list nor `fail_hz`. They are unpacked with `s_hash_if_lookup_only`; `hash_table_lookup` only reads, and its save callback does nothing.
- **Eligibility (K2).** Round 0, score at least 14, no result and no CRC-valid tier-B word from any other tier; off for the cross-cycle round; never set on the partial pass.
- **The OSD** is new code: most-reliable basis, orders 0 to 2, CRC screened by syndrome, smallest soft distance, all-zero refused. It does not call the vendored function.
- **Gate.** `OsdSeenGate.Fields` follows the desk's `fields` rule; strictly earlier cycle, at most 60 minutes; a hashed or call-less text is refused. A refused row is not added to the cycle's `seen` set. OSD rows feed neither the store nor the cross-cycle prior.
- **Fan-out (FR-173).** All three publish paths filter OSD rows from the answerer, caller, Hound, external reporting and PSK Reporter channels.
- **Developer's script edits** to README, REQUIREMENTS and tasks.md: hunks read, correct.

**Notes (none blocking)**

- N1. A later round that decodes the text of a published OSD row does not republish it, so the QSO services do not get that message that cycle. Ruled by the Architect (D7). With the key on it could withhold a partner's reply; off by default.
- N2. The step stops only when the cycle budget is spent, not at the subtract rounds' reserve. The replay watches `abandoned` and rounds.
- N3. Native returns at most 340 rows; the staged batch split would be off only if a cycle came within its OSD rows of that. Real cycles hold a few tens.
- N4. The operator can still double-click an OSD row to call a station; only automatic use is barred. The row looks like any other.
- N5. The seen store is fed with the key off and is not per band.

**Replay check added:** the OFF arm must equal START-CUT's ON arm on the same night row for row, which tests "flag off is unchanged" on real audio.
