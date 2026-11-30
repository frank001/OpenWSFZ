## 1. Tests first (Developer; unit tests only; fake clock and fake decodes; `Q`-prefix calls only, NFR-021; no sleeps or fixed delays, TESTING_STRATEGY §11; test names `FR-nnn: Tx ...` with the colon right after the ID, Gate G3 reads nothing else)

- [ ] 1.1 T1 auto re-send: a completion with `QAB1`, then a batch `OURS QAB1 R-09` 60 s later, TX enabled: one transmission `QAB1 OURS RR73`; no `QsoComplete`, no `qsoReview`, no ADIF append; one `qsoResent`; one log line.
- [ ] 1.2 T2 auto limits: the same repeat at 2 min 10 s; with TX disabled; a fourth repeat within the linger; on another band: no transmission in each case.
- [ ] 1.3 T3 engage on a recent, logged partner: `engage-decode` `OURS QAB1 R-09` 40 s after completion with a record logged: transmission as today, no `qsoReview`, no ADIF, `qsoResent`.
- [ ] 1.4 T3b (QA amendment C3) engage on a recent partner with NO record logged: the completion publishes `qsoReview` (or writes ADIF when confirmation is off) as today.
- [ ] 1.5 T4 engage on an old partner: the same 11 minutes after the logged time: today's behaviour exactly.
- [ ] 1.6 T5 save guard: `log-qso` for `QAB1` on 20 m; again 3 min later; again with `confirmDuplicate`; `QAB1` on 40 m; `QAB1` 11 min later: 200; 409 `duplicate` with `loggedAtUtc`, nothing written; 200 written with one line; 200; 200.
- [ ] 1.7 T5b (C2) the save before the completion: `log-qso` for `QAB1`, then the QSO completes 8 s later, then `engage-decode` 30 s after: one register entry holding both times; no dialog and no ADIF on the engage.
- [ ] 1.8 T5c (C1) prefix forms: `DL/QAB1` logged, then a save for `DL/QXY2` on the same band: not a duplicate; a trailing `/P` on the same call IS the same station.
- [ ] 1.9 T6 direct-write backstop: confirmation off, a forced second completion within 10 minutes: no second ADIF record, one log line.
- [ ] 1.10 T7 resend-last timing: armed at 0.2 s into an own slot fires in this slot from its start; armed at 3 s fires at the next own slot's start; no clip skipped in either case.
- [ ] 1.11 T8 resend-last guards: TX disabled `409 tx-disabled`; keyed `409 transmitting`; nothing sent `409 nothing-to-resend`; abort after arming: nothing fires.
- [ ] 1.12 T9 resend in Wait*: `WaitReport` with last message `OURS QAB1 -09`: one retransmission, counted as one retry; T9b (C4) exactly ONE transmission in that slot (the automatic retry for it is skipped, never both).
- [ ] 1.13 T10 JS hold: state not Idle, pointer over the list, 3 batches: held with badge "n new", inserted in order on leave; the 15 s cap; the QSO returning to Idle releases; nothing held in Idle; nothing held on a touch device.
- [ ] 1.14 T11 JS transcript: `qsoResent` for the current partner appends one `event` line and no `partner-change` line.
- [ ] 1.15 T12 regression: the existing answerer, caller, router, engage-decode, log-qso, qso-log-dialog and web suites unchanged and green (state each "Passed: N").

## 2. Implementation (Developer)

- [ ] 2.1 `RecentQsoRegister` singleton (full-call key per C1; order-independent logged/completed per C2; injectable clock; 10-minute and 2-minute windows; the 3-re-send counter), written by the answerer's completion paths, the caller's completion and `log-qso` / the direct ADIF writes.
- [ ] 2.2 The answerer's batch handler: the automatic re-send (A2) through `TransmitAsync`, no state change, the log line and `qsoResent`; the engage path's suppression of the dialog and ADIF only when the register shows `loggedAt` (C3).
- [ ] 2.3 `log-qso`: `confirmDuplicate`, the 409 `duplicate` with `loggedAtUtc`, the confirmed-duplicate line; the direct-write skip.
- [ ] 2.4 `POST /api/v1/tx/resend-last` in both services and the router; arming at an own-slot start, the 0.5 s rule, the Wait* replacement of the automatic retry (C4), abort cancels it.
- [ ] 2.5 Web: the Resend last button and the STATE line (partner and step), the dialog's Save anyway on the 409, the decode-list hold and badge, the transcript event on `qsoResent`; the new WS event in the page's event handling.
- [ ] 2.6 Docs: `REQUIREMENTS.md` FR-123 (register and automatic re-send), FR-124 (save guard), FR-125 (resend-last and controls), FR-126 (decode list hold and transcript) and a changelog row; `VERSION`; the traceability anchors; the operator guide only if it documents the QSO block.
- [ ] 2.7 No `native/` change and no shim bump.

## 3. Verification

- [ ] 3.1 Full unfiltered `dotnet test OpenWSFZ.slnx`; `node --test web/js/*.test.js`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck over all test assemblies.
- [ ] 3.2 QA: HK-039 review record before any acceptance run; an NFR-021 grep of the whole diff and of the tests (only `Q`-prefix calls).
- [ ] 3.3 QA: `python tools/pre_merge_check.py` from a clean checkout of the exact commit before any push (HK-006); the macOS result from the CI.
- [ ] 3.4 QA, on the Captain's go and with an antenna: the one passive live check (spec §5): when a partner repeats his report after RR73 the daemon re-sends RR73 by itself and no second dialog opens; if no partner repeats within a week of normal operating, nothing is run and the unit tests stand.
