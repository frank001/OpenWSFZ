**User-facing:** yes (a new decoder setting, on by default since the Captain's decision of 2026-12-13; an explicit false turns it off)

## Why

Strong signals that lean finds but cannot decode (#347) can often be recovered by an ordered-statistics decode, but ungated that decode is wrong far too often. A gate that publishes a word only when every callsign in it was heard recently kept the true words on the desk and let no wrong text through (OSD-CC step B, `qa/rr-study/2026-12-12-1955-qa-to-architect-osd-cc-result.md`: about +177 a night, 0 wrong text on 1,545 positions, which still allows up to about 121 false a night). Architect spec `qa/rr-study/2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md`, with §4a overriding §2; the Captain's go of 2026-12-12.

## What Changes

- **Native.** A new flag `FTZ_FLAG_OSD_RESCUE = 2048` and tier `FTZ_TIER_OSD = 4`. Last in round 0, on strong candidates that no other tier decoded: amp-metric likelihoods, belief propagation, then our own order-2 OSD. The result is **returned only**: native does nothing else with it.
- **Managed.** `decoder.osdRescue` (bool, default **true**), the OSD-SEEN gate with its store of recently heard callsigns, and no OSD row to the auto-QSO services or to any outbound feed.
- **Count.** Attempts, CRC-valid words, published, gated out, and `cpu_ms osd`.
- Shim number bump, `VERSION` 1.18 to 1.19, FR-170 to FR-174.

## Out of scope

The vendored `osd_decode` (it is not an OSD, #361: not used, not fixed here); WSJT-X code of any kind; the residual rounds, partial pass and cross-cycle stage; a pair test or grid test in the gate; subtracting a passed OSD word; any UI.

## Capabilities

### New Capabilities
- `osd-rescue`: the rescue step, its gate, its setting and its counts.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/ftz_decoder.{h,c}` and the new OSD source, the tier-A helper in `native/ft8_lib_build/patched/ft8/decode.c`, shim version files and rebuilt binaries, `src/OpenWSFZ.Ft8/Interop/{LeanCycle,Ft8LibInterop}.cs`, `src/OpenWSFZ.Ft8/Ft8Decoder.cs`, `src/OpenWSFZ.Abstractions/{DecoderConfig,DecodeResult}.cs`, `src/OpenWSFZ.Daemon/{Program,DecodePump}.cs`, tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
