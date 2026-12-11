## ADDED Requirements

In the scenarios, our call is `Q1OFZ` and the Fox is `Q3FOX`.

### Requirement: FR-160 Fox rows are always marked, with text as well as colour

The decode list SHALL mark every row whose text is a DXpedition (type 0.1) message, whether Hound mode is on or off. A row is
such a message exactly when the daemon's DXpedition parser accepts it: five tokens, the second is `RR73;`, the fourth is
enclosed in `<` and `>`. The marking SHALL include the visible text "Fox" and a tooltip that explains it, and SHALL NOT rely on
colour alone. A Fox row whose fourth field is the unresolved `<...>`, or whose first call is our call or its base call, SHALL be
marked but SHALL NOT be callable while Hound mode is off. ARRL RTTY
Roundup messages, plain CQs and standard messages SHALL NOT be marked. A Fox row that names our call SHALL also keep the
existing partner marking.

#### Scenario: Fox row with Hound mode off

- **WHEN** Hound mode is off and `Q9ABC RR73; Q9XYZ <Q3FOX> -12` is decoded
- **THEN** the row shows "Fox" and its tooltip, and is callable

#### Scenario: RTTY Roundup rows

- **WHEN** `TU; Q9XYZ Q1ABC R 579 MA` and `Q9XYZ Q1ABC 559 0013` are decoded
- **THEN** neither row is marked as Fox

#### Scenario: Unresolved Fox call

- **WHEN** `Q9ABC RR73; Q1OFZ <...> -12` is decoded
- **THEN** the row is marked as Fox and as partner, and has no click action

#### Scenario: The Fox signs us off

- **WHEN** Hound mode is off and `Q1OFZ RR73; Q9ABC <Q3FOX> -09` is decoded
- **THEN** the row is marked as Fox and as partner, and a double-click on it transmits nothing

### Requirement: FR-161 Calling a marked Fox starts Hound mode for that call only

With Hound mode off, a double-click on a callable Fox row (on a touch screen: the row's "Call this Fox" action) SHALL start Hound
mode and the engagement with that Fox in one step. The daemon SHALL check the pick, and refuse it for the same reasons and in the
same way as FR-155, before it changes the mode; a pick that needs the operator's confirmation and is then confirmed SHALL start
Hound mode in the same way. A refused pick SHALL show its reason and leave Hound mode off and the configured
role unchanged. Hound mode started this way SHALL switch itself off, returning to the configured role with TX disarmed, when that
engagement ends for any reason (logged, no answer, reports exhausted, Abort, watchdog, interlock). Starting a new engagement while
one is running SHALL NOT switch it off in between. Hound mode switched on by hand SHALL stay on until it is switched off by hand.
A single click on a Fox row SHALL NOT transmit.

#### Scenario: Click, then the QSO is logged

- **WHEN** Hound mode is off, the TX offset is 1500 Hz, the operator double-clicks `Q9ABC RR73; Q9XYZ <Q3FOX> -12`, and the QSO
  with `Q3FOX` is later logged
- **THEN** Hound mode was on during the engagement, and is off afterwards with the configured role active and TX disarmed

#### Scenario: Refused click

- **WHEN** Hound mode is off, the TX offset is 700 Hz and the operator double-clicks a callable Fox row
- **THEN** nothing is transmitted, the reason is shown and Hound mode stays off

#### Scenario: Re-pick

- **WHEN** a click-started engagement is calling and the operator double-clicks another callable Fox row
- **THEN** Hound mode stays on and the new engagement starts

#### Scenario: Manual mode

- **WHEN** the operator ticked Hound mode, then double-clicks a callable Fox row, and the engagement ends with no answer
- **THEN** Hound mode is still on

### Requirement: FR-162 The Hound mode switch is shown only when it is needed

The main page SHALL show the Hound mode switch only while Hound mode is on, or when the stored setting "Show the Hound mode switch
on the main page" (default off) is on. While Hound mode is on, the notice of FR-154 and the switch that turns it off SHALL be
visible whatever the setting. The Settings page SHALL explain in one line what Hound mode is for and that a decode marked Fox can
be called without the switch.

#### Scenario: Default

- **WHEN** the setting is off and Hound mode is off
- **THEN** the main page shows no Hound mode switch

#### Scenario: Mode on

- **WHEN** the setting is off and Hound mode is on
- **THEN** the switch and the notice are visible, and unticking the switch turns Hound mode off

#### Scenario: Setting on

- **WHEN** the setting is on and Hound mode is off
- **THEN** the switch is visible
