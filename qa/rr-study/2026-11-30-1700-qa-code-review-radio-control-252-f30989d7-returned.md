# QA code review (HK-039): #252 radio control step 1, Developer commits `f30989d7` + `63e1de47`

Reviewed-commit: 63e1de476457334e1de7c6447198110c55c92522
Verdict: RETURNED (one required change, one should-fix; everything else approved)

**Stamped:** 2026-11-30 (`date -u`). **Base:** `e66feaf8` (QA's change and task). **Branch:** `feat/radio-control-252-dev` (dev worktree), 47 files, +4113/-61, no `native/` diff.

## What I did

- Read the production code: `RigPttGuard`, `RigEndpoints` (+ `TxPowerFallback`), `CatPollingService.RigControl`, the `CatPollingService.cs` / `Program.cs` / `WebApp.cs` / `QsoAnswererService.cs` diffs, `RigctldSupervisor`, `RigctldProcessStarter`, `RigctldConnection.RigControl`, `RigState` / `PttKeyTracker`.
- Independent build and test in a clean detached worktree at `63e1de47` (`dotnet build OpenWSFZ.slnx`: 0 errors) with `OPENWSFZ_RIGCTLD` set to Hamlib 4.7.2: Rig 55/55, Config 192/192, Web 453/453, Daemon 981 passed, 1 skipped (T4 Linux/macOS), 0 failed. The Developer's 980 + 2 skipped differ by T14, which ran here.
- NFR-019 grep of every added line of the diff and of the whole operator guide for maker and model names: **0 hits.** No `THIRD-PARTY-NOTICES.md` change (an optional external tool that is not distributed: no line needed, confirmed).
- `VERSION` 1.3 to 1.4 (user-facing).

## 🔴 Required change (RC1): a late reply to a timed-out extra command desynchronises the stream

`RigctldConnection.RigControl.cs` `ExchangeLineAsync` (and `GetModeAsync`) cancel after 500 ms but do **not** discard the reply that arrives later. The next command on the same TCP stream (`\get_freq` of the next poll, the one command that decides the connection-failure path) then reads that stale line: a power `0` or `0.5` where a frequency is expected makes `GetDialFrequencyMhzAsync` throw (`long.TryParse`) or, for a power of `0`, return 0 Hz. That puts a **power/mode timeout into the connection-failure path**, which the spec forbids (R5, and the Requirement "never fails the link on them"). T6's timeout case cannot see it, because its fake never answers at all.

**Required:** after any timeout of an extra command, the connection drops what is still on the wire before the next command (discard buffered input until empty, or reconnect), and a test where the fake answers `\get_level` **after** the 500 ms and then answers `\get_freq`: the poll after the timeout reads the right frequency, the connection stays up, no failure-path line. No sleeps: park the fake's delayed reply on a gate and release it after the timeout fired (TESTING_STRATEGY §11).

## 🟡 Should-fix (SF1): `PortInUse` probes the port five times a second for ever

`RigctldSupervisor.RunAsync`: in the `PortInUse` state the loop breaks to `_delay(PollInterval = 200 ms)` and calls `DefaultIsPortListening` (a TCP connect) again each pass. With the operator's own `rigctld` on that port that is a connect and close five times a second for as long as the daemon runs. Probe at a slower cadence in that state (for example every 5 s). A test with the fake delay that counts probes.

## Accepted, with notes

1. `settings-payload-shape.json` re-recorded: accepted (its own comment says to change it with `settings.js`; the three new keys are the diff).
2. `catch (PttRefusedException)` in `QsoAnswererService` / `QsoCallerService`: accepted. It is the existing abort path with a reason instead of "Internal error"; I read it as part of the "abort to idle through the existing path" of the spec.
3. The 422 out-of-range power case sends one read-only `\mW2power`: accepted (a conversion query, not a set; the cap case sends nothing). T8 asserts the cap case sends no command.
4. Keyed flag expiry 30 s (the controllers' 20 s watchdog releases silently), and a failed `\dump_caps` degrades to no reading with one Warning: accepted. Note: a mode set can in principle pass in the last 10 s of a transmission whose line is still asserted; it needs the watchdog to have fired, which has already unkeyed the line, so it is harmless.
5. Settings path check is a launch-state "Invalid" hint: accepted.
6. `TxPowerFallback`: a rig reading under 0.5 W rounds to `0` and writes `TX_PWR` 0. Not a defect at the minimum of any real rig; noted only.
7. T4: the Windows test closes the job handle (the real OS trigger) rather than hard-killing a host process. QA will do one real hard kill of a daemon with a live `rigctld` child on this PC after the fix (a record line, not a gate). T4 Linux/macOS (the `sh` watcher) is untested locally: it runs on the CI after the push; the watcher text itself reads correctly (`"$@"` positional, `$PPID` poll once a second, a TERM trap that kills the child; worst case the child outlives the daemon by 1 s).
8. Supervisor ordering (registered before `CatPollingService`), the `RigPttGuard` always-installed pass-through, the D1 refusal, the cap before the wire, D2 and the three-call-site interlock (T17 via `PttRefusedException` at the PTT test) match the change.

## Next

Developer fixes RC1 and SF1 with their tests, hands back; QA re-reviews only the delta, then `pre_merge_check` on the exact commit, the push (the Captain's go, HK-033) and the macOS CI result.
