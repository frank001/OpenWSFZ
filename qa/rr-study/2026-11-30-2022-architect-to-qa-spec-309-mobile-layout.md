# Architect to QA: issue #309. A phone layout and touch controls for every page

**Stamped:** 2026-11-30 20:22Z (`date -u` 20:22:59Z, when drafting began). **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does the HK-039
review and the push. Branch `arch/mobile-309`, off `origin/main` `b3a22f2f` (local, docs only).

**The Captain, first-hand in the Architect's window, 2026-11-30:**
- *"let's look at gh issue #309"*.
- His answers to the Architect's three questions, each put with its data and options:
  - **Scope: "Everything".** Watching and operating QSOs, **plus** waterfall RX/TX tuning by touch, **plus** Settings
    reworked for a phone. Not chosen: "watch + operate" without touch tuning, and "watch only".
  - **Devices: phone portrait and phone landscape.** No tablet layout.
  - **His phone: Android + Chrome.**

🔴 **Frontend only** (`web/`). There is no daemon, API or WebSocket change unless P0 finds a missing field; if it does,
**stop and come back to me.**
🔴 **The desktop layout must not change.** Every new rule sits inside a phone media query or a touch-only code path
(§2 M1).
🔴 **NFR-021:** P0 screenshots of a live page show real callsigns. They stay in `D:\Projects\claude\_qa-scratch\mobile-309\`
and are **never committed**. Committed survey data is element ids, sizes and counts only.
🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests and QA's review, plus the one mechanical layout check in §3,
reported, not gated.
⚠️ **Sequencing:** PR #324 (#313 + #314: Resend last, the decode-list hold) is open. This change builds on it, so P1
starts after #324 merges.

## 0. Evidence this rests on (`origin/main` `b3a22f2f`)

- **Viewport:** every page has `width=device-width, initial-scale=1.0` (`index.html:5`, `login.html:5`, `logs.html:5`,
  `radio.html:5`, `settings.html:5`). The browser does not zoom out; the layout itself is the problem.
- **CSS:** `web/css/app.css` is 1,482 lines with **no `@media` rule**. Its only mention, `:948`, is a comment saying
  Settings has no breakpoint. There are 15 custom properties and 194 `var(--…)` uses, so colours already go through
  tokens, which is where #308 (the palette editor, open) will hook in.
- **The main page** (`index.html`): a header with the cycle timer and the nav links, then `#app` (`:45`) holding:
  - `#waterfall-panel` (`:48`);
  - `#decodes-panel` (`:77`) and the filter popup (`:104`);
  - `#tx-panel` (`:107`): the controls (`:110`), the TX 1–3 rows (`:134-142`) and the transcript (`:151`).
- **What has no touch equivalent today:**
  - **Waterfall cursors** (`web/js/main.js:1784-1817`): Ctrl+click sets RX, Shift+click sets both, Ctrl+right-click
    sets TX. A plain click is deliberately a no-op, so a stray click cannot retune (`:1784-1788`, design Decision 3).
  - **Answering:** a double-click on a decode row is the engage handler (`main.js:899`). On a phone, a double-tap is
    the browser's zoom gesture.
- **A single click that transmits:** a click on a **responder** row (caller mode) calls `POST /tx/select-responder`
  at once (`main.js:855-875`). On a phone, any tap on that row would do it.
- **The modal windows:**
  - Settings and Radio are modal dialogs with an iframe (`index.html:268-274` and `:260-266`; Settings opener from
    `main.js:2032`, `initSettingsPanel` `:2051`);
  - the log-QSO dialog (`index.html:168-246`);
  - the decode filter popup.
- **Remote access is already there:** a LAN bind with a passphrase, `remoteAccess.enabled` (on at his station; the
  passphrase was not read). A phone on the LAN reaches the daemon today.
- **#313/#314 (PR #324):** the hold applies only during a QSO and only "while the pointer is over the list". Its spec
  said touch holds nothing and left mobile to #309; §2 M5 fills that gap.

## 1. Two layout sizes, one input rule

- **Phone portrait:** `@media (max-width: 600px)`. Design width 412 px (his class of phone; Playwright profile
  "Pixel 7").
- **Phone landscape:** `@media (max-height: 500px) and (orientation: landscape)`. Design size 915 × 412.
- **Above both:** the desktop layout, unchanged.
- **Touch behaviour follows the input, not the width.** It applies to a pointer event whose `pointerType` is
  `"touch"`, so a narrow desktop window keeps mouse behaviour and a phone in landscape keeps touch.
