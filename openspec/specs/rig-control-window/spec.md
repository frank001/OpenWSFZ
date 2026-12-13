# rig-control-window Specification

## Purpose
TBD - created by archiving change radio-control-window. Update Purpose after archive.
## Requirements
### Requirement: The capability parser reads every level, function and discrete list as whole tokens

`\dump_caps` SHALL still be parsed once per connect. `RigCapabilities` SHALL additionally carry the get-level and set-level names with their `min..max` ranges, matched as whole tokens (so `RF(`, `RFPOWER(` and `RFPOWER_METER(` are three different names and none is taken for another), the get-function and set-function names, and the dB lists of the `Preamp:` and `Attenuator:` lines. A malformed line SHALL make only that control unsupported, with one Warning, and SHALL NOT fail the connect.

#### Scenario: No prefix confusion

- **WHEN** a dump lists `RF(`, `RFPOWER(`, `RFPOWER_METER(` and `RFPOWER_METER_WATTS(` with different ranges, `Preamp: 10dB 20dB`, `Attenuator: 12dB` and `Get functions: NB NR`
- **THEN** each name SHALL carry its own range, the preamp list SHALL be 10 and 20, the attenuator list SHALL be 12, and both functions SHALL be present

#### Scenario: A malformed line

- **WHEN** one level line is malformed
- **THEN** that control SHALL be unsupported, one Warning SHALL be logged and the connect SHALL succeed

### Requirement: Only an allow-list of controls is read or set; everything else is ignored

