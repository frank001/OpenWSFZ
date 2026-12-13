## ADDED Requirements

### Requirement: FR-151 Round 0 can publish a tier-B decode that the T1 gate drops

The lean decoder SHALL accept a new parameter flag `FTZ_FLAG_PRIMARY_UNGATED` (512). With it set, round 0 SHALL take a tier-B row whose payload is CRC-valid and new but whose F1b is above T1 (`FTZ_B_GATED_OUT`), publish it marked `ungated`, and count it as decoded in the round's fail list (the evidence the next round's fit-skip rule reads), exactly as a residual round does under `FTZ_FLAG_RESIDUAL_UNGATED`. With the flag clear, round 0 SHALL take only `FTZ_B_NEW_GATED` rows, byte-identical to before. T1's value, tier A, CQ-AP, QSO-AP, the cross-cycle stage and the residual flag SHALL NOT change.

#### Scenario: Flag off

- **WHEN** round 0 has a `FTZ_B_GATED_OUT` tier-B row and the flag is clear
- **THEN** the row is not published and is in the fail list, as today

#### Scenario: Flag on

- **WHEN** round 0 has a `FTZ_B_GATED_OUT` tier-B row and the flag is set
- **THEN** the row is published with the `ungated` mark, and is not in the fail list

#### Scenario: Both flags on, no duplicate

- **WHEN** both the round-0 and the residual flags are set and a message is found twice
- **THEN** it is published once (the per-cycle text de-duplication still applies)

### Requirement: FR-152 The setting decoder.coherentFallbackPrimaryUngated

The configuration SHALL provide `decoder.coherentFallbackPrimaryUngated` (boolean, **default true**): absent means true (a configuration file without the key gets the ungating on); an explicit true or false round-trips through the configuration file and the configuration POST (an overlay); a change reaches the decoder before the next cycle. The decoder SHALL pass the flag into the lean request at both call sites whenever the setting is true (and `decoder.effort` is not `fast`), **whatever `decoder.coherentFallbackAudio` is** (round 0 reads the original audio in every mode).

#### Scenario: Absent key

- **WHEN** the configuration has no such key
- **THEN** the setting is true and the flag is passed (unless `decoder.effort` is `fast`); an explicit `false` turns it off

#### Scenario: A change while running

- **WHEN** the setting changes from false to true between two cycles
- **THEN** the next cycle's request carries the flag

### Requirement: FR-153 A round-0 ungated row is visible in the existing counters

A round-0 row published only because of FR-151 SHALL be counted by the counters that count a residual ungated row (the total `n_ungated`, the round's `n_ungated`, and the `ungated=` field of the lean `s3` log line). No new counter, no struct change and no UI SHALL be added.

#### Scenario: Counted

- **WHEN** one round-0 row is published ungated
- **THEN** the round-0 `n_ungated` and the total `n_ungated` each rise by one
