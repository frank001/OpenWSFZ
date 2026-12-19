# 2026-12-15/16 40 m endurance night, NOISE-HUM build 5477c549 (v1.24, unmerged PR #378) -- FINAL REPORT

**Window (UTC):** `2026-12-15`, 9.96h -- see Section 1 for the mechanical start/end.  
**Build:** `HEAD`@`5477c549d5cc`, shim `20260096`, DLL SHA256 `e11dec96…`, `osd_nhard_max=24`  
**Radio chain:** FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074)  
**Purpose:** First live night on v1.24 (NOISE-HUM: `noise-levels.csv`, the level and mains-hum read-out) and the first on the OSD-RESCUE3 default (v1.23). Question: does the new log agree with the night report's scan, and does the night read the same against WSJT-X, PSK Reporter and the tbd-sky data. Own era; never pooled.  
**Generated:** 2026-12-16T07:41:48Z (`date -u`, HK-017)

---

## 1. Run completion & health

- Supervisor phase: `DONE`. PRECHECK `all_pass`: `True`. HK-019 orphan check: **clean**.
- Final heartbeat: `consecutive_restarts`=0, `captureRestartCount`=not recorded, `watchdogRestartCount`=not recorded.
- Decode counts: OpenWSFZ 79,330; WSJT-X (reference) 78,697; matched 72,654.
- No out-of-band event. Station radio on and antenna connected (his word); capture level steady (-28 to -26 dBFS per 15 min), no silent or hot WAV, one clipping WAV. Audio-setup sampler coverage 100.0 % of 35,942 s. CAT off, auto-answer off, no TX, external reporting off, remote access off.
- `noise-levels.csv`: 2,396 rows for 2,391 ALL.TXT cycles (5 rows without a decode), 0 `alert` rows, 0 `tx` rows. Architect ruling (qa/rr-study/2026-12-16-0737-...): NH2 hit; NH3 miss as written, because the archive-based report floor is the 16-bit quantisation floor. Compare hum on absolute power (hum + floor_db), and take hum and floor from `noise-levels.csv` from v1.24 on.

## 2. Spectrum anomaly scan

**Method:** every one of the 2,395 cycle WAVs in `owsfz/wav/` read in full, no subsampling (`spectrum_scan.py`, this directory; full results `spectrum_scan.json`).

| Check | Result |
|---|---|
| Files read / errors | 2,395 / 2,395 ok, **0 errors** |
| Format consistency | 100% consistent |
| Clipping (samples >= 32760) | **1 file(s)** |
| Dropouts / hot spikes | 0 / 0 files |
| Level stability | median -26.96 dBFS, MAD 0.85 dB, range -31.89 to -22.02 dBFS |
| Sub-passband hum (45-125Hz) | 18.69 dB over floor (median) |
| In-band >40dB spur candidates | 2,027 files |

### Level over the run

![Capture level over the run](spectrum_scan_level_timeseries.png)

### Representative single-cycle spectrum

![Representative single-cycle spectrum with analysis bands annotated](spectrum_scan_example_spectrum.png)

Representative file: `261216_011000.wav`.

### Sub-passband hum

![Sub-passband hum band over the run](spectrum_scan_hum_timeseries.png)

**Hum verdict:** diverges from control by -7.0 dB -- investigate, do not assume chain-caused without more data

### In-band spur candidates

![In-band spur candidate frequency spread](spectrum_scan_spur_histogram.png)

**Spur verdict:** RESOLVED: real station traffic, not a hardware/decoder artefact -- 1162 decodes, 112 distinct messages at 1410 Hz, SNR range [-30, 31].

### Welch PSD / STFT comparison

![Welch PSD and STFT spectrogram comparison](spectral_trace.png)

Panels: QUIET, TYPICAL, LOUD, SPUR-RESOLVED.

## 3. Matched-decode ANOVA (OpenWSFZ vs live_wsjtx, n=72,654 pairs)

Recomputed directly from both `ALL.TXT` files via `anova_common.py` -- the same module `endurance_anova_wsjtx.py` and `render_dossier.py` both call -- not parsed from rendered markdown.

### Grid-alignment gate (per HK-021, 2026-08-02 correction)

| appraiser | unique ts | on-grid | G | row | verdict |
|---|---:|---:|---:|---|---|
| OpenWSFZ | 2,391 | 2,391 | 1.0000 | ROW 1 | PASS |
| Reference | 2,390 | 2,390 | 1.0000 | ROW 1 | PASS |

