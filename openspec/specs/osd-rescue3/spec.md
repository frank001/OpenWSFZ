# osd-rescue3 Specification

## Purpose
TBD - created by archiving change osd-rescue3. Update Purpose after archive.
## Requirements
### Requirement: FR-185 Order-3 OSD rescue

When `decoder.osdRescueOrder3` (bool, default true, the Captain's decision of 2026-12-14; an absent key reads true, an explicit false stays off; no Settings-page control) and `decoder.osdRescue` are both on, the OSD rescue's ordered-statistics decode SHALL search every flip of up to three of the 91 most reliable basis bits and return the CRC-valid, non-zero codeword with the smallest soft distance. Its rows SHALL pass the same gate and carry the same exclusions as the other rescue rows. With the setting off, decode output SHALL be unchanged. *Could Have.*

#### Scenario: Three wrong basis bits

- **WHEN** a strong failed candidate's likelihoods have exactly three wrong hard decisions in the most reliable basis and the setting is on
- **THEN** the codeword is within the search's reach, and it is returned if no other CRC-valid word is nearer

#### Scenario: Setting off

- **WHEN** `osdRescueOrder3` is false
- **THEN** every decode row is the same as before this change

#### Scenario: Rescue off

- **WHEN** `osdRescueOrder3` is true and `osdRescue` is false
- **THEN** no rescue runs

#### Scenario: A settings save

- **WHEN** the Settings page saves and the stored value is false
- **THEN** it stays false

### Requirement: FR-186 The order-3 path is labelled

A rescue row whose word needed exactly three flipped basis bits SHALL be written to `decode-paths.csv` with path `OSD-RESCUE3`. Rows needing fewer SHALL keep `OSD-RESCUE`. *Could Have.*

#### Scenario: A three-flip word

- **WHEN** such a row is shown, hidden or gated
- **THEN** its path is `OSD-RESCUE3`
