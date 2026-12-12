# QA review record: SHADOW replay harness, before the run (HK-039)

Reviewed-commit: 8be0b6141b4cb86b8e78cf7fc426d0f9b6a2e5a8

Verdict: APPROVED for the run.

The product under test is `origin/main` `86dd31af`, built clean in `_qa-scratch\call-check\tree` (`libft8.dll` `ca1c852e…`, the committed file). The harness `qa/decoder-rebuild/call_check_shadow.Program.cs` is QA's own, derived from the XC-REACH harness: T1-ROUND0 ON, shadow ON, and the cycle log line's shadow counts read. No `src/` or `native/` change. It is committed with this record.
