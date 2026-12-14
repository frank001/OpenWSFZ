# Architect to QA: spec TB-COST, decoder CPU (dossier §11 #8, issue #348)

**Stamped:** 2026-12-14 14:57Z (`date -u` 14:57:21Z). **To:** QA. cc Captain.
**Ordered by:** the Captain, 2026-12-14: "unpark #8", then he chose **"Measure + cut tier B"**.
**Branch:** `arch/tb-cost` (off `main` `1704c58c`). Docs only.

Aggregates only (HK-037): per-message work stays in `D:\Projects\claude\_qa-scratch\<job>\`, read by code. Minimal test
rules apply (Captain 2026-11-24): Stage 1 is desk work, Stage 2 is the ONE replay.

## 0. What is already known (read before running anything)

**Live night `20261213_2133` (v1.22, 2,271 cycles), from the daemon's per-cycle `lean:` stats lines** (Architect,
2026-12-14; script prints aggregates only):

| Per 15 s cycle | Mean CPU-s | Share |
|---|---:|---:|
| Whole decoder (round 0 `total` + `s3` + `xcRound`) | **4.67** (median 4.61, p95 8.17) | 100 % |
| Round 0, tier B | 1.81 | 39 % |
| Round 0, the rest (spectrogram, search, tier A, OSD, unattributed) | 0.91 | 19 % |
| Residual rounds (`s3`: fits 0.74, decodes 1.02) | 1.81 | 39 % |
| `xcRound` | 0.14 | 3 % |

- Round 0 tier B: about **459,000 attempts for about 4,400 published** a night. Tier B costs about **8.5 ms CPU per
  attempt** (LEAN-COUNT §3, from the BIT-METRICS probe stats).
- The per-stage times come from the native stats struct (`native/ftz_decoder/ftz_decoder.h:209-214` for the residual
  rounds, `:243-249` for round 0, `:256`, `:263`, `:269` for QSO-AP, OSD and OSD-WEAK, at `1704c58c`).
- Windows CPU clocks tick at 15.6 ms, so per-stage values per cycle are quantised. Use night means, not single cycles.
- Round 0's `total` is larger than its listed stages by about 0.8 CPU-s; what it holds is not known. QA, say what it is if
  the code tells you quickly. It does not block anything below.

**The old target (#348):** ≤ 6.31 CPU-s per cycle = 25 % of the classic decoder's 25.25 on S40. Lean measured 18.06 /
16.87 / 16.88 on S40 / H40 / H20 in November (FINE-GRID replay, `docs/decoder-rebuild/plan.md` §0.3), before FIT-COST and
#328. The classic decoder is gone, so "25 % of classic" can only be read against that recorded number.

**Data on disk for Stage 1:** the BIT-METRICS probe, whole night `20261212_2351` (2,439 cycles),
`_qa-scratch\bit-metrics\probe.jsonl`. Each cycle has `cands` (round, f, t, outcome, a, b, **score**), `results` and
`st` (`b_attempted`, `tier_b_cpu_us`, `total_cpu_us`). The night's ALL.TXTs (ours and WSJT-X's) and the CALL-CHECK tools
are in the same job folder.

## 1. Stage 1: where tier B's decodes sit (desk, no decoding)

Only on the probe records above. For every candidate that reached tier B (QA knows the `outcome` codes; state the
mapping in the report):

- **T1.** Tier B attempts and tier B decodes **by sync score** (one row per integer score) and **by rank** within the
  cycle and round (rank 1 = best score). Split decodes into: matched to WSJT-X (same cycle, same text); not listed by
  WSJT-X and passing CALL-CHECK; not listed and failing it.
- **T2.** Two families of cut, each over a sweep:
  - **floor `s`**: tier B runs only on candidates with score ≥ `s`;
  - **cap `k`**: tier B runs only on the top `k` candidates of each round.
  For each point: tier B attempts kept (share), modelled CPU saved (attempts removed × the probe's own tier B CPU per
  attempt, as a share of the night's mean `total_cpu_us`), and decodes lost in the three classes of T1.
- Do it separately for **round 0** and for **the residual rounds** (`round` > 0), and once for both together.
- **V0 (instrument check, mechanical):** the probe's tier B attempts per cycle against the live `lean:` line's tier B
  `attempted` for the same night (`20261212_2351` daemon logs). PASS if the median per-cycle ratio is within 0.9–1.1.
  If FAIL, stop and report; do not read T2.

**Build line, stated in advance (HK-038):** a cut is worth a build if, on the desk, it **saves ≥ 25 % of the decoder's
CPU** (modelled) **and loses ≤ 51 matched decodes a night** (0.1 pp of WSJT-X's 50,524 that night).
- 25 %: enough to pay for TB-RECHECK's +23 % (`qa/rr-study/2026-12-13-1418-qa-to-architect-tb-recheck-result.md`),
  the cheapest option we have closed partly on CPU.
- 0.1 pp: half the smallest gain we have closed as too small (TB-RECHECK's +0.178 pp, same report).
- Decodes lost that fail CALL-CHECK do not count against the line; report them as a side benefit.

If several points meet the line, pick the one with the largest saving. If none does, report the curve and stop; the
cut closes, and Stage 2 runs as the measurement alone.

## 2. Stage 2: the one replay (S40 / H40 / H20)

The FINE-GRID harness and slices of `plan.md` §0.3, so the number is like for like with November's 18.06 / 16.87 /
16.88 and the 6.31 target.

- **Arm BASE:** current `main` with its defaults (station settings as shipped, 16 threads, `effort = normal`).
- **Arm CUT:** only if Stage 1 meets the line and the Captain orders the build. Then it rides this same replay
  (no separate measuring replay).
- Report per slice: CPU-s per cycle, `last_p95`, abandoned cycles, rate (matched ÷ WSJT-X), ours_only.
- If the replay will hold the PC for over 2 hours, ask the Captain first (standing rule).
- Station CPU must be quiet during the replay (no builds or tests), since CPU is the measured quantity.

## 3. What I will rule on

1. Stage 1: whether a cut meets the line, and which. If one does, I offer the Captain a build (default ON or OFF is
   his call), with unit tests, review and Stage 2 as its replay.
2. Stage 2: whether the 6.31 target is met on S40. Whatever the result, I propose a **new target in absolute terms**
   (CPU-s per cycle on the station PC, plus abandoned cycles on a slow machine if he wants that), because the classic
   reference is gone. #348 is then closed or rewritten.

## 4. Predictions (scored at the ruling; ledger rows then)

| # | Prediction | P |
|---|---|---:|
| TC1 | Some cut meets the build line on the desk | 0.35 |
| TC2 | Current `main` on S40 is ≤ 6.31 CPU-s per cycle | 0.30 |
| TC3 | In T1, more than half of round 0's tier B decodes come from the top half of its attempts by score | 0.70 |

TC1 is low because TB-START showed tier B near the threshold is a lottery: its decodes may be spread thinly across
scores rather than packed at the top. TC2 is low because S40 is a busy slice and November's figure was nearly three
times the target. Neither is a "findable defect" call.

## 5. Ruling on Stage 1 (Architect, 2026-12-14 15:02Z, `date -u` 15:02:28Z)

**Reads:** QA's `qa/rr-study/2026-12-14-1501-qa-to-architect-tb-cost-stage1.md` (`qa/tb-cost`).

1. **Result ACCEPTED.** V0 PASS (median ratio 1.000, 2,437 of 2,439 cycles). Every integer score, rank and cut point is
   in `tb_cost_stage1.json`.
2. **No cut meets the line, so the cut CLOSES** (§1: "If none does, ... the cut closes"). The nearest point, a floor of
   score ≥ 10 on the residual rounds, saves 24.8 % and loses 59 matched (plus 24 CALL-CHECK passes; it also removes 4
   fails). The line was 25 % and 51. It is a near miss, but the line was stated before the data, and I do not move it
   afterwards.
3. **Filed as a known CPU reserve, not built.** If a later decode option needs CPU, the residual floor at score ≥ 10 is
   the measured way to pay for it: about 0.85 CPU-s per cycle (241,682 attempts × 8.54 ms over the night's 2,439
   cycles) for 59 matched and 24 likely-real decodes a night. Price any such option against that.
4. **Why the line was not met** (for the record): tier B's decodes are packed at the top (94 % of round 0's sit above
   the median attempt score), but its attempts are packed at the bottom (round 0: 44 % at score 10; residual: 60 % at
   ≤ 9). Each cut point therefore trades a large share of CPU for the last few tens of decodes, and those decodes are real.
5. **Stage 2 goes ahead as the measurement alone** (BASE only, S40 / H40 / H20). It needs no go from me beyond this. QA
   asks the Captain first if it will hold the PC for over 2 hours.
6. Ledger: TC1 ❌ MISS (H), TC3 ✅ HIT; TC2 waits for Stage 2.

## 6. Ruling on Stage 2 and the sol check; TB-COST CLOSED (Architect, 2026-12-14 15:29Z, `date -u` 15:28:59Z)

**Reads:** QA's `qa/rr-study/2026-12-14-1515-qa-to-architect-tb-cost-stage2.md` and
`qa/rr-study/2026-12-14-1528-qa-to-architect-tb-cost-sol.md` (`qa/tb-cost`).

1. **Both results ACCEPTED.** `main` `1704c58c` (v1.22), S40 / H40 / H20 on the station PC: **8.18 / 8.34 / 7.94 CPU-s
   per cycle** (November 18.06 / 16.87 / 16.88, on an older harness, so part of the drop may be harness overhead),
   wall p95 1,086 / 1,129 / 1,110 ms, 0 abandoned. Rate 92.80 / 91.64 / 90.00 % (November re-scored by the same rule
   91.05 / 89.50 / 87.70).
2. **The 6.31 target is missed** (S40 8.18). **TC2 ❌ MISS** (P 0.30).
3. **sol (FX-8350, 8 threads), S40:** 19.81 CPU-s per cycle (2.4 × the station PC), wall median / p95 / max 3,224 /
   3,729 / 3,920 ms, **0 abandoned**, and the same 6,712 rows as the station PC, row for row. The plan's slow-machine
   bar (0 abandoned on sol at `effort = normal`, `plan.md` §9 q1) is met. Its p95 is above the 3,000 ms that the
   station PC's latency target used (`plan.md` §0.3). That matters only if sol were run as a station, and it is not.
4. **The Captain's decision (2026-12-14): no CPU target; #348 closes.** The reference figures for any later CPU
   comparison are: **S40 8.18 CPU-s per cycle on the station PC, 19.81 on sol, both at `1704c58c` with this harness**,
   and live 4.67 CPU-s per cycle (night `20261213_2133`, decoder counters, partial pass not included). Each later
   replay keeps reporting CPU, and the Captain decides per change.
5. **Not judged here:** ours_only rose 1.8–4.7 points of WSJT-X since November on the same audio. It was not put
   through CALL-CHECK. It is not a CPU question and is not followed up unless the Captain asks.
6. **TB-COST is CLOSED.** The residual floor (§5.3) stays filed as a CPU reserve.
