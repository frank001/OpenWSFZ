## 0. Before the Developer starts (QA)

- [ ] 0.1 PR #324 (#313 + #314) has merged, so the Resend last button and `decodeHold.js` exist on `main`; the FR numbers FR-127 to FR-129 are re-checked against it.
- [ ] 0.2 P0 survey (QA, Playwright Chromium "Pixel 7", portrait and landscape, against a running daemon, no button that transmits): for every page, window and tab, C1 (sideways scroll) and C2 (targets under 44 px) as they stand today, and the list of what cannot be done by touch; committed as numbers and element ids only (`qa/rr-study/<date>-qa-survey-309.md`), screenshots only in `D:\Projects\claude\_qa-scratch\mobile-309\`. A surveyed failure with no requirement amends `design.md`; a function that needs a server change goes back to the Architect.

## 1. Tests first (Developer; JS unit tests in the repo's runner, `node --test web/js/*.test.js`; no browser; `Q`-prefix calls only, NFR-021; test names `FR-nnn: Tx ...` with the colon right after the ID where a test name carries one)

- [x] 1.1 The sheet's action list per row kind: a CQ row, a directed-to-us row, a responder row, a row with no action (no sheet).
- [x] 1.2 The waterfall tap to Hz conversion, with Hold TX Freq on and off.
- [x] 1.3 The touch gate and the tap-versus-drag rule (D2, D3): a touch under 10 px and under 500 ms is a tap; a drag, a long press and a mouse click are not.
- [x] 1.4 The hold predicate on touch (M5): state × finger down × sheet open, plus the existing pointer hold unchanged; the 15 s cap and the release at Idle.
- [x] 1.5 The phone-layout `matchMedia` helper (portrait width rule; landscape height rule requires a coarse pointer, D1).
- [x] 1.6 The waterfall collapse state: stored and restored through `localStorage`, working when storage throws.
- [ ] 1.7 Regression: the existing web and WebApp suites unchanged and green (state each "Passed: N"), including the desktop page tests (`qsoControls`, `decodeHold`, `qsoTranscript`).

## 2. Implementation (Developer; two commits are fine)

- [x] 2.1 Commit A, main page and touch (M1 to M5): the two media queries in `app.css`, the portrait one-column layout with the compact header, the collapsible waterfall and transcript, the sticky QSO bar (state and partner, Enable TX, Call CQ, Resend last, Abort rightmost and distinct), the TX 1 to 3 rows moved into the transcript section, the landscape two columns; the touch gate, the two sheets (row and waterfall) and the touch hold in `main.js` and new pure modules; every desktop handler untouched.
- [x] 2.2 Commit B, windows and pages (M6, M7, M8): full-screen Settings, Radio, log-QSO dialog and filter popup; Settings reworked to one column; horizontally scrolling tab rows; sticky bottom bars; Radio sliders; Logs and login; every new colour as a custom property.
- [x] 2.3 Docs and governance: `REQUIREMENTS.md` FR-127 to FR-129 and a changelog row; `VERSION`; the traceability anchors; the operator guide only if it documents the page layout.
- [x] 2.4 No change to the daemon, the API, the WebSocket, `native/` or the decoder.

## 3. Verification

- [ ] 3.1 Full unfiltered `dotnet test OpenWSFZ.slnx`; `node --test web/js/*.test.js`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck over all test assemblies.
- [ ] 3.2 QA: HK-039 review record before any acceptance run; an NFR-021 grep of the diff, the tests and the survey record.
- [ ] 3.3 QA: the one mechanical layout check (Playwright Chromium "Pixel 7" portrait and landscape, plus desktop 1280 × 800 and 1280 × 450): C1 sideways scroll, C2 targets under 44 px with each exception listed by id, C3 desktop identity against `main`, C4 touch sends no request until a sheet button is pressed and Set RX sends exactly one `POST`; numbers in the review record, no screenshots committed; reported, not gated.
- [ ] 3.4 QA: `python tools/pre_merge_check.py` from a clean checkout of the exact commit before any push (HK-006); the macOS result from the CI.
- [ ] 3.5 The Captain, on his Android phone (Chrome) over the LAN, in portrait and landscape, after the merge: reads the decodes, opens and cancels a row sheet, sets RX from the waterfall sheet, opens Settings and Radio. No transmission needed.

## 4. After the Captain's phone look (2026-12-04, design D6)

- [x] 4.1 Developer: the compact header (portrait two rows, landscape one row with the waterfall toggle in it), the hidden labels, the one-row portrait waterfall controls.
- [x] 4.2 Developer: withdrawn as first written (D7: the half-width wrap is `main`'s own); replaced by the Captain's one desktop change, the header on one line from 900 px up.
- [x] 4.2b Developer: the portrait transcript bar is not under the sticky QSO bar.
- [ ] 4.3 QA: HK-039 review; layout check at 384 x 700 and 854 x 360 (touch), 944 x 985, 800 x 900, 1280 x 800 and 1280 x 450 (mouse), against `main`; `pre_merge_check` before any push.
- [x] 4.4 The Captain: second phone look (compact header accepted; decode button made small; the stale decode button found).

## 5. Every screen shows every action (2026-12-04, design D8, FR-130)

- [x] 5.1 Developer: the daemon's notice and the pages' re-read, with tests (`dev-tasks/2026-12-04-mobile-layout-309-every-screen.md`).
- [x] 5.2 QA: HK-039 review; two-page check (run by the Developer and by the Captain, not repeated by QA); `pre_merge_check` before any push.

## Closing note (2026-12-04, at archive)

The boxes left open above were not ticked one by one. Done: 0.1; 1.7 and 3.1 (the full suite, in `pre_merge_check` on `6f00e488`); 3.2, 3.4 and 4.3 (review records under `qa/rr-study/`, `pre_merge_check`, layout measurements); 3.5 (the Captain's phone and desktop tries, before the merge, on Firefox). Partly done: 3.3 (measured in Chrome, but the earlier desktop identity check was flawed, design D7). Not done: 0.2, no survey record was committed.
