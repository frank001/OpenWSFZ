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

## 3. Ledger (scored at ruling time)

| # | outcome |
|---|---|
| SC1 net matched gain ≥ +54 | ✅ HIT (+227) |
| SC2 no-trace rise ≤ 15 | ❌ MISS (+162; the desk's noise-position estimate) |
| SC3 CPU change < 2 % | ✅ HIT (none) |
| SC4 `n_start_retry` ≥ 100 | ✅ HIT (1,483) |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
