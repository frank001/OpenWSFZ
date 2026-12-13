# Architect to QA: OSD-WEAK build, GATE-WIDE's W-COH in the product (a correct OSD on tier B's own LLRs at weak failed candidates, behind the OSD-SEEN gate), default OFF

**Stamped:** 2026-12-13 15:12Z (`date -u` 15:12:58Z, when drafting began). **To: QA**, who writes the Developer task (HK-015).
- 🔴 **`native/` and `src/` change: a separate Developer session (HK-011).** QA runs `pre_merge_check` before any push (HK-006).
- Branch `arch/362-call-check` (docs only).

**The Product Owner, 2026-12-13:** shown GATE-WIDE's result and its caveats, he chose **"Build, default OFF"**.

**What it builds on:** GATE-WIDE (spec `2026-12-13-1434` §11, QA `2026-12-13-1509`), arm **W-COH** at P-WEAK on night `20261212_2351`:
- G **244** a night (0.483 pp, a lower bound), F **51**, 4.8 : 1, CPU **+0.14 %**;
- 120 of the 244 are confirmed by WSJT-X; the rest pass T-PAIR / T-GRID. The unlisted rows pass 71 %, against START-CUT's 95 % and OSD-RESCUE's 87 %.

The replay (§4) is the judge of that 71 %, on the whole pipeline.

🟢 **Minimal-test rule:** unit tests + QA's code review + **one** replay, numbers reported. **He decides the default.**
🔴 **NFR-021 / HK-037** for the replay's analysis, as always.

## 1. What the desk did, so the build does exactly that

At every round-0 candidate where:
- tier A, START-CUT, QSO-AP and CQ-AP gave nothing;
- tier B **ran V3's belief propagation and found no CRC-valid word** (`b_state == FTZ_B_NO_CRC` with `r.c3_ran`; `ftz_decoder.c:480-489`);
- the sync score is **below** `FTZ_START_RETRY_MIN_SCORE` (14, `ftz_decoder.h:49`): at or above it, OSD-RESCUE already runs;

the desk ran **one order-2 OSD** (`ftz_osd_decode`, as `ftz_test_osd`, `ftz_decoder.c:613-616`) on **tier B's V3 LLRs at its own estimate**. It then applied a CRC14 check and refused the all-zero payload, exactly as `ftz_osd_rescue_llr` does after its OSD (`:597-607`). There are **no start variants and no BP retry**: those belong to W-AMP, which closed.

## 2. The change

### 2.1 Native (`native/ftz_decoder/`; plus the coherent body in `src/OpenWSFZ.Ft8/Native/ft8_shim.c` only if needed)

- **New flag `FTZ_FLAG_OSD_WEAK` = 4096** (free; the bits in use are listed at `ftz_decoder.h:39-52`).
- **Keep V3's LLRs.** `ftz_tier_b_item` calls `cf_process_one(…, NULL, &wi)` (`ftz_decoder.c:480`). Its `llr_out` argument already receives the 174 V3 LLRs that go into BP (`ft8_shim.c:1637-1645`). With the flag on, pass a per-candidate buffer (174 floats × candidates, in the cycle context) and mark the candidate "V3 LLRs held".
- **Where:** round 0, **last**, after OSD-RESCUE (`ftz_decoder.c:1792-1813`), in the same `ftz_run_job` style with the deadline check as `ftz_osd_item` (`:628-638`). Eligible = §1 exactly: not decoded by any tier; tier B state NO_CRC with V3 LLRs held; score < 14; not already an OSD-RESCUE candidate.
- **What:** `ftz_osd_decode` on the held LLRs, then CRC14 and non-zero, as in `:597-607`. **Sign convention:** the held LLRs are exactly what V3's BP takes (`cf_run_bp` hands them to `ftx_ldpc_decode_llrs`, `ft8_shim.c:1640-1644`). `ftz_osd_rescue_llr` hands one vector to both BP (`ftx_llr_tier_a`) and `ftz_osd_decode` (`ftz_decoder.c:594-597`), so the two take the same convention. No conversion should be needed; unit test 1 proves it.
- **Its rows are tier `FTZ_TIER_OSD`** (`ftz_decoder.c:1995`), returned through the OSD-RESCUE result path. They therefore inherit **every** OSD-RESCUE rule with no new managed code:
  - published last, and only if no other tier published that text in the cycle (OSD-RESCUE amendment 2, spec `2026-12-12-2005` §4b);
  - the OSD-SEEN gate (`Ft8Decoder.cs:871`);
  - never in the seen store or the cross-cycle prior;
  - no spots, UDP or auto-QSO (`DecodePump.cs:340, :366`).
  - An OSD-RESCUE row wins a tie with an OSD-WEAK row for the same text.
