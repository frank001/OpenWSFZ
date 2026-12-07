# QA code review: #343, #345 and Hound mode (#225 phase 3)

`feat/rtty-multiplier-343`, reviewed 2026-12-07 16:09Z, full diff against `qa/sprint-343-345`.

Reviewed-commit: 33177f8f596013f779351bbeefd34dbf2c6d30a6
Reviewed-commit: 169a9de1d459715dc98951bb089f6894096236b0
Reviewed-commit: 1e8fa960fc38c530ab25615b18968253866055dd
Reviewed-commit: a924f8dfe794a445378217f87600c8e0f7ed7549

Verdict: CHANGES REQUIRED (one item, in Hound mode). #343 and #345 are accepted.

## Addendum: R1 closed

Reviewed-commit: 0ef07dac1ce68a1d15b4c59fed5d2f681bbd6166
Reviewed-commit: 96140d692904cfd301a29ab9b3f83da799ae962c

Verdict: APPROVED.

The engagement no longer saves `tx.autoAnswer`; `SessionArmed` (default `false`, so the other roles are unchanged) feeds
every TX status response, the Hound's events and the external-reporting `TxEnabled`. `Start` is now synchronous and takes
the abort count from after the router's own abort, which also narrows the window in which an operator abort could be
lost. The test asserts that no save carries `true`. Developer's suite: 2,983 passed, 0 failed, 3 skipped.

## Gate and browser look (2026-12-07)

- `pre_merge_check` on a clean checkout of `945f002f`: **PASS WITH WARNINGS**, no gate failed. Windows and WSL Debian suites
  passed. The two warnings are this machine's known gaps: the macOS library cannot be rebuilt here, and no AOT toolchain.
- Isolated test daemon (own config, port 8199, no audio device, no CAT), desktop and phone layouts: the switch, the ALC
  text, Call CQ disabled, and a refused pick with its reason (offset 700 Hz) behave as specified. Decode rows were fed to
  the page by the test script. **No engagement was started, so the calling and reporting display was not seen.**
- Nit, no change asked: the phone layout's text says "Double-click"; there the gesture is tap, then "Call this Fox".
- Seen in passing, older than this sprint: `GET /api/v1/status` reports the default audio offsets (1500 Hz), not the
  saved ones. The page takes them from the WebSocket, which is correct.

## Required

**R1. A Hound engagement leaves `tx.autoAnswer = true` on disk while it runs.** `QsoHoundService.Start` saves it
(`a924f8df`); only `EndAsync` clears it, and nothing clears it at daemon start. If the daemon stops or crashes during an
engagement, it restarts with Hound mode off (FR-154), the answerer active and auto-answer armed, and
`QsoAnswererService` then answers the first CQ it decodes (its `if (!tx.AutoAnswer) return` guard in `HandleIdleAsync`).
That is a transmission nobody asked for. The Hound never reads the flag.

- Wanted: a Hound engagement never writes `tx.autoAnswer = true`. The TX status (events and `GET`) still reports armed
  while an engagement runs, so the TX button and the page after a reload stay truthful.
- Test: start an engagement and assert that no save with `AutoAnswer = true` happened, and that the status reports armed.
- Spec: scenario added to FR-158 ("Daemon stops during an engagement").

The same window exists today for a normal click-to-answer (`AnswerCqAsync` saves the flag). That is older than this
sprint and is **not** to be changed here.

## Checked and accepted

- **Transmit path (D8-1):** same `IPttController`, event bus and ADIF writer; late-start alignment and slot clamp as the
  other roles; `KeyUpAsync` in `finally`; abort checked before audio is loaded.
- **Never keys without an engagement; never in the Fox's period; no `73`.** Limits 4 and 3; the last period is heard.
- **Router:** switch not persisted; calling CQ, external replies, answer-CQ and Resend refused; switching on aborts both
  other roles (the answerer's abort also clears armed targets); a refused pick leaves a running engagement alone.
- **Matching:** both halves, `<...>`, another Fox's call rejected, compound Fox by base call.
- **#343:** the 65 entries match the archive table; unassigned values rejected before `unpack28`; length check uses the
  real entry length; the test list is independent of both product tables.
- **#345:** manual polls; the cause was shown by a temporary delay (Developer's hand-back).
- **Page:** every decode row already takes the double-click, so a 0.1 row can start an engagement.

## Notes, no change asked

- The TX button's "disable" does not stop a running engagement, as with the other roles. **Abort TX** or unticking
  Hound mode does.
- The calling offset is taken at the pick; moving it needs a new double-click.
- Double-clicking another Hound's call engages that station: the program cannot tell it from a Fox.
- Seen by the Developer, outside this sprint: a `CatPollingServiceFreqPersistTests` assertion can pass before the
  branch it checks has run.

## Not yet done

`pre_merge_check` and the browser look follow the fix. No replay, no on-air test.
