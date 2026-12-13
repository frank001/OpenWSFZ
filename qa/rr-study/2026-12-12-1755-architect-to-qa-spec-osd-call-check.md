# Architect to QA: OSD-CC (filter OSD's output with CALL-CHECK), desk study

**Stamped:** 2026-12-12 17:55Z (`date -u` 17:55:25Z, when drafting began). **To: QA.**
**The Captain, 2026-12-12:** *"spec Filter OSD's output with CALL-CHECK (#362) and let qa run it."*
This is option #1 of `docs/programme-dossier.md` §11 Tier 1, and part (c) of #362.

- **Desk only**, on files already kept. **No change to `src/` or `native/`, nothing built, no replay.** About 1 to 1.5 h. That is under 2 h, so no further go is needed: his word above is the go.
- Branch `arch/osd-call-check` (docs only), off `main` `4efef424`. It rides QA's next sprint PR.
- 🔴 **NFR-021 / HK-037:** aggregates only. Every callsign comparison runs inside the function that reads the per-word files. New per-message working files go under `D:\Projects\claude\_qa-scratch\osd-cc\` and are **kept**.
- 🔴 **HK-039:** a review record for the harness before it runs.
- 🟢 **Minimal-test rule:** counts, no pass/fail bars. §5 says how I will read them; the Captain decides.
- 🔴 **Dossier rule (2026-12-12):** the ruling on this updates the dossier's §11 Tier 1 and §8 in the same branch. That is my job at ruling time, not QA's.

## 1. The question

GATE-SEP showed that a correct desk OSD finds up to 2.8× more of the strong misses, but no discriminator tested so far keeps its false output usable: the nearest cut gave about 347 false a night (`qa/rr-study/2026-12-12-1306-architect-ruling-gate-sep.md` §1.2). CALL-CHECK passed 97.0 % of known-real words and 0.01 % of known-false ones (`qa/rr-study/2026-12-12-1535-architect-to-qa-spec-call-check-and-shadow.md` §2a).

**Does a CALL-CHECK gate, in the form a live decoder could actually run, keep most of OSD's true extra words and reject its false ones, including the false words found on real signals?**

Three things the 1535 result does **not** answer, and this study must:

1. **Causality.** CALL-CHECK as run looked at the whole night, before and after the row, and used WSJT-X's log as well as ours. A live gate sees only **our own published rows from earlier cycles**. A station's first appearance can never pass.
2. **Half-real false words.** The 0.01 % came from noise positions, where a false word is random. Today's START-CUT lesson: false rates from noise positions were more than 10× optimistic (ledger, START-CUT lesson). An OSD word found **on a real signal** keeps the bits received well, so it may keep one or both real callsigns and pass a "seen" test.
3. **One-call messages.** A `CQ` word has no pair to test, so half-real CQ words are the likely leak.

## 2. Populations (night `20261205_2153`, the same as STRONG-RESCUE and GATE-SEP)

All from the kept STRONG-RESCUE and GATE-SEP per-word files (`_qa-scratch\bit-profile\rescue-rows.jsonl`, `gatesep-words.jsonl`, `gatesep-texts.tsv`, `gatesep-plausible.tsv`). Every word goes through lean's publish filter (`IsPlausibleMessage`, `Ft8Decoder.cs:1284` at `4efef424`, with the night's grammar, as in GATE-SEP §3); count the refused separately. Hashed `<...>` fields: "not testable". **A word with any untestable callsign field fails the gate** (conservative), counted separately.

| name | what | known as |
|---|---|---|
| **R-OSD** | OSD words on the G5 (724) and scored TW (1,545) positions that **equal WSJT-X's message there** | real |
| **R-OSD-X** | the subset of R-OSD that BP b2 did not find at the same position (OSD's extra, as in GATE-SEP's "OSD-extra") | real; this is what a build would add |
| **F-CAND** | OSD words on the same G5 and TW positions that are CRC-valid, **not** WSJT-X's message there, and not another real signal (STRONG-RESCUE's `g5_false` + `tw_false`; the `real_other` rows are excluded and counted) | false, **on a real signal**: the new and decisive population |
| **F-NW** | the false words at GATE-SEP's 20,000 noise positions (= 1535's K-FALSE source) | false, random |

**Arms** (from STRONG-RESCUE's table, `nhard` no limit, probe position): **amp OSD2 b2** (most true words: G5 true 179, G5 false 401, TW false 985) and **dB OSD1 b2** (G5 true 162, G5 false 20, TW false 47). Each one twice: with no soft-distance cut, and at GATE-SEP's keep-50 % cut. That makes four arm rows. If a word set for an arm is not on file in the kept files, say so and drop that arm. **Do not re-run the desk OSD.**

## 3. The gates

The **seen pool** is our own published rows for the night, from the newest replay of the current default on file: SHADOW-2 (`86dd31af`, T1-ROUND0 ON, no START-CUT). Cross-cycle (batch 3+4) rows are **excluded**, as in 1535, so a false seed cannot vouch for itself through its copy. **OSD words never enter the pool.** WSJT-X's log is not in the pool for the live gates.

| gate | rule |
|---|---|
| **G-NIGHT** | 1535 CALL-CHECK exactly as run (T-SEEN + T-PAIR, whole night, our rows + WSJT-X's). For comparison only: **not buildable**. |
| **G-LIVE(W)** | causal, our rows only. **Every** callsign field appears in a pool row from an **earlier** cycle within the last W minutes. For a two-call message, the **pair** also appears together in one such row. Report for W = 15 min, 60 min, and "since the start of the night". |
| **G-LIVE+GRID(60)** | G-LIVE(60), and when the word carries a grid and that callsign's grid was seen in the window, the grids must be equal. A grid never seen passes. Reports and signal reports are not tested (no history to test against). |

## 4. Report (To: Architect, aggregates only, callsign scan, in `qa/rr-study/`)

1. **The main table:** per arm row × gate, give:
   - R-OSD kept (n, %) and R-OSD-X kept (n, %);
   - F-CAND passed (n, % of F-CAND);
   - F-NW passed (n, per attempt).
2. **The same table split by message type:** two-call / one-call (`CQ …`) / other. If F-CAND leaks, I expect it in the one-call rows.
3. **Per night**, per arm × gate, for the strong-only round-0 retry (62,510 failed candidates a night, sync ≥ 14; STRONG-RESCUE result §4):
   - **extra true a night** = R-OSD-X kept (G5 and TW are whole-night populations, so this is already per night; say if it is not);
   - **false a night, optimistic** = F-NW passed per attempt × attempts per candidate × 62,510 (GATE-SEP's method);
   - **false a night, pessimistic** = F-CAND passed ÷ (724 + 1,545) positions × 62,510. This treats every failed strong candidate as if it sat on a real signal, so it is an upper figure.
4. **First appearances:** of the R-OSD-X rows that fail G-LIVE(60), how many fail because a callsign was never seen earlier, and how many because the pair was not seen.
5. **Limits to state:**
   - one night, one band;
   - desk OSD, not a build; CPU not measured (the numpy desk code is not representative);
   - G5 and TW are isolated strong misses, so crowded rows are not covered;
   - the pool comes from a replay, not live;
   - a false word that keeps both real calls and only garbles the report passes every gate here, and is not measurable without truth. F-CAND is the only place where it can show, so report F-CAND's passing words by which field differs from WSJT-X's message (report, grid, other), in aggregate.

## 5. How I will read it (not bars; the Captain decides)

The line I will read against is the Captain's own precedent, not a number of mine:

- **T1-ROUND0 (2026-12-06):** he set it ON from a replay of +423 matched against +153 no-trace, about **2.8 : 1** (`qa/rr-study/2026-12-06-1821-architect-ruling-t1-round0-replay.md`; dossier §8). That ratio even counted no-trace rows as false, which CALL-CHECK later showed was pessimistic.
- **The size line:** about 60 extra words a night (the GATE-SEP "nearest to the line" row, ruling 1306 §1.2). Below that, a build costs more than it brings.

Reading:
- **Toward a build:** some arm × G-LIVE row keeps **≥ about 60 R-OSD-X a night** with **pessimistic false ≤ extra ÷ 2.8**. I would then specify one decoder change: a correct OSD in lean (not the vendored one, #361), the CALL-CHECK gate on its output, a config key default OFF, unit tests and **one replay**, with CALL-CHECK on its no-trace rows. He sets the default, as for T1-ROUND0 and START-CUT.
- **Close option #1:** F-CAND passes G-LIVE at a rate that puts pessimistic false above the extra, in every arm. That means the half-real words defeat the gate. #362 (c) and dossier §11 #1 then close with the record.
- **In between** (for example, only the optimistic figure clears the line): the numbers go to the Captain with what each choice leads to.

## 6. Predictions (blind; ledger "OSD-CC")

| # | prediction | P | class |
|---|---|---:|:---:|
| OC1 | G-LIVE(60) keeps ≥ 70 % of R-OSD-X in the amp OSD2 b2 (no cut) row | 0.55 | C |
| OC2 | F-NW passes G-LIVE(60) at ≤ 0.05 % per word, every arm | 0.80 | C |
| OC3 | F-CAND passes G-LIVE(60) at ≥ 10 % in the amp OSD2 b2 (no cut) row | 0.55 | H |
| OC4 | F-CAND's passing words are mostly one-call (`CQ`) messages | 0.60 | H |
| OC5 | some arm × G-LIVE row meets the §5 build line | 0.35 | H |

## 7. Ruling, 2026-12-12 19:56Z (`date -u` 19:56:12Z, Architect)

**QA's result:** `qa/rr-study/2026-12-12-1955-qa-to-architect-osd-cc-result.md`, `qa/sprint-osd-cc` `92f7ca10`. The harness is `1f40cb68` (HK-039 record) + `00c1838b`.

**Ruled:**

1. **Result ACCEPTED, with QA's three departures.** G5 is inside TW, so there is no double count. Only G5 and the noise positions have words on file, so everything is over 724 real-signal positions. The publish filter was rebuilt at `4efef424`. The control reproduced STRONG-RESCUE's ungated counts exactly.
2. **The gate does what it was meant to do against wrong text.**
   - Of OSD's 178 wrong two-call words found **on real signals**, the live gate passed **none** (QA §3).
   - The only F-CAND words that passed any gate were CQ words with **exactly WSJT-X's text**, packed differently (QA §5). I accept QA's post-hoc reading: they are correct decodes, and STRONG-RESCUE's bit-level truth test counted them as false.
   - So **no wrong text passed any gate, in any arm**. The half-real risk that §1 point 2 feared did not show in 724 positions.
3. **The desk cannot bound the false rate tightly.** 0 in 724 positions gives an upper figure of about 260 a night on the pessimistic method (3 ÷ 724 × 62,510). The optimistic figure is 3.1 a night (1 noise word). The truth is somewhere between. Only a replay through lean's whole pipeline measures it, as it did for START-CUT.
4. **The gate is expensive in true words.** It keeps about 39 % of OSD's extras, against about 79 % of ordinary matched rows. The pair test causes about three quarters of the loss, and first appearances most of the rest (QA §6).
5. **The size is small.** The best row (amp OSD2, no cut, G-LIVE(60) or the whole night so far) gives **58–61 extra a night** on the isolated strong misses (G5), beyond what START-CUT already recovers. That is about 0.06 pp of WSJT-X's decodes, the same size as START-CUT's own G5 gain. G3/G4 and crowded rows are not counted, and could add some.
6. **Against the §5 line:** the size is just at the line (about 60), and the gain-to-false ratio clears 2.8 : 1 only on the optimistic figure. As specified, this is the **"in between"** case, and it goes to the Captain.

**What each choice leads to:**

| option | what happens | cost |
|---|---|---|
| **A. File** | Option #1 is filed with this record: the gate rejects wrong text, but the gain is about 60 a night on G5 and the desk cannot bound the false rate | None |
| **B. One more desk step** (about 1 h, no build) | Run the desk OSD over the 821 G3/G4 positions as well. That (a) counts the extra over **all** strong misses, not only the isolated ones, and (b) adds real-signal positions to F-CAND, so the pessimistic bound tightens from about 260 to about 120 a night if no wrong text passes. Also test the weaker rule "every call seen, no pair" on the same words, because it would win back much of the 61 % loss | QA time |
| **C. Build** | A **correct** OSD in lean's native code (not the vendored one, #361) with the G-LIVE(60) gate, config key **default OFF**, unit tests, and one replay of `20261205_2153` with CALL-CHECK on its no-trace rows. He sets the default, as for T1-ROUND0 and START-CUT | The largest build of any open option: new native code, a Developer session, and CPU not yet measured in C |

**My recommendation: B, then decide between A and C on its numbers.**
- C is a real build for a gain that may be only about 60 a night. B costs an hour and shows whether the gain over all strong misses is meaningfully larger.
- **The reading for B:** if the extra over G3+G4+G5 at G-LIVE (either pair rule) reaches **about 100 a night or more**, and no wrong text passes on the 1,545 positions, I recommend C. Otherwise A.
  - The 100 is about the size of the 25-point BP b2 arm (72–74 G5) plus a margin. Below it, the build costs more than START-CUT's while bringing less.
- A is a reasonable choice too, if he would rather not spend more on this route.

**Ledger** (scored at ruling time):
- OC1 MISS (38.9 %).
- OC2 MISS: per word, 0.02 % in amp no cut, but 0.6 % in dB no cut, so it fails "every arm".
- OC3 MISS (1.1 %, and none of it wrong text).
- OC4 HIT.
- OC5 MISS.

**Dossier** (standing rule): §11 #1 and §8 updated in this branch.

## 8. Step B, to QA (2026-12-12 19:58Z, `date -u` 19:58:41Z)

**The Captain chose B:** *"yes, let qa run the extra desk hour."* His word is the go. It is desk work under 2 h, with no build, no replay and no change to `src/` or `native/`.

**This step lifts §2's "do not re-run the desk OSD"**, for the G3/G4 positions only, because their words are not on file (QA 1955 §1).

1. **Positions:** the **821 G3/G4** strong TRIED-FAILED positions of STRONG-RESCUE, night `20261205_2153`, at the probe position. Run the same desk OSD code and arms as STRONG-RESCUE, unchanged.
   - **Arms:** **amp OSD2 b2** and **dB OSD1 b2**, `nhard` no limit, no soft-distance cut. The keep-50 % rows lost too much in §7, so drop them.
   - **Control first:** the run reproduces STRONG-RESCUE's ungated G3/G4 counts (`g34_true` and the TW-minus-G5 false counts) for these arms. If it does not, stop and report.
   - Keep the words in `_qa-scratch\osd-cc\`, as before.
2. **Truth is by text, not bits:** a word is "wrong text" when its rendered text differs from WSJT-X's message at that position (QA 1955 §5). Report the bit-level count beside it.
3. **Gates:** as in §3, with the same pool and rules. Add one variant:
   - **G-LIVE-NOPAIR(W):** every callsign field seen in an earlier pool row within W, with **no pair test**. Run it for W = 60 min and for the whole night so far. Also run it on the **G5 words already on file**, so the variant covers all 1,545 positions.
4. **Report** (an addendum to the 1955 report is enough), for G3+G4 alone and for **all 1,545 positions** (G3+G4+G5). Per arm × gate {G-NIGHT, G-LIVE(60), G-LIVE(night), G-LIVE-NOPAIR(60), G-LIVE-NOPAIR(night)}:
   - R-OSD-X kept: true OSD words that BP b2 did not find at the same position;
   - wrong-text F-CAND passed, split two-call / CQ / other;
   - F-NW passed, for the no-pair variant (the noise words are on file);
   - **per night:** extra true; false optimistic (F-NW, as before); false pessimistic = wrong-text passed ÷ 1,545 × 62,510, and the upper figure if that is 0 (about 121 a night).
5. **How I will read it** (the line set in §7, not a bar):
   - **Toward C:** some arm × live gate keeps **≥ about 100 extra a night** over the 1,545 positions, **and** its pessimistic false is ≤ extra ÷ 2.8. That is the Captain's T1-ROUND0 ratio.
   - **Otherwise:** A, file it. Either way the numbers go to the Captain.
   - The no-pair variant is read the same way: it only wins if it keeps more true words **without** letting wrong text through.

**Predictions** (ledger "OSD-CC"):

| # | prediction | P | class |
|---|---|---:|:---:|
| OC6 | over all 1,545 positions, some arm keeps ≥ 100 extra a night at G-LIVE(60) (with pair) | 0.30 | C |
| OC7 | G-LIVE-NOPAIR(60) passes ≥ 1 wrong-text F-CAND word in the amp OSD2 arm | 0.60 | H |
| OC8 | G-LIVE-NOPAIR(60) keeps ≥ 60 % of R-OSD-X in the amp OSD2 arm | 0.60 | C |
| OC9 | the §8.5 reading lands on C | 0.30 | H |

## 9. Ruling on step B, 2026-12-12 20:01Z (`date -u` 20:01:33Z, Architect)

**QA's addendum:** 1955 report, "Addendum: step B", `qa/sprint-osd-cc` `3000db02`. The harness is `5749a37f` (HK-039 record). The controls reproduced STRONG-RESCUE exactly (amp 72 / 584, dB 55 / 27).

**Ruled:**

1. **ACCEPTED.**
2. **It reads C, by the line as written:** the no-pair gate G-LIVE-NOPAIR(60) on all 1,545 strong-miss positions.

   | arm | extra a night | share of OSD's extras kept | wrong text passed |
   |---|---:|---:|---:|
   | amp OSD2 | **+177** | 85 % | **0** |
   | dB OSD1 | +122 | 83 % | 0 |

   - That is about **0.19 pp** of the night's 95,635 WSJT-X decodes.
   - With the pair test the extra is 86 at most, below the line. **Dropping the pair test let no wrong text through**, in two-call, CQ or other messages.
   - Ungated, the same positions give 445 wrong-text words (amp). **The gate does all the work.**
3. **What the desk cannot show, stated plainly:**
   - **False rate:** 0 in 1,545 has an upper figure of about 121 a night, above extra ÷ 2.8 (63). The optimistic 3.1 rests on noise positions, which were more than 10× low for START-CUT. Only a build's replay measures the real rate.
   - **CPU:** not measured. An order-2 OSD on about 62,510 strong failed candidates a night is new cost, and a build must measure it.
   - **Coverage:** strong misses only (sync ≥ 14), one night, one band.
4. **A trap the build must avoid:** the replay cannot judge OSD's no-trace rows with CALL-CHECK's "seen" test, because the gate already required every call to be seen. That would be circular. The replay must use tests the gate did **not** use:
   - the WSJT-X match share of OSD's published rows;
   - for no-trace rows, the **pair seen later** (the gate looks only backward and has no pair test);
   - the grid consistency check.

**Size against precedent:**
- +177 is larger than FG-LOSS (≈ 0.12 pp, not built for +11 % CPU) and about equal to TB-START's second phase (+0.197 pp, not built for +5.8 % CPU).
- Both of those were turned down mainly on CPU. **So CPU decides this one too**, and only a build measures it.

**Recommendation to the Captain: C, as specified in §7**, with these terms:
- a correct OSD of our own in lean's native code (amp metric, order 2; not the vendored function, #361);
- on strong-only failed round-0 candidates;
- output published only through G-LIVE-NOPAIR(60) and lean's existing filter;
- **config key default OFF**;
- unit tests: OFF is byte-identical; ON publishes a constructed case; an unseen call is refused;
- **one replay** of `20261205_2153`, OFF against ON, reporting matched gained and lost, no-trace with the independent tests above, and **CPU-s per cycle**;
- he sets the default from those numbers, as for T1-ROUND0 and START-CUT.

**If he says go:** I write the build spec To: QA, which routes it to the Developer (HK-011, HK-015). Nothing is built before then.

**Ledger:** OC6 MISS (86), OC7 MISS (0), OC8 HIT (85 %), OC9 HIT.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
