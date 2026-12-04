"""Assemble the report for the station-settings sweep on sol (QA 2026-12-04): the generated report.md plus Section 1, the side-by-side column, S3c, decode times, Section 5 and Section 6."""
import re
import shutil
from pathlib import Path

BASE = Path(r"D:\Projects\claude\OpenWSFZ\qa\rr-study\results")
RUN = BASE / "2026-12-03-37897ef-LINUX-sol-STATION"
PRIOR = BASE / "2026-12-03-37897ef-LINUX-sol" / "report.md"

gen_path = RUN / "report.generated.md"
if not gen_path.exists():
    shutil.copy2(RUN / "report.md", gen_path)
gen = gen_path.read_text(encoding="utf-8")

SECTION1 = """## Section 1 — Study hypothesis

**Purpose.** The Captain's go of 2026-12-03 21:51Z (sent by the Architect): repeat the S1-S8 sweep on `sol` **at his station's decoder settings**, same build and same battery, because the first lean sweep ran at the code defaults and S7, S8 and S3c-E50 fell. No numeric bar was pre-registered.

**Question.** Do the station settings recover S7 overlap recovery, S8 station F and S3c-E50?

**Answer. No.** S7 59.07 % (default 60.00 %), S8 83.33 % with station F 0 of 5 (same), S3c-E50 0 of 32 (same). Overall verdict MARGINAL, as before (S3 DT %GR&R). No false positive.

**Provenance.** `main` `37897ef3` (VERSION 1.6, shim 20260087), `libft8.so` `c60ddeac…4885`, the same publish as the default sweep. Played 2026-12-03 21:52Z to 2026-12-04 01:30Z; 10 scenario attempts, none failed; no WSJT-X stall; no orphan. 56 files copied and checked against `sol` by SHA-256.

**Settings that differ from the default sweep (read back from the daemon):** `kMinScorePass2` 5 (default 10), `osdCorrThreshold` 0.05 (0.10), `cqApEnabled` true (false), `crossCyclePrior` true (false), `coherentFallbackResidualCandidates` true (false). All other decoder keys equal.

**Series.** Host `sol`, same series as the default sweep. One run of each: differences between the two columns are descriptive, and the cause of the drops is **not** established by this sweep.

## Default settings against station settings

OpenWSFZ unless stated. Same build, same host, same battery, one run each.

| Measure | Default settings | Station settings | WSJT-X (default / station run) |
|---|---:|---:|---:|
| Overall verdict | MARGINAL | MARGINAL | |
| S1 %GR&R (%StudyVar) | 4.7 % | 4.9 % | |
| S3 %GR&R (%StudyVar) | 12.1 % | 12.8 % | |
| SNR bias, S1 | +1.18 dB | +1.25 dB | +0.82 / +0.85 dB |
| S5 false positives | 0 | 0 | 0 / 0 |
| **S7 overlap recovery** | **60.00 % (129/215)** | **59.07 % (127/215)** | 96.28 / 95.35 % |
| S7 weak signal of a capture pair | 0 % | 0 % | 100 / 100 % |
| S7 three-signal stack (P2) | 0/15 | 0/15 | 15/15 / 15/15 |
| **S8 band scene** | **83.33 % (50/60)** | **83.33 % (50/60)** | 91.67 / 91.67 % |
| S8 station F | 0/5 | 0/5 | 5/5 / 5/5 |
| **S3c-E50 (2.0 s early)** | **0/32** | **0/32** | 32/32 / 32/32 |
| S6 decodes per WAV | 16.70 | 16.97 | 19.30 / 19.39 |
| S6 positive agreement | 84.7 % | 85.0 % | |
| S6 decode time, median / p95 / max ms | 1315 / 2161 / 2551 | 1829 / 2792 / 3503 | |

**Same signals, not just the same totals.** S7: 120 signals decoded in both runs, 79 in neither, 9 only at default, 7 only at station. S8: the same 50 of 60 in both runs.

"""

s3c = (RUN / "s3c" / "s3c_report.md").read_text(encoding="utf-8").split("\n", 1)[1]
s3c = re.sub(r"(?m)^## ", "### ", s3c)

