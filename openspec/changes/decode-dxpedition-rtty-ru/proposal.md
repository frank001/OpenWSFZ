**User-facing:** yes (new decodes appear in the panel, `ALL.TXT` and the feed; nothing is transmitted or answered)

## Why

Issue #225, and the STRONG-MISS (lean) desk breakdown of night `20261205_2153` (Architect spec
`qa/rr-study/2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`, §0 and §10): WSJT-X decoded 212
messages containing `;` (DXpedition 0.1 and ARRL RTTY Roundup 3), 184 of them above -10 dB; we wrote **none**. Three causes,
all confirmed by QA's (k) read of `main` `370129c8`:

1. `native/ft8_lib_vendor/ft8/message.c:307-332`: `ftx_message_decode` renders only STANDARD, NONSTD_CALL, FREE_TEXT and
   TELEMETRY; every other type returns `FTX_MESSAGE_RC_ERROR_TYPE`.
2. `native/ftz_decoder/ftz_decoder.c:1705-1712`: a payload that does not unpack is dropped (`FTZ_PG_UNPACK`) **before** it is
   remembered (`:1717`). The subtraction (`:1255-1263`) fits published results only, so a strong DXpedition signal is never
   subtracted, and it is also kept out of tier B's known-payload set (`:1493`). It can mask its neighbours.
3. `src/OpenWSFZ.Ft8/Ft8Decoder.cs:1353-1356` (R5 Rule B) rejects every text with 4 or more spaces.

Also found by QA: the shim's hash lookup applies the "no name beats a wrong name" multiplicity suppression to 12-bit lookups
only (`ft8_shim.c:876-893`); a 0.1 message carries a **10-bit** hash, which would resolve to a possibly wrong call at a visible
rate.

## What Changes

- **A1** `ftx_message_decode` renders type 0.1 and type 3 exactly as WSJT-X prints them (`K1ABC RR73; W9XYZ <KH1/KH7Z> -12`,
  `TU; W9XYZ K1ABC R 579 MA`), from `message.h`'s own field table (MIT). Every 28-bit call is saved to the hash table (via
  `unpack28`). The 10-bit lookup gets the 12-bit path's multiplicity rule (2 or more on the probe chain: `<...>`); the
  `tls_h12_*` / SUP-B counters are untouched.
- **A2** A payload of these types goes through remember, fit and subtract like any other.
- **A3** R5 Rule B stops rejecting these two forms (form-specific, each call field still shape-checked, `<...>` exempt); any
  other 5+ token text is still rejected.
- **A4** Consumers get the text as display only: no auto-answer, QSO step, Hound mode or ADIF. No splitter throws or mistakes
  either form for a message to `MyCall`. One exception: a 0.1 text naming `MyCall` is displayed and highlighted like any message
  to `MyCall`, and triggers nothing. PSK Reporter is already safe (`PskSenderExtractor.cs:53` rejects any `;`).
- **A5** Clean-room. No WSJT-X source is read or copied (licence policy: permissive only). The commit message says so.
- Shim version bump (the next after the current one) and `VERSION` bump per `check_version_bump.py`. `REQUIREMENTS.md`:
  FR-147 to FR-150 (confirm they are free against `origin/main`).

## Out of scope

0.2 EU VHF, 0.3/0.4 Field Day, 5 WWROF, 0.6 contesting; transmitting either form; Fox/Hound operation; any AP change.

## Capabilities

### New Capabilities
- `dxpedition-rtty-ru-decode`: unpacking, remembering/subtracting, plausibility and display-only consumption of 0.1 and 3 messages.

### Modified Capabilities
- (none)

## Impact

`native/ft8_lib_vendor/ft8/message.c` (and `.h` only if a helper is needed), `src/OpenWSFZ.Ft8/Native/ft8_shim.c`
(10-bit multiplicity rule; shim version), `native/ftz_decoder/ftz_decoder.c` only if unpack acceptance needs a hook there (the
accept path is `ftx_message_decode`'s return), `src/OpenWSFZ.Ft8/Ft8Decoder.cs` (Rule B), tests in `tests/OpenWSFZ.Ft8.Tests`
and `tests/OpenWSFZ.Daemon.Tests`, `REQUIREMENTS.md`, `VERSION`. Privacy (NFR-021): `Q`-prefix calls only in tests and
fixtures. The expected effect is a ceiling: at most 184 strong (212 all-SNR) rows on the night, plus a possible side gain in
crowded cycles that is not predicted.
