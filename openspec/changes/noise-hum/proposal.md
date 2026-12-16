**User-facing:** yes (a read-out in the status bar, a new log file on by default)

## Why

On night `20261213_2133` the 95-125 Hz hum band rose by 13 to 20 dB around 04:20Z and nobody knew until the morning report. The numbers exist only after the run, in `qa/endurance/spectrum_scan.py`. The Captain asked for them live (#375) and approved the Architect's design (2026-12-15: "go with your recommendations. spec it for qa"). Spec: `qa/rr-study/2026-12-15-1521-architect-to-qa-spec-noise-hum-build.md`.

## What Changes

- Per full decode window, the app measures what `spectrum_scan.py` `analyse_file` measures: level, noise floor, FT8 band, hum at 50 and 100 Hz over the floor. Off the decode path.
- The status bar shows `Level -46 dBFS · Hum +18 dB` with a 60-minute trend line each. A hum alert (colour plus a text mark, no sound, no pop-up) when the last 4 non-TX cycles are each 10 dB or more over the 30-minute median.
- A WebSocket event `noise` per measured cycle, and the last 240 cycles on connect or reload.
- A new file `noise-levels.csv` beside ALL.TXT, one row per measured cycle, numbers only. `decodeLog.noiseLog` (bool, default true).
- `VERSION` 1.23 to 1.24, FR-187 and FR-188. No `native/` change, no shim bump.

## Out of scope

Any decode, gate, publication or feed change; a level alert; a sound or pop-up; reading the CSV in the endurance report (QA's later call); the sky-conditions join.

## Capabilities

### New Capabilities
- `noise-hum`: the measurement, the read-out and alert, and the noise file with its setting.

### Modified Capabilities
- (none)

## Impact

`src/OpenWSFZ.Ft8/` (the measurement), `src/OpenWSFZ.Abstractions/` (`DecodeLogConfig`), `src/OpenWSFZ.Daemon/` (pump hook, alert state, writer, wiring), `src/OpenWSFZ.Web/` (event, history endpoint, JSON context), `web/` (status bar, trend lines, settings carry-through, phone layout), tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: the file holds numbers only; `Q`-prefix calls only in any fixture.
