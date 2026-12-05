## 1. Tests first (Developer; unit tests; `Q`-prefix calls only; test names `FR-133: ...`)

- [x] 1.1 Edge fit: zero-noise synthetic signals starting at -0.2 s, -1.9 s and +2.6 s fit (return 0) and leave at most 1 % of their in-window energy in the window. Positive control: seam at 0 gives -3.
- [x] 1.2 Fully inside fits: `out_shat` and `out_params` bit-identical with the seam at 1 and 0, both modes, on the existing fit fixtures and one recorded-audio fixture cycle; a whole lean cycle with no edge fit is identical too. Name that fixture and show it has none.
- [x] 1.3 Envelope: for the -0.2 s signal, the gain over the first 0.16 s inside the window is within 10 % of the synthesised gain. Positive control per C1.
- [x] 1.4 A signal starting at -1.9 s is decoded by round 0 and subtracted; the FT4 range is still -10; the grid capacity equals the range times bins times sub-positions.
- [x] 1.5 `fit_edge` counts edge fits from the residual rounds and the cross-cycle round (C2), and appears at the end of the `lean:` line.

1.2 note (agreed with QA, 2026-12-05): the repository holds no recorded audio and none can be committed (NFR-021). The committed tests use the step 2c synthetic cycle and the three synth-qso WAVs; an opt-in test (`OPENWSFZ_328_RECORDED_WAV`) runs the same identity check on a local recording and prints counts only.

## 2. Implementation

- [x] 2.1 R1 and R2 in the production and reference fits (R4); R6 seam.
- [x] 2.2 R5: protocol-keyed lower bound; `ftz_grid_capacity` derived from it.
- [x] 2.3 R7: the count, through to the `lean:` line.
- [x] 2.4 R8: shim version and managed check; rebuild `libft8.dll` and `libft8.so`; `REQUIREMENTS.md` FR-133 and changelog row; `VERSION` 1.8.

## 3. Verification

- [x] 3.1 Full unfiltered `dotnet test OpenWSFZ.slnx -c Release`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck. Do NOT run ASan/UBSan/fuzz locally.
- [ ] 3.2 QA: HK-039 review of each Developer commit.
- [ ] 3.3 QA: the one replay (spec §4.3).
- [ ] 3.4 QA: `pre_merge_check` from a clean checkout; push on the Captain's go.
