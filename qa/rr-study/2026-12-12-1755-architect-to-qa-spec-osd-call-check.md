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

🤖 Generated with [Claude Code](https://claude.com/claude-code)
