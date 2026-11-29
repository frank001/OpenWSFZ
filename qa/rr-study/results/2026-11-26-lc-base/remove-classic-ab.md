# REMOVE-CLASSIC: the one A/B replay (spec `docs/decoder-rebuild/spec-remove-classic.md` section 7)

**Result: no change beyond the repeat churn.** 650 cycles, 23,944 rows per arm: **1 lost, 1 gained, 0 changed** (all in S40), against the reference pair's gains of 4 / 9 / 20. CPU per cycle equal within noise. The Captain decides.

**Builds and runs (HK-022).** Arm A = `main` `2241eb59` (`libft8.dll` `a4c3bf443421f3d6...` = the committed binary, shim 20260084). Arm B = `feat/remove-classic` `8c0d45db` (commits A `30444ee0`, B `6ea8537b`, C `8c0d45db`; `libft8.dll` `efe4c5245c72044b...` = the committed binary, shim 20260085). Runner `qa/decoder-rebuild/lc_base_run.py` (`--probe --grid 1:4:4`, lean, `--lean-threads 16`, `--effort normal`, XC stage and XC round on; the flags of the FINE-GRID replay), no `--filter` (replay). Slices S40 170, H40 240, H20 240 cycles, the same cycles as the FINE-GRID replay (first and last cycle asserted equal between arms). Run order interleaved by band (A then B), 16:23Z to 17:07Z, machine otherwise idle (the runner refuses with a competing build or test process). Pilot of 10 S40 cycles per arm first: identical (359 ours, 330 matched), 0 abandoned. Run folders `_qa-scratch\lc-base\runs\rc{A,B}_{S40,H40,H20}_L_n*` (kept; they hold message text, never committed).

**Harness (a difference to state).** Arm A uses the existing `Replay81` harness built from `main`. The classic setters it calls no longer exist on arm B, so arm B uses a copy built from the same source with the removed calls guarded (`NOCLASSIC`), a pass-through wrapper without the classic capture code and a stub for the classic late-subtraction arms (scratch, `_qa-scratch\remove-classic-ab\h`, not committed). Both run the same lean path; the `--cohfb`, `--late-round`, `--threads` options are parsed and ignored on B. The 10-cycle pilots agree exactly.

**Reference for "no change" (HK-038).** The FG-LOSS pair `xn` / `xr` ran on the same three slices (first and last cycle checked equal): `xr` lost 0 / 0 / 0 and gained 4 / 9 / 20 against `xn`, identical config, not bit-identical.

| Slice | Rows A / B | Common | Lost | Gained | Changed (freq, dt, snr) | Matched A / B (of WSJT-X) | CPU-s/cycle A / B |
|---|---|---|---|---|---|---|---|
| S40 (170) | 6,469 / 6,469 | 6,468 | 1 | 1 | 0 | 6,115 / 6,116 (6,773) | 18.817 / 18.330 |
| H40 (240) | 8,768 / 8,768 | 8,768 | 0 | 0 | 0 | 8,021 / 8,021 (8,983) | 17.803 / 17.932 |
| H20 (240) | 8,707 / 8,707 | 8,707 | 0 | 0 | 0 | 7,953 / 7,953 (9,154) | 17.247 / 16.777 |

The one lost row was not matched to WSJT-X; the one gained row was (+1 matched in S40). 0 abandoned cycles and 0 error cycles in all six runs. CPU per cycle B against A: -2.6 %, +0.7 %, -2.7 % (single runs; the median and p95 cycle times agree within 5 %). Rows are keyed on cycle and message text inside `qa/decoder-rebuild/remove_classic_ab.py` only; this note and `remove_classic_ab.json` hold counts and means.

**Reading.** Lean's output is unchanged by the removal to within one row in 23,944. Not a new era (spec section 6): live figures pool across it. Not done: no second replay, no live-station run (as specified).
