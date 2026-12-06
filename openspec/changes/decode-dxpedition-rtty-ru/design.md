## Context

See `proposal.md` for the three causes and `qa/rr-study/2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`
§0, §1, §10 for the evidence and the Architect's rulings (the Captain's go: "A+B and C alongside").

## Decisions

- **D1 Scope: 0.1 and 3 only.** They are the two forms the night shows; other contest types have no evidence and add false-decode surface.
- **D2 Display only (Captain via Architect).** Hound mode is a feature, not a fix.
- **D3 Where the unpack lives.** In `ftx_message_decode`'s switch (`message.c:307`), so the one accept test in `ftz_decoder.c:1708` (`!= FTX_MESSAGE_RC_OK`) needs no change and both the remember and the subtract paths follow. The Developer confirms this by reading `ftz_decoder.c:1705-1722` and says so if a second hook proves necessary.
- **D4 Hash fields.** The 28-bit calls go through `unpack28` (which saves them, `message.c:838`). The 10-bit one uses `lookup_callsign(..., FTX_CALLSIGN_HASH_10_BITS, ...)`.
- **D5 10-bit multiplicity.** Reuse the 12-bit mechanism in `cb_lookup_hash`; do not add or change `tls_h12_*` state. Counters for the 10-bit path only if free.
- **D6 Rule B is form-specific.** Recognise the two forms by shape (`<call> RR73; <call> <hash|call> <report>` and `TU; <call> <call> R? <rst> <section>`), then shape-check the call fields with the existing helper. Not a raised token limit.
- **D7 Clean-room.** Source of truth is `message.h` (MIT) and the published protocol description. The commit message states that no WSJT-X source was read.
- **D8 Tier B.** The `known` set (`ftz_decoder.c:1493`) now contains the new payloads. No code change expected; A's check replay counts tier-B outcome changes by `FTZ_B_*` code (no bar).

## Risks

- A wrong hash resolution is worse than `<...>`: D5.
- The new accepted forms widen the false-decode surface by CRC-14 chance. A's check replay reports FALSE_NEW rows (expected 0, reported not gated; above 2 QA stops for the Captain).
