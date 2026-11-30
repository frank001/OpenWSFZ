# AP-PLAYBACK: measure the gap with a-priori decoding on both sides

**To:** QA (QA owns all of it: no Developer task, no `src/` or `native/` change)
**From:** Architect, 2026-11-29
**Plan approved as a plan:** Product Owner, 2026-11-29 ("write it up as a plan, maybe on a relevant gh issue"); plan on issue #3, [comment 7258509369](https://github.com/frank001/OpenWSFZ/issues/3#issuecomment-7258509369). **Run go: NOT given yet.** QA runs §3 and §4 only when the Captain says go.
**Product Owner's conditions (2026-11-29):** WAV playback, no `jt9` offline run. The radio is not used and station use during the run is not a concern. One WSJT-X instance keeps the station's CAT connection and the Captain makes sure it is not armed. The other instance has no rig. The OpenWSFZ daemon runs with CAT off.
**Why:** every reference comparison on #3 has had WSJT-X's AP decoding **off**, while OpenWSFZ ran its own a-priori stages (CQ-AP and the cross-cycle stage on the `20261128_0038` night). Part of what we count as "OpenWSFZ-only" may be AP on against AP off. Part of what WSJT-X would find with AP on may be decodes we never see.
**Scope:** a measurement. No decoder change. Numbers reported; the Captain reads them. No gate.

