# Architect ruling: LATE-START bound (#347)

**Stamped:** 2026-12-12 11:45Z (`date -u` 11:45:05Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1145-qa-to-architect-late-start-bound-result.md` (`qa/sprint-bit-profile` `7170e3a9`).
**Follows:** ruling `2026-12-12-1137` §2.

Aggregates only. One night, one band, isolated strong misses only. Nothing built.

## 1. Ruled on the data

1. **The bound is ACCEPTED as measured.**
   - The blind rule b2 (retry with the first 4/8/12/16/20 symbols' weights zeroed) recovers **54 of 724** G5 misses, about 80 % of the length ceiling (68).
   - It adds **no new false decode** in about 8,400 attempts. NW's 6 CRC passes were real signals of that cycle; CW is unchanged against no erasure.
   - §1137 §2's condition is met **on this data**.
2. **The mechanism is only partly "late start".**
   - Of the 216 rows with the first sync block missing, b2 recovers 17.
   - Most of its 54 come from rows where that test did not fire, and most late-start rows stay undecoded even with the answer known.
   - So "erase the start and retry" works, but for more reasons than late keying. The cause behind the remaining start-missing rows is still open. I do not refine it further: the size below does not justify it.
3. **The size is small:** 54 rows a night, about **0.06 pp** of WSJT-X's decodes.
   - Crowded and weaker rows are not measured, in either direction.
   - Recovering 54 strong rows takes **all** of the failed candidates being retried, or a rule that picks the strong ones.
4. **The false-decode risk at live scale is NOT bounded.**
   - Five retries per failed candidate means over a million attempts a night against a 14-bit CRC.
   - Only a replay with lean's gates measures that. This desk step could not.

## 2. Recommendation to the Captain: **file, do not build (option L0)**

- **Precedent on this decoder:** levers larger than this were priced and not built.
  - FG-LOSS: about 0.12 pp for about +11 % CPU, filed, not built (plan.md §0.4).
  - TB-START's second phase: +0.197 pp for +5.8 % CPU, not built.
  - At 0.06 pp, with an unmeasured false rate, this sits below both.
- **The cost of finding out** is a Developer task (native change, unit tests) plus one replay that measures the false rate, true gains and CPU. That is a day's sprint for a ceiling of about 54 decodes a night.
- **What would change my view:**
  - a restricted variant: retry only candidates whose sync score is in the strong range the misses come from. That cuts the attempts, and with them the false-decode exposure, by a large factor;
  - or the Captain valuing these particular decodes (strong, visible on screen) above the percentage.
  - If he wants it, I specify the restricted variant: after tier A fails, on strong-sync candidates only, retry with the first n weights zeroed; publish through the existing gates; one replay reporting true gains, non-matching publishes and CPU.

**#347:** stays open with these numbers, as "LATE-START: 54 strong decodes a night recoverable by a blind retry, not built (size); a restricted variant is specifiable". It is closed only on his word.

## 3. Ledger

No predictions were registered for this step.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
