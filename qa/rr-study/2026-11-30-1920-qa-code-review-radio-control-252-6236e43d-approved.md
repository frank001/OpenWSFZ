# QA code review (HK-039), third delta: #252 radio control step 1, Developer head `6236e43d`

Reviewed-commit: 6236e43d7a4725ce37e961439725b089b468e0b9
Verdict: APPROVED

**Delta over `86e43bea`:** 7 files, +141/-12. Origin: the live walkthrough (W3) found that after a killed `rigctld` the supervisor restarted it in about 2.5 s but CAT stayed in "Polling suspended" until `POST /api/v1/cat/retry`, so the spec's "CAT recovers by itself" did not hold.

- **Fix.** `IRigctldLaunchState.ChildRestarted` (raised by `RigctldSupervisor` only for a start after the first, and only once the new child's port is listening, up to 50 polls of 200 ms); `CatPollingService` subscribes and sets the same `_retryRequested` flag the retry endpoint sets, only when CAT is enabled and `cat.rigModel` is `RigCtld`. No coupling cycle (an event on the launch-state interface). Pacing is the supervisor's back-off, one event per restart.
- **Tests** (no sleeps): link drops, child restarted, the next poll reconnects with no manual retry (fails with the handler's flag line removed); a restart event on a healthy link does not reset it (one `\dump_caps`, Connected); the event is raised once the restarted child listens and never for the first start.
- **Change log tidy.** The line now names only the field that changed; the T10 test asserts a power-only line contains "power" and not "mode".
- **Note, accepted:** `_retryRequested` is cleared on every successful connect but not by a healthy link that never reconnects, so a restart event that arrives while the link is still healthy leaves the flag set; the next genuine failure then retries once at once and suspends again if it fails. One extra attempt, no storm; not worth a change.
- QA's own run: the full `pre_merge_check` on the exact merged commit follows this record.
