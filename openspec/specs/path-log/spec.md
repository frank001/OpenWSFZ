# path-log Specification

## Purpose
TBD - created by archiving change path-log. Update Purpose after archive.
## Requirements
### Requirement: FR-183 Each decode's path is logged

When decode logging is on and `decodeLog.pathLog` (bool, default true; an absent key reads true) is on, the system SHALL append one row per decode row to `decode-paths.csv` in the folder of the configured ALL.TXT, with the columns `utc,dial_mhz,snr,dt,freq_hz,path,round,pass,status,osd` as defined in the spec §2 and §3. Rows withheld from publication (ordered-statistics rows refused or not actionable) SHALL be included with status `gated` or `hidden`. The header SHALL be written only to a new or empty file. ALL.TXT, the panel and every feed SHALL be unchanged. A settings save SHALL keep an explicit `false`. *Should Have.*

#### Scenario: Shown rows agree with ALL.TXT

- **WHEN** a cycle writes lines to ALL.TXT
- **THEN** the path file gains the same number of `shown` rows, in the same order, with equal `utc`, `snr`, `dt` and `freq_hz`

#### Scenario: A withheld row

- **WHEN** the only ordered-statistics row of a cycle fails the live test and `decoder.osdShowUnconfirmed` is off
- **THEN** the file gains a `hidden` row and no sink receives anything for it

#### Scenario: Setting off

- **WHEN** `pathLog` or `decodeLog.enabled` is false
- **THEN** no path file is created

#### Scenario: Write failure

- **WHEN** the path file cannot be written
- **THEN** one warning is logged and ALL.TXT and the feeds are unaffected

### Requirement: FR-184 The path log holds no message content

The path file SHALL NOT contain message text, callsigns, grids or any value derived from them. *Must Have.*

#### Scenario: Every status

- **WHEN** a cycle writes shown, hidden and gated rows
- **THEN** no field contains any substring of length 3 or more of that cycle's messages, callsigns or grids

