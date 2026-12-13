## ADDED Requirements

### Requirement: A recent-completion register records each QSO's completion and its save, in either order, keyed by the full call

The daemon SHALL keep, in memory, one entry per `(partner call, band, mode)` where the partner call is the call as exchanged, upper-cased, with only a trailing `/P`, `/M`, `/MM`, `/AM` or `/QRP` removed (a prefix form such as `DL/QAB1` SHALL stay whole), the band is derived from the dial frequency as the ADIF writer derives it and the mode is `FT8`. An entry SHALL hold the completion time, the last message we sent (`RR73` or `73`), our TX frequency and the time a record was logged. A completion (by the caller, by the answerer's `SendRr73` jump-in or by its `Send73`) SHALL set the completion fields and keep any logged time already there; `POST /api/v1/tx/log-qso` and every direct ADIF write SHALL set the logged time and SHALL create the entry when none exists, so the save arriving before the completion is recognised. An entry SHALL be dropped when its logged time and its completion time are both older than 10 minutes. The register SHALL read time from the injectable clock.

#### Scenario: The save arrives first

- **WHEN** a record for `QAB1` on 20 m is saved and 8 s later the QSO with `QAB1` completes
- **THEN** one entry SHALL exist holding both the logged time and the completion time

#### Scenario: Prefix forms do not collide

- **WHEN** a QSO with `DL/QAB1` is logged and a save for `DL/QXY2` on the same band follows within 10 minutes
- **THEN** the second save SHALL NOT be treated as a duplicate

### Requirement: The daemon re-sends RR73 by itself to a just-completed partner who repeats his report

When the answerer is active and Idle with no armed jump-in or pending target, `tx.autoAnswer` is true, and a decode in a batch is `OURCALL PARTNER R±NN` or `OURCALL PARTNER RRR` (the engage path's own classifiers), and the register holds that partner on the current band with the last message we sent `RR73`, completed at most 2 minutes ago, and fewer than 3 automatic re-sends have gone to that partner for this completion, the answerer SHALL transmit `PARTNER OURCALL RR73` on our last TX frequency in the opposite phase through the normal transmit path (so the PTT interlock, the watchdog and the last-start rule apply). It SHALL NOT enter `QsoComplete`, SHALL NOT publish `qsoReview`, SHALL NOT write ADIF, SHALL write one Information line naming the partner, the completion time, whether the QSO was already logged and the count `n/3`, and SHALL publish one `qsoResent` event with `partner`, `message`, `completedAtUtc` and `logged`. A repeated `RR73` from the partner SHALL NOT be answered automatically.

#### Scenario: A repeat within the linger

- **WHEN** a QSO with `QAB1` completed with our RR73 and 60 s later a batch holds `OURS QAB1 R-09`, with TX enabled
- **THEN** exactly one transmission of `QAB1 OURS RR73` SHALL be made, with no `QsoComplete`, no `qsoReview`, no ADIF write, one `qsoResent` and one log line

#### Scenario: Outside the limits

- **WHEN** the repeat arrives at 2 min 10 s, or with TX disabled, or as a fourth repeat within the linger, or on another band
- **THEN** nothing SHALL be transmitted

### Requirement: A double-click on a just-completed, already logged partner transmits as today but raises no dialog and writes no ADIF

When `POST /api/v1/tx/engage-decode` resolves to `SendRr73` or `Send73` for a partner whose register entry (same band, mode `FT8`) shows a logged time within 10 minutes, the transmission SHALL happen exactly as today, the completion SHALL NOT publish `qsoReview` and SHALL NOT write ADIF, `qsoResent` SHALL be published and the log line SHALL say so. When the register shows no logged time for that partner, or the entry is older than 10 minutes, the behaviour SHALL be exactly today's (a dialog, or a direct write when confirmation is off). The abort-then-engage semantics and the validator SHALL be unchanged.

#### Scenario: Re-engage after the save

- **WHEN** the QSO with `QAB1` was logged and 40 s later `engage-decode` is posted for `OURS QAB1 R-09`
- **THEN** the transmission SHALL be made as today, with no `qsoReview`, no ADIF write and one `qsoResent`

#### Scenario: Re-engage when nothing was logged

- **WHEN** the QSO with `QAB1` completed but no record was saved and 40 s later `engage-decode` is posted for `OURS QAB1 R-09`
- **THEN** the completion SHALL publish `qsoReview` (or write the record) as today

#### Scenario: Re-engage long after

- **WHEN** the same `engage-decode` is posted 11 minutes after the logged time
- **THEN** the behaviour SHALL be exactly today's

### Requirement: The save endpoint refuses a duplicate unless it is confirmed, and the dialog offers "Save anyway"

`POST /api/v1/tx/log-qso` SHALL accept an optional boolean `confirmDuplicate` (default false). When the register shows a logged time within 10 minutes for the same partner call, band and mode and `confirmDuplicate` is not true, it SHALL answer 409 with `{ "reason": "duplicate", "loggedAtUtc": ... }` and write nothing. With `confirmDuplicate` true it SHALL write as today and log one Information line saying a duplicate was confirmed. The log dialog, on that 409, SHALL show "Already logged at hh:mm:ssZ. Save another record?" with Save anyway and Cancel. A direct ADIF write (confirmation off) SHALL skip a duplicate and log one Information line.

#### Scenario: The guard

- **WHEN** `QAB1` is saved on 20 m, saved again 3 minutes later, saved again with `confirmDuplicate` true, `QAB1` is saved on 40 m, and `QAB1` is saved on 20 m 11 minutes after the first save
- **THEN** the answers SHALL be 200, 409 `duplicate` with `loggedAtUtc` and nothing written, 200 written with one line, 200, and 200

### Requirement: `POST /api/v1/tx/resend-last` arms the last message for the start of the next own slot, and never late

`POST /api/v1/tx/resend-last` SHALL arm the last transmitted message for the start of the next own-phase slot; when it is posted at or after 0.5 s into an own slot it SHALL wait for the next own slot, so no part of the clip is skipped. It SHALL be accepted only when `tx.autoAnswer` is true and either a QSO is in a `Wait*` state or the register shows a completion at most 2 minutes old. In a `Wait*` state the armed resend SHALL replace the automatic retransmission of that slot (exactly one transmission, never two) and count as one retry; after a completion it SHALL send the RR73 or 73 again with no dialog, no ADIF write and a `qsoResent` event. It SHALL answer 409 `transmitting` while keyed or in a `Tx*` state, 409 `nothing-to-resend` when nothing has been sent, and 409 `tx-disabled` when TX is disabled. Abort SHALL cancel an armed resend. The router SHALL send the request to the active service, or to the answerer after a completion.

#### Scenario: Timing

- **WHEN** it is armed at 0.2 s into an own slot, and when it is armed at 3 s into an own slot
- **THEN** it SHALL fire in this slot from its start, and at the next own slot's start with no clip skipped

#### Scenario: Guards and abort

- **WHEN** TX is disabled, or the transmitter is keyed, or nothing has been sent, or abort follows arming
- **THEN** the answers SHALL be 409 `tx-disabled`, 409 `transmitting` and 409 `nothing-to-resend`, and nothing SHALL fire after the abort

#### Scenario: Armed in a Wait state

- **WHEN** the state is `WaitReport` with last message `OURS QAB1 -09` and a resend is armed
- **THEN** one transmission SHALL be made in the next own slot and it SHALL count as one retry

### Requirement: The QSO block shows a Resend last button, the partner and the step

The QSO block SHALL show a Resend last button naming the message it will send (for example "Resend: `QAB1 Q1AA RR73`"), enabled only when `POST /api/v1/tx/resend-last` would be accepted and showing "armed for hh:mm:ssZ" until it fires; the STATE line SHALL also name the partner and the step. There SHALL be no Retry button and the TX 1 to 3 rows SHALL stay non-clickable.

#### Scenario: Not accepted

- **WHEN** nothing has been sent, or TX is disabled
- **THEN** the button SHALL be disabled

### Requirement: The decode list holds new rows while the pointer is over it during a QSO

While the QSO state is not `Idle` and the pointer is over the decode list, new batches SHALL be held and not dropped, with a badge "n new" at the top of the list; the held rows SHALL be inserted in order, newest on top, with the 200-row cap applied, when the pointer leaves the list, when 15 s have passed since the first held batch, or when the QSO returns to `Idle`. In `Idle` rows SHALL arrive as today, with or without the pointer. On a touch device nothing SHALL be held. The double-click handler and the row content SHALL be unchanged.

#### Scenario: Hold and release

- **WHEN** the state is not Idle, the pointer is over the list and three batches arrive, and then the pointer leaves
- **THEN** the batches SHALL be held with the badge and inserted in order on leave; after 15 s with the pointer still over the list they SHALL be inserted; and with the state Idle and the pointer over the list nothing SHALL be held

### Requirement: A re-send writes one transcript event and no partner-change separator

On `qsoResent` the page SHALL append one transcript line of kind `event`, "RR73 re-sent (QSO already logged)" or "RR73 re-sent (QSO not yet logged)", and SHALL NOT append a partner-change separator for a re-send to the same partner.

#### Scenario: The current partner

- **WHEN** `qsoResent` arrives for the current partner
- **THEN** one `event` line SHALL be appended and no `partner-change` line
