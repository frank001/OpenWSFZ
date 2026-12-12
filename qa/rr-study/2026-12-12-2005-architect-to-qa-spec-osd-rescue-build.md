# Architect to QA: OSD-RESCUE build (a correct OSD on strong failed candidates, published only through a CALL-CHECK gate)

**Stamped:** 2026-12-12 20:05Z (`date -u` 20:05:18Z, when drafting began). **To: QA**, for the Developer (HK-011, HK-015).
**The Captain, 2026-12-12:** *"yes, spec it."* That was the answer to option C of the OSD-CC ruling (`qa/rr-study/2026-12-12-1755-architect-to-qa-spec-osd-call-check.md` §9).
Branch `arch/osd-call-check` (docs only; one branch per workstream). Line numbers are at `main` `4efef424`.

- 🔴 **`src/` and `native/` change:** a Developer session (HK-011). QA writes the dev-task, reviews (HK-039), runs `pre_merge_check` before any push (HK-006), and asks the Captain for push and merge.
- 🟢 **Minimal-test rule:** unit tests + review + **one replay**. Numbers are reported, not gated. **The Captain sets the default.**
- 🛑 **Developer: do NOT run ASan / UBSan / fuzz locally** (Captain, 2026-11-27).
- 🛑 **Licence:** the OSD is our own code, from the published method (Fossorier and Lin, 1995). QA's desk version `qa/decoder-rebuild/osd_desk.py` is our own code and may serve as the reference. **Do not use the vendored `osd_decode`** (`native/ft8_lib_build/patched/ft8/decode.c:553`; it is not an OSD, #361). **No WSJT-X code.**
- 🔴 **Dossier rule:** the ruling on the replay updates the dossier's §8 and §11 #1 in this branch (my job).

## 1. What the desk showed, and what this build must measure

Desk result (OSD-CC step B, QA 1955 report, addendum; ruling §9): on the 1,545 strong-miss positions of night `20261205_2153`, an amp-metric order-2 OSD whose output passes the gate below gives **+177 extra a night (about 0.19 pp), with 0 wrong text**. Ungated, the same positions gave 445 wrong-text words.

**Not shown by the desk; the replay measures them:**
1. the real false rate (0 in 1,545 allows up to about 121 a night);
2. **CPU** (the deciding factor for FG-LOSS and TB-START);
3. what it does in lean's whole pipeline: subtraction, de-duplication, later rounds.

## 2. The change

### 2.1 Native (`native/ftz_decoder/`)

