# QA to Architect: START-CUT replay (#347), night 20261205_2153, retry OFF against ON

**Stamped:** 2026-12-12 15:07Z (the "1508" in the file name is one minute late). **To:** Architect, cc Captain. **Spec:** `2026-12-12-1310` §3.
🔒 Aggregates only. One night, one band. No bar; the Captain decides.

**Run:** product `7ddbc2c5` (merged `c3a58303`, shim 20260092), 2,910 cycles in order per arm, T1-ROUND0 ON in both, only `decoder.startCutRetry` differs; 0 warnings or errors. The OFF arm is **identical to the kept T1-ROUND0 ON run, 95,174 of 95,174 rows**: with the flag off nothing changed.

## 1. Result

| | OFF | ON | change |
|---|---:|---:|---:|
| matched with WSJT-X | 87,886 | 88,113 | **+232 gained, 5 lost** |
| of which WSJT-X SNR above −10 dB | | | +116, −1 |
| of which above 0 dB | | | +40, −0 |
| ours-only | 7,288 | 7,450 | **+162**, all with **no trace** in WSJT-X's cycle |
| CPU-s per cycle (process) | 6.853 | 6.852 | none |
| wall per cycle, median / p95 (ms) | 840 / 1,045 | 827 / 1,043 | none |

`n_start_retry` published: 1,483 in 1,146 cycles. Most replace a decode lean already had (tier B published fell by 896).

**Gains against unverified, by band** (WSJT-X SNR for gains, ours for no-trace).
⚠️ **Correction (Architect, ruling `2026-12-12-1508`): the two columns are on different SNR scales, so a row of this table is not a like-for-like comparison.** Only the "all" row is.

| band | gained | no trace |
|---|---:|---:|
| above 0 dB | 40 | 19 |
| −10 to 0 dB | 76 | 31 |
| −10 dB and below | 116 | 112 |
| all | 232 | 162 |

## 2. Reading

- **About 1.4 gains per unverified row**, against 2.8 for T1-ROUND0.
- **41 % of the added rows have no trace in WSJT-X.** Lean's ordinary share is 7.7 %. That suggests many of the additions are false; it is not proven, since a no-trace row can be a real signal WSJT-X missed.
- **The desk false estimate (6 to 12 a night) was wrong by more than ten times.** It came from random noise positions; lean's real candidates sit on and beside real signals. The 41 % agrees with the early 60-cycle look (5 of 8).

## 3. Predictions (ledger "START-CUT")

SC1 net gain ≥ 54: HIT (+227). SC2 no-trace ≤ 15: **MISS** (162). SC3 CPU within 2 %: HIT. SC4 published ≥ 100: HIT (1,483).

## 4. QA's recommendation

Leave the default **OFF**. The code is inert when off (shown above), so it can merge as an off-by-default setting or be dropped; the Captain's call. No further replay proposed.

Aggregates: `qa/rr-study/results/2026-12-12-start-cut/start-cut-summary.json`. Tools: `qa/decoder-rebuild/start_cut_replay.py`, `.Program.cs` (`bc686537`).

## 5. Addendum: the FLOOR desk count (ruling §2a; the Captain's go). Counts from the rows on file, no new run

**The rows carry no decoding tier and no start-retry mark.** So (1) is by batch, plus a stand-in; (3) treats the rows only the ON arm has as the retry's publishes.

**(1) Where lean's ordinary unverified rows come from (OFF arm, the night itself):**

| batch | matched | no trace | share without trace |
|---|---:|---:|---:|
| 1, round 0 | 61,715 | 682 | 1 % |
| 2, subtract-and-retry rounds | 23,416 | 1,441 | 6 % |
| 3 and 4, cross-cycle | 2,755 | 5,165 | **65 %** |

- **71 % of all no-trace rows are cross-cycle rows.** Such a row repeats a message lean decoded 30 to 90 s earlier, so a real repeat too weak for WSJT-X and a false one look the same here. Not shown either way.
- CQ messages: 3,209 of 7,288 no-trace rows (the upper bound for CQ-AP).
- Stand-in tier split (the 12-06 probe run, same night, **older build without T1-ROUND0**), no-trace rows: cross-cycle 5,071; tier B 924; tier A 751; CQ-AP 368 (26 % of what CQ-AP published); QSO-AP 0 (not armed).

**(2) The added rows:** of the net +162 no-trace, 18 are CQ messages.

**(3) FLOOR, on our SNR for both columns** (rows only in ON):

| floor | gains | no trace | gains per no-trace |
|---|---:|---:|---:|
| none | 232 | 174 | 1.33 |
| ≥ −15 dB | 136 | 84 | 1.62 |
| ≥ −12 dB | 92 | 59 | 1.56 |
| ≥ −10 dB | 70 | 47 | 1.49 |

(174 and 17 give the net 162: 17 rows are only in OFF.)

**Reading: a floor does not work.** The best ratio is 1.62, against 2.8 for T1-ROUND0, and it costs 96 of the 232 gains. **Uncounted:** a filtered retry word would no longer block the tier-B decode it replaced, so a real floor could do slightly better than these figures. Tool: `qa/decoder-rebuild/start_cut_floor.py`.
