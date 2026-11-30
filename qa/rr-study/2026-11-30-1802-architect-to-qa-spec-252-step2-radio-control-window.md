# Architect to QA: issue #252, step 2. The Radio control window (Transmit and Receiver tabs), through `rigctld`

**Stamped:** 2026-11-30 18:02Z (`date -u` 18:02:27Z, when drafting began). **To: QA.** QA writes the OpenSpec change and
the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does the HK-039
review and the push. Branch `arch/radio-control-252-step2`, off `origin/main` `55bead5c` (local, docs only).

**The Captain, first-hand:**
- To QA, 2026-11-30 (relayed by QA, quoted): *"leave the branches until we have finished up gh #252. spec step 2"*.
- In the Architect's window, 2026-11-30, answering "which tabs should step 2 build?": **Transmit and Receiver**.
  Not chosen: **Tuner** (a tune start transmits a carrier outside any QSO) and **VFO / split / band** (overlaps the
  existing tune). Both stay out of step 2.
- His #252 comment, 2026-10-25: *"radio control should be a button on the main gui that opens a new iframe with the
  controls, tabulated, just like the settings page. the radio control button should be only enabled when a valid radio
  configuration is specified in the settings page for Radio Hardware."*

🔴 **NFR-019 (`REQUIREMENTS.md:342`) binds every artefact,** as in step 1. No maker or model name anywhere: code,
identifiers, comments, UI text, OpenSpec, docs, test names. Hamlib and its tokens (`STRENGTH`, `PREAMP`) may be named.

🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests and QA's review are the acceptance. One station walkthrough,
reported, not a gate (§5).

## 0. Evidence this rests on (all on `origin/main` `55bead5c`)

