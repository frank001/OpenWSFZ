# Architect to QA: STRONG-RESCUE. Price every remaining fix for the strong misses on one set of data (#347)

**Stamped:** 2026-12-12 11:54Z (`date -u` 11:54:56Z, when drafting began). **To: QA.**
**Desk only, on data and tools already on file:** no change to `src/` or `native/`, and no replay. 🛑 If any part needs one, stop and report.

Branch `arch/bit-profile` (the #347 workstream; docs only). It rides in the same combined PR.

**The Captain, 2026-12-12:** *"It bothers me that these are strong decodes and the main deficit left to improve decoding. There must surely be something that we can do"*, then *"yes, spec STRONG-RESCUE for QA"*.

🔴 **NFR-021 / HK-037:** aggregates only. Message text stays inside the reading function. Working files go under `D:\Projects\claude\_qa-scratch\bit-profile\` and are KEPT.
🔴 **HK-039:** a review record for the harness before it runs.
🟢 **Minimal-test rule:** counts are reported, with no bars. The Captain decides from them. QA may raise (k) points first. **Today's lesson** (two instrument errors of mine): check every tool below against what it stands for before using it. §2 names the checks.

## 0. Why, and the evidence

- **The prize:** 2,314 reproducible decoder misses above −10 dB on night `20261205_2153` (about 2.4 pp of WSJT-X's 95,635). 1,712 are TRIED-FAILED.
- **Today's rulings:**
  - 1131: the damage is time-limited in 45 % of isolated (G5) misses, and more so for stronger signals;
  - 1137: the signal's own start is often missing;
  - 1145: a blind "zero the first n symbols and retry", **BP only**, recovers 54 of 724.
- **Not yet tried on lean, and the reason for this study:**
  1. **OSD.** Lean's tier A runs BP only. The code says so at `native/ft8_lib_build/patched/ft8/decode.c:817` ("no OSD (the lean engine has none in step 2a)"), and the function is `:825-855`. No OSD call exists in `native/ftz_decoder/ftz_decoder.c`. The reference WSJT-X runs **Deep, with AP off** (memory fact, 2026-10-18; ini `NDepth=3`, `FT8AP=false`). The old decoder had OSD, with a false-decode gate (corr/norm and `nhard`).
  2. **The scale of the bit metric.** Lean's LLRs are differences of **dB** values (waterfall cells are 0.5 dB steps; `ft8_extract_symbol`, as ported for BIT-PROFILE). On a dB scale, a symbol holding only noise keeps a weight comparable to a good symbol's. On an amplitude scale it falls far below. *This is a hypothesis*, and its shape (it should matter more for stronger signals) fits ruling 1131's rise with SNR.
  3. **A wider position search.** 107 of 724 G5 best points sat on the edge of the 25-point square (QA 1130 §1.5).
- **Tools on file:**
  - `ft8_ldpc_decode_llrs` (`src/OpenWSFZ.Ft8/Native/ft8_shim.h:1338`; implementation `decode.c:1008`) runs BP, then **OSD at a chosen depth**, then the same gate as the old decoder, which reads the runtime globals set by `ft8_set_decode_params(k, corr, nhard)` (`ft8_shim.h:1106`). OSD's input depends on `ft8_set_osd_sign_fix` (`:1114`, #215).
  - The ruled lean instrument (spec 1031 §3b): `ftz_test_waterfall(4, 4, 3840)` plus the ported `ft8_extract_symbol`.

## 1. Arms (every arm is a RETRY after today's tier A fails, so a row that decodes today is never touched)

Four factors:

| factor | levels |
|---|---|
| **M** metric | `dB` (today's), `amp` (the same max-difference rule on amplitudes, 10^(dB/20), then the same normalisation inside `ft8_ldpc_decode_llrs`) |
| **S** start | `none`, `b2` (1145's blind rule: also try with the first 4/8/12/16/20 data symbols' LLRs set to 0) |
| **D** decoder | `BP` (50 iterations), `OSD1`, `OSD2` (`osd_depth` 1 or 2, after BP fails) |
| **P** position | `probe` (headline), `25` (±2 lean steps), `81` (±4 steps). At 25 and 81 a decoder must **try each point and take the first CRC-valid result**, as a decoder would; never the point picked by E. |

- That makes 2 × 2 × 3 × 3 = **36 arms**.
- QA may drop the `81` level for the OSD arms if CPU makes it impractical. If so, say so.

**Gate settings (the old decoder's gate):** corr/norm 0.10. Report each OSD accept's `nhard`. Every OSD count is given at **`nhard` ≤ 24, ≤ 40 and ≤ 60** (the values used in the old decoder's eras; 24 is the station's configured value). No new threshold is invented here.

## 2. Instrument checks (first; V-SIGN and V-AMP stop the study if they fail)

| row | predicate | why |
|---|---|---|
| **V0** | the ruled instrument, `dB`, BP, probe: CW true ≥ 95 % | the same as 1031 §3b (it was 99.35 %): confirms the harness is unchanged |
| **V-SIGN** | `ft8_get_osd_sign_fix()` reads 1. **And** on CW, with 20 seeded random data symbols' LLRs zeroed and `max_iters = 1`: of the rows that end on the OSD path, ≥ 90 % give the true message | With the sign wrong, every OSD accept is a chance CRC hit (#215), so the true share would be near 0. This catches it. |
| **V-AMP** | `amp`, BP, probe: CW true ≥ 95 % | the amplitude implementation works on clean signals |

## 3. Populations and what to count

- **G5 (724)** and the scored TW (1,545; G3+G4 descriptive), exactly as in 1130. **CW (463).**
- **NW-LARGE:** **20,000** positions (seed `20261216`), each with a random valid codeword, at least **50 Hz away from every decode** (WSJT-X's or ours) in that cycle.
  - Any CRC-valid output is checked against the cycle's WSJT-X list and our decodes.
  - What matches is "real signal". Everything else is **false**.

**Per arm:**
- **(a) true:** CRC-valid, equal to WSJT-X's message. Given for G5, for all scored TW, and for G5 by SNR bin.
- **(b) false on NW-LARGE:** per attempt (attempts = positions × start variants × decoder passes actually run), at each `nhard` limit.
  - If the count is 0, also state **3 / attempts** as the plain upper figure.
- **(c) false on G5 and TW:** a CRC-valid output that is not WSJT-X's message.
- **(d) CPU:** median and P95 µs per attempt for BP, OSD1 and OSD2 on this PC (no other heavy job running).

**Live scale (one table):**
- From the kept probe P-OWS: the number of round-0 candidates per night that fail tier A.
- The same number restricted to candidates whose **sync score ≥ the 10th percentile of the G5 targets' scores** (the "strong-only" retry, which keeps about 90 % of the targets).
- For the best three arms by (a) at `nhard` ≤ 24:
  - attempts per night, all failed candidates and strong-only;
  - expected false per night = (b) × attempts;
  - added CPU-s per cycle = (d) × attempts / cycles.

## 4. Report

To: Architect, aggregates only, callsign scan, in `qa/rr-study/`:
1. Instrument checks.
2. The 36-arm table of (a) on G5, at `nhard` ≤ 24 (40 and 60 beside).
3. The live-scale table.
4. The best arm's breakdown by SNR, by 1130 class (BURST, SPREAD-FAINT, NOSIGNAL…), and by first-sync-block missing yes/no.
5. Limits: one night, one band; isolated rows only for the headline; no lean gates beyond the OSD gate; NW-LARGE bounds false decodes **per attempt** at this size only.

**Estimate:** about 2–3 h, mostly OSD CPU. It is desk work on this PC and holds neither the station nor the radio. **Run nothing while a live endurance run is on.**

## 5. How the Architect will read it (a guide, not a gate)

- **Worth a build:** if an arm recovers clearly more than 1145's 54 on G5 (say twice that or more), with expected false per night at `nhard` ≤ 24 at or below about 1 on the strong-only retry, and added CPU under about 5 % of a cycle. In that case I specify one decoder change (Developer, unit tests, one replay that measures live false decodes, true gains and CPU). The Captain decides.
- **Not worth a build:** if no arm clears that. Then #347 closes with evidence that the strong misses are not cheap to recover on lean, and the remaining difference to WSJT-X lies in how it extracts the signal (outside this study).
- **If `amp` alone moves the needle under BP:** that is a metric change for tier A itself, not a retry. It is specified separately, with its own CW check.

## 5a. QA's (k) points, answered 2026-12-12 (Architect)

- **(1) `amp`: accepted as fair.** It never hits the 8-bit ceiling (0 of 14.0 M cells). State the limits: a 2-symbol window, 0.5 dB steps.
- **(2) CPU:** BP 186 µs, OSD1 322 µs, OSD2 2.1 ms per attempt (1 thread; the sign fix reads 1). All 81-point arms are kept.
- **(3) Attempt order, confirmed:**
  - Points nearest the probe come first (squared distance in lean steps; ties by dt, then df, ascending), so probe ⊂ 25 ⊂ 81.
  - At each point the start variants run in the order none, 4, 8, 12, 16, 20.
  - Within an attempt, BP runs first and OSD only if BP fails.
- **(4) Correction:** filtering one run at `nhard` 60 is exact for a **single** attempt, but **not** for arms with several attempts (b2, 25, 81). At ≤ 24, a word OSD found at `nhard` 50 is rejected and the search **goes on** to the next attempt, which may succeed; the run at 60 would have stopped at the first.
  - **So record every attempt's outcome** (CRC-valid or not, the payload's match to the truth, `nhard`, corr/norm) without stopping.
  - Then derive each arm at each gate offline: the first attempt in the §(3) order that passes that gate.
  - This also gives every arm from one pass.
- **(5) Live scale: accepted.** Give round 0 **and** all rounds. A retry in a residual round would run on the residual audio. The counts are attempts only; no residual-round true or false rate is claimed.

## 5b. Ruling on V-SIGN's stop, 2026-12-12 11:59Z (`date -u` 11:59:39Z, Architect)

**V-SIGN fired: the vendored OSD is not an OSD. CONFIRMED by reading the code.**
- `osd_decode` (`native/ft8_lib_build/patched/ft8/decode.c:553`) sorts the bits most reliable first (`:555-567`). It then eliminates **H** taking pivots from column 0 upward (`:596-623`). That makes the **most** reliable 83 positions the dependent ones, and leaves the **least** reliable 91 as the "information" set it flips (`:625-636`).
- An OSD needs the reverse. QA's synthetic test shows the consequence: with K weak wrong bits, K ≤ 2 is solved and K ≥ 5 is never solved.
- **No product impact today:** lean never calls it. Tier A is BP only (`:817`), and CQ-AP passes `allow_osd = 0` (`:1351`). It is reached only from the test hooks `ft8_ldpc_decode_llrs` (`:1080`) and the CQ/QSO probe exports.
- **History, for the record:** the old decoder's OSD (shim 20260025 to its removal) therefore never searched the most reliable basis. #215 fixed only its sign. Every classic-era OSD finding (OSD-FA-A, the `nhard` calibration) describes **this** search, not an OSD. Do not carry those gate values over to a working OSD as if calibrated.

**Ruled:**
1. **APPROVED: QA writes a correct OSD as a desk tool**, under `qa/`, numpy, no `src/` or `native/` change.
   - Write it from the published method (Fossorier and Lin's ordered-statistics decoding). 🛑 **Not** from WSJT-X's source (GPL; licence policy). ft8_lib (MIT) and our own code may be read.
   - Order 0, 1 and 2 over the most reliable basis; CRC-14 acceptance; the old gate (corr/norm 0.10, `nhard` recorded) recomputed with the same arithmetic as `decode.c:1083-1100`.
2. **Its checks, before any arm:**
   - **V-OSD** (synthetic): true ≥ 95 % at K = 20 weak wrong bits, order 2;
   - **V-SIGN** as specified, on CW, with this tool.
3. **Then run the 36 arms with it.** The BP arms need no OSD and may run either way.
   - Report every OSD count at `nhard` ≤ 24 / 40 / 60 **and** with no `nhard` limit.
   - A working OSD is far stronger than the old one, so **NW-LARGE's false count is the number that matters**. The gate values are reported, not trusted.
4. **Issue: QA files one** ("vendored `osd_decode` pivots on the most reliable columns: not an OSD; test hooks only; any future OSD must not reuse it"). Link it from #347. No fix is requested: nothing in production calls it.

## 6. Predictions (blind; ledger section "STRONG-RESCUE"; HYPOTHESISED, so my bias toward "a findable fix" applies)

| # | prediction | P | class |
|---|---|---:|:---:|
| SR1 | the best arm at `nhard` ≤ 24 recovers ≥ 108 of 724 G5 (2 × 54) | 0.50 | H |
| SR2 | OSD2 adds ≥ 30 G5 over BP in the arm `dB` / `b2` / `probe` at `nhard` ≤ 24 | 0.50 | H |
| SR3 | `amp` beats `dB` under BP, `none`, `probe` | 0.50 | H |
| SR4 | NW-LARGE false = 0 at `nhard` ≤ 24 for every arm at `probe` | 0.55 | C |
| SR5 | `81` adds fewer than 10 G5 over `25` in the best arm | 0.60 | C |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
