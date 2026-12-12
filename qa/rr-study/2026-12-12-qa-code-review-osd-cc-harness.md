# QA review record: OSD-CC harness, before the run (HK-039)

Verdict: APPROVED for the run.

Reviewed-commit: the commit that adds this record together with `qa/decoder-rebuild/osd_cc.py` and `osd_cc_tool.Program.cs`; its hash is quoted in the result report.

QA's own desk tooling (spec `qa/rr-study/2026-12-12-1755-architect-to-qa-spec-osd-call-check.md`). No `src/` or `native/` change, nothing built into the product, no replay, no OSD re-run.

Checked by reading before the run:

- **Inputs:** `gatesep-words.jsonl` holds G5 and the noise positions only. The other TRIED-FAILED strong rows have no words on file, so the study covers G5 (724, a subset of the 1,545 TW rows). The pessimistic rate therefore divides by 724, not by the spec's 724 + 1,545.
- **Control before any gate:** the ungated, unfiltered probe counts must equal STRONG-RESCUE's (amp 179 / 401 / 15,279; dB 162 / 20 / 629), else the run stops.
- **The position's WSJT-X message** is taken as `wsx[i]`; the run asserts that every true word on file encodes it.
- **Live gates are causal:** pool rows count only when strictly earlier than the word's cycle; batches 3 and 4 are excluded; desk words never enter the pool.
- **Publish filter:** built from the source of `4efef424`, with the night's callsign grammar.
- **HK-037:** only counts are printed or written to the summary; texts and calls stay under `_qa-scratch\osd-cc\`.
