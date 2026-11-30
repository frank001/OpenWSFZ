# AP-PLAYBACK: the gap with a-priori decoding on both sides (gh #3)

Spec `docs/decoder-rebuild/spec-ap-playback.md` (Architect, `c551e2b9`). QA run 2026-11-29 22:29Z to 2026-11-30 00:13Z, note written 2026-11-30. Counts only (NFR-021, HK-037); message text lives only inside the scripts. Aggregates: `readout.json`, `followup.json`, `step0a/b/c.json`, `pilot_check.json`, `ap_pins.json`, `ap_window.json`, `ap_validity.json` in this folder. Scripts: `qa/rr-study/ap_playback/` (`ap_play.py` with 8 unit tests, `ap_arm.py`, `ap_check.py`, `ap_readout.py`, `ap_followup.py`, `ap_step0{a,b,c}.py`, `udp_probe.py`).

## 0. Validity first (R5, R7, pins)

- **Chain check R5:** A (AP off) matches 14,558 of the 14,966 live WSJT-X decodes of block NB (97.3 %); live-only 408 (2.7 %), A-only 227. Under the 5 % flag. **The 12-cycle pilot was at 0 dB and read 6.4 % live-only (30 of 467); it is not part of any figure.**
- **Run:** 400 plays, one trial, original order, **0 slips**, V5 PASS (library, config and both executables unchanged start to end), 1 warm-up attempt (A, B and the daemon each decoded the synthetic cycle). No empty slot: batches of 20 started back to back (starts "now" +0.003 / +0.004 / +0.013 s). The daemon logged 0 abandoned cycles.
- **Level (a change from the spec, and why):** AUX strip gain **-10 dB** (read back -10.0), bus B1 0 dB, every slot peak-normalised to 0.9 as the S6 tool does; the Captain asked for less gain after the pilot at 0 dB. The first launch of the main run (22:29Z) was killed before it played anything because the gain write had not taken; the run in this note is the second launch (22:29:47Z).
- **Pins (HK-022):** daemon `main` `651bea56` (= `ea36b4d4` plus Linux and macOS binaries only), `libft8.dll` `e7579112035ab4ee…`, shim 20260087, lean engine, station decoder section (v1.3 drops the removed keys), CAT, auto-answer, external reporting, remote access and **PSK Reporter OFF** (read back from `/api/v1/config`); audio device Voicemeeter Out B1. WSJT-X: one executable `D:\WSJT\wsjtx\bin\wsjtx.exe` (sha256 `2d2cc972…`), version 2.7.0, used by both instances. B: Rig None, VOX, AP on, DX Call empty; A: AP off. Both: PSKReporter false, UploadSpots false, NDepth 3, Ftol 50, Rx 2838 (the Captain aligned B's Rx frequency from 1500 before the run), Tx disabled (read live from the UDP Status message of both instances). **AutoSeq is on in both (inert with Tx disabled; P3 says off).** The two `.ini` files differ only in AP, rig and CAT fields, window geometry, save settings and paths. Harness stage replay: `Replay81` (`NoClassic`) built against the same tree, dll sha256 equal to the daemon's.
- **Restore (spec 3.3):** the Captain changed A's input device himself; **restoring A's input is left to him.** Both strips (radio 0, AUX 4) are muted, read back. AUX gain is left at -10 dB.
- **Era:** a playback chain of its own; never pooled with a live night or an offline replay.

## 1. Step 0 (disk only)

Free checks passed: nc.tsv rows NB 14,432 and NQ 5,628; whole night by Section 4's own matching (`anova_common` with `normalize_hash_tokens`): matched 58,644, OpenWSFZ-only 2,613, WSJT-X-only 6,203. (A first attempt with plain text matching gave 58,445 / 2,812 / 6,402 and failed the check; the difference is the hash-token normalisation.)

**0(a) OpenWSFZ-only by stage, NB (626 rows; the harness scoring against the live log).** Stage rule (kind = lean batch, path, ap) is in `ap_step0a.py`.

| Stage | OWS-only | share | matched | OWS-only rate within stage |
|---|---:|---:|---:|---:|
| XC (cross-cycle) | 308 | 49.2 % | 327 | 48.5 % |
| later rounds, tier B | 86 | 13.7 % | 811 | 9.6 % |
| later rounds, tier A | 75 | 12.0 % | 2,967 | 2.5 % |
| r0 tier A | 41 | 6.5 % | 8,941 | 0.5 % |
| after-XC tier A | 33 | 5.3 % | 78 | 29.7 % |
| r0 tier B | 24 | 3.8 % | 532 | 4.3 % |
| after-XC tier B | 23 | 3.7 % | 27 | 46 % |
| later CQ-AP | 21 | 3.4 % | 41 | 33.9 % |
| r0 CQ-AP | 15 | 2.4 % | 81 | 15.6 % |
| after-XC CQ-AP | 0 | 0 | 1 | |

Half of the extras come from the cross-cycle stage, which is 2.4 % of the matched decodes. CQ-AP is 36 of 626 (5.8 %). NQ (268 OWS-only): XC 130 (48.5 %), r0 CQ-AP 22, r0 tier A 30, r0 tier B 31 (full table in `step0a.json`).

**0(b) by message type (live ALL.TXT, Section 4's matching).** Whole night: matched CQ 16,214 / other 42,430; OWS-only CQ 934 / other 1,679; WSJT-X-only CQ 1,034 / other 5,169; **MyCall 0 in every class** (no QSO with the station in the recording). NB: matched 13,827, OWS-only 608 (CQ 179, other 429), WSJT-X-only 1,139 (CQ 176, other 963). **C_max (CQ + MyCall OWS-only on NB) = 179**, M/W of NB = 0.9239.

**0(c) NB, stage x type (harness rows):** OWS-only CQ 181, other 445; XC extras CQ 89 / other 219; CQ-AP extras 36, all CQ. Full table in `step0c.json`.

## 2. Step 1 read-out (NB, 400 cycles)

Decodes: A 14,785, B 15,865, daemon 14,416, live 14,966.

| # | Result |
|---|---|
| **R0** floor | A-only against B: **72** (0.49 % of A; CQ 8, other 64) |
| **R1** G | B-only against A: **1,152** (7.8 % of A): CQ 358, other 794, MyCall 0. Marks on those lines: **a7 822, a1 131, no mark 202** |
| **R2** C | daemon decodes not in A: 704; **in B: 425 (60.4 %)**. By type: CQ 129 of 199, other 296 of 505 |
| **R2 by stage** (in B / of) | XC **217 / 295 (73.6 %)**; r0 CQ-AP 11 / 13; later CQ-AP 16 / 19; r0 tier A 26 / 60; later tier A 55 / 91; later tier B 45 / 92; r0 tier B 11 / 25; after-XC tier A 13 / 34; after-XC tier B 6 / 20; after-XC CQ-AP 1 / 1; no harness row 24 / 54 |
| **R3** | B `?` marks: **0** of 15,865 lines. AP-marked lines (a1..a7): 1,012, of which the daemon also decodes 357 (35 %) |
| **R4** | a7 in A **0**, in B **854**; a1 in B 158. a7 follows the AP switch |
| **join** | daemon decodes with a harness row 98.84 % (167 without); harness rows with a daemon decode 98.73 % (183 without); both above the 98 % line |
| **R6** | M/W = 13,712 / 14,785 = **0.9274**; daemon decodes found by B 14,111 of 15,865 = 0.8894; (M+C)/(W+G) = 0.8871; **C/G = 0.369 < M/W: our share falls with AP on** |

The ALL.TXT of B carries the AP marks, so no UDP survey was needed for R3 and R4 (the UDP probe was used only to read Tx-enabled and Rx frequency of both instances).

## 3. What B finds that the daemon does not (follow-up, `followup.json`)

B-only against A, split by whether the daemon has it: **428 yes, 723 no.** Of the **723 B-only decodes the daemon does not have** (marks a7 546, a1 82, none 95; CQ 226, other 497): SNR (WSJT-X's own report) <= -20: 210, -19..-15: 151, -14..-10: 173, **above -10: 189** (not weak signals). The same text was decoded by some listener 2 to 4 cycles earlier for 408 and never earlier for 271. **For 255 of the 723 (230 of them a7) the daemon had decoded the same text 30, 60 or 90 s earlier, so its cross-cycle stage had a prior for that text and still did not publish it;** for 468 the earlier decode was not the daemon's. Same-parity windows (2, 4, 6 cycles) as the store's (same-parity priors, six cycles retained).

## 4. Questions answered

- **Q1:** WSJT-X's AP adds G = 1,152 decodes (7.8 % of A), and 71 % of them carry the a7 mark, not a1.
- **Q2:** 60 % of OpenWSFZ's extras against A (425 of 704) are also decoded by WSJT-X with AP on; for the cross-cycle stage 74 %. That is the reference decoder's own vote that most of them are real. "Other"-type extras are confirmed too (296 of 505), because a7 reaches any text.
- **Q3:** with AP on both sides OpenWSFZ's share of WSJT-X's decodes is 0.889 against 0.927 with AP off: it falls, because C / G (0.369) is far below M / W.
- **Q4:** no `?` mark in B at all; a7 runs only with AP on.

## 5. Predictions (Architect, scored by him at the ruling; QA's reading)

AP-1 (G >= 1 %): met (7.8 %). AP-2 (>= 80 % of G is CQ): not met (31 %). AP-3 (C/G < M/W): met. AP-4 (B decodes >= 25 % of the CQ extras): met (65 %). AP-5 (B decodes <= 5 % of the "other" extras): not met (59 %). AP-6 (A-only <= 0.2 %): not met (0.49 %). AP-7 (A >= 97 % of live): met (97.3 %). AP-8 (B's ALL.TXT carries no AP mark): not met.

## 6. What this note does not say

It does not say the 723 are all real: B is one more decoder, AP on, and nothing here judges them against PSK Reporter. It does not compare against the live night (a playback chain of its own). The pilot is not in any figure.

## 7. Architect's follow-up questions (2026-11-30; `ap_q1.json`, `ap_q234.json`; scripts `ap_q1.py`, `ap_q234.py`)

**Q1, the 255 prior-present misses** (harness replay, probe on; rows exclusive): (a) prior not in the store 20 (hashed 0, no harness row 5, only chained batch 3/4 15); (b) in the store, not tested 8; **(c) S_E* < T_E 161 (63 %)**; (d) S_E* >= T_E, S_P < T_P 33; (e) vetoed 20; (f) detected, not published 13 (all 13: the harness published the text as batch 3, the daemon playback did not; not stage losses). The Architect's prior (a largest, 0.45): missed. (c): S_E*/T_E <0.5 5, 0.5-0.7 22, 0.7-0.8 26, 0.8-0.9 57, 0.9-1.0 51; against all 21,500 tested templates (<0.5 14,742, 0.5-0.7 3,676, 0.7-0.8 920, 0.8-0.9 574, 0.9-1.0 390, >=1 1,198) the target density rises from 0.03 % to 13 % toward the threshold. Lowering T_E (offline count): x0.9 94 new detections, 39 B-confirmed; x0.8 159 and 72; x0.7 193 and 83. Join note: the store's dt differs from nc.tsv's by 0, +-0.02 or +-0.04 s; a +-0.006 s join gave a false 176 "not tested".

**Q2, realness** (same text decoded by A or the daemon 30/60/90 s later): the 723 B-only decodes the daemon lacks repeat in 232 of 712 (32.6 %); matched A and daemon 51.3 %; OpenWSFZ-only confirmed by B 61.9 %; at equal SNR the 723 repeat at 24-37 % against 40-53 % and 44-69 %.

**Q3, the 468 without a same-text daemon prior:** same call pair decoded by the daemon 15-90 s earlier 205; only the WSJT-X side had an earlier decode 167; nothing earlier within 6 cycles 96.

**Q4, the 189 strong (> -10 dB):** a7 131, a1 31, unmarked 27; another A or B decode within 3.125 Hz in the same cycle: 52 (28 %); none: 137.

## 8. T_E lead (Architect ASK 1 and the stale-text check; `ap_te_sweep.json`, `ap_stale.json`; scripts `ap_te_sweep.py`, `ap_stale.py`, `qa/decoder-rebuild/ap_shadow_run.py`, `ap_te_run.py`)

**Shadow null** (NB and NQ re-run with `--xc-shadow 1`, same flags, dll `e7579112`, 0 abandoned): templates NB live 21,500 / shadow 28,000, NQ 7,922 / 10,416. At T_E: live detections NB 636, NQ 303; shadow 3 and 1. New detections when T_E is lowered (new live / new shadow), NB: x0.9 94 / 0, x0.8 159 / 1, x0.7 193 / 1, x0.6 212 / 2, x0.5 216 / 5; NQ: 91 / 1, 145 / 1, 180 / 1, 192 / 1, 195 / 1. New live detections confirmed by B (B decoded that text that cycle), NB: 62, 103, 119, 125, 125 (of which not in A: 43, 77, 90, 94, 94). TRAIN (first 200 cycles) pick on the rule "lowest factor whose new shadow detections are <= 10 % of the new live ones" = 0.7; HELD-OUT (last 200) at x0.7: new live 93, new shadow 1, new B-confirmed 56 (45 not in A). Predictions TE-1, TE-2, TE-3 (Architect): all met.

**Real replay at T_E = 0.7 x default** (tag `te70`; `--xc-defaults 0 --xc-te 2.1532 --xc-veto 1 --xc-tp 2.2220`; no src change), against the live WSJT-X log of the night, same session conditions as the `aps` arm:

| | NB baseline (1.0) | NB te70 | NQ baseline | NQ te70 |
|---|---:|---:|---:|---:|
| rows (ours) | 14,432 | 14,636 | 5,629 | 5,814 |
| matched | 13,806 | 13,836 | 5,361 | 5,378 |
| rate | 92.249 % | 92.450 % | 87.057 % | 87.334 % |
| ours_only | 4.183 % | 5.345 % | 4.352 % | 7.080 % |
| XC published | 636 | 829 | 303 | 483 |
| abandoned | 0 | 0 | 0 | 0 |
| CPU s / cycle | 8.639 | 7.700 | 3.875 | 3.693 |

CPU does not rise (the runs are sequential in one session, not an A/B pair; the noise between such runs was +-2.7 % in the FIT-COST pair). The new XC decodes are mostly not in the live log: NB +193 XC rows of which +30 matched (about 163 ours-only; B confirms 90 of them, 55 %); NQ +180 XC rows, +17 matched.

**Stale-text check** (XC decode whose same-cycle neighbour within 6.25 Hz is a decode by live WSJT-X or our ordinary batches with the same call pair and a different text; s2 = the XC text is also in the live log): s1 = 0 and s2 = 0 in every cell: baseline NB 0 of 636, te70 NB 0 of 829 (new-only 0 of 193), baseline NQ 0 of 303, te70 NQ 0 of 483 (new-only 0 of 180). Instrument control: fabricated stale cases fire s1, a neighbour outside the tolerance does not, an XC text that is also in the live log lands in s2. What it cannot see: a stale decode whose true new text nobody else decoded.
