# QA code review: NOISE-HUM (#375, FR-187/188, v1.24)

**Date:** 2026-12-15 16:00Z (`date -u`). **Reviewer:** QA.

Reviewed-commit: 3f60c74e495e5593ae8e1b0d8265d2fd71dc9eaa

Verdict: APPROVED

Read the whole diff `dd4f2c02..3f60c74e` (29 files; `src/` and `web/` only, `git diff --stat -- native/` empty, no shim change, no decode, gate, publication or feed edit).

## Checks

- **V-SCAN: PASS, 200 / 200.** 200 WAVs spread evenly over night `20261213_2133` (`owsfz/wav`, 2,271 files; every one 180,000 samples; hum over floor ranged -5.8 to +44.3 dB, so the hum jump is in the sample). Reference = `spectrum_scan.py` `analyse_file`; candidate = `NoiseMeasurement.MeasureInt16Scale(short[])` at `3f60c74e`. `level_dbfs`, `floor_db`, `hum50_db` and `hum100_db` all within 0.5 dB on 200 / 200; **worst difference over the four and `ft8_band_db` is 0.073 dB**. Filter line: `dotnet test tests/OpenWSFZ.Daemon.Tests --filter "FullyQualifiedName~VScanScratch"`, `Passed: 1`, in a throwaway test (uncommitted) in `D:\Projects\claude\_qa-scratch\noise-hum\tree`, inputs `vscan_ref.json` beside it. Managed code only: no binary pin applies. NH1 (predicted 0.75): passed on the first build.
- **Definition:** a line-by-line port of the script. Scale x 32768; level from the raw rms; DC removed over the N real samples; Hann with denominator N-1; padding after windowing; bin = k * fs / 262144; band mean over `lo <= f < hi`, then `+ 1e-9` inside the log (the script's order). The OpenSpec design D1 and the Architect's spec §2 wrote `hi + 1e-9` on the band edge; the script does not, and the Developer followed the script. Correct.
- **Off the decode path:** hook after the dial discard (`DecodePump.cs`), outside the decode gate; one slot claimed by compare-exchange, the window copied, work on the thread pool; a busy slot counts a skip and logs at debug; a throw is one warning. Parked-measurement test compares decode rows, ALL.TXT and every channel's batches with a run without it.
- **`tx`:** `PttKeyTracker` latches the last key-down and key-up instants; `WasKeyedBetween(cycleStart, cycleStart + 15 s)` tests overlap, with the 30 s `MaxKeyedAge` for a key-down never followed by a key-up. Enough for the spec (§2 asks for "at any point in the window"). Only the latest transmission is kept; this is wrong only if two transmissions fall in one query interval, which FT8's cycle spacing does not allow.
- **Alert:** constants named with the §3 reasoning in the comment; baseline = median of the 120 before the last 4; 124 to arm; `tx` rows skipped; a dial change (also on a `tx` row) resets. Tests cover each §7.3 case.
- **File and setting:** header once, CRLF, ASCII, `F1`, `-0.0` as `0.0`, shared dial format; one warning on I/O failure; `noiseLog` default true and absent reads true; no file when off or when `decodeLog.enabled` is false; a format check on every written row. Not routed through `AllTxtWriter`, so silent cycles get rows.
- **Delivery and page:** `noise` event and `GET /api/v1/noise/history` (240, oldest first), both types registered in `AppJsonContext`; the page reads the history on every connect and reconnect; the alert is the daemon's flag, the page computes none; colour is a palette token (`--color-warning`) plus the triangle mark; no data or a reading older than 60 s shows dashes; trend lines hidden by CSS on a narrow screen.
- **Numbers only:** no string field other than the stamp anywhere in the row, the event or the file.

## Deviations from the task text, all accepted

1. No Settings-page change (D7): the config POST is an overlay at every depth and `pathLog` has no control; `NoiseHumApiTests` posts the page's own `decodeLog` payload and checks an explicit `false` survives.
2. A `tx` row repeats the previous alert state and baseline (still resets on a dial change).
3. Stale after 60 s from the row's stamp (dashes), the "capture down" case.
4. Phone layout in CSS, `phoneLayout.js` untouched.

## Notes (none blocks)

- No browser or screenshot check was done by anyone; the first sight of the read-out is the Captain's, on a live page. The Architect's §8 night read covers the numbers.
- The full suite is the Developer's report (every assembly printed, Daemon 1381, Web 588, Config 229, Ft8 882, 0 failed; `web/js` 304/304). `pre_merge_check` is not yet run: once per PR, from a clean checkout, before any push (HK-006).
