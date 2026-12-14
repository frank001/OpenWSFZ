**User-facing:** yes (a new config key, default on)

## Why

The DEEP-OSD desk study found that an order-3 ordered-statistics decode on OSD-RESCUE's strong path adds about 100 real decodes a night for 5 false ones, at negligible CPU. It is under the pre-stated size line; the Captain chose to build it, default off, and decide on one replay (2026-12-14, "Build strong only"). Spec: `qa/rr-study/2026-12-14-1602-architect-to-qa-spec-osd-rescue3-build.md`.

## What Changes

- New native flag `FTZ_FLAG_OSD_RESCUE_ORDER3` (8192), effective only with OSD-RESCUE: its OSD searches order <= 3 instead of <= 2.
- A new origin `FTZ_ORIGIN_OSD_RESCUE3` (4) for a word that needed exactly three flipped basis bits; `decode-paths.csv` writes `OSD-RESCUE3`.
- Config key `decoder.osdRescueOrder3`, bool, default true (the Captain's decision of 2026-12-14, after the replay; it was built default off). No UI control.
- Test export `ftz_test_osd3`.
- Shim 20260095 to 20260096 (params version stays 9), `VERSION` 1.22 to 1.23, FR-185 and FR-186.

## Out of scope

OSD-WEAK (stays order 2); the gate (OSD-SEEN, OSD-ACT, `IsPlausibleMessage`); the start variants and their order; eligibility; any UI.

## Capabilities

### New Capabilities
- `osd-rescue3`: the order-3 rescue and its path label.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/`, shim version files and rebuilt binaries, `src/OpenWSFZ.Ft8/` (interop, decoder), `src/OpenWSFZ.Abstractions/` (`DecoderConfig`, `DecodePath`), `src/OpenWSFZ.Daemon/` (wiring, path writer), tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
