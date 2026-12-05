# Architect to QA: the TX-safety sprint. A switch that stops all transmitting (#261), serial CAT PTT that really keys and says so (new finding), CAT/PTT failures on the page (#312), the running PTT method and a save that cannot rewrite it (#213), a configured device the list does not show (#233), and a TX output device found again by name (#189)

**Stamped:** 2026-12-05 14:38Z (`date -u` 14:38:11Z, when drafting began). **To: QA.** QA writes the OpenSpec change,
`tasks.md` and the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does
the HK-039 review and the push. Branch `arch/sprint-tx-safety`, off `origin/main` `b4cdb668` (v1.8, #328 merged; local,
docs only). **ONE combined PR** for the whole sprint (sprint rule, 2026-11-26).

**The Captain, via QA, 2026-12-05:** *"take that sprint including #312"*, then *"all recommended. consult with the
architect first, it should be him writing the specs."* His decisions D1-D3 (QA's wording, as put to him) are in §7.

🔴 **NFR-019 applies to this document, the code, its comments and every product text.** No radio maker or model name.
The two serial CAT command sets are named here by their frequency-reply width: **set N9** (the `FA` reply carries 9
digits; the station radio's family) and **set N11** (11 digits). The station radio's CAT reference manual is the source
for set N9 (QA has the link; it is not cited here because its file name carries a model number). The two source files
this sprint touches that already carry maker names in comments (`SerialCatConnection.cs`, `CatPollingService.cs`) are
cleaned in the same PR.
🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests plus QA's review are the acceptance. **No replay. No live
check: the station antenna is disconnected and nobody keys the radio** (durable fact). §5 says what that leaves unproven.

## 0. Evidence this rests on

### 0.1 Code on `origin/main` `b4cdb668` (Architect's reading; QA confirms in (k))

- **Serial CAT PTT never keyed the station radio (QA's finding, 2026-12-05).**
  `SerialCatConnection.cs:51-52` define `PttOnCommand = "TX;"`, `PttOffCommand = "RX;"`; `SetPttAsync` (`:273`) writes
  one of them, fire-and-forget. In set N9, `TX1;` keys (CAT TX on), `TX0;` unkeys, and **`TX;` is a READ** answered
  `TXn;` (0 = not transmitting, 1 = keyed by CAT, 2 = keyed by the radio itself); there is no `RX;`. So with
  `ptt.method = CatCommand` over serial CAT the daemon logged `PTT command sent` and the radio never keyed. This
  explains #213's 2026-10-05 addendum and #312's 2026-11-28 session (CAT PTT "dispatched many times", no keying; RTS
  worked) **without** needing any other cause, though #312's other cause (another program holding CAT) was also real.
  The same error is in `openspec/specs/cat-control/spec.md:49` and its two scenarios (`:93-101`), and in
  `SerialCatConnectionTests` (~L332-351). In set N11, `TX;` keys and `RX;` unkeys (today's commands are right there),
  and **`TX0;`/`TX1;` also KEY** (they pick the audio source). So the two sets must never be mixed up: a wrong
  detection would turn an unkey into a key.
- **The probe accepts anything.** `SerialCatConnection.ConnectAsync` (`:120`; remark at `:102`): any non-timeout reply,
  malformed included, counts as "the radio is present". `CatPollingService.cs:457` then logs `CAT connected via …`.
  The status `Connected` is only set after a valid poll (`:520`), but the log line and the operator's reading are not.
- **Messages point at the cable, not at the other program.** `CatPollingService.cs:487` (timeout at connect: "radio
  may be off or CAT cable disconnected") and `:568` (lost: "check the radio and CAT cable"). They reach the log only;
  the `cat_status` payload (`AppJsonContext.cs:118`) carries the state and no reason.
- **The CAT PTT gate.** `CatPollingService.SetPttAsync` (`:293`) throws `InvalidOperationException` when CAT is
  disabled or not connected; that reaches the QSO services' generic `catch (Exception)`, which logs an Error with a
  stack and aborts with "Internal error: InvalidOperationException" (#312's 22:05 lines). 🔴 **It also refuses an
  UNKEY when CAT is disabled**: switch CAT off during a CAT-keyed transmission and the release is refused.
- **`CatPttController.ForceReleaseAsync`** (watchdog) calls `SetPttAsync(false)` and only then `ReleaseTxLockOnce()`;
  a throw from the release skips the lock release (pre-existing; a read-back that throws would make it likelier).
- **One chokepoint for TX (#261).** `RigPttGuard` (`RigPttGuard.cs:47`) wraps whichever controller `Program.cs:656`
  selects, is always installed, and is what the QSO services and `POST /api/v1/ptt/test` (`WebApp.cs:1305`) call. It
  throws `PttRefusedException`, which both QSO services catch (`QsoAnswererService.cs:609`, `QsoCallerService.cs:613`)
  and turn into an abort to Idle whose reason reaches the page transcript (`main.js:2421`). Every TX audio playback is
  inside the three controllers, behind the guard; `NullPttController` (non-Windows) too.
- **Name collision.** The word "TX disabled" is taken: reason `tx-disabled` (`QsoAnswererService.cs:1756`,
  `QsoCallerService.cs:1410`) means *auto-answer off*, and the main page says "Enable TX first" (`main.js:1059`) for
  the auto-answer toggle. The new switch therefore gets a different name (§1 A1).
- **The PTT Test button and the endpoint look at the configured method, not the running one (#213).** `WebApp.cs:1312`
  reads `store.Current.Ptt.Method`; `settings.js:977` takes "live" from the last GET of the config. The controller is
  chosen once at startup (`Program.cs:656`).
- **A Settings page posts its whole `ptt` section from load time (#213).** `settings.js:419-425` (the form), posted
  through the overlay (`ConfigOverlay.cs`), so a tab loaded before a change elsewhere writes its old `ptt` back. This is
  QA's reading of #213's cause; it is not reproduced. `JsonConfigStore.cs:52` still says settings.js "never sends a
  ptt key" (stale).
- **#233.** `settings.js:818-823`: the configured capture id is kept only when the device list is empty; `:845-848`
  the output device the same; the save (`:1381-1387`) then posts `null`.
- **#189.** The three controllers read `AudioOutputDeviceId` at key-down (`AudioOnlyPttController.cs:107`,
  `CatPttController.cs:138`, `SerialRtsDtrPttController.cs:154`); `WasapiTxPlayer.cs:58` opens it by id and throws when
  the id is stale. `CaptureDeviceResolver.Resolve` (pure, table-tested, #187) works on `AudioDeviceInfo`, which is also
  what `IAudioOutputDeviceProvider.GetDevicesAsync` returns: it can be reused as it is.

## 1. Requirements (for the Developer, via QA)

New FR numbers after FR-133 (QA confirms on `main` when writing the change). `VERSION` 1.8 → 1.9 (user-facing),
REQUIREMENTS history row 1.95.

### Part A: one switch that stops all transmitting (#261, D1)

- **A1. Setting.** `tx.transmitAllowed`, bool, **default true**, as a `[JsonConstructor]` parameter with default `true`
  (D-WFC-001 pattern) so an old config file loads as allowed. Settings label **"Allow transmitting"** (checkbox), with
  one line under it: "Off: the daemon never keys the radio or plays TX audio, from any path." The name is the
  Architect's (the collision above); D1's behaviour is unchanged.
- **A2. Refusal at the chokepoint.** `RigPttGuard.KeyDownAsync` checks it **first**, before the interlock: off → log
  Warning once per refusal and throw `PttRefusedException("transmit-off")`; the inner controller is never called, no
  audio plays. `KeyUpAsync` is never refused.
- **A3. The Test button.** `POST /api/v1/ptt/test` answers 409 `{"result":"refused","reason":"transmit-off"}` when off,
  checked before the AudioVox early return, so the operator gets the same answer whatever the method.
- **A4. The main page.** `transmitAllowed` in the `status` frame / `GET /api/v1/status`; while false, a persistent line
  near the TX controls: **"Transmitting is switched off in Settings"** with a link to the setting. Engage, CQ and Resend
  stay clickable (the guard refuses and the transcript says why); not greying them keeps the change in one place.
- **A5. Startup log.** One Information line stating `tx.transmitAllowed` (true/false).
- **A6. `PttRefusedException`.** Its message no longer says "by the rig interlock"; it says "Transmit refused: {text}".
  The reason list grows (A2, B5, B6, F3). The page maps each reason to a sentence (§1 C3).

### Part B: serial CAT PTT that keys, confirms, and never sends the wrong unkey (D2)

- **B1. Command set from the probe.** `ConnectAsync` accepts only a **valid** frequency reply (`FA` + 8-11 digits that
  parse; see C1). The digit count fixes the connection's PTT command set **for the life of that connection object**
  (a reconnect builds a new one, `CatPollingService.cs:438`, and detects again):

  | `FA` digits | PTT command set | key | unkey | read-back |
  |---|---|---|---|---|
  | 9 | N9 | `TX1;` | `TX0;` | `TX;` → `TXn;` |
  | 11 | N11 | `TX;` | `RX;` | **none** (B4) |
  | 8, 10 | **none** | refused | nothing is sent | none |

  Frequency read and set are unchanged for every width, 8 and 10 included (they keep working as today).
- **B2. Unrecognised set = refuse, and send nothing.** With no PTT command set, `SetPttAsync(true)` throws
  `PttRefusedException("cat-ptt-unsupported")` without writing to the port; `SetPttAsync(false)` writes nothing and logs
  Debug. `UnkeyAfterConnectAsync` (FR-112) writes nothing for such a connection and logs one Warning per connect:
  "CAT PTT: this radio's command set is not recognised; use the serial RTS/DTR method." Never guess a command.
- **B3. Set N9 key with confirmation.** Under `_connectionLock`: write `TX1;`, then the read `TX;` with the same `\r`
  terminator the `FA;` poll uses, read up to `;` (500 ms timeout). `TX1` or `TX2` → keyed (log Information
  "PTT confirmed (TXn)"). `TX0`, a malformed answer or a timeout → write `TX0;` at once (same lock hold), log Warning, and
  throw `PttRefusedException("ptt-not-confirmed")`; no audio plays. The read-back happens before `LeadTimeMs` starts, so
  key-to-audio grows by one serial round trip (not measured; §6).
- **B4. Set N11.** Keys and unkeys with today's `TX;`/`RX;`, **no read-back** (the Architect's call: the set N11 status
  read is an `IF;` field at a fixed position that nobody here can test on a radio; a wrong position would fail every TX
  or confirm falsely). Each key-down logs Information "PTT sent, not confirmed (no read-back for this command set)", and
  the page shows the same in the TX status line. D3's "confirmed by read-back" therefore holds for set N9 only; say so in
  the spec change.
- **B5. Unkey is never refused and always written first.** `SetPttAsync(false)` drops the `Cat.Enabled` check: if a
  connection exists it writes the unkey of **that connection's** set. For set N9 it then reads `TX;`: `TX0` → Information
  "PTT release confirmed"; `TX1` → write `TX0;` once more and read again, still `TX1` → log **Error** "the radio may
  still be transmitting" and push it to the page (C2); `TX2` → Warning "the radio is transmitting by itself (not by
  CAT)"; timeout/malformed → Warning. **The read-back on the release path never throws.** Only a failed write (port
  gone) throws. No connection at all → Warning (nothing can be sent), no throw.
- **B6. Gate refusals become refusals.** CAT disabled or not connected on a key-down → `PttRefusedException("cat-off")`
  / `("cat-not-connected")`, so the QSO aborts through the refusal path with a sentence, not "Internal error".
- **B7. The controller's release path.** `CatPttController.KeyUpAsync`, `ForceReleaseAsync` and `DisposeAsync` release
  `_txLock` in a `finally`, so a throw from the unkey write can no longer leave the lock held. The watchdog still forces
  the unkey exactly as today (B5 makes that write unconditional).
- **B8. Wrong-set safety, mechanically.** No code path may choose a command set from anything but the connection's own
  validated probe reply; there is no setting for it and no default. The set N9 unkey `TX0;` is only ever written on a
  connection whose probe returned 9 digits.

### Part C: CAT and PTT failures on the page (#312, D3)

- **C1. "Connected" means the radio answered.** `ConnectAsync` throws on a reply that is not a valid frequency reply
  ("the port answered, but not with a frequency reply"). `CatPollingService` logs "CAT port opened" after the probe and
  **"CAT connected"** only after the first valid frequency read (both connection types; the rigctld path keeps its own
  probe otherwise).
- **C2. A reason travels with the state.** `cat_status` gains `reason` (string or null): the operator sentence for the
  last failure, cleared on the next `Connected`. Shown on the main page next to the CAT indicator (text, not only a
  tooltip) and on the Settings CAT tab next to the Retry button. Sentences (brand-neutral; "another program" first,
  because #312's cause was another program holding CAT):

  | condition | reason sentence |
  |---|---|
  | open fails, access denied | "The port is in use by another program. Close the other program that uses the radio's CAT, then Retry." |
  | open fails, port not found | "Port {port} was not found. Check the cable and the CAT port setting, then Retry." |
  | no reply at connect, or lost in a session | "The radio does not answer. Another program may be using the radio's CAT; otherwise check that the radio is on, the cable and the baud rate. Then Retry." |
  | reply that is not a frequency reply | "Something answered, but not with a frequency. Another program may be using the radio's CAT, or the port or baud rate is wrong. Then Retry." |
  | B5's "may still be transmitting" | "The radio may still be transmitting. Check it now." |

  The log lines at `CatPollingService.cs:487` and `:568` get the same order of causes.
- **C3. Refused TX on the page.** Every `PttRefusedException` reason maps to a sentence on the main page (the transcript
  abort line, as today, but in words) and on the Settings Test badge: `transmit-off` → "Transmitting is switched off in
  Settings"; `cat-off` → "CAT is off: turn it on in Settings, CAT tab"; `cat-not-connected` → "CAT is not connected"
  + C2's reason; `cat-ptt-unsupported` → "This radio's CAT PTT commands are not recognised: use the serial RTS/DTR
  method"; `ptt-not-confirmed` → "The radio did not confirm PTT: nothing was transmitted"; `output-device-missing` (F3)
  → "The TX audio device was not found: choose it again in Settings, Audio tab"; the interlock reasons keep their text.
- **C4. A short setup note** on the Settings CAT tab and PTT tab (static text, brand-neutral, four lines at most): CAT
  and PTT are separate settings; only one program at a time can use the radio's CAT; the CAT-command PTT method works
  with radios whose frequency reply has 9 digits (confirmed) or 11 digits (not confirmed); otherwise use serial RTS/DTR,
  preferably on a port other than the CAT port (FR-112's advice).
- **Out (D3):** automatic reconnect when the port returns; a separate non-transmitting Test button.

### Part D: the running PTT method, and a save that cannot rewrite it (#213)

- **M1. Running method in status.** `GET /api/v1/status` (and the `status` frame) gains `pttMethodRunning`: the method
  `Program.cs` actually registered (after the selector's fallback). Settings PTT tab shows "Running now: {method}"; when
  the saved method differs: **"Restart the daemon to use {saved}"** with the existing restart link.
- **M2. Test follows the running method.** `POST /api/v1/ptt/test` decides "nothing to test" from the running method,
  not from `store.Current.Ptt.Method`; `settings.js` takes `_livePttMethodIsAudioVox` from `pttMethodRunning`.
- **M3. The save sends `ptt` only when the operator changed it.** `settings.js` compares the PTT fields with their
  load-time values and includes the `ptt` key only if one differs. A tab opened before a change elsewhere can then no
  longer write its old method back on an unrelated save. The payload-shape fixture marks `ptt` as conditional.
- **M4. The log names the change.** `ConfigChangeSummary` writes `ptt.method (A->B)`, like `cat.enabled (false->true)`,
  so a future occurrence is readable from the log.
- **M5.** Fix the stale comment at `JsonConfigStore.cs:52`.

### Part E: a configured device the list does not show is kept (#233)

- **E1.** When the configured capture id is not among the listed devices (any list length), add an option
  **"{id} (not in the current device list)"**, select it, and post the id and friendly name unchanged on save. The
  same for the output device. An explicit "(none)" choice by the operator still clears it.
- **E2.** `audioOpaqueFields` is then not needed for this case; keep or remove it, but the D-LINUX-001 empty-list
  behaviour must stay.

### Part F: the TX output device found again by name (#189)

- **F1. Where.** In `RigPttGuard.KeyDownAsync`, after A2 and the interlock, **before** the inner controller (so PTT is
  never asserted for a device that is not there). Skipped when `AudioOutputDeviceId` is null (Windows default device,
  as today).
- **F2. How.** Enumerate the output devices (`IAudioOutputDeviceProvider`) and call **`CaptureDeviceResolver.Resolve`
  as it is** (rename it to a neutral name only if it costs nothing; no behaviour change):
  `UseConfigured` → go on; `Adopt` → persist the new id through `IConfigStore.SaveAsync`, log Warning "TX audio device
  id changed; using {name} with its new id", go on; `NotFound` / `Ambiguous` → refuse `output-device-missing`;
  `CannotResolve` (empty list, or no friendly name) → go on with the configured id as today (an enumeration failure
  never blocks TX by itself).
- **F3.** Never re-resolve an id the operator just set (same rule as #187).

## 2. Tests (unit only; the Developer writes them; fake ports, fake clock, `Q`-calls only)

| id | arrange | assert |
|---|---|---|
| T1 transmit switch | `transmitAllowed` false; QSO key-down, CQ, engage reply, auto-answer reply, Resend, ptt/test (each method incl. AudioVox) | `PttRefusedException("transmit-off")` / 409 `transmit-off`; inner controller never called; no audio played; KeyUp still passes |
| T2 config default | config file without the key; with `false` | loads `true`; loads `false`; the overlay keeps it on an unrelated save |
| T3 set detection | probe replies with 9, 11, 8, 10 digits | sets N9, N11, none, none; frequency read works for all four |
| T4 probe validity | probe replies `?;`, `XY1;`, `FA12A;`, timeout | `ConnectAsync` throws (not connected); timeout as today |
| T5 N9 key confirmed | key-down, read-back `TX1;` (and `TX2;`) | bytes on the port exactly `TX1;` then `TX;\r`; confirmed |
| T6 N9 key not confirmed | read-back `TX0;`, `?;`, timeout | `TX0;` written after; `ptt-not-confirmed`; no audio |
| T7 N9 release | read-back `TX0;`; `TX1;` twice; `TX2;`; timeout | as B5; never throws; Error + C2 reason on `TX1` twice |
| T8 N11 | key-down, key-up | `TX;` then `RX;`; no read; "not confirmed" logged |
| T9 never the wrong unkey | for each set: key-down, key-up, watchdog trip, dispose, reconnect-unkey | the only PTT bytes ever written are that set's; set none writes no PTT byte at all |
| T10 unkey not refused | CAT disabled while keyed, then key-up | the unkey is written |
| T11 lock release | the unkey write throws in KeyUp, ForceRelease, Dispose | `_txLock` is free afterwards |
| T12 gate refusals | CAT off; not connected | `cat-off` / `cat-not-connected` as `PttRefusedException`; the QSO aborts with that reason (no Error with stack) |
| T13 cat_status reason | each row of C2's table | the payload's `reason`; cleared on the next Connected; "CAT connected" logged only after a valid poll |
| T14 running method | config CatCommand, running SerialRtsDtr | `pttMethodRunning` = SerialRtsDtr; the Test endpoint uses it |
| T15 stale page (JS) | payload built with the PTT fields unchanged; with one changed | no `ptt` key; `ptt` key present |
| T16 #213 reproduction (C#) | store `ptt.method` = A; a body with `ptt.method` = B from a stale page; a body without `ptt` | the first rewrites to B (documents the old risk); the second keeps A |
| T17 change summary | method A → B | `ptt.method (A->B)` |
| T18 device not listed (JS) | non-empty list, configured capture id not in it; same for output; operator picks "(none)" | synthetic option selected, id and name posted unchanged; null posted |
| T19 output resolver | id present; stale id + unique name; stale + no match; stale + two matches; empty list; null id | go; adopt + persisted + Warning; `output-device-missing` before the inner controller; same; go; skipped |
| T20 regression | existing CAT, PTT, guard, QSO, config-overlay, settings payload and web suites | green (the old `TX;`/`RX;` tests are rewritten, not deleted) |

## 3. QA steps

- **(k) review:** grep every FILE:LINE in §0.1 on `b4cdb668`; read set N9's `TX` entry in the manual yourself (key,
  unkey, read answer, and whether a set command answers anything); check that `\r` after the `TX;` read is what the
  `FA;` poll does; confirm the reason name `transmit-off` does not collide with anything else.
- **P1:** the OpenSpec change (suggested name `tx-safety-sprint`): amend `cat-control` (the PTT requirement and its
  scenarios), `configuration`, `tx-state-indicators`, and FR-056/FR-112 wording where they say `TX;`/`RX;`;
  `tasks.md`; the handoff (no local ASan/UBSan/fuzz). Branch off `origin/main`. NFR-019 grep of the whole diff,
  comments included.
- **P2:** HK-039 review, NFR-021 grep, the unfiltered suite, `pre_merge_check.py` in a NEW worktree before the push.
  One combined PR.

## 4. What stays as it is

- The rig interlock's conditions, the 20 s PTT watchdog, the lead/tail times, FR-112's unkey-after-connect (now with
  the right bytes), the rigctld connection's PTT (`\set_ptt` with `RPRT` check).
- The RTS/DTR and AudioVox controllers, apart from the guard in front of them.
- The frequency poll, the tune command and the digit-width rules.
- The decoder: no `native/` change, no shim bump, no new era.

## 5. No live check, and what that leaves open

The antenna is disconnected and nobody keys the radio, so nothing here is tried on the radio. Unproven until he next
chooses the CAT-command PTT method with an antenna connected (his choice, not part of this sprint): that set N9 keys on
`TX1;` and answers the `TX;` read as the manual says, and the key-to-audio delay of B3. The daemon now refuses to play
audio unless the radio confirms, so a wrong reading of the manual shows as a refusal with a sentence, not as a silent
non-transmission.

## 6. Limits, stated in the report

- **Set N11 is not confirmed** (B4) and has never been tried on a radio here.
- **Widths 8 and 10 get no CAT PTT** (refused, B2), although some such radios may use set N9's commands. Adding them
  needs a manual and a radio.
- **The read-back adds one serial round trip** before audio starts (B3); not measured.
- **M3 protects only the `ptt` section.** Other sections a stale tab posts are still written back (the overlay rule);
  a general stale-page guard (a config revision checked on save) is not in this sprint.
- **Why #213's daemon ran RTS while the file said CAT on 2026-10-05 is still not established**; M3 removes the likeliest
  path and M4 makes the next occurrence readable.
- **F's enumeration runs on every key-down with a configured output id** (Windows only; non-Windows has no TX). Not
  measured.

## 7. Decisions

- **D1 (#261), D2 (serial CAT PTT), D3 (#312 scope):** the Captain, 2026-12-05, "all recommended" (QA's wording):
  - D1: one "TX enabled" setting, Settings checkbox, default ON; when off every transmit path and the PTT Test button are
    refused, and the main page says so.
  - D2: the command set from the radio's frequency-reply width (9 = the station radio's family, 11 = the other),
    then read the TX state back to confirm keying; an unrecognised reply = refuse to transmit; no new setting.
  - D3: IN = refused TX and CAT errors on the page; "connected" only after a valid frequency reply; PTT confirmed by
    read-back; "another program may be using CAT" in the error; a short setup note. OUT = auto-reconnect; a separate
    non-transmitting Test button.
- **The Architect's calls, open to his veto:** the name `tx.transmitAllowed` / "Allow transmitting" (the collision with
  "Enable TX" = auto-answer); set N11 keeps its commands but gets no read-back; widths 8 and 10 refused for PTT, kept for
  frequency; a release read-back that never throws; the unkey no longer refused when CAT is disabled; output-device
  resolution in the guard, before PTT; `ptt` sent only when changed.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| TS1 | QA's (k) finds every §0.1 FILE:LINE holds on `b4cdb668` | 0.80 | C |
| TS2 | QA's (k) reading of the manual agrees with §0.1 on all of key, unkey and the read answer | 0.85 | C |
| TS3 | T9 (never the wrong unkey) and T11 (lock release) pass on the Developer's first commit | 0.70 | C |
| TS4 | When he first uses CAT-command PTT with an antenna, set N9 keys and confirms on the first try. **Scored only then.** | 0.70 | H |

## 9. QA's (k) review, 2026-12-05 14:41Z: accepted, three additions accepted by the Architect

TS1 and TS2 HIT (§0.1 refs hold on `b4cdb668`; manual: set `TXP1;`, read `TX;`, answer `TXP1;`, 2 answer-only).
`TX;\r` matches the `FA;\r` poll. The manual does not say what a set command answers. Next FR = FR-134, history 1.95,
VERSION 1.9.

- **K1 (B3, safety):** once the key command is written, **every** exit that is not a confirmation (cancellation,
  port `IOException`, anything) writes the unkey (`TX0;`; set N11 `RX;`) before the exception leaves, with
  `CancellationToken.None`. Nothing else would unkey at that point: `_pttAsserted` is still false and the watchdog is
  not armed. Test: T6 gains "cancelled during the read" and "IOException on the read".
- **K2 (B3/B5):** discard the input buffer before the `TX;` read, as the poll does before `FA;`, so a stale reply
  cannot confirm. A late `?;` to the set command then shows up as a malformed answer: unkey and refuse (safe side).
- **K3 (E1):** with the synthetic option, the saved friendly name is the **stored** one, never the option's label
  (F2 matches on it). T18 asserts it.
- **Note, no change:** a `TX2` answer after `TX1;` counts as confirmed (the radio is keyed, from its own side).

## 10. Amendment after the live failure on `31f10b78` (Architect, 2026-12-05): no `\r` on any serial CAT command

**What failed (QA, live, no keying):** with serial CAT and the CAT-command PTT method, the first frequency poll after
the unkey-on-connect read `?` and the link dropped, 3/3. **The cause was B3's `TX;\r`, the Architect's error.**
`CatPollingService.cs:48-75` already documented that the `\r` draws a late `?;`.

**QA's read-only byte probe** (station radio, 9600 8N1, read commands only; nothing keyed):

| sent | answer | n |
|---|---|---|
| `FA;` | `FA007074000;` | 3/3 |
| `TX;` | `TX0;` | 3/3 |
| `FA;\r` | `FA007074000;?;` | 3/3 |
| `TX;\r` | `TX0;?;` | 3/3 |
| `TX;\r`, read to the first `;`, then at once `FA;\r` | `;?;`: **the FA command is lost** | 3/3 |
| `TX;` first, then `FA;\r` | FA answered normally | 3/3 |
| `FA;\r`, read to the first `;`, then at once `TX;` | nothing or `;`: **the TX; is lost** | 5/5 |
| `FA;` first, then `TX;` | `TX0;` | 5/5 |

So the radio treats the `\r` as a command and **swallows the next command written right after it**. That is why
`TX;\r` broke the next poll. It also means today's `FA;\r` poll and probe can swallow a PTT command written straight
after them: a key (a spurious `ptt-not-confirmed`) or, worse, **an unkey (TX0; lost)**. Skipping `?` replies cannot
recover a swallowed command.

**Amendment (replaces the `\r` in B3 and the `\r` in the FA poll and the connect probe):**

- **A10.1** No serial CAT command carries a `\r`: the probe `FA;`, the poll `FA;`, the PTT read `TX;`, the sets
  (`FA<Hz>;`, `TX1;`, `TX0;`, `TX;`, `RX;`) as today. `CatCommand = "FA;"`. The "some firmware needs the CR" comment is
  unverified and is removed. The Captain is the only user, and this probe shows his radio answers `FA;` cleanly.
  `PostConnectSettleDelay` stays at 150 ms (harmless); its comment is rewritten to "settle after open", without the
  `\r` story.
- **A10.2** The reader skips a lone `?` or empty reply and reads on within the same 500 ms deadline, for the poll and
  the `TX;` read. A skipped reply never counts as a frequency or a confirmation. If no valid answer arrives, the
  outcome is a timeout: the poll fails as today, and the set N9 key gets unkey + `ptt-not-confirmed` (K1 unchanged).
- **A10.3** **Release retry on an unusable read-back** (QA's question: yes). After `TX0;`, a timeout or a malformed
  answer gets one more `TX0;` and one more read, as for `TX1`. Still `TX1` or still unusable: Error "the radio may
  still be transmitting" plus the C2 page reason. `TX0;` repeated is harmless. The release path still never throws
  because of a read.
- **A10.4** `CatPollingService.CreateConnection` / `RigModelFactory.Create` pass the logger factory, so B3/B5's lines
  exist in production. A test asserts that the production construction path gives the connection a logger.
- **Tests added:** T21 the bytes on the port contain no `\r` for the probe, poll, read and every set. T22 a fake port
  that answers a `\r` with `?;` and **drops the next command** (the probe's behaviour): with A10.1 the sequence unkey,
  read, poll, key, read, release succeeds with no lost command. T23 a late `?;` before a valid reply: skipped, no link
  drop, no false confirmation. T24 the A10.3 release retry (timeout, then `TX0;`; timeout twice gives an Error). T25 the
  logger (A10.4). Rewrite the existing tests that assert `FA;\r`.
- **The live check QA ran is repeated on the fixed build** (read and unkey only, as before: connect, unkey on connect,
  then polls for a few minutes with no drop). Reported, not a gate. Still no keying (antenna off).

## 11. Amendment: the release read-back waits for the radio to come back (`20d828dc`, live, QA)

**Seen (QA):** connect, unkey-on-connect and the link were fine. The key was confirmed `TX1` 3/3 (PTT Test). The
read right after our own `TX0;` answered **`TX2` 3/3**, so the daemon logged "transmitting by itself"; the radio reads
`TX0` when idle. Inference, not proven: the radio is still switching back to receive a few ms after `TX0;`. B5 read
once and drew a conclusion; that is the defect.

**Amendment (replaces B5's single read and A10.3's immediate retry with one window):**

- **A11.1** After our own unkey, read `TX;` at once and then **every 100 ms for up to 1000 ms**, until `TX0`.
  `TX0` at any read = release confirmed. Log Information "PTT release confirmed after {ms} ms": that number is the
  data the window is checked against later.
- **A11.2** During the window: a `TX2` read is only waited on. The first `TX1` or unusable read (timeout, malformed)
  gets one more `TX0;` (A10.3's retry, once per release) and the window goes on.
- **A11.3** At the end of the window, no `TX0`:
  - last read `TX1` or unusable → **Error** "the radio may still be transmitting" + the C2 page reason;
  - last read `TX2` → **Warning** + page reason **"The radio reports it is transmitting by itself (not by CAT).
    Check it now."** Yes, a page alert: a radio on the air after our unkey is exactly what the operator must see.
- **A11.4** The window runs under `_connectionLock`, never throws, and is the same for KeyUp, the watchdog's forced
  release, Dispose and the unkey-on-connect (which normally reads `TX0` at once). The release's end is delayed only
  when the radio is slow, by 1 s at most, well before the next own slot.
- **1000 ms / 100 ms are decision values** (not measured). A11.1's logged times will show whether they fit.
- **T26** (fake clock and port): `TX2, TX2, TX0` gives confirmed, no warning, time logged. `TX2` throughout gives a
  Warning + page reason at 1000 ms. `TX1` then `TX0` gives one extra `TX0;` and confirmed. Timeout then `TX0` gives one
  extra `TX0;` and confirmed. `TX1` throughout gives one extra `TX0;` only, then the Error + page reason. Never throws
  in any of them.

**Outcome (Captain, via QA):** the radio went straight back to receive. So `TX2` right after `TX0;` was the
switch-back, as inferred, and §11 stands.

## 12. Part G: the daemon restart and a live CAT switch must not leave CAT dead (Captain: "include the restart problem in the sprint")

**Evidence (QA, today's logs, CAT = RigCtld with the daemon-launched rigctld):** every page **Restart Daemon** (4 of 4)
goes the same way:
1. The new instance logs ERR "rigctld launch skipped: 127.0.0.1:4532 is already listening" (the OLD instance's child,
   still up).
2. It logs "CAT connected via RigCtld" (to that old child).
3. 1-3 s later: "radio connection lost … forcibly closed" (the old instance stopped its child).
4. A few seconds on: "rigctld started" (the new child).
5. **No reconnect.** CAT stays Error until a manual Retry.

Same overlap on a live switch RigCtld → SerialCat: "Access to the path COM6 is denied", because the CAT loop reopens
before the rigctld child that holds the port is gone ("did not close within 2 s; killing it" about 1 s later).

**Code, at QA's `3b4a5453`:**
- `RigctldSupervisor.cs` (start branch, ~L250-256) raises `ChildRestarted` only `if (_everStarted)`, so never for the
  instance's first child: that is step 5.
- The port probe (~L226-240) treats the old instance's child as a foreign rigctld (`PortInUse`, re-probed every 5 s):
  that is steps 1-2.
- `Program.cs:1095` already knows the instance is a relaunch (`RelaunchedFromPid`), but only the HTTP bind uses that.
- `CatPollingService.OnChildRestarted` (~L136) only sets `_retryRequested`, which only the suspended state consumes; a
  healthy link is not touched.

**Requirements:**
- **G1. Every start of our own child is announced.** Drop the `_everStarted` gate: the supervisor raises the event
  (rename it `ChildListening` if cheap, doc updated) once the new child listens, first start included.
  `OnChildRestarted` is unchanged: a suspended CAT link reconnects by itself, a healthy one is left alone. This alone
  fixes step 5.
- **G2. A relaunched instance does not touch the radio until the instance it replaces has exited.** With
  `RelaunchedFromPid` set, the rigctld supervisor's first probe or launch and the CAT loop's first connect wait until
  that PID has exited, **at most 15 s** (a decision value; the old instance's shutdown includes the 2 s rigctld close
  grace and a kill). After the timeout they go on as today, and G1 still recovers. Log once: "waiting for the previous
  instance (PID n) to exit before using the radio". This removes steps 1-3: no ERR line, and no false
  "connected" / "lost" pair at every restart (#312's point: what the log and page say must be true).
- **G3. A live CAT switch waits for the old rigctld child to go.** When the CAT loop reconnects after a config change
  and the new transport is not RigCtld, it waits while the supervisor still has a child (state `Starting`, `Running`
  or `Restarting`), **at most 5 s**, before opening the port. Still denied after that: C2's "in use by another
  program" sentence, as today.
- **Tests (fake clock, fake port probe, fake process):**
  - **T27:** the first child start raises the event once it listens; a start that never listens raises nothing.
  - **T28:** CAT connected, then lost (suspended), then the event: it reconnects with no Retry. With a healthy link,
    the event changes nothing.
  - **T29:** with `RelaunchedFromPid` of a live fake process, no port probe, no launch and no CAT connect happen until
    it exits. A process that never exits: they go on at 15 s.
  - **T30:** switch RigCtld → SerialCat with the child still `Running`: the serial open waits until the state leaves
    it, then opens once, with no denied error. A child that never goes: the open is tried at 5 s.
- **Live check (reported, not a gate; restarts only, no keying):** two page restarts with RigCtld. CAT reconnects by
  itself, with no ERR line and no "connection lost". Then one live switch RigCtld → SerialCat with no denied error.
- **QA's second item** (the Settings CAT status not updating while the page is open, under C2): no objection.

*Architect. Docs only; `src/`/`native/` diff empty.*
