# QA code review: TB-RECHECK harness

Reviewed-commit: 18d098edc1898a12c54902a3689fc0fc5b2d5d6a

Verdict: APPROVED

A self-review. File: `qa/rr-study/bit-metrics/tb_recheck.py`. Python only; no `src/` or `native/` change, no build, no replay. The Captain's go: "yes, build the harness and run TB-RECHECK" (2026-12-13).

Checked against spec `2026-12-13-1355` with amendment 1 (`83286b66`):
- **§1 arms:** P2, FG (second call only when the first gave no word passing F1b) and C0, on the P-OWS positions, t0 unchanged. No other offsets.
- **§2 counting:** only `walk_a91` when `walk_set >= 0`; then F1b <= T1, then `IsPlausibleMessage`; once per (cycle, message); OLD / NEW-W / NEW-NW as defined. The "seen" and grid pools are WSJT-X plus the probe results; live `ALL.TXT` is not in them.
- **§3 checks:** C1, C+ and C2 are computed and printed before any arm; a C1 or C+ failure exits. K-REAL is redrawn (same seed) and judged against the amended pool.
- **§4 CPU:** per call from the probe's `tier_b_cpu_us / b_attempted`; denominator named in the output.
- **§7:** G leaves out half-real NEW-NW-pass rows; half-real fail rows stay in F (they are NEW-NW-fail); G with them is reported beside it.
- **HK-037:** texts only under `_qa-scratch\tb-recheck`; the committed JSON has counts only.

Choices the spec does not fix:
- A NEW message that WSJT-X has in that cycle but more than 10 Hz from every position of ours is neither NEW-W nor NEW-NW; it is counted on its own and is in neither G nor F.
- A NEW-NW row whose calls are all hashed cannot be tested; it is counted on its own, in neither G nor F.
- A message is half-real if any of its positions falls in the window; positions are the estimated (f, t).
- C+ pairs a word with the probe's published results by message and cycle, for information only (the probe row carries no payload).
