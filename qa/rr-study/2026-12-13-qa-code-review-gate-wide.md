# QA code review: GATE-WIDE harness

Reviewed-commit: 8d5f7aa6898d5188f49a586dc964a25647da6ecd

Verdict: APPROVED

A self-review. File: `qa/rr-study/bit-metrics/gate_wide.py`. Python only; no `src/` or `native/` change, no build, no replay. The Captain's go: "go" (2026-12-13), to "build the harness and run GATE-WIDE".

Checked against spec `2026-12-13-1434` with amendment 1 (`7e0e79a1`):
- **§1:** P-WEAK and P-STRONG exclude outcomes 8, 10 and 16; the counts are asserted on a full run.
- **§2:** W-AMP = shipped waterfall, amp LLRs (`bit_profile_rescue.extract`), `ftz_test_osd_rescue`; W-COH = `ftz_test_osd` on the reference library's V3 LLRs. The gate follows `OsdSeenGate.cs` (fields, hashed field refuses, earlier cycle, 60 min, record after judging), with `IsPlausibleMessage`; the store holds plausible non-OSD probe results.
- **§3:** C+ by (cycle, message); V-SIGN; C-GATE. All printed before any arm; a failure exits.
- **§4:** gated NEW-NW judged by T-PAIR / T-GRID only; NJ for three-call rows and rows no test applies to; half-real out of G. Ungated rows under both judges.
- **§5, §6:** gate reach by position set; CPU single process against the shipped median.
- **HK-037:** texts only under `_qa-scratch\gate-wide`; the committed JSON has counts only.

Where the harness departs from, or completes, the spec:
- **OLD excludes the probe's OSD words.** §4 says "live `ALL.TXT` ∪ probe results", but the probe results hold native's **ungated** OSD words: with them in, every gate-refused word at P-STRONG would be OLD and §5 could not be answered. OLD = live `ALL.TXT` ∪ probe non-OSD results. G words that are also a probe OSD word are counted on their own.
- **A row with a grid whose sender gave no other grid** has no T-GRID; with no T-PAIR either it is NJ.
- **CRC (amendment 1 point 4):** `ftz_osd_decode` already returns only CRC-14-valid, non-zero words (`ftz_osd.c`, step 4), so QA's (k) point 4 was wrong. The harness asserts the CRC with the library's own check instead of filtering.
- **CPU** times the native call only; the amp-LLR build (a 58 × 8 table) is not included.

**Second review, after the first 40-cycle smoke run (first reviewed at `53d8e3c6`).** C+ failed at 82 %: every miss was a word the harness produced but the reference library could not render (RTTY Roundup, DXpedition: types added after it was built, shim 20260089/91). Those two types now get their text from the shipped decoder itself (the payload synthesised as a clean signal and decoded; no build); 200 words of other types go the same way as a control. V-SIGN is now split into "no word" and "another word". No bar, position, arm or judge changed.


**Third review, amendment 2 (`85a394ab`), after the Captain's second "go".** Added: the `flip` step (negated V3 LLRs at the same `walk_set` 0 positions, asserted equal in number); V-SIGN = same word ≥ 90 % and flipped same ≤ 1 %; C-GATE (a) stops, (b) does not. For (b), "replay-refused" is read literally (refused by plausibility or the seen test, and in that cycle's live `ALL.TXT`), with the part another tier published shown beside it; fixed before its value was computed. The arm code and the words on disk are unchanged.
