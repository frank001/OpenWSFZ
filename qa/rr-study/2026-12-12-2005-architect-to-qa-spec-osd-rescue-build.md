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

## 5. Predictions (blind; ledger "OSD-RESCUE")

| # | prediction | P | class |
|---|---|---:|:---:|
| OR1 | ON − OFF matched gain ≥ +100 on the night | 0.50 | C |
| OR2 | decoder CPU-s per cycle rises ≤ 3 % | 0.60 | C |
| OR3 | ≥ 80 % of no-trace OSD rows pass the pair-seen-later test | 0.55 | C |
| OR4 | the §4 reading recommends ON | 0.45 | H |

🤖 Generated with [Claude Code](https://claude.com/claude-code)
