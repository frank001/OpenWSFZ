**User-facing:** yes (a new "Time scale" control on the waterfall; the default, x1, is today's display)

## Why

The waterfall shows only about 51 s (3.4 FT8 cycles) of history in its 300 px panel: one spectrum line (170.7 ms) is one pixel row, a fixed scale. Watching a live run next to WSJT-X, the Product Owner asked for a compressed time axis, so that more history fits in the same height, with a choice of how much (issue #306, 2026-11-28). He approved the design shape on 2026-11-28 ("write it. raise the history").

## What Changes

- **A selectable time scale for the waterfall:** 1, 2, 3, 4 or 6 spectrum lines per pixel row.
  - 1 is today's behaviour and the default.
  - At 6, one row is about 1 s and a 15 s cycle is about 15 rows, so a 300 px panel shows about 5 minutes.
- **Lines are combined by the per-bin maximum**, so a weak, brief signal stays visible.
- **Cycle markers:** a thin line at each 15 s UTC boundary, drawn whenever the scale is above 1. The boundary comes from the time each line reached the browser; the spectrum message carries no timestamp today.
- **A control on the waterfall panel** chooses the scale. The choice is kept in browser storage and takes effect at once, without a reload. A missing or invalid stored value means 1.
- **A change of scale repaints from the stored raw lines** (FR-086), as a resize already does, so nothing is lost when the choice changes.
- **The raw-line history is raised from 2,048 to 12,288 lines** (about 35 minutes). That keeps FR-086's own rule, "covers a canvas up to 2,048 physical pixels tall", true at the largest scale (2,048 rows × 6 lines). The Product Owner asked for the history to be raised; 8,192 was the example given, and 12,288 is what the rule needs.
- **Unchanged:** the RX/TX cursors, click / Ctrl / Shift-click tuning, the frequency axis, the panel height, the daemon, the WebSocket message and the configuration file.

## Capabilities

### New Capabilities
- `waterfall-time-scale`: the selectable lines-per-row scale, the max combining, the cycle markers, the panel control and its persistence in browser storage, and the repaint on a scale change.

### Modified Capabilities
- (none in `openspec/specs/`.) `waterfall-cursors` is unchanged: its cursor and click behaviour must hold at every scale, and the tasks carry that as a regression check. **FR-086** in `REQUIREMENTS.md` changes: the history size, the "one stored line is one row" sentence, and the repaint at the current scale. That is a `REQUIREMENTS.md` amendment with a revision row, not a spec delta, because FR-086 has no OpenSpec spec of its own.

## Impact

- **Frontend only:**
  - `web/js/waterfallHistory.js`: `HISTORY_LINES`; per-line arrival times; a repaint at a given scale; the combining.
  - `web/js/spectrum.js`: `WaterfallRenderer`'s incremental render at a scale; a setter for the scale; the marker overlay.
  - The waterfall panel's markup and CSS, for the control.
  - Node tests for the DOM-free module.
- **`REQUIREMENTS.md`:** FR-086 amended, **FR-110** added, a revision row.
- **Memory in the browser tab:** 12,288 lines × 512 bins ≈ 6.3 MB of raw lines plus ≈ 0.1 MB of timestamps, against ≈ 1 MB today.
- **No change** to `src/` (C#) or `native/`, the daemon, the WebSocket protocol, `config.json`, the decoder, TX or any external feed.
