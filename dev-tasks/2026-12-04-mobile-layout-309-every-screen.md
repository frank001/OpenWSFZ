# Developer task: #309, every open screen shows every action (FR-130)

**Date:** 2026-12-04
**Prepared by:** QA
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-12-04: *"I switched decoding off on the phone, but the desktop has still a green DECODING button."*, then *"yes, the daemon tells every screen, include it in #309. it should also apply to all other actions"*. This is his HK-011 approval for the `src/` change.
**Branch:** your own branch off local `feat/mobile-309` (this task's commit). **Do not push, open a PR or merge.**
**HK-011:** `src/OpenWSFZ.Web`, `src/OpenWSFZ.Daemon` as needed, and `web/`. No `native/`, no decoder. **Do NOT run ASan/UBSan/fuzz locally.**
**Tests:** unit and web tests, QA's review. No replay.
🔒 **NFR-021:** tests use `Q`-prefix calls only.
🔴 A station daemon with the radio connected runs on port 8080 and **can transmit**. Do not use it for testing; use your own backend on another port. Do not stop it.

## Read first

`openspec/changes/mobile-layout/specs/mobile-layout/spec.md`, the last requirement; `design.md` **D8** (the cause, with file:line, and a proposed shape you may better).

## Build

1. Every change a screen can make in the daemon reaches every connected page over the WebSocket. **Audit every `MapPost` in `WebApp.cs` and `RigEndpoints.cs` yourself** and put the table in your hand-back: endpoint, what it changes, how another page learns of it (already sent, new, or "not a shared state" with the reason). Include the paths the daemon changes by itself that the same pages show, where they cost nothing extra.
2. The notice carries **no configuration content** (the configuration holds a passphrase).
3. A save that only moves `cat.lastPolledFrequencyMHz` sends no notice.
4. The page re-reads and applies, including the decode button (`status`). A re-read must not change a focused control, reload an open Settings window, or loop (a re-read that saves). The page that made the change gets the notice too: applying it twice must be harmless, and a late re-read must not undo a newer state.
5. Resend last: the "armed for hh:mm:ssZ" state and its cancel show on every page. A log-QSO dialog open for a QSO logged elsewhere closes; closing or cancelling locally sends nothing.
6. `REQUIREMENTS.md`: **FR-130** and a revision row. (FR-127 and FR-128 are also used on the unpushed #327 branch; whichever lands second renumbers, not your concern now.) `VERSION` stays 1.7 unless Gate G9 says otherwise.

## Tests

- Web tests with **two WebSocket clients**: for decode stop and start, tx enable, tx disable, abort, config save, frequencies, prop-modes and caller-partner-select, the second client receives the notice (and `status` where decoding changed).
- A bookkeeping-only save sends none; a saved passphrase appears in no frame.
- JS unit tests for whatever pure mapping or guard you add; name tests `FR-130: ...`.
- Quote each project's "Passed: N" with the command; `node --test web/js/*.test.js`; TraceabilityCheck; `openspec validate --all --strict`; G9a/G9b.
- Show once, by hand or script on your own backend, two pages open: stop decoding in one, the other shows "Start decoding" without a reload; enable TX in one, the other shows it.

## Report back

Commit SHAs, the endpoint table, test counts, and anything you could not follow, with the reason. Report the moment your checks are green.
