## Context

The build must classify rows exactly as the desk count did (`qa/rr-study/bit-metrics/osd_act.py`): QA checks it row for row against the replay's rows (spec §7).

## Decisions

**D1. The test.** For a tier-OSD row that passed the OSD-SEEN gate and `IsPlausibleMessage`:
- **L-PAIR** applies when the message has exactly two call fields, both readable (none `<...>`), by `OsdSeenGate.Fields`. It passes when those two calls (unordered) appeared together in one row of an **earlier** cycle, at most 60 minutes before.
- **L-GRID** applies when `sender_grid` (below) gives a result. It passes when that call sent that same grid in a row of any earlier cycle. A grid the call never sent **fails**.
- **Actionable** = at least one test applies and every applicable test passes.

**D2. `sender_grid`, ported exactly** (from `qa/decoder-rebuild/call_check_grid.py`): split on spaces; drop a leading `TU;`; none unless at least 3 tokens, the last one matches `^[A-R]{2}[0-9]{2}$` and is not `RR73`; none if the message has no readable call; if the first token is `CQ`, `QRZ` or `DE`, the sender is the first readable call field (modifier skipped); else if there are two call fields and the second token is not `<...>`, the sender is the second token without `<>`, upper-cased; else none.

**D3. The store** is fed at the same point and from the same rows as `OsdSeenGate` (published rows that are neither ordered-statistics nor cross-cycle, after the cycle's gating): add pair → last-seen and call → grids maps. Entries older than 24 h may be dropped. In memory, empty at daemon start. The classify and record methods are reachable from `Ft8.FitProbe` (InternalsVisibleTo), for QA's row-for-row check.

**D4. Decide before the row is mapped.** A suppressed row must leave no trace: not published, not counted as published, not in the cycle's de-duplication of texts, not stored. It is counted in `osd_unconfirmed` whether it is hidden or shown.

**D5. Flags on `DecodeResult`.** `OsdActionable` (server side) and a **serialised** `osdUnconfirmed` (true only for a shown non-actionable row), so the panel can mark and block it. `OsdRescued` stays as it is. ALL.TXT lines keep the WSJT-X format: **the mark is in the panel only**.

**D6. Channels.** Actionable OSD rows go to PSK Reporter and external reporting, including when the batch is nothing but such rows. Answerer, caller and hound channels get no OSD row and no OSD-only batch, not even an empty one (`DecodePump.WithoutOsd` and the early return at `:366`). Unconfirmed rows go to no channel.

**D7. Panel.** An unconfirmed row carries a visible tag and a tooltip, its double-click does nothing, the single click that selects a responder in calling mode (`web/js/main.js:1318`, `postTxSelectResponder`) does nothing, and the phone action sheet offers no answer or select action for it: every manual engage path in the panel refuses it. Actionable OSD rows are unmarked and behave as any row. The `engage-decode` API is not changed.

**D8. Setting.** `decoder.osdShowUnconfirmed`, bool, default false (absent reads false), config file and API only, POST an overlay, read once per cycle.

**D9. The engaged partner (spec amendment 2; this is the one exception to D6).** While a QSO is in progress with station P, an OSD row addressed to us from P (first call field ours, second P's, matched as the controller already matches them) is actionable whatever D1 says, is published unmarked, and is given to the channel of the controller running that QSO, on the existing late-batch path. The controller accepts it only as it accepts any decode. Nothing else changes in D6.
- **Only an existing partner.** With no partner (idle, or calling CQ before a station is selected) no OSD row is delivered: no OSD row can start a QSO. So a first reply to our CQ never comes from OSD; a first reply to **our call to P** can.
- **Not the hound channel:** Hound mode gets no OSD row.
- **The decoder must know too:** suppression happens in the decoder (D4), so a failing row from P must be recognised there, not only in `DecodePump`. Spec amendment 3 (§8c) puts the test in `Ft8Decoder`: it already reads the engaged partner once a cycle for QSO-AP (`_apConstraints`, `MycallBits` / `HiscallBits`, `Ft8Decoder.cs:678-680`). Mark such a row (for example `OsdInQso`); the pump gives only marked rows to the engaged controller's channel. **Confirm that `_apConstraints` is set only while engaged with a partner, never while just calling CQ** (`QsoAnswererService.cs:2064-2149`, `QsoCallerService.cs:1690-1766`); if it is also set then, use the controller's engaged state instead. If it is null in some engaged state (for example a call that does not pack), no row is delivered; say which states those are.
- **It skips the OSD-SEEN gate** (the Captain's "B", 2026-12-13, raised by the Developer): the gate needs every call heard earlier, ours included, and we never decode ourselves, so it would refuse most first replies. The engagement vouches for both calls. `IsPlausibleMessage` still applies; no other row skips the gate (FR-172 is amended for this case only).
- Counter `osd_qso=` in the log.

## Risks

- A right pair with a wrong report passes the test and can now be spotted. Stated to the Captain; not solvable here.
- A UDP Reply on an actionable row is ignored (the answerer only accepts a CQ from its own batch). Intended.
- With both OSD keys off nothing may change.
- A corrupted OSD copy of the partner's own message can now advance a QSO and key the transmitter. Only the controller's expected-next rule limits it; unmeasured (the recorded nights were receive-only). The Captain accepted it (spec §8b).
