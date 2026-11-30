# QA code review (HK-039), delta re-review and layout re-check: #309, Developer head `27444f86`

Reviewed-commit: 27444f86818e78bf79066aea77e49bfd08028103
Verdict: APPROVED

**Delta over `f775a6ba`** (`qa/rr-study/2026-11-30-2200-qa-code-review-mobile-layout-309-f775a6ba-returned.md`): 4 files, +41/-3, web only.

- **RC1 fixed.** The backdrop ignores clicks for 400 ms after its sheet opens (`SHEET_OPEN_GRACE_MS`, the pure rule `backdropShouldClose` in `phoneLayout.js`; `main.js` records `performance.now()` at open and the backdrop handler asks the rule), so the compatibility `click` of the opening tap cannot close it, while a deliberate later tap outside still cancels. The tap verdict (under 10 px, under 500 ms) and the desktop mouse no-op are unchanged. Unit test: a click 5 ms and one 399 ms after open leave the sheet open, one at 400 ms closes it.
- **Trivial items done:** `#back-link` and `.settings-nav a`, and `#waterfall-scale`, get `min-width: 44px` inside the shared phone query. The two native checkboxes (`hold-tx-freq`, `general-qso-confirmation`) sit inside a label that is a 44 px-high flex box in the phone layouts, so the label is the tap target; they stay as listed exceptions.

## The layout check, re-run with REAL touch input on the merged tree (`068993f8`), isolated scratch daemon, synthetic `Q1…` data, no screenshots

| check | result |
|---|---|
| C1 sideways scroll, every page, both phone layouts | none |
| C2 under 44 px (branch) | main portrait **1** (`hold-tx-freq` 13×13), Settings **1** (`general-qso-confirmation` 13×13), nothing else (Radio, Logs and login 0, landscape main 0); before this commit 2, 2 and 1 |
| C3 desktop identity at 1280 × 800, 1280 × 450 and Settings 1280 × 800 | **identical** |
| C4 a tap on a decode row | opens Answer / Cancel, **0 requests** |
| C4 a tap on the waterfall | **opens the sheet** (Set RX, Set TX, Set both, Cancel), **0 requests**; pressing Set RX sent **exactly one** request (`POST /api/v1/audio-offset`) |
| page errors | none |

Predictions: MP1 holds (556 against 412 px today), MP2 misses by one (9), MP3 holds, MP4 (no function needs a server change) holds: nothing in the survey or the check needed one.

## Not covered (stated limits)

Emulation is not his phone (fonts, the address bar's height and the on-screen keyboard differ, spec §6); the Captain's own look on his Android phone over the LAN after the merge is the check for that. A real WebSocket stream with live decodes was not exercised (synthetic decode events were injected); the survey and the check used an isolated daemon, so no live callsign was seen.

QA's `pre_merge_check` on the exact merged commit follows; its result is on the board.
