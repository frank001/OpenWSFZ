"""Assemble the report for the v1.8 (#328) station-settings sweep on sol (QA 2026-12-05), in the 12-03 format."""
import re
import shutil
from pathlib import Path

BASE = Path(r"D:\Projects\claude\OpenWSFZ\qa\rr-study\results")
RUN = BASE / "2026-12-05-ef214bd-LINUX-sol-STATION"
PRIOR = BASE / "2026-12-03-37897ef-LINUX-sol-STATION" / "report.md"

gen_path = RUN / "report.generated.md"
if not gen_path.exists():
    shutil.copy2(RUN / "report.md", gen_path)
gen = gen_path.read_text(encoding="utf-8")

SECTION1 = """## Section 1 — Study hypothesis

**Purpose.** The Captain's go of 2026-12-05 13:51Z: one S1-S8 sweep on `sol` on the #328 build (subtraction of signals only partly inside the window), at his station's decoder settings, to compare with `2026-12-03-37897ef-LINUX-sol-STATION`.

**Predictions (Architect's, scored by him).** PE2: S7 at least 180 of 215. PE3: S3c-E50 at least 28 of 32. No pass/fail gate.

**Result.** S7 188 of 215 (was 127). S3c-E50 32 of 32 (was 0). S8 55 of 60 (was 50). No false positive. Overall verdict MARGINAL, as before (S3 DT %GR&R, 10.6 %). Both predictions' numbers are met.

**Provenance.** `ef214bd5` (VERSION 1.8, shim 20260088), `libft8.so` `379cd1f6…1b85e`, built in WSL Debian (needs GLIBC 2.35). `ef214bd5` differs from the reviewed `f0d5f6bc` only in that library; the Windows replay of #328 ran on the unchanged DLL. Played 2026-12-05 14:06Z to 17:43Z; 10 scenario attempts, none failed; no WSJT-X stall; no orphan. 56 files copied and checked against `sol` by SHA-256.

**Settings (read back from the daemon).** As the 12-03 station run. `partialPassEnabled` = False, set explicitly (the key did not exist then), so the early decode of #327 is not part of this sweep. All 668 `partial:` log lines read `outcome=skipped`.

**Series.** Host `sol`. First sweep with the edge fit: the S3c and S7/S8 trend rows are not comparable with earlier builds. One run of each, so differences are descriptive.

**Host note.** 43 packages were updated on `sol` on 2026-12-04 (among them zlib, glib, expat, zstd, openblas, llvm; not alsa-lib or glibc), with no restart before this sweep.

## Previous station-settings sweep against this one

OpenWSFZ unless stated. Same host, same battery, same decoder settings.

| Measure | 12-03 (v1.6) | 12-05 (v1.8) | WSJT-X (12-03 / 12-05) |
|---|---:|---:|---:|
| Overall verdict | MARGINAL | MARGINAL | |
| S1 %GR&R (%StudyVar) | 4.9 % | 5.1 % | |
| S3 %GR&R (%StudyVar) | 12.8 % | 10.6 % | |
| SNR bias, S1 | +1.25 dB | +1.25 dB | +0.85 / +0.82 dB |
| S5 false positives | 0 | 0 | 0 / 0 |
| **S7 overlap recovery** | **59.07 % (127/215)** | **87.44 % (188/215)** | 95.35 / 97.21 % |
| S7 weak signal of a capture pair | 0 % | 100 % | 100 / 100 % |
| S7 three-signal stack (P2) | 0/15 | 0/15 | 15/15 / 15/15 |
| **S8 band scene** | **83.33 % (50/60)** | **91.67 % (55/60)** | 91.67 / 91.67 % |
| S8 station F | 0/5 | 5/5 | 5/5 / 5/5 |
| **S3c-E50 (2.0 s early)** | **0/32** | **32/32** | 32/32 / 32/32 |
| S6 decodes per WAV | 16.97 | 17.06 | 19.39 / 19.31 |
| S6 positive agreement | 85.0 % | 85.4 % | |
| S6 decode time, median / p95 / max ms | 1829 / 2792 / 3503 | 1834 / 2787 / 3502 | |

**Same signals, not just totals.** S7: 126 decoded in both runs, 26 in neither, 62 only now, 1 only before. S8: the 50 of before plus 5 new, none lost.

**What is still missed in S7 (27 signals):** the three-signal stack P2 (15), the 5 Hz co-channel pair P15 (10) and 2 of P8.

## Edge fits per scenario (daemon log)

`fit_edge` = subtraction fits that used an edge position. `fitNone` was 0 in every scenario.

| Scenario | Cycles | Fits | fit_edge | fitSkipped |
|---|---:|---:|---:|---:|
| S1 | 30 | 30 | 30 | 0 |
| S1b | 12 | 9 | 9 | 0 |
| S2 | 30 | 30 | 30 | 0 |
| S3 | 30 | 30 | 6 | 0 |
| S4 | 15 | 104 | 104 | 0 |
| S5 | 180 | 0 | 0 | 0 |
| S6 (real recordings) | 205 | 3214 | 77 | 31 |
| S7 | 105 | 188 | 174 | 0 |
| S8 | 5 | 55 | 50 | 0 |
| S3c | 12 | 97 | 97 | 0 |

On the synthetic scenarios most fits are edge fits because on this host the played signals start before the window. On real recordings 77 of 3214 are.

"""

