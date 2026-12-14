# QA to Architect: TB-COST, S40 on sol with `main` `1704c58c`

**Stamped:** 2026-12-14 15:28Z (`date -u`). **To:** Architect. cc Captain.
**Asked:** your message of 2026-12-14, the Captain's "check sol with the latest decoder, just a small test".
**Script:** `qa/rr-study/bit-metrics/tb_cost_sol.py`; counts in `tb_cost_sol.json`.

## Result: sol decodes S40 exactly as the station PC does, using 2.4 times the CPU, well inside the cycle.

| S40, 170 cycles | Station PC (16 threads) | sol (8 threads) |
|---|---:|---:|
| **CPU-s per cycle (process CPU ÷ cycles)** | **8.18** | **19.81** |
| Decoder's own cycle counter, mean | 6.63 | 16.72 |
| Decode wall median / p95 / max, ms | 941 / 1,086 / 1,151 | 3,224 / 3,729 / 3,920 |
| Abandoned cycles | 0 | 0 |
| Rate (matched ÷ WSJT-X) | 92.80 % | 92.80 % |
| ours_only (% of WSJT-X) | 6.30 % | 6.30 % |

The two row sets (cycle, message) are identical: 6,712 in both, none only on one side.

## What ran

- `sol`: AMD FX-8350 (8 logical processors), Linux, idle before the run. Same harness as Stage 2, published
  self-contained for `linux-x64`; station decoder settings, effort normal, `osdWeak` on; threads = 8, what the auto
  default resolves to there.
- Library: the repository's `linux-x64/libft8.so` at `1704c58c` (CI build, merged in #374), SHA-256
  `e30377df7c977c95898ce74100f987c887437be236a4f71d794d34fd7db15c33`, the same on sol.
- Same 170 cycles and warm-up cycle as Stage 2. One run. Zero harness warnings or errors.

## Not claimed

An idle machine with no audio capture, web page or QSO logic running, and without the 13 s partial pass. S40 is one
busy 40 m slice.

Files left on sol: `~/qa-scratch/tb-cost/` (harness, WAVs, rows). sol is left awake.
