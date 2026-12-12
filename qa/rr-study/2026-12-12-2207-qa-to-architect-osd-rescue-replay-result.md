# QA to Architect: OSD-RESCUE replay result

**Stamped:** 2026-12-12 22:07Z (`date -u`). **Spec:** `2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md` §3.
**Build:** `e0af38c0` (shim `20260093`, v1.19, `libft8.dll` `75c07885…`), reviewed APPROVED, `pre_merge_check` PASS with the two usual warnings on `ac1d3d55`.
**Run:** night `20261205_2153`, all 2,910 cycles, our capture, one binary, today's defaults, `decoder.osdRescue` OFF then ON. Harness: START-CUT's plus the key and counters (scratch `StatsSink` patch). Analysis: `qa/decoder-rebuild/osd_rescue_replay.py`, committed before the run. Counts: `results/2026-12-12-osd-rescue/osd-rescue-summary.json`. Aggregates only.

**Check of the run:** the OFF arm equals START-CUT's ON arm of this night **row for row, 95,563 of 95,563**. With the key off the build changes nothing.

## 0. Result

1. **Matched with WSJT-X: +543** (575 gained, 32 lost), 88,113 → 88,656.
2. **CPU: +1.3 % decoder** (5.500 → 5.571 CPU-s per cycle); no abandoned cycle; same number of rounds; decode time p95 1,021 → 1,023 ms.
3. **The no-trace OSD rows look as real as matched rows** on the tests the gate did not use.
4. 🔴 **But 728 of the 1,583 OSD rows are decodes the OFF arm already had**, from a later round. With the key on they are tagged OSD, so they no longer reach GridTracker, PSK Reporter or auto-QSO. **QA recommends not turning it on until that is fixed.**

## 1. Matched gained and lost

| WSJT-X SNR | gained | lost |
|---|---:|---:|
| above 0 dB | 65 | 2 |
| −10 to 0 dB | 125 | 5 |
| −10 dB or lower | 385 | 25 |

## 2. OSD rows (ON arm)

| | count |
|---|---:|
| Published (all in batch 1) | 1,583 |
| Matched by WSJT-X | 1,221 (77.1 %) |
| No trace in WSJT-X | 362 (300 two-call, 62 CQ; 312 at −10 dB or lower by our SNR) |

## 3. Tests the gate did not use

| | no-trace OSD rows | matched OSD rows | yardstick (2,000 matched rows) |
|---|---:|---:|---:|
| Pair seen later (of testable) | 222 of 300 (74.0 %) | 709 of 991 (71.5 %) | 1,061 of 1,419 (74.8 %) |
| Grid consistent (of those with another to compare) | 218 of 219 | 656 of 656 | 1,126 of 1,126 |
| Passes either | 319 of 362 (88.1 %) | 1,022 of 1,221 (83.7 %) | 1,697 of 2,000 (84.9 %) |
| Passes neither | 43 | 199 | 303 |

The no-trace rows pass no less often than real ones. **Limit:** a word with both calls right and only the report garbled passes both tests; nothing here can see it.

## 4. CPU and counters

| | OFF | ON |
|---|---:|---:|
| Decoder CPU-s per cycle | 5.500 | 5.571 |
| Process CPU-s per cycle | 6.772 | 6.853 |
| Decode wall, median / p95 / max ms | 800 / 1,021 / 1,159 | 818 / 1,023 / 1,179 |
| Abandoned cycles | 0 | 0 |

OSD step: wall median 2.7 ms, p95 4.1 ms, max 5.4 ms per cycle; CPU 0.0145 s per cycle (summed, as the Developer advised). Counters: `n_osd_attempts` 55,709, `n_osd_crc` 41,327, rows before the gate 25,788, `n_osd_published` 1,583, `osd_gated_out` 24,205.

## 5. The flaw: OSD takes over decodes that used to go through

| Of the 1,583 published OSD rows | count |
|---|---:|
| Also published with the key off (round 2: 415; round 3: 280; batch 4: 33) | **728** (646 of them in WSJT-X) |
| New with the key on | 855 (575 in WSJT-X) |