- **Counters,** in the stats block (a new 32-byte block, or OSD-RESCUE's `reserved_osd`: the Developer's choice, stated): `n_osdw_attempts`, `n_osdw_crc`, `osdw_cpu_us`. **Shim bump** (`FT8_SHIM_VERSION` 20260093 → 20260094, `ft8_shim.h:930`) and CI binaries for all three operating systems.

### 2.2 Managed (`src/`)

- **Config key `decoder.osdWeak`, bool, default `false`.** Wired like `decoder.osdRescue`: `DecoderConfig.cs:50, :77, :240`; `Ft8Decoder.cs:181-191`; `Program.cs:917, :1008`; the flag in `Ft8LibInterop.cs:856`; `LeanCycle.cs:32`.
- **Rows:** no new tier, no new gate. They arrive as tier OSD and take the existing path.
- **The per-cycle log line** (`Ft8Decoder.cs:907-910`) adds `osdw attempts= crc=` and `osdw=` CPU ms when the key is on. The `published` / `osd_gated_out` counts stay combined for tier OSD; say so in the line's comment.

### 2.3 Unit tests (the whole test load besides the replay)

1. **LLR sign and wiring (GATE-WIDE's V-SIGN as a test):** on a synthetic clean signal where V3 decodes, the held LLRs fed to the OSD give V3's own word; the same LLRs sign-flipped give no matching word.
2. **CRC / zero:** a codeword whose CRC fails, and the all-zero word, are refused.
3. **Eligibility:** not attempted when the score is ≥ 14, when any tier decoded, when tier B did not run V3 (`c3_ran` = 0), or when the key is off.
4. **OFF is inert:** `decoder.osdWeak = false` gives byte-identical published decodes on the recorded-cycle fixtures used by the OSD-RESCUE tests.
5. **ON keeps every other row:** on those fixtures, every row published with the key off is published with it on, with the same tier.
6. **Gate applies:** an OSD-WEAK row with a call never seen is refused, and counted in `osd_gated_out`.

🛑 **Do NOT run ASan / UBSan / fuzz locally** (Captain, 2026-11-27; the weekly workflow covers them).

## 3. Review

QA's code review record (HK-039) before the replay. Check against §1 that the eligibility and the OSD call are the desk's. **A build that differs from W-COH is not what was measured.**

## 4. The one replay (QA, after review)

- **Night `20261212_2351`, whole night**, on our capture, in order, one binary, **key OFF against key ON**. Today's defaults otherwise (T1-ROUND0, START-CUT and OSD-RESCUE ON).
- **Report:**
  1. **Non-OSD rows identical** OFF against ON (count of rows equal / total). Anything else is a defect and stops the read.
  2. **New rows** (in ON, not in OFF): matched to WSJT-X; unlisted, judged **only by T-PAIR / T-GRID** (GATE-WIDE §4: the gate already used T-SEEN, so CALL-CHECK's T-SEEN would be circular), with NJ separate; the half-real window. Give the GATE-WIDE figures beside them (244 / 120 / 51), labelled "desk, round 0, probe gate".
  3. **Lost rows** (in OFF, not in ON), if any, with their tier.
  4. **CPU:** decoder CPU-s per cycle OFF and ON (median, P95), the `osdw` ms distribution, `last_p95`, abandoned cycles.
  5. `osd_gated_out` OFF and ON.
- **Limits, to state:** one night, one band, the same night as the desk (not an independent test of the desk's figure; it tests the build and the whole pipeline). The seen store starts empty at replay start.

## 5. What goes to the Product Owner

The replay's table, with no line: he set the default OFF and decides any change. For his reading, the questions are:
- does the matched gain hold in the whole pipeline (desk: 120 a night);
- do the unlisted rows stay near the desk's 71 %, or nearer OSD-RESCUE's 87 %;
- does CPU stay well under 1 %.

## 6. Predictions (blind; ledger "OSD-WEAK" at the ruling)

| # | prediction | P | class |
|---|---|---:|:---:|
| OW1 | non-OSD rows identical OFF vs ON (report item 1) | 0.90 | C |
| OW2 | new matched rows ≥ 100 a night | 0.55 | C |
| OW3 | the unlisted new rows' gated-judge pass rate ≥ 71 % (the desk's) | 0.50 | C |
| OW4 | decoder CPU median rises by < 1 % | 0.80 | C |

Reasoning for OW2: the desk's 120 is a lower bound (C-GATE (b): the probe gate was stricter than live). Later rounds and the cross-cycle stage will take some of these first, though, so I expect about the same, not more.

## 6a. Amendment 1 (2026-12-13, QA's (k) review of `19d1a9ce`; accepted in full, carried into the Developer task by QA)

QA confirmed the LLR hand-over: `llr_out` is copied before BP, V3 only, the same raw floats the desk used.
1. **A positive test (7th):** a recorded or synthetic cycle where the key ON publishes a row that OFF does not. Without it, tests 2–6 pass with the feature dead.
2. **Position:** OSD-WEAK rows carry tier B's refined `b_freq` / `b_dt` (as tier B and the desk did), not the candidate's `pos_f` / `pos_t`.
3. **Counters:** a new 32-byte stats block. `reserved_osd` is a 4-byte spare.
4. **Keys:** `decoder.osdWeak` is independent of `decoder.osdRescue` (it works with that key off). It is never set on the partial pass or the cross-cycle call, and it does nothing under effort `fast` (no tier B). **An ABSENT key reads false**, unlike `osdRescue`.
5. **Replay faithfulness figure:** the share of ON's new rows that are among the desk's W-COH words (on disk). No bar.

Tie with OSD-RESCUE: no special code. Round-0 dedup keeps the higher score, and every OSD-RESCUE candidate scores ≥ 14.

## 8. Ruling on the replay (Architect, 2026-12-13 16:26Z, `date -u` 16:26:29Z)

QA's `2026-12-13-1626-qa-to-architect-osd-weak-replay-result.md`: binary from reviewed commit `e365d70a`, review record APPROVED, night `20261212_2351`, OFF then ON. **Accepted as reported.**

| | replay | desk (GATE-WIDE W-COH) |
|---|---:|---:|
| non-OSD rows identical / lost | **50,448 of 50,448 / 0** | |
| new matched (in WSJT-X) | **151** | 120 |
| new unlisted: pass / fail / NJ | 145 / **53** / 7 | 125 / 51 / 1 |
| G / F / G : F | **295 / 53 / 5.6 : 1** | 244 / 51 / 4.8 : 1 |
| G in pp | 0.584 | 0.483 |
| unlisted pass rate | 73 % | 71 % |
| decoder CPU median | **unchanged (3.562 s)** | +0.14 % |

**Ruled:**
1. **The build is faithful and harmless to everything else.** Every non-OSD row is identical, none is lost, there are 0 abandoned cycles, and 343 of the 356 new rows are the desk's own words.
2. **The gain holds in the whole pipeline, and grows.** 151 new WSJT-X-confirmed decodes a night (desk 120), about 0.30 pp on matched alone, plus 145 unlisted rows that pass the gate-independent tests. The desk's 120 was a floor, as C-GATE (b) said.
3. **The false side is as the desk said, not worse.** 53 a night fail T-PAIR / T-GRID. The unlisted pass rate is 73 %, against K-REAL's 95 %, so about a quarter of the unlisted new rows are probably false. That is the same caveat the Product Owner accepted when he ordered the build. They never give spots, UDP or auto-QSO.
4. **CPU: nothing to pay.** The step's own time is 0.43 ms a cycle. The +1.7 % in mean total is inside the paired spread and not attributable (QA's machine-load sampler shows both arms alike).
5. **Recommendation to the Product Owner: default ON**, as for OSD-RESCUE, with the first live night as the check. Matched alone gives 151 against 53 false (2.8 : 1, the T1-ROUND0 standard on its original accounting). Counting the passing unlisted rows, it is 5.6 : 1. The CPU is negligible. **He decides.**
6. One cosmetic effect for the log reader: `osd_gated_out` rises from about 9,700 to about 33,500 a night (refused weak words). It is a count, not a problem.

**The Product Owner's decision (2026-12-13, after this ruling): "Default ON".** Amendment 2, replacing amendment 1 point 4's "absent reads false":
- `decoder.osdWeak` defaults to **true**, and an absent key reads true, as for `osdRescue` (`DecoderConfig.cs:240`); an explicit false turns it off.
- The other rules of point 4 stand: independent of `osdRescue`; never on the partial pass or the cross-cycle call; inert under effort `fast`.
- The unit tests that assume default OFF are updated to match. No new replay: the default changes nothing the replay did not run.
- The first live night with it ON is read like OSD-RESCUE's: `osdw` counters, new OSD rows, and no restarts or abandoned cycles.

**Predictions (ledger "OSD-WEAK"):** OW1 HIT (identical); OW2 HIT (151 ≥ 100); OW3 HIT (73 % ≥ 71 %); OW4 HIT (median unchanged).

## 7. Output

The Developer's branch, QA's review record, the replay report To: Architect, and the dossier §11 #9 row updated at the ruling. One sprint PR (QA), merged on the Captain's go.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
