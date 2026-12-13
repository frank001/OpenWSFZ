# QA to Architect: T1-DESK result (the round-0 tier-B F1b gate), night 20261205_2153

**Stamped:** 2026-12-06 16:30Z (`date -u` 16:30:29Z at the start of writing). **To:** Architect. **Captain's go:** "proceed" (2026-12-06, after the Architect put the route to him).
🔒 Aggregates only (HK-037 / NFR-021): message text was read and compared inside `sm_lean_t1desk.py` and never printed or written. One night, one band, never pooled. **No bars; the Captain decides from the numbers.**

## 1. What was done, and the HK-022 deviation

Population: **all 1,365 round-0 candidates of the whole-night probe that were dropped by the tier-B T1 gate** (`FTZ_PO_GATE`, gate `FTZ_PG_F1B`; probe level, `runs\P-OWS-probe.tsv`). For each: native tier B as lean runs it (V3, then the four-set walk) at the probe row's (frequency, time) on our original audio, through `ft8_coherent_fallback_sets_at`; the payload tier B would publish is V3's CRC-valid output, else the walk's. It is unpacked to text with the same DLL (empty hash table; hash tokens normalised on both sides) and compared with the WSJT-X rows of that cycle. Script `qa/decoder-rebuild/sm_lean_t1desk.py`.

**HK-022 deviation (stated, as agreed with the Architect):** the payload extraction uses the **older pinned build** `lc-base\bin_fg\libft8.dll` (sha256 `0ef023d55a38…`, shim 20260083), not the night's DLL (`9c7df0ba…`, shim 20260088), because the night's DLL no longer exports `ft8_coherent_fallback_sets_at` (removed with the classic decoder). Justification: `native/ft8_lib_vendor/refine/coherent_fallback.c` is unchanged since 2026-10-24 (`ea2c1d14`, before that build), and QA's pilot on the night's own probe rows reproduced a CRC-valid payload for **198 of 200** tier-B-published controls (99 %) and **1,350 of 1,365** of these drops (98.9 %). The two exports first proposed (`ft8_coherent_llr_at` + `ft8_ldpc_decode_llrs`) reproduce **0 of 200** controls at any time shift and were not used.

**What is not available:** F1b itself (it needs the cycle's reference frequencies). The split is by the probe's sync score (quartiles of the 1,365: cut at 22 / 25 / 29) and, where a WSJT-X row matches, by WSJT-X's SNR.

## 2. (b) All 1,365 drops

Classes (exclusive, in order): NOT-REPRODUCED; MATCH-AT-POSITION (the payload text equals a WSJT-X row of the cycle within 6.25 Hz and 0.16 s of the candidate, WSJT-X DT + 0.70 s = probe time); MATCH-ELSEWHERE (equals a WSJT-X row of the cycle outside that window); NONE (equals no WSJT-X row of the cycle).

| class | rows | share |
|---|---:|---:|
| **MATCH-AT-POSITION** | **1,319** | **96.6 %** |
| MATCH-ELSEWHERE | 1 | 0.1 % |
| **NONE** | **28** | **2.1 %** |
| **NOT-REPRODUCED** (QA's own line) | **17** | 1.2 % |

(The pilot counted 15 drops with no CRC-valid payload; this run counts 17 because it also needs the payload to unpack. The two extra are not separated here.)

By the probe's sync-score quartile (lowest to highest): MATCH-AT-POSITION 390 / 299 / 348 / 282; NONE 15 / 5 / 3 / 5; NOT-REPRODUCED 6 / 6 / 2 / 3; MATCH-ELSEWHERE 1 / 0 / 0 / 0. Over half of NONE (15 of 28) sits in the lowest quartile.

**Of the 1,320 matching rows, did lean already publish that message in the cycle?** (our replay rows, same key)

| WSJT-X SNR of the matched row | lean already published it (a duplicate: no loss) | **lean did NOT publish it** |
|---|---:|---:|
| above 0 dB | 669 | **113** |
| −10 to 0 dB | 436 | **61** |
| −10 dB or lower | 28 | **12** |
| (MATCH-ELSEWHERE, above 0 dB) | 1 | 0 |
| **all** | **1,134** | **186** |

So **1,134 of the 1,320 matching drops (86 %) are the same message lean published from another candidate** (a duplicate, which the DR-3 text rule would remove anyway), and **186 are messages WSJT-X decoded that lean did not publish at all**: 113 above 0 dB, 61 between −10 and 0 dB, 12 at −10 dB or lower. That is **0.19 % of WSJT-X's 95,635 rows** on the night, and a ceiling for what the gate costs: removing it would also admit the NONE rows and the 17 not reproduced.

## 3. (a) The 147 GATED targets of the probe level

For each of the 147 B-DECODER rows that the probe level classed GATED (the same precedence as `sm_lean_probe.py`): does the reproduced payload render **exactly that target's WSJT-X text**?

| WSJT-X SNR band | payload renders exactly WSJT-X's text | payload is a different text | n |
|---|---:|---:|---:|
| above 0 dB | 90 | 2 | 92 |
| −10 to 0 dB | 42 | 13 | 55 |
| **all** | **132 (89.8 %)** | **15 (10.2 %)** | **147** |

The 15 are CRC-valid payloads at a position where WSJT-X decoded a **different** message: wrong decodes (or a decode of a different overlapping message). 13 of the 15 are in the weaker band.

## 4. Reading (no ruling, no bar)

1. **The gate drops mostly real messages, but mostly ones lean already has.** 96.6 % of the drops are a message WSJT-X decoded at that position; 86 % of those are duplicates of a decode lean published. The net miss it causes is **186 messages over the night** (0.19 % of WSJT-X's rows; 132 of them are the strong misses of (a)).
2. **What the gate buys:** at most **28 NONE + 17 not-reproduced** rows (3.3 % of the drops). The 15 wrong payloads among the 147 targets are CRC-valid texts that differ from WSJT-X's at that position; I expect most of them to be among the 28 NONE but did not verify that row by row (a different payload could equal another WSJT-X row inside the window and count as a match in (b)). **A NONE row could still be a real signal WSJT-X missed** (which lowers the false count), and a wrong payload that happens to equal another WSJT-X row in the window is counted as a match (which raises it). So 28 is a central figure for the false decodes the gate keeps out, not a bound either way.
3. **Order of magnitude if T1 were removed or raised:** about **+186 correct messages against roughly +28 wrong ones** (the NONE rows, with the caveats in 2) over a 12.1 h night on one band, i.e. about 6.6 correct per wrong one, after the duplicates are removed. This is a direction, not a prediction: raising T1 only partly would admit a part of each. It needs its own replay with the gate changed (a native or parameter change; T1 is compile-time) and a false-decode count against WSJT-X, in the same way as the earlier arms.
4. **The F1b value is the missing variable.** With F1b per drop, the true shape (how many correct and wrong messages each T1 threshold would pass) is readable directly. The score split is only a proxy.

## 5. Limits

One night, one band. Older-pin payloads (the deviation above), reproduced for 98.9 % of the drops. The comparison is by text (hash tokens normalised), so a payload that unpacks to the same text as a different WSJT-X row would count as a match. "Lean already published this message" uses the replay's published rows, not the live ones (they agree to 99.75 %, V1).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
