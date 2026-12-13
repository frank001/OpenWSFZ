# S7 / S8 / S3c diagnostic replay (QA, 2026-12-04)

**Asked by** the Captain ("do both", 2026-12-04), after the station-settings sweep did not recover the losses.
**Build** `main` `37897ef3`, Windows `libft8.dll` `e7579112…1c5`, on the audio `sol` recorded in both sweeps (118 cycles each; all synthetic signals).
**Method** one native lean cycle per WAV, built like the daemon's (the cross-cycle stage not run), with the engine's test-only probe on; one change per arm. Harness and working files: `D:\Projects\claude\_qa-scratch\s7-diag\`. No `src/` or `native/` change. Counts only.

## Positive control

The replay with each run's own settings reproduces `sol` **signal for signal** in S7 (129 and 127 of 215; no signal differs) and in S8.

## Cause

**The decoder cannot subtract a signal that starts before the first sample of its window.** `subfeas_fit.c:778` (and the coarse-to-fine path's `dt_candidate_valid`) skips every position with `start < 0` or `start + 151680 > 180000`; the fit then returns "no valid fit" and the signal stays in the audio.

On `sol`, S7 and S8 signals are planted at DT 0.0 and arrive about 0.2 s before the window. So the strong signal is decoded but never removed, and the signal under it is never recovered.

- As recorded: 242 fits tried, **20 subtracted**, 222 "no valid fit". Every successful subtraction has a positive start time.
- Same audio delayed 0.5 s: 307 fits, **244 subtracted**.

**S3c-E50 is a second, separate limit.** It arrives at about −1.76 s; the candidate search starts at −1.6 s (10 symbols, `decode.c:305`). No candidate is produced in any round.

## Results (audio of the default run; the station run's audio reads within 2 signals)

| Arm | S7 /215 | S8 /60 | S3c-E50 /32 | unmatched decodes |
|---|---:|---:|---:|---:|
| as the daemon (default settings) | 129 | 50 | 0 | 0 |
| station settings (no cross-cycle stage) | 129 | 50 | 0 | 0 |
| candidate thinning off | 163 | 50 | 0 | 0 |
| thinning off, 2 x 2 grid | 143 | 50 | 0 | 0 |
| thinning on, 2 x 2 grid | 122 | 50 | 0 | 0 |
| fit-skip rule off | 129 | 50 | 0 | 0 |
| candidate cap 256 | 129 | 50 | 0 | 0 |
| **audio delayed 0.5 s** | **190** | **55** | **32** | 0 |
| **delayed 0.5 s and thinning off** | **200** | **55** | **32** | 0 |
| WSJT-X, same sweep (live) | 207 | 55 | 32 | 0 |

(WSJT-X's column is its live result, not a replay. In the delayed arms the S3c late parts read 0: the delay pushes them past the window, as it must.)

- With the delay, S7 families recover to 10/10 except P2 (three-signal stack, 0/15) and P15 (Δ5 Hz).
- P15 needs thinning off as well: thinning drops a candidate within 6.25 Hz and 0.16 s of a stronger one.
- With both changes the only S7 misses are P2.

## What it means on air

Share of the station's own decodes that start outside the fit's range (four November nights, OpenWSFZ's logs; its DT is the position in the window):

| Night | Decodes | start < 0 s | DT ≥ 2.5 s |
|---|---:|---:|---:|
| 20261114 | 79,317 | 0.96 % | 0.55 % |
| 20261118 | 61,763 | 0.79 % | 0.44 % |
| 20261119 | 42,810 | 1.05 % | 2.00 % |
| 20261128 | 61,257 | 1.25 % | 0.40 % |

So about 1 to 3 % of decoded signals at the station can never be subtracted. The loss there is only what lies under those signals; it was not measured. The large S7 / S8 drop on `sol` comes from the scenarios placing **every** signal at the early edge.

## Not established

- Why the classic decoder's earlier `sol` sweeps read higher (its subtraction at this edge was not examined).
- What a Windows sweep of the lean decoder would read (its capture offset differs).
- Whether thinning off would help or harm on real audio. Thinning shipped together with the 4 x 4 grid as a real-audio gain; this replay is synthetic only and is **not** a reason to change it.
- The three-signal stack (P2).

## Suggested next step (Architect's spec, Developer's build)

1. Let the subtraction fit a signal that is only partly inside the window (both edges).
2. Consider a wider early search limit for S3c-E50.
3. Leave thinning alone unless a real-audio replay says otherwise.
