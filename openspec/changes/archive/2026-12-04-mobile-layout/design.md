## Decisions

- **Amendments to the Architect's spec (QA's (k) review, accepted as part of this change; the Architect is told):**
  - **D1 (the landscape query must not catch a short desktop window).** The spec's landscape rule is `(max-height: 500px) and (orientation: landscape)`. A desktop browser window that is short and wide (DevTools docked at the bottom, a half-height window) matches it and would flip to the phone layout, which breaks "the desktop layout must not change" for exactly the developer and tester who open DevTools. **The landscape query is `(max-height: 500px) and (orientation: landscape) and (pointer: coarse)`.** The Playwright "Pixel 7" profile has touch, so the survey and the check still match it. The portrait rule stays `(max-width: 600px)`: a narrow desktop window becoming one column is the ordinary responsive behaviour and is stated in the limits. The desktop identity check gets a second size, 1280 × 450 with a mouse, which must equal `main`.
  - **D2 (how "touch" is known).** Touch behaviour follows the input, not the width. The page records the `pointerType` of the last `pointerdown` on the list and on the waterfall and gates on `"touch"`; it does not depend on `click` being a `PointerEvent` and does not depend on `dblclick` (with `touch-action: manipulation` Chrome does not generate it for a touch double-tap). A mouse keeps exactly today's handlers, on any screen size.
  - **D3 (a tap is a tap).** A waterfall tap opens the sheet only when the pointer is a touch, it moved less than 10 px and lasted less than 500 ms (decision values); a drag or a long press does nothing, so scrolling the page cannot retune. A plain mouse click on the waterfall stays the deliberate no-op of design Decision 3.
  - **D4 (the sticky bar must not hide content, and sheets must survive the keyboard).** The page gets bottom padding equal to the sticky bar's height, the bar and the sheets respect `env(safe-area-inset-bottom)`, heights use `dvh` with a `vh` fallback, and a full-screen dialog scrolls its own content so the on-screen keyboard cannot cover the field being edited (this is where emulation differs from the phone, spec §6).
  - **D5 (FR numbers).** The last FR on `main` is FR-122; PR #324 takes FR-123 to FR-126, so this change takes **FR-127** (main page, sticky bar, touch sheets, the hold on touch: M1 to M5), **FR-128** (the windows: M6) and **FR-129** (logs, login and colours: M7, M8). QA re-checks the numbers when #324 has merged.
- **The survey comes first and can add requirements.** The Architect's order is P0 (a Playwright survey of every page, window and tab in both layouts: C1 and C2 as they stand today, and a list of what cannot be done by touch), then (k), then P1. This change is drafted now (the Captain asked for it) and is amended if the survey finds a surveyed failure that has no requirement (design amendment, not a new round with the Architect, unless the survey finds a function that needs a server change, which goes back to the Architect).
- **Two Developer commits, one PR.** QA may split the work into the main page and touch (M1 to M5) first and then the windows and pages (M6, M7, M8).
- **Pure functions carry the logic**, so the unit tests need no browser: the sheet's action list per row kind, the waterfall tap-to-Hz conversion with Hold TX Freq on and off, the touch gate and the tap-versus-drag rule, the hold predicate (state × finger down × sheet open), the S-meter style `matchMedia` helpers. The layout itself is checked by QA's one mechanical Playwright run (C1 to C4), reported and not gated.
- **Builds on PR #324.** The sticky QSO bar carries the Resend last button, and the touch hold extends #314's decode-hold predicate (`decodeHold.js`). The Developer starts after #324 has merged.

## D6: the compact phone header (2026-12-04, from the Captain's phone look)

The Captain looked at `f124fda3` on his Android phone and did not accept it: the header took far too much space in both orientations, and the desktop page at half screen width was off. QA measured (CSS px): portrait header 130 of 700 on three rows; landscape header 105 of 360 plus a 45 px waterfall bar; desktop 944 wide, header 51 against 35 on `main` (the Radio and Settings links wrap). QA's earlier identity check covered 1280 px only. The Captain agreed the layout in the spec delta on 2026-12-04 ("ok").

He also saw the landscape page scroll sideways once; neither he nor QA could reproduce it, so no cause is claimed. The landscape requirement states that nothing is cut off at the right edge.

## D7: correction to D6, and the one desktop change (2026-12-04)

D6 says the half-width desktop wrap was caused by this change. **That is wrong.** QA's "main" measurement was taken on a page without live data. With `main`'s own files and live data the header is 50.6 px at 944 wide, as on this change (35.2 at 1280 on both). The wrap is `main`'s behaviour; found by the Developer, confirmed by QA. QA's `pre-push` identity checks must therefore confirm that each compared page shows live content (device name, frequency list).

The Captain then asked for it to be fixed (2026-12-04: "yes, keep the desktop header on one line"). It is the only desktop change allowed in this change; see the spec delta.

Also found by the Developer and confirmed by QA: in portrait the transcript bar lay under the fixed QSO bar since `f124fda3` (against D4); fixed in this round.

## D8: every screen shows every action (2026-12-04)

Found by the Captain: decoding stopped on the phone, the desktop button still green. The cause is older than this change (`src/` was identical to `main`): `POST /api/v1/decode/start` and `/stop` answer only their caller (`WebApp.cs:752-820`), the `status` frame is sent only when a WebSocket connects (`WebSocketHub.cs:352`) and the heartbeat carries no decoding state. Other actions have the same shape: `tx/enable`, `tx/disable`, `config`, `frequencies`, `prop-modes` save and answer their caller only.

Already sent to every page: decodes, spectrum, CAT status, TX state transitions, audio offsets, decode filter, QSO review and resent.

The page already has one routine that re-reads the shared state (`readConfigDerivedState`, `web/js/main.js` about line 1429; used when Settings closes and on reconnect). Proposed shape, for the Developer to confirm or better: the daemon sends a content-free "state changed" notice from the places the state changes (the configuration store's saved event, the list stores, the resend arm, the QSO log), plus a fresh `status` frame where decoding or the device changed; the page then runs that routine and applies the status. The Radio window already polls once a second and needs nothing.

Known limit, not solved here: a Settings window already open on another screen keeps its old values, and saving it can overwrite a change made elsewhere.

