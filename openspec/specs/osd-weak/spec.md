# osd-weak Specification

## Purpose
TBD - created by archiving change osd-weak. Update Purpose after archive.
## Requirements
### Requirement: FR-176 A weak candidate that nothing decoded gets one ordered-statistics decode of tier B's likelihoods

The lean decoder SHALL accept a parameter flag `FTZ_FLAG_OSD_WEAK` (4096). With it set, last in round 0 and after the ordered-statistics rescue, a candidate with sync score below 14, with no result from any tier, and on which tier B ran V3's belief propagation without a CRC-valid word, SHALL be tried with one order-2 ordered-statistics decode of those V3 likelihoods. A CRC-valid word that is not all zero SHALL be returned as tier `FTZ_TIER_OSD`, at tier B's refined frequency and time. With the flag clear the outputs SHALL be byte-identical to before. The flag SHALL NOT be set on the partial pass or the cross-cycle call.

#### Scenario: The likelihoods are fed the right way round

- **WHEN** the V3 likelihoods of a clean synthetic signal that V3 decodes are given to the ordered-statistics decode
- **THEN** it returns V3's own word, and with their signs flipped it does not

#### Scenario: Not eligible

- **WHEN** the sync score is 14 or more, or any tier decoded the candidate, or tier B did not run V3, or the flag is clear
- **THEN** no attempt is counted

### Requirement: FR-177 The rows obey every ordered-statistics rule, under their own setting

`decoder.osdWeak` (bool, default true, the Captain's decision of 2026-12-13; an absent key reads true, an explicit false stays off) SHALL set the flag, independently of `decoder.osdRescue`. Its rows SHALL be subject to FR-171, FR-172, FR-173 and FR-175 exactly as the rescue's rows are. The cycle's log line SHALL carry the step's attempts, CRC-valid words and CPU time when the setting is on.

#### Scenario: The gate applies

- **WHEN** a word of this step holds a callsign never heard
- **THEN** the row is refused and counted as gated out

#### Scenario: Rescue off, weak on

- **WHEN** `osdRescue` is false and `osdWeak` is true
- **THEN** the step runs and its rows are gated and published last

### Requirement: FR-178 The setting adds rows and changes none

With the setting on, every row published with it off SHALL be published with the same tier.

#### Scenario: A row only the setting finds

- **WHEN** a cycle holds a weak signal that no tier decodes and whose calls were heard earlier
- **THEN** the row is published with the setting on and not with it off

