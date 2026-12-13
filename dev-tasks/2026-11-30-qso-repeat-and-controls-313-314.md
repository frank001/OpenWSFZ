# Developer task: #313 + #314, an automatic RR73 re-send after a repeated report, the save guard, Resend last, and a decode list that holds still

**Date:** 2026-11-30
**Prepared by:** QA, from the Architect's spec (`qa/rr-study/2026-11-30-1938-architect-to-qa-spec-313-314-qso-repeat-and-controls.md`) and QA's (k) review (`qa/rr-study/2026-11-30-2040-qa-k-review-313-314.md`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-30 ("let's proceed with gh issue #313", "let's include gh issue #314. this is related"; D1, D2, D3 decided by him in the Architect's window; QA told "start with 2").
**Branch:** `feat/qso-repeat-313-314` (QA's branch, off `main` `b3a22f2f`; it carries the Architect's spec, the OpenSpec change `qso-repeat-and-controls` and this task). Work on your own branch from it and hand back the commit(s).
**HK-011:** `src/` and `web/` change, a separate Developer session. **Do not push, open a PR or merge**; QA pushes, once per sprint. **Do NOT run ASan/UBSan/fuzz locally** (there is no `native/` part).
**Test requirement (the Captain's rule, 2026-11-24):** unit tests and QA's review; no replay. The one live check is QA's, on the Captain's go.
🔒 **NFR-021: tests use `Q`-prefix calls only**; never a real call in a test, fixture, comment or commit message.
🔴 **Test names: `FR-nnn: Tx ...` with the colon right after the ID** (Gate G3 reads nothing else). FR numbers: FR-123 register and automatic re-send, FR-124 save guard, FR-125 resend-last and controls, FR-126 decode list hold and transcript.
🔴 **Report back the moment you are done and your checks are green** (the Captain's instruction): the hand-back message straight away, no batching or polishing; if you are stuck on anything in `design.md`, tell QA at once.

---

## 0. Read first, in this order

1. `openspec/changes/qso-repeat-and-controls/proposal.md`, `design.md` (QA's amendments **C1 to C5 bind you**; the 2026-11-28 log timeline), `specs/qso-repeat-and-controls/spec.md`, `tasks.md` (tests 1.1 to 1.15, implementation 2.1 to 2.7).
2. The Architect's spec, §0.2 (the code you change), §1 (A1 to A5, B1 to B3), §2 (T1 to T12). Where `design.md` and the spec differ, **`design.md` wins**.
3. The code: `QsoAnswererService.cs` (the batch handler, `HandleIdleAsync` and the jump-in at ~711-756, the completion paths ~1104-1136 and ~1545-1612, the retry at ~1613-1627, abort at ~296-310), `QsoCallerService.cs` (~1243-1267), `WebApp.cs` (`engage-decode` ~1577-1793, `tx/enable` ~1409, `tx/log-qso` ~1911-1973), `AdifLogWriter.cs` (`AppendQsoAsync`, `DeriveBand`), `web/js/main.js` (decode list ~899-989, transcript ~305-310).

## 1. What costs most if missed

- **C1, the register key is the FULL call** (upper-cased, only a trailing `/P`, `/M`, `/MM`, `/AM` or `/QRP` removed). Do NOT reuse the engage path's `Split('/')[0]` for the partner: `DL/QAB1` and `DL/QXY2` would collapse into `DL` and the save guard would refuse a legitimate QSO (test 1.8).
- **C2, either order.** The log shows the save arrived 7.3 s BEFORE the completion (the caller publishes the dialog before it sends RR73). `log-qso` creates the register entry if none exists; a completion keeps an existing logged time. The duplicate window runs from `loggedAt`, the re-send linger from `completedAt` (test 1.7).
- **C3, an unlogged QSO stays loggable.** The double-click re-engage suppresses the dialog and the ADIF write ONLY when the register shows `loggedAt`; with none it behaves exactly as today (test 1.4). The automatic re-send never raises a dialog.
- **C4, one transmission per slot.** An armed Resend last in a `Wait*` state REPLACES the automatic retry of that slot (counts as one retry); never two transmissions (test 1.12). After a completion it is the RR73/73 again with `qsoResent`.
- **The automatic re-send is an ordinary transmission:** through `TransmitAsync` (interlock via `KeyDownAsync`, watchdog, #259's last-start rule), no `QsoComplete`, no state change, no new partner, the answerer stays Idle. A repeated RR73 is NOT answered.
- **Resend last is on time or not at all:** armed 0.5 s or more into an own slot it waits for the next own slot; no clip is skipped (test 1.10). Abort cancels it, like a jump-in.
- **The decode-list hold is page logic only**, only while the QSO state is not Idle, with the pointer over the list, 15 s cap, nothing on touch devices; the double-click handler and the row content are unchanged.
- `VERSION` bump as G9b requires; `REQUIREMENTS.md` FR-123 to FR-126 and a changelog row; commit before running G9a/G9b.

## 2. Tests

`tasks.md` 1.1 to 1.15 (T1 to T12 plus T3b, T5b, T5c, T9b). Fake clock for every time rule (2 min, 10 min, 0.5 s, 15 s): no sleeps, no fixed delays; park a delay on a gate or poll on a positive condition (`OpenWSFZ.TestSupport.Poll.*`, TESTING_STRATEGY §11). Run each test project separately and quote each "Passed: N" with the exact command lines, plus `node --test web/js/*.test.js`, `TraceabilityCheck` over all test assemblies with the debt file, and `check_test_delay_sync.py`.

## 3. Out of scope

A Retry button; clickable TX 1 to 3 rows; an automatic reply to a repeated RR73; persisting the register; any change to the QSO state machine's normal steps, the retry count, the watchdog, the validator, the abort semantics, D-CALLER-021 for ordinary engages or #259's last-start rule; the decoder and `native/`; the mobile layout; **do not edit `qa/` or `openspec/changes/qso-repeat-and-controls/` except ticking `tasks.md` boxes**.

## 4. Report back

The commit SHA(s); per-project "Passed: N" with the exact commands; the node and TraceabilityCheck results; the VERSION proposal and the G9a/G9b result; anything in `design.md` you could not follow, with the reason. Stop and tell QA if a test outside your new ones changes.