The core SHALL read or set only these controls. **Transmit:** RF power and mode (step 1's endpoints), the keyed state (from the PTT key state, with no CAT command), output power (`RFPOWER_METER_WATTS`, falling back to `RFPOWER_METER` as a fraction), SWR and ALC, the last three being read only while keyed. **Receiver:** the S-meter (`STRENGTH`, read only while not keyed), preamp (`PREAMP`), attenuator (`ATT`), noise blanker (function `NB`), noise reduction (function `NR`), AF gain (`AF`) and RF gain (`RF`). Every other Hamlib level or function SHALL be ignored even when the radio lists it. A control SHALL be supported when its name is in the matching capability list (get for reads, set for sets); an unsupported control SHALL be null in the API and hidden in the window, and a tab with nothing supported SHALL be hidden. Receiver sets SHALL be allowed while keyed; step 1's refusal of a mode set while keyed, the power cap and the interlock SHALL be unchanged.

#### Scenario: A listed control outside the allow-list

- **WHEN** the radio also lists `MICGAIN`, `COMP`, `VOX` and `TUNER`
- **THEN** `GET /api/v1/rig/controls` SHALL expose none of them, and `POST /api/v1/rig/level` with `MICGAIN` SHALL answer 422 `not-allowed` with no command sent

### Requirement: The extra controls are read only while a window holds a 5 s lease, and with no lease polling is exactly step 1's

Each `GET /api/v1/rig/controls` SHALL renew a lease of 5 s on a monotonic clock. With no lease the commands of each poll, their order and their count SHALL be exactly step 1's. With a lease, after step 1's reads in each poll: when keyed, the three transmit meters; when not keyed, `STRENGTH`; and the six receiver settings on the first poll of a lease, on every fifth poll after it, and right after any set as its read-back. The conversion of the power range to watts (`power.minWatts`, `power.maxWatts`) SHALL run only under a lease: on its first poll, and again when the mode or the band of the dial frequency differs from the one it was converted for. Every extra command SHALL keep step 1's rules: its own lock acquisition, the 500 ms timeout and the discard of a late reply; a failed read SHALL null only its own field, be counted and never enter the connection-failure path. A PTT request SHALL wait for at most one in-flight command. The extra reads SHALL write no log line per poll.

#### Scenario: No lease

- **WHEN** `GET /api/v1/rig/controls` is not called for 10 polls
- **THEN** the rig SHALL receive exactly step 1's per-poll commands, in step 1's order

#### Scenario: A lease

- **WHEN** a lease is taken, then 6 polls pass not keyed, then 2 polls keyed, then the lease lapses
- **THEN** the first poll SHALL read the six receiver settings and `STRENGTH`; polls 2 to 5 `STRENGTH` only; the sixth the receiver settings again; the keyed polls the three meters and no `STRENGTH`; and after the lapse step 1's commands only

#### Scenario: Key-up during a meter read

- **WHEN** the transmitter is keyed, a lease is held, each meter read takes 400 ms and key-up is requested in the middle of a poll
- **THEN** `\set_ptt 0` SHALL reach the rig within one command time plus 100 ms

#### Scenario: A failing read

- **WHEN** the rig answers an error to `STRENGTH`
- **THEN** `strengthDb` SHALL be null for that poll, the failure SHALL be counted, the connection SHALL stay up and no failure-path line SHALL be written

### Requirement: `GET /api/v1/rig/controls` reports the controls from the last readings and sends no command

`GET /api/v1/rig/controls` SHALL be served from the daemon's last readings and SHALL send no CAT command; its only side effect SHALL be to renew the lease. It SHALL return `connected`, `canReport`, `keyed`, `stateAgeMs`, `capWatts`, `power` (`watts`, `fraction`, `minWatts`, `maxWatts`), `mode` and `modes`, `meters` (`outputWatts`, `outputFraction`, `swr`, `alc`, `strengthDb`) and `receiver` (`preampDb`, `preampOptions`, `attDb`, `attOptions`, `nb`, `nr`, `af`, `afRange`, `rf`, `rfRange`). Every field SHALL be null when unsupported or unread. With `SerialCat`, or when the link cannot report, the reply SHALL be `canReport` false and nothing else.

#### Scenario: SerialCat

- **WHEN** the CAT model is `SerialCat`
- **THEN** the reply SHALL be `canReport: false`, no extra command SHALL be sent to the radio and the Radio button SHALL be disabled with its reason

### Requirement: `POST /api/v1/rig/level` and `POST /api/v1/rig/func` validate in the daemon, set, read back and log

`POST /api/v1/rig/level` with `{ "name", "value" }` (names `PREAMP`, `ATT`, `AF`, `RF`) SHALL answer 400 for a malformed body, 422 `not-allowed` for a name outside the allow-list (no command sent), 409 for `not-connected` or `not-settable`, 422 `out-of-range` or `not-a-step` (no command sent), and otherwise SHALL set the level, read it back and return `{ name, readBack }`. A preamp or attenuator value SHALL be 0 or one of the capability's dB list; an AF or RF value SHALL be within the set-level range. `POST /api/v1/rig/func` with `{ "name", "on" }` (names `NB`, `NR`; `on` a JSON boolean) SHALL follow the same pattern. Step 1's endpoints and the status fields SHALL be unchanged. Every set SHALL be logged once in UTC with the source `api`, the control name, the requested value, the read-back and the outcome.

#### Scenario: Sets

- **WHEN** `PREAMP 10` (listed), `PREAMP 15`, `ATT 12`, `AF 1.5` and `NB on` are posted, and `PREAMP 10` again while the transmitter is keyed
- **THEN** the answers SHALL be 200 with a read-back, 422 `not-a-step` (no command), 200, 422 `out-of-range` (no command), 200, and 200 while keyed

### Requirement: The Radio window is a modal iframe like Settings, enabled only with CAT enabled and the `rigctld` link

The main page SHALL show a "Radio" link in the header navigation beside Settings that opens `/radio.html?embedded=1` in a fresh iframe inside its own modal dialog, with the same four close paths and the same API-key carrying as Settings; a middle click SHALL open it as a page. It SHALL be enabled only when `cat.enabled` is true and `cat.rigModel` is `"RigCtld"`, and otherwise disabled with a tooltip naming the reason; this SHALL be re-evaluated at page load and after Settings closes. The window SHALL have the tabs Transmit and Receiver as `role="tab"` buttons built from `/api/v1/rig/controls`, SHALL poll it about once a second while open (which is the lease) and SHALL stop on close. When the link is not connected or cannot report, one banner SHALL name the CAT status and the controls SHALL be disabled. **Transmit:** power as a slider and a number box limited to `[minWatts, min(maxWatts, capWatts)]` and sent on release (disabled until the range is known); mode as a select of `modes` (disabled with "not while transmitting" while keyed); a transmitting indicator; output power, SWR and ALC, greyed out with "shown while transmitting" unless keyed. **Receiver:** the S-meter in S-units (S0 to S9, then S9 plus dB; one pure function), greyed out while keyed; preamp and attenuator as selects including Off; NB and NR as toggles; AF and RF as sliders. Every set SHALL show its read-back or its error reason next to the control, and the window SHALL NOT show a value it sent unless the radio read it back. Focus SHALL move to the active tab on open and Escape SHALL close the window.

#### Scenario: The enable rule

- **WHEN** `cat.enabled` and `cat.rigModel` take each of their four combinations of enabled/disabled and `SerialCat`/`RigCtld`
- **THEN** the button SHALL be enabled only for enabled with `RigCtld`

#### Scenario: S-units

- **WHEN** the strength is -54, -6, 0 and 20
- **THEN** the S-meter SHALL read S0, S8, S9 and S9+20

#### Scenario: A tab with nothing supported

- **WHEN** no control of a tab is supported
- **THEN** that tab SHALL be hidden

