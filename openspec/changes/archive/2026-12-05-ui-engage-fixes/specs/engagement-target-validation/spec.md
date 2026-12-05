## ADDED Requirements

### Requirement: One base-callsign rule, no letterless callsign, and the caller after a CQ modifier

The base callsign of a token SHALL be: the token when it has no `/`; with one `/`, the left half if it parses as a callsign, else the right half if it parses, else the left half; with more, the left half. The engagement validator, the primary-callsign extraction and the parsed-callsign check SHALL use that one rule. The validator SHALL refuse a token with no letter, also when only seed region data is present. In `CQ <modifier> <callsign>` the caller SHALL be the callsign, in the daemon and in the web page.

#### Scenario: Prefix before the callsign

- **WHEN** a click engages `QA4/Q1ABC`
- **THEN** it SHALL be judged as `Q1ABC`

#### Scenario: Directed CQ

- **WHEN** the message is `CQ POTA Q1ABC`
- **THEN** the caller SHALL be `Q1ABC`

#### Scenario: Letterless token

- **WHEN** the token is `123`
- **THEN** engagement SHALL be refused
