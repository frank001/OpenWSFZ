## ADDED Requirements

### Requirement: The pages say why nothing is transmitted and what is running

The daemon status SHALL carry `transmitAllowed` and `pttMethodRunning`, the PTT method actually registered at startup. While `transmitAllowed` is false the main page SHALL show "Transmitting is switched off in Settings" with a link to the setting; the engage, CQ and resend controls SHALL stay clickable. Every PTT refusal reason SHALL be shown as the sentence of the spec's C3, on the main page and on the Settings Test badge. Settings SHALL show the running PTT method and, when the saved method differs, "Restart the daemon to use" it. The PTT test endpoint and button SHALL follow the running method.

#### Scenario: Saved method differs from the running one

- **WHEN** the saved method is not the one the daemon started with
- **THEN** Settings SHALL show both and ask for a restart, and the test SHALL use the running method

#### Scenario: A refused transmission

- **WHEN** a key request is refused
- **THEN** the page SHALL show the reason in words
