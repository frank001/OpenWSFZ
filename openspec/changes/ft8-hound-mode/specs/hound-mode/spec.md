## ADDED Requirements

In the scenarios, our call is `Q1OFZ` and the Fox is `Q3FOX`.

### Requirement: FR-154 Hound mode is an explicit switch, off by default

The application SHALL offer a Hound mode switch that is off at every daemon start. While it is on, no CQ SHALL be answered
automatically, calling CQ SHALL be refused, and the interface SHALL show that Hound mode is active with the text
"keep ALC at zero; transmit audio is low in the passband". Switching it off SHALL abort a running Hound engagement and return
control to the configured role. While it is off, behaviour SHALL be unchanged, including FR-150's display-only rule.

#### Scenario: Off

- **WHEN** Hound mode is off and a 0.1 message names `Q1OFZ`
- **THEN** it is displayed and highlighted and nothing is transmitted or logged

#### Scenario: On, auto-answer enabled

- **WHEN** Hound mode is on, auto-answer is configured and a CQ is decoded
- **THEN** nothing is transmitted until the operator picks a station

### Requirement: FR-155 The operator picks the Fox, and the Hound calls above 1000 Hz

The operator SHALL be able to start an engagement from a decode of the Fox: its CQ, a standard message it sends, or a 0.1 message
whose third field names it. The Hound SHALL send `<Fox base call> <our call> <grid>` in the opposite period to the Fox, at the
operator's transmit offset. The engagement SHALL be refused, with the reason shown, when that offset is below 1000 Hz or when our own
call is not a standard call. Calling SHALL repeat each own period and SHALL stop after 4 transmissions without an answer; the Fox's period after the fourth is
still heard before the engagement ends.

#### Scenario: Fox works others

- **WHEN** the Hound is calling and the Fox sends messages to other stations
- **THEN** the Hound keeps calling

#### Scenario: Offset too low

- **WHEN** the transmit offset is 700 Hz and the operator picks the Fox
- **THEN** nothing is transmitted and the reason is shown

#### Scenario: No answer

- **WHEN** 4 calls bring no report
- **THEN** the engagement ends and nothing further is transmitted

### Requirement: FR-156 The Fox's report is answered on the Fox's frequency

A report to us SHALL be recognised both as `Q1OFZ Q3FOX -12` and as the second half of `Q9ABC RR73; Q1OFZ <Q3FOX> -12`. The third
field of a 0.1 message SHALL match when it is the chosen Fox or `<...>`, and SHALL NOT match another call. The Hound SHALL answer
`Q3FOX Q1OFZ R±NN`, where `±NN` is our measured SNR of the decode that carried the Fox's report, formatted and clamped by the existing
report code. The first transmission SHALL be at the audio frequency of that decode, ignoring the hold-transmit-frequency setting, and
SHALL NOT overwrite the operator's saved calling offset. After the first, the report SHALL be sent again in each own period until an
`RR73` completes the QSO (FR-157) or 3 have been sent. A repeat SHALL move 300 Hz from the Fox's frequency (up below 600 Hz,
otherwise down). A fresh report from the Fox SHALL NOT reset the count. The Fox's period after the third is still heard; without an
`RR73` the engagement then ends with no log entry. A report SHALL NOT be answered when no engagement is running.

#### Scenario: Report in the combined message

- **WHEN** the Hound is calling and `Q9ABC RR73; Q1OFZ <Q3FOX> -12` is decoded at 360 Hz
- **THEN** `Q3FOX Q1OFZ R±NN` is sent at 360 Hz

#### Scenario: Another Fox's hash

- **WHEN** the third field reads `<Q4OTH>`
- **THEN** the message is ignored

#### Scenario: Late report

- **WHEN** the report arrives after the engagement has ended
- **THEN** nothing is transmitted

### Requirement: FR-157 `RR73` completes and logs the QSO without a `73`

An `RR73` to us SHALL complete the QSO once the Hound has sent its report. It is either `Q1OFZ Q3FOX RR73` or the first half of
`Q1OFZ RR73; Q9ABC <Q3FOX> -09` (third field as in FR-156). On completion it is logged once, through the existing confirmation setting, with the Fox's full call, both
reports and the frequency the other QSO roles record (the dial frequency); the engagement ends and nothing is transmitted. No QSO SHALL be logged without it.

#### Scenario: Combined sign-off

- **WHEN** the report has been sent and `Q1OFZ RR73; Q9ABC <...> -09` is decoded in the Fox's period
- **THEN** one ADIF record is written and nothing is transmitted

#### Scenario: A combined message that reports to us again

- **WHEN** our report is pending and `Q9ABC RR73; Q1OFZ <Q3FOX> -12` is decoded
- **THEN** it is a new report to us, not a completion: nothing is logged and the count of sent reports is not reset

#### Scenario: Sign-off outside the Fox's period

- **WHEN** `Q1OFZ RR73; Q9ABC <Q3FOX> -09` is decoded in our own period
- **THEN** it is ignored

#### Scenario: Sign-off before our report

- **WHEN** the Hound is still calling and an `RR73` to `Q1OFZ` is decoded
- **THEN** nothing is logged

### Requirement: FR-158 The operator can always stop

Abort, switching Hound mode off, the transmit watchdog and the existing transmit interlocks SHALL end a Hound engagement exactly as
they end any other QSO. After completion or abort, "Resend last" SHALL NOT transmit a Hound message.

#### Scenario: Daemon stops during an engagement

- **WHEN** the daemon stops while an engagement is running and starts again
- **THEN** nothing is answered or transmitted until the operator acts: the engagement never saved the auto-answer setting

#### Scenario: Abort

- **WHEN** the operator aborts while the report is pending
- **THEN** transmission stops and later Fox messages are ignored