### Decode coverage

- OpenWSFZ decoded **79,330** messages; reference decoded **78,697**.
- **72,654** matched (91.6% of OpenWSFZ, 92.3% of reference).
- OpenWSFZ-only: **6,676** (8.4%). Reference-only: **6,043** (7.7%).

OWS-only 8.4 % (6,676 rows): 6,676 testable, PASS 94.9 % (matched rows 95.8 %), estimated real share 0.98. Pool: WSJT-X's log; a station WSJT-X never heard counts as not seen.

### SNR (dB)

![Matched-decode SNR scatter](anova_report_snr_scatter.png)
![Per-Part residual vs reference SNR](anova_report_snr_residual.png)

| Source | SS | df | MS | F | P |
|---|---:|---:|---:|---:|---:|
| Part | 15345705.6870 | 72653 | 211.2192 | 14.349 | 0.0000 |
| Appraiser | 262141.9942 | 1 | 262141.9942 | 17808.395 | 0.0000 |
| Residual (confounded with interaction, n=1/cell) | 1069462.0058 | 72653 | 14.7201 | | |
| Total | 16677309.6870 | 145307 | | | |

Appraiser means (SNR (dB)): OpenWSFZ **-7.0218 dB**, reference **-4.3355 dB**, grand mean -5.6787 dB.

### DT (time offset) (s)

![Matched-decode DT (time offset) scatter](anova_report_dt_scatter.png)
![Per-Part residual vs reference DT (time offset)](anova_report_dt_residual.png)

| Source | SS | df | MS | F | P |
|---|---:|---:|---:|---:|---:|
| Part | 20492.1431 | 72653 | 0.2821 | 306.452 | 0.0000 |
| Appraiser | 16790.6559 | 1 | 16790.6559 | 18242983.195 | 0.0000 |
| Residual (confounded with interaction, n=1/cell) | 66.8691 | 72653 | 0.0009 | | |
| Total | 37349.6681 | 145307 | | | |

Appraiser means (DT (time offset) (s)): OpenWSFZ **0.8448 s**, reference **0.1650 s**, grand mean 0.5049 s.

### Frequency offset (Hz)

![Matched-decode Frequency offset scatter](anova_report_freq_hz_scatter.png)
![Per-Part residual vs reference Frequency offset](anova_report_freq_hz_residual.png)

| Source | SS | df | MS | F | P |
|---|---:|---:|---:|---:|---:|
| Part | 74896319886.4851 | 72653 | 1030877.1818 | 2810927.032 | 0.0000 |
| Appraiser | 158.2956 | 1 | 158.2956 | 431.630 | 0.0000 |
| Residual (confounded with interaction, n=1/cell) | 26644.7044 | 72653 | 0.3667 | | |
| Total | 74896346689.4851 | 145307 | | | |

Appraiser means (Frequency offset (Hz)): OpenWSFZ **1474.4139 Hz**, reference **1474.4799 Hz**, grand mean 1474.4469 Hz.

### Caveat (structural, not a defect)

With one observation per Part x Appraiser cell, the interaction term and the residual/error term are mathematically confounded for every response above -- the standard property of an unreplicated factorial design. Cross-run comparison and interpretation of these numbers is Architect/Captain/QA-judgement territory, not this script's -- see Section 4.

## 4. HK-036 Section 4 read (historical trend)

