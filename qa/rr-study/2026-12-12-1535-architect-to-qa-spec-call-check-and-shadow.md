# Architect to QA: CALL-CHECK (are our unverified decodes real, judged without WSJT-X) and the SHADOW replay on today's decoder

**Stamped:** 2026-12-12 15:34Z (`date -u` 15:34:42Z, when drafting began). **To: QA.**
- Part 1 is desk work on files already kept. Part 2 is one replay.
- No change to `src/` or `native/`.

Branch `arch/bit-profile` (docs only). It rides in the same combined PR. **#347 stays OPEN until this is read.**

**The Captain, 2026-12-12:**
- *"I'm doubting. We are treating wsjt-x as an oracle, which it clearly isn't."*
- Then: *"yes, run CALL-CHECK. We changed the decoding with the retry check since 11-29, why skip the shadow replay?"*

He is right on the second point.
- The decoder has changed since the 11-29 shadow measurement: T1-ROUND0 has been ON since `b5e45a36`, #225 is in, and #328 too.
- T1-ROUND0's ungated tier-B rows **feed the cross-cycle prior** (batches 1 and 2 feed it, `Ft8Decoder.cs:656` per QA 1130 §2.2). So the prior's inputs differ from 11-29.

🔴 **NFR-021 / HK-037:** aggregates only. Callsign checks run inside the reading function. Per-message working files go under `D:\Projects\claude\_qa-scratch\bit-profile\` and are kept.
🔴 **HK-039:** a review record for each harness before it runs.
🟢 **Minimal-test rule:** counts only, no bars. The Captain decides.

## 1. CALL-CHECK (desk, about 30 min)

**The question:** how many of our no-trace decodes are real, judged **without** using WSJT-X as the oracle.

**Populations, night `20261205_2153`:**
- **U-SC:** the START-CUT replay's net +162 no-trace rows (ON arm). The code was dropped; its replay rows are kept.
- **U-XC:** the OFF arm's no-trace rows from the cross-cycle stage (batches 3+4; 5,165).
- **U-REST:** the OFF arm's other no-trace rows (batches 1+2; 2,123).
- **K-REAL (known real):** a seeded sample of 2,000 rows matched by both programs.
- **K-FALSE (known false):** the CRC-valid, non-matching words from GATE-SEP's 20,000 noise positions (kept in `_qa-scratch\bit-profile\gatesep-*`), unpacked as lean would unpack them.
  - **Excluded:** the words that matched a real signal in that cycle (QA 1145 §2).
  - **Refused by `IsPlausibleMessage`:** count them separately, because lean would not have published them.

**Two tests per row** (on each callsign field the message carries; hashed `<...>` fields count as "not testable"):
- **T-SHAPE:** the callsign passes lean's grammar and maps to a known region in the daemon's region store (`ICallsignRegionStore`, `Ft8Decoder.cs:95`).
- **T-SEEN:** the same callsign appears **in another decode that night**, by us or WSJT-X, within ±5 min.
  - The other decode is a different row; exclude the row itself and exact same-text duplicates in the same cycle.
  - Report it twice: at any frequency, and within ±100 Hz.

**Report:** per population, the share passing T-SHAPE, T-SEEN (both forms) and both.

**Estimate:** the **real share** of each U population, from the pass rate of both tests: (U − K-FALSE) / (K-REAL − K-FALSE).
- State it as an estimate. It rests on K-REAL and K-FALSE standing for real and false rows, and K-FALSE is noise positions, which today showed to be optimistic about false decodes.
- So also give the plain pass rates, so the Captain can see the spread.

**How I will read it:**
- **If U-SC's real share is high** (well above half), the START-CUT drop is revisited. The code is at `7ddbc2c5`, and its gain-to-false ratio is re-stated with this estimate.
- **If it looks like K-FALSE,** the drop stands on evidence that does not depend on WSJT-X.
- U-XC and U-REST are read the same way, for the record.

### 1a. Amendment, 2026-12-12 15:40Z (`date -u` 15:40:06Z), from the Captain's question

**The Captain asked:** *"why 'within 5 minutes' and 'within 100 Hz'? If the station is heard anywhere at any freq and/or offset it must be real, yes?"*

**Mostly yes.** A false decode from random bits carries a random 28-bit callsign. The chance that it hits one of the few thousand calls heard that night is negligible, so the windows only add noise. **Dropped.** The real weak points are two others, now handled:

1. **A false decode can be half real.** A CRC-valid wrong word found near a real signal keeps the bits that were received well. So one callsign can be right while the rest (the other call, the report) is garbage. Therefore:
   - **T-SEEN** (at any time, any frequency): **every** callsign field of the message must appear in another decode that night, by us or WSJT-X.
   - **T-PAIR** (new): for a two-call message, both calls appear **together** in another decode that night (a real QSO is heard more than once).
   - Report T-SHAPE, T-SEEN and T-PAIR, and use T-SEEN + T-PAIR for the estimate where the message has two calls.
2. **U-XC cannot be judged by T-SEEN or T-PAIR at all.** A cross-cycle row is by construction an exact copy of a text decoded 30–90 s earlier, so a phantom repeat passes every "seen" test.
   - **Report U-XC's pass rates for the record, marked "not discriminating by construction"**, and give no real-share estimate for it.
   - Its false side is what Part 2 (shadow) measures. The "true repeat of a false seed" case falls back on the seed's own row: CALL-CHECK on U-REST covers the seeds.

**One more limit to state:** K-FALSE is made of random words from noise positions, so it is **not** half real. It understates how often a real-candidate false decode passes T-SEEN. Report the estimate with that caution, and give the plain rates.

## 2. SHADOW replay (one replay, about 30 min)

- The whole night `20261205_2153` on our capture, in order, with **today's decoder** (`main` `86dd31af`: T1-ROUND0 ON by default; no START-CUT) and the night's settings, with **`crossCyclePriorShadow` ON** (`Ft8Decoder.cs:269-276`; shadow detections are counted and logged, never published).
- **Report:**
  - live templates tested, live detections, live published;
  - shadow templates tested and shadow detections;
  - the shadow-to-live detection ratio, beside 11-29's (shipped T_E: NB 829 / 4, NQ 483 / 2, about 0.5 %; `qa/rr-study/results/2026-11-29-ap-playback/ap-playback.md` §8);
  - the published rows identical to a shadow-off run of the same build, if one is on file (shadow must not change what is published).
- **Its limit, to state:** the shadow measures the detector accepting a template that is not on air. It does **not** catch a true repeat of a **false seed**: a false decode that entered the prior and was then "found again". Part 1's U-XC estimate covers that side.

## 2a. Ruling on Part 1 (CALL-CHECK), 2026-12-12 15:49Z (`date -u` 15:49:15Z, Architect)

**QA's result (harness `44f287cb`), share passing both T-SEEN and T-PAIR:**

| population | rate | estimated real share |
|---|---:|---:|
| K-REAL | 97.0 % | |
| K-FALSE | 0.01 % (n 116,915; 539,220 refused by plausibility) | |
| U-SC (ON-only no-trace, n 174) | 94.8 % | 0.98 |
| U-REST | 90.8 % | 0.94 |
| U-XC | 99.0 % | not discriminating |

**Ruled:**
1. **ACCEPTED, with QA's two choices:** XC rows are kept out of the "seen" pool, so a false seed cannot vouch for itself through its copy; and U-SC is the 174 ON-only rows.
2. **The START-CUT no-trace rows are real stations, paired as in real QSOs:** 94.8 % against 97.0 % for decodes both programs agree on, and 0.01 % for random false words.
   - **This reverses the 1508 reading, which treated "no trace in WSJT-X" as probably false.** The Captain's doubt was right: WSJT-X (AP off) is not an oracle.
   - **The same holds for lean's ordinary unverified rows** (U-REST 90.8 %).
3. **One risk remains:** a half-real word that keeps **both** calls but carries a wrong report or grid. It passes these tests and is not measured. QA's statement of the limit stands.
4. **START-CUT is revisited.** With about 98 % of its 174 no-trace rows real, its effect on the night is roughly **+232 matched and about +170 further real decodes that WSJT-X missed, against a handful of false**, at no CPU cost.
   - It clears the Captain's T1-ROUND0 standard (2.8 : 1) with room to spare.
   - **Recommended: reinstate START-CUT** (code `7ddbc2c5`, already reviewed and replayed) **with the default ON**, after one cheap guard on the remaining risk:
     - **T-GRID (desk, about 10 min, the same rows):** for U-SC and K-REAL rows that carry a grid, the share whose grid equals a grid the same callsign sent elsewhere that night.
     - If U-SC matches K-REAL's rate, the default goes ON. If it is clearly lower, the default stays OFF and the Captain decides.
   - The Captain decides.

## 3. Output

One report To: Architect, aggregates only, with a callsign scan, in `qa/rr-study/`. Part 1 first.

## 4. Predictions (blind; ledger "CALL-CHECK / SHADOW-2")

| # | prediction | P | class |
|---|---|---:|:---:|
| CC1 | U-SC's estimated real share is below 50 % | 0.55 | C |
| CC2 | U-XC's estimated real share is above U-REST's | 0.60 | C |
| CC3 | K-REAL passes both tests in ≥ 90 % of testable rows | 0.75 | C |
| SH1 | today's shadow-to-live ratio is within 0.25–1.0 % | 0.60 | C |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
