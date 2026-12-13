## MODIFIED Requirements

### Requirement: SerialCatConnection implements IRadioConnection

`OpenWSFZ.Rig` SHALL provide a class `SerialCatConnection` that implements `IRadioConnection` using `System.IO.Ports.SerialPort` and the serial CAT command set. The class SHALL be constructable with a port name and baud rate. All serial I/O SHALL use a 500 ms `ReadTimeout`.

`SerialCatConnection` SHALL support three CAT operations:

- **Frequency query**: `GetDialFrequencyMhzAsync` sends `FA;` and parses the VFO-A frequency from the rig's response.
- **Frequency set**: `SetDialFrequencyMhzAsync` sends `FA<Hz>;` with the Hz value zero-padded to the rig's native digit width (self-calibrated from the first successful query response). No mode-set commands SHALL be sent by this class.
- **PTT set**: `SetPttAsync` uses a command set fixed, for the life of the connection object, by the digit count of that connection's validated probe reply:

| `FA` digits | key | unkey | read-back |
|---|---|---|---|
| 9 | `TX1;` | `TX0;` | `TX;` answered `TXn;` |
| 11 | `TX;` | `RX;` | none |
| 8, 10 | refused | nothing is written | none |

No setting and no default SHALL choose a command set. With no command set, a key request SHALL be refused with reason `cat-ptt-unsupported` and no PTT byte SHALL ever be written.

For 9 digits, the input buffer SHALL be discarded before each `TX;` read. The key SHALL be confirmed only by `TX1;` or `TX2;`. After `TX1;` has been written, every exit that is not a confirmation, including cancellation and an I/O exception, SHALL write `TX0;` before the exception leaves; an unconfirmed key SHALL be refused with reason `ptt-not-confirmed`. A release SHALL write `TX0;` first, SHALL then read back, SHALL retry the unkey once if the answer is `TX1;`, and the read-back SHALL NOT throw.

For 11 digits there is no read-back: the key SHALL be logged and shown as "PTT sent, not confirmed".

The rig's native digit width SHALL be discovered automatically from the first valid frequency reply, and that width SHALL be used for all subsequent `SetDialFrequencyMhzAsync` calls. Until then, `SetDialFrequencyMhzAsync` SHALL fall back to an 11-digit format. `ConnectAsync` SHALL accept only a valid frequency reply.

#### Scenario: ConnectAsync opens the serial port

- **WHEN** `ConnectAsync` is called with a valid port name and baud rate and the probe is answered with a valid frequency reply
- **THEN** the serial port SHALL be opened and `IsConnected` SHALL return `true`

#### Scenario: ConnectAsync refuses a reply that is not a frequency

- **WHEN** the probe is answered with `?;` or any other reply that is not a valid frequency reply
- **THEN** `ConnectAsync` SHALL throw and `IsConnected` SHALL return `false`

#### Scenario: ConnectAsync throws when port is unavailable

- **WHEN** `ConnectAsync` is called with a port name that does not exist or is in use
- **THEN** the method SHALL throw an exception (propagating `SerialPort.Open()` failure) and `IsConnected` SHALL remain `false`

#### Scenario: GetDialFrequencyMhzAsync sends FA; and parses response

- **WHEN** `GetDialFrequencyMhzAsync` is called on a connected instance and the rig responds with a valid `FA<Hz>;` frame
- **THEN** the implementation SHALL write `FA;` to the serial port, read the response up to the `;` delimiter, and return the VFO-A frequency in MHz. The response Hz field SHALL be accepted with 8 to 11 digits inclusive (e.g. `FA014074000;` → `14.074`, `FA00014074000;` → `14.074`).

#### Scenario: GetDialFrequencyMhzAsync calibrates digit width on first success

- **WHEN** a valid frequency reply is received for the first time on a given connection
- **THEN** the class SHALL record the digit count and use that count as the zero-pad width for all subsequent `SetDialFrequencyMhzAsync` calls on that connection

