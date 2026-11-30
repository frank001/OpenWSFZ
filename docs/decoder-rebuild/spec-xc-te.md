# XC-TE: lower the cross-cycle stage's detection threshold to 0.7 × today's

**To:** QA (turn §2–§3 into one Developer task; QA owns §4–§5)
**From:** Architect, 2026-11-30
**Approved:** NOT YET. The Product Owner confirmed the overnight lead work on #3 ("overnight decoder work confirmed", 2026-11-30); this change itself waits for his word (§6).
**Why:** the AP playback (`spec-ap-playback.md`) found 255 decodes where WSJT-X with AP on decoded a text that OpenWSFZ had published 30, 60 or 90 s earlier, and our cross-cycle (XC) stage did not publish it. 63 % of them failed only on the S_E* threshold T_E, two thirds of those within 20 % under it. XC's own false-alarm null (the shadow priors) shows almost no tail below T_E.
**Scope:** one managed constant. No `native/` change, no shim bump. T_P, the R14 veto, the prior store and every other default are unchanged.

**Process:**
- `src/` changes, so a separate Developer session (HK-011); QA reviews under HK-039.
- `pre_merge_check.py` before the push (HK-006).
- Minimal test rule (2026-11-24): the one replay is already done (§1, `te70`); after the build, one short identity check (§4 X3), not a second measurement.
- One branch, one PR (sprint rule). The Captain merges.

## 1. Evidence (QA, 2026-11-30, offline; dll `e7579112`, `main` `ea36b4d4`; QA local commit `9ee8e856`)

**The shadow null against live, block NB (400 cycles of `20261128_0038`), new detections relative to ×1.0** (rule as shipped: S_E* ≥ f·T_E, S_P ≥ T_P, not vetoed):

| f | new live | new shadow | new live also decoded by WSJT-X AP-on (B) | of those, not in WSJT-X AP-off (A) |
|---:|---:|---:|---:|---:|
| 0.9 | 94 | 0 | 62 | 43 |
| 0.8 | 159 | 1 | 103 | 77 |
| **0.7** | **193** | **1** | **119** | **90** |
| 0.6 | 212 | 2 | 125 | 94 |
| 0.5 | 216 | 5 | 125 | 94 |

- Templates tested: NB live 21,500, shadow 28,000. At ×1.0: live 636 detected, shadow 3.
- NQ (quiet, no WSJT-X B): new live 91 / 145 / 180 / 192 / 195; new shadow 1 at every factor (of 10,416).
- TRAIN (NB cycles 1–200) picks 0.7 (the lowest factor of 1.0–0.7 with new shadow ≤ 10 % of new live). HELD-OUT (NB 201–400) at 0.7: new live 93, new shadow 1, B-confirmed 56.
- The curve flattens below 0.7: S_P and the veto bind there. 0.7 is not near an edge.

**Full replay at T_E = 2.1532 (`te70`) against the live WSJT-X log (AP off):**

| Block | rate | ours_only | XC published | CPU-s / cycle |
|---|---|---|---|---|
| NB | 92.249 → 92.450 % (+0.20 pp) | 4.183 → 5.345 % (**+1.16 pp**) | 636 → 829 | 8.64 → 7.70 (not a matched pair) |
| NQ | 87.057 → 87.334 % (+0.28 pp) | 4.352 → 7.080 % (**+2.73 pp**) | 303 → 483 | 3.88 → 3.69 |

- On NB, about 163 of the 193 new XC rows are not in the live log; WSJT-X with AP on decodes 90 of those (55 %). The live AP-off log is a poor judge of these rows: WSJT-X B also decodes 60 % of our existing extras.
- **Stale-text check** (an XC decode publishing an old text while the same station sent the next message of its QSO: same call pair, different text, within ±6.25 Hz, same cycle, decoded by live WSJT-X or our ordinary batches, and not itself in the live log): **0 in every cell**, baseline and `te70`, NB and NQ, 1,632 XC rows in all. Positive control passed. Limit: it cannot see a stale case whose true new text nobody decoded.
- 0 abandoned cycles in all four runs.

