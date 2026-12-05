## Design

The design is the Architect's spec, §0 to §2 (R1 to R8):
`qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md`. How R1 is implemented (padded copy or
clipped loop bounds) is the Developer's choice, within R1's constraints.

## Amendments that bind (QA's (k) review)

- **C1:** test 3's positive control is a temporary mutation, reported and not committed. No second exported seam.
- **C2:** `fit_edge` is the cycle total over all residual rounds and the cross-cycle round.
- **C3:** the full-line expectation in `LeanEngineWiringTests` changes with R7; the stats struct's `Reserved` int may carry the count.
- **C4:** (QA's replay only) "next to" an edge signal means within 50 Hz.