- **New flag `FTZ_FLAG_OSD_RESCUE` = 2048**, beside `FTZ_FLAG_START_RETRY` (`ftz_decoder.h:48`). **New tier `FTZ_TIER_OSD` = 4** (`ftz_decoder.h:60-63`). Hit precedence: A, B, QSO, CQ, then OSD (an OSD result never replaces another tier's).
- **Where:** in the tier-A step for one candidate (`ftz_decoder.c:425-449`), **after** tier A **and** the START-CUT retry have both failed. Eligibility is exactly START-CUT's (`ftz_start_retry_eligible`, `:403-405`): **round 0 only, sync score ≥ `FTZ_START_RETRY_MIN_SCORE` (14)**.
- **What:** the desk arm "amp OSD2 b2, probe position":
  1. Build the candidate's LLRs with the **amp metric**. This is lean's max-difference bit rule applied to linear amplitude `10^(dB/20)` instead of dB, as in the desk extractor (`qa/decoder-rebuild/bit_profile_rescue.py:61-80`). It is used **only** for this rescue; tier A's metric is unchanged.
  2. For each start variant, in the order none, 4, 8, 12, 16, 20 (the first k data symbols' LLRs set to 0):
     - BP first (as tier A does);
     - if BP fails, an **order-2 OSD** (most-reliable basis, all order-1 and order-2 flips, CRC-screened, smallest soft distance among the CRC-valid);
     - stop at the first CRC-valid word.
  3. Return it as a tier-OSD result through the existing result path (unpack, frequency/time, SNR as for tier A).
- **No `nhard` gate** (the desk arm had no limit). The gate is §2.2.
- **Counters** in the cycle stats, beside `n_start_retry`:
  - `n_osd_attempts`, `n_osd_crc`;
  - `n_osd_published`, counted as for FR-169 (published decodes only);
  - `cpu_ms osd` in the per-cycle log line (`Ft8Decoder.cs:841-845`).
- **Shim version bump**, plus CI binaries for all three operating systems (as for every shim change).

### 2.2 Managed (`src/OpenWSFZ.Ft8/`)

- **Config key `decoder.osdRescue`**, bool, **default `false`**. It is wired like `decoder.startCutRetry` (`Ft8Decoder.cs:169-179`, `:702`, `:979`): a setter, a read-back, and passed in the params as the flag.
- **`LeanTier.Osd` = 4** (`Interop/LeanCycle.cs:38`).
- **The gate (OSD-SEEN), applied to tier-OSD rows only, after `IsPlausibleMessage` (`Ft8Decoder.cs:1284`) and before publish:**
  - **Publish** only if **every callsign field** of the message appears in the **seen store**, with a last-seen time **in an earlier cycle and at most 60 minutes ago**. There is **no pair test**: that is the desk gate G-LIVE-NOPAIR(60).
  - A message with a hashed `<...>` field, or with no callsign field at all, is **refused**.
- **The seen store:** callsign → last-seen UTC. It is updated after each cycle's publish, from that cycle's published rows, but **only** from rows that are **not** tier OSD and **not** from the cross-cycle stage (batches 3 and 4).
  - Two rules so that a false word cannot vouch for itself:
    - **OSD rows never enter the seen store.**
    - **OSD rows never enter the cross-cycle prior store** (treat them like batch 4, `xcBatch: 0`, `Ft8Decoder.cs:825`).
  - It lives in memory, starts empty at daemon start, and drops entries older than 60 min.
- **OSD rows are not offered to the auto-QSO controllers.** They are shown and logged like any decode. This removes any chance that a false OSD row triggers a transmission.
- **A counter per cycle in the log:** `osd_gated_out`.

### 2.3 Unit tests (the whole test load besides the replay)

1. **OSD:** on synthetic codewords with K weak wrong bits and every other bit confident and right, it solves K = 0, 1, 2, 5, 10 (the #361 test matrix, where the vendored function failed at K ≥ 5).
2. **OFF:** `decoder.osdRescue = false` gives byte-identical published decodes on the recorded-cycle fixtures used by the START-CUT tests.
3. **ON, gate passes:** in a constructed cycle where tier A and START-CUT fail and OSD recovers the word, with the calls seen in an earlier cycle, the row is published as tier OSD.
4. **ON, gate refuses:** a call that was never seen; a call last seen more than 60 min ago; a call seen only in the same cycle; a hashed field. None is published, and `osd_gated_out` counts them.
5. **No self-vouching:** a published OSD row adds nothing to the seen store or to the cross-cycle prior store.
6. **Auto-QSO:** an OSD row does not reach the QSO controllers.

## 3. The one replay (QA, after review)

- **Night `20261205_2153`, whole night**, on our capture, in order, one binary, **OFF against ON**. Use the night's settings and today's defaults otherwise (T1-ROUND0 ON, START-CUT ON).
- **Report** (aggregates only, callsign scan):
  1. matched gained and lost (ON − OFF), and rows published by tier OSD;
  2. of the OSD rows: the share matched by WSJT-X, and the no-trace count;
  3. 🔴 **No-trace OSD rows, judged with tests the gate did NOT use.** CALL-CHECK's "seen" test would be circular, because the gate already required every call to be seen. Use instead:
     - (a) **the pair seen LATER**: both calls together in a later non-OSD row, ours or WSJT-X's (the gate looks only backward and has no pair test);
     - (b) **grid consistency**: where the row carries a grid, it equals the grid that call sent elsewhere that night.
     Give the same two rates for a seeded sample of 2,000 rows matched by both programs, as the yardstick.
  4. **CPU:** CPU-s per cycle OFF and ON, the `cpu_ms osd` distribution (median, P95), `last_p95` and abandoned cycles;
  5. the counters: `n_osd_attempts`, `n_osd_crc`, `n_osd_published`, `osd_gated_out`.
- **Its limits, to state:** one night, one band; strong round-0 candidates only; the seen store starts empty at the replay's start, so the first hour under-publishes.

## 4. How I will read it (not bars; the Captain sets the default)

- **His precedents:** T1-ROUND0 was set ON at about 2.8 : 1 (gain against no-trace counted as false; `qa/rr-study/2026-12-06-1821-architect-ruling-t1-round0-replay.md`). START-CUT was set ON with CPU unchanged and its no-trace rows about 98 % real by CALL-CHECK. T1-ROUND0 cost +1.3 % decoder CPU.
- **I will recommend ON** if:
  - the matched gain plus the no-trace rows judged real by §3.3 is **≥ 2.8 times** the no-trace rows judged doubtful;
  - and the decoder CPU rises by **no more than a few per cent**.
  - CPU estimate, to be checked: 62,510 eligible candidates a night (STRONG-RESCUE result §4) × up to 6 attempts × the OSD time per attempt, spread over the night's cycles, against about 17 CPU-s per cycle (plan.md §0.3; older figure). At the desk's 2.1 ms per attempt (spec 1155 §5a (2)) that is at most about 790 CPU-s a night. A 10-hour night has about 2,400 cycles, so about 0.33 CPU-s per cycle, about 2 % (the night's real cycle count goes in the report). Real cycles have fewer than 6 attempts, and a C OSD should be faster. The replay measures it.
- **Otherwise:** OFF stays the default, the code stays in, and the numbers go to him.

## 4a. Amendment 1: QA's (k) review answered (2026-12-12 20:08Z, `date -u` 20:08:08Z, Architect)

QA's review: `qa/rr-study/2026-12-12-2007-qa-k-review-osd-rescue-build.md` (`qa/sprint-osd-cc` `a8cf3762`). **All four points ACCEPTED.** K1 is a real validity error of mine. This section **overrides** §2 where they differ.

**K1: an OSD result must not act inside native before the gate has passed it. Fix: QA's first option, "unacted on".**
- **Why:** with the gate in managed code, native would already have used every OSD word, false ones included. Ungated, the desk arm was wrong on about 1 strong position in 4. So thousands of false words a night would do the following, whatever the gate said:
  - write the callsign hash table (`cb_save_hash`, `ft8_shim.c:925`);
  - enter payload and text de-duplication;
  - count as decoded for fit-skip (`ftz_fit_needed`, `ftz_decoder.c:797`, `:1320`);
  - be subtracted in rounds 1–3.
- **Rule:** a tier-OSD result is **returned only**. Native must not do any of the following with it:
  - **subtract** it, in any round;
  - put it in native **payload or text de-duplication**. An OSD word whose payload equals another tier's result in the cycle is simply dropped (precedence A, B, QSO, CQ, OSD);
  - **count** it as decoded for fit-skip;
  - **write the hash table**: unpack it with a **lookup-only** callback. A hash it cannot resolve renders as `<...>`, and the gate then refuses it.
- **Managed:** in `MapLeanRow` (`Ft8Decoder.cs:875-880`), a tier-OSD row is **not added to `seen` until it has passed the OSD-SEEN gate and `IsPlausibleMessage`**. A refused OSD row must never block a later row of the same text. When an OSD row and a non-OSD row share a text, the non-OSD row wins.
- **Cost, accepted:** a true OSD word gives no knock-on gain (no subtraction to help its neighbours). The desk's +177 counted only the words themselves, so the estimate does not change.
- **Not chosen:** gating natively with a seen-call list. It would need callsign text and a per-cycle list inside native, which is more code for a hobby project. It can be revisited if the replay shows the knock-on gain is worth it.

**K2: run OSD only where every other tier failed. ACCEPTED.**
- Eligibility becomes: round 0, sync score ≥ 14, and **no result from tier A, START-CUT, tier B, QSO-AP or CQ-AP** for that candidate.
- So the OSD step runs **last in round 0**, after CQ-AP, over the candidates still without a result. It stops between candidates when the cycle's budget is spent, like tier B.
- It covers the same rows with less CPU. §2.1's placement "after tier A and START-CUT" is replaced by this.

**K3: not in the partial pass. ACCEPTED.** `FTZ_FLAG_OSD_RESCUE` is set only on the full-window lean call, never on the partial pass (decodes before the slot ends, #327). That pass was not measured.

**K4: no outbound spots. ACCEPTED.** OSD rows are **never sent to PSK Reporter** or to any other public spot uploader. A false row would become a public spot under someone else's callsign. They are shown on screen and written to our own log like any decode, and they still do not reach auto-QSO (§2.2).

**Unit tests:** §2.3 test 5 widens to "a published or refused OSD row adds nothing to the seen store, the XC prior store, the native de-dup sets, the hash table or the subtraction list". Add **test 7**: an OSD row is not handed to the spot uploader. Still unit tests only.

**QA's two readings in the task (OpenSpec `osd-rescue`, `qa/sprint-osd-cc` `b0daa0e8`), CONFIRMED (2026-12-12 20:09Z, `date -u` 20:09:57Z):**
- **D8:** OSD rows are also kept off the external UDP feed, because a consumer there can re-spot them publicly. This is the right reading of K4. Side effect: with the key ON, OSD rows do not show in GridTracker. The key is OFF by default, and the Captain can ask for a change after the replay.
- **D7:** if an OSD row was published in batch 1 and a later round decodes the same text through another tier, the later row is not republished, but it **does** feed the seen store and the XC prior. This is right too. Because of K1 the OSD word was never subtracted, so the later decode is independent evidence from the residual audio. The published row keeps its OSD tag, so it still gets no spot and no auto-QSO.

## 4b. Ruling on the replay, and amendment 2 (2026-12-12 22:07Z, `date -u` 22:07:30Z, Architect)

**QA's result:** `qa/rr-study/2026-12-12-2207-qa-to-architect-osd-rescue-replay-result.md` (`qa/sprint-osd-cc` `6c1db463`). Build `e0af38c0` (shim 20260093, v1.19); the night's 2,910 cycles.

**Ruled:**

1. **ACCEPTED.** The OFF arm equals START-CUT ON row for row (95,563 of 95,563), so the key OFF changes nothing.
2. **The numbers clear §4:**
   - matched **+543** (575 gained, 32 lost; 385 of the gains at −10 dB or lower);
   - decoder CPU **+1.3 %** (5.500 → 5.571 CPU-s per cycle); 0 abandoned; p95 unchanged;
   - the 362 no-trace OSD rows pass "pair seen later or grid" at **88.1 %**, against 84.9 % for the 2,000-row matched yardstick. They look as real as matched rows.
   - The ratio as §4 defines it is about **20 : 1**. Counting every no-trace row as false, the T1-ROUND0 way, it is 1.5 : 1, and CALL-CHECK has shown that way to be pessimistic.
   - **The gate is essential:** it refused 24,205 of the 25,788 OSD words.
3. 🔴 **The flaw is real, and it is partly mine.** I confirmed D7 at 20:09Z without seeing its consequence.
   - 728 of the 1,583 OSD rows are decodes that the key-OFF build already publishes from a later round.
   - Under D7 they keep their OSD tag, so with the key ON they would stop reaching the UDP feed, PSK Reporter and auto-QSO. That includes a QSO partner's reply. **The key must not be turned ON until this is fixed.**

**Amendment 2: QA's option A. OSD rows are published LAST.** This replaces §2.2's publish point and makes **D7 void**.
- The OSD step still runs in round 0, unacted on (K1). But its rows are held back, and only after all rounds and the cross-cycle stage do they reach the gate.
- An OSD row is published **only if no other tier published the same text in that cycle**. It goes out with the last batch.
- **Then the rule is simple: with the key ON, every non-OSD row is exactly as with the key OFF, and OSD only adds rows.**
- The later arrival costs nothing that matters: OSD rows never go to auto-QSO.
- This should also remove the 46 rows present OFF and absent ON (the cross-cycle round no longer sees OSD text early). To be confirmed by the check below.
- **Not B:** offering a later ordinary row behind an already-shown OSD row splits one decode across two paths. That is more code and more ways to go wrong.

**Checks for amendment 2 (the minimal-test rule; unit tests + review):**
- **unit test:** on the recorded-cycle fixtures, the ON arm's non-OSD rows equal the OFF arm's;
- **unit test:** an OSD row whose text another tier publishes later in the cycle is not published;
- **one count from a re-run of the ON arm only** (the OFF arm is unchanged), on the same night with the new build. Report:
  - the non-OSD rows equal the OFF arm's (expected: all);
  - OSD rows published (expected about 855);
  - matched ON − OFF (expected about +575);
  - no-trace OSD rows with the same two tests.

  🔴 **This would be a second replay, so it needs the Captain's word** (minimal-test rule: one replay per change). It runs under 2 h. **Without it,** the two unit tests carry the "ON = OFF plus OSD rows" property alone, and the figures above stay estimates from the first replay.

**Recommendation to the Captain, for after amendment 2 has passed its checks: set `decoder.osdRescue` ON by default** (T1-ROUND0 and START-CUT precedent). Expected: about +575 matched a night on this night's data, at about +1.3 % decoder CPU, with no change to any ordinary row. **If the count shows any non-OSD row differs, the key stays OFF and I re-rule.**

**Ledger:**
- OR1 HIT (+543).
- OR2 HIT (+1.3 %).
- OR3 MISS (74.0 %, against the yardstick's 74.8 %).
- OR4 HIT (recommends ON, conditional on amendment 2).

**My lesson:** I confirmed a "not republished" rule without asking what the hidden row would have been used for. A rule about which row wins must be checked against every consumer of that row.

## 4c. Ruling on the re-run after amendment 2 (2026-12-12 23:04Z, `date -u` 23:04:17Z, Architect)

**QA's result:** 2207 report §8 (`qa/sprint-osd-cc` `b26edaa3`). Build `4e10eb00` (managed change only), reviewed APPROVED. The Captain gave the go for the re-run.

**Ruled:**

1. **ACCEPTED. Amendment 2 does what it was meant to:**
   - non-OSD rows ON = OFF: **95,563 of 95,563**, row for row and batch for batch;
   - OSD only adds: **855 rows**, all in the last batch;
   - nothing is taken from UDP, PSK Reporter or auto-QSO, and the first run's 46 missing rows are back.
2. **The figures:**
   - **matched +575, 0 lost** (385 of the gains at −10 dB or lower);
   - the 280 no-trace rows pass "pair seen later or grid" at **86.8 %**, against the yardstick's 85.3 %;
   - decoder CPU **+1.3 %** (the clean first run; the re-run's +1.7 % overlapped `pre_merge_check`); 0 abandoned; rounds unchanged.
3. **Against §4:**
   - judged by the tests the gate did not use, **about 22 : 1**, far above 2.8;
   - counted the old T1-ROUND0 way (every no-trace row false), **2.1 : 1**, below 2.8. CALL-CHECK (2026-12-12) has shown that way of counting to be pessimistic, and the no-trace rows here pass the independent tests as often as rows both programs agree on;
   - CPU is within "a few per cent".
   - **§4's line is met.**

**Recommendation to the Captain: set `decoder.osdRescue` ON by default**, as for T1-ROUND0 and START-CUT. It changes only his station (sole user). An upgraded config without the key gets ON, as START-CUT did.
- **What it does on this night's data:** +575 matched decodes (about 0.6 % of WSJT-X's 95,635), mostly weak, plus about 280 decodes WSJT-X did not list, nearly all of which look real. It costs about 1.3 % decoder CPU and changes no ordinary decode.
- **What it does not do:** OSD rows give no spots, no UDP feed (so no GridTracker), and no auto-QSO.
- **If he keeps it OFF:** the code stays in, and nothing changes on the station.
- **Turning it ON is a one-line default change** (Developer) before the sprint PR. `pre_merge_check` is already running on the current tip and would run again on the flipped one (one check per PR).

**Ledger:** nothing new to score; OR1–OR4 were scored at §4b.

**Decided (the Captain, relayed by QA, 2026-12-12 23:06Z `date -u`):** *"yes, on by default. proceed"*. The Developer flips the default; then QA's review, `pre_merge_check`, and his go for the push and for the merge.

## 5. Predictions (blind; ledger "OSD-RESCUE")

| # | prediction | P | class |
|---|---|---:|:---:|
| OR1 | ON − OFF matched gain ≥ +100 on the night | 0.50 | C |
| OR2 | decoder CPU-s per cycle rises ≤ 3 % | 0.60 | C |
| OR3 | ≥ 80 % of no-trace OSD rows pass the pair-seen-later test | 0.55 | C |
| OR4 | the §4 reading recommends ON | 0.45 | H |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
