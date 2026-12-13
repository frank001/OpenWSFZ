# osd-rescue Specification

## Purpose
TBD - created by archiving change osd-rescue. Update Purpose after archive.
## Requirements
### Requirement: FR-170 A strong candidate that nothing decoded gets an ordered-statistics rescue

The lean decoder SHALL accept a parameter flag `FTZ_FLAG_OSD_RESCUE` (2048). With it set, last in round 0, a candidate with sync score at least 14 and no result from any other tier SHALL be tried with amplitude-metric likelihoods for the start variants none, 4, 8, 12, 16 and 20: belief propagation, then, if that fails, an order-2 ordered-statistics decode, until the first CRC-valid word that is not all zero. That word SHALL be returned as tier `FTZ_TIER_OSD` (4). The step SHALL stop when the cycle's budget is spent. With the flag clear the outputs SHALL be byte-identical to before. The flag SHALL NOT be set on the partial pass.

#### Scenario: Weak wrong bits

- **WHEN** a codeword has K of its bits wrong and weak and every other bit right and confident, for K of 0, 1, 2, 5 and 10
- **THEN** the ordered-statistics decode returns that codeword

#### Scenario: Flag off

- **WHEN** the flag is clear
- **THEN** the published decodes are those of the build without it

#### Scenario: The partial pass

- **WHEN** the setting is on and a partial pass runs
- **THEN** its request does not carry the flag

### Requirement: FR-171 An ordered-statistics result does nothing before the gate

Native code SHALL NOT subtract a tier-OSD result, enter it in the payload or text de-duplication, count it as decoded for the fit-skip rule, or let its unpacking save a callsign in the hash table. A tier-OSD payload equal to another tier's result SHALL be dropped. A refused tier-OSD row SHALL NOT stop a later row with the same text from being published.

#### Scenario: A refused word leaves no trace

- **WHEN** an OSD word is refused by the gate
- **THEN** the hash table, the seen store, the cross-cycle prior store, the de-duplication and the subtraction are as if it had not been found

#### Scenario: An ordinary decode of the same text

- **WHEN** a later round decodes, by another tier, the text of a refused OSD word
- **THEN** it is published

### Requirement: FR-172 An ordered-statistics word is published only for recently heard callsigns

A tier-OSD row SHALL be published only if the plausibility filter accepts it and every callsign field of it was heard in an earlier cycle within the last 60 minutes, in a published row that is neither tier OSD nor from the cross-cycle stage. A row with a hashed field or with no callsign field SHALL be refused. No pair of calls is required.

#### Scenario: Heard before

- **WHEN** both calls of the word were heard in an earlier cycle within 60 minutes, together or apart
- **THEN** the row is published

#### Scenario: Not heard, too old, or only in this cycle

- **WHEN** a call was never heard, was last heard more than 60 minutes ago, or only in the same cycle
- **THEN** the row is refused and counted

#### Scenario: No self-vouching

- **WHEN** an OSD row is published
- **THEN** its calls are not thereby heard, and it is not stored as a cross-cycle prior

### Requirement: FR-173 An ordered-statistics row starts no transmission and leaves the station by no feed

A published tier-OSD row SHALL be shown and logged like any decode. It SHALL NOT be given to the automatic QSO services, to PSK Reporter or any other spot uploader, or to the external reporting feed.

#### Scenario: Not offered

- **WHEN** an OSD row is published
- **THEN** no QSO service, spot uploader or external feed receives it

### Requirement: FR-174 The setting decoder.osdRescue, and the counts

The configuration SHALL provide `decoder.osdRescue` (boolean, default **true**, the Captain's decision of 2026-12-13 after two whole-night replays; an absent key reads true, an explicit false stays off), round-tripping through the file and the configuration POST (an overlay) and reaching the decoder before the next cycle. The cycle statistics and log line SHALL show the attempts, CRC-valid words, published rows, rows refused by the gate, and the step's CPU time. It has no Settings-page control.

#### Scenario: Absent key

- **WHEN** the configuration has no such key
- **THEN** the flag is passed

#### Scenario: Explicitly off

- **WHEN** the configuration sets the key to false
- **THEN** the flag is not passed

#### Scenario: Counted

- **WHEN** one OSD word is published and one is refused
- **THEN** the published and refused counts are each one

### Requirement: FR-175 Ordered-statistics rows are published last and change no other row

A tier-OSD row SHALL be gated and published only after all subtract rounds and the cross-cycle stage of its cycle, with the last batch, and only if no other tier published the same text in that cycle. With the setting on, every row of another tier SHALL be exactly as with the setting off, and no consumer SHALL receive a batch it would not have received with the setting off.

#### Scenario: Ordinary rows unchanged

- **WHEN** the same cycle is decoded with the setting off and on
- **THEN** the non-OSD rows are equal, row for row and batch for batch

#### Scenario: Another tier finds the text later

- **WHEN** an OSD word's text is published by another tier in a later round or the cross-cycle stage
- **THEN** only the other tier's row is published, and it reaches the QSO services and feeds as usual

#### Scenario: Only OSD rows in the last batch

- **WHEN** the last batch holds nothing but OSD rows
- **THEN** the panel and ALL.TXT receive them and no QSO service or feed receives an extra batch