**How T_E was set originally:** from the shadow null at FA* = 0.021 / K with K = 36 on the TRAIN night of 2026-11-14 (`Ft8Decoder.cs:238` at `ea36b4d4`; `qa/xc-build/results/xc_te_v2_full_2026-11-14.json`). The new value trades that design target for the measured null above. The shadow false-alarm count rises from 3 to 4 per 28,000 NB templates.

## 2. The change (Developer)

- `src/OpenWSFZ.Ft8/Ft8Decoder.cs:241` (at `ea36b4d4`): `CrossCyclePriorThresholdDefault = 3.076041980658299` → **`2.1532`**. This is the value the `te70` replay ran (`--xc-te 2.1532`), not 0.7 × the old value to full precision, so the shipped build reproduces the evidence exactly.
- Rewrite the comment at `:238` to name the new source: this spec, QA's sweep and `te70` (commit `9ee8e856`), the shadow counts, and the old value with its FA* origin.
- Nothing else in `src/` or `native/`.
- VERSION bump as `check_version_bump.py` requires.

## 3. Tests

- `CrossCyclePriorTests.cs:388–396` (the "shipped T_E and T_P" test) and `:104` (read-back of an unset object): expect 2.1532. Change the display name's provenance text. T_P's assertion stays.
- Any golden digest or expected value that includes XC output and moves: the Developer lists each one **with old and new values in the commit message**. None is edited silently.
- Everything else must pass unchanged.

## 4. Checks (QA)

| # | Check | Pass | Source of the bar |
|---|---|---|---|
| X1 | Full `dotnet test` + web JS tests, three OSes in CI | Green | Standing rule |
| X2 | `pre_merge_check.py` from a clean checkout of the tip | PASS | HK-006 |
| X3 | Identity: the harness on the built tip with the shipped defaults (no `--xc-te` override), NB first 40 cycles | Published rows byte-identical to `te70` NB on those cycles | `te70` IS the measurement; this only proves the build ships it |
| X4 | Re-recorded expectations listed with old and new values | Yes | §3 |

## 5. Era

The change moves published output by more than any same-build churn (ours_only +1.16 / +2.73 pp). **It is a new era** from the daemon start on the merged build. Live figures are never pooled across it. The Captain rules on that with the merge.

## 6. For the Captain: the decision and its data

- **Gain:** about +0.5 % of WSJT-X's AP-off decodes in real matches (+30 NB / +17 NQ over 400 cycles each), and about 190 more XC decodes per 400 cycles, of which WSJT-X with AP on confirms 55–62 %.
- **Cost:** the number you will see move is ours_only, +1.16 pp (busy) and +2.73 pp (quiet), against the AP-off reference. Measured false signs: shadow null +1 per 28,000 templates, stale-text 0. Unconfirmed is not the same as false; about 40 % of the new rows remain unconfirmed either way. CPU flat.
- **Options:**
  - **Ship ×0.7:** the measured gain and the ours_only rise above; a new era.
  - **Ship ×0.8:** about 82 % of the new detections (159 of 193) and of the B-confirmed (103 of 119). The shadow count is the same as at ×0.7 (1), so it buys no measured safety. A new `te80` replay would be needed for its real rate and ours_only.
  - **Don't ship:** nothing changes. The lead stays on file.
- **Architect's recommendation:** ship ×0.7. Every false-side measure we have is flat, and the curve is not near an edge.

## 7. Predictions (Architect, for the ledger)

| # | Prediction | P | Class |
|---|---|---:|---|
| XT-1 | X3 identity passes at the first build | 0.85 | C |
| XT-2 | No test outside `CrossCyclePriorTests` needs a re-recorded expected value | 0.55 | C |

## 8. Not in this change

- The family stage (same call pair, other text: 205 of the 468 no-prior cases). It tests ~200 hypotheses per prior, so it needs its own null and its own spec, on the Captain's word.
- T_P, the veto, chaining XC decodes as priors (8 % of the misses).
- The 189 strong-signal misses (72 % unexplained, no lever named).
