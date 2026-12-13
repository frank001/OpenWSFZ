# QA code review: SEARCH-PROBE Stage 2 arms

Reviewed-commit: 9c22e903b01e461228ca9f93114eaaad4b0d8556

Verdict: APPROVED

A self-review of the change to `qa/rr-study/bit-metrics/bm_search.py` since `c4653b66`:
- Stage 2 takes base plus named arms (default BOTH and B8 = 256/8), per ruling 2026-12-13-1143 §5.
- Stage 1 still runs its own four arms.
- CPU P95 added. Output file names no longer carry one arm.

The run waits for the Product Owner's yes: QA asked him whether to run it.
