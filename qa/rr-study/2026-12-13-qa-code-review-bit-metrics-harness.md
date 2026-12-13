# QA code review: BIT-METRICS desk harness

Reviewed-commit: 107fbb74ecdd87171538158c1957073e49be834d

Verdict: APPROVED

A self-review: QA wrote and reviewed the harness. Files: `qa/rr-study/bit-metrics/bm_metrics.py`, `bm_study.py`, `bm_report.py`. Python only; no `src/` or `native/` change, no build.

Checked against spec 2026-12-13-1039 §2, §3, §5 and §5a:
- PJ2/PJ3 reuse J2/J3's groups and Gray indexing with power as the score; PN1 is N1 on power; MX scales S1, J2, J3 to unit RMS and takes the largest magnitude per bit, ties S1, J2, J3. Fixed order MX, PJ3, PJ2, PN1.
- Instrument checks run before this record (no counted data used): V0 200/200 per existing set, V-NEW 200/200, V-MAP 0/200, V-F1b 200/200 same decision (85 of them above T1, maximum difference 0.0 dB). V-F1b used WSJT-X positions of the night, not our failed candidates.
- P-OWS, the NEW rule (K1), the F1b gate direction (F1b <= T1 passes) and the CALL-CHECK conditions match the spec.

Known limits, to go in the report:
- "Published" is the live ALL.TXT plus the probe call's native rows. The native rows include OSD words before the managed callsign filter and rows the text filter would refuse, so the NEW count errs low.
- The probe call decodes each cycle alone (no cross-cycle round): in the 40-cycle pilot it reproduced 764 of 842 live rows (90.7 %).
- CALL-CHECK's pool includes our live cross-cycle rows.
- The night is run whole (no sampling): the pilot sizes it at about 50 minutes.
