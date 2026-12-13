**User-facing:** yes (a new decoder setting, on by default)

## Why

OSD-RESCUE tries an ordered-statistics decode only on strong failed candidates (sync score 14 or more). The desk study GATE-WIDE (`qa/rr-study/2026-12-13-1509-qa-to-architect-gate-wide-result.md`, ruled in spec `2026-12-13-1434` §11) ran one order-2 OSD on tier B's own V3 LLRs at the weaker failed candidates, behind the same call-heard gate: on night `20261212_2351`, about 244 more decodes a night and 51 false, at about +0.14 % CPU. Only 120 of the 244 are confirmed by WSJT-X. Architect spec `qa/rr-study/2026-12-13-1513-architect-to-qa-spec-osd-weak-build.md`; the Captain chose "Build, default OFF", then "Default ON" after the whole-night replay (both 2026-12-13).

## What Changes

- **Native.** A new flag `FTZ_FLAG_OSD_WEAK = 4096`. Last in round 0, after OSD-RESCUE: for a candidate with sync score below 14 that no tier decoded and on which tier B ran V3's BP without a CRC-valid word, one order-2 OSD on the V3 LLRs tier B already computed. CRC-14 and non-zero; no start variants, no BP retry. The word is returned as tier `FTZ_TIER_OSD`.
- **Managed.** `decoder.osdWeak` (bool, default **true**). The rows take the existing tier-OSD path: gate, publish last, no automatic QSO service, no outbound feed.
- **Count.** Attempts, CRC-valid words and CPU time of their own (`osdw`).
- Shim 20260093 to 20260094, `VERSION` 1.19 to 1.20, FR-176 to FR-178.

## Out of scope

Amplitude LLRs or start variants at weak candidates (the desk's other arm, closed); the residual rounds, partial pass and cross-cycle stage; any change to the gate, to OSD-RESCUE or to its default; any UI.

## Capabilities

### New Capabilities
- `osd-weak`: the step, its setting and its counts.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/ftz_decoder.{h,c}`, shim version files and rebuilt binaries, `src/OpenWSFZ.Ft8/Interop/{LeanCycle,Ft8LibInterop}.cs`, `src/OpenWSFZ.Ft8/Ft8Decoder.cs`, `src/OpenWSFZ.Abstractions/DecoderConfig.cs`, `src/OpenWSFZ.Daemon/Program.cs`, tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
