## Hamlib facts (P0, QA, 2026-11-30): Hamlib 4.7.2 (`rigctld Hamlib 4.7.2 2026-06-21T13:07:37Z SHA=40f63488f 64-bit`), Windows x64 zip, MD5 `6cff1f53d9cfc8b33ef24689af69bc8f` (matches the release's `MD5SUM-w64-4.7.2`); run against `rigctld -m 1` (the built-in dummy rig) on 127.0.0.1. Transcript script: `D:\Projects\claude\_qa-scratch\hamlib\p0.py`

| spec §1 claim | result on 4.7.2 |
|---|---|
| default protocol, one command per line | holds |
| `\get_level RFPOWER` one line, float 0..1 | holds; **the dummy answers a bare `0`, not `0.0`**: parse with invariant culture, accept an integer text |
| `\set_level RFPOWER f` → `RPRT 0` | holds; `\set_level RFPOWER abc` → `RPRT -1` |
| `\get_mode` two lines, token and passband | holds (`PKTUSB`, `15000`) |
| `\set_mode token passband` → `RPRT 0`; passband 0 default | holds; **`-1` is also accepted** (`RPRT 0`); we send `0` |
| `\get_ptt` → 0/1; `\set_ptt 0` → `RPRT 0` | holds |
| `\power2mW f freqHz mode` → mW; `\mW2power` | holds (`0.5 14074000 PKTUSB` → `50000`; `50000` → `0.500000`); `\dump_caps` shows `Can get power2mW: Y`, `Can get mW2power: Y` |
| `\dump_caps` lists Get/Set level and the mode list | holds: the `Get level:` and `Set level:` lines contain `RFPOWER(0.05..1.0/step)` as a separate token from `RF(...)` (RF gain: **match the whole token `RFPOWER(`, never the prefix `RF`**); `Mode list:` is one line of tokens |
| errors come back as `RPRT -n` | holds |

**Three surprises that change the design (the dummy is lenient; real rigs may be too):**

1. `\set_level RFPOWER 1.5` returns `RPRT 0` (and `\set_mode BOGUS 0` returns `RPRT 0`): **`rigctld` does not reject out-of-range values or unknown tokens.** The daemon validates both itself (fraction in the capability's min..max; mode token in the capability's mode list) before sending, and the read-back after a set is the proof of what the rig did.
2. The dummy's `Mode list:` does not contain `PKTUSB`, yet it accepts and reports it. A read-back mode may therefore be outside the list: **the list is used to validate a requested set only; a read mode is shown as read.**
3. `RFPOWER` min is 0.05 on the dummy, not 0: a requested power that converts below the capability minimum is a 422, no command.

## Decisions

- **Amendments to the Architect's spec (QA's (k) review, accepted as part of this change; the Architect is told):**
  - **A1 (NFR-019 in the existing guide).** `docs/cat-control-operator-guide.md` lines 114-116, 125 and 320 name makers and models; R12 edits that file, so the Developer rewrites those lines generically (a model number example stays as a bare Hamlib number with no name) in the same commit. Existing source comments that name a protocol family (`SerialCatConnection.cs`, `CatPollingService.cs:57`) are **not** touched (out of scope, pre-existing); QA's NFR-019 grep covers the **added** lines of the diff plus the whole of the guide.
  - **A2 (`IPttController` has no keyed state).** One new class, `RigPttGuard`, is a decorator around the selected `IPttController` (installed in `Program.cs` right after `PttControllerSelector.Resolve`), **always installed**: with the interlock off it is a pure pass-through that only tracks "keyed" (set when `KeyDownAsync` is entered, cleared when `KeyUpAsync` completes or the controller is disposed or a watchdog release is observed). It exposes `IPttKeyState.IsKeyed` for D1. The interlock check inside it runs only when `tx.rigInterlock.enabled`.
  - **A3 (interlock when the connection cannot report).** With the interlock enabled and a connection that is not `IRigControl` (SerialCat, or CAT disabled) or has no reading, every `KeyDownAsync` is refused with reason `rig-state-unknown`. The cap check applies only when `cat.maxRfPowerWatts` is set; unknown watts with a cap set refuse with `power-unknown`; with no cap, power is not checked.
  - **A4 (supervisor restart while keyed).** A launch-field change or `enabled` → false while `IsKeyed` waits until the PTT is unkeyed (it then restarts or stops); a daemon stop does not wait. Back-off restarts after a crash are unaffected (the process is already gone).
  - **A5 (NFR-019 line).** The spec cited it as `REQUIREMENTS.md:335`; it is `:342`.
