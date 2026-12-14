**User-facing:** yes (a new log file, on by default)

## Why

Which decode path delivered a row has had to be found by rerunning. The Captain asked for it to be logged (2026-12-13) and approved the Architect's proposal. Spec: `qa/rr-study/2026-12-13-2034-architect-to-qa-spec-path-log-build.md`.

## What Changes

- A new file `decode-paths.csv` beside ALL.TXT, one row per decode row: cycle stamp, dial, SNR, DT, audio frequency, path, round, pass, status, OSD flags. No message content. ALL.TXT is unchanged.
- Withheld ordered-statistics rows are written too (`hidden`, `gated`).
- `decodeLog.pathLog` (bool, default true). No new UI control.
- A native per-result origin tag tells OSD-RESCUE from OSD-WEAK and START-CUT from tier A. `out_tiers` is unchanged.
- Shim 20260094 to 20260095, params version 8 to 9, `VERSION` 1.21 to 1.22, FR-183 and FR-184.

## Out of scope

Any decode, gate, publication or feed change; candidate traces; duplicate rows removed under FR-175; a UI control.

## Capabilities

### New Capabilities
- `path-log`: the path file and its setting.

### Modified Capabilities
- (none)

## Impact

`native/ftz_decoder/`, shim version files and rebuilt binaries, `src/OpenWSFZ.Ft8/` (interop, decoder), `src/OpenWSFZ.Abstractions/` (`DecodeResult`, `DecodeLogConfig`), `src/OpenWSFZ.Daemon/` (writer, pump, wiring), `web/js/settings.js` (carry the key through), tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
