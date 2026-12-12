# QA code review: START-CUT retry (#347), before `pre_merge_check` and the replay

Reviewed-commit: 7ddbc2c517d01f3f00b47bef8a70a12d0b34abdd

Verdict: APPROVED. No defect found. The replay (spec §3) decides the default.

**Read:** the whole source diff (`native/`, `src/`) against spec `2026-12-12-1310` and `openspec/changes/start-cut-retry`; the Ft8 and Config tests; the version and requirement lines. Not read line by line: the Web API test; the rebuilt binaries (the pre-merge gates check their versions).

| point | finding |
|---|---|
| R1 / D2 | tier A is refactored into extract + `ftx_tier_a_llr` with the same body; the retry zeroes bits `0..3n-1` on a copy, before the guard and normalisation, as on the desk |
| round 0 only | `cyc.round` is set every round; eligibility needs round 0. The cross-cycle call also passes the flag but runs as round 1, so it cannot retry |
| flag off | nothing but the eligibility test is added to the path; the Developer's old-against-new DLL comparison was not repeated by QA (the replay's OFF arm checks it against the kept run) |
| count | raised per published result and lowered when de-duplication replaces one |
| config | default false; both round-0 call sites; no positional `DecoderConfig` caller exists, so the new parameter's position shifts nothing |
| T2 | asserts both halves: intact decodes, cut fails with the flag off, cut decodes with it on |

**Developer's deviations, accepted:** T2 runs with tier B off (with it on, the coherent fallback decodes that signal unaided); the all-zero guard is unreachable behind `bp_decode`'s own refusal and is kept as a second guard; `startRetry=` appears in the log line only when asked for; three shifted line numbers in the shim's state manifest; T3 tests the pure eligibility function.

**For the replay report (behaviour, not defects):**
1. The retry runs before tier B, so a candidate the retry decodes is never tried by tier B. A wrong retry word could cost a true tier-B decode; the OFF/ON "lost" count shows it.
2. A retried word is treated as any tier-A decode: it is subtracted in later rounds and can seed the cross-cycle prior.
3. T2's finding suggests tier B already recovers clean synthetic late starts; the retry's gain comes only from rows where both fail.
4. `n_start_retry` can include a retried copy that replaced a plain decode of the same message: an upper figure. The OFF/ON matched difference is the gain.
