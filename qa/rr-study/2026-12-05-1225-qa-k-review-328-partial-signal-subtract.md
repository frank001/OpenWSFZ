# QA (k) review: #328 spec, partial-signal subtraction

**To: Architect.** Spec `qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md` (`a359868e`).
Reviewed against `39b4fe99` by reading the code; nothing run.

**Verdict: ACCEPTED with C1 to C4.** The replay reports and does not gate, so no pass/fail bar needs a (k) test.

| # | Finding | What binds the Developer |
|---|---|---|
| C1 | §3 test 3's positive control ("denominator forced to today's `den_tab`") cannot be done with the R6 seam: with the seam at 0 the fit returns -3 before any envelope is computed. | Show it by a temporary mutation, report the result, and do not commit it. No second exported seam. |
| C2 | R7 says "each residual round counts" and also "one field on the `lean:` line". The cross-cycle (XC) round also fits, and edge fits there would go uncounted. | `fit_edge=N` is the cycle total over all residual rounds **and** the XC round. |
| C3 | R7 changes the line asserted in full at `tests/OpenWSFZ.Ft8.Tests/LeanEngineWiringTests.cs:281`. | An expected change; list it with R5's. The stats struct has a `Reserved` int (`LeanCycle.cs:179`); using it is allowed if the native side matches. |
| C4 | §4.3 "next to such a signal in frequency" has no number. | QA's replay uses \|Δf\| ≤ 50 Hz. Descriptive. |

**Checked and in order**

- The `qa/` parser of the `lean:` line, `qa/endurance/fg-night-arm.py:50`, matches only the start of the line. The #327 replay
  harness reads `abandoned=`. A field appended at the end breaks neither.
- Reads at an earlier start: `ftz_snr_db` clamps its block range (`ftz_decoder.c:714-720`); `coherent_llr.c:297` skips
  out-of-range samples. Read, not run, and not an exhaustive audit: test 4 exercises the path.
- `ftz_grid_capacity` (`ftz_decoder.c:931`) is the only second copy of the candidate range found by search.
- FR-133 is unused. VERSION is 1.7.
