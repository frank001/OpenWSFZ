# Remote branch archive, part 2 (2026-12-06)

Unique files from four more remote branches that never reached `main`: QA tooling and documents. Added unedited at their ORIGINAL paths (byte-identical to the branch blobs), with ONE exception: `Trunc.cs` is stored as `Trunc.cs.archived` in the results folder so that `Replay81`'s default compile glob does not pick it up. The branches are deleted after this merges (Captain, 2026-12-06: "archive the other branches"). A bundle of all branch tips from before the cleanup is kept locally by QA. NFR-021 scan: clean.

Files for which `main` already holds a DIFFERENT (newer) version are NOT archived here; they are in the QA bundle only (listed per branch below).

| branch | tip at archive time | files archived | files with another version on main |
|---|---|---:|---:|
| `eng/122-gate4a` | `e3e62e89` | 15 | 2 |
| `qa/122-step4-docs` | `b119dc62` | 1 | 0 |
| `qa/rr-linux-tooling` | `9db29726` | 2 | 6 |
| `qa/stage-b-amendment5` | `e7c86520` | 4 | 2 |

## Files by branch

### `eng/122-gate4a` (`e3e62e89`)
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/amendment-1-v4-prime.md`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/report.md`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/selection_p.json`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/selection_r.json`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/selection_shas.json`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/selection_x17.json`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/selection_x80.json`
- `qa/rr-study/results/2026-10-03-122-gate4a-truncation-replay/Trunc.cs.archived` (original path `qa/rr-study/sub-feas/replay81/Trunc.cs`)
- `qa/rr-study/trunc-replay/analyse_trunc.py`
- `qa/rr-study/trunc-replay/compare_diag.py`
- `qa/rr-study/trunc-replay/freeze_selections.py`
- `qa/rr-study/trunc-replay/run_diag.py`
- `qa/rr-study/trunc-replay/run_trunc.py`
- `qa/rr-study/trunc-replay/test_analyse_trunc.py`
- `qa/rr-study/trunc-replay/timing_window.py`
- not archived (another version on main): `.gitignore`, `qa/rr-study/sub-feas/replay81/Program.cs`

### `qa/122-step4-docs` (`b119dc62`)
- `dev-tasks/2026-10-04-config-absent-key-class-fix.md`

### `qa/rr-linux-tooling` (`9db29726`)
- `qa/rr-study/test_wsjtx_version.py`
- `qa/rr-study/wsjtx_version.py`
- not archived (another version on main): `qa/rr-study/linux/README.md`, `qa/rr-study/rr_precheck.py`, `qa/rr-study/rr_precheck_linux.py`, `qa/rr-study/run_study.py`, `qa/rr-study/run_study_detached.py`, `qa/rr-study/run_study_linux.py`

### `qa/stage-b-amendment5` (`e7c86520`)
- `dev-tasks/2026-10-03-sub-feas-stage-b-b2-pruned-freq-search.md`
- `qa/rr-study/sub-feas/replay_t2prime_rows.py`
- `qa/rr-study/sub-feas/replay_t2prime_run.py`
- `qa/rr-study/tests/test_t2prime_rows.py`
- not archived (another version on main): `openspec/changes/sub-feas-speed-redesign/design.md`, `openspec/changes/sub-feas-speed-redesign/tasks.md`
