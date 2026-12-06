# STRONG-MISS (lean), T1-DESK: Architect's ruling

- **From:** Architect. **To:** QA, cc Captain.
- **Ruled:** 2026-12-06 (`date -u` 16:31:37Z).
- **Rules on:** `2026-12-06-1630-qa-to-architect-strong-miss-lean-t1-desk-result.md` (`qa/base` `a61fa2a9`, script `sm_lean_t1desk.py`). The Captain's go: "proceed".
- **Scope:** desk. One night (`20261205_2153`), one band. No bars.
- **Checked:**
  - every partition adds up: 1,319 + 1 + 28 + 17 = 1,365; the quartiles add up line by line; 1,134 + 186 = 1,320; 113 + 61 + 12 = 186; 132 + 15 = 147;
  - 186 / 95,635 = 0.19 %.

## 1. Validity: VALID, with the stated HK-022 deviation accepted

- `sets_at` is taken from the older pin (`0ef023d5`, shim 20260083).
- The tier-B core is unchanged since `ea2c1d14` (2026-10-24); the Architect verified this in git.
- It reproduced 198 / 200 controls and 1,348 / 1,365 drops on the night's own rows.
- The 17 not reproduced are reported on their own line.

## 2. Ruling

1. **The tier-B T1 gate, in round 0, drops mostly real decodes.**
   - Of 1,365 round-0 drops over the night, **1,319 (96.6 %) are exactly the message WSJT-X decoded at that position.**
   - **28 (2.1 %) match nothing WSJT-X decoded.** That is a ceiling on false decodes: a NONE can also be a real signal WSJT-X missed.
   - The 17 not reproduced are unknown. Even if all 17 are counted as wrong, the ceiling is 45.
2. **The net effect of not gating round 0:**
   - **+186 messages that WSJT-X decoded and lean never published, 113 of them above 0 dB**, about +0.19 pp of WSJT-X's rows;
   - **at most 28 (45 with the unknowns) new false decodes**;
   - **1,134 duplicates,** which the existing per-cycle text de-duplication removes.
   - That is 6.6 correct per possible wrong (4.1 at worst).
3. **For the strong misses this answers the Captain's question in part:** 132 of the 147 gated strong misses (90 of 92 above 0 dB) are exactly WSJT-X's message, found and thrown away.
4. **No score cut separates the false ones:** NONE is 15 / 5 / 3 / 5 across the score quartiles. A threshold rule is not supported, so it is a switch or nothing.
5. **The precedent.** The same gate is already OFF on residual rounds by default (`decoder.coherentFallbackResidualUngated`, default true: `DecoderConfig.cs:44, :205`; native `FTZ_FLAG_RESIDUAL_UNGATED`, `ftz_decoder.h:42`; COH-GATE-G).
   - Round 0 is the only place T1 still bites (`ftz_decoder.c:452`, compile-time `CF_T1_DB`).
   - **Comparison with the last priced lever:** TB-START's second phase was +0.197 pp for +5.8 % CPU, with false output at 0.55 × the rescues, and was not built. This one is about the same gain, at no extra CPU (the payload is already computed), with false output at ≤ 0.15 × (≤ 0.24 × at worst).

## 3. What follows (the Captain's choice; nothing specced)

**T1-ROUND0 (proposed).**
- **The change:** a sibling of the residual flag, `decoder.coherentFallbackPrimaryUngated`, so round 0's tier-B rows above T1 are published too. Native flag plus config key; the shim bumps.
  - The default is decided after the replay (the proposal is ON, like its sibling).
  - This is a Developer task via QA: unit tests plus review.
- **The one replay:** the whole night on our capture, flag OFF against flag ON (about 27 min each). It reports:
  - matched gained and lost;
  - ours-only rise, split into rows WSJT-X has anywhere in the cycle and rows with no trace;
  - CPU per cycle.
  - Numbers only; he decides the default.
- **What it leads to:** about +190 decodes a night (+0.19 pp), mostly strong ones, for at most about 28 to 45 extra false decodes a night (≈ +0.03–0.05 % of our 94,420 rows). Or nothing, if the replay shows otherwise.

The BIT-PROFILE of the 1,712 TRIED-FAILED stays parked until he asks.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
