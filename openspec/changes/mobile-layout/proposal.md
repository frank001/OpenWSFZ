**User-facing:** yes (a phone layout for every page, in portrait and landscape; touch actions through sheets; the desktop layout and the mouse behaviour are unchanged)

## Why

Issue #309. Every page has the viewport tag (`width=device-width, initial-scale=1.0`) but `web/css/app.css` has no `@media` rule (1,482 lines, 194 `var(--…)` uses, 15 custom properties), so a phone shows the desktop layout. Remote access already lets a phone on the LAN reach the daemon. Two things have no touch equivalent today: the waterfall cursors (Ctrl+click RX, Shift+click both, Ctrl+right-click TX; a plain click is deliberately a no-op) and answering a station (a double-click on a decode row, which on a phone is the browser's zoom gesture). A tap on a responder row in caller mode transmits at once (`POST /tx/select-responder`), so on a phone any stray tap there would key the transmitter.

Authority: the Captain, 2026-11-30 ("let's look at gh issue #309"; in the Architect's window: scope **Everything** = watching and operating QSOs, waterfall RX/TX tuning by touch and Settings reworked for a phone; devices **phone portrait and phone landscape**, no tablet; his phone is **Android + Chrome**) and, to QA, "start writing the Openspec", "Don't change desktop behaviour". Spec: Architect `qa/rr-study/2026-11-30-2022-architect-to-qa-spec-309-mobile-layout.md` (`arch/mobile-309`, `3015f3ca`), with QA's (k) review amendments D1 to D5 in `qa/rr-study/2026-11-30-2105-qa-k-review-309.md`.

🔒 **NFR-021:** screenshots of a live page show real callsigns: they stay in `D:\Projects\claude\_qa-scratch\mobile-309\` and are never committed; committed survey data is element ids, sizes and counts only; tests use `Q`-prefix calls only.

## What Changes

- **Frontend only (`web/`).** No daemon, API or WebSocket change; if the survey finds a function that needs one, the work stops and goes back to the Architect.
- **Two phone layouts:** portrait (`max-width: 600px`) and landscape (`max-height: 500px`, landscape, **and a coarse pointer**: QA amendment D1). Above them the desktop layout, unchanged.
- **Main page, portrait:** one column; a compact header; a collapsible waterfall (state kept in `localStorage` in try/catch); the decode list fills the middle and scrolls on its own; a collapsible transcript, closed by default; a **sticky QSO bar** (state and partner on one line; Enable TX, Call CQ, Resend last and Abort, Abort rightmost and visually distinct). The TX 1 to 3 rows move into the transcript section as information.
- **Main page, landscape:** two columns (decode list about 60 %, the QSO block on the right); the waterfall collapsible and closed by default.
- **Touch actions through sheets:** a tap on a decode row opens a bottom sheet with the row's text and only the actions that row has today (Answer, Select, Cancel); a tap on the waterfall opens a sheet with the tapped audio frequency and Set RX, Set TX, Set both, Cancel (same functions as the desktop modifiers, honouring Hold TX Freq); a drag does nothing; only a sheet button acts. The desktop double-click and the responder click are unchanged.
- **The #314 hold on touch:** during a QSO, new decode rows are held while a finger is down on the list or a row sheet is open.
- **Windows:** Settings, Radio, the log-QSO dialog and the filter popup open full screen on a phone; Settings is reworked to one column; tab rows scroll horizontally; sticky bottom bars; Radio sliders full width.
- **Logs and login:** wrapping and stacking; login centred and full width.
- **Colours** only through new custom properties (so #308 can edit them).
- `VERSION` bumped (G9b); `REQUIREMENTS.md` FR-127 to FR-129 (to be re-checked against #324's numbers) and a changelog row.

## Out of scope

A tablet layout (above 600 px a tablet gets the desktop layout, with the sheets only if it reports touch); any change to desktop layout or mouse behaviour; the palette editor (#308); zoom is NOT disabled; the daemon, API and WebSocket; `native/` and the decoder.

## Added 2026-12-04: every screen shows every action (design D8)

The Captain, using phone and desktop together: *"I switched decoding off on the phone, but the desktop has still a green DECODING button."* and *"yes, the daemon tells every screen, include it in #309. it should also apply to all other actions"*. This replaces "frontend only / no daemon change" above for this one requirement: the daemon and the WebSocket change.

## Era

Not a decoder change.