TIMES = """## Decode time on sol (older hardware)

OpenWSFZ's own whole-decode time per cycle (all rounds), from the daemon log. AMD FX-8350, 8 logical processors. S3c cycles are inside "other".

| Scenario | Cycles | Decodes per cycle, median / max | Elapsed ms, median | p95 | max | over 13 s |
|---|---:|---:|---:|---:|---:|---:|
| S1 | 30 | 1 / 1 | 307 | 331 | 340 | 0 |
| S1b | 12 | 1 / 1 | 295 | 375 | 375 | 0 |
| S2 | 30 | 1 / 1 | 305 | 338 | 341 | 0 |
| S3 | 30 | 1 / 1 | 517 | 564 | 574 | 0 |
| S4 | 15 | 9 / 10 | 496 | 657 | 657 | 0 |
| S5 | 180 | 0 / 0 | 250 | 290 | 304 | 0 |
| **S6 (real recordings)** | 205 | 17 / 45 | **1829** | **2792** | **3503** | 0 |
| S7 | 105 | 1 / 2 | 377 | 597 | 667 | 0 |
| S8 | 5 | 10 / 10 | 678 | 939 | 939 | 0 |
| other | 55 | 0 / 8 | 260 | 559 | 761 | 0 |

Abandoned cycles: 0; native errors: 0 (whole log).

"""

SECTION5 = """## Section 5 — Recommendations

No gate FAILED. One metric is MARGINAL.

1. **The station settings do not recover the S7, S8 or S3c-E50 losses.** They are therefore not explained by the code-default settings. The cause is still untested.
2. **Cause found by the diagnostic replay (2026-12-04; see `s7-diagnostic-replay.md` in this folder):** the decoder cannot subtract a signal that starts before the first sample of its window, and on this host every S7 and S8 signal does. The same audio delayed 0.5 s reads S7 190/215 (129 as recorded), S8 55/60, S3c-E50 32/32 (a second limit: the candidate search starts at -1.6 s). On the station's own logs about 1 % of decodes start before the window. Fix: Architect's spec, Developer's build.
3. **S6 and decode time:** the station settings read 16.97 against 16.70 decodes per WAV and cost about 0.5 s more at the median on real audio on this host. One run each; no cycle abandoned, longest 3.5 s.
4. **Not covered:** issue #327's early decode (not merged); the captured-audio scan (not run for `sol`); the audio-setup sampler (Windows only; its crashes here are expected).
5. **Stale wording in the generated S6 block:** "subtraction deadline ON" and "residual-pass lines" belong to the removed classic decoder.

"""

prior = PRIOR.read_text(encoding="utf-8")
sec6 = prior[prior.index("## Section 6"):].rstrip("\n")
start, end = sec6.index("**HK-031"), sec6.index("**S4/κ")
sec6 = sec6.replace(
    sec6[start:end],
    "**HK-031:** this section is the table of the default-settings sweep (`2026-12-03-37897ef-LINUX-sol`) carried forward with this run's one row appended and footnotes 31-32 added; "
    "footnotes 1-30 are copied verbatim. `%GR&R` is AIAG %Contribution, as in the earlier rows. The classic-decoder sweeps run on `sol` since "
    "2026-10-11 are not rows of this table. S7/S8 are the \"all\"/overall decode-recovery percentages. The final column is OpenWSFZ's pooled S7+S8 "
    "matched-decode count as a percentage of WSJT-X's own.\n\n")
row = ("| **2026-12-03** | **`main@37897ef3`, LEAN decoder, v1.6, host `sol`, STATION decoder settings**³¹ | 0.24% | 0.0% | 1.63% | 0.0% / 0.0% "
       "| 95.35% / 59.07% | 91.67% / 83.33% | 68.08%³² |")
lines = sec6.split("\n")
last = max(i for i, l in enumerate(lines) if l.startswith("| **2026-12-03**"))
lines.insert(last + 1, row)
sec6 = "\n".join(lines) + (
    "\n\n³¹ Second lean-decoder sweep on `sol`, identical to the 2026-12-03 default row except the five decoder keys listed in Section 1.\n\n"
    "³² Pooled S7+S8 matched decodes: 177/260 (S7: 127 vs 205 of 215; S8: 50 vs 55 of 60).\n")

head, rest = gen.split("## S1 — reported_snr_db", 1)
report = head + SECTION1 + "## S1 — reported_snr_db" + rest.rstrip("\n") + "\n\n"
report += "## S3c start-time edge guard\n" + s3c.rstrip("\n") + "\n\n" + TIMES + SECTION5 + sec6 + "\n"
(RUN / "report.md").write_text(report, encoding="utf-8")
print("report.md written:", report.count("\n"), "lines")
