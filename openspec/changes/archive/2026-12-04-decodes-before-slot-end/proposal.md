**User-facing:** yes (decodes appear about 2 s before the slot ends and go everywhere ordinary decodes go; a clicked row's reply is queued for the next transmit window, latest click wins)

## Why

Issue #327. The lean decoder starts only when the 15 s window is complete, so first rows appear just after the slot boundary (one observation: median 15.36 s after slot start, against 12.00 s for WSJT-X, one signal per slot). A reply goes out whole only if it starts by 17.36 s, which leaves an operator about 2 s. In a contest that is the thinking time.

Authority: the Captain, 2026-12-03 ("they are just decodes"; "yes, write the spec"; and, for clicks, *"my expectation as an operator would be that when a 'early' row is clicked that the reply is queued for the next tx window. when another row is clicked before the next tx window the queue is cleared and replaced with the new row."*). Spec: Architect `qa/rr-study/2026-12-03-1939-architect-to-qa-spec-327-decodes-before-slot-end.md` (with amendment 1), with QA's (k) review amendments C1 to C6 in `qa/rr-study/2026-12-03-1950-qa-k-review-327-decodes-before-slot-end.md`.

🔒 **NFR-021:** tests and examples use `Q`-prefix calls only.

## What Changes

- **A second framer output** at 13.0 s of audio (setting), a zero-filled copy of the window so far.
- **One extra lean round 0** on it, behind a decode gate it never waits for, with the native process-global decode state saved and restored.
- **Its rows are ordinary decodes:** panel, `ALL.TXT`, UDP, PSK Reporter, filter admission. No label. The full-window batches drop texts already published, for those sinks only.
- **The QSO services hear them** (snapshot, caller responder lookup) **but never act** on them.
- **A clicked row's reply** is held for the next transmit window and sent by a timer at the slot start; the latest click replaces any other queued transmission. Applies to every click.
- **New settings** `decoder.partialPassEnabled` (default `true`) and `decoder.partialPassAtSeconds` (default 13.0, 12.0 to 14.5), with Settings page controls.
- **One log line per cycle** `partial: …` (counts and milliseconds only).
- `VERSION` bumped; `REQUIREMENTS.md` FR-131 and FR-132 and a changelog row.

## Out of scope

The automation acting on partial rows; any change to the full-window decode's input, output or state; rounds, cross-cycle stage or residual in the partial pass; updating or withdrawing a published row; FR-083's matcher, marks, `decode-early` message or panel-only delivery; the `earlyDecode*` key names.

## Era

A **new era** from the first daemon start on a build with the pass on: `ALL.TXT` rows then come partly from 13.0 s of audio. Never pool live figures across it. R&R and endurance configs state `partialPassEnabled` explicitly.
