# Architect to QA: BIT-PROFILE (#347), where the bits of a found-but-failed strong signal go wrong; and XC-REACH, why the cross-cycle prior missed a repeat

**Stamped:** 2026-12-12 10:31Z (`date -u` 10:31:11Z, when drafting began). **To: QA.**
- Both parts are **offline desk work on data already on file**: no change to `src/` or `native/`, and no new live run.
- 🛑 If either part turns out to need a `src/` or `native/` change, **stop and report**. That would be a Developer task (HK-011) and needs the Captain's go.

Branch `arch/bit-profile` (off `main` `86dd31af`; docs only). It rides in the next combined PR (sprint rule, 2026-11-26).

**The Captain, 2026-12-12** (to the Architect, after "what's next on decoding improvement?"): *"yes, proceed"*. He was answering the question "spec BIT-PROFILE (#347) together with the XC-REACH desk count for QA?".

🔴 **NFR-021 / HK-037:** aggregates only. Message text never leaves the function that reads `ALL.TXT`. Per-message working files go only under `D:\Projects\claude\_qa-scratch\bit-profile\`, and are KEPT.
🔴 **Minimal-test rule (2026-11-24):** at most **one** replay in this spec (§2.3, and only if needed). Its numbers are reported, not gated.
🔴 **HK-039:** before any run, a `Reviewed-commit:` + `Verdict:` record for the harness.
🟢 **Kept light (minimal-test rule):**
- The classes are mechanical predicates, so the counts are reproducible.
- The "readings" in §1.6 are the Architect's reading guide. They are not gates, need no confidence intervals and get no amendment cycle.
- QA may still raise (k) points before starting.

## 0. Evidence this rests on

**The night:** `20261205_2153` (40 m, 12.1 h, build `b9ac3af1`, lean, shim 20260088), WSJT-X beside it on the same audio. One night, one band, descriptive. **Never pool** it with another night or era.

- Audio: `artefacts\20261205_2153_endurance_run-gathered\owsfz\wav` (our capture).
- The STRONG-MISS (lean) working files: `D:\Projects\claude\_qa-scratch\strong-miss-lean\{runs,out}` (kept).

**What we already know** (rulings `2026-12-06-1505`, `-1622` and `-1631`; QA reports `2026-12-06-1525` and `-1625`; issue #347):

- WSJT-X decoded 60,531 signals above −10 dB that night. Of these, **2,314 are reproducible decoder misses**.
- Of those 2,314, **1,712 are TRIED-FAILED (74 %)**: tier A and tier B both ran, and neither gave a CRC-valid payload.
- A candidate existed for 99 % of the misses.
- In the crowded groups G3/G4, the strong neighbour was subtracted and the weak row retried on the residual, and it failed again.
- **T1-ROUND0** (on since `b5e45a36`) touches only CRC-valid rows dropped by the T1 gate (the 147 GATED rows), never TRIED-FAILED rows. So this night's population is still the current gap for that class.

**The classic-era precedent and why it was inconclusive:**
- 2026-10-10 follow-up B (`2026-10-10-1545-qa-to-architect-strong-miss-followup-b-result.md`) found median E = 28 of 174 wrong bits, a burst share of 0.64 and a confident-wrong share of 0.14.
- But it compared the burst share against **random bits at empty points (0.32)**. That is the wrong null for a row with few errors, because a row with few errors is bunched by chance. Its §6.4 could not tell "fade" from "weak bit metric".
- **This spec fixes that with a matched-E null per row (§1.4).** It is the main change from the classic method.

**The tools (diagnostic exports, no production call site), all in `src/OpenWSFZ.Ft8/Native/ft8_shim.h`:**
- `ft8_extract_llrs_at` (:1233): magnitude LLRs at a given position.
- `ft8_coherent_llr_at` (:1287): coherent 1/2/3-symbol LLRs at the same position.
- `ft8_ldpc_decode_llrs` (:1338): BP → OSD → CRC on a given vector.
- These were built for the classic decoder's waterfall. **Whether they reproduce lean's own tier-A / tier-B bits is NOT known. Row V0 (§1.3) checks it first.**

## 1. Part 1: BIT-PROFILE (#347)

### 1.1 Population

**TW (targets):** the 1,712 TRIED-FAILED rows, as classified in the probe ruling `2026-12-06-1622`.
- Position: the round-0 CAND row the probe matched to WSJT-X's decode.
- Codeword: the 174-bit codeword of **WSJT-X's message**, encoded from its text inside the reading function.
- Exclude rows the encoder cannot pack (hashed `<...>` forms, unresolved calls), and **count the exclusions by form**.
- Keep each row's **group tag** from the 12-06 desk split:
  - **G5** = plain, no signal ≥ 15 dB stronger within 250 Hz;
  - **G3/G4** = crowded;
  - other.

### 1.2 Controls (same night, same extraction, same encoder)

- **CW (decodable control):** 500 rows drawn with seed `20261212` from the night's strong rows (WSJT-X > −10 dB) that **lean decoded and matched**. Position = lean's published position.
- **NW (null):** 500 random positions inside the night's cycles (seed `20261213`), each with a random valid codeword (random 77-bit payload, CRC, encode).

### 1.3 Instrument checks (first; V0 is the only stop, V1–V3 are reported)

| row | predicate | bar's source (HK-038) |
|---|---|---|
| **V0** export fidelity | `ft8_ldpc_decode_llrs` on `ft8_extract_llrs_at`'s vector at CW's published position returns lean's published payload in **≥ 95 %** of CW | If the export is not lean's tier-A metric, nothing below describes lean. 95 % leaves room for tier-B-only and AP-only decodes in CW; QA reports that split. |
| **V1** separation | CW P95(E) < NW P5(E) | Classic B-V1 (14 < 67) |
| **V2** CW clean | CW median E ≤ 2 | Classic CW median 0 |
| **V3** NW is noise | NW median E ≥ 60 | Classic B-V3 bar 60 (reading 74) |

If V0 fails, the study cannot run without an export of lean's own LLRs (a `native/` change): **stop, report, Architect rules**.

### 1.4 Measures per row

Compute these at the probe position **and** at the best of the 25 lattice points within ±2 steps in frequency and time. **Score at the best point** (as classic), and report both. The 2026-11-29 TB-START result says tier B's decode depends sharply on the start frequency, so the gap between the two is itself a reading.

- **E:** the number of hard-bit errors against the codeword, from `ft8_extract_llrs_at`. Also **E_coh**, the same count from `ft8_coherent_llr_at`. Report both; classes use E.
- For rows with **E ≥ 10** only (as classic):
  - **B (burst):** map each wrong bit to its data symbol (58 data symbols, sync excluded, in transmit order). B is the largest fraction of the row's errors that falls inside any window of 15 consecutive data symbols.
  - **B_null:** for that row, 2,000 draws of E wrong bits placed uniformly over the 174 bits (seed `20261214` + row index), each giving a B. Record the P95.
  - **C (confident-wrong share):** the fraction of wrong bits whose |LLR| exceeds the median |LLR| of that row's correct bits.
  - **Edge share:** errors in the first and last 10 data symbols. Reported only, as classic.
- **Rescue count (reported, no bar):** CRC-valid results of `ft8_ldpc_decode_llrs` on (a) the magnitude vector and (b) the coherent vector at the best point, with production's own iteration and OSD settings (QA reads them from the code and names them).

### 1.5 Classes (exclusive, assigned in this order)

| class | predicate |
|---|---|
| **NOSIGNAL** | E ≥ NW P5(E) |
| **NEAR** | E ≤ CW P95(E) |
| **BURST** | E ≥ 10 and B > that row's B_null P95 |
| **SPREAD-CONFIDENT** | E ≥ 10, not BURST, and C ≥ NW P25(C) |
| **SPREAD-FAINT** | everything left |

If a row's E is below 10 but above CW P95, it lands in SPREAD-FAINT; count it separately as well.

### 1.6 How the Architect will read it (on **G5**, the isolated rows, where the original audio is the audio the decoder failed on; plain shares, no intervals)

| reading | predicate on G5 | what it points at |
|---|---|---|
| **R-FADE** | BURST ≥ 50 % | Time-limited fades. No cheap metric lever. The Architect's default ruling would be "#347: nothing cheap". |
| **R-METRIC** | SPREAD-FAINT ≥ 50 % | A weak bit metric. The next step is a desk comparison of E vs E_coh and the rescue counts, then a spec. |
| **R-INTERF** | SPREAD-CONFIDENT ≥ 30 % | Wrong-tone energy (interference) at an isolated row. Look at what sits in band. |
| **R-NEAR** | NEAR ≥ 10 % | Good bits, but BP/OSD failed. A desk read of the decode step's settings (classic's 10 % line). |
| **MIXED** | none of the above | No lever named. Report and stop. |

- More than one reading can hold: report all.
- For G3/G4 and the whole population, report the same table **descriptively only**. On the original audio a crowded row still carries its neighbour, so its errors are not the errors the decoder met on the residual.
- Splits to report (counts per class): WSJT-X SNR bins (−10..−5, −5..0, 0..5, 5..10, > 10 dB); message form (two-call, CQ, compound `/`); DT bins as classic.

## 2. Part 2: XC-REACH (plan.md §0.5 angle 4)

### 2.1 Population

Night `20261205_2153`: the WSJT-X-only rows whose **exact normalised text we published 30 or 60 s earlier** (same parity). That is the 0.68 pp of plan.md §0.5. QA gives the count.

### 2.2 Classes (exclusive, in this order)

First, QA's (k) reads the cross-cycle prior's real rules from the code at `b9ac3af1`, and the report names each constant and FILE:LINE: what feeds it, its frequency and time window, its caps, and its budget.

| class | predicate |
|---|---|
| **X1 NOT-FED** | the earlier decode never entered the prior's feed (excluded kind or tier, feed cap, parity rule) |
| **X2 WINDOW** | it was fed, but WSJT-X's position this cycle lies outside the prior's search window around it (drift) |
| **X3 SKIPPED** | the XC stage did not run or was abandoned in that cycle (budget or deadline, from the cycle's stats) |
| **X4 TRIED-FAILED** | XC tried that entry at that position and got no accepted payload |
| **X5 TAKEN** | a different decode was published at that position, or the result was removed as a duplicate |
| **X6 OTHER** | everything left |

Report counts by class, split by WSJT-X SNR bin and by the time gap (30 or 60 s). Per class, give the frequency drift between the two cycles (median, P90).

### 2.3 Data and the one replay

- **Desk first:** X1 and X2 should follow from the logs on file plus the code. X3 to X5 need per-cycle XC detail.
- If the kept STRONG-MISS runs carry XC probe rows (`round = FTZ_XC_PROBE_ROUND`, `ftz_decoder.h:253`), use them.
- If they do not, **ONE replay** of only the cycles concerned (plus each one's previous cycle as a feed, plus the warm-up the 12-06 harness used), with probe on, at `b9ac3af1`. It must stay under 2 h (so no go is needed). **This is the spec's one replay.**

## 3. Output

- A report To: Architect, aggregates only, with a callsign scan of the outputs, in `qa/rr-study/`.
- Instrument checks first, then the class tables, then which §1.6 lines hold.
- State limits as classic §6.5 did: one night; hard bits before BP; original audio only for crowded rows; encoder exclusions by form.
- Score the predictions below in the report for the ledger.
- Estimate: Part 1 about 1–2 h including the port of the classic harness; Part 2 about 1 h desk (plus the replay, if needed).
- CPU: no exclusivity is needed (no timing is compared). **Run nothing while a live endurance run is on.**

## 3a. QA's (k) points, accepted 2026-12-12 (Architect)

- **k1:** CW is drawn (500, seed `20261212`) from the strong matched rows whose probe outcome is **A_OK in round 0**. The V0 bar stays 95 %.
  - Report the decode-path split of all strong matched rows beside it. In the kept probe P-OWS, tier-A round 0 is about 65 % of published CAND rows.
  - Reason: V0 as first written would have measured the mix of decode paths, not the export's fidelity. It would also have widened CW P95 (the NEAR line) and V2.
- **k2:** CW uses the exact freq/time of its probe CAND row, as TW does. Published positions are rounded to 1 Hz / 0.1 s, against a 3.125 Hz / 0.08 s lattice.
- **Settings:** V0 and the rescue counts use lean tier A's own settings, **BP 50 iterations, no OSD** (`max_iters 50`, `osd_depth -1`; `ftx_decode_candidate_tier_a`, decode.c, per QA). §1.4's "production's own settings" means these.
- **Part 2:** P-OWS has no round-4 (XC) rows, so X3–X5 use §2.3's one replay.
- **k3 (Part 2):** the live priors are same parity at ages 2/4/6 cycles = 30/60/90 s (`src/OpenWSFZ.Ft8/CrossCyclePriorStore.cs:66`, `LiveAges`). The previous cycle feeds only the shadow null, which is off.
  - So §2.3's "previous cycle" feed was wrong. The one replay is instead **the whole night in order** with `ICrossCyclePriorProbe` attached (managed, no `src/` change), about 40 min, checked row-identical against R-OWS.
  - §2.1's population adds **90 s** as its own column, beside 30 and 60 s.

## 3b. Ruling on V0's stop, 2026-12-12 10:43Z (`date -u`, Architect)

**V0 fired** (260/463 = 56 %) and the stop was honoured.
- **Cause (QA):** lean runs its waterfall at time_osr 4 / freq_osr 4: a 1.5625 Hz / 0.04 s lattice (`Ft8Decoder.cs:245, :248` on `main` `86dd31af`). `ft8_extract_llrs_at` is fixed at 2×2, so it is not lean's metric.
- This also corrects k2's lattice figures. Audio scaling was tested and ruled out.

**Ruled:**
1. **Instrument ADOPTED** for E, V0 and the magnitude rescue counts:
   - the shipped DLL's test export `ftz_test_waterfall(4, 4, 3840)` (`native/ftz_decoder/ftz_decoder.h:307`; no native change) on `NormalisePcm(0.20)` audio;
   - decode.c's `ft8_extract_symbol` ported to the harness;
   - `ft8_ldpc_decode_llrs` (50 iterations, no OSD).
   - On CW only (no target row read) it gives **V0 = 460/463 = 99.35 %**, with median E at the probe point = 0 and P95 = 18. That is the fidelity V0 asks for, so the port is validated by V0 itself.
   - Rerun CW, NW and TW from scratch on it.
2. **Best of 25 points on lean's lattice** (±2 steps = ±3.125 Hz / ±0.08 s), the literal wording. The best-of-N selection lowers E alike in every group (CW, NW, TW), so the classes and readings stay comparable. NW's P5 is the NOSIGNAL line and is measured with the same N.
3. **E_coh:** `ft8_coherent_llr_at` cannot take lean's positions (it snaps to 2×2). Report it as its own best of 25 on that lattice, **descriptive only, with that limit stated**. It is not used in any class. **Ledger BP6 is VOID** (the instrument cannot measure it as specified).
4. **Disclosure accepted:** the stopped run's TW E figures came from the wrong instrument, were never classed and are not used.

## 4. Predictions (blind; ledger section "BIT-PROFILE / XC-REACH")

| # | prediction | P | class |
|---|---|---:|:---:|
| BP1 | V0–V3 all hold | 0.70 | C |
| BP2 | NOSIGNAL < 10 % of scored G5 | 0.80 | C |
| BP3 | BURST is the largest class in G5 | 0.50 | C |
| BP4 | R-METRIC holds on G5 | 0.25 | C |
| BP5 | R-NEAR holds on G5 | 0.20 | C |
| BP6 | E_coh's median is lower than E's on scored TW | 0.60 | C |
| XR1 | X2 WINDOW is the largest XC-REACH class | 0.40 | C |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
