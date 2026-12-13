## ADDED Requirements

### Requirement: FR-179 An ordered-statistics row is actionable only when a live test passes

A tier-OSD row that passed the gate SHALL be actionable only if at least one of these applies and every one that applies passes, judged on rows of earlier cycles that are neither ordered-statistics nor cross-cycle rows: for a two-call row, both calls appeared together in one row at most 60 minutes earlier; for a row with a grid, the sending call sent the same grid earlier. No ordered-statistics row SHALL enter the stores these tests read.

#### Scenario: Pair

- **WHEN** the two calls were seen together earlier within 60 minutes
- **THEN** the pair test passes; seen only separately, only together more than 60 minutes ago, or only in the same cycle, it fails

#### Scenario: Grid

- **WHEN** the sending call sent this grid earlier
- **THEN** the grid test passes; a different grid, or none ever sent, fails it

#### Scenario: Nothing to test

- **WHEN** neither test applies
- **THEN** the row is not actionable

### Requirement: FR-180 What each kind of ordered-statistics row does

An actionable row SHALL be shown unmarked and logged, and SHALL be given to PSK Reporter and external reporting. A row that is not actionable SHALL by default not be published at all, only counted. No ordered-statistics row, actionable or not, SHALL be given to the answerer, caller or hound services, nor a batch of only such rows.

#### Scenario: Actionable

- **WHEN** an actionable row is published
- **THEN** the spot and external-reporting channels receive it and the automatic services do not

#### Scenario: Hidden by default

- **WHEN** a row fails the test and the show setting is off
- **THEN** it is in neither the panel, ALL.TXT nor any channel, and `osd_unconfirmed` counts it

#### Scenario: Both OSD keys off

- **WHEN** `osdRescue` and `osdWeak` are false
- **THEN** the published output is as without this change

### Requirement: FR-181 Unconfirmed rows can be shown, marked

`decoder.osdShowUnconfirmed` (bool, default false; an absent key reads false) SHALL make rows that fail the test appear in the panel and ALL.TXT. In the panel each SHALL carry a visible mark and tooltip and SHALL NOT respond to a double-click or offer an answer action. They SHALL go to no channel.

#### Scenario: Shown and blocked

- **WHEN** the setting is on and a row fails the test
- **THEN** the panel shows it with the mark and a double-click does nothing
