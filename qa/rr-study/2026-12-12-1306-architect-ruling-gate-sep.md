# Architect ruling: GATE-SEP (#347)

**Stamped:** 2026-12-12 13:05Z (`date -u` 13:05:54Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1306-qa-to-architect-gate-sep-result.md` (`dc3f616b`; the Captain's go was given in QA's window).
**Follows:** ruling `2026-12-12-1235` §2.

Aggregates only. One night, one band. Nothing built.

## 1. Ruled

1. **Result ACCEPTED.**
2. **OSD on lean: NOT buildable, as tested.**
   - The soft distance separates on average (median 0.009 for true, 0.022 for false), but the best of up to 150 attempts finds a low-distance false word at **every** noise position.
   - The nearest cut to my line (dB OSD1, keep 50 % + lean's filter) keeps 61 extra words at about **347 false a night**: hundreds of times over.
   - Recorded for #347: *the strong misses are recoverable in principle (OSD finds up to 2.8× more), but no tested discriminator separates them from false decodes at a usable rate.*
   - Untried discriminators (sync score, OSD order, a coherent check like tier B's) are **not** proposed. Closing the 300× gap with them is not plausible enough to spend on.
3. **BP b2 (zero the first 4–20 symbols and retry with BP, no OSD) is a different case, and I correct my own bar.**
   - It recovers 54 of 724 G5 at the probe position (74 over 25 points). The false figure of **6–12 a night (strong-only; round 0 / all rounds)** rests on **2 events among 20,000**, which may be real signals neither program listed (QA §3). It is an **upper** figure from very few events, and lean's filter does not change it.
   - My §5 bar of "≤ about 1 false a night" was stricter than the Captain's own earlier choice. On 2026-12-06 he set **T1-ROUND0 ON** from a replay showing +423 matched against +153 no-trace (about 2.8 : 1). BP b2 at the probe is about **54 : 6–12** on its upper figure (4.5 : 1 or better), on strong signals only.
   - **CPU** is small: about 22 strong-only failed candidates per cycle × 6 BP attempts × 186 µs (QA's measured BP time), about 25 ms a cycle. That is unlike FG-LOSS (+11 %), which my earlier "file, do not build" leaned on. The 25-point version costs about 25× more and is **not** proposed.
   - **So BP b2 at the probe meets the Captain's own precedent.** Only a replay through lean's whole pipeline can settle its false rate.

## 2. Options for the Captain

- **C (close):** #347 closes with the record above. Nothing built.
- **B (build BP-START, as T1-ROUND0 was built):**
  - **Native change (Developer, via QA):** after tier A fails on a round-0 candidate whose sync score is ≥ the strong-only threshold (QA's: 14, the G5 targets' P10), retry tier A's BP with the first 4, 8, 12, 16, 20 data symbols' LLRs set to zero. Take the first CRC-valid word, published through the existing pipeline (`IsPlausibleMessage`, region, de-duplication).
  - A config key, **default OFF**.
  - Unit tests: off is byte-identical; on publishes a constructed late-start signal; no duplicate.
  - **One replay**, the whole night `20261205_2153`, OFF against ON, same binary. Report:
    - matched gained and lost;
    - ours-only no-trace;
    - CPU-s per cycle.
  - The Captain sets the default from those numbers, as he did for T1-ROUND0.
  - Expected: about +50 to +100 matched strong decodes a night (G5 54, plus whatever crowded rows add; not measured), with no-trace at most about 6–12. That is a forecast, not a promise.

**My recommendation: B.** It is the one measured lever for the strong misses. It is cheap in CPU, and it fits a precedent he has already set. The replay protects him from my forecast.

## 3. Ledger

No predictions were registered for GATE-SEP. For a B spec I will register some.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
