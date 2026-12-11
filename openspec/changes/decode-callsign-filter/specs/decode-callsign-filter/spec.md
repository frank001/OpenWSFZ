## ADDED Requirements

In the scenarios, our call is `Q1OFZ`.

### Requirement: FR-165 Callsign text filter for the decode list

The main page SHALL offer a text box in the bar under the waterfall where a callsign, or part of one, can be typed. While it
holds text, the decode list SHALL show only decodes in which a word (ignoring `<`, `>`, a trailing `;` and case) contains that
text, and decodes that name our own call SHALL always stay visible. The box SHALL be combined with the existing decode filter (a
decode must pass both), SHALL apply to decodes already shown as well as new ones, and SHALL change only what is displayed:
automatic answering, the caller, Hound mode, the QSO transcript and logging SHALL behave as without it. A "×" in the box and the
Esc key SHALL clear it. The text SHALL survive a reload of the page in the same tab. While the box holds text, the page SHALL
show that a callsign filter is active, also when the bar itself is hidden.

#### Scenario: Filter on a station

- **WHEN** the box holds `Q3FOX` and `CQ Q3FOX AB12`, `Q9ABC Q3FOX -12`, `Q9ABC RR73; Q9XYZ <Q3FOX> -12` and `CQ Q9ABC AB12`
  are decoded
- **THEN** the first three are shown and `CQ Q9ABC AB12` is hidden

#### Scenario: A station calling us

- **WHEN** the box holds `Q3FOX` and `Q1OFZ Q9ABC -10` is decoded
- **THEN** the row is shown

#### Scenario: Clear

- **WHEN** the box holds `Q3FOX` and the operator clicks its "×"
- **THEN** the box is empty and every decode that passes the existing filter is shown again

#### Scenario: Automation unaffected

- **WHEN** the box holds `Q3FOX`, auto-answer is armed, and `CQ Q9ABC AB12` is decoded
- **THEN** the row is hidden and auto-answer handles the CQ exactly as it would with an empty box

#### Scenario: Waterfall collapsed on a phone

- **WHEN** the box holds `Q3FOX` and the waterfall, with the bar, is collapsed
- **THEN** a "Filter: Q3FOX" chip with its own "×" is shown above the decode list
