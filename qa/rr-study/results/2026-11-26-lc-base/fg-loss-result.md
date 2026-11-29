# FG-LOSS result: why FINE-GRID arm F lost matched decodes the baseline had

**Spec:** `docs/decoder-rebuild/spec-fg-loss.md` (`arch/fg-loss` 7082f159), From: Architect, To: QA, 2026-11-29. **Run by:** QA, 2026-11-29. Offline read of the probe rows and match lists of the runs on disk (`_qa-scratch\lc-base\runs\xn_*`, `xr_*`, `fgF_*`); **no replay, no `src/` or `native/`, no build, no HK-039 record**. Script `qa/decoder-rebuild/fg_loss.py` (no filter, nothing to filter); numbers in `fg_loss.json`; per-target working rows (numbers only) in `D:\Projects\claude\_qa-scratch\fg-loss\` (kept). Message text is never read: WSJT-X lists carry SNR, DT and frequency only; match status comes from the harness's numeric lists (HK-037). Binary pins as in `fine-grid-result.md`: xn `fa0b96c1c8a220b3`, fgF `0ef023d55a381db9`.

## 1. Checks and the churn reference (first)

- **LOST reproduces exactly: 44 / 101 / 148** (S40 / H40 / H20; 293 pooled; the script asserts it). Gained by F: 185 / 226 / 203.
- **Cycles are the same list in xn, xr and fgF** (asserted); **0 abandoned cycles** in xn and fgF on all three slices (arm.json and `lean.csv`), and no probe overflow cycles, so the "abandoned" class is empty as expected.
- **Churn reference: spec case (b), a same-config repeat pair is on disk: `xn` and `xr`.** Every config field of the two `arm.json` files is identical (pin, flags, cycle list, slice, arm, abandoned count); they differ only in timing and CPU. Against `xn`, the repeat `xr` **loses 0 / 0 / 0** matched decodes (S40 / H40 / H20) and **gains 4 / 9 / 20** (matched 5,974 → 5,978; 7,896 → 7,905; 7,898 → 7,918). So the churn reference for LOST is **0 in every slice**, 0 % of H20's 148; read the other way (decodes `xr` has that `xn` lacks) it is 4 / 9 / 20, at most 13.5 % of H20's LOST. Case (a) is **not** established: the pair is not bit-identical (ours 8,641 against 8,692 on H20), so no replay of xn was needed or run. The churn is one-sided: it adds, it does not remove. It is not subtracted from the counts below.

## 2. LOST by class (exclusive, spec §3; at xn's decode position, ±3.2 Hz and ±0.16 s)

| Class | S40 | H40 | H20 | Pooled | Share | pp of the slice's WSJT-X decodes (S40 / H40 / H20) |
|---|---|---|---|---|---|---|
| L-DECODED (fgF decoded or dropped a CRC-valid result there, not matched) | 2 | 8 | 7 | 17 | 5.8 % | 0.03 / 0.09 / 0.08 |
| L-NOCAND (no kept fgF candidate by xn's round) | 0 | 3 | 9 | 12 | 4.1 % | 0.00 / 0.03 / 0.10 |
| **L-TRIED (kept, tried, failed)** | **42** | **90** | **132** | **264** | **90.1 %** | **0.62 / 1.00 / 1.44** |
| L-OTHER | 0 | 0 | 0 | 0 | 0 % | |
| LOST total | 44 | 101 | 148 | 293 | | WSJT-X decodes 6,773 / 8,983 / 9,154 (24,910) |

Sensitivity (a row nearer in frequency to another WSJT-X decode belongs to that decode): pooled 12 / 24 / 257 / 0 (H20 5 / 19 / 124). The dominant class stays above 85 %. 2 of the 12 NOCAND have a candidate only in a later round than xn's. L-DECODED outcomes: 11 dropped by the GATE, 4 published through tier A, 2 through tier B.

## 3. Splits (pooled; per-slice tables in `fg_loss.json`)

| xn's round | DECODED | NOCAND | TRIED |
|---|---|---|---|
| 0 | 9 | 3 | 46 |
| 1 | 4 | 3 | **127** |
| 2 | 1 | 2 | 37 |
| 3 | 0 | 1 | 6 |
| 4 (XC round) | 0 | 0 | 21 |
| no row (cross-cycle batch 3) | 3 | 3 | 27 |

| SNR band | DECODED | NOCAND | TRIED | | Crowded (another WSJT-X within ±50 Hz) | DECODED | NOCAND | TRIED |
|---|---|---|---|---|---|---|---|---|
| ≥ −10 | 11 | 5 | 85 | | yes | 15 | 11 | **227** |
| −10..−15 | 3 | 3 | 97 | | no | 2 | 1 | 37 |
| −15..−20 | 1 | 4 | 44 | | | | | |
| < −20 | 2 | 0 | 38 | | | | | |

L-TRIED is 86 % crowded (227 of 264), median reported SNR −13 dB (p10 −22, p90 −5), and 48 % of it sits in xn's round 1 (the first residual round).

**The neighbour xn had subtracted before decoding L** (rounds ≥ 1, TRIED, n = 191 with a round): all subtracted neighbours were also decoded by fgF in an earlier round: 96; at least one was not decoded by fgF at all: 65; decoded by fgF only in the same or a later round: 10; no subtraction within ±50 Hz: 20. (NOCAND, n = 12: 4 / 1 / 1, 6 are round 0 or cross-cycle.) So in about half of the TRIED cases fgF's residual had the same neighbour removed, and the decode still failed; in about a third the residual really differs.

## 4. What L-TRIED is, and what recovering it would take

- **Every one of the 264 failed rows went through all three tiers:** tier A's BP failed, tier B ran fully (B_NE code 4 on all), and CQ-AP failed (final outcome `CQ_FAIL`). Nothing was skipped or budget-cut.
- **xn decoded them by tier B in 172 (65 %), by tier A in 50 (19 %), by CQ-AP in 15 (6 %), by a cross-cycle batch in 27 (10 %).**
- **Position:** fgF's nearest failed candidate lies a median **1.56 Hz** (p90 3.12 Hz) and 0.04 s (p90 0.08 s) from the position where xn decoded; **66 % are more than 1 Hz away** (80 % for the 172 that xn decoded by tier B, 58 % for tier A). That 1.56 Hz is the FINE-GRID lattice step (1.5625 Hz). The median number of kept candidates near L is 2, and 64 % of the nearest failed candidates are in xn's own round. Best tier-B unsat on those candidates: median 14 (p10 6, p90 23); best tier-A unsat median 6.5.
- **Reading:** the loss looks like candidate placement, not search (NOCAND 4 %) and not budget: fgF found the signal and tried it, but at a fine-grid neighbour of the position that decodes it, and tier B did not recover from the shift. This is a description of the data, not a test: I did not decode at xn's position to confirm it (see the follow-up below).
- **What a fix would target (predicate for the Architect):** when a candidate fails all tiers, also try the neighbouring lattice points (or xn's coarse grid) before giving up, or keep both grids' candidates. The cost of the extra attempts is the unknown; I have not measured it here.
- **Ceiling:** the 264 L-TRIED decodes are **1.06 pp of the 24,910 WSJT-X decodes** pooled (S40 0.62, H40 1.00, H20 1.44 pp). That is the ceiling if every one were recovered; it would take F's net over xn from +141 / +125 / +55 to +183 / +215 / +187. The bar for a lever is 65 pooled (≈ 0.26 pp), the size of FINE-GRID H20's gain (+0.60 pp).

## 5. Reading rule and data for the Architect's predictions

- **Reading rule:** **L-TRIED meets it** (264 ≥ 65 pooled, with a targetable predicate above). L-DECODED (17) and L-NOCAND (12) do not. The rule frames this report and gates nothing; the pause stands unless the Captain says otherwise.
- **FL-1** (L-NOCAND is the largest class): no, it is 12 of 293; L-TRIED is largest at 264. **FL-2** (at least one class ≥ 65): yes, one. **FL-3** (churn ≥ 25 % of H20's LOST): no, 0 of 148 (at most 20 of 148 = 13.5 % in the other direction).
- **Caveats:** (1) the lost decodes are K2-like (found, tried, failed), the same shape as the closed K2 investigation, but here the same signal was decoded by xn in the same cycle, so the failure is not a property of the signal alone; (2) the position diagnosis uses probe rows only: 33 of the 293 LOST decodes (2 / 15 / 16 in S40 / H40 / H20; 27 of them L-TRIED) have no xn CAND row (a cross-cycle decode), so the WSJT-X position was used for them; (3) the repeat pair is not bit-identical, so "deterministic" is not claimed.
- **Cheap follow-up if wanted (not run, spec says offline read):** for the 46 L-TRIED decodes that xn made in round 0 (so the audio is the original), run native tier B at xn's position and at fgF's nearest candidate on the original audio, and count which decode. That would turn the position reading into a test. Under 10 minutes, no src.

## 6. Part 2 (Architect request, accepted by the Captain's pause order): tier B from three starts (`fg_loss_tierb.py`; JSON block `tier_b_start_test`)

**Why:** tier B searches ±2 Hz / ±0.12 s around its start, so a 1.56 Hz offset lies inside the window; "placed at a fine-grid neighbour" needed a test. **Population:** the 46 round-0 L-TRIED decodes (S40 7, H40 14, H20 25), original audio (round 0 has no subtraction). **Method:** native `ft8_coherent_fallback_sets_at` (V3, then the four-set walk, as lean runs it; the same call as the stage-1 L1) from (i) xn's candidate position, (ii) fgF's nearest failed candidate, (iii) fgF's other kept round-0 candidates near L. RESCUED = CRC-valid and the payload equals WSJT-X's (boolean computed inside, HK-037). No replay, no `src/`. Both binaries were run, each in its own process: **fgF's (pin `0ef023d5…`) and xn's (pin `fa0b96c1…`) give identical results on every row**, which is expected because tier B's source is the same in both (below).

**(iii) is empty:** every one of the 46 had exactly one kept round-0 candidate near L (the fgF nearest failed one), so there are no (iii) starts.

| Start | RESCUED | CRC-valid, other text | est hit the edge | start offset from (i), median / p90 | estimate landing relative to (i) (dF Hz, dt s), median [p10, p90] |
|---|---|---|---|---|---|
| **(i) xn's position** | **29 / 46 (63.0 %)** | 4 | 1 | 0 / 0 | −0.20 [−1.80, +1.70]; −0.005 [−0.030, +0.035]; \|dF\| median 1.1 Hz |
| **(ii) fgF's nearest failed** | **2 / 46 (4.3 %)** | 0 | 0 | 1.56 Hz / 3.13 Hz; 0.04 s / 0.08 s | −0.40 [−2.43, +2.16]; 0.000 [−0.035, +0.055]; \|dF\| median 1.36 Hz |

2 × 2 per target (i, ii rescued): both 1; (i) only 28; (ii) only 1; neither 16.

**By the tier that decoded it in xn** (tier B can only be expected to reproduce its own decodes):

| xn decoded by | n | (i) rescued | (ii) rescued |
|---|---|---|---|
| tier B (B_OK) | 33 | **27 (81.8 %)** | **2 (6.1 %)** |
| tier A (A_OK) | 8 | 2 | 0 |
| CQ-AP (CQ_OK) | 5 | 0 | 0 |

Where the estimate lands in absolute terms (relative to WSJT-X's own position, which is reported in whole Hz, so its resolution is about ±0.5 Hz): start (i) rescued median \|dF\| 0.48 Hz (p90 0.85), not rescued 0.42 (p90 0.98); start (ii) not rescued 0.62 Hz (p90 1.59), rescued (2 cases) 0.14. The estimate does not land noticeably closer to the signal in the cases that decode; within (i) it does not separate rescued from not rescued at all, and for (ii) the tail is wider (p90 1.59 against about 0.9 Hz).

**Reading against the rule you wrote:**
- **On all 46:** (i) 63.0 % is below the 80 % bar, (ii) 4.3 % is under 20 %; (i) and (ii) are far apart (29 against 2), so the second branch ("close to each other") does not hold either. The rule's first condition is not met as written.
- **On the 33 that xn decoded by tier B (post hoc, stated as such):** (i) 81.8 % and (ii) 6.1 %, which meets the first branch. The other 13 xn decodes came through tier A (8) or CQ-AP (5), which tier B cannot be expected to repeat; (i) rescued 2 of those 13.
- **What the data supports:** the same code, the same audio and the same estimator decode from xn's start and almost never from fgF's start (29 against 2, with 28 targets rescued by (i) alone). So **the start position is what separates them**, even though 1.56 Hz lies inside the ±2 Hz window and the estimate hardly ever reaches the edge (1 of 46 for (i), 0 for (ii)). What it does not show is the mechanism: the estimate lands at a similar distance from the signal in both cases, within WSJT-X's own whole-Hz resolution, so the sensitivity is at a finer scale than that comparison can see.
- **Predicate:** "when a candidate fails all tiers, also try the neighbouring lattice points" is consistent with this, and not yet tested as a decoder change: it would turn a fgF start from 4 % into the xn-start rate only if one of the neighbouring starts is the xn-like one (here xn's position is not necessarily a fine-grid lattice point). A direct test on the same 46: start tier B at the fgF lattice points around xn's position (the 4 nearest) and count; under 10 minutes, no src. Not run.

**Does fgF's tier B run on the same spectrum as xn's? No spectrum at all, and the same code.** Tier B (`native/ft8_lib_vendor/refine/coherent_fallback.c`) works on the time-domain PCM: low-pass and decimate to 2 kHz, mix at the carrier, then a per-symbol 8-tone DFT of 320 samples (`cf_downconv_sync_regions`, `cf_surface_accumulate`, `cf_estimate`, lines 338–351); its search surface is 41 frequency points at 0.1 Hz (±2.0 Hz, `CF_DF_MAX_HZ`/`CF_DF_STEP_HZ`, lines 68–70) by ±0.12 s at 0.005 s (`CF_DT_STEP_S`), anchored on the candidate position `(f0, t0)` (header comment, lines 25–29), and the edge flag is set at the surface boundary (line 350). It uses no waterfall, so FINE-GRID's zero-padded spectrum (`native/ftz_decoder/ftz_decoder.c:15`, a `freq_osr` of 4 zero-pads the two-symbol window) affects only which candidates exist and where, not tier B's own analysis. The file was last changed by commit `ea2c1d14` (coh-multiset, before both builds) and is unchanged on main since, so xn's and fgF's tier B are the same code; the identical results of the two binaries on every row confirm it. The difference between the arms enters only through the start `(f0, t0)`.

**Report to the Captain (suggested wording, for the Architect):** the 1.06 pp (264 decodes) of L-TRIED loss is explained as far as the start position: tier B decodes 29 of 46 round-0 cases from xn's start and 2 from fgF's, with identical code; the mechanism at sub-grid scale is not identified; the proposed lever (also try the neighbouring lattice points on failure) is consistent but untested as a change. The 13 cases that xn decoded by tier A or CQ-AP are a separate question.

## 7. Part 3 (Architect, Captain: "let qa do the 10-minute test"): lattice-neighbour test (`fg_loss_lattice.py`; JSON block `lattice_neighbour_test`)

Same 46 round-0 L-TRIED decodes, original audio, native `ft8_coherent_fallback_sets_at` as lean runs it (V3 then the walk), fgF binary (xn's gives identical rows, §6), no `src/`, no replay. A decode is classed by the stage-1 rule: RESCUED (CRC-valid, WSJT-X's payload), NEIGHBOUR (another WSJT-X decode of the cycle), FALSE_T (anything else). Wall time 11 s.

**The lattice and its origin.** FINE-GRID's search grid is 1.5625 Hz × 0.04 s (`freq_osr` = `time_osr` = 4, symbol period 0.16 s). A candidate is at `f = (min_bin + freq_offset + freq_sub/freq_osr) / symbol_period` and `t = (time_offset + time_sub/time_osr) × symbol_period` (`native/ftz_decoder/ftz_decoder.c:1394` and `:1434–1435`; `coherent_fallback.c:25–26`); `min_bin` is an integer (`native/ft8_lib_build/patched/common/monitor.c:118`). So every lattice frequency is a multiple of 1.5625 Hz and every time a multiple of 0.04 s: **origin 0 Hz and 0 s**. Checked against the data: all 46 xn positions, all 46 fgF failed candidates and all 2,000 NOISE candidates snap to it with a maximum error of 0.005 Hz and 0.000 s (the probe prints 3 decimals). **xn's own positions (osr 2: 3.125 Hz × 0.08 s) are lattice points of the fine grid too**, so "the 4 nearest lattice points around xn's position" has xn's own point as the nearest; I report that point and then its neighbours.

**Sensitivity caveat, read first:** snapping moved results. xn's own position rescues 29/46 unsnapped (§6) and **31/46 snapped** to the lattice; fgF's failed candidate rescues 2/46 unsnapped and **0/46 snapped**. A start change of at most 0.005 Hz flips about 2 of 46, so differences of 2 to 3 in this section are inside the test's own noise.

### 7.1 Arm (A): around xn's position (46 targets)

| Start (steps in f, t) | RESCUED | NEIGHBOUR | FALSE_T | edge hit |
|---|---|---|---|---|
| xn's own point (0, 0) | 31 | 1 | 4 | 2 |
| (0, +1) = +0.04 s | 31 | 1 | 4 | 2 |
| (0, −1) = −0.04 s | 31 | 1 | 4 | 2 |
| (+1, 0) = +1.5625 Hz | 6 | 2 | 2 | 3 |
| (−1, 0) = −1.5625 Hz | 5 | 1 | 1 | 3 |
| diagonals (±1, ±1) | 6 / 6 / 5 / 5 | 2 / 2 / 1 / 1 | 2 / 2 / 1 / 1 | 3 each |

**Best of the 4 axis points: 32/46 rescued** (5 targets with a FALSE_T); best of the 4 diagonals 8; best of all 8 neighbours 32. So tier B started 0.04 s away decodes as well as from xn's point (31), and started 1.5625 Hz away decodes about 5 to 6, in both directions.

### 7.2 Arm (B): the 8 lattice neighbours of fgF's failed candidate (the implementable predicate; 46 targets)

| Neighbour (steps in f, t) | RESCUED | NEIGHBOUR | FALSE_T | edge hit |
|---|---|---|---|---|
| (+1, −1) / (+1, 0) / (+1, +1) | 18 / 18 / 18 | 1 each | 3 each | 4 / 4 / 5 |
| (−1, −1) / (−1, 0) / (−1, +1) | 16 / 16 / 16 | 0 | 5 each | 4 each |
| (0, +1) / (0, −1) | 0 / 0 | 0 | 0 | 0 |
| the failed candidate itself (0, 0) | 0 | 0 | 0 | 0 |

- **Best of 8: 29/46 targets rescued** (13 only from the +f side, 11 only from the −f side, 5 from both). **FALSE_T: 5 targets** (none of them is also a rescued target); NEIGHBOUR-decode 1 target. The result for each target is the same for all three time shifts: 24 targets are rescued by exactly 3 neighbours (one f side with its three time shifts), 5 by exactly 6, 17 by none. **The time shift adds nothing; the two frequency neighbours do all the work.**
- **FALSE_N on the 2,000 K2-LLR-LAB NOISE targets, 8 neighbours each (16,000 tier-B starts): 0 targets, 0 starts** (every neighbour 0); no faults. The K2-LLR-LAB C2 bar is 2 of 2,000.
- **Baseline for FALSE_T:** xn's own start already gives 4 FALSE_T targets of 46 (§7.1), so the FALSE_T of 5 for arm (B) is about the same rate as the start that is known to decode them.

### 7.3 Cost

| | Tier B calls per failed candidate | CPU-s per call (mean of 16,782 calls) | CPU-s per failed candidate |
|---|---|---|---|
| today | 1 | 0.0083 | 0.008 |
| (B), 8 neighbours | 8 | 0.0083 | 0.067 |
| the frequency-only variant (f ± 1 step, t unchanged; derived from 7.2, not run as a separate arm) | 2 | 0.0083 | 0.017 |

The per-call median reads 0.0156 s because the Windows process clock ticks at 15.6 ms; the mean over 16,782 calls is the usable figure. fgF's runs hold **388 to 411 kept failed candidates per cycle** (all rounds; 115 to 116 in round 0) against 16.9 to 18.1 CPU-s per cycle today. If (B) ran on every failed candidate: **+25.8 / +27.0 / +27.4 CPU-s per cycle** (H20 / H40 / S40), about +150 %; on round 0 only: about +7.7 CPU-s per cycle; the frequency-only variant on all failed candidates about +6.4 to +6.8 CPU-s per cycle (+38 %), on round 0 only about +1.9. (Derived by multiplying the measured per-call cost by the measured failed-candidate counts; not a replay.) **Gate by tier-B unsat does not help:** the rescued candidates' best tier-B unsat has median 14 (p90 21, max 25), the same as the 46's overall median 14; a gate at ≤ 25 would admit 65.9 % of all 75,192 failed round-0 candidates (50.8 % at ≤ 21).

### 7.4 Reading rule (the Architect rules; the pause follows)

- **Lever** needs all three: (B) rescues ≥ 20 of 46: **yes, 29**; FALSE_T ≤ 2: **no, 5 targets** (4 even at xn's own start); FALSE_N ≤ 2/2,000: **yes, 0**. As written, one of the three fails, so the written rule does not call it a lever. FALSE_T here means a CRC-valid decode that is neither WSJT-X's text nor another WSJT-X decode of the cycle; these 5 targets are ones where nothing else was rescued, and I have not checked whether the 5 are real unlisted signals (a check against lean's own published results would say).
- **Mechanism:** (A) ≥ 20 and (B) ≥ 20, so the lattice does reach the decode, and it does so from fgF's own failed candidate, one frequency step either side. The finding is therefore that the decode is knife-edge in the tier-B start frequency (a start 1.5625 Hz off flips 31 decoded to 5 or 6; a start 0.005 Hz off flips about 2), not that the candidate is unreachable.
- **Caveats:** 46 round-0 decodes on original audio; the 17 not rescued by any neighbour (and the 13 tier-A and CQ-AP decodes) are not explained here; the gain is at most 29 of 264 L-TRIED decodes (0.12 pp of 24,910) on this evidence, because rounds ≥ 1 were not tested (their audio is the residual and is not on disk); FALSE_T of 5 and the 2-to-3 noise of the test limit what the 29 can claim.
