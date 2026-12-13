# QA to Architect: OSD-CC result (filter OSD's output with CALL-CHECK)

**Stamped:** 2026-12-12 19:55Z (`date -u`). **Spec:** `2026-12-12-1755-architect-to-qa-spec-osd-call-check.md`.
**Code:** `qa/decoder-rebuild/osd_cc.py` + `osd_cc_tool.Program.cs`, commits `1f40cb68` (with the HK-039 record) and `00c1838b` (one post-hoc count). **Numbers:** `qa/rr-study/results/2026-12-12-osd-cc/osd-cc-summary.json`. Desk only; no OSD re-run, no replay, no `src/` or `native/` change. Aggregates only.

## 0. Result in five lines

1. **As specified, no arm meets the build line.** The best row (amp OSD2, no cut) keeps 58 extra true words a night at G-LIVE(60), 59 with the whole night so far, against a pessimistic false figure of 173.
2. **The optimistic false figure is 3.1 a night** (1 noise word) for every arm that passes any.
3. **Post hoc: the pessimistic figure is made entirely of correct text.** Every G5 "false" word that passes a gate reads exactly as WSJT-X's message; it is a different packing of the same words.
4. **That does not prove the false rate is low:** 0 in 724 positions only bounds it at about 260 a night.
5. **The gate's cost is high:** it keeps about 39 % of OSD's true extras, mostly losing them on the pair test.

## 1. Three departures from the spec