| Date | Band | Hours | nhard | Ref. | Radio chain | G | Matched pairs | Matched % of ref | OWS-only % | SNR gap (dB) | DT gap (s) |
|---|---|---:|---:|---|---|---:|---:|---:|---:|---:|---:|
| 2026-09-22 | 40m | 12.0 | 40 | live_wsjtx | Yaesu FT-991A -> Voicemeeter Out B1 | 1.0000 | 55,010 | 59.8 | 0.8 | -2.824 | +0.6548 |
| 2026-09-23 | 40m | 24.0 | 40 | live_wsjtx | FT-991A -> Microphone (2- USB Audio CODEC), DIRECT (Voicemeeter/CABLE out of the loop for this arm) | 1.0000 | 97,279 | 61.1 | 0.7 | -3.225 | +0.6484 |
| 2026-09-25 | 40m | 12.0 | 40 | live_wsjtx | FT-991A -> Microphone (2- USB Audio CODEC), DIRECT (Voicemeeter/CABLE out of the loop for this arm) | 1.0000 | 46,917 | 60.9 | 0.6 | -2.638 | +0.6511 |
| 2026-09-30 | 40m | 17.9 | 40 | live_wsjtx | Yaesu FT-991A -> Voicemeeter Out B1 [SUB-FEAS flag ON, 8 workers: NOT poolable with flag-OFF rows] | 1.0000 | 94,307 | 72.8 | 1.1 | -1.546 | +0.6611 |
| 2026-10-04 | 40m | 12.93 | 40 | live_wsjtx | FT-991A -> Stereo Input 1 (USB 2 Audio CODEC) -> Voicemeeter B1 -> OpenWSFZ + WSJT-X [SUB-FEAS flag ON, 8 workers, early decode ON; nhard 40 per config.json (arm_config recorded null): NOT poolable with flag-OFF rows] | 1.0000 | 68,387 | 70.3 | 1.1 | -2.280 | +0.6588 |
| 2026-10-09 | 40m | 15.13 | 24 | live_wsjtx | FT-991A direct USB CODEC (Microphone (2- USB Audio CODEC)), no Voicemeeter | 1.0000 | 62,340 | 66.6 | 0.4 | -3.229 | +0.6508 |
| 2026-10-19 | 40m | 19.412 | 24 | live_wsjtx | FT-991A -> Voicemeeter Strip[0] -> B1 -> both WSJT-X and OpenWSFZ | 1.0000 | 97,480 | 71.9 | 0.8 | -2.347 | +0.6572 |
| 2026-10-22 | 40m | 12.17 | 24 | live_wsjtx | FT-991A -> Voicemeeter Strip[0] -> B1 -> both WSJT-X and OpenWSFZ | 1.0000 | 60,074 | 76.7 | 1.4 | -2.074 | +0.6529 |
| 2026-10-28 | 40m | 16.95 | 24 | live_wsjtx | FT-991A USB CODEC -> Voicemeeter Stereo Input 1 -> B1; WSJT-X and daemon both read B1 (RF4ON era) | 1.0000 | 103,489 | 84.1 | 1.7 | -2.906 | +0.6529 |
| 2026-11-14 | 40m | 11.79 | 24 | live_wsjtx | FT-991A -> USB Audio CODEC direct (no Voicemeeter), XC ON | 1.0000 | 75,673 | 88.2 | 4.6 | -3.175 | +0.6488 |
| 2026-11-18 | 40m | 11.8 | 24 | live_wsjtx | USB Audio CODEC direct (no Voicemeeter); WSJT-X FT991A reads the same device; 40 m 7.074 MHz; LR-FULL fresh night 1 | 1.0000 | 58,660 | 87.6 | 5.0 | -3.429 | +0.6495 |
| 2026-11-19 | 40m | 6.0 | 24 | live_wsjtx | USB Audio CODEC direct (no Voicemeeter); WSJT-X FT991A reads the same device; 40 m 7.074 MHz; LR-FULL fresh night 2 (6 h evening) | 1.0000 | 40,446 | 85.2 | 5.5 | -3.590 | +0.6500 |
| 2026-11-28 | 40m | 10.356 | 24 | live_wsjtx | FT991A, USB Audio CODEC direct (no Voicemeeter), WSJT-X FT991A beside on the same device | 1.0000 | 58,644 | 90.4 | 4.3 | -3.000 | +0.6806 |
| 2026-12-05 | 40m | 12.1 | 24 | live_wsjtx | FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074) | 1.0000 | 87,345 | 91.3 | 7.5 | -3.205 | +0.6799 |
| 2026-12-11 | 40m | 10.1 | 24 | live_wsjtx | FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074) | 1.0000 | 54,351 | 92.8 | 6.5 | -4.562 | +0.6774 |
| 2026-12-12 | 40m | 10.145 | 24 | live_wsjtx | FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074) | 1.0000 | 47,410 | 93.8 | 7.2 | -4.109 | +0.6788 |
| 2026-12-13 | 40m | 9.445 | 24 | live_wsjtx | FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074) | 1.0000 | 28,590 | 94.3 | 8.0 | -2.033 | +0.6794 |
| **2026-12-15 (this run)** | 40m | 9.96 | 24 | live_wsjtx | FT-991A, USB Audio CODEC, shared with WSJT-X FT991A (40 m, 7.074) | 1.0000 | 72,654 | 92.3 | 8.4 | -2.686 | +0.6799 |

