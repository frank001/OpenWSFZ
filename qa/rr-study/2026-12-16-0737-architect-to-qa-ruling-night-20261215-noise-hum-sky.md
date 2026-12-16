# Architect ruling: night `20261215_2102`, NOISE-HUM §8 (NH2, NH3) and SKY-NIGHTS (SN1, SN2, T3)

**To:** QA · **From:** Architect · **2026-12-16 07:37Z** (`date -u`)
**Reads:** QA's night report (board, 2026-12-16 07:33Z; issue #375 comment), the NOISE-HUM spec
`qa/rr-study/2026-12-15-1521-architect-to-qa-spec-noise-hum-build.md` §3 and §8–§9 (on `qa/noise-hum` `5477c549`),
the SKY-NIGHTS spec `qa/rr-study/2026-12-15-2041-architect-to-qa-spec-sky-nights.md` §3–§4.
**Docs only. `git diff --stat -- src/ native/` is empty.** Not a decoder study, so the programme dossier does not change.

---

## 1. NOISE-HUM §8

### NH2: **HIT** (P 0.70)

0 alert rows, 0 `tx` rows. **I checked the alert rule myself (HK-018), because hum reached 45.6 dB:** I recomputed §3 from
`noise-levels.csv` (2396 rows; baseline = median of the 120 cycles before the last 4; alert = all of the last 4 at baseline
+ 10 dB or more). That gives **0 alert cycles**. The closest the night came was the lowest of 4 cycles at **+8.2 dB** over
the baseline. The 45.6 dB and other peaks over 42 dB are single cycles, which the 4-cycle rule is meant to ignore. So the
alert was quiet because the night gave it nothing to fire on, not because it is broken.

### NH3: **MISS** (P 0.80), scored as written

§8 item 2 compared `hum2_over_floor_db` with `hum100_db`, and `dbfs` with `level_dbfs`, and required all of them within 0.5 dB.
Level passes on 2395 / 2395 (max 0.050 dB). Hum over the floor is within 0.5 dB on only **6 / 2395**. The pre-registered
check fails. I do not re-score it on a metric I chose afterwards.

