# Architect to QA: issue #252, step 1. Radio power and mode through Hamlib `rigctld`, launched by the daemon (an option, off by default)

**Stamped:** 2026-11-13 22:38Z (`date -u` 22:37:52Z, when drafting began). **Revised 2026-11-30 16:12Z** (`date -u`
16:12:03Z): D1 and D2 decided, addressee fixed, §0 citations refreshed. **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does the HK-039
review and the push. Branch `arch/radio-control-252`, rebased onto `origin/main` `6611c0cd` (local, docs only).

**The Captain, first-hand in the Architect's window, 2026-11-30:** *"go with your recommendations. about who builds it:
normal way. you spec it for QA. QA writes the change for the developer using Openspec. The developer implements."*
So D1 = (a) and D2 = (b) (§7), and the Engineer route of 2026-11-13 is withdrawn.

**The Captain, first-hand in the Architect's window, 2026-11-13:**
- *"lets go with hamlib as an external driver. that is fine by me and the project requirements."*
- *"1. safety first. 2. the daemon starts it when it is configured and enabled. this is a operator config setting.
  3, it is an option, not a switch over. 4. write the spec. I might assign the engineer to this task as qa is occupied."*

This spec is written and its decisions are made. The (k) review may start now; nothing waits on the Captain except the
P0-station look and the live checks (§4, §5).

🔴 **NFR-019 (brand neutrality, `REQUIREMENTS.md:335`) binds every artefact of this change.** No transceiver maker or
model name in code, identifiers, comments, UI text, OpenSpec files or docs. Hamlib may be named, and so may its
command and mode tokens (`RFPOWER`, `PKTUSB`). The model is "the transceiver", and Hamlib's model **number** is an
operator config value. A name that slips through is merge-blocking. This spec names no model on purpose.

## 0. Evidence this rests on

- **Issue #252** (Captain, 2026-10-22, and his comment of 2026-10-26).
  - **Trigger:** on 2026-10-22 he changed transmit power by hand three times (25 W, 50 W, 5 W). The daemon could
    neither read the value back nor refuse to transmit at an unexpected one.
  - **What the comment changed:** the core gets a generic interface, and each radio gets its own driver.
  - **What changes now:** the "add a rig by adding a data profile" acceptance line is **replaced**. Hamlib is the
    driver, so a new rig is one Hamlib supports, and the core does not change (§2 R12).
- **Product code, re-checked 2026-11-30 on `origin/main` `6611c0cd`** (first written against `cc1a39ad`; the rig, CAT,
  PTT-config and operator-guide files are unchanged between the two; lines that moved are updated below):
  - `IRadioConnection.cs:23`: connect, disconnect, get/set dial frequency, set PTT. `:12-13`: *"No mode-set or other
    rig-altering command beyond frequency-set and PTT-set is defined here."* This change amends that text (R4).
  - `RigctldConnection.cs:28` already talks to `rigctld` over TCP: `\get_freq` (`:84`), `\set_freq` (`:119`), the
    `RPRT 0` acknowledgement check (`:127`), and `\set_ptt`.
  - `RigModelFactory.cs:38-44`: `"SerialCat"` → `SerialCatConnection`; `"RigCtld"` →
    `RigctldConnection(RigctldHost, RigctldPort)`.
  - `CatConfig.cs` defaults:
    - `Enabled` false (`:53`);
    - `RigModel` `"SerialCat"` (`:61`);
    - `RigctldHost` `127.0.0.1` (`:84`) and `RigctldPort` 4532 (`:90`);
    - `PollIntervalSeconds` 1 (`:96`).
    - Today **the operator starts `rigctld` by hand** (`docs/cat-control-operator-guide.md:44`, `:119-127`).
  - `CatPollingService.cs:45` owns the wire.
    - One `SemaphoreSlim` `_connectionLock` (`:96`) serialises the poll (`:471-475`), `SetDialFrequencyAsync` and
      `SetPttAsync` (`:258-290`).
    - The poll sleeps `PollIntervalSeconds` (`:390`, `:531`).
  - **PTT:**
    - `PttConfig.Method` defaults to `"AudioVox"` (`:53`). `"CatCommand"` keys through the CAT link (`CatPttController`).
      `"SerialRtsDtr"` keys a serial control line on a port of its own (`SerialRtsDtrPttController`).
    - `Program.cs:621` chooses the controller once, at startup (`PttControllerSelector.Resolve`; `:615`: a change of
      method needs a restart).
    - Both keying controllers arm a **20 s software watchdog** (`PttConfig.WatchdogTimeoutMs`, `:96`;
      `CatPttController.cs:149`, `SerialRtsDtrPttController.cs:169`).
  - **Transmissions start at three places** (`KeyDownAsync`): `QsoAnswererService.cs:1713`, `QsoCallerService.cs:1393`,
    and the operator's PTT test, `POST /api/v1/ptt/test` (`WebApp.cs:1269`). *Correction: the 2026-11-13 text said
    "exactly two"; the PTT test was already there at `cc1a39ad` (`:1297`). The R9 decorator covers all three anyway.*
  - **The status and tune endpoints:**
    - `GET /api/v1/status` (`WebApp.cs:345`) reports `DialFrequencyMHz` and `CatConnectionStatus` (`:364-365`).
    - `POST /api/v1/tune` (`:1153`) returns the **requested** frequency (`:1214`), not a read-back.
  - **TX power today is only an annotation:** `QsoRecord.TxPower` (`QsoRecord.cs:54`), written to ADIF `TX_PWR`
    (`AdifLogWriter.cs:170`). It comes from the log-QSO dialog's field (`web/js/main.js:1410`, `dlg-tx-power`), sent as
    `txPower` (`:1481`) and copied in `WebApp.cs:1926`. The dialog pre-fills the field from `Tx.RetainedTxPower`
    (`main.js:1420`; `TxConfig.cs:159`) when the operator ticked "retain". Nothing reads it from the rig.
  - The main page shows the dial through `updateDialFreq` (`web/js/main.js:1351`). The CAT settings are on the
    Settings page (`web/js/settings.js`; QA re-greps the lines, the file changed since `cc1a39ad`).
