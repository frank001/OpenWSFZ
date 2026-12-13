# partial-signal-subtract Specification

## Purpose
The lean decoder subtracts a signal that is only partly inside the 15 s window, and its FT8 candidate search starts 13 symbols before the window (issue #328, FR-133).
## Requirements
### Requirement: A signal partly inside the window is fitted and subtracted

The lean decoder SHALL treat a subtraction fit position as valid when the signal's segment overlaps the window by at least half the signal's length, SHALL count samples outside the window as zero, SHALL compute the envelope's denominator over only the template samples that lie inside both the template and the window, and SHALL write the fitted signal only inside the window. This SHALL hold in both the production and the reference fit. A fit whose whole search range lies inside the window SHALL give bit-identical output to build `39b4fe99`. The public signatures and buffer contracts of the fit SHALL NOT change. Each cycle's `lean:` line SHALL end with `fit_edge=N`, the number of fits that used an edge position, over all residual rounds and the cross-cycle round.

#### Scenario: A signal that starts before the window

- **WHEN** a decoded signal starts 0.2 s before the first sample
- **THEN** the fit SHALL succeed and the signal SHALL be subtracted from the in-window audio

#### Scenario: A signal that ends after the window

- **WHEN** a decoded signal starts 2.6 s into the window and ends after the last sample
- **THEN** the fit SHALL succeed and the signal SHALL be subtracted from the in-window audio

#### Scenario: A fully inside signal

- **WHEN** a fit's whole search range lies inside the window
- **THEN** its output SHALL be bit-identical with the edge fit switched on and off

### Requirement: The FT8 candidate search starts 13 symbols before the window

The candidate search SHALL start at time offset -13 symbols for FT8 and -10 symbols for FT4, keyed by protocol, and the candidate grid capacity SHALL be derived from the same values.

#### Scenario: A signal arriving 1.9 s early

- **WHEN** an FT8 signal starts 1.9 s before the window
- **THEN** the first round SHALL produce a candidate for it, decode it and subtract it

