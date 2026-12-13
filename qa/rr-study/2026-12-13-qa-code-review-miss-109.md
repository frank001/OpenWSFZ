# QA code review: MISS-109 split script

Reviewed-commit: 51e76674c43feb496847dbcdaf99467b712734db

Verdict: APPROVED

A self-review. File: `qa/rr-study/bit-metrics/bm_miss109.py`. Python only; no `src/` or `native/` change, no build.

Checked against ruling 2026-12-13-1135 §5:
- Rows are the P-W block outputs that are right, new, pass F1b <= T1 and the text filter, and that V3/C1/J2/J3/N1 also give at the same position. The metric export is re-run on those positions only, because `bm_pw_overlap.py` saved counts and not identities.
- The classes are exclusive, in the ruling's order, bounds inclusive. Round 0 and residual rounds are classified separately; residual candidates outside every patch (outcome 12) are not counted.
- Cap: with thinning on the list stops at 140 (`ftz_thin_sorted`), so a round-0 count of 140 is the cap reached.
- Output is counts only.
