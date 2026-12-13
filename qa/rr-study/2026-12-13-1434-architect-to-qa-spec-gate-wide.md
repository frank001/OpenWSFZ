# Architect to QA: GATE-WIDE, a correct OSD behind the call-check gate on WEAK failed candidates (desk, #362's live-gate idea)

**Stamped:** 2026-12-13 14:33Z (`date -u` 14:33:57Z, when drafting began). **To: QA.**
- **Desk only**, on files already kept plus offline native calls. **No `src/` or `native/` change, no build, no replay.**
- Branch `arch/362-call-check` (docs only; #362's comment is the source of this idea).

**The Captain, 2026-12-13:** *"what about 'use the callsign check as a live publish gate for more aggressive decoding'. why did you stop?"*, then *"yes, spec GATE-WIDE for qa"*. I had filed the idea as done because OSD-RESCUE shipped. OSD-RESCUE is its narrowest case: strong candidates only (sync score ≥ 14, `ftz_decoder.h:50`).

🔴 **NFR-021 / HK-037:** aggregates only. Text and calls stay in the reading function. Working files go under `D:\Projects\claude\_qa-scratch\gate-wide\` and are kept.
🔴 **HK-039:** a review record for the harness before it runs.
🟢 **Under 2 h** (§7). The Captain's "spec it for qa" asks for the spec; QA asks him before running, as for TB-RECHECK.

## 0. Why here (HK-018: what is on disk)

- **The gate helps only where false decodes, not CPU, are the limit.** TB-RECHECK (today, spec `2026-12-13-1355` §10) found the tier-B retries limited by CPU (+23–46 %, false 2–3). Tier B's own F1b gate is already open in round 0 (T1-ROUND0, `ftz_decoder.c:913-927`). **OSD is the stage that makes many CRC-valid words cheaply, most of them false when ungated**, so it is the stage the gate can unlock.
- **The night's instrument is the one TB-RECHECK used:** `_qa-scratch\bit-metrics\probe.jsonl`, live night `20261212_2351`, all 2,439 cycles, shipped library `75c07885…` with flags 3805 (OSD-RESCUE on). Round-0 failed positions where tier B ran without a CRC-valid word (P-OWS): **213,110**. Of them, **190,440 have sync score < 14** (my count from `probe.jsonl`), where OSD has never run. The other **22,670** are ≥ 14, where OSD-RESCUE already runs.
- **The probe's results carry OSD's own words:** 10,488 tier-4 rows (OSD-RESCUE before the managed gate). That makes an exact positive control possible (C+).
- **No correct OSD has been tried on weak candidates.** Every older OSD figure read the broken vendored OSD (#361; dossier §8); never cite them.

## 1. Positions

- **P-WEAK (headline):** P-OWS with sync score < 14, **excluding outcomes 8 (CQ_OK), 10 (DUP) and 16**, which native OSD skips (amendment 1, QA (k) point 2). **190,395.**
- **P-STRONG (control and gate reach):** the same at score ≥ 14: **22,436.**

## 2. Arms (each is what a build would do; two only)

| arm | at P-WEAK | build it would mean |
|---|---|---|
| **W-AMP** | OSD-RESCUE's own path: amp-metric LLRs, start variants none/4/8/12/16/20, BP then order-2 OSD, first CRC-valid word (`ftz_test_osd_rescue`, `ftz_decoder.h:331-335`; amp LLRs as `qa/decoder-rebuild/bit_profile_rescue.py:61-80`) | lower OSD-RESCUE's score floor (a constant, `FTZ_START_RETRY_MIN_SCORE`) |
| **W-COH** | order-2 OSD (`ftz_test_osd`) on **tier B's V3 LLRs** at the same position (the `raw` LLR block `ft8_coherent_fallback_sets_at` already returns, reference `0ef023d5…`) | one OSD on LLRs tier B has already computed; no new front end |

**CRC (amendment 1, QA (k) point 4):** `ftz_test_osd` returns a codeword **without** a CRC check. W-COH and V-SIGN therefore apply CRC14 and refuse the all-zero payload, as `ftz_osd_rescue_llr` does. W-AMP's path already does both.

Each CRC-valid word then goes through `IsPlausibleMessage` and **the shipped gate, OSD-SEEN**, replayed causally (spec `2026-12-12-2005` §2.2):
- every callsign field appears in the **seen store** with a last-seen time in an **earlier cycle, at most 60 min ago**; no pair test; a hashed `<...>` field or no call field means refused;
- **seen store = the probe run's results of earlier cycles that pass `IsPlausibleMessage`, tier OSD excluded** (amendment 1, QA (k) point 3: live records "heard" from rows after the managed filter). The probe has no cross-cycle stage, so the shipped rule "no XC rows in the store" holds by construction. It starts empty at the night's first cycle, as the daemon does.

## 3. Checks, first (mechanical; a failure stops the run and goes to me)

- **C+ (the OSD path is today's):** W-AMP run at P-STRONG reproduces the probe's tier-4 words, **matched by (cycle, message)**: ≥ 99 % of the 10,488 are produced by W-AMP at some P-STRONG position of the same cycle (amendment 1, QA (k) point 1: probe rows carry no payload). Judgement bar: anything lower means the harness is not the shipped OSD.
- **V-SIGN (W-COH's LLRs are fed the right way round):** on the `b_code` 6 positions where V3 itself won the walk (`walk_set` = 0), `ftz_test_osd` on V3's LLRs returns V3's own word in **≥ 99 %**. A confident, correct LLR vector must come back unchanged; failure means a sign or order error.
- **C-GATE (the replayed gate is the shipped one):** at P-STRONG, the replayed gate's published count against the live night's `osd ... published=` total (468, `Ft8Decoder.cs:907` log line), within **±10 %**. Judgement bar: the probe's store differs from live in the managed stages (QSO-AP, XC); the size of that difference is what this reports.

## 4. What counts (TB-RECHECK's rules, with the one change the gate forces)

Once per (cycle, message), hashed calls normalised:
- **OLD:** in our published set of that cycle (live `ALL.TXT` ∪ probe results). Counted, no gain.
- **NEW-W:** NEW and equal to a WSJT-X message of that cycle within ±10 Hz. Real.
- **NEW-NW:** NEW, not in WSJT-X's log for that cycle.

🔴 **The circularity, and how it is avoided:** the gate already demands that every call was heard, so **T-SEEN cannot judge a word the gate let through**: it would pass by construction. NEW-NW rows that passed the gate are judged **only by tests the gate does not use**:
- **T-PAIR** (two-call rows): both calls together in another decode that night, at any time, in the pool = WSJT-X's `ALL.TXT` + the probe's non-OSD results; the row's own cycle and same-text copies excluded.
- **T-GRID** (rows with a grid): the grid equals one the same call sent elsewhere that night.
- **NEW-NW-pass:** passes every test that applies. **NEW-NW-fail:** fails one. **NEW-NW-NJ (not judgeable):** a one-call row with no grid, and any three-call (DXpedition) row (amendment 1, QA (k) point 5). Counted, and left out of both G and F.
- **Half-real subset:** NEW-NW-pass within ±10 Hz / ±0.16 s of a WSJT-X decode with **different** text. Out of G, counted (as TB-RECHECK amendment 1).
- **K-REAL for T-PAIR:** the night's two-call matched rows, seeded 2,000, same pool. It is reported so the reader sees how often a real pair fails.

**Per arm, after the gate:** **G** = NEW-W + NEW-NW-pass (half-real out); **F** = NEW-NW-fail; G in pp of the night's 50,524 WSJT-X rows; G : F; NJ.
**Ungated, beside it** (to show what the gate does): the same counts before the gate. Here T-SEEN may judge, because the gate has not filtered on it.

## 5. The gate's reach (the second question)

At **P-STRONG**, the words the replayed gate **refused** (live: 9,742 `osd_gated_out` on this night):
- how many are **NEW-W** (real messages lost to the gate);
- how many are NEW-NW whose calls **are** heard later that night (T-SEEN at any time): the "first appearance" blind spot;
- how many are hashed or have no call field.

The same split at P-WEAK for both arms.

## 6. CPU

- **Per attempt, native, single process, 500 P-WEAK positions:** W-AMP = amp LLR build + the variants it actually runs; W-COH = `ftz_test_osd` only (in a build, tier B's LLRs are already there).
- **Per cycle:** attempts a cycle × that, as CPU-s, and as a share of the **shipped median of 3.22 CPU-s a cycle** (TB-RECHECK §3, same probe run). State the denominator.

## 7. Run size

W-COH needs one `sets_at` call per P-WEAK position to get the LLRs (8.5 ms; about 27 CPU-min) plus an OSD each. W-AMP is up to 6 × (BP + OSD) per position. Both are a few CPU-ms per attempt. That is roughly 1–1.5 h of single-core CPU in total, **about 10–15 minutes on 14 workers**, plus C+ on 22,670 positions.

## 8. Reading line (pre-registered now; frames the report and gates nothing; the Captain decides)

A **build spec** for an arm follows (default OFF, unit tests, one replay) only if both hold **after the gate**:
- **(i) G ≥ 0.26 pp** of the night's WSJT-X rows (about 131). Source: TB-RECHECK §7 (i), itself TB-START §5b / K2-LLR-LAB §4 (i), kept unchanged so today's two desk studies read on one scale.
- **(ii) G : F ≥ 2.8 : 1.** Source: the Captain's T1-ROUND0 standard (`2026-12-12-1535` §2a item 4).
- **NJ is reported beside it.** If NJ is larger than G, I say so in the ruling. A line that is met only because the unjudgeable rows were left out is not a clean pass.

**CPU is reported for his decision, not part of the line.** Precedents: OSD-RESCUE shipped at about +1.3 %; T1-ROUND0 at +1.3 %; the TB-RECHECK retries were turned down at +23 % and +46 % (also under size).

**If neither arm meets the line,** the live-gate idea is measured for OSD on weak candidates and closes there. The remaining routes (order-3 OSD on strong candidates; wider AP hypotheses) go to the Captain as ideas, not specs. **If one does,** it goes to him with G, F, NJ and CPU. **If both do,** I recommend the one with the larger G per CPU-s.

**Limits, stated now:** round 0 only; one night, one band, v1.19; the seen store is a probe stand-in for live (C-GATE measures the gap); T-PAIR and T-GRID cannot judge one-call rows without a grid (NJ); a half-real word that keeps both calls and the grid passes.

## 9. Predictions (blind; ledger "GATE-WIDE" at the ruling)

| # | prediction | P | class |
|---|---|---:|:---:|
| GW1 | C+ and V-SIGN both hold | 0.80 | C |
| GW2 | W-AMP meets the §8 line | 0.25 | H |
| GW3 | W-COH meets the §8 line | 0.25 | H |
| GW4 | ungated F is at least 10 × gated F, in both arms (the gate removes ≥ 90 % of the false); **both F's under the gated judge (T-PAIR / T-GRID)**, amendment 1 clarification before any data | 0.70 | C |
| GW5 | at P-STRONG, ≥ 10 % of the gate-refused words are NEW-W | 0.35 | C |

Reasoning for GW2 / GW3: weak candidates are mostly noise or crowded, so OSD will make many CRC-valid words. The gate removes most of the false ones but also most of the first appearances. On the strong slice, 468 published from about 10,000 words is a 5 % yield, and weak positions should yield less per attempt while having 8 × as many attempts. I expect G near the line, not well over it. (My ledger bias is towards "there is a lever"; GW2 and GW3 are set below even odds on purpose.)

## 9a. Amendment 1 (2026-12-13, QA's (k) review of `a38962ac`; nothing run)

All five points and the GW4 precision note are accepted and edited in place, each marked "amendment 1":
1. C+ is matched by (cycle, message).
2. Outcomes 8, 10 and 16 are excluded: P-STRONG 22,436, P-WEAK 190,395.
3. The seen store takes only plausible probe rows.
4. CRC14 and the all-zero refusal for `ftz_test_osd`.
5. DXpedition rows are NJ.

GW4 is scored with one judge (gated) on both sides; QA reports the ungated rows under both judges. QA's amp-LLR port (taken from `(f, t)`, covered by C+) is accepted.

## 9b. Amendment 2 (2026-12-13, after the run STOPPED at §3; **made after seeing CHECK values, before any ARM value was computed or read**)

QA's stop report (`qa/tb-recheck` `4a8949d9`, `results/2026-12-13-gate-wide/gate_wide.json`): C+ PASS 10,452 / 10,452; **V-SIGN FAIL** 2,548 / 2,703 same word (94.3 %), 120 no word, 35 another word; **C-GATE FAIL** 586 replayed against 468 live (1.25×), of which 570 are in live `ALL.TXT` in the same cycle.

**V-SIGN: my bar was wrong (Architect error, HK-038).** I wrote "a confident, correct LLR vector must come back unchanged". That is false for an order-2 OSD: belief propagation can correct more bit errors than an order-2 search of the most-reliable basis can reach, so some words BP finds are out of OSD's reach. The 99 % was not drawn from anything. The check's **purpose** was to catch a sign or order error, which would give about 0 % same word. Re-stated:
- **V-SIGN (amended):** same word ≥ 90 % **and** a deliberately sign-flipped control on the same 2,703 positions gives same word ≤ 1 %. The flipped control has not been run; it is the one new step. 90 % is a judgement bar, set well under the 94.3 % already seen and far above what a wiring error gives; I state plainly that it was set after seeing 94.3 %.
- The 35 "another word" (1.3 %: a CRC-valid wrong word at a position where the right word is known) are reported in the result as OSD's own wrong-word rate on real signals. They are context for F.

**C-GATE: the check compared unlike counts.** The live "OSD published" counter counts only rows that reached publication **as OSD rows**. A word the cross-cycle stage or QSO-AP published first in the same cycle is a duplicate there and is not counted, and the probe has neither stage. 570 of the 586 are in live `ALL.TXT` in that cycle, which fits this reading (QA's inference, not shown row by row). Re-stated, as the two directions of disagreement:
- **(a) over-admission:** replay-admitted words that are **not** in live `ALL.TXT` in that cycle ≤ 10 % of admitted. **Already seen: 16 / 586 = 2.7 %.**
- **(b) under-admission:** replay-**refused** P-STRONG words that **are** in live `ALL.TXT` in that cycle ≤ 10 % of the live 468 (≤ 47). This is new, a report step on words already on disk.
- If (b) fails, the replayed gate is stricter than live, and the arms are read as a lower bound, said so in the ruling. They are not stopped. If (a) fails (it does not), they would be stopped.

**What QA does now:** run the flipped control, compute C-GATE (b), and, if V-SIGN (amended) holds, compute and report the arms. No other change: §4–§8 and the predictions stand. **GW1 is scored on the checks as first written** ("C+ and V-SIGN both hold" → MISS); the amendment does not rescue a prediction.

**QA's side finding, recorded:** the reference library (`0ef023d5…`) cannot render RTTY Roundup or DXpedition words (types added at shims 20260089 / 20260091), so any study that unpacked with it dropped such words. QA's fix (render through the shipped decoder, control 200 / 200) is accepted. TB-RECHECK had 0 unpack refusals, so its ruling stands. Earlier studies that unpacked with REF (BIT-METRICS and its follow-ups) may have under-counted such words by a few at most on an ordinary 40 m night. That is noted, not re-run.

## 11. Ruling (Architect, 2026-12-13 15:10Z, `date -u` 15:10:16Z)

QA's `2026-12-13-1509-qa-to-architect-gate-wide-result.md` (harness `8d5f7aa6`, review record `2ace1371`; run on the Captain's "go", and "go" again after the §3 stop). **Accepted as reported.**

**Checks:** C+ 10,452 / 10,452; V-SIGN 94.3 % with the flipped control at 0 / 2,703 (amendment 2); C-GATE (a) 2.7 %. **C-GATE (b) fails (85 against 47), so by amendment 2 G is a lower bound.** As QA says, it does not bound G : F, because a looser gate would let in false words too.

| arm (P-WEAK, after the gate) | G | of which WSJT-X-confirmed | F | G : F | G in pp | CPU | §8 line |
|---|---:|---:|---:|---:|---:|---:|:---:|
| W-AMP (OSD-RESCUE's path, floor lowered) | 74 | 49 | 13 | 5.7 : 1 | 0.147 | +2.0 % | not met (size) |
| **W-COH (OSD on tier B's V3 LLRs)** | **244** | **120** | **51** | **4.8 : 1** | **0.483** | **+0.14 %** | **met** |

**Ruled:**
1. **W-COH meets the pre-registered line on both conditions; W-AMP does not (size).** By §8, W-COH goes to the Captain with G, F, NJ (1) and CPU, and he decides whether a build spec follows.
2. **The idea works where predicted.** The gate turns an OSD that is unusable ungated (W-COH ungated: 322 real against 10,746 false) into a usable one: it removes more than 99 % of the false and keeps about three quarters of the gain. The cost is almost nothing, because tier B has already built the LLRs. That is the first decode option today with a CPU price near the shipped precedents (+1.3 %).
3. **Three things the Captain must weigh, stated plainly:**
   - **Half the gain rests on CALL-CHECK.** The WSJT-X-confirmed part alone is 120 (0.238 pp) against F 51: under the size line, and 2.4 : 1, under the ratio.
   - **Its unlisted rows are less clean than the precedents.** 125 of W-COH's 177 rows that WSJT-X does not list pass the gated judge (71 %). The comparable figures: START-CUT's 94.8 % (1628), OSD-RESCUE's replay 86.8 %, and K-REAL's T-PAIR rate 94.8 %. So about a quarter of them are probably false. The 2.8 : 1 was born on T1-ROUND0 as "matched gain against **all** no-trace rows" (423 : 153). By that original accounting W-COH is 120 : 177, below 1. It passes only because, since 2026-12-12, no-trace rows are judged by CALL-CHECK, as START-CUT's were (1535 §2a).
   - **F = 51 a night is a real addition.** It is about the size of the false rows OSD-RESCUE itself adds (about 37 a night by its replay's 86.8 %). OSD rows give no spots, UDP or auto-QSO (spec `2026-12-12-2005` §2.2), and a build would inherit that rule, so they cannot cause a transmission.
4. **What the gate costs:** at P-STRONG it refused 5,700 words, of which only 64 (1.1 %) were real WSJT-X messages and 42 were stations heard later (first appearances). The blind spot is small. GW5 MISS.
5. **My recommendation to the Captain:** a **build spec for W-COH** as an extension of OSD-RESCUE. Same tier (OSD), same gate, the same exclusions (no seen store, no prior, no auto-QSO), and its own config key, **default OFF**. Unit tests, then **one replay** of this night ON against OFF. The replay reports matched rows, the unlisted rows with the CALL-COLUMN line, and CPU, and he decides the default. That needs a Developer session (`native/` + `src/`, HK-011). The replay is the right judge of the 71 %, because it measures the whole pipeline: the cross-cycle stage, later rounds and the live gate, which C-GATE (b) showed is looser than the stand-in.
6. **W-AMP closes.** OSD on weak candidates through the amplitude front end gives too little.

**Predictions (ledger "GATE-WIDE"):** GW1 MISS (V-SIGN failed as first written); GW2 MISS (W-AMP under size; I gave 0.25 to "meets", so the 0.75 side came true); GW3 HIT (W-COH meets; p 0.25); GW4 HIT (ungated F ≫ 10 × gated in both arms); GW5 MISS (1.1 % against ≥ 10 %).

## 10. Output

One report To: Architect in `qa/rr-study/`, aggregates under `qa/rr-study/results/2026-12-13-gate-wide/`, harness beside `tb_recheck.py`. It rides the next sprint PR. The dossier §11 gets a row with the ruling (written by whoever writes the ruling).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
