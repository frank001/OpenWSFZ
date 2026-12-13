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

### Requirement: FR-161 Calling a marked Fox starts Hound mode, and Hound mode ends itself

With Hound mode off, a double-click on a callable Fox row (on a touch screen: the row's "Call this Fox" action) SHALL start Hound
mode and the engagement with that Fox in one step. The daemon SHALL check the pick, and refuse it for the same reasons and in the
same way as FR-155, before it changes the mode; a pick that needs the operator's confirmation and is then confirmed SHALL start
Hound mode in the same way. A refused pick SHALL show its reason and leave Hound mode off and the configured
role unchanged. Hound mode started this way SHALL switch itself off, returning to the configured role with TX disarmed, when that
engagement ends for any reason (logged, no answer, reports exhausted, Abort, watchdog, interlock). Starting a new engagement while
one is running SHALL NOT switch it off in between. However Hound mode was started, it SHALL switch itself off in the same way when a
QSO with a Fox completes (FR-157: the Fox's `RR73` after our report), including a completion that writes no second record. A
completion SHALL switch it off when the `RR73` arrives, without waiting for the operator to save or discard the QSO review.
Hound mode switched on by hand SHALL otherwise stay on until it is switched off by hand. The Hound mode notice SHALL say which of
these applies. A single click on a Fox row SHALL NOT transmit.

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

#### Scenario: Manual mode, QSO complete

- **WHEN** the operator ticked Hound mode, QSO confirmation is on, and `Q1OFZ Q3FOX RR73` completes the QSO
- **THEN** Hound mode is off at once, before the review is saved, with the configured role active and TX disarmed

#### Scenario: The Fox repeats its RR73

- **WHEN** the QSO with `Q3FOX` has completed and `Q1OFZ RR73; Q9ABC <Q3FOX> -09` is decoded again
- **THEN** nothing is transmitted or logged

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

### Requirement: FR-163 A Fox already worked on this band is tagged, and calling it again asks first

The decode list SHALL tag a Fox row whose Fox is already in the ADIF log on the current band (the same station, including a
`/`-portable variant, at any time in the log) with a visible "worked" tag with a tooltip that explains why calling again wastes the Fox's slots. The
answer SHALL come from the worked-before index built from the whole ADIF log, so it survives a daemon restart. Before a Hound
engagement starts with such a Fox, from any row and whether Hound mode was on or off, the daemon SHALL ask the operator to
confirm, with that reason, through the existing engagement confirmation. When the operator confirms, the engagement starts.
When the current band is unknown, no tag SHALL be shown and no question asked. The Fox row marking of FR-160 is unchanged.

#### Scenario: Worked on this band

- **WHEN** `Q3FOX` is in the ADIF log on 20 m, the dial is on 20 m, and `Q9ABC RR73; Q9XYZ <Q3FOX> -12` is decoded
- **THEN** the row shows "Fox" and "worked", and a double-click asks for confirmation before anything is transmitted

#### Scenario: Worked on another band

- **WHEN** `Q3FOX` is in the ADIF log only on 40 m and the dial is on 20 m
- **THEN** the row has no "worked" tag and a double-click starts the engagement without a question

#### Scenario: After a restart

- **WHEN** the QSO with `Q3FOX` on 20 m was logged and the daemon has restarted since
- **THEN** a Fox row of `Q3FOX` on 20 m still carries the "worked" tag

### Requirement: FR-166 The Hound's first call is a whole transmission

The Hound SHALL key its first call of an engagement only when the whole message fits in the slot, that is when it starts no later
than the slot length minus the message length (2.36 s for FT8). When an engagement starts later than that in one of our own
slots, the first call SHALL wait for the start of the next own slot. Later calls and reports, and the other roles, keep their
existing timing.

#### Scenario: Picked early in our slot

- **WHEN** the operator picks `Q3FOX` 1.0 s into one of our slots
- **THEN** the first call is keyed at once, with nothing cut from it

#### Scenario: Picked late in our slot

- **WHEN** the operator picks `Q3FOX` 5.0 s into one of our slots
- **THEN** nothing is keyed in that slot, and the first call is keyed at the start of our next slot

### Requirement: FR-164 A pick during a running Hound engagement does not silently lose a QSO

While a Hound engagement is in its report phase (the Fox's report to us has been received), the daemon SHALL ask the operator to
confirm, through the existing engagement confirmation, before any pick ends or replaces that engagement. If the operator
cancels, the engagement SHALL continue unchanged. A pick of the same Fox in the report phase SHALL change nothing. While the
engagement is still calling, a pick of another Fox SHALL replace it without a question. While Hound mode is click-started
(FR-161), a pick of a row that is not a type 0.1 message SHALL end the engagement, switch Hound mode off, and be handled as it
would be with Hound mode off (provisional, pending the Captain's look). While Hound mode was ticked by hand, such a pick SHALL
remain a Fox pick (FR-155).

#### Scenario: Another Fox after its report

- **WHEN** `Q3FOX` has sent us its report and the operator double-clicks a Fox row of `Q4FOX`
- **THEN** a question is shown and the engagement with `Q3FOX` continues until the operator confirms

#### Scenario: The same Fox again

- **WHEN** `Q3FOX` has sent us its report and the operator double-clicks another row of `Q3FOX`
- **THEN** nothing changes: no restart, no extra transmission, the count of reports sent is kept

#### Scenario: Another Fox while calling

- **WHEN** the Hound is still calling `Q3FOX` and the operator double-clicks a Fox row of `Q4FOX`
- **THEN** the engagement with `Q4FOX` starts at once

#### Scenario: An ordinary CQ during a click-started call

- **WHEN** Hound mode is click-started, the Hound is calling `Q3FOX`, and the operator double-clicks `CQ Q9XYZ AB12`
- **THEN** Hound mode switches off and `CQ Q9XYZ AB12` is answered as with Hound mode off

#### Scenario: An ordinary CQ in a manual Hound mode

- **WHEN** Hound mode was ticked by hand, the Hound is calling `Q3FOX`, and the operator double-clicks `CQ Q9XYZ AB12`
- **THEN** `Q9XYZ` is picked as the Fox (FR-155)
