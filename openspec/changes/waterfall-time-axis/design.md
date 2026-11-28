## Context

The waterfall (`web/js/spectrum.js`, `WaterfallRenderer`) receives one `spectrum` WebSocket message per 2,048 samples at 12 kHz: 512 bins in [0, 255], every 170.7 ms. The message is the bins only, with no timestamp (`src/OpenWSFZ.Web/WebSocketHub.cs:432`).

The renderer paints each line as one pixel row and scrolls the pixel buffer down by one row per line. FR-086 (`web/js/waterfallHistory.js`) keeps the last `HISTORY_LINES` = 2,048 raw lines in a ring and repaints from them on a resize. That module is DOM-free and tested under Node. The panel is 30 % of the viewport high (`web/css/app.css:159`); the controls row is `#waterfall-controls` (`web/index.html:49`).

The Product Owner wants more history in the same height, with a choice of compression (issue #306). He approved this shape on 2026-11-28: max combining, the choice kept in the browser, the history raised.

## Goals / Non-Goals

**Goals:**
- A choice of 1, 2, 3, 4 or 6 lines per pixel row. The default is 1, identical to today.
- No signal lost visually by compression: per-bin maximum.
- Cycle markers so a compressed waterfall can be read against the decode list.
- A change of scale is lossless: a repaint from the raw lines, as a resize is.
- The incremental render and the repaint give the **same pixels**, at every scale, by construction and by test.

**Non-Goals:**
- The panel height (a separate change; issue #306 lists it as out of scope).
- A timestamp in the WebSocket message, or any daemon, `src/`, `native/` or `config.json` change.
- Scales other than 1, 2, 3, 4 and 6, or a continuous zoom.
- Any change to the cursors, click tuning or the frequency axis.

## Decisions

### D1. Rows are groups of lines anchored to an absolute line count

The history keeps an absolute count of lines ever pushed. At scale `k`, line number `n` (0-based, absolute) belongs to group `g = floor(n / k)`. Each group is one pixel row; the newest group is row 0.

- **Incremental render:** when a line arrives with `n mod k == 0`, scroll the pixel buffer down one row and paint row 0 from this line alone. Otherwise, fold the line into row 0's per-bin maximum and repaint row 0 only. The top row therefore fills in as its lines arrive.
- **Repaint** (resize, or a change of scale): walk the stored lines newest first, group them by `g`, and paint each group's per-bin maximum as one row. The newest group may be partial, exactly as in the incremental render. The oldest stored group may also be partial once the ring has wrapped, and it is painted from the lines it has.
- **Why anchored to the absolute count**, and not to "the last k lines": that is what makes the incremental render and the repaint agree on every row at every moment. A sliding grouping would re-cut every row on each new line.
- **Alternative considered:** resample the time axis by canvas scaling (`drawImage` with a smaller height). Rejected: it averages through the browser's smoothing, loses brief weak signals, and blurs the frequency axis.

### D2. Combining by per-bin maximum

A row's value for bin `b` is the maximum of bin `b` over the row's lines. This keeps a weak, brief signal visible at every scale, which is what an operator looks for.
- **Alternatives:** the mean is smoother but dims brief signals by up to a factor of `k`. The newest line only drops `k − 1` of every `k` lines. Neither is offered; a later change can add a choice if it is wanted.
- The combining runs on the raw bins before the colour map, so the colour map (`colormap`, `paintRow`) is unchanged.

### D3. The history: 12,288 lines with arrival times

- `HISTORY_LINES` becomes **12,288 = 2,048 × 6**. FR-086's design rule, "covers a canvas up to 2,048 physical pixels tall", then holds at the largest scale. It is divisible by every scale (2, 3, 4, 6).
- Each stored line also keeps its **arrival time** (`Date.now()` when `render` received it), in a parallel `Float64Array`. This is the only source of time on the page, because the message has none.
- **Memory:** 12,288 × 512 B ≈ 6.3 MB of lines plus 96 KB of times, against ≈ 1 MB today. Acceptable for a desktop browser tab.
- **Alternative considered:** a timestamp from the daemon in the `spectrum` message. It would be more exact, but it changes `src/` and the WebSocket contract for a display feature. If browser clocks turn out to be a problem, it can come later without changing the frontend design (D4 reads "a line's time", whatever its source).

### D4. Cycle markers from arrival times

- A **cycle boundary** lies between two consecutive stored lines whose arrival times fall in different 15 s UTC slots (`floor(t / 15000)` differs).
- The marker is drawn at the **top edge of the row holding the first line of the new cycle**: a 1 CSS-pixel horizontal line across the canvas, white at 35 % opacity.
- **Markers are drawn only when the scale is above 1.** At scale 1 the page looks exactly as today.
- **Draw order** in `_flushToCanvas`: waterfall pixels, then the markers, then the frequency axis and the cursors, as today. The cursors stay on top (`waterfall-cursors`).
- The marker rows are computed by the DOM-free module from the stored times. The renderer only draws them.
- **Accuracy:** the arrival time trails the audio by the line's own accumulation (≤ 171 ms) plus network delay, and it depends on the viewing machine's clock. At scale ≥ 2 a row is ≥ 341 ms, so the marker can sit one row late. That is acceptable for reading against the decode list, and the spec says so.

### D5. The control and its persistence

- A `<select id="waterfall-scale">` in `#waterfall-controls`, labelled **"Time scale"**, with the options ×1, ×2, ×3, ×4 and ×6. Its `title` says how much history each one shows at the current height (computed: `height × k × 0.1707 s`), so the choice can be read before it is made.
- **Stored in `localStorage`** under `owsfz.waterfall.linesPerRow`, read and written inside `try/catch`. A missing, unreadable or invalid value (anything outside {1, 2, 3, 4, 6}) means 1, and nothing is written back until the operator chooses.
- **A change applies at once:** `WaterfallRenderer.setLinesPerRow(k)` repaints from the history at the new scale (D1) and flushes. There is no reload, and the cursors, readouts and click behaviour are unaffected.
- **Why browser storage, not `config.json`:** it is a per-viewer display preference. It needs no daemon change, and two browsers on one daemon may want different scales.

### D6. Where the code goes

- **`waterfallHistory.js` (DOM-free, Node-tested):** the absolute count, the arrival times, `paint(width, height, k)`, the combining, a "repaint row 0" helper for the incremental path, and `markerRows(height, k)`.
- **`spectrum.js`:** `render()` stamps the time and follows D1's incremental rule; `setLinesPerRow(k)`; markers drawn in `_flushToCanvas`.
- **The page script that owns the controls:** builds the `<select>`, reads and writes the storage, and calls `setLinesPerRow`.

## Risks / Trade-offs

- [The incremental render and the repaint drift apart, so a resize visibly changes the picture] → D1's anchoring, plus a Node test that feeds random line sequences (with scale changes and ring wrap-around) through both paths and requires byte-identical RGBA.
- [The browser's clock is off, so markers do not line up with decode times] → Documented in the spec. The Product Owner's station is NTP-synced for FT8 anyway. A daemon timestamp is the later fix if needed (D3).
- [A tall canvas at ×6 has empty rows at the bottom until the history fills] → Accepted: it is the same as start-up today, and with 12,288 lines a 2,048 px canvas fills in about 35 minutes.
- [Memory ×6] → About 6.4 MB per tab; stated in the proposal.
- [Repaint cost on a change of scale] → At most 2,048 rows × 6 lines × 512 bins ≈ 6.3 M operations, once per change. It is not per line.

## Migration Plan

None: frontend only, and the default (×1, no stored value) is today's behaviour. Rollback means reverting the frontend files. A stored `localStorage` value left behind by a rolled-back build is harmless, because nothing reads it.

## Open Questions

None blocking. If a scale above ×6 is wanted later, `HISTORY_LINES` is set by the same rule (2,048 × the largest scale).
