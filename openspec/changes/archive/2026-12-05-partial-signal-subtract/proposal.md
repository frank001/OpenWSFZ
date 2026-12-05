**User-facing:** yes (some signals that were hidden under a signal at the edge of the window, or that arrive up to about 2 s early, can now be decoded)

## Why

Issue #328. The lean decoder subtracts a decoded signal only if it lies wholly inside the 15 s window. A signal that
starts before the first sample, or ends after the last, is published but stays in the audio, so a weaker signal under it
is not recovered. Separately, the candidate search starts at -1.6 s, so a signal arriving earlier gets no candidate.

Authority: the Captain, 2026-12-05 ("give the go on #328. if it isn't specced yet, ask the architect to spec it").
Spec: Architect `qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md`, with QA's (k) review
amendments C1 to C4 in `qa/rr-study/2026-12-05-1225-qa-k-review-328-partial-signal-subtract.md`.

🔒 **NFR-021:** tests and examples use `Q`-prefix calls only.

## What Changes

- Subtraction fits accept a signal overlapping the window by at least half its length; outside samples count as zero.
- The envelope's denominator covers only the in-window part. Fully inside fits are bit-identical to today.
- The FT8 candidate search starts at -13 symbols (-2.08 s). FT4 is unchanged.
- A test seam `ft8_subfeas_set_edge_fit`, and a `fit_edge=N` field at the end of the `lean:` log line.
- Shim version bump, `VERSION` 1.8, `REQUIREMENTS.md` FR-133. No setting.

## Out of scope

Candidate thinning; the three-signal stack; FT4's search range; any change to the public contract in `subfeas_fit.h`.

## Era

A **new era** from the first daemon start on this build. Live decode figures and S7/S8/S3c trend rows are not pooled across it.
