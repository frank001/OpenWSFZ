**User-facing:** yes (a repeated report after RR73 is answered by the daemon with no dialog and no second ADIF record; a duplicate save is refused with a "Save anyway" choice; a Resend button; the decode list holds still while the pointer is over it during a QSO)

## Why

Issues #313 and #314. On 2026-11-28 a partner repeated his R-report after our RR73. The daemon log shows what followed: the Captain double-clicked the repeated row three times (`POST /api/v1/tx/engage-decode`), each transmission started 4473, 6529 and 3250 ms into his own slot with 3973, 6029 and 2750 ms of the FT8 clip skipped (the log's own `late start` lines), and each re-completion raised a log dialog (the ADIF file has one record because he cancelled the others). The save endpoint has no duplicate check. The decode list prepends a row every cycle, so every row moves under the pointer.

Authority: the Captain, 2026-11-30 ("let's proceed with gh issue #313", "let's include gh issue #314. this is related") and his three decisions in the Architect's window: **D1** an automatic RR73 re-send to a just-completed partner who repeats his report; **D2** the same call + band (+ mode) within 10 minutes counts as already logged; **D3** the decode list holds while the pointer is over it, "that hold while point only applies during a qso". Spec: Architect `qa/rr-study/2026-11-30-1938-architect-to-qa-spec-313-314-qso-repeat-and-controls.md` (`arch/qso-repeat-313-314`, `e86a7f6d`), with QA's (k) review amendments C1 to C5 in `qa/rr-study/2026-11-30-2040-qa-k-review-313-314.md`.

🔒 **NFR-021:** tests and examples use `Q`-prefix calls only.

## What Changes

- **A recent-completion register** (in memory, a daemon singleton shared by caller and answerer): one entry per `(partner call, band, mode)` with the completion time, our last message, our TX frequency and the time a record was logged.
- **Automatic RR73 re-send (D1):** with `tx.autoAnswer` on, when a just-completed partner (RR73 last sent, completed at most 2 minutes ago, fewer than 3 re-sends) repeats `OURS PARTNER R±NN` or `RRR`, the answerer sends `PARTNER OURS RR73` through the normal transmit path, with no `QsoComplete`, no dialog and no ADIF record; a `qsoResent` event.
- **Engage on a just-completed partner:** the double-click still transmits as today; when the register says the partner was already logged it raises no dialog and writes no ADIF.
- **Save guard (D2):** `POST /api/v1/tx/log-qso` answers 409 `duplicate` for a same call + band + mode within 10 minutes unless `confirmDuplicate` is true; the dialog offers "Save anyway".
- **Resend last (#314):** `POST /api/v1/tx/resend-last` arms the last transmitted message for the START of the next own slot, never late; a Resend button in the QSO block shows the message.
- **Decode list hold (D3):** while a QSO is in progress and the pointer is over the decode list, new rows are held (badge "n new") and inserted on pointer leave, after 15 s, or when the QSO returns to Idle.
- **Transcript:** a `qsoResent` appends one event line and no partner-change separator.
- `VERSION` bumped (G9b); `REQUIREMENTS.md` FR-123 to FR-126 and a changelog row.

## Out of scope

A Retry button (the daemon retries by itself); clickable TX 1 to 3 rows and choosing the next message by hand (a state-machine change); an automatic reply to a repeated RR73; persisting the register across a daemon restart; any change to the QSO state machine's normal steps, the retry count, the watchdog, the validator, the abort semantics, D-CALLER-021 for ordinary engages or #259's last-start rule; the decoder (no `native/` change, no shim bump); the mobile layout (#309).

## Era

Not a decoder change.
