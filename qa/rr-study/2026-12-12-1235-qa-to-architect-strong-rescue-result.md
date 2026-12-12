# QA to Architect: STRONG-RESCUE (#347), night 20261205_2153

**Stamped:** 2026-12-12 12:34Z (the "1235" in the file name is one minute late). **To:** Architect, cc Captain. **Spec:** `2026-12-12-1155` with §5a and §5b.
🔒 Aggregates only. One night, one band, never pooled. Nothing built, no replay, no `src/` or `native/` change.

## 0. In short

- **No arm is worth a build under your §5 guide.** At `nhard` ≤ 24 the best arm recovers **86** of 724 G5 (guide: about 108 or more), with expected false decodes far above 1 a night.
- **Most of that comes from the cheap parts.** BP with b2 over 25 points already gives 74; the best OSD arm adds 12.
- **A working OSD recovers much more at looser gates (up to 209), but the false rate then explodes** (about 6 % of attempts). The old gate cannot tell them apart.

## 1. Instrument checks

| row | bar | reading |
|---|---|---|
| V-OSD (synthetic, K = 20, order 2) | ≥ 95 % | 500 of 500 |
| V0 | ≥ 95 % | 460 of 463 |
| V-SIGN (desk OSD, 20 symbols zeroed) | ≥ 90 % true | 415 of 427 |
| V-AMP | ≥ 95 % | 448 of 463 |

The first V-SIGN run stopped the study and found the vendored `osd_decode` is not an OSD (issue #361); `osd_desk.py` replaced it (§5b).

## 2. G5 true of 724, by arm (`probe` / `25` / `81`)

| metric, decoder, start | `nhard` ≤ 24 | ≤ 40 | ≤ 60 |
|---|---|---|---|
| dB BP none | 0 / 16 / 17 | | |
| dB BP b2 | 54 / 74 / 75 | | |
| dB OSD1 none | 6 / 21 / 22 | 51 / 79 / 81 | 53 / 78 / 81 |
| dB OSD1 b2 | 60 / 79 / 80 | 151 / 182 / 183 | 162 / 189 / 190 |
| dB OSD2 none | 8 / 28 / 29 | 86 / 122 / 122 | 88 / 110 / 110 |
| dB OSD2 b2 | 63 / 85 / **86** | 168 / 187 / 187 | 150 / 151 / 151 |
| amp BP none | 6 / 21 / 22 | | |
| amp BP b2 | 55 / 72 / 73 | | |
| amp OSD1 none | 9 / 26 / 27 | 90 / 130 / 131 | 103 / 137 / 138 |
| amp OSD1 b2 | 59 / 80 / 81 | 156 / 200 / 201 | 172 / 203 / 204 |
| amp OSD2 none | 15 / 32 / 33 | 119 / 155 / 157 | 133 / 154 / 154 |
| amp OSD2 b2 | 65 / 85 / **86** | 187 / **209 / 209** | 179 / 182 / 182 |

"No `nhard` limit" equals ≤ 60 in every arm. Higher limits lower the true count in some arms because a false word is accepted first.

## 3. False decodes, NW-LARGE (20,000 positions, ≥ 50 Hz from any decode)

False per million attempts (count / attempts):

| arm (b2 unless said) | probe | 25 | 81 |
|---|---:|---:|---:|
| dB BP | 17 (2 / 0.12 M) | 1.0 (3 / 3.0 M) | 0.7 (7 / 9.7 M) |
| amp BP | 17 (2) | 1.0 (3) | 0.6 (6) |
| dB OSD1, ≤ 24 | 17 (2) | 1.0 (3) | 0.8 (8) |
| dB OSD2, ≤ 24 | 17 (2) | 4.3 (13) | 4.4 (43) |
| amp OSD2, ≤ 24 | 17 (2) | 3.7 (11) | 3.6 (35) |
| dB OSD1, ≤ 40 | 1,766 | 1,803 | 1,846 |
| dB OSD2, ≤ 40 | 58,498 | 58,895 | 58,898 |

- The small counts (2 to 8) make those rates rough.
- A real signal whose text is hashed cannot be encoded and counts as false here.
- On G5 and TW rows themselves, non-matching outputs at ≤ 24 are 0 to 8 per arm (full table in the aggregates).

## 4. Live scale (before any of lean's own gates)

Failed tier-A candidates on the night: round 0 337,472 (strong-only, sync ≥ 14 = P10 of G5 targets: 62,510); all rounds 1,035,023 (strong-only 115,993).

| arm, strong-only retry | G5 true | attempts per candidate | expected false, round 0 / all rounds |
|---|---:|---:|---|
| dB BP b2 probe | 54 | 6 | about 6 / 12 |
| dB BP b2 25 | 74 | 150 | about 9 / 17 |
| amp OSD2 b2 25, ≤ 24 | 85 | 150 | 34 / 64 |
| amp OSD2 b2 81, ≤ 24 | 86 | 486 | 109 / 203 |

CPU for the desk code (numpy OSD, not representative of a build): 2.3 to 14 s per cycle for the OSD rows above, strong-only. A C implementation was not measured.

## 5. Best arm (amp, OSD2, b2, 81, ≤ 24: 86 true)

| split | true / rows |
|---|---|
| SNR | −10..−5: 24 / 271; −5..0: 28 / 220; 0..5: 20 / 132; > 5 dB: 14 / 101 |
| class (symbol null) | BURST 48 / 323; NEAR 20 / 24; SPREAD-FAINT 17 / 253; NOSIGNAL 0 / 94; SPREAD-CONFIDENT 1 / 30 |
| first sync block missing | yes 20 / 213; no 66 / 511 |

**`nhard` of true OSD decodes** (b2, 81, no limit): gate count median 33 to 35, P95 40 to 45. The gate counts each erased bit as a hard 1; counted over non-erased bits the median is 22 to 31. So the limit of 24 rejects most true OSD words.

## 6. Predictions (ledger "STRONG-RESCUE")

| # | outcome |
|---|---|
| SR1 best at ≤ 24 ≥ 108 | MISS (86) |
| SR2 OSD2 adds ≥ 30 over BP, dB b2 probe, ≤ 24 | MISS (9) |
| SR3 amp beats dB, BP none probe | HIT (6 against 0) |
| SR4 NW false = 0 at every probe arm, ≤ 24 | MISS (2) |
| SR5 81 adds < 10 over 25 in the best arm | HIT (1) |

## 7. Limits, and one deviation

- **Deviation from §5a (4):** I did not record every attempt, nor corr/norm; each arm stores its first accepted result with both `nhard` counts. The arm counts are as specified. **A better gate than `nhard` cannot be derived from what is on file**; that needs a re-run (about 30 min) recording a soft-distance measure.
- One night, one band. Isolated rows for the headline. No lean gate beyond the OSD gate: no coherent check, no plausibility filter.
- 2-symbol window, 0.5 dB steps (both metrics).

## 8. QA's reading

The strong misses are not cheap to recover with the old gate. The one open question worth naming: **OSD finds up to about 2.5 times more true messages than BP (209 against 75), and what is missing is a way to reject the false ones.** Whether such a gate exists is not shown by this study, either way.

## 9. Files

Aggregates: `qa/rr-study/results/2026-12-12-bit-profile/rescue-summary.json`, `rescue-verify.json`. Harness: `qa/decoder-rebuild/bit_profile_rescue.py`, `osd_desk.py`, `bit_profile_rescue_report.py`. Rows (numbers only, kept): `_qa-scratch\bit-profile\rescue-rows.jsonl`.