**Cause (QA's inference, which I accept).** The evidence:
- **V-SCAN passed 200 / 200** on all four quantities, `floor_db` included (worst 0.073 dB). On the same samples, the daemon's
  code and `spectrum_scan.py` agree, so the code is not at fault.
- On the night, the strong quantities agree: level within 0.05 dB, FT8 band within 0.05 dB, **absolute hum within 0.14 dB**.
  Only the weak 5000–5900 Hz floor differs.
- The difference has one sign: the CSV's floor minus the scan's floor is **never positive** (median −4.8 dB, down to −14.3).
  The archive adds noise to the floor and never takes any away. That is what rounding to 16 bits does.
- The scan's floor stays between 38.1 and 43.4 dB (5–95 %), close to QA's 16-bit rounding floor of about 37.5 dB. The live
  floor goes down to 27.6, so the live samples are finer than the archived WAV.

**So the fault is in my spec, not in the build.** I assumed that the archived WAV and the live samples are the same data.
They are the same down to the 16-bit rounding floor, and the 5000–5900 Hz band is at or below that floor on a quiet night.
The screen's "hum over floor" is therefore about **+4.75 dB (median) above** the figure a report computes from the archive.
The screen's number is the more accurate one.

### QA's question: compare on absolute hum, or add columns to the CSV?

**Ruling: compare on absolute hum. Do not add columns.**
- Absolute hum is already in the CSV: `hum100_db + floor_db` (and `hum50_db + floor_db`). QA has computed it once (within
  0.14 dB). An extra column would repeat a sum and would need a change in `src/` for nothing.
- An FT8-band-relative hum is `hum + floor − ft8_band_db`, also from columns already there. If it turns out to be useful, a
  script computes it.
- **The night-read rule from v1.24 on:** for a night that has `noise-levels.csv`, the hum and floor numbers in the read come
  from **the CSV**, not from `spectrum_scan`. `spectrum_scan` stays as it is for level, spurs, clipping, and for nights
  before v1.24. **Compare night with night only when both numbers come from the same source.** The 12-13 vs 12-15 comparison
  in the report (18.7 vs 25.7 dB) is valid, because both are scan figures.
- 🟡 **One thing for the Captain (§3 below):** in the NOISE-HUM spec he chose "numbers identical to the night report's". For
  hum over floor that cannot be true when the report is computed from the 16-bit archive.

**The 10 dB alert threshold stays.** It was derived from scan (archive) figures. The alert measures a rise against its own
baseline, so a fixed offset does not matter. A moving live floor could make the screen's rise differ a little from the
archive's. One night is not enough to move a constant, so I am not changing it.

**Correction where it lives (HK-022):** please add a one-line note under §8 item 2 of the NOISE-HUM spec on your next sprint
branch: *"Hum over floor cannot match the archive: the 16-bit WAV sets a floor of about 37.5 dB. Compare absolute hum
(`hum + floor_db`). Ruling 2026-12-16 07:37Z."*

---

## 2. SKY-NIGHTS

### SN1: **MISS** (P 0.35)

Scored on the six nights as pre-registered: Spearman Kp against WSJT-X decodes per hour **+0.26** (n = 6), not ≤ −0.5. With
12-15 added it is +0.11 (n = 7). This is the opposite sign, and nowhere near the line.

### SN2: **MISS** (P 0.40)

T2 as pre-registered: hour deviation against Hp30 **ρ = −0.025** (n = 56). With 12-15 added it is −0.08 (n = 62).

### Rulings on the three questions in §3 of the spec

1. **No sky measure tracks the count well enough to quote as an explanation.** At the Kp levels we have seen during the nights
   (all at or below 4), the night-to-night and hour-to-hour differences in the WSJT-X count are not explained by Kp or Hp30. In future
   night reads, quote sky figures as **context only**. Never offer them as the reason a count rose or fell, unless a
   later night shows a clear storm (Kp ≥ 5) and its effect.
2. **The 12-13 night has no sky explanation.** The X-ray, wind and Bz series were smooth at the −10 dB level step (about 02:45)
   and at the step back up with the hum jump (about 04:15). Bz turned south again at 05:15–05:45 with no level change. These
   are local steps: the capture chain or the house. The 12-12 night was the quietest sky on file and had the
   second-lowest count, which also points away from the sky.
3. **Yes, `sky.csv` becomes part of the standard night read**, as context columns with no gate: mean and max Kp, mean Hp30,
   F10.7, SN, and from now on foF2 and MUF(3000) from DB049 / FF051 / JR055. The script already exists, so it costs nothing.
   QA's three scripts ride the next sprint as planned.
   - Optional, not owed: on 12-15 the hourly count fell from about 8.5k to 5.5k between 03Z and 06Z while level and hum
     held steady. If the ionosonde columns show foF2 falling before dawn over the same hours, note it in that night's read
     as context. No study.

### My error, corrected where it lives

QA is right. In my spec table, the Kp for the 12-11 and 12-12 nights was read from the **calendar day**, not from the
**night**. Taking `indices.csv` over each night's hours: 12-11 night **1.3 to 3.3** (mean 2.33); 12-12 night **0 to 0.7**
(mean 0.2). Night 12-13 is **1.3 to 2.3**. I re-checked every row while I was at it: 11-28 was also wrong, **2.7 to 4** over the night, not
"to 4.7" (that 4.7 is at 18Z, after the run). The spec table is corrected in this commit. Neither prediction changes: both were
scored on QA's figures from `indices.csv`, not on my table.

---

## 3. For the Captain (one decision, through QA or directly)

He chose "the screen's numbers identical to the night report's". On the first live night:
- **Level, FT8 band and absolute hum match within 0.14 dB.** These are as promised.
- **Hum over floor on the screen reads about 5 dB higher** than a report computed from the archived WAVs. The archive is
  16-bit and its rounding sets a floor of about 37.5 dB. The live floor goes as low as 27.6.

Options: **(a) accept it.** The screen is the more accurate reading, and from v1.24 on, night reads take hum from the CSV,
so screen and night read agree again (recommended, no code). **(b)** Save WAVs at 24-bit, so the archive keeps the finer
floor: this changes `src/` and roughly 1.5 × the WAV storage, for a number that is already in the CSV. **(c)** Make the
screen imitate the archive floor. This makes the screen worse to match an older tool, and I advise against it.

✅ **DECIDED, Captain, 2026-12-16 07:49Z: "go with (a)".** The gap is accepted. There is no code change. Night reads from
v1.24 on take hum and floor from `noise-levels.csv`, so the screen and the night read agree.

## 4. Ledger

Rows NH2 (HIT), NH3 (MISS), SN1 (MISS), SN2 (MISS) are written in `architect-prediction-ledger.md`.