#### Scenario: GetDialFrequencyMhzAsync throws on malformed response

- **WHEN** the serial port returns a response that does not start with `FA`, or whose digit count (characters between the `FA` prefix and the `;` delimiter) is outside the range 8–11
- **THEN** `GetDialFrequencyMhzAsync` SHALL throw an `InvalidOperationException` with a message that includes the raw response for diagnostics

#### Scenario: GetDialFrequencyMhzAsync throws on read timeout

- **WHEN** no response arrives within 500 ms of the `FA;` command being written
- **THEN** `GetDialFrequencyMhzAsync` SHALL throw a `TimeoutException`

#### Scenario: SetDialFrequencyMhzAsync sends FA set command using calibrated width

- **WHEN** `SetDialFrequencyMhzAsync` is called after the digit width has been recorded
- **THEN** the implementation SHALL write `FA<Hz>;` to the serial port with the Hz value rounded to the nearest integer and zero-padded to the recorded width (e.g. for 9 digits: `14.074 MHz → FA014074000;`)

#### Scenario: SetDialFrequencyMhzAsync uses 11-digit fallback before first reply

- **WHEN** `SetDialFrequencyMhzAsync` is called before any valid frequency reply on the current connection
- **THEN** the implementation SHALL format the FA set command using an 11-digit zero-padded Hz value (e.g. `FA00014074000;`)

#### Scenario: 9-digit key is confirmed

- **WHEN** `SetPttAsync(true)` is called on a 9-digit connection and the read-back answers `TX1;`
- **THEN** the bytes written SHALL be `TX1;` then `TX;` and the call SHALL succeed

#### Scenario: 9-digit key is not confirmed

- **WHEN** the read-back answers `TX0;`, answers something malformed, times out, throws, or is cancelled
- **THEN** `TX0;` SHALL be written before the call fails

#### Scenario: 11-digit key and unkey

- **WHEN** `SetPttAsync(true)` and then `SetPttAsync(false)` are called on an 11-digit connection
- **THEN** `TX;` and then `RX;` SHALL be written and nothing SHALL be read

#### Scenario: Unsupported width never writes a PTT byte

- **WHEN** PTT is requested on, or released on, an 8-digit or 10-digit connection
- **THEN** no PTT byte SHALL be written, a key request SHALL be refused, and frequency read and set SHALL keep working

#### Scenario: DisconnectAsync closes the serial port

- **WHEN** `DisconnectAsync` is called
- **THEN** the serial port SHALL be closed and `IsConnected` SHALL return `false`

#### Scenario: Dispose closes the serial port

- **WHEN** a `SerialCatConnection` instance is disposed while the port is open
- **THEN** the serial port SHALL be closed

## ADDED Requirements

### Requirement: CAT PTT release is never refused, and gate failures are refusals

An unkey SHALL NOT be refused because CAT is disabled; it SHALL be written whenever a connection exists. A key request while CAT is disabled or not connected SHALL be refused with reason `cat-off` or `cat-not-connected`. The CAT PTT controller SHALL release its transmit lock even when the unkey write throws.

#### Scenario: CAT disabled while keyed

- **WHEN** CAT is disabled during a CAT-keyed transmission and the release runs
- **THEN** the unkey SHALL be written

### Requirement: CAT failures carry a reason and "connected" means the radio answered

"CAT connected" SHALL be logged only after the first valid frequency read. The `cat_status` payload SHALL carry `reason` (string or null), an operator sentence for the last failure, cleared on the next connected state; the sentences are those of the spec's C2 table, naming another program using the radio's CAT first. The main page and the Settings CAT tab SHALL show it. Settings SHALL carry a setup note of at most four lines (spec C4).

#### Scenario: The radio does not answer

- **WHEN** the port opens and no frequency reply arrives
- **THEN** `cat_status` SHALL carry a reason that names another program using the radio's CAT
