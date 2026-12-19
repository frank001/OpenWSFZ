# Architect to QA: NOISE-HUM build. The app shows the capture level and mains hum per cycle, keeps them in a file of their own, and colours the hum read-out on a sudden rise (#375)

**Stamped:** 2026-12-15 15:21Z (`date -u` 15:21:01Z, when drafting began). **To: QA**, who writes the Developer task (HK-015). cc Captain.
- 🔴 **`src/` + `web/` change: a separate Developer session (HK-011).** No `native/` change, no shim bump. `pre_merge_check` before any push (HK-006).
- Branch `arch/noise-hum` (docs only).
- GitHub issue **#375** ("Show local noise and mains hum in the application").

**The Product Owner, 2026-12-15**, on the Architect's four recommendations (status-bar read-out with a one-hour trend; colour-only warning; history to a CSV now; numbers identical to the night report's): *"go with your recommendations. spec it for qa"*.

🟢 **Minimal-test rule:** unit tests + QA's code review + one mechanical equivalence check (§7). **No replay.** The first live night is the check (§8).

**No decode changes.** Nothing in the decode, gate, publication or feed paths changes. Instrumentation and UI only, so the programme dossier §11 is not touched.

## 0. Why

In digital mode nobody listens to the radio. On night `20261213_2133` the 95–125 Hz hum band rose by about +13 to +20 dB around 04:20Z, and nobody knew until the morning report (board, 2026-12-14: the night read and the hum-correlation entry). The numbers already exist, but only after the run, in `qa/endurance/spectrum_scan.py`. This build computes **the same numbers live**, once per cycle.

## 1. What exists today (why this is small)

- **The definitions:** `qa/endurance/spectrum_scan.py:45-49, 68-122` (`analyse_file`, `band_power_db`). These are the numbers the night reports quote. **This build copies them exactly; it does not invent new ones.**
- **The full 15 s window** reaches `DecodePump` (`src/OpenWSFZ.Daemon/DecodePump.cs:113`, `(float[] Pcm, DateTime CycleStart, double? DialFrequency)`). That is the audio the decoder sees, and the same audio the cycle-audio archive writes as the WAVs `spectrum_scan.py` reads.
- **The live waterfall analyser** (`src/OpenWSFZ.Ft8/Dsp/SpectrumAnalyser.cs`, 2048-point, 0–2994 Hz) is **not** used. It cannot see the 5000–5900 Hz floor band, so its numbers would not match the report's.
- **The status bar** is `web/index.html:13` (`<header id="status-bar">`). The audio activity dot (`#audio-indicator`, FR-020) sits there already.
- **Model for the file:** `decode-paths.csv` (PATH-LOG, FR-183, `src/OpenWSFZ.Daemon/DecodePathLogWriter.cs`): a CSV beside ALL.TXT, header once, appended, never rotated, a single warning on I/O failure.
- **PTT state:** `IsKeyed` (`src/OpenWSFZ.Abstractions/RigControl.cs:295`).

## 2. The measurement (exactly `spectrum_scan.py analyse_file`)

One measurement per **full** window. Partial-pass windows (FR-131) are not measured.

- **Scale:** the window's float samples × 32768. Those are the int16 values the archived WAV holds, so absolute band powers come out in the same units as the report's.
- **`level_dbfs`** = `20·log10(rms / 32768)` over the raw samples (no window, DC included, as `analyse_file`). If rms is 0: `-999.0`, as in the script.
- **Spectrum:** subtract the mean (DC), apply a **Hann window over the whole window length** (`np.hanning(N)`: `0.5 − 0.5·cos(2πn/(N−1))`), real FFT, power = re² + im². Bin frequency `k·fs/N`, `fs` = 12 000.
  - **FFT length:** the script uses the exact window length (180 000 samples). The Developer may use that, or zero-pad to the next power of two if the shared `FftCompute` is radix-2 only, **provided §7 passes**. Zero-padding changes only the bin spacing.
