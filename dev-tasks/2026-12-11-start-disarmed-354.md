# Developer task: every daemon start is disarmed (#354) and the rig set/poll race (#353)

**From:** QA, 2026-12-11. **Authorised by:** the Captain (#354 "option A", then #353 "option A", 2026-12-11).

## Branch

`feat/start-disarmed-354`, from `qa/sprint-354` (local; `main` `ae73e226` plus this file). Commit locally. Do not push. One combined
PR; QA opens it. More items may be added to this sprint; QA will say so.

## The fault

Answering a CQ (`QsoAnswererService.AnswerCqAsync`, `:412-418`) and calling CQ (`QsoControllerRouter`, `:349-352`) save
`tx.autoAnswer = true` to the config. Only a clean return to Idle clears it (`SafeAbortToIdleAsync`, `:2096`; the caller's disarm,
`:1714`; the router, `:258`). A daemon stop or crash mid-QSO skips that, nothing clears it at the next start, and the answerer's idle
scan (`:928`) then answers the first CQ it decodes with nobody at the station. The Hound engagement already avoids this by never
saving the flag (`QsoHoundService.cs:301`); the two older roles do not.

## The decision (Captain): option A

**Start every daemon disarmed.** The consequence he accepted: auto-answer switched on with the TX button no longer survives a
restart; the operator arms it again by hand. No second persisted flag (that was option B, not chosen).

## What to build

1. At daemon start, **before any QSO service can scan a batch**, if the loaded config has `tx.autoAnswer == true`, save it as
   `false`, and write one Information line saying so (no callsign, no value other than the flag; NFR-021). One place, not one per
   role. Choose where (Program.cs after the store loads, or a start-of-host step) and say why in the hand-back.
2. Only at start. A running daemon must still accept `POST /api/v1/config` with `tx.autoAnswer: true`, the TX button, click-to-answer
   and call-CQ exactly as today (FR-074 overlay is unchanged).
3. If the save fails, the in-memory value must still be `false` for this run (log a warning); never start armed because a write failed.
4. Look for any UI text, tooltip, help page or doc that says auto-answer is remembered across restarts, and correct it. Say what you
   found, or that you found none.
5. `REQUIREMENTS.md`: add one FR (next free number) for the start-disarmed rule and a revision-table row. Note it under FR-076's
   neighbours only if that reads naturally; do not change FR-076 itself.
6. The Hound comment at `QsoHoundService.cs:301` stays true; leave the Hound code alone.

## Tests

Real `JsonConfigStore` on a temp file, real services, a scripted decode batch; no bare delays, wait with `OpenWSFZ.TestSupport.Poll.*`.

- Config file holds `tx.autoAnswer: true`; start; the stored and in-memory value are `false`; a CQ batch then produces **no**
  engagement and no transmission (assert the positive condition that the batch was processed, not an empty queue; use
  `ObservedDecodeChannel`, TESTING_STRATEGY section 11).
- Config file holds `false`: nothing is saved (no write; compare file bytes or write count), no log line.
- After start, a config POST with `tx.autoAnswer: true` arms it and the next CQ batch engages (the control for the first test).
- Save failure (store that throws on save): the in-memory value is `false`, a warning is logged, no engagement.
- Answerer and caller both: one test each that a stored `true` does not engage at start.

## Part 2: #353, a rig set during a poll must not be overwritten by the poll's older reading

Read GitHub #353 first. Code at `main` `ae73e226`, `src/OpenWSFZ.Daemon/Cat/CatPollingService.RigControl.cs`: `PollRigAsync` (`:149`)
reads mode (`:156`), power (`:160-164`) and watts (`:167-171`), each under its own lock acquisition, then `SetReading` (`:174`) and
`LogObservedChange` (`:175`). `SetPowerWattsAsync` (`:242`, read-back published at `:291`) and `SetModeAsync` (`:308`, `:340`) can run
between those reads, so the poll publishes what it read before the set and logs a false `rig change observed`, then a second one
back on the next poll.

1. A set bumps a sequence number (any cheap, thread-safe form, `Interlocked`). `PollRigAsync` records it before its first read and,
   before publishing, compares: if it changed, **discard the poll's reading and its change-log step** (no `SetReading`, no
   `LogObservedChange`, no `EmitRigIfChanged` from stale data); the next poll reads afresh. Decide whether the later extra-controls
   step (`PollWindowAsync`) still runs and say why in the hand-back.
2. A poll with no set in between behaves exactly as today, including the change log for a change **made at the radio** (source rig).
3. No other change to rig control. Do not touch the set paths' own logging (one line per set).

### Tests (`RigControlTests.cs`, rig harness manual mode: `manualPolls: true`, `WaitFirstPollAsync`, `StepAsync`)

- A set runs between the poll's reads (park the poll's mode read or power read, run the set, release): no `rig change observed` line,
  the published reading holds the **set** value, and the next poll logs nothing.
- Control: a change made at the radio between polls is still logged once (source rig). This proves the guard does not hide real changes.
- Wait on positive conditions, never a delay.

## Rules

- **Do NOT run ASan/UBSan/fuzz locally.** No bare delays in committed tests.
- `Q`-prefix calls only; no radio maker or model name.
- Do not start the station daemon or touch its config directory or any serial or audio device. Tests use temp config files only.
- No `native/` change in either part, so no shim bump. Bump `VERSION` (1.14 to 1.15) and commit before `check_version_bump.py` reads it.

## Acceptance

The tests above green and the full unfiltered suite green. No replay (nothing decoder-side changes).

## Hand-back

To the QA session: commit SHAs, test counts, where the disarm lives and why, what UI/doc text you changed, and whether `PollWindowAsync` still runs after a discarded poll, anything done
differently.
