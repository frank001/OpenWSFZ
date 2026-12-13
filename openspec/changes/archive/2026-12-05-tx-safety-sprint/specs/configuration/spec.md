## ADDED Requirements

### Requirement: `tx.transmitAllowed` stops every transmit path

`tx.transmitAllowed` SHALL be a boolean with default true, also when the key is absent from an existing config file. Settings SHALL show it as "Allow transmitting". While false, the PTT guard SHALL refuse every key request with reason `transmit-off`, before any other check, without calling the PTT controller or playing audio; a release SHALL never be refused. `POST /api/v1/ptt/test` SHALL answer 409 with that reason for every PTT method. The daemon SHALL log the value at startup, and an unrelated save SHALL keep it.

#### Scenario: Transmitting switched off

- **WHEN** `tx.transmitAllowed` is false and a QSO, a reply, a CQ, a resend or the PTT test asks to key
- **THEN** the request SHALL be refused with `transmit-off` and no audio SHALL be played

#### Scenario: An old config file

- **WHEN** a config file without the key is loaded
- **THEN** transmitting SHALL be allowed

### Requirement: A save posts `ptt` only when the operator changed it, and the log names the change

The Settings page SHALL include the `ptt` key in its save only when a PTT field differs from its value at page load. The config change summary SHALL name a method change as `ptt.method (old->new)`.

#### Scenario: A stale page saves something else

- **WHEN** a Settings page whose PTT fields were not edited is saved
- **THEN** the posted body SHALL contain no `ptt` key

### Requirement: A configured audio device that is not listed is kept

When the configured capture or output device id is not among the listed devices, Settings SHALL show it as a selected option marked "(not in the current device list)" and a save SHALL post the stored id and the stored friendly name unchanged. An explicit "(none)" choice SHALL clear it.

#### Scenario: Device unplugged during an unrelated save

- **WHEN** the configured device is not listed and the operator saves another setting
- **THEN** the stored id and friendly name SHALL be unchanged
