# QA code review (HK-039): #328, subtract a signal only partly inside the window

Reviewed-commit: f0d5f6bc3b8b4867acdd7c2e76ae19b86affc74f
Verdict: APPROVED

Base `39b4fe99`; task branch `qa/328-partial-signal-subtract`. Spec `2026-12-05-1217-architect-to-qa-spec-328-...` with C1-C5.

## Checked by reading the diff

- **Bounds.** A position is valid for a start in [-(N_TX - N_TX/2), PCM_LEN - N_TX/2]. A fit whose range leaves the window
  reads a padded copy of `N_TX + 2400` samples covering every position of the +-1200 search; a fully inside fit reads the
  analytic signal itself. `out_shat` is written only for template samples `[t0, t1)` inside the window.
- **Envelope.** `hann_span_sum` with the full template reproduces the old `den_tab` expression; an edge fit passes the
  clipped span. The reference path zeroes the same samples in `den`.
- **Bit identity.** With the whole range inside there is no copy and `edge` is false, so the same buffers and `den_tab` are used.
- **Engine.** The fit job now calls `ft8_subfeas_fit_signal_ex`; the plain function already delegates to it, so the
  fault guard and pool handling are unchanged. `fitted[]` is read only when the fit returned 0.
- **Range.** One protocol-keyed definition, used by the search and by `ftz_grid_capacity`.
- **Managed.** The reserved stats int became `NFitEdge` on both sides; `fit_edge=` is the last field of the `lean:` line.
- **Tests.** `LeanEngineEdgeFitTests` read in full: positive controls present; the recorded-WAV test prints counts only.
  FIT-COST C1 follows ruling C5. `SubfeasNativeSpeedTests` and the wiring line are the expected changes.
- **Libraries.** SHA-256 of the committed `.dll` and `.so` equal the Developer's.

## Run by QA (Windows, Release, at `f0d5f6bc`)

`dotnet test OpenWSFZ.slnx -c Release`: Traceability 34, LicenseInventory 25, Rig 62, Config 201, TestSupport 17,
Audio 40, E2E 9, Web 481, Daemon 1051 (2 skipped), Ft8 614 (1 skipped); 0 failed. `openspec validate --all --strict` 91/91.
`check_version_bump.py origin/main` OK.

## Not verified by QA (the Developer's figures)

- That the same build with the FT8 range put back to -10 reproduces the eight old golden hashes. The portable
  text/tier/round hashes did not move, which the suite asserts.
- The C1 mutation result; the ctypes bit-identity against the `39b4fe99` DLL; the recorded-cycle run.
- Linux and macOS: CI only (the new golden hashes are asserted on Linux too).

## Notes, none blocking

- `fit_edge` counts fits that answered 0 at a position leaving the window; a straddling fit that picked an inside position
  is not counted.
- In FIT-COST C1 the group label "peakless" also holds the two decoded-audio cases, which are in range.
- Candidates per cycle rose on the fixtures (58-112 to 77-138, cap 140): the replay reports candidate pressure.
- `Native/BUILD.md`: two lines were added by script (HK-028); both read correctly in the diff.
