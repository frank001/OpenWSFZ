## ADDED Requirements

### Requirement: A follower's `leaderUrl` is an absolute address and never faults the relay

`POST /api/v1/config` SHALL answer 400 for a follower whose `leaderUrl` is not an absolute `http` or `https` URI. A non-absolute value found at load or before a relay SHALL be treated as not configured, with one Warning per distinct value. Any failure of the relay send other than shutdown cancellation SHALL take the fallback with the reason logged, and stopping the service SHALL NOT rethrow a faulted loop.

#### Scenario: Address without a scheme

- **WHEN** a follower is saved with `192.0.2.10:8080`
- **THEN** the save SHALL be refused with 400

#### Scenario: A bad value already in the file

- **WHEN** a follower starts with a non-absolute `leaderUrl`
- **THEN** it SHALL send direct and keep running
