# QA code review: OSD-RESCUE on by default

Reviewed-commit: d7438df8c254f4886e72e08630fcad019c2a5f87

Verdict: APPROVED

Diff `a1678365..d7438df8`. `decoder.osdRescue` defaults to true in the constructor and the property; the daemon passes the configured value as for `startCutRetry`. Tests cover an absent key, a missing `decoder` section, an explicit false, and an overlay POST that does not mention the key. Native, shim 20260093 and VERSION 1.19 unchanged. FR-174 updated. The Captain's decision of 2026-12-13.
