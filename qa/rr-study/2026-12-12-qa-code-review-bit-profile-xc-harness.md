# QA review record: BIT-PROFILE Part 2 (XC-REACH) tools (before the replay, HK-039)

Reviewed-commit: ce0a5e260b94a15af192c57c05ad585a369c68fb

Verdict: APPROVED for the one replay.

**What this is, plainly:** QA's own code, re-read by its author; not an independent review. No `src/` or `native/` change.

- `qa/decoder-rebuild/bit_profile_xc_replay.Program.cs`: the 12-06 probe harness with the lean probe sink replaced by the cross-cycle prior's own probe. Built over the 12-06 scratch tree (`370129c8` plus its one-line probe flag patch; `libft8.dll` `9c7df0ba…`, the same bytes as at `b9ac3af1`; the `src/` differences to `b9ac3af1` are web and config only). Output rows are compared with the kept R-OWS rows in the analysis.
- `qa/decoder-rebuild/bit_profile_xc.py`: the X1 to X6 classes in spec order, with the rules' constants named. Choices not in the spec: two extra buckets outside X1 to X6 ("the replay decoded it", "no prior in this replay"); WSJT-X's integer frequency and 0.1 s DT are compared with the window as they are (rounding at the window edge is a stated limit).

**NFR-021 / HK-037:** message text stays in `xc-rows.csv` under `_qa-scratch\bit-profile\`; the probe and count files are numbers only.
