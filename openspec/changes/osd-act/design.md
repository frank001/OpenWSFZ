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

## Risks

- A right pair with a wrong report passes the test and can now be spotted. Stated to the Captain; not solvable here.
- A UDP Reply on an actionable row is ignored (the answerer only accepts a CQ from its own batch). Intended.
- With both OSD keys off nothing may change.
