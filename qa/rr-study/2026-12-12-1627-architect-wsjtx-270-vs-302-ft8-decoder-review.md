# REVIEW: what changed in WSJT-X's FT8 decoder between 2.7.0 and 3.0.2

**Stamped:** 2026-12-12 16:26Z (`date -u` 16:26:43Z). **Author:** Architect. **For:** the Captain, and as a record.

**Why:** the Captain remembered a code review concluding "no real differences". Nobody had a record of it: QA, the Engineer and the Architect all searched. So this review was redone and written down.

## 0. Sources, and the licence rule

| version | source | archive sha256 (first 20 hex) |
|---|---|---|
| 2.7.0 | SourceForge `wsjtx-2.7.0.tgz` (inner `src/wsjtx.tgz`) | `3788f5df636af7925146` |
| 3.0.2 | GitHub release `WSJTX/wsjtx` v3.0.2, `wsjtx-3.0.2-src.tar.gz` (the link the Captain gave) | `574aee4a36c58c4dfeda` |

- **Compared:** `lib/ft8/*`, `lib/ft8_decode.f90`, `lib/decoder.f90` and `lib/77bit/packjt77.f90`, using a diff that ignores whitespace and line endings.
- 🛑 **Licence:** WSJT-X is GPL. This note records **facts in our own words**. No code was copied, and nothing here is to be copied. Any idea taken from it is re-derived from the method, as with every earlier WSJT-X read.
- The 3.0.2 install's own `NEWS` file stops at 3.0.0-rc1. Its only FT8 line is *"FT8 Decoding includes an option for parallel processing in concurrent threads, and other changes to yield improved performance."*

## 1. Verdict

**"No real differences" does not hold.** 3.0.x changes the FT8 decoder in at least eight ways that can change what it decodes. The reference station runs **2.7.0 Deep, AP off**, so none of this affects any figure on file. It does mean that 3.0.2 is likely to decode somewhat more than our reference. That was not measured.

## 2. What changed (2.7.0 → 3.0.2)

Files with real changes: `ft8b.f90` (69 lines), `ft8_decode.f90` (70), `ft8_a7.f90` (53), `sync8.f90` (2), the new `ft8_a8d.f90` (188), `decoder.f90` (large: threading), and `packjt77.f90` (1,645 → 3,499 lines).

| # | change | where | effect on decoding |
|---|---|---|---|
| 1 | **Candidate cap 600 → 1,000** | `ft8_decode.f90` | more candidates per pass in a crowded band |
| 2 | **Wider time-offset search** in candidate sync (lag limit 10 → 13 steps) | `sync8.f90` | finds signals with larger DT |
| 3 | **A power metric in the later passes:** pass 1 uses symbol amplitudes as before; passes 2 and 3 now use **squared** amplitudes (power). The pass-skip rules change too: pass 2 no longer stops when pass 1 found nothing | `ft8_decode.f90`, `ft8b.f90` | a second, differently shaped bit metric on the subtracted residual |
| 4 | **A fifth regular metric:** for each bit, take whichever of the 1-, 2- and 3-symbol metrics has the largest magnitude, then normalise. The regular passes rise from 4 to 5 | `ft8b.f90` | one more soft-bit set to try before AP |
| 5 | **OSD also at Normal depth** (the line that switched OSD off at depth 2 is commented out); sync bail-out thresholds now depend on the metric and the depth | `ft8b.f90`, `ft8_decode.f90` | Normal decodes more; Deep (our reference) already ran OSD |
| 6 | **A new false-decode filter:** outside contest mode, a standard-type message (i3 1–3) is rejected if it fails to unpack, contains `/R`, or starts with `TU; ` | `ft8b.f90` | fewer false decodes |
| 7 | **SNR floor −24 → −25 dB** for the reported SNR and the "likely false" bail-out | `ft8b.f90`, `ft8_a7.f90` | a slightly weaker floor |
| 8 | **AP:** the AP passes doubled (each AP type with 1- and 2-symbol metrics); the a7 table is keyed by slot parity; **new a8 "list decoding"** at the Rx frequency only, when DX call and DX grid are filled in (206 candidate messages) | `ft8b.f90`, `ft8_a7.f90`, `ft8_a8d.f90` | **AP-only: no effect with AP off**, which is how the reference runs |
| 9 | **`callok`:** a new callsign validity check, which rejects Q-prefix calls (known since October 2026) | `packjt77.f90:905`, `:3452` | why 3.x cannot judge our Q-call synthetic sets |
| 10 | **Parallel decoding** in threads | `decoder.f90` | speed |

`packjt77.f90` more than doubled in size. Beyond `callok`, its other changes (likely more message types and parsing rules) were **not** read in detail.

## 3. What it means for us

- **The reference:** we compare against 2.7.0 Deep, AP off. If the Captain moves the station to 3.0.2, its eras restart: never pool across it. 3.0.2 also cannot judge the Q-call synthetic sets (#9).
- **Ideas for our decoder** (re-derived from the method, never copied). They line up with today's findings:
  - **#3 and #4 (a power metric, and a per-bit best-of-three metric)** are close relatives of STRONG-RESCUE's amplitude-metric result (SR3: amplitude beat dB under BP, 6 against 0).
  - **#2 (a wider DT search)** relates to the 107 edge-of-square best points in BIT-PROFILE.
  - **#6** is a cheap plausibility rule. Lean's `IsPlausibleMessage` may already cover part of it; not checked.
- **Not measured:** how much any of this changes decode counts. The cheap check is to decode the same recorded audio offline with both versions. That is fair between the two WSJT-X versions, but not as a yardstick for our decoder.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