- **Licence (standing policy):** permissive code only in the repo; Hamlib is LGPL.
  - `rigctld` runs as a **separate process** that the daemon talks to over a socket, which is compliant.
  - It is never linked, never vendored, and never shipped in our packages. The operator installs Hamlib.

## 1. Hamlib facts this spec relies on (Hamlib 4.x, as the Architect knows it; QA confirms in P0)

- **`rigctld` options:** `-m <model number>`, `-r <rig port>`, `-s <baud>`, `-t <TCP port>`, `-T <listen address>`,
  `-P <PTT type>`, `-p <PTT port>`.
  - `rigctl -l` lists the model numbers.
  - **Model 1 is Hamlib's built-in dummy rig**, which needs no radio.
- **Default (non-extended) protocol, one command per line:**
  - **Reads:**
    - `\get_level RFPOWER` → one line, a float **0.0–1.0** (a fraction of the rig's maximum power).
    - `\get_mode` → two lines: the mode token (`USB`, `PKTUSB`, …) and the passband in Hz.
    - `\get_ptt` → `0` or `1`.
  - **Sets:**
    - `\set_level RFPOWER <f>` → `RPRT 0`.
    - `\set_mode <token> <passband>` → `RPRT 0`. Passband `0` means the rig's default; P0 checks what `-1` means in the installed version.
  - **Conversions:**
    - `\power2mW <f> <freq Hz> <mode>` → milliwatts.
    - `\mW2power <mW> <freq Hz> <mode>` → the fraction. These depend on band and mode, and the rig backend may not
      implement them.
  - **Errors** come back as `RPRT -n`.
  - `\dump_caps` prints the rig's capabilities, including "Get level:" and "Set level:" lines and the mode list.
- **rigctld serves several TCP clients at once and owns the rig's serial port.**

**P0 checks every line above** against the installed `rigctld` (its man page and the dummy rig `-m 1`). Any
contradiction: **stop and come back to me.**

## 2. Requirements (for the Developer, via QA)

- **R1 Launch config: an option, off by default, nothing changes unless the operator turns it on.** Add a new block,
  `cat.rigctldLaunch`, with these fields and defaults:
  - `enabled` **false**;
  - `executablePath` `""`;
  - `modelNumber` `0` (0 = not set);
  - `rigPort` `""` (the rig's serial port, passed as `-r`);
  - `baudRate` `0` (0 = Hamlib's default; otherwise `-s`);
  - `extraArguments` `[]` (a list of strings, each passed as **one argv element**, for options such as `-P`/`-p`).
  - **When the daemon launches it:** only when `cat.enabled` is true, `cat.rigModel` is `"RigCtld"`, `enabled` is
    true, the path exists, and `modelNumber` > 0.
    - It always passes `-T 127.0.0.1 -t <cat.rigctldPort>`.
    - If any condition fails, nothing is launched. A launch that was **enabled but invalid** is logged once at Warning,
      with the reason.
  - **"An option, not a switch-over":**
    - `SerialCat` stays the default and keeps today's behaviour exactly (frequency and PTT only).
    - `RigCtld` without the launch block keeps today's behaviour too (the operator starts `rigctld` himself).
  - The config POST is an overlay (HK-035): a body without the block leaves it unchanged.
- **R2 Supervisor (a new hosted service, started before `CatPollingService` connects).**
  - **Start:**
    - The process is started with an argv list and no shell. Its stdout and stderr go to the log at Debug,
      rate-limited.
    - **If the TCP port is already listening before launch, nothing is launched.** The daemon logs Error once
      (state `PortInUse`) and never kills a process it did not start.
  - **Exit:** an unexpected exit is logged at Warning with the exit code, then restarted after 2 s, doubling to a
    60 s cap. The delay resets after 10 min of uptime.
  - **Stop:** on daemon stop, on `enabled` → false, or on any launch-field change, the daemon closes the child
    politely and kills it after 2 s. A launch-field change then starts it again.
  - 🔴 **The child never outlives the daemon, crash included.** On Windows: a job object with kill-on-close. On Linux:
    the Developer's choice, stated in the design and tested (T4).
  - **Status:** the state is one of `Disabled`, `Invalid`, `Starting`, `Running`, `Restarting`, `PortInUse`, together
    with a restart count (R7).
- **R3 PTT safety with `rigctld` in the chain.**
  - With PTT method `CatCommand`, the PTT command goes through `rigctld`. If `rigctld` dies while the rig is keyed,
    neither the daemon nor its 20 s watchdog can unkey the rig. Three rules follow:
  - (a) **The first command after every (re)connect to `rigctld`** with method `CatCommand` is `\set_ptt 0`,
    acknowledgement checked. A transmission that was running when the link dropped is aborted to idle through the
    services' existing abort path, and is never resumed.
  - (b) **Operator guide (docs, brand-neutral):**
    - **Recommend** `SerialRtsDtr` PTT on a serial port **other than** `rigPort` when the transceiver offers one.
      PTT then stays in the daemon's process, and the operating system drops the line when the daemon exits.
    - **Recommend** the transceiver's own **transmit time-out timer** (a front-panel menu setting) as the hardware
      backstop for every PTT method.
  - (c) The 20 s software watchdog is unchanged.
- **R4 The contract (amend `IRadioConnection.cs:12-13`).** A new **optional** interface sits beside
  `IRadioConnection`. Generic names; the Developer may rename them:
  - `IRigControl` (implemented by `RigctldConnection` only):
    - `GetCapabilitiesAsync` (parsed from `\dump_caps`, once per connect);
    - `GetRfPowerAsync` (fraction, and watts or null);
    - `SetRfPowerWattsAsync`;
    - `GetModeAsync` (token and passband);
    - `SetModeAsync`.
  - `SerialCatConnection` does not implement it, and the core treats it as "unsupported": fields null, sets refused.
  - The amended doc comment says that power and mode sets are now defined, **only** through this interface, and
    still serialised by `CatPollingService`.
- **R5 Polling.** After the frequency read in each poll, read RF power (and convert it to watts with `\power2mW`, using
  the frequency and mode just read) and mode, for each the capabilities report as readable.
  - **Each command takes `_connectionLock` on its own, never one lock held for the whole poll.** A PTT request
    therefore waits for at most **one** in-flight command (T7).
  - Each extra command has a **500 ms** timeout.
  - A failed power or mode read sets that field to **null** for that poll and is counted. **It never enters the
    connection-failure path.** That path stays triggered by the frequency read alone, as today.
  - If `\power2mW` is unsupported or errors, watts are null and the fraction is kept.
- **R6 Power cap.** New field `cat.maxRfPowerWatts` (number or null, default **null**: no cap).
  - A set above the cap is rejected **before any command is sent**.
  - The cap also feeds the interlock (R9).
- **R7 API.**
  - **`GET /api/v1/status` gains:**
    - `rigRfPowerWatts` (null when unknown);
    - `rigRfPowerFraction` (null when unknown);
    - `rigMode` (the Hamlib token, or null);
    - `rigStateAgeMs` (null when there has been no reading yet);
    - `rigctldLaunchState` and `rigctldRestartCount`.
    - The CAT status event that already carries `dialFrequencyMHz` carries the same fields, so the page updates within
      one poll.
  - **`POST /api/v1/rig/power` `{ "watts": <number> }`:**
    - 400 for a malformed body;
    - 409 when the link is not connected, or power is not settable on this rig;
    - 422 above the cap (no command sent);
    - otherwise it sets the power, **reads it back**, and returns `{ "requestedWatts", "readBackWatts",
      "readBackFraction" }`.
  - **`POST /api/v1/rig/mode` `{ "mode": "<token>" }`:**
    - 422 when the token is not in the rig's mode list;
    - otherwise it sets the mode with the default passband, reads it back, and returns the read-back.
  - **Sets while transmitting (D1 = (a), Captain 2026-11-30).** "Transmitting" means the selected `IPttController`
    reports keyed.
    - **Mode:** refused with **409** and reason `transmitting`; no command is sent.
    - **Power:** allowed, subject to the cap (422 above it, as always).
    - Both outcomes get their R8 log line.
- **R8 Change log, in UTC.** One Information line per event, stamped ISO-8601 UTC with `Z`.
  - **Every set:** the source (`api`), the requested value, the read-back, and the outcome.
  - **Every observed change between polls:**
    - mode token changed;
    - power fraction moved by ≥ **0.01** (a decision value, to keep meter jitter out; not measured);
    - the old and new values.
  - These lines contain no call signs.
- **R9 Interlock: optional, off by default** (issue §3).
  - New block `tx.rigInterlock`:
    - `enabled` **false**;
    - `requiredMode` `""` (empty means mode is not checked);
    - `maxStateAgeSeconds` `5`.
  - **When enabled, every `KeyDownAsync` is refused** if any of these holds:
    - the rig state is older than `maxStateAgeSeconds` or unknown;
    - the power in watts is above `cat.maxRfPowerWatts` (watts unknown counts as **unknown**);
    - `requiredMode` is set and the mode differs.
  - **Where it sits:** a **decorator around the selected `IPttController`** (`Program.cs:621`), so all three call sites
    (`QsoAnswererService.cs:1713`, `QsoCallerService.cs:1393`, the PTT test at `WebApp.cs:1269`) and any future one are
    covered. Nothing is added at the call sites. The PTT test is refused like any other transmission when the interlock
    is on and a condition fails (safety first; its 409/Problem response carries the reason).
  - **A refusal:**
    - nothing is keyed;
    - one Warning with the reason;
    - the session aborts to idle through the existing abort path;
    - the UI shows the reason.
  - With `enabled` false, behaviour is byte-for-byte today's (T11).
- **R10 UI (read-only in step 1; the control window is step 2).**
  - **Main page:** power (W) and mode next to the dial, hidden when null.
  - **Settings, Radio Hardware:**
    - the R1 launch fields, with a check that the path exists;
    - the cap (R6);
    - the interlock (R9);
    - the launch state and restart count.
  - **No control window, no new button** in this step.
- **R11 What stays as it is.** `SerialCat` and the existing `RigCtld` path (frequency, tune and PTT) keep today's behaviour.
  - **ADIF `TX_PWR` (D2 = (b), Captain 2026-11-30): a typed value wins; an empty one gets the rig's read-back.**
    - In the log-QSO endpoint (`WebApp.cs:1926`): when `txPower` is null or blank after trimming, **and** the rig's
      watts are known **and** the rig state is no older than **5 s** (a decision value, the R9 default), `TX_PWR` is the
      read-back watts **rounded to a whole watt** (invariant culture, e.g. `50`). Otherwise it stays empty, as today.
    - A non-empty `txPower` (typed, or pre-filled from "retain") is written unchanged.
    - The dialog shows the rig's reading beside the field ("rig: 50 W") when known, so a stale retained value is
      visible. It does not overwrite the field.
    - One Information log line when the read-back is used (UTC, the watts; no call sign).
    - `SerialCat`, or no reading: byte-for-byte today's ADIF.
  - Decoding is untouched: there is no `native/` change and no shim bump.
- **R12 Documents.**
  - The OpenSpec change is `radio-control-rigctld`, with a capability spec for R1–R10 and scenarios.
  - `VERSION` is bumped per G9b (user-facing).
  - `REQUIREMENTS.md` gets new FR numbers, which QA assigns (the last in use on `6611c0cd` is FR-110).
  - Issue #252's acceptance line is reworded in the OpenSpec proposal: *"a new rig is one Hamlib supports; no core
    change"*.
  - The operator guide gets the launch option, the PTT recommendation and the time-out-timer backstop (R3b). It names
    no model.
- **R13 Licence.**
  - No Hamlib source, header, library or binary enters the repo or a package.
  - The docs say the operator installs Hamlib.
  - The (k) review states whether `THIRD-PARTY-NOTICES.md` needs a line for an optional external tool that is not
    distributed. The Architect's view is that it does not, but the reviewer checks.

## 3. Tests (the Developer writes them; reviewed per HK-039). A scripted fake `rigctld` TCP server; no radio, no Hamlib needed

| id | arrange | assert |
|---|---|---|
| T1 launch argv | valid launch config; a fake process starter | argv = `-m N -r <port> [-s B] -T 127.0.0.1 -t <cat port>` + `extraArguments` as separate elements; no shell; nothing launched for each invalid condition of R1 (one Warning each) |
| T2 restart | the fake process exits 3 times | restarts after 2, 4, 8 s (fake clock); count 3; the delay resets after 10 min up |
| T3 port in use | the port is listening before launch | no launch; state `PortInUse`; one Error; no process is killed |
| T4 no orphan | start the child, then kill the daemon's process hard (integration test, real OS process; a stub exe is fine) | the child is gone within 5 s, on Windows and Linux |
| T5 reads | fake caps with and without RFPOWER, with and without `power2mW` | status fields populated, or null as caps say; `SerialCat` → all null, and the rest of the status is identical to today |
| T6 read failure | the fake returns `RPRT -11` / times out on `get_level` | that field is null for that poll and counted; the connection stays up; no failure-path log |
| T7 PTT latency | the fake delays every extra read by 400 ms; PTT requested in the middle of a poll | `\set_ptt 1` reaches the fake within **≤ one command time + 100 ms** of the request (not after the whole poll) |
| T8 power set | 30 W with cap 50; 60 W with cap 50; caps without set RFPOWER | 200 with read-back; 422 **and the fake received no command**; 409 |
| T9 mode set | a token in the caps list; one outside it | 200 with read-back; 422, no command |
| T10 change log | a set, then a front-panel change seen by the poll (the fake changes its state) | one UTC `Z` line each, with the R8 fields; a 0.005 power jitter logs nothing |
| T11 interlock | off; on with a stale state, over the cap, unknown watts, wrong mode, and all good | off: KeyDown reaches the inner controller exactly as today; on: refused for each bad case (inner controller **never called**), keyed for all-good |
| T12 reconnect unkey | method `CatCommand`; drop and restore the link | the first command after reconnect is `\set_ptt 0`; an in-flight transmission is aborted to idle |
| T13 regression | the existing CAT, PTT, QSO and WebApp suites | unchanged and green |
| T14 real rigctld (optional, skipped when Hamlib is not installed) | `rigctld -m 1` through the supervisor | launch, reads, a power set with read-back, stop with no orphan |
| T15 sets while keyed (D1) | the PTT controller reports keyed; a mode set; a power set below the cap; a power set above it | mode: 409 `transmitting`, **the fake received no command**; power below: 200 with read-back; above: 422, no command |
| T16 ADIF TX_PWR (D2) | log a QSO with `txPower` "25" and rig 50 W; with `txPower` blank and rig 49.6 W fresh; blank with the state 6 s old; blank with `SerialCat` | `TX_PWR` 25; `50` plus one log line; empty; empty, and the ADIF record byte-identical to today's |
| T17 interlock covers the PTT test | interlock on, mode wrong; `POST /api/v1/ptt/test` | refused with the reason; the inner controller is never called |

## 4. QA steps

- **P0, in the (k) review, before the handoff:**
  - Check every line of §1 against the installed `rigctld`, using the dummy rig `-m 1`.
  - Record the Hamlib version.
  - Grep every FILE:LINE in §0 on `origin/main`.
- **P0-station (HK-027: ask what the instrument already records), read-only, the Captain's go:**
  - **Which process holds which serial port on the station today:** the daemon's `SerialCat`, WSJT-X, the PTT line.
  - **Whether the transceiver offers a second serial port for an RTS/DTR line.**
  - **Whether the transceiver's Hamlib caps list RFPOWER get and set, and `power2mW`.** This one costs only a
    `rigctl --dump-caps -m <N>` and needs no radio.
  - 🛑 **WSJT-X's settings are the reference instrument and are never changed for this.** If WSJT-X and `rigctld` would
    need the same port, **stop and come back to me.**
- **P1:** the OpenSpec change, `tasks.md` and the handoff; branch `feat/radio-control-252` off `origin/main`.
- **P2:**
  - the HK-039 review of the Developer's commit;
  - an NFR-019 grep of the whole diff for maker and model names;
  - the unfiltered suite;
  - `pre_merge_check.py` before any push (HK-006). The push is QA's.

## 5. One station walkthrough (reported, not a gate; the Captain's go; not while a replay arm runs on the PC)

*Revised 2026-11-30 under the minimal-test rule (Captain, 2026-11-24): the four gated live checks L1–L4 of
2026-11-13 are replaced by this one walkthrough. The unit tests (§3) and QA's review are the acceptance. No
transmission is needed: the interlock refusal keys nothing.*

When the Captain decides to switch the launch option on, QA walks it once, about 15 minutes, and reports what it saw.
He then decides whether to keep it on.

- **W1 Reads:** change power and mode a few times on the front panel; each shows in `/api/v1/status` and gets its R8
  line.
- **W2 Sets:** one power set below the cap (its read-back against the front panel) and one above it (rejected, the
  front panel unchanged).
- **W3 Supervisor:** end `rigctld` in Task Manager while not transmitting; it comes back and CAT recovers by itself.
  Then stop the daemon; no `rigctld` is left running.
- **W4 Interlock:** on, with `requiredMode` set to a mode the rig is not in; the PTT test is refused with its reason, and
  the rig never keys. Then switch the interlock back off (or to his chosen setting).

## 6. Limits, stated in the report

- **The power reading is the rig's setting, not a measured output.** Output and SWR meters are step 2.
- **The watts depend on Hamlib's backend** (`power2mW`). Where it is unsupported, only the fraction is shown, and the
  cap cannot be enforced (the interlock treats that as unknown).
- **T4 and T14 depend on the host OS and on Hamlib being installed.** Which ones ran is stated in the record.

## 7. The Captain's two decisions: ✅ DECIDED 2026-11-30, both as recommended

**D1 = (a)** (R7) and **D2 = (b)** (R11). The options as they were put to him are kept below as the record.

- **D1 Sets while the transmitter is keyed.**
  - **Data:** a set during transmission changes the transmitted signal mid-message. Power changes are routine on some
    stations. A mode change mid-transmission ruins the message, and on some rigs it unkeys.
  - **Options:**
    - (a) refuse mode sets while keyed, and allow power sets up to the cap (recommended);
    - (b) refuse every set while keyed (simplest and safest; a power change waits up to about 13 s, until the slot
      ends);
    - (c) allow everything.
  - **Matters:** a little. It is one rule and one test either way.
- **D2 Should the log's TX power come from the rig?**
  - **Data:** today ADIF `TX_PWR` is what he typed (`QsoRecord.cs:54`, `AdifLogWriter.cs:170`). On 2026-10-22 that
    text would have been wrong for two of the three power levels.
  - **Options:**
    - (a) leave it as now: step 1 only shows and guards power (smallest);
    - (b) when his TX power field is **empty**, log the rig's read-back watts (recommended: a typed value still wins,
      and an empty one gets the truth);
    - (c) always log the read-back, ignoring what he typed.
  - **Matters:** yes for his logbook. It changes what is uploaded to wherever he sends his ADIF.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| PR1 | P0 finds no contradiction of §1 on the installed Hamlib | 0.70 | C |
| PR2 | The transceiver's Hamlib caps list RFPOWER get **and** set, and `power2mW` works for it | 0.75 | C |
| PR3 | T7 (PTT latency) passes on the Developer's first commit | 0.55 | C |
| PR4 | W1 (reads) shows every front-panel change on the first walkthrough (was "L1 passes"; same claim) | 0.60 | H |

⚠️ §1 is from memory of Hamlib 4.x, not from a page read today. P0 exists for exactly that reason.

## 9. For QA, in order

1. The (k) review of this spec, P0 included: FILE:LINE against `origin/main` `6611c0cd`, and §1 against `rigctld -m 1`.
2. P0-station, on the Captain's go.
3. P1 (the OpenSpec change `radio-control-rigctld` and the Developer handoff; tell the Developer: do NOT run
   ASan/UBSan/fuzz locally, though this change has no `native/` part), then the Developer, then P2, then the W1–W4 walkthrough on the
   Captain's go. One combined PR for the sprint.

*Architect. Docs only; `src/`/`native/` diff empty.*
