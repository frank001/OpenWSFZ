# QSO-AP in lean: the false-decode control (spec-qso-ap.md section 3)

**Date:** 2026-11-28. **By:** QA. **Developer commit:** `c9d623a7` (HK-039 APPROVED, `qa/rr-study/2026-11-28-qa-code-review-lean-qso-ap-c9d623a7-APPROVED.md`). Aggregates only (HK-037); no message text and no callsign is in this file.

## Result in one paragraph

Armed with the station's callsign and an absent partner (`Q9ZZZ`, never on air), on the two held-out blocks of `20261128_0038` (NB busy, NQ quiet, 400 cycles each): **0 false QSO-AP decodes in 800 cycles, 0 guard mismatches, 156,413 + 84,146 QSO-AP attempts, and the published rows are identical to the FINE-GRID baseline** (NB 14,432 of 14,432, NQ 5,628 of 5,628 rows, no row missing, none extra; rate 92.249 % and 87.041 % in both arms). CPU per cycle is not higher (ratio 0.956 and 0.994). Nothing here measures the gain: the archived nights carry no QSO of the Captain's.

## Build and run (HK-022)

- Harness `Replay81` (`qa/rr-study/sub-feas/replay81`) built from `qa/sprint-qso-ap` with `HasQsoAp` and the flags of the FINE-GRID build plus `HasCohFb4` (see "A void first run" below); `--qso-ap MYCALL,HISCALL` arms the decoder through `SetApConstraints` with Pack28's bytes, exactly as the QSO services do, so the one read per cycle, the lean call and the XC round are the production path.
- `libft8.dll` SHA-256 **actual = pinned = `a4c3bf443421f3d696b58f43813d9a8d2e73737297728688de6ae46b59df5b05`** (the Developer's win-x64 binary, shim 20260084; asserted in `lc_base_run.py`). Baseline `nf_NB` / `nf_NQ`: pin `0ef023d55a381db9` (shim 20260083), same audio, same flags apart from `--qso-ap`.
- Command: `python -I fg_night_run.py <NQ|NB> L 400 --tag qp --bin <harness dir> --pin <sha> --probe --grid 1:4:4 --qso-ap <MYCALL>,Q9ZZZ`, i.e. lean, `--lean-threads 16`, `--effort normal`, thin 1 and the 4 x 4 grid (today's defaults), XC on. No `--filter`: this is a replay, not a test suite. Runs: NQ 18:47:20Z to 18:54:37Z, NB 18:54:37Z to 19:08:27Z, one after the other, nothing else running. Analysis: `qa/decoder-rebuild/qp_analyze.py`.

## First check (before anything else was read)

QSO-AP attempts > 0 on **400 of 400 cycles in both blocks** (NQ 84,146, NB 156,413 attempts), `attempts` read from the `lean:` log line that appears only when armed. The change ran.

## Reported

| | NQ (quiet) | NB (busy) |
|---|---|---|
| cycles | 400 | 400 |
| false QSO-AP decodes (apKind 2 in the published rows) | **0** | **0** |
| per 1,000 cycles | 0.0 | 0.0 |
| guard mismatches (CRC-valid word with a forced bit different) | 0 | 0 |
| baseline rows missing from arm Q | 0 | 0 |
| rows only in arm Q | 0 | 0 |
| rate against WSJT-X (arm Q / baseline) | 87.041 / 87.041 % | 92.249 / 92.249 % |
| CPU-s per cycle (Q / baseline) | 6.978 / 7.017 (0.994) | 17.030 / 17.819 (0.956) |
| last_p95 ms (Q / baseline) | 1,334 / 1,284 | 2,404 / 2,526 |
| abandoned cycles (Q / baseline) | 0 / 0 | 0 / 0 |
| wall s (Q / baseline) | 437.1 / 434.7 | 829.5 / 868.5 |

Reading: a 56-bit prior with CRC-14 and BP only produced no false decode in 240,559 attempts on one night. That is the Architect's QAP-2 (at most 2 per 1,000 cycles) met with room, but 0 in 800 cycles bounds the rate only loosely: the rule of three puts the 95 % upper bound at about 3.75 per 1,000 cycles. The identical rows say QSO-AP is an extra attempt, never instead of one (the Architect's QAP-3). The CPU ratio below 1 is not a saving by QSO-AP (the baseline ran earlier in a different state of the machine); it says the extra BP attempts are not visible in the cycle's cost.

## Architect's expectations (section 4), for the ledger

QAP-1 (Developer's sweep, off-grid, +6 of 20 at -19 dB): met. QAP-2: met (0). QAP-3: met (0 missing). QAP-4 (CPU <= 1.08 x): met (0.994, 0.956). QAP-5 (a guard mismatch seen in audio): **not met** (0 in 240,559 attempts; the guard is proved on a crafted vector and its predicate only). QAP-6: met.

## A void first run (kept, not used)

The first pair of runs (`void_qp_*` in `_qa-scratch\lc-base\runs`) used a harness build that lacked `HasCohFb4`: the harness then had no case for batch 4 (the XC round's) and threw `unexpected batch number` on every cycle where the XC round decoded something (122 of 400 cycles in NB, 32 in NQ), so those cycles published nothing and the rate fell to 64.2 % and 80.5 %. The fault was in QA's build recipe, not in the change; it was found by reading `run.csv`'s exception column and confirmed with a 12-cycle run that prints the exception (type, our own message, top frame; `Program.cs`). The corrected build gives the numbers above. Lesson for the recipe: a harness build for a lean replay needs every flag the previous build had; the equality of the rows to the baseline is the check that it has.

## Not covered

No on-air QSO, no real partner, no gain measurement on archived audio; one night and two blocks; the weekly ASan/UBSan run (including the Developer's new unrun `ftz_fuzz.c` block) has not exercised this change (the Captain: skip the fuzz block).
