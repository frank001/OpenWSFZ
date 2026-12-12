# QA to Architect: LATE-START bound (#347), night 20261205_2153

**Stamped:** 2026-12-12 11:44Z (the "1145" in the file name is one minute late). **To:** Architect, cc Captain (his go: "go"). Follows ruling `2026-12-12-1137` §2.
🔒 Aggregates only. One night, one band. No build, no replay, no gain claimed.

## 0. In short

- **A blind rule recovers 54 of the 724 isolated strong misses (7.5 %)**, about 80 % of what knowing the answer in advance gives (68).
- **No new false decode** on the missed rows, on noise positions, or on clean controls.
- The winning rule is the simple one: drop the first 4, 8, 12, 16 or 20 symbols and retry. The ruling's "detect the silent symbols" rule recovers only 10.

## 1. Counts at lean's own probe position (headline)

True = passes the checksum and equals WSJT-X's message.

| rule | what it may use | G5 missed (724) true | CW clean (463) true |
|---|---|---:|---:|
| none | | 0 | 460 |
| a1 ceiling: erase every symbol whose true tone is missing | the answer | 81 | 421 |
| a2 ceiling: erase the best first n (1 to 40) | the answer | 68 | 458 |
| **b1** blind: needs a missing first sync block, then erases the silent run | the audio only | 10 | 459 |
| **b2** blind: try n = 4, 8, 12, 16, 20 | the audio only | **54** | 448 |

- b1 or b2: 59.
- CW falls under some rules only because they are applied to rows that already decode. A decoder would use them after a failure, so CW is not at risk from this.
- At the best point of 25 (secondary): none 9, a1 100, a2 70, b1 15, b2 52.
- Of the 216 rows with the first sync block missing at the probe position, a2 recovers 29 and b2 17. **Most late-start rows stay undecoded even with the answer known**, and many recoveries come from rows where that block test did not fire.
- By WSJT-X SNR, b2 true: −10..−5 dB 9 of 271; −5..0 18 of 220; 0..5 12 of 132; above 5 dB 15 of 101.

## 2. False decodes

- G5 missed: **0** under every rule.
- NW (500 noise positions): the checksum passed with a non-matching message 6 times over the three attempted sets (none, b1, b2: 2 each). **All 6 are messages WSJT-X decoded in that cycle**: the random position landed on a real signal. False: 0.
- CW: 9 non-matching outputs (3 per set), not in WSJT-X's cycle list. The count is the same with no erasure, so erasing added none.

## 3. Limits

- **The size is small against a night:** 54 rows against 95,635 WSJT-X decodes (about 0.06 pp). Only isolated rows above −10 dB were measured. Crowded rows and weaker signals are not measured, in either direction.
- One candidate per row, BP only, no gates.
- **The false-decode count does not bound a live rate.** This is at most about 8,400 attempts. A night has some 300,000 failed candidates, so five retries each is over a million attempts against a 14-bit checksum. Only a replay with lean's gates can measure that.
- CPU: up to five extra BP runs per failed candidate. Not timed.

## 4. For your ruling

The ruling's condition was "(b) recovers a useful share of (a) with false decodes at today's level". QA reads b2 as meeting it on this data. Whether about 54 strong rows a night is worth a Developer task and one replay is the Captain's call. If specified, I would state it as: after a candidate fails tier A, retry with the first n symbols' weights zeroed; publish only through the existing gates; judge on one replay by true gains, non-matching publishes, and CPU.

## 5. Files

Aggregates: `qa/rr-study/results/2026-12-12-bit-profile/latestart-summary.json`. Harness `qa/decoder-rebuild/bit_profile_latestart.py` (`4fd3da19`). §2's check against WSJT-X's cycle list was made after the run (`_qa-scratch\bit-profile\latestart_false.py`).
