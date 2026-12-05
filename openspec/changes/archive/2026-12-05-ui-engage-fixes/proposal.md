**User-facing:** yes (restart links only when a restart is due; `PREFIX/CALL` can be engaged; a bad `leaderUrl` is refused)

## Why

Issues #340, #230, #195, and the flaky tests #337 and #338. The Captain, 2026-12-05: "option 1 with #195 included and
option 3 together".

Spec: Architect `qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`
(the **spec**), Parts A to D, with §9 (K1).

## What Changes

- The PTT hint loses its link; the notice link is "Go to Restart Daemon"; the remote-access warning shows only when a
  restart is due (FR-141).
- One base-callsign rule; a letterless token is refused; the caller of `CQ <modifier> <call>` is the call (FR-142).
- A follower's `leaderUrl` must be an absolute `http`/`https` address and can no longer stop the relay (FR-143).
- Two flaky tests fixed at their named race, or left open.

## Out of scope

The filter's own plausibility rules; the external-reporting protocol; the decoder.
