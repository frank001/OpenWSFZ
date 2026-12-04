# decodes-before-slot-end Specification

## Purpose
TBD - created by archiving change decodes-before-slot-end. Update Purpose after archive.
## Requirements
### Requirement: One extra first-round decode on the partial window publishes ordinary decodes before the slot ends

When `decoder.partialPassEnabled` is `true` (default; an absent key reads `true`), the daemon SHALL, once per window, when the window first holds `180000 - round(12000 x (15.0 - decoder.partialPassAtSeconds))` samples (default 13.0; clamped to 12.0 to 14.5), take a zero-filled copy of those samples and run one lean round 0 on it (no rounds, no residual, no cross-cycle stage, no extra round; the cycle's effort, CQ-AP and QSO-AP settings read once), with the input normalised by the level of the captured samples only. It SHALL skip the cycle, without waiting, when the decode gate is busy, when the dial frequency differs from the window's snapshot, or when fewer than 100 ms of budget remain; the budget SHALL be the time to the window's close less 200 ms. It SHALL save the native process-global decode state before the call and restore it afterwards, even when the call throws, and SHALL NOT write the cross-cycle store or a `lean:` line. Its rows SHALL go to the decode panel, `ALL.TXT`, UDP, PSK Reporter and filter admission through the same mapping and noise-suppression rules as batch 1, unmarked, all before the gate is released. The full-window batches SHALL omit, for those same sinks only, any text the cycle already published; the QSO services SHALL receive the full-window batches unfiltered; the cycle-audio archive SHALL be written once with the full-window count. The full-window decode's input, output, native state and cross-cycle store SHALL be identical with and without the pass. A pass that fails SHALL be logged and SHALL never stop the pump or the next cycle. The daemon SHALL write one line per cycle, counts and milliseconds only: `partial: cut_s=.. outcome=ran|skipped-busy|skipped-budget|skipped-dial|skipped-off|error rows=.. wall_ms=.. cpu_ms=.. fullRows=.. alreadyShown=.. partialOnly=.. gateWait_ms=..`. A stored `earlyDecodeEnabled` or `earlyDecodeCutSeconds` SHALL switch nothing on.

#### Scenario: A row appears once

- **WHEN** a message is decoded by the partial pass and again by the full window
- **THEN** the panel, `ALL.TXT`, UDP and PSK Reporter SHALL show it once, with the partial pass's values, and the QSO services SHALL receive the full batch

#### Scenario: Busy at the cut

- **WHEN** the previous cycle is still decoding at the cut
- **THEN** the pass SHALL be skipped as `skipped-busy` and nothing SHALL wait for it

### Requirement: The QSO services hear partial rows and never act on them

A partial batch (`DecodeBatch.PartialBatch`) SHALL update, while Idle, the answerer's snapshot used to validate external replies, and, while the caller awaits answers, the caller's record of responder decodes. It SHALL cause no state change, transmission, retry, repeat count, pending-target or jump-in firing, and no `late batch` log token.

#### Scenario: The partner's report in a partial batch

- **WHEN** the answerer waits for a report and a partial batch holds it
- **THEN** nothing SHALL change until the full window's batch 1, which SHALL behave as today

### Requirement: A clicked row's reply is queued for the next transmit window, and the latest click wins

When a click or an external reply arms a reply whose transmit phase is not the current slot's, the service SHALL schedule, through its time provider, a wake-up at the start of the next slot of that phase and send the reply then, whole, whether or not any decode batch has arrived. A click in the right phase SHALL fire at once as today. Arming a queued reply SHALL clear every other queued transmission of that service (CQ target, jump-in, pending responder, armed Resend last) and cancel its timer; arming Resend last SHALL clear a queued reply; Abort SHALL clear everything. A decode batch arriving after the timer fired SHALL send nothing extra, and a batch 1 of a cycle not later than the transition's cycle SHALL count no retry, consume no skip guard and repeat no CQ. A responder known only from a partial batch SHALL get the report with the SNR and grid of that row.

#### Scenario: Click at 13.5 s

- **WHEN** a row is clicked 13.5 s into the partner's slot N and no decode batch has arrived
- **THEN** exactly one whole transmission SHALL start at the start of slot N+1

#### Scenario: Batches after the queued reply

- **WHEN** batch 1 of slot N is then read after the transmission, followed by batch 1 of slot N+1
- **THEN** neither SHALL cause a retransmission or count a retry

#### Scenario: Second click

- **WHEN** a second row is clicked before the queued reply is sent
- **THEN** only the second row's reply SHALL be sent

