# QA code review (HK-039): the sprint merge of #327 and #309, Developer head `b6250191`

Reviewed-commit: b6250191fd6143d853eb274bafb22f7549b98e49
Verdict: APPROVED

Covers the merge `2bdcc27e` (`0f25a1ad` + `3cb0917c`) and the fix commit `b6250191`. Both sides were reviewed before (`d3fe8979` for #327; `cc2eccee` and earlier for #309); this review is of what the join changed.

## Checked

- One textual conflict, `REQUIREMENTS.md`. #327's FR-127/128 are now FR-131/132; FR-120 to FR-132 appear once each; revision rows 1.90 to 1.93 once each.
- `src/OpenWSFZ.Ft8` differs from #327's head only in requirement numbers (comments).
- `ResendScheduler.CancelArmed` now reports the change (a real FR-130 gap: an external reply cancels without any page request).
- A refused double-click engage now re-reads the state.
- The partial-pass checkbox has the class the other Settings checkboxes have.
- Nothing on any page shows #327's queued reply, so FR-130 has nothing to carry for it (Developer's finding; accepted).

## Not repeated by QA before `pre_merge_check`

The Developer's counts (Web 481, Daemon 1051 plus 2 skipped, Ft8 599, Config 201, JS 160). No two-screen run on the merged tree, and the decode hold with partial batches was checked by reading only.
