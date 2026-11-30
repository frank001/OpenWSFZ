## 1. Tests first (Developer; a scripted fake `rigctld` TCP server, no radio and no Hamlib needed; no sleeps or fixed delays, TESTING_STRATEGY §11)

- [x] 1.1 T1 launch argv: the argument list for a valid config (model, optional port and baud, `-T 127.0.0.1 -t <port>`, each extra argument as its own element), no shell; nothing launched and one Warning for each invalid condition.
- [x] 1.2 T2 restart: a fake process that exits three times restarts after 2, 4 and 8 s on a fake clock, count 3; the delay resets after 10 minutes up.
- [x] 1.3 T3 port in use: no launch, state `PortInUse`, one Error, no process killed.
- [x] 1.4 T4 no orphan: a real OS process (a stub executable) as the child, the daemon's process killed hard; the child is gone within 5 s, on Windows and on Linux.
- [x] 1.5 T5 reads: fake capabilities with and without `RFPOWER(`, with and without `power2mW` (and one with only `RF(`); the status fields are populated or null as the capabilities say; `SerialCat` gives all rig fields null and the rest of the status identical to today.
- [x] 1.6 T6 read failure: `RPRT -11` and a timeout on `\get_level`; the field is null for that poll and counted, the connection stays up, no failure-path line.
- [x] 1.7 T7 PTT latency: every extra read delayed 400 ms by the fake; PTT requested mid-poll; `\set_ptt 1` reaches the fake within one command time plus 100 ms. (Park the fake's delay on a gate; do not time it with sleeps.)
- [x] 1.8 T8 power set: 30 W with cap 50 gives 200 and a read-back; 60 W with cap 50 gives 422 and the fake received no command; capabilities without a settable power give 409; a request outside the capability range gives 422, no command.
- [x] 1.9 T9 mode set: a token in the list (case-insensitive) gives 200 and a read-back; one outside gives 422, no command.
- [x] 1.10 T10 change log: a set, then a front-panel change seen by the poll; one UTC `Z` line each with the fields of the spec; a 0.005 jitter writes nothing; no call sign in any line.
- [x] 1.11 T11 interlock: off, KeyDown reaches the inner controller exactly as today; on with a stale state, over the cap, unknown watts with a cap, wrong mode, and a connection that cannot report: refused, the inner controller never called; all good: keyed.
- [x] 1.12 T12 reconnect unkey: method `CatCommand`; the first command after a reconnect is `\set_ptt 0`; an in-flight transmission is aborted to idle.
- [ ] 1.13 T13 regression: the existing CAT, PTT, QSO and WebApp suites unchanged and green (state each "Passed: N").
- [x] 1.14 T14 (optional; skipped with a clear reason when `rigctld` is not on `PATH` or in `OPENWSFZ_RIGCTLD`): the supervisor starts `rigctld -m 1`, a read, a power set with read-back, stop with no orphan. QA runs it on 4.7.2.
- [x] 1.15 T15 sets while keyed: mode 409 `transmitting` and no command; power below the cap 200 with read-back; above 422, no command.
- [x] 1.16 T16 ADIF `TX_PWR`: typed 25 with the rig at 50 W gives 25; blank with 49.6 W fresh gives `50` and one log line; blank with the state 6 s old gives empty; blank with `SerialCat` gives empty and the record is byte-identical to today's.
- [x] 1.17 T17 the PTT test: interlock on, mode wrong; `POST /api/v1/ptt/test` is refused with the reason and the inner controller is never called.
- [x] 1.18 T18 supervisor while keyed (QA amendment A4): a launch-field change while `IsKeyed` waits for the unkey, then restarts; a daemon stop does not wait.
- [x] 1.19 T19 config: every new key defaults as the spec says (absent block, absent key); the config POST is an overlay and does not reset them; a value survives a load, an unrelated save and a reload.

## 2. Implementation (Developer)

- [x] 2.1 `CatConfig`/`TxConfig` blocks and validation; `IRigControl` in Abstractions; `RigctldConnection` implements it (capability parsing by whole token, invariant-culture parsing, 500 ms extra-command timeout); the amended comment in `IRadioConnection.cs`.
- [x] 2.2 `CatPollingService`: first-command `\set_ptt 0` after reconnect for `CatCommand`; one lock per command; power and mode in the poll; the cap; the set methods (with read-back); the change log.
- [x] 2.3 The supervisor hosted service (job object on Windows; the Linux mechanism stated in `design.md`), registered before `CatPollingService` connects.
- [x] 2.4 `RigPttGuard` decorator (always installed, `IPttKeyState`, interlock inside) in `Program.cs`; the abort path and reason for a refusal.
- [x] 2.5 Web: the status fields and CAT event, `POST /api/v1/rig/power` and `/rig/mode`, the ADIF fallback in the log-QSO endpoint; the PTT test refusal response.
- [x] 2.6 UI: main page power and mode, Settings → Radio Hardware (launch fields with path check, cap, interlock, launch state), the dialog's "rig: N W" hint. No new button.
- [x] 2.7 Docs: `docs/cat-control-operator-guide.md` (launch option, PTT recommendation, time-out timer, "the operator installs Hamlib", and the NFR-019 scrub of lines 114-116, 125, 320); `REQUIREMENTS.md` FR-111 to FR-118 and a changelog row (FR-111 launch and supervisor; FR-112 reconnect unkey; FR-113 contract, polling and status fields; FR-114 cap and set endpoints; FR-115 change log; FR-116 interlock; FR-117 read-only UI; FR-118 ADIF `TX_PWR`; NFR-019 and the licence line are cited, not renumbered); `VERSION`; the traceability anchors the checker needs.
- [x] 2.8 No `native/` change and no shim bump.

## 3. Verification

- [ ] 3.1 Full unfiltered `dotnet test OpenWSFZ.slnx`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main` (G9a, G9b; commit first, the checker reads the proposal from git).
- [ ] 3.2 QA: HK-039 review record before any acceptance run; an NFR-019 grep of the whole diff and of the guide for maker and model names; `THIRD-PARTY-NOTICES.md` check (an optional external tool that is not distributed: expected no line).
- [ ] 3.3 QA: T4 and T14 run on this PC against Hamlib 4.7.2 (`D:\Projects\claude\_qa-scratch\hamlib\x\hamlib-w64-4.7.2\bin`); the macOS result from the branch push (CI); which ran is stated in the record.
- [ ] 3.4 QA: `python tools/pre_merge_check.py` from a clean checkout of the exact commit before any push (HK-006).
- [ ] 3.5 QA, on the Captain's go (not while a replay runs on the PC): the walkthrough W1 to W4 of the spec §5, about 15 minutes, no transmission, reported.
