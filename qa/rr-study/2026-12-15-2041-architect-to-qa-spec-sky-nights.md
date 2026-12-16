# Architect to QA: spec SKY-NIGHTS, past endurance nights against sky conditions

**Stamped:** 2026-12-15 20:41Z (`date -u` 20:41:30Z). **To:** QA. cc Captain.
**Ordered by:** the Captain, 2026-12-15: "the hum metrics log change is about to merge. we can use it in the next
endurance run. let qa compare the past nights."
**Branch:** `arch/sky-nights` (off `main` `469c0c79`). Docs only. Not a decoder study: no dossier §11 change.

Desk work only, no decoding, no replay (minimal test rules, Captain 2026-11-24). Aggregates only (HK-037): any
per-message working file stays in `D:\Projects\claude\_qa-scratch\sky-nights\`, read by code; the report carries counts.

## 0. What is already known

**The sky data** is DevOps' logger `tbd-sky` on dc1. Read it with `ssh dc1-claude` (user `claude`, key pinned in
`~/.ssh/config`). **Read only:** DevOps owns it and takes no requests (standing rule); copy what you need into the job
folder and work there. Data folder `/var/lib/tbd-sky/data/` (polled every 15 min; `status` shows the last poll and failures):

| File | Contents | Covers |
|---|---|---|
| `indices.csv` (`index,t_utc,value,status`) | `Kp` (3-hourly), `Hp30` (30-min), `Fobs` (F10.7, daily), `SN` (sunspot number, daily) | from **2026-11-01** |
| `fast-YYYY-MM-DD.csv` | 5-min bins: X-ray long/short max, protons, solar wind `bt_mean`, `bz_mean`, `bz_min`, speed, density | from 2026-12-13 17:35Z |
| `iono-YYYY-MM-DD.csv` | per ionosonde: `fof2_mhz`, `mufd_mhz`, `hmf2_km`, `confidence` | from 2026-12-14 ~10:40Z |
| `stations.csv` | ionosonde codes, names, positions | |

All values are marked `pre` (preliminary) today; GFZ revises them for 10 days. Record the `status` you used.

**The nights:** six endurance nights fall inside the index coverage, all on 40 m (dial 7.074, from each `arm_config.json`),
each in its own era (from each `ERA.txt`):

| Night | Era (short) | Kp during the night (Architect's look, `indices.csv` 2026-12-15) |
|---|---|---|
| `20261114_2312` | XC ON, v0.72; USB Audio CODEC direct | 0 to 1.7 |
| `20261128_0038` | FG ON | **2.7 to 4** (the most disturbed; corrected 2026-12-16, was "to 4.7": the 4.7 is at 18Z, after the night) |
| `20261205_2153` | v1.10 sprint | 1 to 3.3 |
| `20261211_2352` | v1.17 Hound UI | 1.3 to 3.3 (corrected 2026-12-16; was "0.7 to 3", read from the calendar day) |
| `20261212_2351` | v1.19 OSD-RESCUE | 0 to 0.7 (corrected 2026-12-16; was "0.7 to 3.3", read from the calendar day) |
| `20261213_2133` | v1.22 PATH-LOG | 1.3 to 2.3 (corrected 2026-12-16; was "0.3 to 2.3") |

Correction 2026-12-16 (QA caught it, ruling `2026-12-16-0737-…-ruling-night-20261215-noise-hum-sky.md`): every row is now
read over the night's own hours (3-hourly Kp slots the run overlaps). Before, 11-28 and 12-11 to 12-13 had taken values
from outside the night.

- The 12-13 night had fewer signals (WSJT-X 30,306 decodes in 9.4 h, board 2026-12-14 14:35Z) and was geomagnetically
  **quiet**, so Kp alone does not explain that one. Say what the data shows; do not start from my reading.
- Only `20261213_2133` has `fast` data; **no past night has ionosonde data**. Those two come in from the next night on.
- Each night folder has `spectrum_scan.json` (capture level, floor, hum per window), `audio_setup.jsonl` and WSJT-X's
  `ALL.TXT` beside ours.

## 1. What to compute

Use only the hours in which both WSJT-X and our app were running (from the night's own records).

**Per night (table T1):**
- WSJT-X decodes per hour, and distinct WSJT-X calls per hour (counted in code, counts out only).
- WSJT-X median SNR.
- Capture level (median) and hum (median) from `spectrum_scan.json`.
- Mean and max Kp, mean Hp30, F10.7 and SN for the night.
- Our matched rate and OWS-only rate, **labelled with the era and not compared across nights** (eras are never pooled).
  They are there to show whether anything sky-shaped moves them; they are against WSJT-X on the same air, so I expect not.
- Anything in the night's records that changes what WSJT-X could hear (audio chain, WSJT-X version, gaps), one line each.

**Per UTC hour (T2):** 40 m at night depends strongly on the hour, so compare each hour with the same UTC hour on the
other nights:
- For each night and UTC hour: WSJT-X decodes in that hour, divided by the median over the nights for that UTC hour
  (the hour's **deviation**; only hours present on at least 4 nights).
- The hour's Hp30 (mean of its two 30-min values) and Kp.
- Spearman ρ of deviation against Hp30, all night-hours together, with n.

**Night 12-13 alone (T3):** the 5-min `fast` series (X-ray long max, `bz_min`, wind speed) against WSJT-X decodes per
15 min, and against the capture level and hum. One plot (PNG) and a sentence: did anything in the sky move when the
count fell, or when the level stepped at ~02:50Z and ~04:20Z?

Six nights is a small sample. This is a description, not a gate: no pass/fail line, and no decoder conclusion follows from it.

## 2. For the next endurance night (v1.24, NOISE-HUM)

Keep the T1/T2 script in `qa/` so it runs on the next night's folder unchanged, and extend it for that night with:
- the app's own `noise-levels.csv` (level and hum per cycle; NOISE-HUM spec §8 checks NH2/NH3 stay as written);
- the `fast` series and the ionosonde readings for **Dourbes DB049, Fairford FF051, Juliusruh JR055** (nearest three):
  foF2 and MUF(3000) per reading.

Copy the night's sky extract (numbers only, no personal data) into the night's results folder as `sky.csv` when you
gather the night (HK-016), so the night stays readable if dc1's data moves.

## 3. What I will rule on

1. Whether any sky measure tracks the WSJT-X count (T1, T2) clearly enough to quote as context when reading future nights.
2. Whether the 12-13 night (low count, level step, hum) has a sky explanation (T3).
3. Whether a `sky.csv` column set becomes part of the standard night read.

## 4. Predictions (scored at the ruling; ledger rows then)

| # | Prediction | P |
|---|---|---:|
| SN1 | Across the six nights, WSJT-X decodes per hour fall as mean Kp rises: Spearman ρ ≤ −0.5 | 0.35 |
| SN2 | T2: hour deviation against Hp30 gives ρ ≤ −0.3 | 0.40 |

Both are low because the sample is six nights, Kp stayed at or below 4.7, and 40 m at night often holds up through
moderate disturbance. No prediction on our own rates: each night is its own era, so there is nothing mechanical to test.
