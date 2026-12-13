# Developer task: #309, a phone layout and touch controls for every page (plus the D-008 flake commit, in one go)

**Date:** 2026-11-30
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-11-30-2022-architect-to-qa-spec-309-mobile-layout.md`) and QA's (k) review (`qa/rr-study/2026-11-30-2105-qa-k-review-309.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-30 ("let's look at gh issue #309", scope Everything, phone portrait + landscape, Android + Chrome; to QA: "start writing the Openspec", "Don't change desktop behaviour", and "point the developer back at the implementation of the spec. take the flake with it in one go").
**Branch:** `feat/mobile-309` (QA's branch, `40879a0c`: off `main` `b3a22f2f` **plus the head of PR #324**, so the Resend last button and `decodeHold.js` are in your tree; #324 is waiting on CI and its merge will not conflict). Work on your own branch from it and hand back the commits.
**HK-011:** `web/` change (and one test file), a separate Developer session. **Do not push, open a PR or merge**; QA pushes, once per sprint. **Do NOT run ASan/UBSan/fuzz locally** (there is no `native/` part).
**Test requirement (the Captain's rule, 2026-11-24):** JS unit tests and QA's review; no replay. QA runs the one mechanical layout check (C1 to C4) and the survey.
🔒 **NFR-021: tests use `Q`-prefix calls only**; never a real call in a test, fixture, comment or commit message.
🔴 **Test names carry `FR-nnn:` with the colon right after the ID** (Gate G3). FR numbers: **FR-127** main page, sticky bar, touch sheets, the hold on touch (M1 to M5); **FR-128** the windows (M6); **FR-129** logs, login, colours (M7, M8).
🔴 **Report back the moment you are done and your checks are green** (the Captain's standing instruction): the hand-back straight away, no batching or polishing; if you are stuck on anything in `design.md`, tell QA at once.
🔴 **THE DESKTOP MUST NOT CHANGE** (the Captain, twice). Every new CSS rule inside a phone media query; every new JS behaviour gated on `pointerType === "touch"` or on the phone media query. The Captain has no touchscreen, so he sees only the desktop: a mouse keeps today's handlers on any screen size.

---

## 0. Read first, in this order

1. `openspec/changes/mobile-layout/proposal.md`, `design.md` (QA's amendments **D1 to D5 bind you**), `specs/mobile-layout/spec.md`, `tasks.md` (tests 1.1 to 1.7, implementation 2.1 to 2.4).
2. The Architect's spec, §0 (the code), §1 (the two layouts and the input rule), §2 (M1 to M8), §3 (tests). Where `design.md` and the spec differ, **`design.md` wins**.
3. The code: `web/css/app.css` (1,482 lines, no `@media` today), `web/index.html`, `web/js/main.js` (the decode list and the responder click ~855-899, the waterfall modifiers ~1784, the Settings opener ~2032-2051, and PR #324's additions: the Resend button, `decodeHold.js`, the Save-anyway box), `web/settings.html`, `web/radio.html`, `web/logs.html`, `web/login.html` (its own inline `<style>`).

## 1. What costs most if missed

- **D1: the landscape query is `(max-height: 500px) and (orientation: landscape) and (pointer: coarse)`.** Without the coarse pointer a short, wide DESKTOP window (DevTools docked at the bottom) flips to the phone layout. The portrait query is `(max-width: 600px)`.
- **D2: how touch is known.** Record the `pointerType` of the last `pointerdown` on the list and on the waterfall and gate on `"touch"`; never rely on `dblclick` for touch (with `touch-action: manipulation` Chrome does not produce it). A mouse keeps the double-click, the responder click and the plain-click no-op on the waterfall.
- **D3: a tap is a tap.** A waterfall tap opens the sheet only for a touch that moved under 10 px and lasted under 500 ms; a drag or a long press does nothing. **A touch tap on a decode row or on the waterfall must send NO request**; only a sheet button acts (the sheet's Answer / Select / Set RX / Set TX / Set both). Today a tap on a responder row in caller mode transmits at once; on touch it opens the sheet instead.
- **D4:** bottom padding equal to the sticky bar, `env(safe-area-inset-bottom)`, `dvh` with a `vh` fallback, full-screen dialogs scroll their own content (the on-screen keyboard).
- **The sticky bar** (portrait): STATE + partner on one line; Enable TX, Call CQ, **Resend last** (from #324) and **Abort** (visually distinct, rightmost). Tap targets at least 44 × 44 px with 8 px between buttons. The TX 1 to 3 rows move into the transcript section as information.
- **M5, the hold on touch:** extend `decodeHold.js`'s predicate (state not Idle × a finger down on the list OR a row sheet open); same badge, same 15 s cap, release at Idle; the desktop pointer hold unchanged.
- **M8: no literal colour in a new rule**: new custom properties beside the existing 15 (so #308 can edit them). Zoom stays allowed (no `user-scalable=no`); interactive regions get `touch-action: manipulation`.
- **Pure functions carry the logic** (tests 1.1 to 1.6 need no browser): the sheet's action list per row kind, the tap-to-Hz conversion with Hold TX Freq on and off, the touch gate and the tap-versus-drag rule, the hold predicate, the `matchMedia` helper, the collapse state in `localStorage` in try/catch.
- `VERSION` 1.6 to 1.7 as G9b requires; `REQUIREMENTS.md` FR-127 to FR-129 and a changelog row; commit before running G9a/G9b.

## 2. Commits (one PR)

1. **Commit A: the main page and touch (M1 to M5).**
2. **Commit B: the windows and pages (M6, M7, M8):** full-screen Settings, Radio, log-QSO dialog and filter popup; Settings one column; horizontally scrolling tab rows; sticky bottom bars; Radio sliders; Logs; login.
3. **Commit C: the D-008 flake, taken along (the Captain: "take the flake with it in one go").** Cherry-pick your local `0b2f92fc` from `fix/d008-watchdog-test-deterministic` as its OWN commit, test file only (`tests/OpenWSFZ.Daemon.Tests/QsoAnswererServiceTests.cs`), **no other change**; GitHub issue #269 is its tally (QA will reference it in the PR). It must still pass and must still fail when `ResetWatchdog` is put back in the retry (state in the hand-back that you re-checked that on the cherry-picked commit).

## 3. Tests

`tasks.md` 1.1 to 1.7. Run each project separately and quote each "Passed: N" with the exact command lines, plus `node --test web/js/*.test.js`, `TraceabilityCheck` over all test assemblies with the debt file, and `check_test_delay_sync.py`.

## 4. Out of scope

A tablet layout; any change to desktop layout or mouse behaviour; the palette editor (#308); the daemon, the API, the WebSocket (if you find a function that needs one, STOP and tell QA); `native/`; **do not edit `qa/` or `openspec/changes/mobile-layout/` except ticking `tasks.md` boxes**.

## 5. Report back

The commit SHAs (A, B, C); per-project "Passed: N" with the exact commands; the node and TraceabilityCheck results; the VERSION proposal and the G9a/G9b result; anything in `design.md` you could not follow, with the reason. Stop and tell QA if a test outside your new ones changes.
