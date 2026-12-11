# QA code review: start disarmed (#354, FR-159) and the rig set/poll race (#353)

`feat/start-disarmed-354`, reviewed 2026-12-11 20:29Z, full diff against `qa/sprint-354` (12 files, +341 / -19). Task:
`dev-tasks/2026-12-11-start-disarmed-354.md`.

Reviewed-commit: 8627b297c0bcaa7c8b70c002ac4be07bb1d0c6ca
Reviewed-commit: b2773fe588cdb7323230aa1208d0db596b1e6748

Verdict: APPROVED. No required changes; three notes below.

## #354, every daemon starts disarmed

- `StartDisarm.ApplyAsync` (`src/OpenWSFZ.Daemon/StartDisarm.cs`) saves `tx.autoAnswer = false` only when the store holds `true`;
  it writes and logs nothing otherwise. One place for all roles, called once from `Program.cs:1110`.
- Ordering verified by reading `Program.cs` on the branch: the only `app.StartAsync()` / `app.RunAsync()` are at `:1136` and `:1144`,
  after the call, and the hosted QSO services (`:883-885`) start with them. A running daemon is untouched (config POST, TX button,
  click-to-answer, call CQ as before).
- A failed save logs a warning and forces `false` in memory through `IConfigStore.ForceCurrentInMemory` (default interface
  method, no-op; `JsonConfigStore` and the Web `InMemoryConfigStore` implement it). A failed write cannot leave the run armed.
- UI/doc text: Developer found none claiming auto-answer survives a restart. FR-159 and revision row 2.01 added; FR-076 untouched.
- Tests (7): real `JsonConfigStore` on a temp file, a second store on the same file as the restart, `ObservedDecodeChannel` so the
  batch is known to be processed; stored true, stored false (file bytes and `OnSaved` count), no tx section, answerer, caller,
  the arming control, and a throwing store. They assert the right things.

## #353, a rig set during a poll

- A set bumps `_setSequence` when it starts and again when it publishes; the poll records it before its first read and, under
  `_publishGate`, discards its reading if it moved. Compare-then-publish is atomic against a set's publish. The double bump covers
  a poll that starts after a set has begun but before it publishes.
- A discarded poll skips `PollWindowAsync` as well (it would cache a range conversion keyed on a possibly stale mode); accepted.
- Test deviation accepted: parking a read inside the connection lock cannot reproduce the race (the set blocks, then FIFO ordering
  lets the poll publish first). The Developer added a no-op `protected virtual BeforePollPublishAsync` seam, like
  `PollDelayAsync`, and showed that the test fails with the guard disabled. The radio-side control (a change at the radio is still
  logged once, source rig) is the second test.
- Developer's suite: full unfiltered `dotnet test OpenWSFZ.slnx`, 0 failed in every assembly (Daemon 1259, Web 565, Ft8 718, ...).

## Notes (not required)

1. The `Program.cs` wiring itself has no test; a unit test cannot start the host. Covered by reading, above, and by a live look
   after the merge (set `tx.autoAnswer` true in a scratch config, start a scratch daemon, read it back).
2. `EmitRigIfChanged` now runs inside `_publishGate` in the poll and the set paths. It only publishes to the event bus and the
   monitor is re-entrant, so no deadlock is expected; the lock is short.
3. A set that fails after its first `NoteRigSet` leaves one extra bump: at worst one poll is discarded. Harmless.

## Not yet done

`pre_merge_check` once, then ask the Captain for the push and PR go. No replay (nothing decoder-side changes).
