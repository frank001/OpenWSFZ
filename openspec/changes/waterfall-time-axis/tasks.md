> **Status note (QA, 2026-11-28).** Authorised by the Captain ("write it. raise the history"). Design shape: `design.md` D1 to D6. Frontend only: `src/` (C#), `native/`, the daemon, the WebSocket message and `config.json` are untouched. Testing strategy (the Captain's rule of 2026-11-24): Node unit tests and QA's review; one Playwright acceptance; no replay, no ASan/UBSan/fuzz.

## 1. DOM-free module (`web/js/waterfallHistory.js`), Developer

- [ ] 1.1 `HISTORY_LINES` 2,048 to 12,288, written as `2048 * 6` through two named constants (`MAX_ROWS`, `MAX_LINES_PER_ROW`); the comment keeps FR-086's rule ("covers a canvas up to 2,048 physical pixels tall") true at the largest scale.
- [ ] 1.2 The history keeps the absolute count of lines pushed and, in a parallel `Float64Array`, each line's arrival time (`Date.now()` passed in by the caller, so the module stays clock-free and testable).
- [ ] 1.3 `paint(width, height, k)`: walk the stored lines newest first, group by `floor(n / k)`, per-bin maximum per group, then the existing `paintRow` and colour map unchanged; newest and oldest groups may be partial (D1).
- [ ] 1.4 The incremental helpers for the renderer: whether a new line starts a group (`n mod k == 0`), and a "fold this line into row 0 and repaint row 0" helper; both paths use the same combining and the same `paintRow`, so they cannot drift.
- [ ] 1.5 `markerRows(height, k)`: the row index of each 15 s slot change (`floor(t / 15000)` differs between consecutive stored lines), the marker at the top edge of the row holding the first line of the new cycle; empty when `k == 1`.
- [ ] 1.6 A named set of valid scales `[1, 2, 3, 4, 6]` and a `normaliseLinesPerRow(value)` that returns 1 for anything outside it (including `"5"`, `null`, `NaN`, strings, `undefined`).

## 2. Renderer and page (`web/js/spectrum.js`, markup, CSS), Developer

- [ ] 2.1 `WaterfallRenderer.render()` stamps the arrival time and follows D1: scroll only when `n mod k == 0`; otherwise fold into row 0.
- [ ] 2.2 `setLinesPerRow(k)`: repaint from the history at `k` (the resize path), flush, redraw the axis and cursors; an invalid `k` is normalised to 1.
- [ ] 2.3 Markers drawn in `_flushToCanvas` after the pixels and before the axis and cursors: 1 CSS-pixel line, white at 35 % opacity, none at `k == 1`.
- [ ] 2.4 `<select id="waterfall-scale">`, label "Time scale", options ×1 ×2 ×3 ×4 ×6, in `#waterfall-controls`; `title` states `height × k × 0.1707 s` as minutes and seconds for the current height and is refreshed on a resize; no magic numbers (line period and cycle length as named constants).
- [ ] 2.5 Storage under `owsfz.waterfall.linesPerRow`: every read and write inside `try/catch`; invalid or missing means 1; nothing written back until the operator chooses; the control still changes the scale for the session when storage throws.

## 3. Tests (Developer; no fixed sleeps, `TESTING_STRATEGY.md` section 11)

- [ ] 3.1 **Property test (design D1, the one that matters):** a seeded random sequence of lines with random scale changes among {1, 2, 3, 4, 6} and random sizes, with more than `HISTORY_LINES` lines so the ring wraps; after EVERY step the incremental buffer is byte-identical to `paint(width, height, k)`. Quote the seed, the number of steps and the number of wrap-arounds in the report; a run with zero wraps does not count (HK-022: say what the green covered). The seed is fixed; the test never reads the clock.
- [ ] 3.2 The spec's scenarios, one test each: top row fills before scrolling (lines 600 to 605 at k = 6, scroll only at 600); the brief weak signal (200 against 10 at k = 4 paints as 200); round trip 1 to 6 to 1 equals the buffer before; resize away and back equals the buffer before; an unchanged size does nothing.
- [ ] 3.3 Markers: one per 15 s boundary over 60 s at k = 6 (4 or 5, roughly 15 rows apart); none at k = 1; the marker sits in the row of the first line of the new slot; a gap in arrival times (a stalled socket) does not invent markers.
- [ ] 3.4 Normalisation table: 1 2 3 4 6 accepted; `"5"`, `"0"`, `""`, `null`, `undefined`, `"abc"`, `7`, `-1` give 1.
- [ ] 3.5 History capacity: 12,288 lines fill a 2,048-row canvas at k = 6 with no black row; one line fewer leaves the oldest row partly painted, not black, and a canvas below the stored history paints black rows only below it.
- [ ] 3.6 Existing `waterfallHistory.test.js` cases pass with no assertion edited except the ones that name `HISTORY_LINES = 2048`; list each such edit in the report.
- [ ] 3.7 **Playwright acceptance** (`tests/web-ui/`, isolated daemon, the pattern of `gui-state.playwright.mjs`): the select exists and offers five choices; choosing ×4 and reloading keeps ×4 and the select shows it; a stored `"5"` loads at ×1; `localStorage` made to throw loads at ×1 and the select still changes the scale; **waterfall-cursors regression at ×1 and ×6** (click, Ctrl-click, Shift-click set the RX and TX cursors and readouts as `openspec/specs/waterfall-cursors/spec.md` says); the panel is 300 px high as before.

## 4. Housekeeping (Developer)

- [ ] 4.1 `REQUIREMENTS.md`: **FR-086 amended** (the 12,288 history, the "one stored line is one row" sentence replaced, the repaint at the current scale) and **FR-110 added** (the scale, the max combining, the markers, the control and its storage, the repaint on a change), plus a revision row. Every requirement in the delta spec has scenarios; `openspec validate waterfall-time-axis --strict`.
- [ ] 4.2 `VERSION` per `tools/check_version_bump.py` (a `web/` change is user-facing); run G9a/G9b after committing (the script reads the proposal from git).
- [ ] 4.3 No `src/`, `native/`, `config.json` or WebSocket change: `git diff --stat <base> -- src native` empty; say so.

## 5. QA

- [ ] 5.1 HK-039 review record of the Developer's commit (`Reviewed-commit:` and `Verdict:`) before any acceptance.
- [ ] 5.2 Re-run the property test with two other seeds and a tall canvas (2,048 rows, k = 6); read each "Passed: N".
- [ ] 5.3 Look at it in a browser against the live daemon at ×1 and ×6 (a screenshot each; the marker rows against the decode list; the memory of the tab).
- [ ] 5.4 `pre_merge_check` once on the PR; merge only on the Captain's go.
