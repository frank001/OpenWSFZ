# QA code review: waterfall time axis (#306), Developer commit 1b0b68c2

Reviewed-commit: 1b0b68c278ee5d8e436ea3c0e8af8b6f0d0324bc
Verdict: APPROVED (notes below; the live look of tasks 5.3 is still QA's to do)

Base `7910738b` (`qa/waterfall-time-axis`). 13 files, +875/-36; `git diff --stat 7910738b 1b0b68c2 -- src native` empty (checked).

## What I checked

- **Against the design:** D1 anchoring (`groupBins`, `newestStartsGroup`, `paintNewest`, `paint`) is one code path for the incremental render and the repaint (same `groupBins`, same `paintRow`). D2 max combine before the colour map. D3 `HISTORY_LINES = MAX_ROWS * MAX_LINES_PER_ROW` = 12,288, times in a `Float64Array`, the clock passed in (module stays clock-free). D4 `markerRows`: one marker per slot change, a stall gives one, none at k = 1; drawn after the pixels and before axis and cursors. D5 select in `#waterfall-controls`, storage under `owsfz.waterfall.linesPerRow`, every access in try/catch, invalid = 1 (`"5"` and `"4.0"` both give 1). D6 placement as designed.
- **Re-ran in a clean checkout of the exact commit** (`cd web/js && node --test *.test.js`): **tests 144, pass 144, fail 0**; `waterfallTimeScale.test.js` alone: 13 of 13. Property test, as printed: small ring seeds 20261128 / 7 / 99: 6,000 steps each, 5,491 / 5,525 / 5,529 wraps; real ring seed 20261128: 15,288 steps, 2,383 wraps, 305 scale changes, 312 resizes. The wrap counts are asserted in the test (not only printed).
- **Magic numbers:** `MAX_ROWS`, `MAX_LINES_PER_ROW`, `LINE_PERIOD_S`, `CYCLE_MS`, `MARKER_STYLE` named; no bare literals found in the new code.
- **Requirements text:** FR-086 amended, FR-110 added, revision row 1.83; `VERSION` 1.1 to 1.2 with README. `**User-facing:** yes` added to `proposal.md` for G9: correct, confirmed.

## Notes (none blocks)

1. **Equality bound.** Incremental == repaint holds only while `height x k <= HISTORY_LINES` (2,048 rows at x6). The spec scenario says "any sequence"; the code, its doc comment and FR-110 state the bound, and it is exactly the design's own limit. A canvas taller than 2,048 physical rows at x6 would differ at its oldest row only. Accepted; no task.
2. **Cost.** `markerRows` walks up to `height x k` stored lines per flush at k > 1 (about 1,800 steps on a 300 px panel); `groupBins` builds a plain array per row. Both are far below a frame budget at 5.9 lines per second; I did not measure in a browser.
3. **No screenshot** (headless canvas came out black; the pixel readbacks pass). Tasks 5.3 stays open: look at x1 and x6 live, markers against the decode list.

## Not covered by this review

No browser run by QA yet; the Playwright result (32 checks, port 18306) is the Developer's, not re-run by me. Nothing was pushed.
