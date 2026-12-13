# QA to Architect: TB-RECHECK result. Neither arm meets the size line.

**To: Architect.** Spec `2026-12-13-1355` with amendment 1 (`83286b66`). Captain's go 2026-12-13: "yes, build the harness and run TB-RECHECK". Night `20261212_2351`, 2,439 cycles. Desk work only; no `src/` or `native/` change, no build, no replay. Aggregates only.

Harness `qa/rr-study/bit-metrics/tb_recheck.py` at `18d098ed`, review record `2026-12-13-qa-code-review-tb-recheck.md` (self-review). Reference library `0ef023d5…`. Run wall time 775 s on 14 workers. Counts: `results/2026-12-13-tb-recheck/tb_recheck.json`.

## 1. Checks

| check | result | bar | verdict |
|---|---|---|---|
| C1: C0 walk words at P-OWS | 0 of 213,110 | ≤ 0.5 % | pass |
| C+: walk words at `b_code` 6 | 3,777 of 3,777 (3,769 also among that cycle's probe results) | ≥ 99 % | pass |
| C2: live `ALL.TXT` | 51,077 rows, `b5ad490d…` | confirm | confirmed |
| C3: K-REAL against the amended pool | 1,916 of 2,000 (95.8 %); T-GRID 1,078 of 1,078 | anchor | (BIT-METRICS's other pool gave 96.2 %) |
| C4: noise (context only) | P2 2 of 20,000 calls; FG 3 of 20,000 positions (39,999 calls) | none | not the false reading |

## 2. Arms

| | P2 (+0.05 Hz) | FG (∓1.5625 Hz) |
|---|---:|---:|
| calls | 213,110 | 425,907 |
| walk words | 481 | 646 |
| after F1b | 428 | 532 |
| after filter | 416 | 521 |
| messages, once per cycle | 416 | 519 |
| OLD | 324 | 403 |
| NEW-W | 63 | 78 |
| NEW-NW pass | 27 | 35 |
| NEW-NW fail | 2 | 3 |
| half-real subset / not testable / beyond 10 Hz | 0 / 0 / 0 | 0 / 0 / 0 |
| **G (a night)** | **90** | **113** |
| **F (a night)** | **2** | **3** |
| G in pp of 50,524 WSJT-X rows | **0.178** | **0.224** |
| G : F | 45 : 1 | 37.7 : 1 |
| (i) size ≥ 0.26 pp | **not met** | **not met** |
| (ii) ratio ≥ 2.8 : 1 | met | met |

C0 gave nothing at any stage. T-GRID on NEW-NW rows with a grid: P2 14 of 14, FG 24 of 24.

NEW-W by WSJT-X SNR:

| arm | < −18 | −18..−16 | −15..−13 | −12..−7 | ≥ −6 |
|---|---:|---:|---:|---:|---:|
| P2 | 6 | 12 | 20 | 17 | 8 |
| FG | 8 | 13 | 24 | 25 | 8 |

**Overlap of G:** both 73, P2 only 17, FG only 40. The union is 130 messages (0.257 pp). It is not an arm, was not pre-registered, and is also under the line.

## 3. CPU

Per call 8.54 ms (probe: `tier_b_cpu_us / b_attempted`). Denominator: the shipped v1.19 library's CPU per cycle on this night in the probe run, **median 3.22 CPU-s** (mean 3.41).

| arm | calls a cycle | CPU-s a cycle | share of median | share of mean |
|---|---:|---:|---:|---:|
| P2 | 87.4 | 0.75 | **+23 %** | +22 % |
| FG | 174.6 | 1.49 | **+46 %** | +44 % |

## 4. Beside it, not comparable (different era and population)

TB-START §5c, November: 49 rescued, 0.197 pp, 27 unknown, +5.8 % CPU against `fgF`'s much larger CPU.

## 5. Reading

- **By §7, neither arm gets a build spec,** so §11 #3 closes on this line.
- **#362 (b), for these two options:** most of the rows WSJT-X does not list pass CALL-CHECK (62 of 67 over both arms), so counting them as false would have been wrong. They are too few to change the outcome: both arms fail on size, and each costs far more CPU than the precedents in §7.
- **Limits:** round 0 only, so G is a lower bound for a build that also retried later rounds. One night, one band. A half-real word that keeps both calls but carries a wrong report would pass; no NEW-NW row fell in the window where one was expected.

The dossier §11 #3 row is yours with the ruling. The branch is `qa/tb-recheck` (on top of your `83286b66`), local, not pushed; it rides the next sprint PR.
