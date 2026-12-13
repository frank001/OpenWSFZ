# QA code review (HK-039): #313 + #314, the QSO repeat handling and controls, Developer commit `896a1625`

Reviewed-commit: 896a162580a31ed1df1b9d20f6c1bbcfed4d901b
Verdict: APPROVED (notes only, no required change)

**Base:** `504f37e3` (QA's change and task). **Branch:** `feat/qso-repeat-313-314-dev` (dev worktree), 29 files, +1754/-34, no `native/` diff, `VERSION` 1.5 to 1.6.

## What I read

`RecentQsoRegister.cs` in full; `ResendScheduler.cs` in full; the diffs of `QsoAnswererService.cs` (the automatic re-send, the completion guard, `ResendLastAsync`, `FireResendAsync`, `RetryOrAbortAsync`), `QsoCallerService.cs`, `QsoControllerRouter.cs` and `WebApp.cs` (`resend-last`, the `log-qso` duplicate guard); the page files by their size and tests, not line by line (the Developer's tests cover the pure logic; the browser is QA's live check).

## Checked against the change

- **C1:** `KeyCall` upper-cases and removes only a TRAILING `/QRP`, `/MM`, `/AM`, `/P`, `/M` (longest first, so `/MM` is not read as `/M`); `DL/QAB1` stays whole. The engage path's own-call normalisation is untouched.
- **C2:** `RecordCompletion` keeps an existing `LoggedAt` and restarts the re-send count; `RecordLogged` creates the entry when none exists and keeps `CompletedAt`; an entry lives while either time is within 10 minutes; the 10-minute duplicate window reads `LoggedAt`, the 2-minute linger reads `CompletedAt`; the clock is injectable. `TryTakeAutoResend` makes the eligibility check and the count one atomic step under the lock.
- **A2:** `TryAutoResendAsync` runs only in Idle after the jump-in and pending-target blocks, requires an own-call destination, `R±NN` or `RRR`, a register entry whose last message was RR73, and does not consume a re-send it could not key (past the last-start limit); it transmits `entry.LastText` on the stored TX frequency through `TransmitAsync` (interlock, watchdog, last-start rule), with no `QsoComplete`, no dialog, no ADIF, one log line and `qsoResent`. A repeated RR73 is not answered.
- **C3:** the completion paths suppress the dialog and the write only when `RecentlyLoggedAt` is set; otherwise today's code runs. The caller has the same guard for its direct write.
- **A4:** `log-qso` answers 409 `duplicate` with `loggedAtUtc` and writes nothing without `confirmDuplicate`, logs one line when confirmed, and calls `RecordLogged` for every saved record.
- **B1 / C4:** `ResendScheduler` arms the next own slot (on time under 0.5 s into an own slot, otherwise the next own slot), abort cancels it, a replaced arm cancels the old one, and `OccupiesSlot` makes `RetryOrAbortAsync` skip the automatic retry of an occupied slot, so one transmission goes out; the router sends an Idle request to the answerer and a Wait* request to the active service. Guards: `tx-disabled`, `transmitting` (keyed or a Tx* state), `nothing-to-resend`.
- The Developer checked by mutation that the tests fail when the C4 occupancy check or the logged-suppression is disabled; those are the two behaviours that matter most.
- **NFR-021:** the new files hold only `Q`-prefix calls (`QAB1`, `QXY2`, `Q1TST`, `Q1OFZ`, `DL/QAB1`, `DL/QXY2`); QA's grep of the whole diff follows in the commit that carries this record.

## Notes (accepted)

1. **0.2 s.** An own-slot resend armed under 0.5 s in fires at once and `TransmitAsync`'s existing late-start alignment skips that 0.2 s of the clip (about 1.6 % of the frame); "no clip skipped" holds for the waiting case, which is the one the control exists for. Accepted as built.
2. **A resend at slot start precedes the decode of the partner's slot by about 1.8 s.** If the partner did reply in the slot just ended, the old message goes out at 0 s and the state machine's proper next message, decoded later, finds the own window taken: that QSO loses one cycle. This is inherent in "at the start of the slot, never late", it can only happen in a Wait* state with a reply in flight, and the operator chose the control for the late case. Not worth a change.
3. **Retry boundary.** `RetryOrAbortAsync` increments the counter before it checks whether a resend occupies the slot, so with a resend already counted and the count at `tx.retryCount` the QSO aborts one slot early. It only matters at the very limit (default 30) after a manual resend; the fix is to test the occupancy before the increment, on the next touch of that function.
4. After a caller-completed QSO a repeated report is answered only while the answerer is the active role (the role reverts to Answerer at completion, as the log shows), as the spec says.
5. The "armed for" text clears by the page clock; the status endpoint does not carry it. Fine for a button label.
6. The browser behaviour (hover hold, the dialog's Save anyway) has pure-logic tests and served-page tests only; the one live check is QA's, on the Captain's go.

QA's own run: a clean `pre_merge_check` on the exact merged commit follows; its result is on the board.
