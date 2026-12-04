# Developer task: #309, compact phone header, and the desktop half-width regression

**Date:** 2026-12-04
**Prepared by:** QA
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-12-04: after looking at `f124fda3` on his phone, *"in both portrait and landscape mode the audio and radio information take way to much estate. in desktop mode that same area is also off with halve the screen width"*; to QA's proposed layout: *"ok"*.
**Branch:** work on your own branch off `feat/mobile-309` (this task's commit) and hand back the commits.
**HK-011:** `web/` only. **Do not push, open a PR or merge**; QA does that. **Do NOT run ASan/UBSan/fuzz locally.**
**Tests:** JS unit tests where there is logic; QA reviews and runs the layout check. No replay.
🔒 **NFR-021: tests use `Q`-prefix calls only.** The Captain's screenshots show real callsigns: none of that goes into the repository.
🔴 **Report back the moment you are done and your checks are green.**

## 0. Read first

`openspec/changes/mobile-layout/design.md` (**D1 to D6**), `specs/mobile-layout/spec.md` (amended today), `tasks.md` section 4; the phone rules at the end of `web/css/app.css`; the `<header id="status-bar">` block in `web/index.html`; the phone-bar and collapse code in `web/js/main.js` (about line 960) and `web/js/phoneLayout.js`.

## 1. What is wrong (QA's measurements of `f124fda3`, CSS px)

| View | Header on `main` | Header on `f124fda3` |
|---|---:|---:|
| Portrait 384 x 700, touch | (page zoomed out) | 130, three rows |
| Landscape 854 x 360, touch | 35 | 105, plus a 45 px "Waterfall" bar |
| Desktop 944 x 985, mouse | 35 | 51: the Radio and Settings links wrap |
| Desktop 1280 x 800, mouse | 35 | 35 |

The measuring script is `D:\Projects\claude\_qa-scratch\mobile-309\pw\header_measure.js` (read it; run your own copy if useful; it needs a running daemon and sends no non-GET request).

## 2. What to build

1. **Portrait header: at most two rows and 105 px.** Row 1: name, connection dot, audio dot, then Radio and Settings icons at the right. Row 2: dial-frequency selector, CAT badge, decode toggle, cycle countdown (the number only). The rows must hold at 360 px width too, with the longest decode-toggle text.
2. **Landscape header: one row, at most 53 px**, with the waterfall toggle as a button in it. No separate waterfall bar in landscape. Opening it shows the waterfall below the header, as now. The transcript bar in the QSO block stays.
3. **Both phone layouts:** do not show the audio device name, the rig readout, or the words "Connected" / "Connecting…" / "Disconnected", "Audio" and "Cycle". Keep them for screen readers (clip them, as `.nav-label` does; do not `display: none` the text). The dots keep their colours. CAT badge stays.
4. **Portrait, waterfall open:** RX, TX, Hold TX Freq and the time scale on one row (the "Time scale" label may be hidden on the phone, kept for screen readers).
5. **Nothing cut off at the right edge** in either orientation. The Captain's landscape screenshot showed the header and QSO buttons clipped with a sideways scrollbar; neither he nor QA could reproduce it, so do not hunt it, but check the QSO button row wraps or shrinks when the block is narrow (try 780 x 340).
6. **Desktop equals `main` at every width.** At 944 wide `main` has a 35 px header and the branch 51. The only markup change in the header is the `<span>` split of the two nav links in `web/index.html`; find the actual cause before choosing the fix. Compare at 944 x 985, 800 x 900, 1280 x 800 and 1280 x 450 with a mouse: `header`, `nav`, both links, `#waterfall-panel`, `#decodes-panel`, `#tx-panel`.

Unchanged rules from the first task still bind: every new rule inside a phone media query, targets at least 44 x 44 with 8 px between buttons (the status dots are not targets), no literal colour in a new rule, zoom allowed.

`REQUIREMENTS.md`: amend FR-127's header sentence and add a revision row. `VERSION` stays 1.7 unless Gate G9 says otherwise.

## 3. Report back

Commit SHAs; the measured header heights and desktop boxes at the sizes above; `node --test web/js/*.test.js` count; `TraceabilityCheck` and G9a/G9b results; anything you could not follow, with the reason.
