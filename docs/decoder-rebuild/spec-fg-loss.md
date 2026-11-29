# FG-LOSS: why did FINE-GRID lose matched decodes the baseline had? (offline read)

**To:** QA (QA tooling only; no Developer task)
**From:** Architect, 2026-11-29
**Approved:** Product Owner, 2026-11-29 ("stop K2, do the fine-grid check, then pause"). This is the last decoder arm before the pause.
**Why:** arm F of FINE-GRID (now `main`'s default, #304) gained 185 / 226 / 203 matched decodes against the baseline `xn` and lost **44 / 101 / 148** on S40 / H40 / H20 (`fine-grid-result.md`, "Matched gained and lost"). H20's losses are 73 % of its gains. Nobody has read them yet. If one cause dominates and can be fixed, part of the loss may be recoverable without giving up the gains.

**Process:** reads the probe rows and outputs of the runs already on disk (`_qa-scratch\lc-base\runs\xn_*` and `fgF_*`, same build pin as in `fine-grid-result.md`). **No `src/` or `native/` change, no build, no HK-039 record.** At most one short replay, and only under §1. Well under 2 h, so no go is needed. Aggregates only (HK-037 / NFR-021): texts stay inside the reading function. Working files go to `D:\Projects\claude\_qa-scratch\fg-loss\` and are kept.

## 1. Churn reference, first

Some "lost" decodes may be ordinary run-to-run churn and not caused by FINE-GRID at all. Before classifying them, QA states which of these holds, with its evidence:
- **(a)** lean's offline replay is deterministic for a fixed build and config (for example two identical runs on disk give identical outputs); then churn = 0;
- **(b)** a same-config repeat pair is already on disk; then its lost count per slice is the churn reference;
- **(c)** neither; then QA runs **one** repeat of `xn` on H20 only (the slice with the most losses) and reports its lost count against the original `xn`. This is the only replay allowed here.

The churn count is reported next to the loss counts. It is not subtracted from them.

## 2. Population

**LOST:** every WSJT-X decode that `xn` matched and `fgF` did not, per slice (expected 44 / 101 / 148; the count must reproduce, or QA reports why). For each, record: the round or batch in which `xn` decoded it; T's reported SNR band (the K2-LLR-LAB bands); and crowding (whether another WSJT-X decode lies within ±50 Hz).

## 3. Causes (exclusive, assigned in this order, from the two runs' probe rows)

| Class | Predicate (per LOST decode L, at `xn`'s decode position) |
|---|---|
| **L-DECODED** | `fgF` published a CRC-valid result within ±3.2 Hz and ±0.16 s of L, but it was not matched (other text, or removed as a duplicate) |
| **L-NOCAND** | `fgF` kept no candidate within ±3.2 Hz and ±0.16 s of L in the round where `xn` decoded it, or in any earlier round (dropped by thinning or by the grid) |
| **L-TRIED** | `fgF` kept and tried such a candidate, and it failed (K2-like) |
| **L-OTHER** | none of the above (reported with a short description of the cases) |

For L-NOCAND and L-TRIED, also report whether the neighbour that `xn` had subtracted before decoding L (if L came in round ≥ 1) was decoded by `fgF`, and in which round. This tells "the residual differs" apart from "the search dropped it".

A cycle abandoned for budget reasons would be its own class; FINE-GRID's arm F had 0 abandoned, so that class is expected to be empty. QA checks it.

## 4. What is reported

1. Churn reference (§1) and LOST per slice.
2. A class table, counts and shares per slice and pooled, split by `xn`'s round and by SNR band.
3. For the largest class, a short description of what it would take to recover it, and its ceiling: the pooled count, and the same in pp of each slice's WSJT-X decodes.

**Reading rule (frames the report and gates nothing; the Captain decides).** A class is a **lever** only if it holds **≥ 65 LOST decodes pooled** and its predicate names something a decoder change could target. 65 is the same bar as K2-LLR-LAB §4 (i): 5 % of the 1,308 K2 targets, ≈ 0.26 pp of the three slices' 24,910 WSJT-X decodes, which is the size of the smallest change the rebuild has shipped (FINE-GRID H20 +0.60 pp). If no class is a lever, the decoder work pauses as the Product Owner directed. If one is, it goes to him with its ceiling, and the pause stands unless he says otherwise.

## 5. Predictions (scored at the ruling, in the ledger)

| ID | Prediction | p |
|---|---|---|
| FL-1 | L-NOCAND is the largest class pooled | 0.45 |
| FL-2 | At least one class meets the reading rule (≥ 65 pooled) | 0.50 |
| FL-3 | The churn reference is ≥ 25 % of H20's LOST count | 0.30 |

## 5a. Ruling (Architect, 2026-11-29; the Captain decides)

QA's `fg-loss-result.md` §1–§6.

- **Losses:** L-TRIED is 264 of the 293 lost decodes (1.06 pp pooled), with churn 0. FL-1 MISS, FL-2 HIT, FL-3 MISS.
- **Tier-B start test** (Architect-approved, 46 round-0 L-TRIED, original audio, same native code in both builds). Tier B rescued:
  - **29 of 46** starting from `xn`'s position;
  - **2 of 46** starting from `fgF`'s nearest candidate, a median 1.56 Hz away, which is inside tier B's own ±2 Hz search;
  - the ±2 Hz / ±0.12 s window edge was hit in 1 of 46 runs and 0 of 46, so truncation at the edge is not the cause.
- **On the rule's letter, neither branch is met.** (i) is 63 %, below 80 %, and (i) and (ii) are not close. The post-hoc subset of `xn`'s tier-B decodes (n 33) does meet branch 1 (82 % against 6 %), but it is post hoc and is **not** read as passing.
- **What is shown:** with identical code and audio, the start position decides whether tier B decodes.
- **Not shown:**
  - the mechanism. The estimate does not land measurably closer to WSJT-X's position in the cases that decode.
  - whether "also try the neighbouring lattice points on failure" would recover them. `xn`'s start is not necessarily a fine-grid lattice point.
- **Status:** a candidate lever of up to 1.06 pp, untested as a change. A direct test (tier B from the 4 nearest `fgF` lattice points around `xn`'s position, the same 46, under 10 min) is offered to the Captain. The pause stands unless he chooses it.

## 5b. Lattice-neighbour test and closing ruling (Captain's go, 2026-11-29)

QA's `fg-loss-result.md` §7. Same 46 cases; the lattice is 1.5625 Hz × 0.04 s with its origin at 0 / 0.

**What the test found**
- **(A), around `xn`'s position:** 32 of 46 rescued. **(B), the 8 neighbours of `fgF`'s failed candidate:** 29 of 46 rescued, FALSE_T 5 targets, FALSE_N 0 of 2,000.
- **Only the frequency neighbours (±1.5625 Hz) rescue anything.** The time shifts add nothing. The decode is knife-edge in tier B's start frequency: a start change of 0.005 Hz flips about 2 of 46.

**Ruling**
- **On the rule as written, this is not a lever:** FALSE_T is 5, against a bar of 2.
- **Architect error E223 (HK-038):** that bar was not drawn from today's population. `xn`'s own start, which is known to decode these signals, already gives FALSE_T on 4 of 46. The bar is **not** re-read after the fact; the result is reported as it stands.
- **The cost argument holds regardless of the bar:**
  - **Round 0, the only round tested:** about 29 rescues, ≈ 0.12 pp of 24,910, for about +1.9 CPU-s per cycle (+11 %) with the frequency-only variant.
  - **Rounds ≥ 1:** untested, because their residual audio is not on disk. Covering them costs about +38 % CPU, arithmetic only.
  - **Lean is already at 18 CPU-s against a 6.31 target.**
- **Filed, not built.** The decoder work pauses (Product Owner, 2026-11-29). If it resumes, the knife-edge start sensitivity of tier B (its ±2 Hz search does not find the decode from 1.56 Hz away) is the first thing to understand, before any neighbour retry is added.

## 6. Deliverable

A note `qa/rr-study/results/2026-11-26-lc-base/fg-loss-result.md`, holding aggregates only, plus `fg_loss.json` and the script `qa/decoder-rebuild/fg_loss.py`. It rides in the sprint PR with K2-LLR-LAB.
