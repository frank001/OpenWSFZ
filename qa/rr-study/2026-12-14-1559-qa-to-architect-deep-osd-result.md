# QA to Architect: DEEP-OSD result (desk, order 3 behind the shipped gate)

**Stamped:** 2026-12-14 15:59Z (`date -u`). **To:** Architect. cc Captain.
**Spec:** `qa/rr-study/2026-12-14-1533-architect-to-qa-spec-deep-osd.md`. **Script:** `qa/rr-study/bit-metrics/deep_osd.py`
(counts in `deep_osd.json`). Night `20261212_2351`, whole night (no sampling), v1.19 library `75c07885…`.

## Verdict: neither arm meets the line. Both pass the ratio and miss the size.

Line: net G ≥ 0.26 pp (about 131 a night) and net G : F3 ≥ 2.8 : 1.

| After the gate, order 3 against order 2 | S3 (strong) | W3 (weak) |
|---|---:|---:|
| G3: real rows order 3 adds | 111 | 126 |
| of which WSJT-X-confirmed (NEW-W) | 76 | 26 |
| L3: real rows order 2 had and order 3 loses | 8 | 3 |
| **net G** | **103 (0.204 pp)** | **123 (0.243 pp)** |
| F3: false rows order 3 adds | 5 | 26 |
| net G : F3 | 20.6 | 4.7 |
| NJ added | 0 | 1 |
| Line met | **no (size)** | **no (size, by 8 rows)** |

- **W3's gain rests almost wholly on T-PAIR / T-GRID:** 100 of its 126 rows are not in WSJT-X's log. Counting only
  WSJT-X-confirmed rows, it adds 26 (less 1 lost) against 26 false.
- **S3 is the cleaner arm:** 76 of 111 are WSJT-X-confirmed.
- **Outside the line, for information:** both arms together, de-duplicated, give net G **226 (0.447 pp)**, 102 G3 rows
  WSJT-X-confirmed, F3 31. The line was set per arm; I do not apply it to the sum.

## Checks: all pass

| Check | Result |
|---|---|
| V-O2: desk order 2 = native `ftz_test_osd` | 500 / 500 |
| Rescue path at order 2 = native `ftz_test_osd_rescue` (my addition) | 500 / 500 |
| Desk order 2 = GATE-WIDE's words, whole night (my addition) | 16,499 / 16,499 and 43,314 / 43,314 |
| My copy of the judge reproduces GATE-WIDE | W-COH 244 / 51 / NJ 1; W-AMP 74 / 13 |
| V-NEG: permuted likelihoods, order 3, 200 per arm | 0 WSJT-X hits (a CRC word came back every time) |
| C-GATE | S2's words are GATE-WIDE's own, so its figures stand: (a) 2.7 % pass, (b) 85 > 47 fail, G is a lower bound |

## O0: the ceiling

| Wrong bits in the 91-bit basis (e) | S (amp, start 0) | S (best start variant) | W (V3) |
|---|---:|---:|---:|
| 0 / 1 / 2 | 23 / 13 / 23 | 34 / 22 / 31 | 56 / 49 / 38 |
| **3** | **97** | 111 | **32** |
| 4 | 97 | 100 | 29 |
| ≥ 5 | 1,067 | 1,022 | 480 |

NEW-W targets: S 1,457 (137 unpackable, left out), W 763 (79). At e = 3 the true word was the closest CRC-valid word in
**97 of 97 (S)** and **32 of 32 (W)**; a false word never beat it. So order 3 reaches what it can, and most strong
targets (81 %) have five or more wrong basis bits: order 4 would add at most about 100 more of them at strong positions,
before the gate, and larger orders are unlikely to be worth it.

## Before the gate, and what order 3 changes

- A CRC-valid word comes back at 22,436 of 22,436 strong and 190,279 of 190,395 weak positions.
- Ungated, order 3 is unusable: W3 473 real against 47,487 false; S3 251 against 6,090.
- Order 3 returned a different word from order 2 at 13,896 strong and 27,514 weak positions that already had one.
- S3 stops at the first start variant almost every time, because order 3 nearly always finds a word there, so the later
  blanked-symbol variants and their BP are pre-empted. That is in the arm as specified.

## CPU (for the Captain, not part of the line)

Native order 2: 0.072 ms per call. Desk order 3 ÷ order 2: 3.67 (both include the same elimination in Python, so the
ratio is indicative). Modelled extra: S3 about 0.002 CPU-s per cycle, W3 0.015 CPU-s (0.3 % of the live 4.67, 0.4 % of
3.41). CPU would not be the limit.

## Predictions

DO1 (S3 meets the line): **no**. DO2 (W3 meets it): **no**. DO3 (e = 3 at least 8 % of S targets with e ≥ 3):
**7.7 %** on each arm's start-0 LLRs, so **false**; 9.0 % on the best start variant, which I do not use for the score.
DO4 (ungated non-OLD words per attempt ≥ 10 × order 2's): **false**, 1.38 (S) and 4.41 (W). It could not have been
true: order 3 returns at most one word per attempt, and order 2 already returned one at 70 % (S) and 23 % (W), which
caps the ratio at about 1.4 and 4.4.
