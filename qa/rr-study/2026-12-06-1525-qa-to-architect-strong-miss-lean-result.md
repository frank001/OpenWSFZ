# QA to Architect: STRONG-MISS (lean) result (parts A, B, C), night 20261205_2153

**Stamped:** 2026-12-06 15:24Z (`date -u` 15:24:27Z at the start of writing). **To:** Architect. **Spec:** `2026-12-06-1256-architect-to-qa-spec-strong-miss-lean-225-replay-hash.md`; **ruling:** `2026-12-06-1505-architect-ruling-strong-miss-lean.md` (VALID).
**Captain's go for B:** "start part B", 2026-12-06 ~13:05Z; the station daemon was stopped at his word (PID 37276, from `_run-main`), **not** restarted ("I will tell you when I need it").

🔒 **NFR-021 / HK-037:** aggregates only. Message text was read inside the analysis functions and never printed or written here. Per-message working files are under `D:\Projects\claude\_qa-scratch\strong-miss-lean\{runs,out}` (outside git, KEPT). No callsign appears in this report.

**Limits (spec §5):** one night, one band, one chain; descriptive; never pooled with another night or era. The replay is the final-pass equivalent (the daemon's own staged decode), not the live early/partial path. WSJT-X's capture shares the radio and device. SNR groups use WSJT-X's own SNR.

## 1. What was run

| item | value |
|---|---|
| Replayed commit | `main` `370129c8`; `git diff --stat b9ac3af1 370129c8 -- native/ src/OpenWSFZ.Ft8/` empty, so the night's decoder |
| `libft8.dll` pin | `9c7df0bacb051cbccf5fe3dcb33f4c352e8ef3d105be7b69f15abc0bf14ac71f` (= the night's `dll_sha256`, shim 20260088); checked in the built harness |
| Harness | `qa/decoder-rebuild/sm_lean_tools/SmReplay.Program.cs` (derived from the #328 replay tool): `Ft8Decoder.DecodeStagedAsync`, decoder section as the night (K 5, OSD 0.05, nhard 24, CQ-AP on, residual candidates and ungated on, cross-cycle prior on, shadow off, effort normal, lean threads 16) |
| Command | `SmReplay.exe list_ows.txt runs/R-OWS` then `SmReplay.exe list_wsx.txt runs/R-WSX` (one process each, cycles in order) |
| Cycles | 2,910 per capture (the one our-only cycle, `261206_094745`, dropped from both) |
| Capture format (20 seeded cycles) | both 12 kHz mono 16-bit, 180,000 samples; level (RMS) ratio WSJT-X / ours, median 0.99; no resampling |
| Wall time | pilot 50 cycles each 26 s; full runs about 27 min each (the Architect's estimate was 2 to 3 h) |
| Hook / review | HK-039: the replayed commit is `main`, reviewed at merge (PR #341 record); its decoder code equals the night's |
| Analysis | `qa/decoder-rebuild/sm_lean_analyze.py` (`c0`, `classes`), `sm_lean_c.py` |

## 2. C0 (the desk counts reproduce)

On the full ALL.TXT files: **60,531 strong / 2,547 missed / G1 184 / G2 242 / G3 527 / G4 510 / G5 1,084, exactly.** (Restricted to the replay's cycle window the strong count is 60,529: the desk used the whole files.) 212 G1 rows at all SNR.
**Correction to spec §2.1:** 57,984 is **all** strong matched rows (60,531 − 2,547), not "plain"; 3,414 of them are hashed. CTL (seed 20261206, 2,000 rows) was drawn from the plain G3/G4/G5 strong matched pool, **54,570** (strata 90 / 379 / 1,531). The Architect accepted this as a spec error.

## 3. Part B

**Validity.** V1 PASS: 94,183 of 94,420 live rows reproduced (**99.75 %**, bar 99 %), 153 extra (**0.16 %**, bar 1 %). V2 PASS: CTL decoded **1,997 / 2,000 = 99.85 %** on R-OWS (bar 97 %; 1,991 on R-WSX). No abandoned cycle on R-OWS; median decode 0.85 s, p95 1.08 s.

**Classes (strong misses, 2,547; exclusive, in order B-LIVE, B-CAPTURE, B-DECODER):**

| group | n | B-LIVE | B-CAPTURE | B-DECODER |
|---|---:|---:|---:|---:|
| G1 | 184 | 0 | 0 | 184 |
| G2 | 242 | 0 | 17 | 225 |
| G3 | 527 | 0 | 30 | 497 |
| G4 | 510 | 1 | 56 | 453 |
| G5 | 1,084 | 1 | 128 | 955 |
| **all** | **2,547** | **2** | **231** | **2,314 (90.9 %)** |

CTL: 1,997 B-LIVE, 3 B-DECODER (and 0 B-CAPTURE by construction, the class order).

**Reading B-CAPTURE.** It is a two-way flip, not a capture defect. Of the 57,984 strong rows live decoded, R-OWS misses 50 and **R-WSX misses 241**. The 231 rows only R-WSX decodes are matched by a comparable number of rows only R-OWS decodes (CTL: 6 only on R-OWS, 0 only on R-WSX). Marginal signals fall either side of the threshold on two audio streams of the same radio.

**Crowded neighbours (§2.5, questions 1 and 3, from the two ALL.TXT and R-OWS).** B-DECODER rows with a ≥ 15 dB stronger neighbour: **G3 497, G4 453.** The nearest such neighbour was decoded by us (live or R-OWS) in **471 (94.8 %)** and **440 (97.1 %)**. The neighbour was itself a G1 row in **8 and 5**. The unsubtracted-Fox premise therefore explains at most 13 of 950.

**Not done:** §2.5's lean probe classes (NO-CAND / TRIED-FAILED / UNPACK / GATED) and question 2 (was the neighbour fitted and subtracted, in which round). They need a probe-enabled harness build; the Captain asked for them next, after CI starts.

## 4. Part C (242 strong hashed misses)

| class | n | above 0 dB |
|---|---:|---:|
| C-FILTER | 48 | 28 |
| C-SAME-NEAR | 1 | 0 |
| C-OTHER-NEAR | 41 | 5 |
| C-NONE | 152 | 41 |

- `normalize_hash_tokens` is **not** the cause (C-SAME-NEAR 1; the one is ours `<...>` against their bracketed call).
- **C-FILTER re-run with the night's own grammar store** (`callsign-grammar.json` of the night's config directory): the same **48** rows are rejected, 0 differ. The grammar store is not the cause. The rejection is by the shape of the plain call token (`TryParseCallsignShape` fails; 0 reserved-prefix exclusions).
- **47 of the 48 come from only 2 distinct 11-character plain call tokens** (one repeated 36 times): a nonstandard-call station pair, not a population of calls. (The 48th is one row of another shape.) So C-FILTER is a small, repetitive effect, not a general filter defect. Whether the shape grammar should accept an 11-character token of that form is a design question for the Architect; nothing here argues for or against it beyond the count.
- Tools: `sm_lean_tools/FilterCheck.Program.cs` (reflection on `Ft8Decoder.IsPlausibleMessage`, optional grammar file), `Diag.Program.cs`.

## 5. Part A: T3 and the check replay

**T3 (QA's own re-encode, `sm_lean_tools/T3.Program.cs`):** every one of the night's **212** `;` rows of the WSJT-X log was re-encoded from the field layout (QA's own packer; the Developer's builder was not used), synthesised as one clean signal and decoded with the new build (shim 20260089, `libft8.dll` `e5e1a0e20bcb…`). **Non-hash tokens byte-identical: 212 / 212** (bar 212 / 212, source: the requirement is exact rendering). 0 not encodable, 0 without a single decode, 0 token mismatches. The hash field's form is not reported: with an arbitrary 10-bit value in a table that earlier rows had filled, the resolved/unresolved split carries no information. The real-signal hash-form counts are in the check replay below.

**Check replay** (new build `cdd71251`/`ca88a7d1` against `main` on the identical list: the 205 cycles holding a WSJT-X `;` row plus the 4 cycles before each, **811 cycles**, our capture, in order; `sm_lean_a.py`):

| | main | new build |
|---|---:|---:|
| G1 rows matched, all SNR (of 212) | 0 | **200** |
| G1 rows matched, strong (of 184) | 0 | **179 (97.3 %)** |
| FALSE_NEW (contest-form rows we write that WSJT-X did not decode in that cycle) | n/a | **0** (stop would be > 2) |
| non-G1 matched rows (of 25,826) | 23,367 | 23,406 (gained 40, lost 1; strong gained 19, lost 0) |
| our rows | 25,016 | 25,272 |

Hash form of the 200 matched rows, ours / theirs: 187 unresolved / bracketed, 12 bracketed / bracketed (all 12 name the same call), 1 unresolved / unresolved. The 12 unmatched G1 rows (9 type 0.1, 3 type 3; SNR −19 to +5 dB, median −13; 5 strong) are not decoded; none was written in a wrong form (contest-form rows written = 200 = matched).

**Tier-B (deviation: the harness reads the lean log line's aggregate counters, not `FTZ_B_*` codes; no bar):** eligible 284,124 → 287,143; crc 3,687 → 3,702; f1b 3,535 → 3,550; gated 2,868 → 2,880; published 3,191 → 3,216; edge 19,799 → 20,030; skipped 267 → 268.

## 6. Prediction ledger (counts from this report; the Architect's ruling scores them too)

SL1 HIT (already). **SL2 HIT** (T3 212/212 on the first build). SL3 HIT (97.3 %, bar 90 %). SL4 HIT. SL5 HIT (955 / 1,084 = 88.1 % of G5 is B-DECODER). SL6 HIT (128 / 1,084 = 11.8 %). SL7 HIT (94.8 %). SL8: C-FILTER + C-SAME-NEAR = 49 / 242 = 20.2 %, below 30 %: MISS (an upper bound for C-FILTER, and the grammar-store re-run did not change it).

## 7. Not done, and next

- B's probe level over the 2,314 B-DECODER rows (needs a probe harness; Captain: after CI starts).
- The type-3 state/province multiplier (s13 ≥ 8000) is not rendered (the Developer's disclosed gap; the night has 0 such rows). The Architect recommends an issue; QA files it with the PR.
- `pre_merge_check` once, from a new worktree, before the push.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
