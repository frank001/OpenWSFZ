# QA review (HK-039): stale settings page, release read-back window, live CAT status, restart and live switch

Reviewed-commit: ac50dc457c5c0b3d5b52e45be2b80a77aa51e83d
Verdict: APPROVED

Range `a938167e..ac50dc45`; spec sections 11 and 12, and the Captain's two live findings on the Settings page.

## Result

- Release window (A11.1 to A11.4): as specified; the key path is unchanged.
- Restart: every child start is announced; a relaunched instance waits for the replaced process (15 s bound) before the
  supervisor probes and before CAT connects; a live switch away from `RigCtld` waits for the child (5 s bound).
- Settings: waits for another instance id after a restart, then redraws; polls status every 2 s while open.
- No maker names in the added lines.

## Accepted notes

- A silent radio ends the release at about 1.1 s, a little over the 1 s window.
- An announce on a healthy link leaves the retry flag set, so one later failure retries by itself.
- A "could not connect" line may appear after a restart before the new child listens.
- With Settings open, the 2 s poll adds request lines to the log.

## Not covered

- Section 12's live check (two restarts, one live switch) and a real transmission over serial CAT.
