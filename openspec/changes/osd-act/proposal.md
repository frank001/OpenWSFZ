**User-facing:** yes (ordered-statistics rows that fail a live test are no longer shown by default; rows that pass it are spotted and sent to external programs)

## Why

Ordered-statistics rows are shown and logged but kept from the automatic QSO services, PSK Reporter and the external feed; in the panel they can be double-clicked like any row, probably-false ones included. A desk count (`qa/rr-study/2026-12-13-1644-qa-to-architect-osd-act-result.md`) found that 408 of 837 such rows a night pass a test that can run live (the pair seen together, and the same grid seen before). The Captain chose to let those rows out to spots and external programs and to hide the others by default (2026-12-13). Architect spec `qa/rr-study/2026-12-13-1649-architect-to-qa-spec-osd-act-build.md` with amendment 1 (§8a).

## What Changes

- A live test on every ordered-statistics row that passed the gate, using earlier cycles only.
- Rows that pass are published as before and now also reach PSK Reporter and external reporting.
- Rows that fail are not published, unless `decoder.osdShowUnconfirmed` (default false) is on; then they are shown with a mark and cannot be double-clicked in the panel.
- The automatic QSO services still receive no ordered-statistics row.
- The cycle log line gains `osd_act=` and `osd_unconfirmed=`.
- `VERSION` 1.20 to 1.21; FR-179 to FR-181; FR-173 and FR-175 amended. No native change, no shim change.

## Out of scope

Automatic answering on any ordered-statistics row; any check in the `engage-decode` API; any change to the OSD steps, their gate or their defaults; a Settings-page control; a UDP Reply reaching these rows.

## Capabilities

### New Capabilities
- `osd-act`: the live test, what each kind of row does, and its setting.

### Modified Capabilities
- (none as files; FR-173 and FR-175 are amended in `REQUIREMENTS.md`)

## Impact

`src/OpenWSFZ.Ft8/{Ft8Decoder,OsdSeenGate}.cs`, `src/OpenWSFZ.Abstractions/{DecoderConfig,DecodeResult}.cs`, `src/OpenWSFZ.Daemon/{Program,DecodePump}.cs`, `web/js`, `web` styles, tests, `REQUIREMENTS.md`, `README.md`, `VERSION`. NFR-021: `Q`-prefix calls only.
