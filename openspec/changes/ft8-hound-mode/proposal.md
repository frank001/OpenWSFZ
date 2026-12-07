**User-facing:** yes

## Why

OpenWSFZ decodes and shows FT8 DXpedition (type 0.1) messages (#225 phase 2, PR #344) but cannot complete a QSO with a Fox.
The Product Owner decided on 2026-10-10 that full Hound support belongs in the product (#225, phase 3). The messages are display only
today (FR-150), and the answerer would abort on the Fox's first call to someone else
(`src/OpenWSFZ.Daemon/QsoAnswererService.cs:1283-1289` at `1fc5fefb`).

## What Changes

- A **Hound mode** switch, off by default.
- With it on, the operator picks the Fox from a decode; OpenWSFZ calls above 1000 Hz, answers the Fox's report on the Fox's audio
  frequency, and logs the QSO when the Fox's `RR73` arrives. It sends no `73`.
- Behaviour follows K1JT's *FT8 DXpedition Mode User Guide* (2018-05-16,
  `https://wsjt.sourceforge.io/FT8_DXpedition_Mode.pdf`). User documentation only; no WSJT-X source is read.

## Capabilities

### New Capabilities

- `hound-mode`: working a DXpedition Fox as a Hound (FR-154 to FR-158).

## Impact

Managed code and web UI only: a new Hound QSO service, the QSO router, shared message parsing, the TX controls and the decode panel. No native change, no shim version
change. With Hound mode off, behaviour is unchanged.

## Out of scope

Running as the Fox; SuperFox; a compound own callsign (`DE` form); rig split operation; automatic choice of a Fox.

A Hound does not see a Fox that uses SuperFox, a different waveform (WSJT-X 2.7 and later). The user documentation SHALL say so.
