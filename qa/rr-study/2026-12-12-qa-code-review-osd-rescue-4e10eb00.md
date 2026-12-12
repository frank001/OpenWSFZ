# QA code review: OSD-RESCUE amendment 2 (FR-175)

Reviewed-commit: 4e10eb00df9b534cc611ab0eb023d259af20931a

Verdict: APPROVED for `pre_merge_check` and the feature-on replay (the Captain's go).

Diff `1f5cc797..4e10eb00`; native unchanged (shim 20260093, same libraries).

**Checked by reading**

- Every batch mapping skips tier-OSD rows; they are gated once, after the subtract rounds, the cross-cycle stage and its extra round, against the cycle's `seen` set, then delivered as batch 5 only when non-empty (appended in the single-batch path).
- The seen store is fed once, after that gating, from the cycle's ordinary non-cross-cycle texts. OSD rows are never a prior and never "heard".
- `DecodePump.PublishSecondAsync` returns before the QSO, external and PSK channels when a batch holds only OSD rows, after panel, ALL.TXT and filter admission. A mixed batch is still filtered by `WithoutOsd`.
- The D7 code and its tests are gone.

**Developer's points:** filter admission of OSD rows (they are shown, so keep); a partial-pass text counted in `n_osd_published` (count only); the archive's decode count no longer includes OSD rows (as with the key off). No change needed.

**Replay check:** ON arm's non-OSD rows against the first run's OFF arm, row for row and batch for batch.