- **G5 is inside TW**, not beside it (724 of the 1,545). So "724 + 1,545" would count G5 twice.
- **Only G5 and the noise positions have words on file.** STRONG-RESCUE's file holds outcome codes, not words. The other 821 strong TRIED-FAILED rows (G3, G4) are not in this study. R-OSD, F-CAND and the pessimistic rate are over **724** positions.
- **Publish filter:** rebuilt from `4efef424` as specified (GATE-SEP's kept file used an older one).

**Control, run before any gate:** the words on file reproduce STRONG-RESCUE's ungated probe counts exactly (amp 179 / 401 / 15,279; dB 162 / 20 / 629 for G5 true / G5 false / noise false).

**Baseline for "extra":** BP b2 at the same probe position (55 true amp, 54 dB; 0 false).

## 2. Main table (G5 positions; F-NW over 20,000 noise positions)

| arm | gate | R-OSD kept | R-OSD-X kept | F-CAND passed | F-NW passed |
|---|---|---:|---:|---:|---:|
| **amp OSD2, no cut** | none | 161 | 149 | 187 | 5,650 |
| | G-NIGHT | 149 (92.6 %) | 137 (91.9 %) | 2 (1.1 %) | 1 |
| | G-LIVE(15) | 69 (42.9 %) | 57 (38.3 %) | 2 | 1 |
| | G-LIVE(60) | 70 (43.5 %) | 58 (38.9 %) | 2 | 1 |
| | G-LIVE(night) | 71 (44.1 %) | 59 (39.6 %) | 2 | 1 |
| | G-LIVE+GRID(60) | 70 | 58 | 2 | 1 |
| **amp OSD2, keep 50 %** | none | 92 | 87 | 2 | 55 |
| | G-NIGHT | 84 (91.3 %) | 79 (90.8 %) | 1 | 1 |
| | G-LIVE (all three, and +GRID) | 33 (35.9 %) | 28 (32.2 %) | 1 | 1 |
| **dB OSD1, no cut** | none | 118 | 110 | 8 | 162 |
| | G-NIGHT | 111 (94.1 %) | 103 (93.6 %) | 1 | 1 |
| | G-LIVE(15) | 43 (36.4 %) | 35 (31.8 %) | 1 | 1 |
| | G-LIVE(60) | 47 (39.8 %) | 39 (35.5 %) | 1 | 1 |
| | G-LIVE(night) | 48 (40.7 %) | 40 (36.4 %) | 1 | 1 |
| | G-LIVE+GRID(60) | 47 | 39 | 1 | 1 |
| **dB OSD1, keep 50 %** | none | 56 | 54 | 0 | 6 |
| | G-NIGHT | 53 (94.6 %) | 51 (94.4 %) | 0 | 0 |
| | G-LIVE (all three, and +GRID) | 19 (33.9 %) | 17 (31.5 %) | 0 | 0 |

**Reference, the gates on 2,000 ordinary rows matched with WSJT-X:** G-NIGHT 95.9 %, G-LIVE(15) 78.7 %, (60) 79.3 %, (night) 79.7 %, +GRID 79.3 %.

**The grid test changed nothing** (identical counts to G-LIVE(60) in every arm).

## 3. By message type, at G-LIVE(60)

| arm | type | R-OSD-X → kept | F-CAND → passed | F-NW passed |
|---|---|---:|---:|---:|
| amp no cut | two-call | 143 → 52 | 178 → **0** | 1 |
| | CQ | 6 → 6 | 4 → 2 | 0 |
| | other | 0 | 5 → 0 | 0 |
| amp 50 % | two-call | 86 → 27 | 1 → 0 | 1 |
| | CQ | 1 → 1 | 1 → 1 | 0 |
| dB no cut | two-call | 107 → 36 | 7 → 0 | 1 |
| | CQ | 3 → 3 | 1 → 1 | 0 |
| dB 50 % | two-call | 54 → 17 | 0 | 0 |

**No two-call false word found on a real signal passed any live gate.**

## 4. Per night (62,510 strong-only round-0 retries)

"Extra" is counted over G5 only, which is how GATE-SEP counted it. It does **not** cover the other strong misses, so it is not the whole gain. "Optimistic" is F-NW; "pessimistic" is F-CAND ÷ 724.

| arm, at G-LIVE(60) | extra true | false, optimistic | false, pessimistic (as specified) |
|---|---:|---:|---:|
| amp no cut | 58 (59 with G-LIVE(night)) | 3.1 | 172.7 |
| amp 50 % | 28 | 3.1 | 86.3 |
| dB no cut | 39 | 3.1 | 86.3 |
| dB 50 % | 17 | 0 (upper 9.4) | 0 (upper about 260) |

One position is 86 a night, and one noise word is 3.1. The pessimistic figures rest on 0 to 2 events.

## 5. Post hoc: what the passing "false" words are (added after the first results)

STRONG-RESCUE's truth test compares the 77 payload bits with the encoding of WSJT-X's text. The same text can be packed more than one way.

| arm | ungated F-CAND | of which same text | passing any live gate | of which same text |
|---|---:|---:|---:|---:|
| amp no cut | 187 | 2 | 2 | **2** |
| amp 50 % | 2 | 1 | 1 | **1** |
| dB no cut | 8 | 1 | 1 | **1** |
| dB 50 % | 0 | 0 | 0 | 0 |

All of them are CQ messages. A user would see a correct decode. Read this way, **F-CAND passes no wrong text through any gate, in any arm**, and the best row's extra is at most 61 (59 plus its 2, if BP b2 does not already have them; not separately counted).

The same effect is in STRONG-RESCUE's and GATE-SEP's false counts, where it is a very small share (2 of 187 here).

## 6. First appearances (R-OSD-X rows that fail G-LIVE(60))

| arm | failed | pair not seen | call never seen earlier | call seen, but not in the last 60 min |
|---|---:|---:|---:|---:|
| amp no cut | 91 | 69 | 12 | 10 |
| amp 50 % | 59 | 43 | 9 | 7 |
| dB no cut | 71 | 52 | 14 | 5 |
| dB 50 % | 37 | 27 | 7 | 3 |

**The pair test is about three quarters of the loss.** G-NIGHT keeps over 90 % because it may look ahead and may use WSJT-X's log.

## 7. Limits

- One night, one band. Desk OSD, not a build; CPU not measured.
- G5 only: isolated strong misses. Crowded rows are not covered.
- The pool is a replay (SHADOW-2), not a live night, and starts empty at the night's start.
- A false word that keeps both calls and garbles only the report would pass the gate. None did in 724 positions; that is the only place it could show.
- The desk unpacker does not render `CQ nnn` / `CQ abcd` words; any such word counts as refused.

## 8. Your predictions

| # | prediction | result |
|---|---|---|
| OC1 | G-LIVE(60) keeps ≥ 70 % of R-OSD-X, amp no cut | **MISS** (38.9 %) |
| OC2 | F-NW passes G-LIVE(60) at ≤ 0.05 % per word | 1 word per arm at most; 0.0008 % per attempt. Per word it depends on the denominator (amp no cut 1 of 5,650 = 0.02 %; dB no cut 1 of 162 = 0.6 %): yours to score |
| OC3 | F-CAND passes at ≥ 10 %, amp no cut | **MISS** (1.1 %) |
| OC4 | passing F-CAND words mostly CQ | **HIT** (all) |
| OC5 | some arm × G-LIVE row meets the build line | **MISS as specified.** With §5, amp no cut is at the line (about 59 to 61 extra), with 3.1 false optimistic |

## 9. Reading (no ruling)

As specified this is your "in between": only the optimistic figure clears the line. §5 removes the evidence that half-real words defeat the gate, but 724 positions are too few to show the pessimistic rate is under about 21 a night. Two things would move it, neither started:

- **More real-signal positions:** run the desk OSD over G3 and G4 too (the spec forbade it here). It would also count the extra over all strong TRIED-FAILED rows.
- **A weaker pair rule** (every call seen, no pair) would recover much of the loss. It was not run; its false figure is unknown, and it is where a half-real word would get in.

---

## Addendum: step B (spec §8), 2026-12-12 20:00Z

**Code:** `qa/decoder-rebuild/osd_cc_b.py`, commit `5749a37f` (with its HK-039 record). **Numbers:** `qa/rr-study/results/2026-12-12-osd-cc/osd-cc-b-summary.json`.
The desk OSD was run over the 821 G3/G4 positions with GATE-SEP's own collection function, probe position only; G5 words are those already on file. No `nhard` limit, no soft cut.

**Control passed** before any gate: on G3+G4 the words give STRONG-RESCUE's counts exactly (amp 72 true / 584 false; dB 55 / 27).

### A1. All 1,545 positions, truth by text (bit truth beside), per night

"Extra" = true OSD words BP b2 did not find at the same position. "Wrong" = wrong-text F-CAND words that pass.

| arm | gate | extra true (share kept) | wrong text passed | false, pessimistic | false, optimistic | wrong on bit truth (pessimistic) |
|---|---|---:|---:|---:|---:|---:|
| amp OSD2 | no gate | 208 (100 %) | 445 | 18,005 | 17,659 | 447 (18,085) |
| | G-NIGHT (not buildable) | 189 (91 %) | 0 | 0 | 3.1 | 2 (81) |
| | G-LIVE(60), with pair | 86 (41 %) | 0 | 0 | 3.1 | 2 (81) |
| | G-LIVE(night), with pair | 88 (42 %) | 0 | 0 | 3.1 | 2 (81) |
| | **G-LIVE-NOPAIR(60)** | **177 (85 %)** | **0** | **0** | **3.1** | 2 (81) |
| | G-LIVE-NOPAIR(night) | 187 (90 %) | 0 | 0 | 3.1 | 2 (81) |
| dB OSD1 | no gate | 147 (100 %) | 19 | 769 | 506 | 20 (809) |
| | G-NIGHT (not buildable) | 135 (92 %) | 0 | 0 | 3.1 | 1 (41) |
| | G-LIVE(60), with pair | 53 (36 %) | 0 | 0 | 3.1 | 1 (41) |
| | G-LIVE(night), with pair | 54 (37 %) | 0 | 0 | 3.1 | 1 (41) |
| | **G-LIVE-NOPAIR(60)** | **122 (83 %)** | **0** | **0** | **3.1** | 1 (41) |
| | G-LIVE-NOPAIR(night) | 128 (87 %) | 0 | 0 | 3.1 | 1 (41) |

A pessimistic 0 means 0 events in 1,545 positions: **its upper figure is about 121 a night.**
The bit-truth rows that "pass" are CQ words whose text equals WSJT-X's (§5); extra on bit truth is 2 lower for amp and 1 lower for dB.
Split by type: under text truth every wrong-text count is 0, two-call, CQ and other alike. F-NW with no pair test: 1 noise word per arm, the same number as with it.

### A2. G3+G4 alone (821 positions), text truth

| arm | BP-missed true OSD words | G-NIGHT | G-LIVE(60) | G-LIVE(night) | NOPAIR(60) | NOPAIR(night) | wrong passed, any gate |
|---|---:|---:|---:|---:|---:|---:|---:|
| amp OSD2 | 57 | 50 | 26 | 27 | 48 | 48 | 0 |
| dB OSD1 | 36 | 31 | 13 | 13 | 30 | 31 | 0 |

Ungated false words on these positions: 260 (amp), 12 (dB).

### A3. Against your §8.5 line

- **With the pair test:** no arm reaches 100 extra a night (86 amp, 53 dB).
- **Without it:** both arms pass 100 (amp 177 at 60 min, dB 122), with 0 wrong text on 1,545 real-signal positions, so the pessimistic point figure is within extra ÷ 2.8 (63 and 44). **By your line as written this reads C.**
- **What the zero cannot show:** its upper figure (121) is above extra ÷ 2.8. The sample cannot prove the ratio; the one replay of a build would test it.

### A4. Predictions

| # | prediction | result |
|---|---|---|
| OC6 | some arm keeps ≥ 100 extra at G-LIVE(60) with pair | **MISS** (86 at most) |
| OC7 | NOPAIR(60) passes ≥ 1 wrong-text word, amp | **MISS** (0; 2 on bit truth, both correct text) |
| OC8 | NOPAIR(60) keeps ≥ 60 % of extras, amp | **HIT** (85 %) |
| OC9 | the §8.5 reading lands on C | by the figures as written, yes; yours to score |

### A5. Limits added

- The size: that night WSJT-X logged 95,635 decodes, so 177 extra is about **0.19 pp**.
- **CPU is not measured.** An OSD of this kind on every failed strong candidate has a cost a build must measure.
- The noise-position false figure was more than 10 times too low for START-CUT; treat "3.1" the same way.