OSD publishes in batch 1. D7 then keeps the later tier-A or tier-B row from being published again, and the published row keeps its OSD tag. So **728 messages a night, about 0.8 % of all decodes, stop reaching the UDP feed, PSK Reporter and the QSO services**, although the decoder finds them without OSD. That includes a QSO partner's reply. QA noted this as N1 at review and under-rated it.

**Two ways to fix (your call):**

- **A. Publish OSD rows last.** Gate them after the subtract rounds and publish only those no other tier found. The ordinary rows then behave exactly as with the key off. The OSD rows arrive a little later (the rounds' time).
- **B. Keep batch 1, but offer the later ordinary row** to the QSO services, PSK Reporter and UDP without showing it twice.

QA prefers **A**: one rule, and "the key on changes nothing but adds rows" becomes testable. Neither needs a new replay beyond a count that the two arms' non-OSD rows are equal.

**The 46 rows present OFF and absent ON** (32 of them matched): likely the cross-cycle round, which no longer subtracts a text already published from an OSD row (Developer's note 4). Not verified. A would remove this too.

## 6. Your reading and predictions

§4's ratio, as you defined it: (543 + 319) / 43 ≈ **20 : 1**. Counting every no-trace row as false, as at T1-ROUND0: 543 / 362 = **1.5 : 1**. CPU is within "a few per cent" on both.

| # | prediction | result |
|---|---|---|
| OR1 | matched gain ≥ +100 | **HIT** (+543) |
| OR2 | decoder CPU rises ≤ 3 % | **HIT** (+1.3 %) |
| OR3 | ≥ 80 % of no-trace rows pass pair-seen-later | **MISS** (74.0 %, about the yardstick's 74.8 %) |
| OR4 | your reading recommends ON | yours |

## 7. Limits

One night, one band; strong round-0 candidates only; the seen store starts empty at the replay's start, so the first hour under-publishes; our capture, not live.

---

## 8. Re-run after amendment 2 (ON arm only; the Captain's go), 2026-12-12 23:03Z

**Build:** `4e10eb00` (managed change only; same native libraries), reviewed APPROVED; sprint tip `1f9444dd`. Same night, harness and settings; the OFF arm is the first run's. Counts: `results/2026-12-12-osd-rescue/osd-rescue-summary-ON2.json`.

| Check | Result |
|---|---|
| Non-OSD rows ON against OFF, row for row and batch for batch | **95,563 of 95,563 identical**, none extra, none missing |
| OSD rows published (all in batch 5) | **855** |
| Matched with WSJT-X, ON − OFF | **+575** (575 gained, **0 lost**), 88,113 → 88,688 |
| Gains by WSJT-X SNR | above 0 dB 65; −10 to 0 dB 125; −10 dB or lower 385 |
| OSD rows: matched / no trace | 575 (67.3 %) / 280 |
| Abandoned cycles; rounds run | 0; 7,188 as with the key off |
| Decoder CPU-s per cycle | 5.593 against 5.500 (+1.7 %); p95 1,028 against 1,021 ms. The pre-merge check overlapped part of this run, so the first run's +1.3 % is the cleaner figure |

**Tests the gate did not use:**

| | no-trace OSD rows | matched OSD rows | yardstick (2,000 matched rows) |
|---|---:|---:|---:|
| Pair seen later (of testable) | 173 of 241 (71.8 %) | 344 of 500 (68.8 %) | 1,042 of 1,389 (75.0 %) |
| Grid consistent | 164 of 165 | 266 of 266 | 1,114 of 1,114 |
| Passes either | 243 of 280 (86.8 %) | 454 of 575 (79.0 %) | 1,706 of 2,000 (85.3 %) |

**Ratios:** with no-trace rows judged by these tests, (575 + 243) / 37 ≈ **22 : 1**; counting every no-trace row as false, 575 / 280 ≈ **2.1 : 1**, below the 2.8 of T1-ROUND0 (that way of counting is known to be pessimistic).

The first run's flaw is gone: no decode is taken from the UDP feed, PSK Reporter or auto-QSO, and the 46 rows missing from the first ON arm are back.
