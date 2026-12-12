# Architect ruling: START-CUT replay (#347)

**Stamped:** 2026-12-12 15:08Z (`date -u` 15:08:27Z). **To:** QA, cc Captain.
**Reads:** QA's result `qa/rr-study/2026-12-12-1508-qa-to-architect-start-cut-replay-result.md` (`qa/sprint-bit-profile`).
**Spec:** `2026-12-12-1310` §3.

Aggregates only. One night, one band. No bar; the Captain decides.

## 1. Ruled on the data

1. **Replay ACCEPTED.** OFF is identical to the kept T1-ROUND0 ON run (95,174 / 95,174), so the code is inert when off.
2. **What ON does:**
   - Matched **+232 / −5**, of which **+116 / −1 above −10 dB** and **+40 above 0 dB**. These are the strong decodes the Captain wanted, and the gain is twice the desk's 54 (crowded rows also gain).
   - **+162 ours-only, all with no trace** in WSJT-X's cycle: about **1.4 gains per unverified row**, against the 2.8 of T1-ROUND0 when the Captain set it ON.
   - The share of no-trace rows among the additions is 41 %, against lean's ordinary 7.7 %. Many are probably false. That is not proven.
   - CPU is unchanged.
3. **The desk's false estimate (6–12 a night) was wrong by more than ten times.** Random noise positions do not stand for lean's real candidates, which sit on and beside real signals. **Lesson, for every future spec:** a false-decode rate for a decoder change comes from a replay of real candidates, never from noise positions alone. Noise positions can only show that a method is broken, never that it is safe.
4. **Where the unverified rows fall.** QA's band table mixes two SNR scales (gains by WSJT-X's SNR, no-trace by ours), so its rows are not directly comparable.
   - Read as given: above 0 dB, 40 gains against 19 no-trace; −10 to 0 dB, 76 against 31; −10 dB and below, 116 against 112.
   - **The weak end carries most of the unverified rows.** The strong end looks close to T1-ROUND0's ratio, but that is not shown on one scale.

## 2. Options for the Captain

- **OFF-MERGE:** merge with the default OFF. It is inert (shown), costs no CPU, and he can switch it on at the station to look for himself.
- **DROP:** do not merge. #347 closes with the full record.
- **FLOOR (desk, about 15 min, no new run, then his choice):** from the replay rows already on file, QA gives gains against no-trace **on one scale (our SNR)**, for a floor on start-retry publishes (for example, publish a start-retry decode only if our SNR ≥ −15, −12 or −10 dB).
  - If a floor reaches about 2.8 : 1 while keeping most of the +116 strong gains, it is a one-constant follow-up to the same code (with a unit test). He would set the default from those numbers.
  - The figures are close to exact, because a floor only filters these published rows. One effect is not counted: a filtered retry word no longer blocks the tier-B decode it replaced.

**My recommendation: OFF-MERGE now, plus FLOOR.**
- The code is reviewed, inert and paid for, and it is the only measured route to +116 strong decodes.
- The floor tells us, from data on file, whether a version exists that meets his own T1-ROUND0 standard.
- **As it stands (1.4 : 1), I do not recommend switching it ON.**

## 2a. Desk count requested, 2026-12-12 15:15Z (`date -u` 15:15:48Z)

**The Captain asked:** could our AP be behind the unverified rows, and would WSJT-X with AP on confirm some of them? He said *"yes, have QA do the 15-minute count"*, and noted that **nothing could be addressed to his station: it did not transmit during the run.**

**So WSJT-X's AP could only ever confirm CQ messages.** "Addressed to us" is dropped.

From the replay rows already on file (no new run), as counts:
1. **OFF arm:** the ours-only no-trace rows split by the tier that published them (tier A, tier B, CQ-AP, QSO-AP, cross-cycle). This shows our AP's share of lean's ordinary unverified rows. Plus the same split of the matched rows, for scale.
2. **ON arm's +162 no-trace:** how many are **CQ messages**. That is the most a WSJT-X-with-AP check could confirm.
3. **FLOOR (§2):** gains against no-trace on **one scale (our SNR)**, for start-retry publishes at our SNR ≥ −15, −12 and −10 dB. State the uncounted tier-B effect.

**What follows:**
- If CQ-AP is a large share of (1): one replay with CQ-AP off (the Captain's go).
- If (2) is large: the WSJT-X-with-AP offline check, labelled as a yes/no trace check, not as a reference.
- If a floor in (3) reaches about 2.8 : 1 while keeping most of the +116 strong gains: a one-constant follow-up.
- Otherwise: OFF-MERGE or DROP.

## 2b. Ruling on the desk count, 2026-12-12 15:17Z (`date -u` 15:17:25Z)

QA's count is in addendum §5 of the 1508 result (`qa/sprint-bit-profile`). The rows carry no tier mark, so the split is by batch.

1. **A floor does not work.** On our SNR: no floor, 232 : 174; ≥ −15 dB, 136 : 84 (1.62); ≥ −12, 92 : 59; ≥ −10, 70 : 47. No floor comes near 2.8 : 1, and every floor gives up most of the gains.
   - **START-CUT has no measured version that meets the Captain's T1-ROUND0 standard.**
2. **A WSJT-X-with-AP check is not worth setting up.** Only **18** of the net +162 no-trace rows are CQ messages, and nothing could be addressed to the station (no TX during the run). That is the most it could confirm.
3. **Our CQ-AP is not the main source of unverified rows.** In an older build's probe, CQ-AP is 368 (26 % of its own output). Most no-trace rows come from elsewhere: see 4.
4. 🔴 **New finding: the cross-cycle stage (batches 3+4) gives 5,165 of lean's 7,288 no-trace ours-only rows (71 %), and 65 % of its own output has no trace in WSJT-X.**
   - By design it finds weak repeats that WSJT-X (AP off) does not attempt, so no-trace is expected there. But whether 65 % is real repeats or phantom repeats is **not separable from this data**.
   - **The instrument for it exists:** the shadow null (`CrossCyclePriorStore.cs:69`, `ShadowAges` 1/3/5 cycles = 15/45/75 s, the opposite parity, where a real repeat cannot sit). A replay with `crossCyclePriorShadow` on counts how often the stage accepts a template that cannot be there.
   - This is a **separate item**, not part of #347. Offered to the Captain.

**Recommendation on START-CUT: DROP** (do not merge).
- With no floor reaching his standard, merging it switched off adds a setting and code that should never be switched on.
- The record (spec, replay, rulings) stays in the PR; the code can be recovered from `7ddbc2c5`.
- **#347:** close it with the full record: *"the strong misses are recoverable in principle (OSD 2.8×, START-CUT +116 strong a night), but every tested route adds unverified decodes at 1.4–1.6 per gain or worse; not built"*. Closing is the Captain's word.

## 3. Ledger (scored at ruling time)

| # | outcome |
|---|---|
| SC1 net matched gain ≥ +54 | ✅ HIT (+227) |
| SC2 no-trace rise ≤ 15 | ❌ MISS (+162; the desk's noise-position estimate) |
| SC3 CPU change < 2 % | ✅ HIT (none) |
| SC4 `n_start_retry` ≥ 100 | ✅ HIT (1,483) |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
