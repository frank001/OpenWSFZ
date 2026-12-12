# QA review record: STRONG-RESCUE harness, before the run (HK-039)

Reviewed-commit: 20215d41fbbd8c4aaf076b811f55727b31ec7ee8

Verdict: APPROVED for the instrument checks and then the run.

QA's own code, re-read by its author; not an independent review. No `src/` or `native/` change. Spec `2026-12-12-1155` with §5a: the attempt order (squared distance, then dt, then df; the 25 points are asserted to be a prefix of the 81), per-arm gating (each arm stays open until its first passing attempt), 81 points kept for every arm. The `dB` extraction is asserted equal to the ruled instrument on every CW row, and every OSD accept's `nhard` is asserted to be within the DLL's own limit.
