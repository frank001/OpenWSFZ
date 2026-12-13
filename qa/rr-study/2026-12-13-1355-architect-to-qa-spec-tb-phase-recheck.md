# Architect to QA: TB-RECHECK, re-pricing TB-START's second phase and FG-LOSS's neighbour retry on today's decoder, judged by CALL-CHECK (dossier §11 #3, #362 b)

**Stamped:** 2026-12-13 13:55Z (`date -u` 13:55:05Z, when drafting began). **To: QA.**
- **Desk work** on files already kept, plus offline native calls. **No `src/` or `native/` change, no build, no replay.**
- Branch `arch/fg-tb-recheck` (off `main` `b2695cf3`, docs only).

**The Captain, 2026-12-13:** *"next will be #3"*, then *"spec decoder item §11 #3"*.

🔴 **NFR-021 / HK-037:** aggregates only. Message text stays inside the reading function. Per-message working files go under `D:\Projects\claude\_qa-scratch\tb-recheck\` and are kept.
🔴 **HK-039:** a review record for the harness before it runs.
🟢 **Under 2 h** (estimate below), so no separate go is needed for the length. The Captain says when it runs.
🛑 **"Never re-read a closed gate with a better metric" (prohibitions file):** TB-START §5c and FG-LOSS §5b are **not** re-read. Their rulings stand as written. This is a **new measurement with its own pre-registered line (§7)**, written before any data.

## 0. Why this is not the re-read the board first described (HK-018: what is on disk)

The board's note said to re-read the November rows with CALL-CHECK. I checked what those rows hold before writing this:

- **TB-START §5b's rows (`_qa-scratch\tb-start\tb_start_p2_rows.json`) keep only a class per output** (W / L / O, `tb_start_p2.py:65-72, :91`). The 27 "unknown text" outputs at +0.05 Hz (19 at non-targets, 8 at targets) have **no text on disk**, so CALL-CHECK cannot read them as they stand.
- They could be regenerated: the run is deterministic and took 145 s. But **re-judging 27 rows from November's slices (three old nights, build `fgF`) would price the idea in an era that no longer exists.** Since then the decoder gained T1-ROUND0, START-CUT and OSD-RESCUE. Each of them takes some of the same near-threshold signals, so the old 49 rescues are partly taken already.
- **A better instrument is on disk.** BIT-METRICS (`qa/rr-study/bit-metrics/`, run 2026-12-13) ran on **every** cycle of the live night `20261212_2351` (v1.19, START-CUT + OSD-RESCUE ON):
  - `_qa-scratch\bit-metrics\probe.jsonl` holds every candidate of all 2,439 cycles from the **shipped** library (`75c07885…`, `FTZ_FLAG_PROBE`): round, f, t, outcome, tier-A/B codes, score;
  - **P-OWS** (round-0 candidates where tier A failed and tier B ran with no CRC-valid output; BIT-METRICS §5a K2) is **exactly TB-START §5b's population** ("kept round-0 candidate, tier B failed"), at 213,110 positions a night;
  - the harness already calls native tier B at any (f, t) (`ft8_coherent_fallback_sets_at`, reference library `0ef023d5…`, **the same pin as TB-START §5b's `fgF` binary**). It also already has the F1b gate, `IsPlausibleMessage`, the K1 "NEW only" rule against the live published set, a noise leg, and CALL-CHECK.
- **So:** re-price both ideas on today's decoder, a whole night, unselected, with CALL-CHECK as the judge of rows WSJT-X does not list. This answers #362 (b)'s question ("was a rejected option rejected on rows that were actually real?") in the era where a build would live.

**FG-LOSS's own 5 FALSE_T (on the 46 selected cases) are not re-checked.** P46 was selected ("`xn` decoded it, `fgF` did not"). TB-START §5a showed that selection is a draw from the grid-phase lottery, so a false count on it says nothing about a build. The FG arm below measures the neighbour retry unselected instead.

**#362 (b)'s other items need no work:** T1-ROUND0 shipped ON (its +153 no-trace rows no longer gate anything), and the classic decoder was removed in v1.3.

## 1. Arms (each is "what a build would do")

On every P-OWS position (f0, t0) of the night, with t0 unchanged:

| arm | predicate | calls per position | source |
|---|---|---:|---|
| **P2** | tier B once more at **f0 + 0.05 Hz** | 1 | TB-START §5b, its pre-stated predicate (half the 0.1 Hz grid period) |
| **FG** | tier B at **f0 − 1.5625 Hz**, then at **f0 + 1.5625 Hz** only if the first gave nothing that passes the F1b gate | 1–2 | FG-LOSS §5b (B), the frequency-only variant (the time shifts rescued nothing) |
| **C0** (control) | tier B again at **f0 + 0.00 Hz** | 1 | §3 C1 |

No other offsets. TB-START §5b's +0.03 / +0.07 Hz and the 3-phase union were post hoc there and are not arms here.

## 2. What counts (BIT-METRICS's definitions, reused verbatim where named)

Each CRC-valid output of a call passes, in order: the **F1b gate** (`F1b ≤ T1`, as `ftz_tier_b_item`; BIT-METRICS §(d), Python check K4), then **`IsPlausibleMessage`**. Only outputs that pass both count. Then, once per **(cycle, message)** across positions and calls, with hashed calls normalised:

- **OLD:** already in our published set for that cycle (live `ALL.TXT` ∪ the probe call's own results; BIT-METRICS §5a K1). No gain: lean's DUP rule drops it. Counted only.
- **NEW-W:** NEW, and equal to a WSJT-X message of that cycle within ±10 Hz (BIT-METRICS (a)).
- **NEW-NW:** NEW, and not in WSJT-X's log for that cycle. Judged by **CALL-CHECK** as in `2026-12-12-1535` §1a + §2a (harness `call_check.py`, `44f287cb`): every callsign seen in another decode that night (T-SEEN), both calls together for two-call messages (T-PAIR); **T-GRID** beside it for rows with a grid. Cross-cycle rows are kept out of the "seen" pool, as there.
  - **NEW-NW-pass** and **NEW-NW-fail**, as counts.
  - **The 1628 limit applies and is stated in the report:** a half-real word that keeps both calls but carries a wrong report passes. Report separately the NEW-NW rows whose position lies within ±10 Hz / ±0.16 s of a WSJT-X decode with **different** text, because that is where a half-real word would sit (TB-START §5b's 8 "other text at a target" were this kind).

**Per arm:**
- **G (gain a night)** = NEW-W + NEW-NW-pass.
- **F (false a night)** = NEW-NW-fail.
- **G in pp** of the night's WSJT-X decodes (QA states the denominator, from the same `ALL.TXT`).

## 3. Checks, before any arm is read (mechanical; any failure stops the run and goes to me)

- **C1, the reference is today's tier B:** C0 on all P-OWS positions gives a counted output (after F1b and filter) at **≤ 0.5 %** of positions. Today's shipped tier B failed at every one of them, so the reference library should fail too. **Where the 0.5 % comes from:** BIT-METRICS's own V0 (200 of 200 agreement between Python and the native references) and K4 (gate 200 of 200). Agreement on 200 cannot rule out a disagreement rate below about 1.5 % (3 / 200), so a rate above 0.5 % at 213,110 positions would be a real mismatch, not chance. If C1 fails, P2 and FG are not read.
- **C2, the K1 set is the live one:** the published set used for OLD is the live night's `ALL.TXT` for `20261212_2351` (plus probe results), as BIT-METRICS used. QA confirms the file and its row count.
- **C3, CALL-CHECK anchors on this night:** K-REAL = a seeded 2,000 of the night's rows matched by both programs (BIT-METRICS gave 96.2 % passing; reuse it if the same draw, otherwise re-draw and report). K-FALSE = the 1628 figure (0.01 %, random words), cited with its caution: it understates a half-real false decode.
- **C4, the noise leg is context only:** the arms' calls at BIT-METRICS's 20,000 noise positions are reported (point count and 3/n). **They are not the false-rate reading.** Noise positions understated START-CUT's false rate by more than 10× (dossier §8). F, measured directly at P-OWS, is the reading.

## 4. CPU

- **Per call:** median and P95 native CPU of `ft8_coherent_fallback_sets_at` per call, single process, on 500 P-OWS positions (BIT-METRICS measured 8.5 ms per attempted candidate; re-measure, do not copy).
- **Per cycle:** calls per cycle (P2: P-OWS a cycle, 87.4 in BIT-METRICS; FG: the measured 1–2 calls) × the per-call figure, as CPU-s a cycle.
- **As a share:** against the shipped decoder's CPU per cycle **on this night, measured the same way** (single process, same library, same cycles). **State the reference used.** BIT-METRICS gave a shipped median of 3.2 CPU-s a cycle in the probe run, and TB-START §5c priced against `fgF`'s CPU (about 17 CPU-s a cycle). These differ by about 5×, and that alone could move a "+5.8 %" to "+25 %". 🔴 **No share is read until its denominator is stated.**

## 5. Report (To: Architect, aggregates only, callsign scan on the prose)

1. C1–C4 results first.
2. One table per arm: calls, CRC-valid, after F1b, after filter; OLD, NEW-W, NEW-NW-pass, NEW-NW-fail; G, F, G in pp; the half-real subset of NEW-NW (§2).
3. NEW-W and NEW-NW-pass by WSJT-X SNR bin (the BIT-METRICS bins) where WSJT-X has one.
4. Overlap: messages G-counted by both P2 and FG.
5. CPU per §4, with the stated denominator.
6. Beside it, for the reader: TB-START §5c's November figures (49 rescued, 0.197 pp, 27 unknown, +5.8 %), labelled "different era and population, not comparable".
7. Wall time and the harness SHA.

## 6. Run size

P2 + C0: about 2 × 213,110 calls; FG: up to 2 × 213,110. At about 8.5 ms a call, about 1.2–1.5 h of single-core CPU in total, or **about 10 minutes on 14 workers**. Plus CALL-CHECK on the NEW-NW rows (expected tens) and the 500-call CPU leg. Well under 2 h.

## 7. Reading line (pre-registered now; frames the report and gates nothing; the Captain decides)

A **build spec** for an arm follows (default OFF, unit tests, one replay, as the minimal-test rule allows) only if **both** hold:

- **(i) Size: G ≥ 0.26 pp** of the night's WSJT-X decodes (about 120 a night).
  - **Source:** the same bar TB-START §5b used (K2-LLR-LAB §4 (i): the smallest change the rebuild had shipped). It is kept unchanged so the only new thing is the judge of rows WSJT-X does not list (CALL-CHECK, not "no trace = false").
- **(ii) Ratio: G : F ≥ 2.8 : 1.**
  - **Source:** the Captain's T1-ROUND0 standard (`2026-12-12-1535` §2a item 4, used again for OSD-CC). It replaces §5b's "false ≤ 0.1 × rescued", because that bar counted every no-trace row as false.

**CPU is reported for his decision and is not part of the line** (as in §5b). For his reading, the CPU precedents on file: OSD-RESCUE shipped at about +1.3 %; T1-ROUND0 at +1.3 %; cap 256 + threshold 7 (+42 a night at +36 %) and the leaner L1 (about 27 of 43 at about +7 %) were turned down on 2026-12-13.

**If neither arm meets the line,** §11 #3 closes and #362 (b) is answered: the options were rejected on cost and size, not on wrong false counts. **If one does,** it goes to the Captain with G, F and CPU, and he decides whether a build spec follows. **If both do,** both go to him with their overlap, and I recommend the one with the larger G per CPU-s.

**Limits stated now:** round 0 only (the residual audio of rounds ≥ 1 is not on disk), so G is a lower bound for a build that also retries in rounds ≥ 1. One night, one band (40 m), v1.19 era; never pooled with November's slices. The probe cycles carry no state from the cycle before (BIT-METRICS K2), so a message the cross-cycle prior would have found is NEW here; the K1 set (live `ALL.TXT`) removes those that were published live.

## 8. Predictions (blind; ledger "TB-RECHECK" at the ruling)

| # | prediction | P | class |
|---|---|---:|:---:|
| TR1 | C1 holds (C0 ≤ 0.5 %) | 0.85 | C |
| TR2 | P2 meets the §7 line | 0.20 | H |
| TR3 | FG's G is larger than P2's G | 0.60 | C |
| TR4 | NEW-NW-pass ≥ 80 % of NEW-NW, pooled over P2 and FG | 0.60 | C |
| TR5 | P2's per-cycle CPU is ≥ 10 % of the shipped decoder's, as §4 measures it | 0.55 | C |

Reasoning for TR2, so it can be scored honestly: November's 49 rescues were already below the size bar (0.197 pp), and today's OSD-RESCUE, START-CUT and T1-ROUND0 publish some of the same weak signals. CALL-CHECK can add the real NEW-NW rows, but November had only 27 unknowns all told. I expect G to fall, not rise. (My bias, from the ledger: HYPOTHESISED calls lean towards "there is a findable lever".)

## 9. Output

One report To: Architect in `qa/rr-study/`, aggregates under `qa/rr-study/results/2026-12-13-tb-recheck/`, harness under `qa/rr-study/bit-metrics/` or beside it. It rides in the next sprint PR. The dossier §11 #3 row is updated with the ruling (the writer of the ruling does it).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
