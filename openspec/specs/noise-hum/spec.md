# noise-hum Specification

## Purpose
TBD - created by archiving change noise-hum. Update Purpose after archive.
## Requirements
### Requirement: FR-187 Live level and hum read-out with a hum alert

For every full decode window the system SHALL compute `level_dbfs`, `floor_db` (5000-5900 Hz), `ft8_band_db` (200-2900 Hz), `hum50_db` (45-65 Hz over the floor) and `hum100_db` (95-125 Hz over the floor) exactly as `qa/endurance/spectrum_scan.py` `analyse_file` does, without delaying or altering any decode. The status bar SHALL show the level and the larger of the two hum values with a 60-minute trend line each, and SHALL mark the hum as alerting (a colour and a text mark, no sound, no pop-up) while each of the last 4 non-TX measured cycles is at least 10.0 dB above the median of the 120 non-TX cycles before them. No alert SHALL be possible until 124 non-TX cycles have been measured since start-up or the last dial change. A reloaded page SHALL show the last 240 cycles at once. *Should Have.*

#### Scenario: Agreement with the night report

- **WHEN** an archived window is measured
- **THEN** `level_dbfs`, `hum50_db`, `hum100_db` and `floor_db` are each within 0.5 dB of `analyse_file` on the same samples

#### Scenario: The alert needs four cycles

- **WHEN** the hum rises by exactly 10.0 dB and stays
- **THEN** the alert is off for three cycles and on at the fourth; a rise of 9.9 dB never raises it; a rise that lasts three cycles never raises it

#### Scenario: Our own transmission

- **WHEN** PTT was keyed at any point in a window
- **THEN** the row has `tx` 1 and is excluded from the alert test and the baseline

#### Scenario: A slow measurement

- **WHEN** a measurement is still running when the next window arrives
- **THEN** the next window is skipped and counted, and every decode, ALL.TXT byte and feed batch is identical to a run with the measurement off

### Requirement: FR-188 The noise file

When decode logging is on and `decodeLog.noiseLog` (bool, default true; an absent key reads true) is on, the system SHALL append one row per measured window to `noise-levels.csv` in the folder of the configured ALL.TXT, with the columns `utc,dial_mhz,level_dbfs,floor_db,ft8_band_db,hum50_db,hum100_db,tx,alert`. The header SHALL be written only to a new or empty file. The file SHALL hold numbers, the stamp and `0`/`1` only: no message text, callsign or grid. A write failure SHALL be one warning and change nothing else. A settings save SHALL keep an explicit `false`. The on-screen read-out SHALL not depend on this setting. *Should Have.*

#### Scenario: Setting off

- **WHEN** `noiseLog` or `decodeLog.enabled` is false
- **THEN** no noise file is created and the status bar read-out still works

#### Scenario: A cycle with no decodes

- **WHEN** a full window decodes nothing
- **THEN** the file still gains its row

#### Scenario: Write failure

- **WHEN** the file cannot be written
- **THEN** one warning is logged and decoding, ALL.TXT and the screen are unaffected
