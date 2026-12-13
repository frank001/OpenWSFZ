## 1. Tests first (each able to fail; `Q`-prefix calls only; test names start with their FR id for gate G3)

Confirm FR-147 to FR-150 are free in `origin/main`'s `REQUIREMENTS.md`; otherwise use the next four and tell QA. (Confirmed free: the last FR on `main` `370129c8` is FR-146.)

- [x] 1.1 **T1 (FR-147) round trip.** For each of type 0.1 and type 3, for {hash resolved, unresolved} x {`TU;` set, clear} x {`R` set, clear} (type 3 has no hash; 0.1 has no `R`: apply only the axes each form has): build the 77-bit payload from `message.h`'s field table with an independent test helper, unpack, compare with the expected text. Report the helper's source of the layout.
- [x] 1.2 **T2 (FR-147) 0.1's 10-bit hash.** `<...>` before any message saved the call; the bracketed call after.
- [x] 1.3 **T2b (FR-148) 10-bit multiplicity.** Two table entries sharing a 10-bit hash: lookup not found (`<...>`); exactly one: resolved. Also: the 12-bit multiplicity tests and the `tls_h12_*` counters are unchanged (existing tests green, none edited).
- [x] 1.4 **T3a (FR-147) 28-bit calls saved.** After unpacking a 0.1 and a type 3 message, a later hashed (type 4 / 22-bit) message naming one of their calls resolves it.
- [x] 1.5 **T4 (FR-149) plausibility.** Both forms accepted (with and without `TU;`, with and without `R`, with a `<...>` field); a 5-token text of any other shape rejected; a malformed call field in a new form rejected; the existing Rule B rows for other 4+ space texts unchanged.
- [x] 1.6 **T5 (FR-150) consumers.** For each splitter: `QsoAnswererService.cs:1822`, `:2218`, `:2272`; `QsoCallerService.cs:1820`, `:1870`; `ExternalReportingService.cs:1166`; `Ft8Decoder.ExtractPrimaryCallsignToken` (`:1734`, called `:863`, `:878`): both forms, `MyCall` absent and present. Each: no throw, no QSO action, no message mistaken as addressed to `MyCall` except the 0.1 naming `MyCall`, which is displayed and highlighted and triggers nothing. Also `PskSenderExtractor` rejects both forms (existing behaviour; one row each).
- [x] 1.7 **T6 (FR-149) subtract.** A synthetic 0.1 signal at +10 dB with a standard-type signal 20 Hz away at -12 dB: after the change the weak one is decoded in a subtract round; on `main` the strong one records `FTZ_PG_UNPACK`. If the test tooling cannot synthesise a 0.1 signal cheaply, say so and fall back to a probe-code unit test (the strong payload is no longer `FTZ_PG_UNPACK`; it reaches the fit).
- [x] 1.8 Regression: the full existing suite unchanged and green.

## 2. Implementation

- [x] 2.1 Unpack 0.1 and 3 in `ftx_message_decode` per `message.h`'s table (design D3, D4). No WSJT-X source is read.
- [x] 2.2 10-bit multiplicity rule in `cb_lookup_hash` (design D5).
- [x] 2.3 R5 Rule B form-specific acceptance (design D6).
- [x] 2.4 Shim version bump (next after the current), `VERSION` bump; commit before `check_version_bump.py` (G9b) reads it. Update the shim version history comment in `Ft8Decoder.cs`.
- [x] 2.5 `REQUIREMENTS.md`: FR-147 to FR-150 and the traceability row; no radio maker or model names.
- [x] 2.6 Commit message states the clean-room source. Commit locally; do not push.

## 3. Not the Developer's (QA)

- [ ] 3.1 HK-039 review record; `pre_merge_check` once, in a new scratch worktree.
- [ ] 3.2 T3 (QA tooling): re-encode every `;` row of the night's WSJT-X log, unpack with the new DLL; **non-hash tokens byte-identical, bar 212 / 212**; the hash field compared by form only; resolved-name disagreements reported as a shape count, no bar.
- [ ] 3.3 One check replay, G1 cycles only (plus 4 cycles before each): matched G1 rows of 184 strong / 212 all; FALSE_NEW (reported, not gated; above 2 QA stops for the Captain); non-G1 matched-row change; tier-B outcomes that changed, counted by `FTZ_B_*` code. No bar on the last two.
