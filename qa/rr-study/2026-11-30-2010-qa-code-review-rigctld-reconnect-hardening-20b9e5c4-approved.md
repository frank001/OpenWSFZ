# QA code review (HK-039): rigctld reconnect hardening, Developer commit `20b9e5c4`

Reviewed-commit: 20b9e5c4081511d1993c7147aa12927e3beda4e3
Verdict: APPROVED (one note)

**Origin.** CI on PR #322's push event: Windows `FR-113: T6: a power reply that arrives AFTER its timeout is dropped ...` failed once with "no rig reading arrived". The Developer's analysis found the cause in step 1's RC1 fix (which QA approved): `DiscardWireAsync` made ONE reconnect attempt bounded by 500 ms and swallowed any failure, so a starved thread pool or a slow connect could leave the link down; the next `\get_freq` then threw, CAT took the normal failure path and suspended with nothing to retry. A real production hazard (one slow extra reply followed by a slow reconnect suspends CAT until a manual retry), not only a test flake.

**Base:** `main` `ace3138a`. 4 files, +162/-18 (`RigctldConnection.RigControl.cs`, `RigctldConnection.cs`, one daemon test edited, a new Rig test file). No `native/`, no `web/`, no VERSION change.

## Checked

- **Fix.** `DiscardWireAsync(ct)` closes the transport, then makes up to 3 reconnect attempts of 2 s each (a linked token with `CancelAfter`), closes between failed attempts, lets the caller's cancellation propagate (`OperationCanceledException when ct.IsCancellationRequested`), and only when all attempts fail leaves the link down for the next read to report, as before. The command and attempt timeouts became instance values with an internal constructor override; the defaults are unchanged (500 ms command, 2 s attempt), so production behaviour differs only in the reconnect.
- **Tests (deterministic, no sleeps).** `RigctldReconnectTests` park the reconnect on the `ITcpConnection` seam: a reconnect parked past the command timeout does not end the link (the second attempt works and the next command is answered); every attempt failing leaves the link down and the next command reports it; the caller's cancellation ends the reconnect at once. The Developer showed the park test and the all-fail test fail deterministically with the attempt count set to 1 (the old behaviour). The daemon late-reply test no longer dereferences `Reading` with `!` and waits for a reading with power 0.5 taken after the gate opened (a positive condition). Names `FR-113: T6 ...`.
- **Trade-off, accepted.** On a dead `rigctld` the connection lock can be held for about 6 s (3 attempts of 2 s), so a PTT request can wait that long behind the reconnect; the link is dead then and PTT through it cannot work anyway. A healthy local reconnect is instant.

## Note

`_tcp.Close()` now sits outside the `try` it used to be in. If `Close` ever threw, the exception would replace the timeout exception; the wrapper's `Close` is a dispose and does not throw in practice. No change asked.

QA's own run: a clean `pre_merge_check` on the exact commit follows; its result is on the board.