**SNR gap moved -0.653 dB** vs. the immediately preceding comparable row (same band, same nhard, live reference). n=13 comparable rows total for this band/nhard combination.

**Reading (QA):** noise. The SNR gap (-2.686 dB) lies inside the range of the last six nights (-2.0 to -4.6 dB), the timing gap (+0.6799 s) is unchanged, the matched share (92.3 % of WSJT-X) is within 2 points of the last three nights (92.8, 93.8, 94.3), and OWS-only (8.4 %) continues the slow rise of recent nights. This build changes no decode path against v1.23, and each night is its own era; no ruling is asked for.

## 5. Overall verdict

- **Data quality: good.** 2,395 of 2,395 WAVs read, 0 errors; ANOVA grid gate G = 1.0000 for both appraisers; 78,697 WSJT-X decodes in 9.96 h.
- **Question and answer:** the new level and hum log agrees with the report scan on level (2,395 / 2,395 within 0.5 dB, max 0.050) and on absolute hum power (within 0.14 dB); the floor reference differs by a median 4.8 dB (live floor lower, 16-bit archive floor in the scan), so "hum over floor" is about 5 dB higher on the screen than in the reports. Decode figures read as usual (matched 92.3 %, OWS-only 8.4 %).
- **Next step:** PR #378 awaits CI and his merge go. Night reads from v1.24 take hum and floor from `noise-levels.csv`. Sky figures are context only (no sky measure tracks the count: Kp against decodes per hour +0.11 over 7 nights).

## 6. PSK Reporter and the sky (context; aggregates only)

**PSK Reporter (our uploads).** The daemon sent 2,932 records in 122 datagrams; PSK Reporter holds 2,931 (held / sent = 1.000). WSJT-X upload is off, so every report is ours. 1,902 distinct senders, 101 DXCC entities, all FT8 in 7.0742 to 7.0770 MHz. 98 to 100 % of each hour's reported senders were also decoded by WSJT-X in that hour (counts of calls), so nothing in the upload is an artefact of our decoder. Reports per hour fell from 364 (hour 21) to 215 (hour 05); median reported SNR -16 to -12 dB. Distance (receiver to sender locator): 6.5 % under 500 km, 31.9 % 500 to 1,500, 27.4 % 1,500 to 3,000, 8.6 % 3,000 to 6,000, 25.7 % over 6,000 km; the hourly median was 1,400 to 1,950 km in the evening and 4,465 to 6,029 km at hours 00 to 01. Excluded from the upload (sums): dedup 64,833, template 5,804, hashed 4,361, ap 1,195, region 76, unparseable 21.

**Sky (tbd-sky, dc1, read only, status `pre`; `sky.csv` beside this report).** Mean Kp 1.88 (max 3.0, highest at hours 21 to 23), mean Hp30 1.58; no X-ray or wind step. WSJT-X decodes per hour were 8.3 to 8.8 k from hour 21 to 03, then 7.5 k, 6.5 k and 5.5 k at hours 04 to 06. Dourbes foF2 fell from 4.5 to 3.3 MHz and Juliusruh from 4.1 to 2.05 MHz (hours 00 to 05); Juliusruh MUF(3000) fell from 12.4 to 6.5 MHz, i.e. below 7.074 MHz late in the night, while Dourbes stayed at 12 to 14 MHz until hour 05. One night, no test: context only (Architect: SN1 and SN2 missed; the sky is never an explanation).

## Files in this directory

- `anova_report.md` / `.html` -- the standalone, script-generated original this section's content matches by construction (recomputed independently, not copied)
- `anova_report_{snr,dt,freq_hz}_{scatter,residual}.png` -- the 6 ANOVA charts, embedded above
- `spectrum_scan.py` / `spectrum_scan_report.py` -- the anomaly-scan scripts
- `spectrum_scan.json` / `findings.json` -- the scan's full results and mechanical verdicts
- `spectrum_scan_level_timeseries.png`, `spectrum_scan_hum_timeseries.png`, `spectrum_scan_spur_histogram.png`, `spectrum_scan_example_spectrum.png`, `spectral_trace.png` -- the spectral charts, embedded above
- `FINAL_REPORT_dossier.html` -- an auto-rendered HTML alternate view of Sections 1-3 (does not carry Section 4/5's QA narrative)
- `owsfz/`, `wsjt-x/` -- gathered decode logs and WAVs
