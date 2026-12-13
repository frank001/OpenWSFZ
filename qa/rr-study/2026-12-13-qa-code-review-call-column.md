# QA code review: CALL-COLUMN

Reviewed-commit: 5bbcad9064b5e6e9f955137a9691c7a911716263

Verdict: APPROVED

A self-review. Files: `qa/endurance/call_column.py`, `qa/endurance/test_call_column.py`, `qa/endurance/compose_final_report.py`. QA tooling only; no `src/` or `native/` change, no run. 14 unit tests pass (`python -m unittest test_call_column`, from `qa/endurance`).

Checked against spec `2026-12-13-1423` with amendment 1 (`c03aed56`); first reviewed at `4df9727f`:
- **§2 population:** OWS-only rows are counted with `match_pairs`'s key and multiplicity; a test holds the count equal to `n_ours - len(match_pairs(...))`.
- **§2 tests and pool:** T-SEEN and T-PAIR against the reference's rows only, the row's own cycle and same text excluded; no T-SHAPE. K-REAL is a seeded draw of the matched rows against the same pool; K-FALSE is the constant.
- **§3:** the line sits under the report's OWS-only count; the counts go to `<report name>.call_column.json`. `call_column()` is importable for replay harnesses. No old night is recomputed and no old harness changed.
- **§4:** each listed case has a test.
- **HK-037:** the returned dict holds numbers and one null only; a test asserts it. Test callsigns are Q-prefix.

Notes:
- `fields()` is a copy of `call_check.py`'s (that module loads study tooling on import); a test runs both on the same cases.
- The report line covers the same rows as Section 3, which reads the two gathered `ALL.TXT` files whole. If the ANOVA was run with `--start`/`--end` or grid snapping, Section 4's historical OWS-only % can differ from it; that was already so for Section 3.
- **Amendment 1:** the share is estimated separately for one-call and two-call rows, each against K-REAL's rate in that stratum, and the headline weights them by the OWS-only testable rows. The JSON carries both strata; the line stays one figure. This replaces the single-rate limit noted at `4df9727f`.
- A three-call (DXpedition) row and a two-call row with a hashed call fall in the one-call stratum, as in `call_check.py`.
- If a stratum that has OWS-only rows has no usable K-REAL rate, the headline is "not available", not an estimate from the other stratum alone.
