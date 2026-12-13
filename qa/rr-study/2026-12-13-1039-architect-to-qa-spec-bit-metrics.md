# Architect to QA: BIT-METRICS. What WSJT-X 3.0's new bit metrics would add to lean's tier B (dossier §11 #2)

**Stamped:** 2026-12-13 10:39Z (`date -u` 10:39:34Z, when drafting began). **To: QA** (or the Engineer, as QA assigns).
**Desk only, on data and tools already on file:** no change to `src/` or `native/`, no replay, no build. 🛑 If any part needs one, stop and report.

Branch `arch/bit-metrics` (docs only). It sits on top of `arch/osd-rescue-live-night` `37ce9e54` (the live-night dossier rows), so merging this one branch brings in both. It rides the next combined sprint PR.

**The Captain, 2026-12-13:** *"proceed"*, in answer to "next decoder choice: dossier §11 #2 (WSJT-X 3.0.2 bit metrics), on your word".

🔴 **NFR-021 / HK-037:** aggregates only. Message text stays inside the function that reads it. Working files go under `D:\Projects\claude\_qa-scratch\bit-metrics\` and are KEPT.
🔴 **HK-039:** a review record for the harness before it runs.
🛑 **Licence:** WSJT-X is GPL. §2 below is written from the method, in our words. **Do not open WSJT-X source** to implement it. Our own `qa/rr-study/coh-multiset/ms_metrics.py` and `native/ft8_lib_vendor/refine/coherent_fallback.c` may be read and extended.
🟢 **Minimal-test rule:** counts are reported, with no bars. The Captain decides from them. QA may raise (k) points first.

## 0. Correction first: most of §11 #2 is already in lean

When I ranked §11 on 2026-12-12 at 17:27Z, I wrote #2 as "one more BP attempt on a failed candidate" with a power metric and a per-bit best-of-three. **I did not check what tier B already runs (HK-018).** It already runs a lot of this:

| what 3.0.2 has | what lean already has | where |
|---|---|---|
| 1-, 2- and 3-symbol coherent metrics, each tried on its own | **COH-MULTISET** sets C1, J2, J3, N1, each its own BP attempt after V3 fails. Shipped ON, the "MS ON" era since 2026-10-25 | sets: `coherent_fallback.c:506-613`; the walk after V3 fails: `src/OpenWSFZ.Ft8/Native/ft8_shim.c:1686-1693`; switched on for every lean worker context: `native/ftz_decoder/ftz_decoder.c:1717` (all at `main` `cfa01d63`) |
| A power metric | **V3 and C1 already score power** (re² + im²). J2, J3 and N1 score **magnitude** | `coherent_fallback.c:402-480` (V3), `:577-587` (C1), `:540-571` (J2/J3 `hypot`), `:592-606` (N1 `hypot`) |
| Per-bit best of the 1-, 2- and 3-symbol metrics | **Not in lean.** V3 *adds* the three orders together; the multiset tries them one at a time | n/a |

COH-MULTISET's ruling (`qa/rr-study/2026-10-24-1436-architect-coh-multiset-ruling.md` §3) measured NET +2.115 pp at WSJT-X's positions, mostly from J3 (196 unique) and J2 (64). Whatever 3.0 adds now comes on top of that, so **the prior is small**.

**What is genuinely left, and is the subject here:**
- **PJ2, PJ3, PN1:** J2, J3 and N1 scored on **power** instead of magnitude.
- **MX:** the per-bit best of the 1-, 2- and 3-symbol metrics.

Each would be one more BP attempt in tier B, only on a candidate where V3 and all four existing sets have failed.

## 1. Question

**On a fresh night, at our own candidates where tier B fails today, how many more correct decodes would the four new sets give? At what false rate on noise, and at what CPU cost?** WSJT-X's positions are measured too, as the upper figure.

## 2. The four new sets (method, our words)

They all start from the same 79 × 8 complex tone correlations X that `cf_v3_llrs` leaves in the context (Python: `ms_metrics.spectra`), at the same estimate. Gray map 0,1,3,2,5,6,4,7. Sign: positive = bit 1.

- **PJ2 / PJ3:** exactly J2 / J3 (the same groups, `cf_multiset_groups`; the same max-log over a group's hypotheses), except that a hypothesis scores |Σ X|² instead of |Σ X|.
- **PN1:** exactly N1, except that each tone scores |X|². The value is still divided by the larger of the bit's two maxima (0 if both are 0).
- **MX:**
  1. Take three sets on magnitude: S1 (order 1: N1's rule without the division), J2 and J3.
  2. Scale each set to unit RMS over its 174 values. This puts the 1-, 2- and 3-symbol scales on one footing. A set whose RMS is 0 is left at 0.
  3. For each bit, keep the value with the largest magnitude, sign included. On a tie, prefer S1, then J2, then J3.
  4. Pass the result on as it is. BP's input normalisation (inside `ftx_ldpc_decode_llrs`, as for every set today) does the rest.

**Attempt order inside the new block (fixed now, never tuned on data):** MX, PJ3, PJ2, PN1, each with BP at tier B's iteration count. Report each set on its own as well as the first-success of the fixed order.

## 3. Instrument checks (first; any failure stops the study)

| row | predicate | why |
|---|---|---|
| **V0** | Our existing sets in Python (V3, C1, J2, J3, N1) agree with the native `cf_multiset_llrs` / `cf_v3_llrs` output on ≥ 99 % of 200 seeded clean signals (same CRC outcome and same sign on ≥ 172 of 174 bits) | The study extends the reference, so the reference must still match the shipped C |
| **V-NEW** | Each new set decodes ≥ 95 % of the 200 clean signals correctly | The new code works on easy signals |
| **V-MAP** | With a wrong Gray map (identity), each new set decodes ≤ 5 % | Catches a set that ignores the map, the same idea as COH-MULTISET's V2b |

## 4. Data and populations

- **Night:** QA lists every `artefacts/` folder with full-cycle WAVs (rule 2026-10-03). **Recommended:** `20261212_2351_endurance_run-gathered`. It has 2,439 cycles of WAVs, the current build (v1.19), WSJT-X beside it on the same device, and it has never been used for a bit-metric question. If QA picks another night, say why.
- **Sample:** to keep the run **under 2 hours**, take a seeded sample of cycles (seed `20261213`). QA sizes it from a timing pilot and reports the size. If a useful sample cannot fit in 2 hours, stop and ask. Runs over 2 hours need the Captain's go.
- **P-OWS (headline):** our own round-0 candidates where tier A fails **and** tier B (V3, C1, J2, J3, N1) gives no CRC-valid output. QA's (k) names how these are obtained. The lean cycle's per-candidate status (the SUB-PROBE `pstat` fields `b_crc` and the tier-A kind) is one way.
- **P-W (upper figure):** WSJT-X's rows that our live ALL.TXT does not have, at WSJT-X's own position (the COH-MULTISET anchor convention, δ ≈ 0.7 s; QA re-checks δ on this night first).
- **NW (noise leg):** **20,000** positions (seed `20261214`), each at least 50 Hz from every decode (WSJT-X's or ours) in its cycle, with the estimate run as in production.

## 5. What to count (per new set, and for the fixed-order block)

- **(a) Right:** CRC-valid, and equal to a WSJT-X message in that cycle within ±10 Hz. Given for P-OWS and P-W, by SNR bin.
- **(b) CRC-valid, not WSJT-X's:** judge it with **CALL-CHECK** (every callsign heard again on the night, and the pair seen), as the standing rule says (WSJT-X is not an oracle). Report pass and fail counts. Never call a row false on "no trace" alone.
- **(c) Noise leg:** CRC-valid outputs on NW, per attempt. If the count is 0, also give 3 / attempts as the plain upper figure.
- **(d) The production gate:** tier B publishes a new payload only if F1b ≤ T1 (`ftz_tier_b_item`, `CF_T1_DB`). Give (a), (b) and (c) **before and after** that gate (Python: `qa/rr-study/coh-gain/cg_gate_features.py`), and after lean's text filter `IsPlausibleMessage` if QA can apply it cheaply (say if not).
- **(e) Overlap:** how many of (a) do C1/J2/J3/N1 or OSD-RESCUE already find on the same candidate? The candidate selection should make this 0 for the multiset. OSD-RESCUE runs on tier-A failures as well, so give its overlap.
- **(f) CPU:** median and P95 µs per attempt for each new set (extraction + BP) on this PC, with no other heavy job running. Python timings are a stand-in: also give the C-equivalent estimate from the existing sets' native cost if QA has it.

**Live scale (one table):** P-OWS attempts per night; expected right a night after the gate; expected noise outputs a night = (c) × attempts; added CPU-s per cycle.

## 5a. QA's (k) points, answered 2026-12-13 10:43Z (`date -u`, Architect)

- **K1 (only NEW messages count): YES, accepted.** A failed candidate next to a signal we already publish can re-find our own decode, and that is no gain. The headline (a), (b), (d) and the live-scale table count a message only if it is **not** in our published set for that cycle (our live ALL.TXT ∪ the probe call's own results), once per (cycle, message) across candidates and sets, with hashed calls normalised. The raw count goes beside it. §7's 150 applies to the NEW count.
- **K2 (P-OWS from `ftz_decode_cycle` of the shipped DLL with `FTZ_FLAG_PROBE`): accepted.** P-OWS = round-0 candidates, tier A not OK, tier B ran with no CRC-valid output (`b_code` 3/4/5). State the limit: sampled cycles carry no state from the cycle before.
- **K3 (V0 against the older pinned library `0ef023d5…`, shim 20260083, `ft8_coherent_fallback_sets_at`): accepted.** I checked it myself: `git diff ea2c1d14 cfa01d63` on `coherent_fallback.c/.h` is empty.
- **K4 (instrument row for the Python F1b): accepted.** On 200 real candidates the Python gate decision must agree with the native F1b ≥ 99 %. If it fails, stop, as for V0.
- **K5 (the noise leg cannot show ≤ 1 a night): agreed, and §7 changes accordingly.** The false-rate reading becomes: the NEW non-WSJT-X rows at P-OWS that **fail CALL-CHECK**, scaled to a night, ≤ about 1. Report the noise leg's point count and its 3/n figure beside that, as context.

## 6. Report

To: Architect, aggregates only, with a callsign scan, in `qa/rr-study/`:
1. Instrument checks.
2. The table of (a) to (e) per set and for the block, P-OWS first, then P-W.
3. The live-scale table.
4. Limits: one night, one band; a sample of cycles; Python stands in for C; tier B only (no change to tier A's dB metric is tested here).

**Estimate:** about 2 h of desk work including the pilot. It holds neither the station nor the radio. **Run nothing while a live endurance run is on.**

## 7. How the Architect will read it (a guide, not a gate)

- **Worth a build:** the block adds, after the F1b gate, at least about **150 right a night** at our own positions (P-OWS), with expected false ≤ about **1 a night** (as §5a K5 defines it: NEW rows failing CALL-CHECK; counts are NEW messages, §5a K1) and added CPU under about **2 % of a cycle**.
  - **Where 150 comes from (HK-038):** about a quarter of OSD-RESCUE's +575 a night (replay, `2026-12-12-2207` report §8). That was the last decoder change the Captain shipped. A quarter of it is the smallest gain I would put to him as worth a native change and a replay.
  - Then I specify one change to `coherent_fallback.c` (Developer, unit tests, one replay), and the Captain decides.
- **Not worth a build:** below that. #2 then closes with the evidence, and §11 moves to #3 (the FG-LOSS / TB-START re-read by CALL-CHECK).
- **If P-W is large but P-OWS is small:** the metric works, but our candidates are not where the signals are. That points at §11 #4/#5 (candidate cap, DT range), not at metrics.

## 8. Predictions (blind; ledger section "BIT-METRICS"; HYPOTHESISED, so my bias toward "a findable fix" applies)

| # | prediction | P | class |
|---|---|---:|:---:|
| BM1 | The block adds ≥ 150 right a night at P-OWS after the F1b gate | 0.20 | H |
| BM2 | MX finds more right (P-OWS, own count) than any one power set | 0.50 | H |
| BM3 | Noise leg: 0 CRC-valid outputs after the gate, for every new set | 0.55 | C |
| BM4 | At P-W the block's right count is ≥ 3 × its P-OWS count (per sampled cycle) | 0.55 | C |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
