## Context

The spec (§2 to §5) fixes the measurement, the alert, the screen and the file. These are the places where the code as it stands will mislead. (Line numbers at `origin/main` `469c0c79`.)

## Decisions

**D1. The definition is `analyse_file`, not a new one.** Read `qa/endurance/spectrum_scan.py:45-49, 68-122` first and port it line by line: scale x 32768; `level_dbfs` from the raw rms (DC included); subtract the mean; Hann `0.5 - 0.5*cos(2*pi*n/(N-1))` (denominator **N-1**) over the whole window; power = re^2 + im^2; band mean over `lo <= f < hi + 1e-9`. Hum columns are band minus floor. Spec §9 says the Hann denominator and the DC removal are the likely first-build errors (NH1).

**D2. FFT length.** `FftCompute.Fft` (`src/OpenWSFZ.Ft8/Dsp/FftCompute.cs`) is radix-2, `float[]`, power-of-two only; the window is 180000 samples. Either port an exact-length transform, or zero-pad to 262144. If padding: mean and Hann use the **180000** samples, pad **after** windowing, and the bin frequency is `k*fs/262144` (not `k*fs/180000`). Accumulate band sums in `double`. V-SCAN (0.5 dB, 200/200) decides, and the tolerance is not moved.

**D3. Off the decode path, and the array may not be ours.** The hook sits in `DecodePump.RunAsync` (`src/OpenWSFZ.Daemon/DecodePump.cs:116`), **after** the dial-frequency discard check (`:130-140`, a discarded window is not measured, so the CSV has a row for every ALL.TXT cycle that can have one) and must not run inside the `DecodeGate` section's critical path or add an `await` the decode waits on. One measurement in flight at a time; a window that arrives while one runs is **skipped** and counted (one debug line, no warning). Check whether anything mutates `pcmWindow` in place (decoder, subtraction, archive) before reading it from another task; if anything can, take a copy (720 kB, cheap). A measurement that throws is one warning and nothing else.

**D4. `tx` needs "keyed at any point in the window", not "keyed now".** `IsKeyed` (`src/OpenWSFZ.Abstractions/RigControl.cs:295`, tracked in `src/OpenWSFZ.Daemon/Cat/RigState.cs:80`, wrapped by `RigPttGuard.cs:48`) is the instantaneous state. A transmission that ended mid-window reads `false` at the window's end. Latch it: record the last key-down and key-up instants and test them against `[cycleStart, window end]`, or equivalent. Report which you chose (spec §2). If only "keyed at window end" is truly available, stop and tell QA before building on it.

**D5. The alert lives on the server, in one class, and is a pure function of its series.** The browser draws what the `noise` event says (`alert`, `baseline`); it computes no alert. Constants are named in code with the spec §3 reasoning in a comment: `10.0` dB, `4` cycles, `120` cycles, `124` to arm. `tx` rows are skipped (not counted, not in the baseline). A dial-frequency change (compare against the previous measured window's dial) clears the series and the baseline. The `alert` column of a row is the state **after** that row.

**D6. History is memory, not the CSV.** The last 240 rows are kept in the daemon so the screen works with `noiseLog` false and with `decodeLog.enabled` false. A reload gets them at once. The event and the history use the same row type; both go through `AppJsonContext` (source-generated JSON, AOT: a type not registered there fails at runtime, not at build).

**D7. A settings save must not undo an explicit false** (the same trap as PATH-LOG D4). `web/js/settings.js` posts `decodeLog` with a fixed set of keys (`:453`) and `ConfigOverlay` replaces the section whole, so an absent `noiseLog` reads true again. Carry the loaded value through the page, beside `pathLog`, or merge server-side. Show a control only if `pathLog` has one (spec §5).

**D8. The writer follows `DecodePathLogWriter` in every respect** (`src/OpenWSFZ.Daemon/DecodePathLogWriter.cs`): folder of the configured ALL.TXT, header only to a new or empty file, CRLF, ASCII, append, never rotated, one warning on I/O failure. It is **not** called from `AllTxtWriter`: ALL.TXT has no row for a silent cycle and this file must. `decodeLog.enabled` false means no file, as for `pathLog`. Format with `CultureInfo.InvariantCulture`; `-0.0` is written as `0.0`.

**D9. Numbers only.** Every field is a stamp, a number or `0`/`1`. A format check runs on every written row in the tests. Nothing derived from message text is anywhere near this feature, so there is no excuse for a string field.

**D10. The page.** Read-out after `#audio-indicator` in `web/index.html:13` (`#status-bar`). Palette tokens only, no new colour literals; the alert is colour **and** a text mark. Before data or with capture down: `Level — · Hum —`. The phone layout (`web/js/phoneLayout.js`) may drop the trend lines. Tooltip via `title`, as the neighbours do.
