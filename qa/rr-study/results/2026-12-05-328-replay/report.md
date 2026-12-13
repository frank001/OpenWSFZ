# #328 replay: subtracting signals only partly inside the window (QA, 2026-12-05)

**Stamped:** 2026-12-05 13:18Z (`date -u`; replay 13:04:30Z to 13:17:04Z). Spec
`qa/rr-study/2026-12-05-1217-architect-to-qa-spec-328-partial-signal-subtract.md` section 4.3; OpenSpec task 3.3.
Descriptive: no pass/fail bar. Real audio has no truth, so **there is no false-decode rate**.

## What ran

| item | value |
|---|---|
| Builds | old `39b4fe99` (shim 20260087, `libft8.dll` `e7579112...`), new `f0d5f6bc` (shim 20260088, `9c7df0ba...`), Release |
| Machine | AMD Ryzen 7 7800X3D, 16 logical processors; the two arms run one after the other |
| Audio | endurance night of 23/24 September 2026, our own captures: 400 consecutive cycles `260924_155100` to `260924_173045` |
| Decoder settings | the station's, as the #327 replay read them (2026-12-03): `kMinScorePass2` 5, `osdCorrThreshold` 0.05, `nhard` 24, audio Both, ungated, residual candidates, CQ-AP, cross-cycle prior on; automatic threads, effort normal |
| Method | one process per build, `DecodeStagedAsync` per whole window; the partial pass at 13 s was not run |

## Results

| | old | new |
|---|---:|---:|
| decodes (distinct texts per cycle, summed) | 16,762 | 16,898 |
| per cycle | 41.91 | 42.24 (**+0.81 %**) |
| cycles with more / fewer / equal decodes (new vs old) | | 110 / 12 / 278 |
| fits with no valid position, per cycle | 0.750 | **0.000** |
| edge fits (`fit_edge`), per cycle | 0.000 | 1.008 |
| rows that are themselves at an edge | 382 (2.28 %) | 397 (2.35 %) |
| lean wall ms, median / P90 / max | 951 / 1055 / 1189 | 943 / 1054 / 1204 |
| round-0 candidates, median / max | 439 / 563 | 446 / 557 |
| abandoned cycles, errors, warnings | 0 | 0 |

By density (decodes per cycle in the old build): 30-39: +1.06 % (116 cycles); 40-49: +0.81 % (256); 0-29: +0.74 % (5);
50 and more: -0.08 % (23).

### Rows found by only one build

| | new only | old only |
|---|---:|---:|
| rows | **160** | **24** |
| the row itself is at an edge | 16 (10 %) | 1 (4 %) |
| not at an edge, but within 50 Hz of an edge row | 98 (61 %) | 2 (8 %) |
| starts earlier than -1.6 s | 14 (9 %) | 0 |
| first round / later rounds and cross-cycle | 1 / 159 | 3 / 21 |

For comparison, of the rows **both** builds found that are not at an edge, 2.3 % are within 50 Hz of an edge row.

"At an edge" means the published DT is below 0.16 s (starts before the window) or above 2.52 s (ends after it).

## Reading

- The change does what it was built for on real audio: no fit is left without a valid position, and most of the extra
  decodes sit next to a signal at the edge, far above the 2.3 % chance level. They come from the later rounds, which is
  where subtraction matters.
- The gain is small, **+0.81 %**, as the spec expected for this station: about one signal in 44 is at an edge.
- 14 extra rows come from the earlier first candidate (-2.08 s instead of -1.6 s).
- 24 rows are lost. Why was not examined.
- No time cost: the median wall time did not rise.

## The extra decodes against WSJT-X (added on the Captain's word, "check the extra decodes")

WSJT-X's live log of the same night, all 400 cycles (43.5 rows per cycle). Matched by message text; WSJT-X is a
comparison, not a truth source. Counts: `wsjtx_check.txt`, `unconfirmed.txt`, `early.txt`.

| rows | n | WSJT-X lists the text in the same cycle | only in another cycle of the night | never |
|---|---:|---:|---:|---:|
| found by both builds | 16,738 | 15,651 (94 %) | 897 (5 %) | 190 (1 %) |
| **new only** | 160 | **118 (74 %)** | 20 (13 %) | 22 (14 %) |
| old only | 24 | 15 (62 %) | not broken down | not broken down |

**The 22 never listed by WSJT-X:**

- **14 are one message from what looks like one station:** 17:00:15 to 17:13:15, always the same 30 s slot phase, 1053 to
  1055 Hz, DT -2.0 / -2.1, found only in later rounds. The old build never shows it. The regular timing and fixed
  frequency fit a real station whose clock is about 2 s early and more; random false decodes would not repeat one text.
  **This is an inference, not a verification.** That WSJT-X does not search that early is a possible reason it is absent,
  also not verified.
  Provenance (Architect's question; repeat run of the new build, rows identical to the first, `prov.txt`): **none of the
  14 is an AP decode**. 5 are ordinary decodes, 1 a coherent-fallback decode and 8 come from the cross-cycle template
  stage, which works from a previously heard message and so can repeat one. The first of the 14 is ordinary, and the
  6 non-template ones need no earlier message.
- **8 are other rows, wholly inside the window.** Weak real signals and false decodes cannot be told apart here. 8 of the
  other 146 new-only rows is 5 %, against 1 % for rows both builds found.

Of the new-only rows next to an edge signal, 84 % are in the same WSJT-X cycle (82 of 98).

## Predictions (the Architect's; scored at the ruling)

| # | prediction | outcome |
|---|---|---|
| PE4 | decodes per cycle rise by more than 0 and at most 1.0 % | HIT: +0.81 % |
| PE5 | median lean wall time rises by at most 5 % | HIT: -0.8 % |
| PE1 | fully inside fits bit-identical on the first build | from the unit tests, not from this replay |
| PE2, PE3 | S7 and S3c-E50 on `sol` | not measured: the next `sol` sweep |

## Limits

- One night, one band slice, one machine. One run per build.
- The WSJT-X comparison shows agreement, not truth. A false-decode rate cannot be derived from it.
- Rows are matched by message text, per cycle.

## Files

`summary.txt` (the analysis output), `harness/Program.cs`, `analyze.py`. Per-row files hold hashes of message texts and
stay in `D:\Projects\claude\_qa-scratch\replay-328` (outside git).