s3c = (RUN / "s3c" / "s3c_report.md").read_text(encoding="utf-8").split("\n", 1)[1]
s3c = re.sub(r"(?m)^## ", "### ", s3c)

TIMES = """## Decode time on sol (older hardware)

OpenWSFZ's own whole-decode time per cycle (all rounds), from the daemon log. AMD FX-8350, 8 logical processors.

| Scenario | Cycles | Decodes per cycle, median / max | Elapsed ms, median | p95 | max | over 13 s |
|---|---:|---:|---:|---:|---:|---:|
| S1 | 30 | 1 / 1 | 561 | 615 | 617 | 0 |
| S1b | 12 | 1 / 1 | 565 | 607 | 607 | 0 |
| S2 | 30 | 1 / 1 | 554 | 602 | 614 | 0 |
| S3 | 30 | 1 / 1 | 534 | 564 | 589 | 0 |
| S4 | 15 | 9 / 10 | 1137 | 1639 | 1639 | 0 |
| S5 | 180 | 0 / 0 | 273 | 311 | 348 | 0 |
| **S6 (real recordings)** | 205 | 17 / 45 | **1834** | **2787** | **3502** | 0 |
| S7 | 105 | 2 / 2 | 810 | 900 | 974 | 0 |
| S8 | 5 | 11 / 11 | 1476 | 1565 | 1565 | 0 |
| other | 56 | 0 / 16 | 285 | 1450 | 1619 | 0 |

S1, S2, S4, S7 and S8 cycles take longer than on 12-03 (for example S7 median 810 against 377 ms), which goes with signals there now being decoded and subtracted. On real audio (S6) the time did not change. No cycle was abandoned.

"""

SECTION5 = """## Section 5 — Recommendations

No gate FAILED. One metric is MARGINAL (S3 DT %GR&R).

1. **#328 does on `sol` what the 12-04 diagnostic replay said it would** for S7, S8 and S3c-E50.
2. **Still open, not addressed by #328:** the three-signal stack (0 of 15) and the 5 Hz co-channel pair (0 of 10).
3. **Not covered:** the early decode of #327 (switched off here); the captured-audio scan; the audio-setup sampler (Windows only; its crashes here are expected).
4. **Stale wording in the generated S6 block:** "subtraction deadline ON" and "residual-pass lines" belong to the removed classic decoder.
5. **Cycle audio** (668 WAVs) is kept on `sol` in `rr-run/cycle-audio-v18-station`.

"""

prior = PRIOR.read_text(encoding="utf-8")
sec6 = prior[prior.index("## Section 6"):].rstrip("\n")
note = ("**HK-031:** this section is the table of the 12-03 station-settings sweep carried forward with this run's one row appended and footnotes 33-34 added; "
        "earlier footnotes are copied verbatim. `%GR&R` is AIAG %Contribution, as in the earlier rows. The classic-decoder sweeps run on `sol` since "
        "2026-10-11 are not rows of this table.")
sec6, replaced = re.subn(r"(?m)^\*\*HK-031:\*\* this section is the table of the default-settings sweep.*$", lambda _: note, sec6)
assert replaced == 1, "HK-031 note not found"
row = ("| **2026-12-05** | **`ef214bd5`, LEAN decoder, v1.8 (#328 edge fit), host `sol`, STATION decoder settings**³³ | 0.26% | 0.0% | 1.11% | 0.0% / 0.0% "
       "| 97.21% / 87.44% | 91.67% / 91.67% | 92.05%³⁴ |")
lines = sec6.split("\n")
last = max(i for i, l in enumerate(lines) if l.startswith("| **2026-12-03**"))
lines.insert(last + 1, row)
sec6 = "\n".join(lines) + (
    "\n\n³³ Third lean-decoder sweep on `sol`; settings as the 12-03 station row, `partialPassEnabled` False. First row with the edge fit.\n\n"
    "³⁴ Pooled S7+S8 matched decodes: 243/264 (S7: 188 vs 209 of 215; S8: 55 vs 55 of 60).\n")

head, rest = gen.split("## S1 — reported_snr_db", 1)
report = head + SECTION1 + "## S1 — reported_snr_db" + rest.rstrip("\n") + "\n\n"
report += "## S3c start-time edge guard\n" + s3c.rstrip("\n") + "\n\n" + TIMES + SECTION5 + sec6 + "\n"
(RUN / "report.md").write_text(report, encoding="utf-8")
print("report.md written:", report.count("\n"), "lines")