- **One lock acquisition per command.** `_connectionLock` is taken and released around each CAT command (frequency, power, watts conversion, mode), never held across the poll. A PTT request is therefore delayed by at most one in-flight command (T7). The extra commands have a 500 ms timeout each and never feed the connection-failure path.
- **The interface is optional and separate.** `IRigControl` is not added to `IRadioConnection`; `CatPollingService` asks for it with a type test. `SerialCatConnection` is unchanged.
- **The cap is enforced in the daemon, before the wire.** A 422 sends no command. The cap also feeds the interlock.
- **Where the ADIF fallback lives.** In the log-QSO endpoint, at the `TxPower = req.TxPower` assignment: a pure function of (typed value, rig watts, state age) so it can be tested without the wire.
- **The child process.** Started with an argv list (`ProcessStartInfo.ArgumentList`), no shell, stdout/stderr read asynchronously to the log at Debug, rate-limited. Windows: a job object with kill-on-close. Linux: the Developer's choice (for example `PR_SET_PDEATHSIG` through the parent, or a pipe whose EOF a tiny wrapper watches), stated in this design's addendum and tested by T4. A port that is already listening at launch is never taken over and never killed.
- **Time and restarts are injectable.** The supervisor takes a clock/delay seam and a process-starter seam (T1 to T3 use a fake clock; no real sleeps; TESTING_STRATEGY §11).

## Addendum (Developer, 2026-11-30): how the child never outlives the daemon

- **Windows:** one job object for the daemon's lifetime, created with `JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE`; every child is assigned to it right after the start. The handle is never closed by the daemon, so the operating system closes it, and kills the child, when the daemon's process ends for any reason (a hard kill included). If the assignment fails, the child is killed at once and the start is reported as failed: a child the daemon cannot guarantee to clean up is not left running.
- **Linux and macOS:** the child runs under a fixed-text POSIX `sh` watcher (`RigctldProcessStarter.PosixWatcherScript`). The `rigctld` path and arguments reach `sh` as positional parameters (`"$@"`), so no configuration text is parsed by the shell; the argument list of the plan is unchanged. The watcher starts the child, polls the daemon's pid once a second (`kill -0 $PPID`) and kills the child and exits when the daemon is gone; it forwards a polite close (SIGTERM) to the child through a `trap`. The child is therefore gone within about 1 s of the daemon's death (the test allows 5 s). **Rejected: `PR_SET_PDEATHSIG`** (through `setpriv --pdeathsig`): the kernel delivers it when the *thread* that forked ends, and a .NET thread-pool thread can end while the daemon lives, which would kill a healthy `rigctld`.
- **Test (T4):** the xunit host cannot be killed hard from inside itself. Windows: the kill-on-close job is exercised with its real trigger (a test-owned job handle is closed, as the OS closes the daemon's). Linux and macOS: a stand-in parent process runs the production watcher script around a `sleep`, is killed with SIGKILL, and the watcher and its child must be gone within 5 s. T14 (real `rigctld -m 1`, through the production starter) ran on Windows with Hamlib 4.7.2.
- **Two small decisions the spec left open:** the keyed flag the decorator publishes is treated as released after 30 s (the controllers' own 20 s watchdog releases the line without telling the decorator, so the flag must not outlive it); a failed `\dump_caps` at connect degrades to "no power or mode reading" with one Warning instead of failing the connection.