- **Band power** = `10·log10(mean power over bins with lo ≤ f < hi, + 1e-9)`: the 1e-9 is added inside the log, to the mean, not to the band edge, as in `band_power_db` (`spectrum_scan.py:68-72`). *(Corrected 2026-12-15 16:10Z after QA's review; the first wording read as `hi + 1e-9`. The Developer followed the script, which is right.)*

| column | band (Hz) | source |
|---|---|---|
| `floor_db` | 5000–5900 | `NOISE_FLOOR_HZ` |
| `ft8_band_db` | 200–2900 | `FT8_BAND` |
| `hum50_db` | `hum1_db − floor_db`, hum band 45–65 | `HUM_FUND` |
| `hum100_db` | `hum2_db − floor_db`, hum band 95–125 | `HUM_H2` |

- **`hum_db`** (what the screen shows) = the larger of `hum50_db` and `hum100_db`.
- 🔴 **Not on the capture thread and not on the decode path.** The measurement runs after the window has been handed to the decoder, on its own task. A measurement that is still running when the next window arrives makes that next window **skip** its measurement (counted, one debug line). It must never delay or alter a decode. The cost is one FFT per 15 s, a few ms.
- **Cycles where we transmitted:** if PTT was keyed at any point in the window, the row is still written with `tx = 1`. Such a row is **excluded** from the alert rule and its baseline (§3), because our own transmission changes the capture. The Developer reports how the "keyed during the window" fact is obtained. If only "keyed at window end" is cheaply available, QA rules on whether it is enough.

## 3. The hum alert (computed on the server, one definition)

- **Baseline** = the median `hum_db` of the **120** non-`tx` measured cycles (30 min) **before** the last 4 non-`tx` cycles.
- **Alert on** when each of the **last 4** non-`tx` cycles has `hum_db ≥ baseline + 10.0` dB. It is **off** otherwise, so it clears by itself once 4 cycles in a row fail the test.
- **No alert is possible** until 124 non-`tx` cycles have been measured since the daemon started or the dial frequency last changed (the baseline is reset on a band change). The read-out then shows no colour.
- **Where the numbers come from (HK-038):**
  - **10 dB:** on file, ordinary nights ran hum 5–23 dB over the floor. The hum night ran 17–33 dB, with a jump of about +13 dB (QA's night read) to +20 dB (Architect's night read) around 04:20Z (board, 2026-12-14). So 10 dB catches that jump and sits above ordinary drift within a night. **This is a design choice, not a tuned value.** No night on file has been replayed through this rule; §8 reads it on the first live night.
  - **4 cycles (1 min):** this keeps a single loud cycle from triggering an alert.
  - **120 cycles (30 min):** long enough for the median to ignore a few minutes of change, short enough to follow an evening's slow drift.
- These three are constants in code, named, with this paragraph's reasoning in a comment. **They are not settings.**
- **Level gets no alert** (the Captain's choice: colour on hum only). The level has its trend line and the existing audio dot.

## 4. The screen

- **Placement:** in `#status-bar`, directly after `#audio-indicator`. A compact read-out: `Level −46 dBFS · Hum +18 dB` (whole dB), each value followed by a **small trend line of the last 60 minutes** (240 cycles; about 60 × 16 px, palette tokens, no new colour literals).
- **Tooltip** (the `title` attribute, as its neighbours do): the cycle's UTC time, `level_dbfs`, `hum50_db`, `hum100_db`, `floor_db`, `ft8_band_db`, and the baseline when it exists.
- **Alert colour:** while the alert is on, the Hum value takes a **warning colour from the palette** and a text mark (`Hum +31 dB ▲`). It never relies on colour alone (as FR-083's "never colour alone"). No sound, no pop-up, no toast.
- **No data:** before the first measurement, or while capture is down, show `Level — · Hum —`.
- **Delivery:**
  - **A WebSocket event `noise`** once per measured cycle, carrying the row of §5 (all of it; it is all numbers) plus `alert` and `baseline`.
  - **On connect or page reload**, the page gets the in-memory history of the last 240 cycles (a REST GET, e.g. `/api/v1/noise/history`, or the hub's connect snapshot: the Developer picks; QA checks that a reload shows the trend at once).
  - **The history lives in the daemon's memory**, so it does not depend on the CSV setting.
- **Phone layout** (`web/js/phoneLayout.js`): the read-out may drop its trend lines on a narrow screen. It keeps the two numbers and the alert mark.

## 5. The file `noise-levels.csv`

- **Name and place:** `noise-levels.csv` in the **same folder as the configured ALL.TXT** (`decodeLog.path`). Appended to and never rotated. ASCII, CRLF. Header written when the file is created or empty, never again. This follows `DecodePathLogWriter` in every respect.
- **One row per measured cycle** (§2), `tx` rows included.

| column | content | example |
|---|---|---|
| `utc` | cycle stamp exactly as ALL.TXT writes it (`yyMMdd_HHmmss`) | `261215_201500` |
| `dial_mhz` | dial frequency of the window, `F3`, as ALL.TXT; empty if unknown | `7.074` |
| `level_dbfs` | §2, `F1` | `-46.3` |
| `floor_db` | §2, `F1` (report units, not dBFS) | `12.4` |
| `ft8_band_db` | §2, `F1` (report units) | `41.0` |
| `hum50_db` | §2, `F1` | `9.8` |
| `hum100_db` | §2, `F1` | `18.2` |
| `tx` | `1` if PTT was keyed in the window, else `0` | `0` |
| `alert` | `1` while the §3 alert is on, else `0` | `0` |

- 🔒 **NFR-021:** the file holds numbers only: no message text, no callsign, no grid. It can be copied into artefacts and quoted without redaction. QA's NFR-021 scan still applies to anything committed.
- **Setting:** `decodeLog.noiseLog`, bool, **default true**. An absent key reads true. False: no file opened or written (the screen still works). With `decodeLog.enabled` false, no file either: it follows ALL.TXT, as `pathLog` does. It is wired like `pathLog` (`DecodeLogConfig.cs`), and it shows on the settings page beside `pathLog` if that is shown there. A save that does not send it leaves it as it was (FR-074).
- **Failure:** an I/O error logs one warning and changes nothing else.
- **Later (not this build):** the endurance report may read this file instead of rescanning WAVs (QA's call). The sky-conditions comparison (DevOps' board) can join on `utc`.

## 6. Requirements and version

- **FR-187** (live level and hum read-out with the hum alert) and **FR-188** (`noise-levels.csv`) are proposed; QA confirms they are the next free numbers. `REQUIREMENTS.md` rows are written by the Developer in the same PR, in the house style.
- **App v1.24.** No shim or `FTZ_PARAMS_VERSION` change.
- OpenSpec change name proposed: `noise-hum`.

## 7. Tests

**Unit tests (the Developer; no ASan/UBSan/fuzz locally):**
1. **Known tones:** a synthetic window with a 100 Hz sine at a known amplitude plus white noise gives `hum100_db` within 0.5 dB of the value the formula predicts. A 50 Hz sine moves `hum50_db`. A tone at 1000 Hz moves neither.
2. **Level:** a full-scale-referenced sine of amplitude A gives `level_dbfs = 20·log10(A/√2)` within 0.05 dB. Silence gives `-999.0`.
3. **Alert rule** on constructed `hum_db` series:
   - flat → never on;
   - a +10.0 dB step held 4 cycles → on at the 4th, not the 3rd;
   - +9.9 dB → never on;
   - a step held 3 cycles then back → never on;
   - `tx` cycles inside the step are skipped and do not count;
   - fewer than 124 cycles → never on;
   - a dial change resets the baseline.
4. **Off the decode path:** with the measurement made artificially slow, decode rows, ALL.TXT bytes and every channel's batches are identical to a run with it disabled, on the existing fixtures, and the skip counter rises.
5. **File:** header once, columns in §5 order, CRLF, `F1` formatting; setting off → no file; `decodeLog.enabled` false → no file; I/O failure → one warning, decode unaffected.
6. **No text:** no field of any row can hold anything but numbers, the stamp and `0`/`1` (a format check on every written row).
7. **Web** (`web/js/*.test.js`, as the other modules): read-out formatting (whole dB, sign, `—`), alert mark present iff `alert`, history of 240 kept and trimmed, trend scaling.
8. **Config:** `noiseLog` defaults true, round-trips, survives a partial save.

**QA review check (one, mechanical): V-SCAN.**
- Take **200 WAVs** from one archived night (`spectrum_scan.py`'s input). Feed each WAV's samples to the C# measurement (a test hook, the int16 values ÷ 32768 as floats) and to `analyse_file`.
- **All four of `level_dbfs`, `hum50_db`, `hum100_db` and `floor_db` agree within 0.5 dB on 200 / 200.**
- **Where 0.5 dB comes from:** it is half the screen's 1 dB display step and a twentieth of the 10 dB alert step. It allows for float-versus-double arithmetic and zero-padding (§2), and for nothing else. **It is a design tolerance, not a measured one;** no comparison exists on file to set it from.
- A failure means the definitions differ. The fix is to the C# side, never to the tolerance.

## 8. First live night on v1.24 (QA's night read, no extra run)

1. `noise-levels.csv` exists beside ALL.TXT. Its row count equals the number of full windows (each ALL.TXT cycle stamp has a row; cycles with no decodes have rows too).
2. **Live against report:** on the night's archived WAVs, `spectrum_scan.py`'s per-file `hum2_over_floor_db` and `dbfs` against the CSV's `hum100_db` and `level_dbfs` on matching stamps, all within 0.5 dB. If the archive's WAV boundaries differ from the decode window (they should not), report the share within 0.5 dB and the Architect reads it.
   - **Ruling note (Architect, 2026-12-16, night 20261215_2102):** compare hum on absolute power, `hum + floor_db`, not hum over the floor. The archived WAV is 16-bit, so its floor sits near 37.5 dB while the live floor goes lower, and hum over the floor then differs by about 5 dB on identical samples. Level, FT8 band and absolute hum agreed within 0.14 dB.
3. The count of `alert = 1` rows, and their times. On an ordinary night: expected zero or a handful. Any alert gets one line saying what the spectrum did then.
4. Decode figures as the usual Section 4. Nothing should move; this build touches no decode.

## 9. Predictions (scored at the §8 read)

| # | Prediction | P | class |
|---|---|---:|:---:|
| NH1 | V-SCAN passes 200 / 200 on the first build | 0.75 | C |
| NH2 | first live night: no alert episode, or at most one | 0.70 | C |
| NH3 | the §8 item 2 live check passes on every row | 0.80 | C |

NH1 is below 0.9 because the Hann definition (`N−1` denominator) and the DC removal are easy to get slightly wrong on the first try. NH2: the 12-13 night had one real jump, and the other nights on file had none of that size.
