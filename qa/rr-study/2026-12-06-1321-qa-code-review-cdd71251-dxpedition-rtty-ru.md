# QA code review: cdd71251 (#225, decode DXpedition 0.1 and ARRL RTTY Roundup 3, shim 20260089)

**Stamped:** 2026-12-06 13:21Z (`date -u`). **Reviewer:** QA. **Spec:** `qa/rr-study/2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md` §1, §10; OpenSpec change `decode-dxpedition-rtty-ru` (FR-147 to FR-150).

Reviewed-commit: cdd712511a32f7f8e5ecdec2c9522de18c99855d
Verdict: APPROVED, with notes; two QA checks still to run before merge (below). Nothing returned to the Developer.

## What was read

The whole diff against the handoff commit `dae67f65` (18 files, +889 −21): `message.c`, `ft8_shim.c/.h`, `Ft8LibInterop.cs`, `Ft8Decoder.cs`, `ExternalReportingService.cs`, `decodeRowClasses.js`, `REQUIREMENTS.md`, `VERSION`, the commit message, and the new consumer tests (`ContestFormConsumerTests.cs`). The binaries and the other test files were not read line by line. **QA ran no tests and built nothing yet**: the station CPU is held by the STRONG-MISS part B replay, which must not be perturbed.

## Against the requirements

| FR | finding | file:line at `cdd71251` (new code) |
|---|---|---|
| FR-147 | Unpack 0.1 and 3 inside `ftx_message_decode`'s switch, so the one accept test at `ftz_decoder.c:1708` needs no change (design D3). Layout from `message.h`; the Developer's own bit builder in the test, not `message.c`. 28-bit calls go through `unpack28` (which saves them, `message.c:838` on `main`). The text is never clipped (a too-long text returns `ERROR_TYPE`). | `message.c` `ftx_message_decode_dxpedition`, `ftx_message_decode_arrl_rtty` |
| FR-148 | 10-bit multiplicity: a read-only walk of the same probe chain, count `< 2` to resolve; no new static or export; `tls_h12_*` untouched and the test asserts the counters do not move. | `ft8_shim.c` `hash_table_count_h10_matches`, `cb_lookup_hash` |
| FR-149 | A: follows from FR-147 (the payload now unpacks, so it is remembered and fitted). R5 Rule B: recognised by shape ahead of the token-count rules, call fields shape-checked, `<...>` exempt, 0.1's third field must be a hash field, report even and in -30..+32; any other 5+ token text is not recognised and is still rejected. All forms recognised were rejected before, so no previously accepted text changes. Constants named, no magic numbers. | `Ft8Decoder.cs` `JudgeContestForm` and helpers |
| FR-150 | The seven splitters I listed already took neither form (T5 rows, both forms, `MyCall` absent/present). Beyond my list, two real gaps closed: `ExternalReportingService.TryExtractCallsign` (a GridTracker Reply would have taken `RR73;` as a call) and the decode panel's responder click (`decodeRowClasses.js`). PSK Reporter: a type-3 text without `TU;` has no `;`; it is still rejected because `FromStandard` requires 3 to 4 tokens (T5 row `Q1ABC Q2XYZ 579 0123` covers it). | `ExternalReportingService.cs` `TryExtractCallsign`; `decodeRowClasses.js` |

## Notes (none blocks the merge)

1. **Type 3 with a state/province multiplier (s13 ≥ 8000) is not rendered** (the Developer's deviation 1). The night has 0 such rows, so T3 is unaffected. Agreed: a guessed table is worse than none. A source for the table would be a follow-up if the Captain wants it.
2. **The 4-token form `<call> <call> 579 nnnn` is newly accepted.** Its false-decode surface is the shape check plus CRC-14; the check replay (below) reports FALSE_NEW.
3. **`ExtractPrimaryCallsignToken` for a 0.1 text** returns the resolved hashed call (the Fox, the sender) and null when unresolved. Correct, and it matters only for the region filter. Unresolved 0.1 rows therefore have no region.
4. The shim history comment in `Ft8Decoder.cs` stops at 20260016 (the Developer's deviation 4); the history lives in `ft8_shim.h` and `libft8.version.txt`. Accepted as is.
5. The Developer's full unfiltered run had one failure: `RigControlTests` FR-115 T10 ("observed empty", line 317), untouched code, 20 of 20 alone. Treated as a **flake**: QA will comment on or open a `flake`-labelled issue (no open flake issue matches). It does not ride on this change.
6. The 10-bit rule is only as good as the table: a 10-bit code with exactly one table entry still resolves to that entry (a 1-in-1,024 chance per unrelated call that it is not the transmitted one). That is WSJT-X's own behaviour for the same field and is the accepted residual.

## Still to run (QA, not the Developer)

- `pre_merge_check` once, in a new scratch worktree, on the final commit; **after** part B's replay has finished (CPU).
- T3: re-encode every `;` row of the night's WSJT-X log (§1 / §10: non-hash tokens byte-identical, bar 212 / 212; the hash field by form only; resolved-name disagreements as a shape count).
- The one check replay, G1 cycles only: matched G1 of 184 strong and 212 all-SNR; FALSE_NEW (reported, above 2 stops for the Captain); non-G1 matched-row change; tier-B outcomes that changed by `FTZ_B_*` code.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
