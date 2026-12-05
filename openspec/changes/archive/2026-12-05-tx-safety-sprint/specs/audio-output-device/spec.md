## ADDED Requirements

### Requirement: A stale TX output device id is resolved by name before keying

When an output device id is configured, the PTT guard SHALL, before calling the PTT controller, resolve it against the enumerated output devices with the same rule the capture side uses. A listed id SHALL be used as it is. A stale id with exactly one device of the stored name SHALL be replaced, persisted and logged as a Warning. No match or several matches SHALL refuse the key with reason `output-device-missing`. An empty list or a missing stored name SHALL leave the configured id in use. With no configured id this step SHALL be skipped.

#### Scenario: The id changed but the name did not

- **WHEN** the configured id is not listed and exactly one available device has the stored name
- **THEN** the new id SHALL be persisted and the transmission SHALL proceed

#### Scenario: The device is gone

- **WHEN** neither the id nor the name matches
- **THEN** the key SHALL be refused before PTT is asserted
