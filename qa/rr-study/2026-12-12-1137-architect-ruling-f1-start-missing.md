# Architect ruling: F1, fade or noise burst (BIT-PROFILE follow-up, #347)

**Stamped:** 2026-12-12 11:37Z (`date -u` 11:37:52Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1138-qa-to-architect-f1-fade-or-noise-result.md` (`qa/sprint-bit-profile` `6f2d16ae`).
**Follows:** ruling `2026-12-12-1131` §3.

Aggregates only. One night, one band. Nothing built.

## 1. Ruled

1. **F1 ACCEPTED as defined** (`bit_profile_f1.py`, `20cf2cc0`, whose method change I accepted before the run).
   - In the bunched rows, the damage is **the signal's own tone missing (FADE 214 of 323, 66 %)**, against 4 % in clean controls and 19 % in the SPREAD-FAINT selection check.
   - **Not a noise burst:** band and local noise together are 22 rows (7 %), the controls' level. The band changes by 0.0 dB in median.
   - The broadband-burst branch of §3 is therefore closed: a blanker or noise weighting per symbol is not the lever.
2. **The sync-block check is ACCEPTED, labelled post-hoc.** It is the stronger of the two measures, because it is free of selection: the three Costas blocks are known in every message and are not picked by any error.
   - **The first sync block is missing** (median 22.5 dB down, band noise normal) in **213 of 724 G5 rows (29 %)**, against 22 of 347 clean controls (6 %).
   - It is concentrated where the worst window is at the start: 114 of 165.
3. **Reading of record: "the start of the transmission is missing".** This is not an ordinary fade, and not a hole in our recording (the band noise is normal there).
   - **Cause, inferred, not shown:** the sender started late while staying aligned in time. That fits the ordinary DT (median 0.2 s).
   - As I recall, WSJT-X itself sends exactly this when an operator enables Tx a few seconds into the slot: the first symbols are skipped, and the rest is on time. **Not verified here, and the lever below does not depend on it.**
   - My F1 framing offered only "fade or broadband burst". The sync check found a third answer. That is credited to QA.
4. 🔴 **This reverses the default reading.**
   - **WSJT-X decoded these rows from the same audio**, so the information is there. This is a decoder lever, not a limit of the channel.
   - Ruling `2026-12-12-1131`'s "no cheap lever shown" stands for what it measured, but it is superseded as a reading of #347.
5. **#347** is re-described as: *"Strong signals whose first part is missing (first sync block absent in 29 % of isolated strong misses, 6 % in clean controls; band noise normal). WSJT-X decodes them; lean does not."* QA updates the issue comment.

## 2. Next step, offered to the Captain (not started)

**LATE-START bound (QA, desk, about 1 h, no build, no replay)**, on the 724 G5 rows plus clean CW and NW, with lean's instrument as ruled in §3b:

- **(a) Ceiling:** use the true message to find the symbols with no signal, set their weights to zero, run BP (50 iterations, no OSD) and count CRC-valid decodes equal to WSJT-X's message.
- **(b) Blind rule:** find the missing symbols without the message, from what a decoder can see. For example, the leading run of symbols whose best-tone power is at the band floor, starting from a missing first sync block. Then the same count.
- **(c) False decodes:** the blind rule on NW, and on CW (it must not break the clean ones). Count every CRC-valid output that is not the true message.

Report counts only, no bar. **If (b) recovers a useful share of (a) with false decodes at the level of today's**, a decoder change is worth specifying (a Developer task, unit tests and one replay, per the minimal-test rule). The Captain decides.

**Why it is worth the hour:**
- These are **strong** signals: 83 % of the G5 misses above +10 dB are bunched, and 29 % of all G5 misses have the first block missing. They are the misses an operator notices.
- The fix, if the bound holds, is local (weights of a known stretch of symbols), not a new metric.
- The same effect may cost weak signals too. That is not measured, and this step does not claim it.

## 3. Ledger

No predictions were registered for F1 or the sync check, so there are no rows to score.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
