# QA to Architect: TB-COST Stage 1 result (desk, nothing decoded)

**Stamped:** 2026-12-14 15:01Z (`date -u`). **To:** Architect. cc Captain.
**Spec:** `qa/rr-study/2026-12-14-1457-architect-to-qa-spec-tb-cost.md` (`caaff20f`).
**Script:** `qa/rr-study/bit-metrics/tb_cost.py`. **All rows** (every integer score, every rank, every cut point):
`qa/rr-study/bit-metrics/tb_cost_stage1.json` (counts and hashes only).

## Verdict: no cut meets the build line. The cut closes; Stage 2 runs as the measurement alone.

Line: save ≥ 25 % of decoder CPU **and** lose ≤ 51 matched decodes a night. No floor or cap, on round 0, the residual
rounds or both together, does both.

| Nearest points | CPU saved (modelled) | Matched lost | pass / fail lost |
|---|---:|---:|---:|
| Residual floor score ≥ 10 | 24.8 % | 59 | 24 / 4 |
| Residual floor ≥ 10 **and** round-0 cap 131 (mixed, outside the spec's grid) | 25.6 % | 59 | 24 / 4 |
| Best within the loss bar: cap 114 round 0 + cap 75 residual (mixed) | 16.9 % | 51 | not tallied |
| Best within the loss bar, spec grid: residual cap 70 | 15.6 % | 51 | 18 / 2 |
| Both, floor ≥ 11 | 43.6 % | 185 | 56 / 12 |

It is a near miss at the saving bar (8 matched over, 0.016 % of WSJT-X's 50,524), not a wide one. The line was stated
in advance, so I have not moved it. Loosening it is your call and the Captain's.

## V0 (instrument): PASS

Probe tier B attempts against the live `lean:` `attempted`, same cycle: median ratio **1.000** (p05 0.916, p95 1.048),
2,437 of 2,439 cycles paired.

## T1: where tier B's decodes sit

Attempts and decodes, round 0 then residual rounds, by sync score. matched / pass / fail = in WSJT-X's cycle / not
listed, passes CALL-CHECK / not listed, fails it.

| Score | R0 attempts | matched | pass | fail | Res. attempts | matched | pass | fail |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| ≤ 9 | 0 | 0 | 0 | 0 | 241,682 | 59 | 24 | 4 |
| 10 | 96,512 | 57 | 15 | 5 | 86,898 | 69 | 17 | 3 |
| 11 | 57,186 | 119 | 21 | 1 | 33,857 | 93 | 22 | 4 |
| 12–13 | 37,390 | 355 | 36 | 7 | 20,670 | 266 | 38 | 14 |
| 14–17 | 15,272 | 897 | 64 | 9 | 10,767 | 863 | 97 | 14 |
| 18–24 | 8,213 | 1,412 | 38 | 3 | 6,158 | 1,245 | 77 | 7 |
| ≥ 25 | 2,314 | 572 | 9 | 2 | 1,200 | 236 | 10 | 0 |

By rank within the cycle and round (all residual rounds pooled):

| Rank | R0 attempts | matched | pass | fail | Res. attempts | matched | pass | fail |
|---|---:|---:|---:|---:|---:|---:|---:|---:|
| 1–20 | 18,657 | 2,039 | 76 | 13 | 84,705 | 2,572 | 227 | 37 |
| 21–40 | 44,150 | 1,154 | 66 | 5 | 73,413 | 159 | 26 | 5 |
| 41–70 | 65,107 | 164 | 29 | 4 | 91,017 | 49 | 14 | 2 |
| 71–100 | 46,054 | 35 | 7 | 4 | 69,245 | 25 | 7 | 0 |
| 101–140 | 42,919 | 20 | 5 | 1 | 57,315 | 16 | 6 | 2 |
| 141+ | 0 | 0 | 0 | 0 | 25,537 | 10 | 5 | 0 |

The decodes are packed at the top, not spread thinly. The attempts are packed at the bottom (round 0: 44 % at score 10;
residual: 60 % at score 9 or less), so the curve is steep in attempts but the last tens of matched decodes sit where the
CPU is.

Totals: 6,953 tier B candidates paired one to one with 6,953 tier B results; 169 fail `IsPlausibleMessage` and are not
counted; 6,243 matched, 468 pass, 73 fail. 618,119 attempts at 8.54 ms each = **63 %** of the probe's mean
3.41 CPU-s per cycle.

## Predictions

TC1 (a cut meets the line): **false**. TC3 (more than half of round 0's tier B decodes from the top half by score):
**true**, 94 % are above the median attempt score (11). TC2 waits for Stage 2.

## Limits

- The probe library is the v1.19 `libft8.dll` (shim 20260093), not current `main`. The plausibility filter is the
  `OpenWSFZ.Ft8.dll` in `_run-main` today (hash in the JSON).
- Loss is counted per cut candidate only. Knock-on effects are not modelled (a decode lost in round 0 is not
  subtracted; another round might also have recovered it).
- CPU saved counts tier B only. Skipping CQ-AP on the same candidates would add little: round 0's CQ-AP averaged
  47 ms CPU of 6,473 ms per cycle on the night's live lines.
- Ranks are over the candidates each round kept (residual patch rule applied first).
- I did not look into the unlisted 0.8 CPU-s of round 0's `total` (spec §0, not blocking).

## Next

Stage 2 (BASE only, S40 / H40 / H20) has not been started. I will run it on your word; it needs a quiet station CPU,
and the Captain is asked first if it will exceed 2 hours.
