# QA review record: OSD-CC step B harness, before the run (HK-039)

Verdict: APPROVED for the run.

Reviewed-commit: the commit that adds this record together with `qa/decoder-rebuild/osd_cc_b.py`; its hash is quoted in the result addendum.

QA's own desk tooling (spec `qa/rr-study/2026-12-12-1755-architect-to-qa-spec-osd-call-check.md` §8). No `src/` or `native/` change, no replay, nothing built into the product.

Checked by reading before the run:

- **Same desk code:** the collection calls `bit_profile_gatesep.work` itself; only its list of points is cut to the probe position. No nhard limit and no soft cut are applied.
- **Positions:** TRIED-FAILED strong rows of groups G3 and G4, asserted to be 821 and disjoint from the 724 G5 positions.
- **Control before any gate:** on G3+G4 the first word per position must give STRONG-RESCUE's TW minus G5 true and false counts for both arms, else the run stops.
- **Truth:** bits or rendered text against the position's WSJT-X message; another message of the same cycle is "real other", never false. Bit-only counts are reported beside.
- **New gate** G-LIVE-NOPAIR: the live pool and its strictly-earlier rule, without the pair test.
- **HK-037:** only counts are printed or written to the summary.
