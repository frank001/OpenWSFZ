## Context

The Architect's spec, `qa/rr-study/2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md`, with §4a overriding §2. QA's (k) review is `2026-12-12-2007-qa-k-review-osd-rescue-build.md`. Line numbers are at `main` `4efef424`.

## Decisions

**D1. Where the step runs (§4a K2).** A separate job, last in round 0, after CQ-AP, over candidates with sync score at or above `FTZ_START_RETRY_MIN_SCORE` (14) that have no result from tier A, START-CUT, tier B, QSO-AP or CQ-AP. It checks the budget between candidates, as tier B does. It runs before the round-0 hand-off, so its rows are in batch 1.

**D2. The arm, exactly as measured.** Likelihoods: lean's max-difference bit rule on linear amplitude `10^(dB/20)` (`qa/decoder-rebuild/bit_profile_rescue.py`, `extract`), at the candidate's own position. Start variants none, 4, 8, 12, 16, 20 (bits `0..3n-1` zeroed). Per variant: belief propagation with tier A's normalisation, iteration count and CRC; if that fails, the order-2 OSD on the same (zeroed) vector. The first CRC-valid word that is not all zero ends the candidate. No `nhard` or correlation limit. **Check that the degenerate-input guard of `ftx_tier_a_llr` does not refuse amp-scale values**: the desk had no such guard.

**D3. The OSD.** Our own code, from Fossorier and Lin (1995): Gaussian elimination on the most reliable independent positions, then all flips of order 0, 1 and 2, each screened by CRC-14; of the CRC-valid candidates, the one with the smallest soft distance. `qa/decoder-rebuild/osd_desk.py` is the reference. The vendored `osd_decode` is not used.

**D4. Returned only (§4a K1).** A tier-OSD result is not subtracted in any round, not entered in the payload or text de-duplication, not counted as decoded for fit-skip, and is unpacked with a **lookup-only** hash interface (nothing saved, no 12-bit-hash accounting). An OSD payload equal to another tier's result of the cycle is dropped. It must never displace an ordinary result when the result array fills, or mark the cycle abandoned.

**D5. The gate, OSD-SEEN (managed).** An OSD row is published only if `IsPlausibleMessage` accepts it and every callsign field of the text is in the seen store with a last-seen time from an **earlier** cycle, at most 60 minutes before this one. No pair test. A hashed `<...>` field, or no callsign field at all, refuses the row. Callsign fields: after `CQ` / `QRZ` / `DE` the one call (a modifier skipped); a DXpedition text its three calls; otherwise the first two tokens (a leading `TU;` skipped); `<CALL>` counts as CALL. This is what the desk measured (`qa/decoder-rebuild/call_check.py`, `fields`).

**D6. The seen store.** Callsign to last-seen time, in memory, empty at start, entries older than 60 minutes dropped. Fed after a cycle's publish from its rows of batches 1 and 2 that are not tier OSD. Cross-cycle rows never feed it, and neither do OSD rows. Whether partial-pass rows feed it does not matter for the gate (same cycle); they may.

**D7. `seen` and order in `MapLeanRow`.** An OSD row is added to the cycle's text set only after it has passed the gate and the plausibility filter, and OSD rows are mapped after the non-OSD rows of their batch, so a non-OSD row of the same text wins. A later batch's row with the text of an already published OSD row is not published again; it **must still feed** the seen store and the cross-cycle prior store (it is a real, non-OSD decode).

**D8. Marker and fan-out.** A marker on `DecodeResult`, not serialised (the panel, ALL.TXT format and datagrams are unchanged), readable by the replay harness. Rows carrying it are shown and logged, and are **not** passed to the answerer, caller or Hound services, to PSK Reporter, or to the external (UDP) reporting feed, on every publish path (`DecodePump.cs:328-330`, `:357-359`, and any other). The UDP exclusion is QA's cautious reading of §4a K4: a UDP consumer can re-spot publicly. The OSD row never enters the cross-cycle prior store (`xcBatch: 0`).

**D9. Partial pass (§4a K3).** The flag is never set on the partial-pass call.

**D10. OSD rows are published LAST (amendment 2, spec §4b). D7 is void.** The step still runs in native round 0, unacted on. Managed holds the tier-OSD rows back from batch 1 and gates them only after all rounds, the cross-cycle stage and its extra round. A row is published only if **no other tier published that text in the cycle**, and it goes out with the last batch. The gate is unchanged (earlier cycles only; OSD rows feed neither the seen store nor the prior store). The rule that must hold: **with the key on, every non-OSD row is exactly as with the key off, and OSD only adds rows.** The same must hold for what the consumers receive:

- where the last batch would not exist, or would be empty, without the OSD rows, the answerer, caller, Hound, PSK Reporter and external feed must receive **nothing they would not receive with the key off** (no extra or empty batch);
- the staged and the non-staged publish paths both follow this;
- `round0Count` and the batch split must stay right when native's hand-off includes rows that managed no longer publishes in batch 1.

## Risks

- **CPU** is unmeasured; the replay measures it.
- **A false row that keeps both calls** and garbles only the report passes the gate. The setting is on by default (the Captain, 2026-12-13); no OSD row can start a transmission or leave the station.
