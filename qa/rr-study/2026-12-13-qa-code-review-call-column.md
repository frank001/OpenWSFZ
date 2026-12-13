# QA code review: CALL-COLUMN

Reviewed-commit: 4df9727fc644dda568946af0576be208ac5a0d1f

Verdict: APPROVED

A self-review. Files: `qa/endurance/call_column.py`, `qa/endurance/test_call_column.py`, `qa/endurance/compose_final_report.py`. QA tooling only; no `src/` or `native/` change, no run. 12 unit tests pass (`python -m unittest test_call_column`, from `qa/endurance`).

Checked against spec `2026-12-13-1423`:
- **§2 population:** OWS-only rows are counted with `match_pairs`'s key and multiplicity; a test holds the count equal to `n_ours - len(match_pairs(...))`.
- **§2 tests and pool:** T-SEEN and T-PAIR against the reference's rows only, the row's own cycle and same text excluded; no T-SHAPE. K-REAL is a seeded draw of the matched rows against the same pool; K-FALSE is the constant.
- **§3:** the line sits under the report's OWS-only count; the counts go to `<report name>.call_column.json`. `call_column()` is importable for replay harnesses. No old night is recomputed and no old harness changed.
- **§4:** each listed case has a test.
- **HK-037:** the returned dict holds numbers and one null only; a test asserts it. Test callsigns are Q-prefix.

Notes:
- `fields()` is a copy of `call_check.py`'s (that module loads study tooling on import); a test runs both on the same cases.
- The report line covers the same rows as Section 3, which reads the two gathered `ALL.TXT` files whole. If the ANOVA was run with `--start`/`--end` or grid snapping, Section 4's historical OWS-only % can differ from it; that was already so for Section 3.
- **Limit of the estimate:** it uses one K-REAL rate for all rows. Two-call rows must pass the pair test as well, so if OWS-only rows hold more two-call messages than matched rows do, the share reads low.
