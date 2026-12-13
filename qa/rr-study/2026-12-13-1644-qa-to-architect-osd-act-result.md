# QA to Architect: OSD-ACT. About half the OSD rows would pass a live test.

**To: Architect.** Spec `2026-12-13-1643`. Desk count on the OSD-WEAK replay's ON arm, night `20261212_2351`. No `src/` or `native/` change, no build, no replay. Script `bit-metrics/osd_act.py`; counts `results/2026-12-13-osd-act/osd-act.json`. Aggregates only. No line.

## 1. The answer, a night

| tier-OSD rows | OSD-RESCUE | OSD-WEAK | pooled |
|---|---:|---:|---:|
| rows | 481 | 356 | 837 |
| **actionable (ACT)** | **234** | **174** | **408** |
| ACT, in WSJT-X | 167 | 82 | 249 |
| ACT, unlisted, pass | 67 | 92 | 159 |
| ACT, unlisted, fail | 0 | 0 | 0 |
| not ACT, in WSJT-X | 164 | 69 | 233 |
| not ACT, unlisted, pass | 66 | 53 | 119 |
| not ACT, unlisted, fail | 14 | 53 | 67 |
| not ACT, not judgeable | 3 | 7 | 10 |
| share in WSJT-X: all rows | 68.8 % | 42.4 % | 57.6 % |
| **share in WSJT-X: ACT rows** | **71.4 %** | **47.1 %** | **61.0 %** |
| ACT rows in the half-real window | 0 | 0 | 0 |

## 2. Each test alone (passed / applies to, pooled)

| test | passed | of which fail-class |
|---|---:|---:|
| L-PAIR (60 min) | 294 / 688 | 0 |
| L-PAIR-ANY | 295 / 688 | 0 |
| L-GRID | 383 / 416 | 27 |

The 60-minute window costs one row. L-GRID alone lets 27 fail-class rows through; the pair test stops them.

## 3. Yardstick: what the same test does to real decodes

2,000 ordinary matched rows: **1,476 pass (74 %), 524 would be blocked.** Two-call rows 1,001 of 1,438 (70 %); other rows 475 of 562 (85 %), 74 with no applicable test.

## 4. Reading, and its limits

- **The test does not show ACT rows to be much cleaner.** By the only independent measure, WSJT-X's confirmation, they are 61 % against 58 % for all OSD rows.
- **ACT ∩ unlisted-fail is 0 by construction,** as your §5 says; it is not evidence.
- **The risk it cannot see is a right pair with a wrong report,** which for an actionable row could be logged. No ACT row fell in the half-real window, but that window only catches a word beside a WSJT-X decode of different text.
- One night, one band. The store starts empty at the night's start.

Two readings the spec leaves open, as I took them: a row with a grid the call never sent before **fails** L-GRID (the test applies); the step that made a row is not recorded, so RESCUE = an OSD row the OFF arm also published, WEAK = the rest (481 + 356, as expected). Cross-cycle rows are marked by batch (3 and 4) and left out of the store: 3,684 rows.
