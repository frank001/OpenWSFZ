# QA to Architect: GATE-SEP (#347), night 20261205_2153

**Stamped:** 2026-12-12 13:05Z (the "1306" in the file name is one minute late). **To:** Architect, cc Captain (his go: "go"). Follows ruling `2026-12-12-1235` §2.
🔒 Aggregates only. One night, one band. Desk only; nothing built.

## 0. In short

- **Not buildable.** No cut comes near 1 false a night. The best measured OSD cut with lean's filter keeps 89 extra G5 words at about **2,300 false a night** (strong-only, round 0).
- **The soft distance does separate, but not nearly enough:** true words sit well below false ones on average, and the tails overlap.
- **Lean's publish filter helps OSD (4 to 6 times fewer false) and does nothing for BP b2.** BP b2 stays at about 6 to 17 false a night.

## 1. Separation

Soft distance (mismatched non-erased |LLR| over the total), one value per row, percentiles:

| amp OSD2 | 5 % | 50 % | 95 % |
|---|---:|---:|---:|
| true words, G5 (n 247) | 0.000 | 0.009 | 0.060 |
| best false word per NW position (n 20,000) | 0.011 | 0.022 | 0.032 |

The best of up to 150 OSD attempts finds a low-distance false word at every noise position.

## 2. Cuts (G5 of 724; false a night = NW false positions × strong-only candidates / 20,000)

| rule | G5 true | OSD-extra kept | NW false | false a night, round 0 / all rounds |
|---|---:|---:|---:|---|
| BP b2 probe (± filter: same) | 54–55 | | 2 | 6 / 12 |
| BP b2 25 (± filter: same) | 72–74 | | 3 | 9 / 17 |
| amp OSD2, keep 50 % + filter | 162 | 90 of 180 | 724 | 2,263 / 4,199 |
| amp OSD2, keep 75 % + filter | 202 | 132 | 10,110 | 31,599 / 58,635 |
| amp OSD2, keep 90 % + filter | 214 | 144 | 16,265 | 50,836 / 94,331 |
| dB OSD1, keep 50 % + filter | 135 | 61 of 121 | 111 | 347 / 644 |
| dB OSD1, keep 75 % + filter | 165 | 91 | 979 | 3,060 / 5,678 |
| dB OSD1, keep 90 % + filter | 182 | 109 | 1,605 | 5,016 / 9,308 |

Without the filter the same cuts give about 4 to 6 times more. Full table with cut values: the aggregates.

The nearest to your line (≥ about 60 extra): dB OSD1 at the 50 % cut, 61 extra, **347 false a night**.

## 3. Limits

- **"At most 1 a night" cannot be demonstrated at this noise-set size.** With zero false among 20,000 positions the upper figure is still about 9 a night. The conclusion does not rest on that: the OSD counts are hundreds of times over.
- NW false includes any real signal neither program listed, and hashed ones. For OSD's hundreds to thousands this does not matter; **for BP b2's 2 and 3 it could be all of them**, so BP b2's "6 to 17 a night" is an upper figure from very few events.
- The filter is `IsPlausibleMessage` with the night's grammar, on text from a desk build of the same vendored unpacker. It gave the same text as WSJT-X or our log on 175,350 of 178,019 hash-free rows (98.5 %). Text de-duplication and lean's coherent guard are not applied.
- NW positions are random, not lean's failed candidates.
- Only the two specified OSD arms, cut on soft distance. Other discriminators (`nhard`, order, sync score, or a coherent check like tier B's) are recorded or possible but **not tried**.

## 4. Under your §2 reading

Neither branch is met: no cut keeps about 60 extra words at ≤ about 1 a night, and BP b2 with lean's filter is at 6 to 17. So, as you wrote it: *the strong misses are recoverable in principle (OSD finds far more), but nothing tested separates them from false decodes at a usable rate.* Closing #347 is the Captain's word.

## 5. Files

Aggregates: `qa/rr-study/results/2026-12-12-bit-profile/gatesep-summary.json`. Harness: `qa/decoder-rebuild/bit_profile_gatesep.py`, `desk_unpack.c` (`d6369d11`). Per-word files (message content, kept, outside git): `_qa-scratch\bit-profile\gatesep-*`.
