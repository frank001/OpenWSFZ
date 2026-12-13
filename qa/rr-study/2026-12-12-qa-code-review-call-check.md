# QA review record: CALL-CHECK harness, before the run (HK-039)

Verdict: APPROVED for the run.

Reviewed-commit: the commit that adds this record together with `qa/decoder-rebuild/call_check.py` and `call_check_calls.Program.cs`; its hash is quoted in the result report.

QA's own tooling, re-read by its author. No `src/` or `native/` change. The tests, pool, populations and estimate are in the script's header, fixed before the run. Two choices beyond the spec: cross-cycle rows are left out of the comparison pool (a false seed would otherwise be "seen" through its own copy), and U-SC is the rows only the ON arm has (the spec's "net +162" is a difference of counts, not a set).
