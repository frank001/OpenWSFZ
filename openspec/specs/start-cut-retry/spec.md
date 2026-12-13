# start-cut-retry Specification

## Purpose
TBD - created by archiving change start-cut-retry. Update Purpose after archive.
## Requirements
### Requirement: FR-167 Round 0 retries a strong candidate that failed tier A with the start of its message blanked

The lean decoder SHALL accept a new parameter flag `FTZ_FLAG_START_RETRY` (1024). With it set, and in round 0 only, a candidate on which tier A failed and whose sync score is at least 14 SHALL be retried for n = 4, 8, 12, 16, 20 in that order: the likelihoods extracted as tier A does, bits `0..3n-1` set to zero, then the degenerate guard, normalisation, belief propagation with tier A's iteration count and the CRC-14 check. The first CRC-valid word that is not all zero SHALL be the candidate's tier-A result and SHALL be treated as a tier-A decode from then on. With the flag clear, round 0 SHALL be byte-identical to before. Tier B, CQ-AP, QSO-AP, T1, the residual rounds and the cross-cycle stage SHALL NOT change.

#### Scenario: Flag off

- **WHEN** a signal whose first 12 data symbols are noise fails tier A and the flag is clear
- **THEN** it is not decoded by this rule and the outputs are those of the build without it

#### Scenario: Flag on

- **WHEN** the same signal is decoded with the flag set
- **THEN** its message is published once and counted in `n_start_retry`

#### Scenario: A weak candidate

- **WHEN** a candidate's score is below 14
- **THEN** it is not retried

#### Scenario: A signal tier A decodes anyway

- **WHEN** tier A succeeds with the flag set
- **THEN** no retry is made, the result is unchanged and `n_start_retry` is not raised

#### Scenario: The all-zero word

- **WHEN** a retry yields the all-zero payload
- **THEN** it is not accepted and the next n is tried

### Requirement: FR-168 The setting decoder.startCutRetry

The configuration SHALL provide `decoder.startCutRetry` (boolean, default **true**): absent means true, a missing decoder section included; an explicit true or false round-trips through the configuration file and the configuration POST (an overlay); a change reaches the decoder before the next cycle. When true, the decoder SHALL set the flag at both round-0 call sites (the full cycle and the partial pass), whatever `decoder.coherentFallbackAudio` and `decoder.effort` are, since tier A runs in every mode. It has no Settings-page control.

#### Scenario: Absent key

- **WHEN** the configuration has no such key
- **THEN** the flag is passed

#### Scenario: Explicitly off

- **WHEN** the configuration sets the key to false
- **THEN** the flag is not passed

#### Scenario: A change while running

- **WHEN** the setting changes from false to true between two cycles
- **THEN** the next cycle's request carries the flag

### Requirement: FR-169 Start-retry decodes are counted

The lean cycle statistics SHALL carry `n_start_retry`, the number of published decodes that came from the retry, and the lean cycle log line SHALL show it. The published row format SHALL NOT change and no UI SHALL be added.

#### Scenario: Counted

- **WHEN** one retried decode is published
- **THEN** `n_start_retry` is one; a retried word removed by de-duplication is not counted

