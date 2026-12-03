# QA delta review (HK-039): #327, `d3fe8979`

**Stamped:** 2026-12-03 20:36Z (`date -u`, review begun 20:36:18Z). **Branch:** `feat/decodes-before-slot-end-327`; delta from the returned `497a6356` (record `8cde7e4b`).

Reviewed-commit: d3fe897997ce39069034d90a3c1493e95e96a740
Verdict: APPROVED

Method: reading of the `src/` and `web/` delta and the new tests' names and the Developer's report; I did not run the tests here (`pre_merge_check` runs them before any push).

- **RC1 closed.** The caller stores each responder's slot with its decode, through one `RecordResponder` at all three recording sites, clears both together, and the external reply takes the slot from that record, not from the clock. The tests asked for are in, and the 13.5 s one failed before the fix.
- **RC2 closed.** The label is cleared after an accepted responder click and after a double-click engage. The three JS tests read `main.js` as text: they show the wiring, not a drawn button.

## Limits, accepted

- A resend cancelled by an external reply or by Abort keeps the page's "armed" label until its time passes (Abort: as before this change).
- A double-click engage that fails before reaching the server clears the label although the daemon is still armed.
