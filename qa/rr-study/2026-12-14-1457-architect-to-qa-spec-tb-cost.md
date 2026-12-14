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
