# QA code review (HK-039) and the layout check: #309, the phone layout and touch controls, Developer commits `17f0564a`, `7bdff583`, `458b86d8`, `f775a6ba`

Reviewed-commit: f775a6ba6b9d50d8e010924526d6e9d5d4362705
Verdict: RETURNED (one required change, RC1; the rest approved)

**Base:** `fc81a7ac` (QA's change and task, containing PR #324's head). 15 files, +853/-98, no `native/`, no daemon, API or WebSocket change, `VERSION` 1.6 to 1.7. Commits: A main page + touch, B windows and pages, C the D-008 watchdog test (cherry-picked, test only), D the `ResendLast_Timing` fix (test only).

## What I did

- Read the `main.js` diff in full (touch gate, row sheet, waterfall tap, sheets, phone structure), `phoneLayout.js`, the `index.html` and `login.html` diffs and the new CSS tokens.
- **The one mechanical layout check** (spec §3, C1 to C4): Playwright Chromium (headless shell 1255, profile "Pixel 7" 412 × 915 portrait and 915 × 412 landscape, and desktop 1280 × 800 and 1280 × 450 with a mouse) against an isolated scratch daemon (`OPENWSFZ_CONFIG` scratch config, port 8099, no audio, no CAT, calls `Q1TST` `Q1ABC` `Q1DEF` only). The baseline is the page the daemon serves (PR #324's head); the branch variant is served from a checkout of this branch through request routing. Script `D:\Projects\claude\_qa-scratch\mobile-309\pw\layout_check.js`; no screenshots were taken and none are committed (NFR-021).

## C1, sideways scroll (`scrollWidth <= innerWidth`)

| page | baseline portrait | branch portrait | branch landscape |
|---|---|---|---|
| `index.html` | layout viewport widened to **556** px (the page's own minimum width is wider than a 412 px phone: it already scrolls sideways) | 412 / 412 ok | 915 / 915 ok |
| `settings.html?embedded=1`, `radio.html?embedded=1`, `logs.html`, `login.html` | ok | ok | ok |

Prediction MP1 (the main page scrolls sideways in portrait today): **holds** (556 against 412). On the branch no page scrolls sideways in either layout.

## C2, interactive elements under 44 × 44 CSS px

| page | baseline | branch portrait | branch landscape |
|---|---|---|---|
| `index.html` | **9** (`decode-toggle` 54×32, `radio-link` 38×40, the Settings link 49×40, `hold-tx-freq` 13×13, `waterfall-scale` 43×19, `tx-enable-btn` 72×41, `tx-call-cq-btn` 62×41, `tx-abort-btn` 66×41, `tx-resend-btn` 78×41) | **2**: `hold-tx-freq` 13×13 (a native checkbox), `waterfall-scale` 43×44 | 0 |
| `settings.html` | 16 | **2**: `back-link` 29×44, `general-qso-confirmation` 13×13 (checkbox) | 2 (the same) |
| `radio.html` | 4 | **1**: `back-link` 29×44 | 1 (the same) |
| `logs.html` | 0 | 0 | 0 |
| `login.html` | 2 | 0 | 0 |

MP2 (at least 10 under 44 px on the main page today): **misses narrowly** (9 counted, one short of 10). Remaining exceptions are listed above by id: two native checkboxes, a back link 15 px short in width and a select 1 px short in width.

## C3, desktop identity

Bounding boxes of `header`, `#waterfall-panel`, `#decodes-panel`, `#tx-panel` on the main page at **1280 × 800 and at 1280 × 450**, and of the tab list and form of Settings at 1280 × 800, are **identical** on the baseline and on the branch. MP3 (desktop identity holds on the Developer's first commit): **holds.**

## C4, touch

- **A tap on a decode row** (a `CQ Q1ABC` row): opens the sheet with **Answer** and **Cancel**, and **0 requests** were sent. Holds.
- **A tap on the waterfall:** **does not open a sheet** (see RC1), so Set RX could not be exercised.

## 🔴 Required change (RC1): the waterfall sheet closes itself at once on a real phone

`main.js` opens the waterfall sheet in the canvas `pointerup` handler. The sheet's backdrop is added to the page at that moment, so the browser's compatibility **`click` that follows the tap is delivered to the backdrop, and the backdrop's click handler closes the sheet.** A DOM mutation log of a real Playwright touch tap shows exactly `added backdrop, added sheet, removed backdrop, removed sheet` (synthetic `pointerdown`/`pointerup` events, which produce no click, do open it: the Developer's logic and unit tests are right, the real input pipeline is what exposes it). On his Android phone the waterfall tap would flash a sheet and nothing would stay open, so waterfall tuning by touch would not work at all. The decode-row sheet is unaffected (it opens from the `click` itself).

**Required:** open the waterfall sheet so the tap's own `click` cannot reach the new backdrop: open it from the canvas `click` handler for a touch (remember the tap verdict from `pointerdown`/`pointerup`, act on the click), or ignore backdrop clicks for the first ~400 ms after a sheet opens; either way a real touch tap on the waterfall must leave the sheet open, and Set RX must then send exactly one request. Keep the desktop mouse click a no-op. QA re-runs C4 with the real touch input after the change.

## Should-fix (trivial, same commit)

`back-link` (Settings and Radio) `min-width: 44px` in the phone layouts, and `waterfall-scale` `min-width: 44px` (it is 43). The two native checkboxes (`hold-tx-freq`, `general-qso-confirmation`) may stay as listed exceptions if their label is the tap target; the Developer says if the label already is.

## Checked and approved

- Touch is gated on the `pointerType` of the last `pointerdown` on the list, never on width or `dblclick`; a capture-phase click gate on the decode `tbody` opens the row sheet and sends nothing (a responder row no longer transmits on a tap); the sheet's Answer and Select re-dispatch the desktop `dblclick` and `click` through a flag, so the desktop handlers are untouched; a capture `dblclick` gate stops a synthesised double-tap from engaging. A mouse passes through untouched; `applyPhoneLayout()` returns early on desktop (the check above proves it).
- Landscape query has the coarse pointer (D1); the page structure (collapsible waterfall and transcript, TX 1 to 3 rows moved into the transcript only in a phone layout and back), the localStorage state in try/catch, the sticky bar, six new colour tokens beside the existing ones; the Web test (FR-127) that parses `app.css` and fails on a new rule outside a query, a literal colour in a phone rule or `user-scalable`.
- `.touch-sheet*` rules are top level (outside a query) rather than inside one, deliberately: the sheet elements exist only when a touch creates them, and a touch device wider than 600 px (a tablet that reports touch, spec §6) needs their styles. Accepted.
- C and D: the D-008 test replaced by two direct facts, shown to fail when the watchdog reset is put back; the T7 fix waits for the key-down before it counts the late-start line (the cause filed as #325). Test files only.
- NFR-021: new files hold only `Q`-prefix calls; QA's own check used `Q1TST`, `Q1ABC`, `Q1DEF`.

## Next

Developer fixes RC1 (and the two min-widths) in one small commit; QA re-runs C4 with real touch input and re-reviews only the delta, then `pre_merge_check`, the push and the merge go.
