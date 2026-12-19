# Developer task: the lean-decoder fuzz asserts a stale tier bound (weekly ASan red, 2026-12-19)

**From:** QA, 2026-12-19. **Authorised by:** the Captain (standing weekly-ASan failure; test-only fix, HK-011 separate-session rule satisfied by this task).

## Evidence

Weekly `native-asan-weekly.yml` run 50468328507 on `main` failed. No sanitizer report ("fuzz: 10000 runs ... no crash, no sanitizer report"). 22 failed checks, all one assertion, `native/ftz_decoder/tests/ftz_fuzz.c:446`:

```c
CHECK(tiers[i] <= FTZ_TIER_CQ, "run %d: result %d has tier %d", ...)
```

`FTZ_TIER_OSD` is 4 (`native/ftz_decoder/ftz_decoder.h`, added by OSD-RESCUE, e0af38c0). The fuzz arms `OSD_RESCUE`, `OSD_RESCUE_ORDER3` and `OSD_WEAK` at random (lines 406-408), so a legitimate tier-4 row trips the check. The bound has also never allowed `FTZ_TIER_QSO` (3). Failing runs: 6, 24, 53, 95, 100 (results 3-5), 174, 213, 223, 250, 373. The side effect at line 444 (`per-round results 0, total 1`) is the same rows: look at it too, it may be a second stale assumption (an OSD row sits in round 0 but `st.rounds[].n_results` does not count it, per the header comment on `FTZ_TIER_OSD`).

## Do

1. `native/ftz_decoder/tests/ftz_fuzz.c`: bound at 446 becomes `FTZ_TIER_OSD` (use the constant, not 4).
2. Line 444: establish from the header and `ftz_decoder.c` whether an OSD row is counted in `st.rounds[]`. If not, make the sum check exclude tier-4 rows (compute from `tiers[]`), and say so in the hand-back. Do NOT loosen it to `<=`.
3. Add one assertion that fails if a tier above `FTZ_TIER_OSD` appears (the bound stays a real bound).

## Rules

- Test file only. **No decoder change, no shim bump, no version bump, no rebuilt binaries.**
- **Do NOT run ASan/UBSan/fuzz locally** (Captain, 2026-11-27). Build and run the normal (non-sanitizer) native test target if there is one; otherwise say you did not run it. QA verifies by the pushed branch (CI) and the next weekly run.
- Branch `fix/fuzz-tier-bound` from `qa/noise-hum` HEAD. Commit locally; do not push. Stage by path.

## Hand-back

To the QA session: commit SHA, the answer to item 2, what you ran.
