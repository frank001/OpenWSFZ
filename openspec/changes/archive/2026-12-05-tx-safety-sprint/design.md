## Design

The Architect's spec, §1 (parts A to F), is the design; it is not repeated here.
File: `qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md`.

## QA's additions from the (k) review (2026-12-05)

- **K1 (safety, adds to B3).** Once `TX1;` has been written, **every** exit that is not a confirmation SHALL write `TX0;`
  before the exception leaves: `TX0`, a malformed answer, a timeout, a cancelled token, a port I/O exception, anything
  else. At that moment the controller's `_pttAsserted` is still false and the watchdog is not armed, so nothing else
  would unkey. Write it as a `finally` or a catch-all, not as a list of cases. The same holds for the 11-digit key path
  if anything after its write can throw. The unkey write uses `CancellationToken.None`; on the 11-digit set the unkey
  is `RX;`. Accepted by the Architect (spec §9), who adds: with K2 a late `?;` after the set command reads as malformed,
  so the daemon unkeys and refuses, which is the safe side.
- **K2.** The input buffer SHALL be discarded before each `TX;` read (as before the `FA;` poll), so a stale reply cannot
  confirm.
- **K3 (adds to E1).** With the "not in the current device list" option selected, the save SHALL post the **stored**
  friendly name, never the option's label. Part F matches on that name.

Observation, no change: an answer `TX2;` after `TX1;` counts as confirmed (B3) although it means the radio is keyed from
its own side.

## (k) review result

The spec's §0.1 FILE:LINE references hold on `b4cdb668`. QA read the manual's TX entry: set `TXP1;`, read `TX;`, answer
`TXP1;`, value 2 answer-only. The `FA;` poll is `"FA;\r"`, so `"TX;\r"` matches it. The pages read do not say what a set
command answers. The name `transmit-off` is unused.