- **Tap targets:** at least **44 × 44 CSS px**, with **8 px** between neighbouring buttons in both phone layouts
  (a decision value: Android's 48 dp ≈ 44–48 CSS px on his class of phone).
- **No horizontal page scroll** on any page in either layout. A wide table scrolls inside its own container.
- **Zoom stays allowed.** No `user-scalable=no`. Interactive regions get `touch-action: manipulation`, so a double-tap
  there does not zoom and does not act.

## 2. Requirements (for the Developer, via QA)

- **M1 Desktop untouched.**
  - Every new CSS rule sits inside one of the two phone media queries.
  - Every new JS behaviour is gated on `pointerType === "touch"` or on the phone media query (`matchMedia`).
  - §3's check compares the desktop layout before and after.
- **M2 The main page, portrait.**
  - **One column, top to bottom:**
    - the header, compact: the cycle timer and the status chips wrap; Settings and Radio become icon buttons with
      labels for screen readers;
    - the waterfall, **collapsible**: a header bar with a toggle, open at about 20 % of the screen height, closed to
      just its bar. The state is kept per browser in `localStorage`, in try/catch, so it works without it;
    - the decode list fills the middle and scrolls on its own;
    - the transcript is collapsible, closed by default.
  - **A sticky QSO bar at the bottom, always reachable:**
    - the STATE and the partner on one line;
    - Enable TX, Call CQ, Resend last and **Abort**. Abort is visually distinct and the rightmost, so the thumb finds
      it.
  - The TX 1–3 rows move into the transcript section (shown when open). They are information on a phone, not
    controls.
- **M3 The main page, landscape.** Two columns: the decode list on the left (about 60 %), and on the right the QSO
  block (state, buttons, transcript). The waterfall is collapsible as in M2 and closed by default in landscape (the
  height is too small).
- **M4 Touch actions: a tap on something that is not a button opens a sheet; only a button in the sheet acts.**
  - **Decode row, tapped:** a bottom sheet with the row's message text and only the actions that row has today:
    - "Answer" (the engage-decode of a double-click);
    - "Select" (select-responder);
    - "Cancel".
    - A row with no action gets no sheet.
    - **The desktop double-click and the responder click are unchanged.** On touch, the responder row's single tap
      opens the sheet instead of transmitting (§0: today a tap would transmit at once).
  - **Waterfall, tapped:** a sheet showing the tapped audio frequency (Hz) and **Set RX**, **Set TX**, **Set both**
    and **Cancel**. They call the same `applyAudioOffset` and `postAudioOffsetSilently` as the desktop modifiers
    (`main.js:1784-1817`), honouring "Hold TX Freq". A drag does nothing, so scrolling the page cannot retune.
  - **Explicit buttons** (Enable TX, Call CQ, Resend, Abort, and the sheet buttons) act on one tap, as on desktop.
    They are labelled controls, not rows, and M1's spacing keeps neighbours apart.
- **M5 The #314 hold, on touch.** During a QSO (state not Idle), new decode rows are held while **a finger is down on
  the list, or a decode-row sheet is open**. The same badge, the same 15 s cap and the same release on Idle apply.
  This is the touch counterpart of "pointer over the list"; on desktop nothing changes.
- **M6 The windows on a phone.**
  - Settings, Radio, the log-QSO dialog and the filter popup open **full screen** in both phone layouts, with the
    close button at the top right and at least 44 px.
  - The Settings and Radio tab rows **scroll horizontally** (no wrap into several lines).
  - **Settings, reworked (his "Everything"):**
    - one column;
    - labels above fields;
    - inputs full width;
    - number and select inputs at least 44 px tall;
    - the tables (frequencies, region data, external programs) scroll inside their own container;
    - the Save and Close bar sticks to the bottom.
  - **Radio:** sliders full width, with a thumb at least 44 px.
  - **The log-QSO dialog:** fields one per row; Log QSO and Cancel in a sticky bottom bar.
- **M7 Logs and login.** Logs: the log lines wrap, and the controls stack. Login: centred and full width with a 16 px
  gutter. Login's own inline `<style>` gets its media query in place.
- **M8 Colours.** Any new colour is a new custom property, defined next to the existing 15 (dark and light where they
  exist), so #308 can edit it. No literal colour in a new rule.

## 3. Tests

- **Unit (JS, the existing runner as for `qsoTranscript.test.js`):** pure functions for:
  - the sheet's action list per row kind (CQ row, directed-to-us row, responder row, a row with no action);
  - the waterfall tap → Hz conversion with "Hold TX Freq" on and off;
  - the M5 hold predicate (state × finger-down × sheet-open).
- **One mechanical layout check** (QA, Playwright Chromium, profile "Pixel 7" portrait and landscape, plus desktop
  1280 × 800). A script, kept in `qa/` with no screenshots committed, run once before the push. **Reported, not
  gated.**
  - **C1:** on each page and each window (main, Settings with every tab, Radio, Logs, login, the log-QSO dialog),
    `document.documentElement.scrollWidth <= innerWidth` in both phone layouts.
  - **C2:** every visible `button`, `a`, `input`, `select` and `[role=tab]` in the phone layouts is at least 44 × 44
    CSS px. Each exception is listed with its id.
  - **C3, desktop identity:** at 1280 × 800, the bounding boxes of the main containers (`header`, `#waterfall-panel`,
    `#decodes-panel`, `#tx-panel`, the Settings tab list and form) are identical on the branch and on `main`.
  - **C4, touch:** a tap on a decode row opens the sheet and **sends no request**; a tap on the waterfall opens the
    sheet and **sends no request**; Set RX sends exactly one `POST` of the audio offset. Network requests are counted
    in Playwright.
- **Regression:** the existing web and WebApp suites, unchanged and green.

## 4. QA steps

- **P0, the survey (before P1; no phone needed).**
  - Playwright Chromium, profile "Pixel 7", portrait and landscape, against the running daemon. Use the daemon on his
    station (read-only: open pages and windows; **no button that transmits**) or one QA starts on a scratch port.
  - For each page, window and tab: run C1 and C2 as they stand today, and write a list of what cannot be done by touch
    at all.
  - **Committed:** the list and the numbers, as `qa/rr-study/<date>-qa-survey-309.md`, with no callsigns.
  - **Kept in scratch only:** the screenshots, in `_qa-scratch\mobile-309\`.
  - If the survey finds a function that needs a server change, stop and come back to me.
- **(k) review** of this spec: grep §0's FILE:LINE on `origin/main`, and read the survey against M2–M7 (does a
  surveyed failure have no requirement?).
- **P1, after PR #324 merges:**
  - the OpenSpec change (suggested name `mobile-layout`), `tasks.md`, the handoff (no local ASan/UBSan/fuzz), on
    branch `feat/mobile-309` off `origin/main`;
  - new FR numbers; `VERSION` per G9b.
  - **QA may split the Developer's work into two commits:** the main page and touch (M2–M5) first, then the windows
    and pages (M6–M7). There is still one PR.
- **P2:** HK-039 review, the §3 check run once (numbers in the record), an NFR-021 grep, `pre_merge_check.py`. One
  combined PR.

## 5. One check on his phone (reported, not a gate)

After the merge, he opens the page on his Android phone (Chrome) over the LAN, in portrait and in landscape. He reads
the decodes, opens a decode row's sheet and cancels it, sets RX from the waterfall sheet, and opens Settings and
Radio. No transmission is needed; answering a station from the phone is up to him, on air, when he likes.

## 6. Limits, stated in the report

- **Emulation is not his phone.** Chromium's "Pixel 7" profile is close for Android Chrome, but fonts, the address
  bar's height and the on-screen keyboard differ. §5 is where those show.
- **No tablet layout.** A tablet gets the desktop layout (above 600 px), with mouse-sized targets unless it reports
  touch, in which case M4's sheets apply.
- **The 600 px, 500 px, 44 px, 8 px and 20 % values are decision values,** not measured.

## 7. Decisions

- **Scope (Everything), devices (phone portrait + landscape) and his phone (Android + Chrome):** decided by the
  Captain, 2026-11-30.
- **The Architect's calls, open to his veto:**
  - touch acts only through a sheet's buttons, never on a tap of a row or of the waterfall;
  - a sticky QSO bar with Abort at the far right;
  - the TX 1–3 rows shown as information on a phone;
  - the waterfall collapsible, closed by default in landscape;
  - Settings full screen with one column;
  - zoom stays allowed.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| MP1 | P0: the main page scrolls horizontally in portrait today (C1 fails on `index.html`) | 0.90 | C |
| MP2 | P0: at least 10 interactive elements on the main page are under 44 px in portrait today | 0.85 | C |
| MP3 | C3 (desktop identity) holds on the Developer's first commit | 0.65 | C |
| MP4 | P0 finds no function that needs a server change | 0.85 | C |

*Architect. Docs only; `src/`/`native/` diff empty.*
