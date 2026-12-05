# rig-control Specification

## Purpose
TBD - created by archiving change radio-control-rigctld. Update Purpose after archive.
## Requirements
### Requirement: `cat.rigctldLaunch` lets the daemon start `rigctld`, and every default leaves today's behaviour unchanged

The configuration SHALL provide the block `cat.rigctldLaunch` with `enabled` (default `false`), `executablePath` (`""`), `modelNumber` (`0`, meaning not set), `rigPort` (`""`), `baudRate` (`0`, meaning Hamlib's default) and `extraArguments` (an empty list of strings). The daemon SHALL launch `rigctld` only when `cat.enabled` is `true`, `cat.rigModel` is `"RigCtld"`, `cat.rigctldLaunch.enabled` is `true`, the executable path exists and `modelNumber` is greater than 0. It SHALL pass `-m <modelNumber>`, `-r <rigPort>` when `rigPort` is not empty, `-s <baudRate>` when `baudRate` is greater than 0, `-T 127.0.0.1 -t <cat.rigctldPort>` and then each `extraArguments` entry as one argument, through an argument list and never through a shell. When the launch is enabled but a condition fails, nothing SHALL be launched and one Warning naming the reason SHALL be logged. `SerialCat`, and `RigCtld` without the launch block, SHALL keep today's behaviour exactly. The configuration post is an overlay: a body without the block SHALL leave it unchanged.

#### Scenario: Defaults

- **WHEN** the configuration has no `cat.rigctldLaunch` block
- **THEN** no process SHALL be started and no log line about the launch SHALL be written

#### Scenario: A valid launch

- **WHEN** every condition holds with `modelNumber` 1, `rigPort` empty, `baudRate` 0 and `extraArguments` `["-P","RIG"]`
- **THEN** the argument list SHALL be `-m 1 -T 127.0.0.1 -t <port> -P RIG`, each as its own element

#### Scenario: An enabled but invalid launch

- **WHEN** `enabled` is `true` and the path does not exist (or `modelNumber` is 0, or `cat.rigModel` is `"SerialCat"`)
- **THEN** nothing SHALL be launched and exactly one Warning with the reason SHALL be logged

### Requirement: A supervisor owns the child, restarts it with back-off, and never outlives or takes over

A hosted service SHALL start before `CatPollingService` connects and SHALL supervise the child. If the TCP port is already listening before the launch, it SHALL NOT launch, SHALL log one Error and report `PortInUse`, and SHALL never kill a process it did not start. An unexpected exit SHALL be logged at Warning with the exit code and the child restarted after 2 s, doubling to a cap of 60 s; the delay SHALL reset after 10 minutes of uptime. On daemon stop, on `enabled` becoming `false`, or on a change of any launch field, it SHALL close the child politely and kill it after 2 s; a launch-field change SHALL then start it again; when the transmitter is keyed, a stop or restart caused by a configuration change SHALL wait until it is unkeyed. The child SHALL NOT outlive the daemon, a crash of the daemon included. The state SHALL be one of `Disabled`, `Invalid`, `Starting`, `Running`, `Restarting`, `PortInUse`, with a restart count. The child's output SHALL go to the log at Debug, rate-limited.

#### Scenario: Three crashes

- **WHEN** the child exits three times in a row
- **THEN** the restarts SHALL follow after 2, 4 and 8 s, the count SHALL be 3, and after 10 minutes of uptime the next delay SHALL be 2 s again

#### Scenario: The port is already in use

- **WHEN** something listens on the `rigctld` port before the launch
- **THEN** no process SHALL be started, the state SHALL be `PortInUse`, one Error SHALL be logged and no process SHALL be killed

#### Scenario: The daemon dies hard

- **WHEN** the daemon's process is killed without cleanup
- **THEN** the child SHALL be gone within 5 s, on Windows and on Linux

### Requirement: A daemon restart and a live CAT switch do not leave CAT dead

The supervisor SHALL announce every start of its own child once the child listens, the first start included, so that a suspended CAT link reconnects without a manual retry; a healthy link SHALL be left alone. A relaunched instance SHALL NOT probe the rigctld port, launch a child or connect CAT until the instance it replaces has exited, for at most 15 s, and SHALL log that once. When a live CAT change selects a transport other than `RigCtld`, the daemon SHALL wait while the supervisor still has a child, for at most 5 s, before opening the serial port.

#### Scenario: Restart with a daemon-launched rigctld

- **WHEN** the daemon is restarted from the page with CAT on `RigCtld`
- **THEN** CAT SHALL be connected afterwards without a manual retry

#### Scenario: Switch from rigctld to the serial transport

- **WHEN** the operator saves the serial transport while the rigctld child is running
- **THEN** the serial port SHALL be opened after the child is gone, or after 5 s

### Requirement: After every reconnect with `CatCommand` PTT the first command unkeys, and an interrupted transmission is aborted

With PTT method `CatCommand`, the first command after every connect or reconnect to the CAT link SHALL be `\set_ptt 0` with its acknowledgement checked, before the poll or any other command. A transmission that was running when the link dropped SHALL be aborted to idle through the services' existing abort path and SHALL NOT be resumed. The 20 s software watchdog SHALL be unchanged. The operator guide SHALL recommend the serial RTS/DTR method on a port other than the rig's, and the transceiver's own transmit time-out timer as the hardware backstop, without naming any maker or model.

#### Scenario: Reconnect

- **WHEN** the link is dropped and restored with method `CatCommand`
- **THEN** the first command on the new connection SHALL be `\set_ptt 0` and an in-flight transmission SHALL be aborted to idle

### Requirement: An optional `IRigControl` interface carries power and mode, and only `RigctldConnection` implements it

`OpenWSFZ.Abstractions` SHALL define the optional interface `IRigControl` (capabilities, RF power as fraction and watts or null, mode token and passband, set power in watts, set mode), separate from `IRadioConnection`. `RigctldConnection` SHALL implement it; `SerialCatConnection` SHALL NOT, and the core SHALL treat that as unsupported (fields null, sets refused with 409). The capabilities SHALL be read once per connect from `\dump_caps`; the power capability SHALL be recognised by the whole token `RFPOWER(` and never by the prefix `RF`. The documentation comment of `IRadioConnection` SHALL be amended: power and mode sets are defined only through `IRigControl` and are serialised by `CatPollingService`.

#### Scenario: Capabilities with and without power

- **WHEN** the capability text lists `RFPOWER(` in the get and set levels, or lists only `RF(`
- **THEN** power SHALL be readable and settable in the first case and unsupported in the second

### Requirement: Each poll reads power and mode with one lock per command and never fails the link on them

After the frequency read in each poll the service SHALL read the RF power and convert it to watts with `\power2mW` (using the frequency and mode just read) and read the mode, for each capability the rig reports as readable. Each command SHALL take the connection lock on its own and release it, so that a PTT request waits for at most one in-flight command, and each extra command SHALL have a 500 ms timeout. A failed or timed-out power or mode read SHALL set that field to null for that poll and be counted, and SHALL NOT enter the connection-failure path, which stays triggered by the frequency read alone. When `\power2mW` is unsupported or errors, watts SHALL be null and the fraction kept. Values SHALL be parsed with the invariant culture and an integer text such as `0` SHALL be accepted as a fraction.

#### Scenario: A power read fails

- **WHEN** `\get_level RFPOWER` answers `RPRT -11` or times out
- **THEN** the power fields SHALL be null for that poll, the failure SHALL be counted, the connection SHALL stay up and no connection-failure log line SHALL be written

#### Scenario: PTT during a poll

- **WHEN** every extra read takes 400 ms and PTT is requested in the middle of a poll
- **THEN** `\set_ptt 1` SHALL reach the rig within one command time plus 100 ms of the request

### Requirement: `cat.maxRfPowerWatts` caps every power set before any command is sent

The configuration SHALL provide `cat.maxRfPowerWatts` (a number or null, default null, meaning no cap). A power set above the cap SHALL be rejected before any command is sent. A requested power outside the capability's range SHALL be rejected the same way. The cap SHALL also feed the interlock.

#### Scenario: Above the cap

- **WHEN** the cap is 50 and 60 W is requested
- **THEN** the response SHALL be 422 and the CAT link SHALL have received no command

### Requirement: The status and the CAT event carry the rig fields

`GET /api/v1/status` SHALL gain `rigRfPowerWatts` and `rigRfPowerFraction` (null when unknown), `rigMode` (the Hamlib token or null), `rigStateAgeMs` (null before the first reading), `rigctldLaunchState` and `rigctldRestartCount`. The CAT status event that carries `dialFrequencyMHz` SHALL carry the same fields. With `SerialCat`, every rig field SHALL be null and every other member of the status SHALL be identical to the build before this change.

#### Scenario: SerialCat

- **WHEN** the CAT model is `SerialCat`
- **THEN** all rig fields SHALL be null and the rest of the status SHALL be identical to today's

### Requirement: `POST /api/v1/rig/power` and `POST /api/v1/rig/mode` set, read back and report

`POST /api/v1/rig/power` with `{ "watts": n }` SHALL answer 400 for a malformed body, 409 when the link is not connected or power is not settable, 422 above the cap, and otherwise SHALL set the power, read it back and answer `{ "requestedWatts", "readBackWatts", "readBackFraction" }`. `POST /api/v1/rig/mode` with `{ "mode": "<token>" }` SHALL answer 422 (no command) when the token is not in the rig's mode list (compared case-insensitively), and otherwise SHALL set the mode with the default passband, read it back and return the read-back. While the selected PTT controller reports keyed, a mode set SHALL be refused with 409 and reason `transmitting` and no command sent; a power set SHALL be allowed, subject to the cap.

#### Scenario: Sets while keyed

- **WHEN** the transmitter is keyed and a mode set, a power set below the cap and a power set above it arrive
- **THEN** the answers SHALL be 409 `transmitting` (no command), 200 with the read-back, and 422 (no command)

### Requirement: Every set and every observed change is logged once, in UTC

The service SHALL write one Information line per set (source `api`, requested value, read-back, outcome) and one per change observed between polls (a changed mode token, or a power fraction that moved by 0.01 or more), each stamped in ISO-8601 UTC with `Z`, naming the old and new values and no call sign.

#### Scenario: Meter jitter

- **WHEN** the power fraction moves by 0.005 between two polls
- **THEN** no line SHALL be written

### Requirement: `tx.rigInterlock` optionally refuses to key when the rig is not as required

The configuration SHALL provide `tx.rigInterlock` with `enabled` (default `false`), `requiredMode` (`""`, meaning not checked) and `maxStateAgeSeconds` (5). A decorator around the selected PTT controller, installed for every method and always a pass-through that tracks the keyed state when the interlock is off, SHALL, when the interlock is enabled, refuse every `KeyDownAsync` when the rig state is unknown or older than `maxStateAgeSeconds` (reason `rig-state-unknown`), when `cat.maxRfPowerWatts` is set and the watts are above it (`power-over-cap`) or unknown (`power-unknown`), or when `requiredMode` is set and differs (`mode-mismatch`). A refusal SHALL key nothing, write one Warning with the reason, abort the session to idle through the existing abort path and show the reason; the operator's PTT test (`POST /api/v1/ptt/test`) SHALL be refused the same way. With the interlock off, behaviour SHALL be exactly the build before this change.

#### Scenario: Each bad case

- **WHEN** the interlock is on and the state is stale, or the power is over the cap, or the watts are unknown with a cap set, or the mode is wrong, or the connection cannot report
- **THEN** the inner controller SHALL never be called and the reason SHALL be reported; with all conditions good it SHALL be keyed

#### Scenario: The PTT test

- **WHEN** the interlock is on, the mode is wrong and the PTT test is posted
- **THEN** the response SHALL carry the reason and the inner controller SHALL never be called

### Requirement: The pages show the rig read-only, and Settings carries the options

The main page SHALL show the power (W) and mode next to the dial, hidden when null. Settings → Radio Hardware SHALL offer the launch fields (with a check that the path exists), the cap, the interlock and the launch state with the restart count. There SHALL be no control window and no new button for power or mode.

#### Scenario: Unknown values

- **WHEN** the power and mode are null
- **THEN** neither SHALL be shown

### Requirement: ADIF `TX_PWR` takes the rig's read-back only when the typed field is empty

In the log-QSO endpoint, when `txPower` is null or blank after trimming, and the rig's watts are known, and the rig state is no older than 5 s, `TX_PWR` SHALL be the read-back watts rounded to a whole number and formatted with the invariant culture, and one Information line (UTC, the watts, no call sign) SHALL be written. A non-empty `txPower` SHALL be written unchanged. In every other case, and with `SerialCat`, the ADIF record SHALL be byte-identical to today's. The log dialog SHALL show the rig's reading beside the field when known and SHALL NOT overwrite the field.

#### Scenario: The four cases

- **WHEN** a QSO is logged with `txPower` "25" and the rig at 50 W; with it blank and the rig at 49.6 W fresh; blank with the state 6 s old; blank with `SerialCat`
- **THEN** `TX_PWR` SHALL be 25; `50` with one log line; empty; empty with the record byte-identical to today's

### Requirement: No Hamlib code enters the repository or a package

No Hamlib source, header, library or binary SHALL be added to the repository or to a package; `rigctld` runs as a separate process the operator installs, and the documentation SHALL say so.

#### Scenario: Package contents

- **WHEN** the self-contained package is built
- **THEN** it SHALL contain no Hamlib file