**Process:**
- No `src/` or `native/` change (`git diff --stat -- src/ native/` empty on this branch). QA tooling changes only (§3.3).
- Minimal test rule (2026-11-24): one playback, numbers reported.
- Station hold about 1 h 55 min including the pilot (§4.5). The Captain's go covers it; ask once with this figure.
- NFR-021 / HK-037: message text is read by code only, inside the function that reads it. The report holds counts. Per-message working files only under `D:\Projects\claude\_qa-scratch\ap-playback\`, and kept.
- One branch, one PR, with the next sprint (sprint rule).

## 0. Corrections to the plan on #3 (found while writing this spec, HK-018)

| Plan said | Data on disk says | Effect here |
|---|---|---|
| Step 0 splits **the night's** 2,613 OpenWSFZ-only decodes by producing stage | The live logs carry **no stage tag**. The daemon's `ALL.TXT` has the WSJT-X line shape (no AP or tier token), and the daemon log (262,367 lines) has no per-decode stage line that the Architect's search found (`ap=` occurs about 250 times, not once per decode). QA's harness rows do: `nc.tsv` has `kind`, `path` and `ap` per decode. Of that night, only blocks NB and NQ (400 cycles each) have been replayed: `_qa-scratch\lc-base\runs\nf_{NB,NQ}_L_n400`, with libft8 `0ef023d5…`, which is the night's own DLL (`arm_config.json` `dll_sha256`). | Step 0(a), the split by stage, uses the NB and NQ replay rows. Step 0(b), the split by message type, uses the whole night as planned (text is in `ALL.TXT`). |
| OpenWSFZ ran "CQ-AP, **QSO-AP** and the cross-cycle stage" | The night ran `main` `c6d54afb` (shim 20260083). Lean QSO-AP landed later (#310). `arm_readback_summary.json`: engine lean, `crossCyclePrior` true. | That night's a-priori stages are CQ-AP and the cross-cycle stage only. |
| Playback "on the 15 s grid" | `s6_play.py` plays each trial as a **seeded shuffle** (the S6 design) | The order must be the original one, consecutive slots (§3.2). OpenWSFZ's cross-cycle stage and WSJT-X's previous-cycle (`a7`) decoding both use the cycle before; a shuffle would switch them off unevenly. |

The issue comment is not edited by this spec; the Architect corrects it on the Captain's word.

## 1. Questions the run answers

AP on lets WSJT-X gain G decodes, of which C were already OpenWSFZ decodes. Read with WSJT-X as the truth, our share moves from M / W to (M + C) / (W + G). **It rises only if C / G ≥ M / W** (0.904 for the whole night).

- **Q1.** How many decodes does WSJT-X's AP add (G), measured on one chain (B against A)?
- **Q2.** How many of OpenWSFZ's extras does WSJT-X with AP on also decode (C), by stage and by message type? That is the reference decoder's own vote that they are real.
- **Q3.** With AP on both sides, what is OpenWSFZ's share of WSJT-X's decodes (C / G against M / W)?
- **Q4** (if the instrument records it, §4.4). How many of B's AP decodes carry WSJT-X's own `?` low-confidence mark, and does `a7` run with AP off?

What it does **not** answer: whether extras of type "other" are real. WSJT-X's AP cannot reach them during plain listening (as the Architect understands WSJT-X 2.7's FT8 decoder, its AP types without a DX call are `CQ ??? ???` and `MyCall ??? ???`; R1 by type checks this), so the playback cannot confirm them. Not being confirmed here is not evidence that they are false.

## 2. Step 0: data on disk, no run (QA, before §3)

### 0(a) OpenWSFZ-only by producing stage: blocks NB and NQ

- **Source:** `nc.tsv` of `nf_NB_L_n400` and `nf_NQ_L_n400` (rows with their `matched` flag against the live WSJT-X log, as the FG-night held-out replay scored them).
- **Stages:** round 0 tier A, tier B, CQ-AP (`ap` = 1), cross-cycle round, any other `kind` or `path` value. QA names the mapping from `kind` / `path` / `ap` to stage from the harness code and writes it into the note.
- **Table, per block:** OpenWSFZ-only count and share per stage, and the same for matched rows (so the reader sees which stages are over-represented among the extras).
- **Free check:** NB OpenWSFZ-only plus matched equals the published rows the QSO-AP control found for `nf_NB` (14,432) and for `nf_NQ` (5,628). A mismatch stops step 0 and is reported.

### 0(b) OpenWSFZ-only by message type: whole night and NB

- **Source:** the night's two `ALL.TXT` files in `artefacts\20261128_0038_endurance_run-gathered\{owsfz,wsjt-x}`, matched the way Section 4 matched them (same cycle, same text). Free check: the whole-night totals are Section 4's 58,644 matched, 2,613 OpenWSFZ-only and 6,203 WSJT-X-only; a mismatch stops step 0(b).
- **Types**, decided by code on the first token of the message:
  - **CQ**: the first token is `CQ` (with or without a modifier such as `CQ DX` or `CQ NA`);
  - **MyCall**: the first token is the station's call (read from the untracked station config, never written down);
  - **other**: everything else.
- **Tables:** whole night and NB, OpenWSFZ-only by type, and the same for WSJT-X-only and matched.
- **Ceiling:** CQ + MyCall OpenWSFZ-only on NB is the most that B's `a1` / `a2` AP can confirm (C_max). Report it next to M / W of NB.

### 0(c) Crossed

NB only: stage × type for OpenWSFZ-only. This shows whether our CQ extras come from CQ-AP (which B's `a1` should then reach) or from ordinary decoding.

## 3. Step 1 set-up

### 3.1 Audio

- **Block NB** of `20261128_0038`: `261128_080645.wav` to `261128_094630.wav`, 400 consecutive cycles (all 400 present in `artefacts\20261128_0038_endurance_run-gathered\owsfz\wav`; 12,000 Hz, mono, 16-bit, 180,000 samples each: checked by the Architect).
- These are the daemon's own cycle archive, the same files the NB replay rows (§2) came from. The live WSJT-X log for these cycles came from the radio via the USB CODEC directly, so read-out R5 compares two chains (§5).

### 3.2 Playback

- `s6_play.py`'s timing core (slot-boundary start, `START_LEAD_S` 0.0, render-ahead, play log, warm-up with one synthetic Q-prefix cycle, start and end hashes) with these differences, as a QA tooling change:
  - **one trial, in the original order, consecutive slots**; no shuffle;
  - a WAV list made from the 400 files above, hashed into the run's pins (in place of the frozen S6 corpus check);
  - three listeners (§3.3) instead of two;
  - a unit test that the schedule keeps the input order and leaves no empty slot.
- **Route:** the AUX strip to bus B1 as in the 2026-11-08 same-chain check (`frans`), which QA re-reads from Voicemeeter before the pilot. **The radio's strip is muted for the run**, so no live audio reaches the bus. Both WSJT-X instances and the daemon take their input from that bus.
- After the last play: mute the AUX strip again and read the mute back.

### 3.3 Listeners

| Listener | Settings |
|---|---|
| **WSJT-X A**: the station's own instance (keeps CAT; the Captain makes sure it is not armed) | AP **off**. Every other decode setting as on the `20261128_0038` night. Input device changed to the bus for the run. |
| **WSJT-X B**: a second instance, `--rig-name=<new name>`, Rig: None, PTT: none | AP **on**; My Call = the station's call; DX Call empty. Every other decode setting copied from A. |
| **OpenWSFZ daemon**, `main` `ea36b4d4` (v1.3, shim 20260087), published build | The station decoder section of the `20261128_0038` night, minus the keys v1.3 drops (logged once on load). CAT off. Input = the bus. |

**Pinned, each checked and written into the run's pins before the pilot:**
- **P1.** The same WSJT-X version in A and B as the live reference of that night (2.7.0 as recorded): both executables hashed, and each instance's version string read back.
- **P2.** A and B's decode settings are the same except AP: the decode-relevant keys of the two `.ini` files diffed by code (depth, frequency range, `Rx` frequency tolerance, AP switch, My Call, DX Call); the only allowed differences are AP, My Call and DX Call. The diff is written into the pins (keys and equal/different only, never the call).
- **P3.** Tx disabled in A and B ("Enable Tx" off; auto-sequence off).
- **P4.** **PSK Reporter spotting OFF in A, B and the daemon**, and the daemon's external reporting OFF. Replayed decodes must never be uploaded as spots at the playback time. Read back from each `.ini` and from the daemon's config endpoint.
- **P5.** The daemon: CAT off, auto-answer off, remote access off, PSK off (read back from the API, HK-035: overlay semantics on `main`).
- **P6.** Mapping ignores the dial-frequency field (A reads the radio's dial over CAT, B has none).
- A's settings are recorded before the run and restored after (input device, PSK Reporter), and the restore is read back.

## 4. Step 1 run

### 4.1 Pilot: 12 cycles (the lesson of the QSO-AP void run)

Play the first 12 NB cycles. Before the main run, check, mechanically:
- **V1.** Each of A, B and the daemon has at least one line stamped with the warm-up slot (as `s6_play`'s S6-V3).
- **V2.** Play log: 12 plays, 0 slips (start within `OFFSET_TOLERANCE_S` = 0.25 s of the boundary), 0 capture overruns or drops in the daemon log.
- **V3.** A's decodes for the 12 cycles against the live WSJT-X log of the same cycles: report the share (it feeds R5; not a stop rule at 12 cycles).
- **V4.** The marker survey (§4.4) on B's output.

Any of V1, V2 failing stops the run; QA reports and fixes before a new pilot. The pilot's 12 cycles are played again in the main run and are not part of its figures.

### 4.2 Main run

All 400 NB cycles, one trial, in order. Then `FINAL_WAIT_S` (30 s), then the end hashes. 400 × 15 s = 100 min.

### 4.3 Stage tags for the daemon's decodes

The daemon's `ALL.TXT` has no stage tag (§0). So, in the same session, QA runs the harness replay of NB on `main` `ea36b4d4` (`lc_base_run.py`, the `nf` flags, 400 cycles, about 10 min, PC otherwise idle so it does not overlap the playback), and joins its `nc.tsv` rows to the daemon's playback decodes on (cycle, text).
- Report the join: daemon decodes with no harness row, and harness rows with no daemon decode. The FG-night held-out replay found live and replay within 0.07 pp on NB; a join below 98 % in either direction is reported, and R2 by stage is then marked as resting on the joined rows only.

### 4.4 What the instrument records (HK-027, HK-026)

The night's live WSJT-X `ALL.TXT` has **no** AP or `?` token (Architect, 64,851 lines: the last token is never `a1`…`a7`, `?` or `~`). With AP off, that cannot tell "`ALL.TXT` does not record the mark" from "no AP decode happened".
- On the pilot, QA counts, by code, in B's `ALL.TXT` the lines whose last token is `a1`…`a7` or `?`.
  - **If B's `ALL.TXT` carries marks:** R3 and R4 are measured from it (B and A).
  - **If not:** QA checks WSJT-X's UDP Decode message (its `low_confidence` field and whether the message text carries the mark), using a passive listener on the port B already sends to, without changing A's UDP target. If that carries it, it is the source.
  - **If neither:** R3 and R4 are reported as "not measurable with this instrument", and Q1 rests on B-only decodes (R1), which needs no mark.
- No human reads the screen for this.

## 5. Read-out (counts only; per original cycle by play order; duplicate (cycle, text) guard)

| # | Read-out | Answers |
|---|---|---|
| **R0** | **Instrument floor:** A-only against B (decodes A has and B lacks). AP adds decoding passes, so this should be near zero; whatever it is, it is the floor G is read against (HK-026). | validity |
| **R1** | **G**: B-only against A, by message type (§2(b) types). | Q1 |
| **R2** | **C**: OpenWSFZ (playback) decodes that are not in A but are in B, by type and by stage (§4.3). Also: OpenWSFZ-only against A, and how many of those B has, as a share per type and stage. | Q2 |
| **R3** | B's AP decodes marked `?`, and the share of them that OpenWSFZ also decodes (if measurable, §4.4) | Q4 |
| **R4** | `a7` decodes in A and in B (if measurable, §4.4) | Q4 |
| **R5** | **Chain check:** A against the live WSJT-X log of NB (matched, live-only, A-only). Not part of any comparison. | validity |
| **R6** | The share both ways: M / W (OpenWSFZ against A) and (M + C) / (W + G) (OpenWSFZ against B); and C / G against M / W | Q3 |
| **R7** | Validity counts: plays, slips, overruns, drops, abandoned daemon cycles, the pins, the start and end hashes, A's restore read-back | validity |

**Reading R5:** the Architect expects A to match the live log closely, because the WAVs are what the daemon heard and the playback is digital. **No stop bar is set:** there is no same-material figure on file to take one from (HK-038). If R5's live-only share exceeds 5 % of the live log, QA says so at the top of the note, and the Captain decides whether R1–R6 stand. (5 % is the Architect's judgement of "the chain is not the same".)

**Era:** a playback chain of its own. Its figures are never pooled with a live night's Section 4 or with offline replays.

**Where:** note `qa/rr-study/results/2026-11-29-ap-playback/ap-playback.md` + JSON (aggregates), copied to `D:\Projects\claude\OpenWSFZ\qa\rr-study\results\` as the last step (standard output rule), `cmp`-checked.

## 6. Predictions (Architect, priced before any data; ledger rows at the ruling)

NB scale from data on file: WSJT-X live 37.4 decodes per cycle (about 14,960 in 400 cycles); OpenWSFZ (`nf`) published 14,432 at 92.249 % of WSJT-X, so about 630 OpenWSFZ-only. The recording has no transmissions of the station, so MyCall-addressed traffic should be near zero and B's gain should be almost all `a1` (CQ).

| # | Prediction | P | Class |
|---|---|---:|---|
| AP-1 | R1: G ≥ 1.0 % of A's NB decodes | 0.70 | C |
| AP-2 | R1: at least 80 % of G is of type CQ | 0.75 | C |
| AP-3 | R6: C / G < M / W, so our share of WSJT-X's decodes falls with AP on | 0.80 | C |
| AP-4 | R2: B decodes at least 25 % of the CQ-type OpenWSFZ-only decodes | 0.55 | C |
| AP-5 | R2: B decodes at most 5 % of the "other"-type OpenWSFZ-only decodes | 0.75 | C |
| AP-6 | R0: A-only against B is at most 0.2 % of A's decodes | 0.70 | C |
| AP-7 | R5: A matches at least 97 % of the live WSJT-X NB log | 0.65 | C |
| AP-8 | §4.4: B's `ALL.TXT` carries no AP mark | 0.60 | C |

## 7. Not in this spec

- The PSK Reporter judge for "other"-type extras. The night's `psk_reports.jsonl` has 118 reports in all, too few for it; it needs a night recorded with a wide feed fetch.
- WSJT-X AP with a DX call set (types 3–6 need a QSO in progress, which a listening recording does not have).
- Any change to OpenWSFZ's AP stages, which waits on these numbers and the Captain.
- NQ (the quiet block) or other bands: one block first; the Captain decides whether more is worth a second playback.

## 8. Hand-off

- Architect → QA (this spec). QA does step 0 when convenient (no station, under 2 h), and step 1 only on the Captain's go.
- QA's tooling change (§3.2) gets a unit test and lands with the note in the next sprint PR.
- The Architect reads the note, scores AP-1..8, and recommends.