- **Step 1 is merged** (PR #321, v1.4, FR-111..FR-118). What step 2 builds on:
  - `IRigControl` (`RigControl.cs:32-54`): one command per call, 500 ms timeout (`RigctldConnection.RigControl.cs:16`),
    implemented by `RigctldConnection` only. `SerialCatConnection` does not implement it.
  - `RigCapabilities` (`RigControl.cs:12-18`) parses only `RFPOWER(` and the mode list
    (`RigctldConnection.RigControl.cs:125-156`). `RFPOWER(` is matched as a whole token so `RF(` (RF gain) is never
    taken for it (`:27-29`). Step 2 extends this parser.
  - `CatPollingService.RigControl.cs`:
    - each extra command takes `_connectionLock` on its own (`:116-137`), so a PTT request waits for at most one;
    - a failed extra read is counted and nulls the field, and never enters the connection-failure path (`:127-131`);
    - the per-poll reads today are mode, RF power and its watts conversion: 3 commands after the frequency read
      (`:139-167`);
    - the sets: power checks the cap **before** any command (`:241-246`) and reads back (`:270-281`); mode is refused
      while keyed (`:307-309`, decision D1) and validated against the rig's own list, because `rigctld` accepts
      anything (`:311-317`);
    - the UTC change log (`:179-202`, `:343-346`).
  - `IPttKeyState` (`RigControl.cs:114-118`), fed by the always-installed `RigPttGuard`: the keyed state, with no
    extra CAT command.
  - Endpoints `POST /api/v1/rig/power` and `/rig/mode` (`RigEndpoints.cs:34-77`), error body `{ "reason" }`
    (`:22-23`, `:80-89`).
  - `RigStatusFields` (`RigStatusFields.cs:9-15`) on `GET /api/v1/status` and the CAT event; the main page shows
    power and mode with `updateRigReadout` (`web/js/main.js:1359`, `:1924`).
- **The Settings window this copies** (`web/js/main.js:1998-2100`, `web/index.html:246-258`):
  - the nav link (`index.html:38`) opens `/settings.html?embedded=1` in a **fresh iframe** inside a modal `<dialog>`;
  - four close paths through one function;
  - an API key carried on the link (`main.js:1988-1993`);
  - `refreshConfigDerivedState()` runs after close (`main.js:1151`);
  - tabs are `role="tab"` buttons (`web/settings.html:30-58`).
- **The Captain's transceiver, Hamlib 4.7.2 `rigctl -m <his model> --dump-caps`** (Architect, read-only, no radio,
  2026-11-30 17:59Z; the model number is in QA's P0-station record, not repeated here per NFR-019). **Get level**
  includes:
  - receive: `PREAMP(0..20/10)`, `ATT(0..18/0)`, `AF(0..1)`, `RF(0..1)`, `STRENGTH(0..60/0)`;
  - transmit meters: `RFPOWER_METER(0..1)`, `RFPOWER_METER_WATTS(0..100)`, `SWR(0..5)`, `ALC(0..1)`;
  - `Preamp: 10dB 20dB`, `Attenuator: 12dB`;
  - **Get/Set functions** include `NB` and `NR`;
  - the meters are get-only (absent from **Set level**).
  - 🔴 **This is Hamlib's static table, not the radio.** Whether each read works on the real radio is P0-station (§4).
- **The earlier design notes** (Architect, 2026-10-26; the Captain's Hamlib decision 2026-11-13):
  - the window talks to the **core API only**, never to `rigctld` directly, so the cap, the interlock and the change
    log cannot be bypassed;
  - tabs are generic, built from the driver's capabilities;
  - "valid configuration" means a driver that can report is configured; the window shows "not connected" when the
    radio is off.

## 1. Hamlib facts this spec relies on (Hamlib 4.7.2; QA confirms in P0 against `rigctld -m 1`, as in step 1)

- `\get_level <NAME>` → one line, a number. `\set_level <NAME> <value>` → `RPRT 0`.
- `\get_func <NAME>` → `0` or `1`. `\set_func <NAME> <0|1>` → `RPRT 0`.
- **Units:**
  - `STRENGTH` is an integer in **dB relative to S9** (S9 = 0, S9+20 = 20, S0 ≈ −54);
  - `PREAMP` and `ATT` are in **dB** (0 = off);
  - `AF`, `RF` and `ALC` are fractions 0..1;
  - `SWR` is a ratio (1.0 = matched);
  - `RFPOWER_METER_WATTS` is watts.
- In `\dump_caps`, the `Get level:` and `Set level:` lines list `NAME(min..max/step)`, and the `Get functions:` and
  `Set functions:` lines list bare names. `Preamp:` and `Attenuator:` list the discrete dB steps.
- **`rigctld` does not validate a set** (step 1 P0: `RFPOWER 1.5` and a bogus mode both answered `RPRT 0`). The
  daemon validates every set.
- **Transmit meters read meaningfully only while transmitting.** In receive, P0 records what they return (0, or an
  error).
- Any contradiction found in P0: **stop and come back to me.**

## 2. Requirements (for the Developer, via QA)

- **S1 Capabilities, extended.** `\dump_caps` is still parsed once per connect. `RigCapabilities` gains:
  - the get-level and set-level **names with their ranges**, matched as **whole tokens** (the `RFPOWER(` rule of step 1
    applied to every name, so `RF(` ≠ `RFPOWER(` ≠ `RFPOWER_METER(`);
  - the get-func and set-func names;
  - the `Preamp:` and `Attenuator:` dB lists.
  - A malformed line degrades to "not supported" with one Warning; it never fails the connect.
- **S2 The control set: an allow-list in the core.** Only these are read or set. Every other Hamlib level or function
  is **ignored**, even when the radio lists it; that keeps out mic gain, compressor, VOX, monitor and the tuner.

  | Tab | Control | Hamlib | Read | Set | Validation of a set |
  |---|---|---|---|---|---|
  | Transmit | RF power | step 1's endpoint | ✅ | ✅ | step 1's (the cap first, then the range) |
  | Transmit | Mode | step 1's endpoint | ✅ | ✅ | step 1's (refused while keyed, D1; the radio's list) |
  | Transmit | Transmitting | `IPttKeyState` (no CAT command) | ✅ | — | — |
  | Transmit | Output power | `RFPOWER_METER_WATTS` | ✅ while keyed | — | — |
  | Transmit | SWR | `SWR` | ✅ while keyed | — | — |
  | Transmit | ALC | `ALC` | ✅ while keyed | — | — |
  | Receiver | S-meter | `STRENGTH` | ✅ while not keyed | — | — |
  | Receiver | Preamp | `PREAMP` | ✅ | ✅ | one of 0 and the `Preamp:` list |
  | Receiver | Attenuator | `ATT` | ✅ | ✅ | one of 0 and the `Attenuator:` list |
  | Receiver | Noise blanker | func `NB` | ✅ | ✅ | on/off |
  | Receiver | Noise reduction | func `NR` | ✅ | ✅ | on/off |
  | Receiver | AF gain | `AF` | ✅ | ✅ | within the set-level range |
  | Receiver | RF gain | `RF` | ✅ | ✅ | within the set-level range |

  - A control is **supported** when its name is in the matching caps list (get for reads, set for sets).
  - An unsupported control is null in the API and hidden in the window. A tab with nothing supported is hidden.
  - Output power falls back to `RFPOWER_METER` (a fraction, shown as %) when `RFPOWER_METER_WATTS` is not listed.
  - **Receiver sets are allowed while keyed.** They do not change the transmitted signal. D1 stays as it is for mode.
- **S3 When the extra controls are read: only while a window is open (the CAT wire budget).**
  - **Today:** 4 commands per 1 s poll (the frequency, then mode, power and watts; `CatPollingService.RigControl.cs:139-167`).
    The 13 controls above would add up to 10 more per poll, every second, for a window that is closed most of the time.
  - **The lease:** the window calls `GET /api/v1/rig/controls` (S4) about once a second. Each call renews a **5 s
    lease** (a decision value). With no lease, polling is exactly step 1's: same commands, same order, same count.
  - **With a lease, after step 1's reads in each poll:**
    - when keyed: the three transmit meters (3 commands);
    - when not keyed: `STRENGTH` (1 command);
    - the six receiver settings (`PREAMP`, `ATT`, `NB`, `NR`, `AF`, `RF`) are read on the **first poll of a lease**,
      on **every 5th poll** after that (front-panel changes show within about 5 s), and **right after any set** (as
      its read-back).
  - **Every extra command:**
    - keeps step 1's rules: its own lock acquisition, the 500 ms timeout, and the stale-reply discard after a timeout;
    - on failure, nulls only its own field, is counted, and never enters the connection-failure path.
  - **PTT:** a PTT request still waits for at most one in-flight command (T7 of step 1 stays green, and T-S5 below
    covers the keyed meter reads).
- **S4 API.**
  - **`GET /api/v1/rig/controls`** renews the lease. It is served from the daemon's last readings and **sends no CAT
    command itself**. It returns:
    - `connected` (bool) and `canReport` (bool);
    - `keyed` (bool);
    - `stateAgeMs`;
    - `capWatts`;
    - `power` `{ watts, fraction, minWatts, maxWatts }`. `minWatts` and `maxWatts` are converted once per connect
      and on a mode or band change (`power2mW` of the caps range), and are null when unknown;
    - `mode` and `modes[]`;
    - `meters` `{ outputWatts, outputFraction, swr, alc, strengthDb }`;
    - `receiver` `{ preampDb, preampOptions[], attDb, attOptions[], nb, nr, af, afRange, rf, rfRange }`.
    - Every field is null when unsupported or unread. With `SerialCat`, the reply is `canReport: false` and nothing
      else.
  - **`POST /api/v1/rig/level` `{ "name": "PREAMP"|"ATT"|"AF"|"RF", "value": <number> }`:**
    - 400 for a malformed body;
    - 422 `not-allowed` for a name outside the allow-list (no command sent);
    - 409 for `not-connected` or `not-settable`;
    - 422 `out-of-range` or `not-a-step` (no command sent);
    - otherwise it sets the level, **reads it back**, and returns `{ name, readBack }`.
  - **`POST /api/v1/rig/func` `{ "name": "NB"|"NR", "on": <bool> }`:** the same pattern.
  - **Step 1's endpoints and the status fields are unchanged.**
  - **Change log:** every set is logged in UTC with the source `window`; the extra reads in S3 log nothing per poll.
  - The power-set path in the window is step 1's endpoint, so the cap and its logging are unchanged.
- **S5 The window** (`web/radio.html` + `web/js/radio.js`), a copy of the Settings pattern:
  - **Button:** a **"Radio"** link in the header nav beside Settings (`index.html:38`), opening
    `/radio.html?embedded=1` in a fresh iframe inside its own modal `<dialog>`. It uses the same four close paths and
    the same API-key carrying as Settings. Middle-click opens it as a page.
  - **Enabled** only when `cat.enabled` is true **and** `cat.rigModel` is `"RigCtld"` (the only link that can report).
    Otherwise it is disabled with a tooltip naming the reason ("Radio control needs CAT enabled with the rigctld
    link (Settings, Radio Hardware)"). It is re-evaluated at page load and after Settings closes
    (`refreshConfigDerivedState`).
  - **Tabs:** `Transmit` and `Receiver`, as `role="tab"` buttons like Settings, built from `/rig/controls`. The window
    polls `/rig/controls` about once a second while open (which is the lease), and stops on close because the iframe
    is removed.
  - **Not connected** (`connected` false, or `canReport` false): one banner naming the CAT status; the controls are
    disabled.
  - **Transmit tab:**
    - power as a slider and a number box, limited to `[minWatts, min(maxWatts, capWatts)]`, sent on release;
    - mode as a select of `modes[]` (disabled with "not while transmitting" while `keyed`);
    - a transmitting indicator;
    - output W, SWR and ALC, shown while keyed and otherwise greyed out with "shown while transmitting".
  - **Receiver tab:**
    - the S-meter in S-units (S0..S9, then S9+dB; the conversion is one pure JS function with a test), greyed out
      while keyed;
    - preamp and attenuator as selects of their options (including Off);
    - NB and NR as toggles;
    - AF and RF as sliders.
  - **Every set** shows its read-back or its error reason next to the control. The window never shows a value it
    sent unless the radio read it back.
  - **Accessibility as Settings:** focus moves to the active tab on open, and Escape closes the window.
- **S6 What stays as it is.**
  - The interlock, the cap, D1 and D2 are unchanged.
  - Step 1's polling is byte-for-byte unchanged with no window open (T-S3).
  - `SerialCat` is unchanged.
  - Decoding is untouched: no `native/` change, no shim bump.
- **S7 Documents.**
  - The OpenSpec change is `radio-control-window`.
  - New FR numbers follow FR-118; QA assigns them.
  - `VERSION` is bumped per G9b (user-facing).
  - The operator guide gets a short section on the window: brand-neutral, saying what greys out and why.

## 3. Tests (the Developer writes them; a scripted fake `rigctld` as in step 1; no radio, no Hamlib needed)

| id | arrange | assert |
|---|---|---|
| T-S1 caps parse | a dump with `RF(`, `RFPOWER(`, `RFPOWER_METER(`, `RFPOWER_METER_WATTS(`, `Preamp: 10dB 20dB`, `Attenuator: 12dB`, `Get functions: NB NR`; and one with a malformed level line | each name with its own range, no prefix confusion; dB lists [10,20] and [12]; malformed → that control unsupported, one Warning, connect succeeds |
| T-S2 allow-list | caps also list `MICGAIN`, `COMP`, `VOX`, `TUNER`; `POST /rig/level {MICGAIN}` | `/rig/controls` exposes none of them; the POST returns 422 `not-allowed` and the fake received no command |
| T-S3 no lease = step 1 | no `/rig/controls` call for 10 polls | the fake receives exactly step 1's per-poll commands, in step 1's order |
| T-S4 lease reads | a lease taken; 6 polls not keyed; then keyed for 2 polls; lease lapses (fake clock past 5 s) | first poll reads the six receiver settings + `STRENGTH`; polls 2–5 `STRENGTH` only; the 6th poll the receiver set again; keyed polls read the three meters and no `STRENGTH`; after the lapse, step 1's commands only |
| T-S5 PTT latency with meters | keyed, lease held, the fake delays each meter read 400 ms; key-up requested mid-poll | `\set_ptt 0` reaches the fake within one command time + 100 ms (step 1's T7 rule) |
| T-S6 sets | `PREAMP 10` (listed), `PREAMP 15` (not a step), `ATT 12`, `AF 1.5`, `NB on`; and `PREAMP 10` while keyed | 200 with read-back; 422 `not-a-step`, no command; 200; 422 `out-of-range`, no command; 200; while keyed → 200 (receive sets are allowed) |
| T-S7 read failure | the fake errors on `STRENGTH` | `strengthDb` null for that poll, counted; connection stays up; no failure-path line |
| T-S8 SerialCat | `SerialCat` link | `/rig/controls` = `canReport: false`; the fake/serial sees no extra command; button disabled with its reason |
| T-S9 JS | the S-unit conversion (−54 → S0, −6 → S8, 0 → S9, 20 → S9+20); the button enable rule over the four `cat.enabled` × `rigModel` combinations; hiding a tab with nothing supported | as stated |
| T-S10 regression | the step-1 rig suites (T1–T17) and the existing CAT, PTT, WebApp and web suites | unchanged and green |

## 4. QA steps

- **P0 (in the (k) review):**
  - check §1 against `rigctld -m 1`: `\get_level` and `\set_level` for `PREAMP`, `ATT`, `AF`, `RF`; `\get_func` and
    `\set_func` for `NB` and `NR`; what the dummy returns for `STRENGTH` and the meters; and whether a bogus value
    is still accepted;
  - grep every FILE:LINE in §0 on `origin/main` `55bead5c`.
- **P0-station (the Captain's go; read-only; the radio on, in receive; no antenna needed):** with the daemon stopped
  (one owner of the port), run `rigctl` against his radio and record the reply of each **receive** read: `STRENGTH`,
  `PREAMP`, `ATT`, `AF`, `RF`, func `NB` and `NR`. Also record what the three transmit meters return **in receive**.
  - 🛑 **No set, no PTT.**
  - Any read that errors: that control ships unsupported for this radio. Report it to me; the design does not change.
- **P1:** the OpenSpec change `radio-control-window`, `tasks.md`, the handoff (no local ASan/UBSan/fuzz), on branch
  `feat/radio-control-252-step2` off `origin/main`.
- **P2:** HK-039 review, an NFR-019 grep of the whole diff, the unfiltered suite, and `pre_merge_check.py` before the
  push (HK-006). One combined PR.

## 5. One station walkthrough (reported, not a gate; the Captain's go)

About 15 minutes, on the merged build or the PR build, with the launch option on.

- **V1 Button:** disabled with `SerialCat` and its tooltip; enabled with `RigCtld`. The window opens and closes by all
  four paths.
- **V2 Receiver:** the S-meter moves with band noise. Preamp, ATT, NB and NR are toggled from the window and each
  read-back matches the front panel. Then each is changed on the front panel and shows in the window within about 5 s.
- **V3 Transmit, receive side:** power and mode set from the window (the cap still refuses a value above it, and the
  slider stops at the cap). The meters are greyed out.
- **V4 Transmit meters: only with an antenna and his go.** One normal QSO transmission, or the PTT test, at his usual
  power: output W, SWR and ALC show during the transmission. **Without an antenna, V4 is deferred** (like step 1's W4)
  and the unit tests stand.

## 6. Limits, stated in the report

- **The meters are what Hamlib's backend reports for this radio.** Their calibration (especially `RFPOWER_METER_WATTS`
  against a wattmeter) is not checked.
- **A front-panel change to a receiver setting shows within about 5 s,** not 1 s (S3's cadence, a decision value
  chosen to bound the wire load).
- **The window is modal, like Settings:** the main page keeps running behind it but cannot be clicked until it is
  closed. A non-modal panel is a later change if he wants one.

## 7. Decisions

- **Scope:** Transmit and Receiver. Decided by the Captain 2026-11-30. Tuner and VFO/split/band are out.
- **No other decision is owed.** The Architect's calls, open to his veto:
  - the S2 allow-list;
  - receiver sets allowed while keyed;
  - the 5 s lease and the 5-poll cadence;
  - the modal window (his "just like the settings page");
  - the enable rule (`RigCtld` + CAT enabled).

## 8. Predictions (blind; scored at the rulings)

Last time all four C calls hit (RADIO-252, Brier 0.129), and the ledger notes that C calls have been priced low. The
prices below are set higher for that reason.

| # | prediction | P | class |
|---|---|---:|:---:|
| PS1 | P0 on `rigctld -m 1` finds no contradiction of §1 | 0.80 | C |
| PS2 | P0-station: all seven receive reads (`STRENGTH`, `PREAMP`, `ATT`, `AF`, `RF`, `NB`, `NR`) answer without an `RPRT` error on his radio | 0.80 | C |
| PS3 | T-S5 (PTT latency with meters) passes on the Developer's first commit | 0.75 | C |
| PS4 | V2 shows a front-panel preamp change in the window within 6 s on the first walkthrough | 0.75 | C |

## 9. For QA, in order

1. The (k) review of this spec, with P0.
2. P0-station, on the Captain's go.
3. P1, the Developer, P2, then the V1–V4 walkthrough on his go (V4 only with an antenna).

*Architect. Docs only; `src/`/`native/` diff empty.*
