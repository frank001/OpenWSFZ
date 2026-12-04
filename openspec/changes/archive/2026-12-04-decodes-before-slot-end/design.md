## Decisions

The Architect's spec (§2 R1 to R11 and §9 R12) is the design. **QA's amendments below bind where they differ.** Reasons and line numbers: the (k) review.

- **C1: a batch from before our transmission is never a cycle.** In both QSO services, a batch 1 whose `CycleStart` is not later than the cycle of the last transition SHALL NOT enter the cycle paths: no retry, no change to the skip guard, no CQ repeat, no repeat counter, nothing sent. A reply sent by the R12 timer at the start of slot N+1 marks the transition at slot N, so batch 1 of N (read after the transmission) is ignored and batch 1 of N+1 (our own slot) is the one the skip guard consumes. The wake-up batches themselves are not subject to the rule.
- **C2: the timer names its slot.** The queued reply's timer is created through the service's `TimeProvider`, is due at the target slot's start, and posts a wake-up whose `CycleStart` is **target − 15 s**, not a value computed from the clock when it fires. If it fires while the clock is still before the target, it re-arms. Arming computes the current slot from `TimeProvider` too.
- **C3: one writer.** The partial pass does all its publishing (panel, `ALL.TXT`, filter admission, UDP, PSK Reporter, QSO channels, the cycle's text record) **while it holds the decode gate**. The channels are single-writer.
- **C4: the completeness test covers the lean code.** `HashStateCompletenessTests` SHALL parse `native/ftz_decoder/ftz_decoder.c` (included into `ft8_shim.c`), add the lean entry points the managed partial pass calls as reachability roots, and require every mutable static reached to be listed in the manifest. If this shows state the image lacks: extend the export, bump `FT8_SHIM_VERSION`, rebuild win-x64 and linux-x64, and tell QA. QA's reading expects no new image member and therefore no shim bump (comment-only manifest lines in `ft8_shim.c`, if any).
- **C5: the budget does not bound tier A.** Known from the code. No native change; do not promise the 200 ms margin in comments or docs.
- **C6: one queued transmission per service.** Arming a row click clears every other queued reply (answerer: CQ target and jump-in; caller: pending responder; both: an armed Resend last) and cancels the previous timer. Arming Resend last likewise clears a queued row reply. Abort clears all.

## Notes

- The partial batch number is `DecodeBatch.PartialBatch = 0`. Both services must test for it **before** the `BatchNumber > 1` dispatch, or it is treated as a cycle.
- `LateBatch.BatchesPerCycleFallbackOn` goes 6 → 7 (capacity 16). The PSK Reporter queue uses the same constant.
- Reuse from `30444ee0^`: the framer cut, the `Wait(0)` gate, the skip rules, the hash save and restore. Not the matcher, the marks or the `decode-early` message.

## Limits

See the (k) review: a hashed row can show twice with different texts; the external-reply snapshot moves to the new cycle 2 s earlier; a signal that starts late or is too weak for 13 s of audio arrives with the full window as today; on a busy band the pass is skipped while the previous cycle is still decoding.
