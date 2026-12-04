"""Assemble the standalone-run report for the 2026-12-03 sol sweep (QA): the generated report.md plus Section 1, S3c, decode times, Section 5 and Section 6."""
import re
import shutil
from pathlib import Path

BASE = Path(r"D:\Projects\claude\OpenWSFZ\qa\rr-study\results")
RUN = BASE / "2026-12-03-37897ef-LINUX-sol"
PRIOR = BASE / "2026-10-08-0a1ff63" / "report.md"

gen_path = RUN / "report.generated.md"
if not gen_path.exists():
    shutil.copy2(RUN / "report.md", gen_path)
gen = gen_path.read_text(encoding="utf-8")

SECTION1 = """## Section 1 — Study hypothesis

**Purpose.** The Captain asked for an R&R sweep, S1-S8, "using the latest version of the application on sol", hibernating the host afterwards (QA's window, 2026-12-03). This is the **first S1-S8 sweep of the lean decoder** (the classic decoder was removed in v1.3). It is a compliance and range check; no numeric bar was pre-registered. The standard battery ran: S1, S1b, S2, S3, S4, S5, S7, S8, S3c and S6 (standard tier, sequential).

**Questions.** (1) Do the gates hold on the new decoder? (2) Do the synthetic figures stay in the range of the classic-decoder sweeps? (3) How long does the lean decoder take on older hardware (asked by the Captain during the run)?

**What happened.** (1) No gate FAILED; one metric is MARGINAL (S3 DT, 12.1 %StudyVar). S5: no false positive. (2) **No: S7 and S8 fell below the earlier range and S3c-E50 changed** (Section 5); the real-audio S6 figures are above it. (3) Longest decode 2.55 s, none abandoned (see "Decode time on sol").

**Provenance.** `main` `37897ef3` (VERSION 1.6, shim 20260087), self-contained non-AOT `linux-x64` publish on `sol` from a clean checkout; `libft8.so` SHA-256 `c60ddeac…4885`, byte-identical to the committed file. Played 2026-12-03 17:49Z to 21:27Z; no scenario retry, no WSJT-X stall, no orphan. Tooling: the same commit, plus a two-line change to the pre-check (it required `subtractionEnabled`, which went with the classic decoder; committed locally as `70ee81db`, `tooling.patch` in this folder).

**Configuration: the code defaults, NOT the station's settings.** CQ-AP off and cross-cycle prior off (the station runs both on), `kMinScorePass2` 10, `osdCorrThreshold` 0.10 (station: 5 and 0.05). `nhard` 24, automatic threads, effort normal.

**Platform and series.** Host `sol`: AMD FX-8350, Gentoo, onboard codec loopback, `samplerate_best` chain, WSJT-X 2.7.0 built from source. The mixer had reverted after a reboot; it was set again (Master 17/42, Capture 22 = +16.5 dB) and the captured level matched the 2026-10-28 recordings. A smoke S1 before the battery passed. **This opens a new series:** never pool it with a Windows sweep or with the classic-decoder sweeps on `sol`.

"""

s3c = (RUN / "s3c" / "s3c_report.md").read_text(encoding="utf-8")
s3c = s3c.split("\n", 1)[1]
s3c = re.sub(r"(?m)^## ", "### ", s3c)

TIMES = """## Decode time on sol (older hardware)

OpenWSFZ's own whole-decode time per cycle (all rounds), from the daemon log. AMD FX-8350, 8 logical processors. First-round arrival times were not measured by scenario.

| Scenario | Cycles | Decodes per cycle, median / max | Elapsed ms, median | p95 | max | over 13 s | abandoned |
|---|---:|---:|---:|---:|---:|---:|---:|
| S1 | 31 | 1 / 1 | 291 | 327 | 329 | 0 | 0 |
| S1b | 12 | 1 / 1 | 294 | 374 | 374 | 0 | 0 |
| S2 | 31 | 1 / 1 | 295 | 329 | 344 | 0 | 0 |
| S3 | 37 | 1 / 1 | 455 | 509 | 516 | 0 | 0 |
| S4 | 15 | 9 / 10 | 488 | 628 | 628 | 0 | 0 |
| S5 | 188 | 0 / 0 | 244 | 270 | 297 | 0 | 0 |
| **S6 (real recordings)** | 206 | 17 / 43 | **1315** | **2161** | **2551** | 0 | 0 |
| S7 | 110 | 1 / 2 | 362 | 532 | 644 | 0 | 0 |
| S8 | 5 | 10 / 10 | 617 | 716 | 716 | 0 | 0 |

"""

SECTION5 = """## Section 5 — Recommendations

No gate FAILED. One metric is MARGINAL. Three figures left the earlier range; their causes have **not** been tested.

1. **S7 overlap recovery fell: OpenWSFZ 60.00 % (129 of 215).** The classic-decoder sweeps on `sol` read 81.40 to 85.12 %, and the Windows sweeps of 2026-10-02 to 10-08 79.53 to 83.26 %. WSJT-X is unchanged (96.28 %). Weak signal of a capture pair: 0 %. Three-signal stack (P2): 0 of 15. Co-channel family: 34.29 %. **Investigate before this is read as acceptable.** Cheapest first step: replay this run's S7 audio with the lean decoder's settings varied, one at a time (candidate thinning is a guess, not a finding), and with the station's settings.
2. **S8: 83.33 % (50 of 60)** against 86.67 to 91.67 % on earlier `sol` sweeps. Station F (12 Hz from station E) 0 of 5; WSJT-X 5 of 5. The same family as item 1.
3. **S3c-E50 (start 2.0 s early): OpenWSFZ 0 of 32 in 0 of 4 cycles;** WSJT-X 32 of 32. The two Windows batteries read 32 and 23 of 32. The row is DESCRIPTIVE (cycle-clustered) and both S3c gates PASS, but zero of four cycles is worth checking in the same replay.
4. **S3 DT %GR&R 12.1 % (MARGINAL),** against 8.6 to 11.5 % on earlier `sol` sweeps. The report's own note: reproducibility is dominated by a fixed DT offset between the two programs, not by run-to-run noise.
5. **S6 real recordings improved:** 16.70 decodes per WAV against WSJT-X 19.30 (classic sweeps on `sol`: 13.53 to 16.07); positive agreement 84.7 % (about 70 to 82 % before). S6 is replayed audio, one sweep.
6. **Not covered:** the station's own decoder settings; issue #327's early decode (not merged); the captured-audio scan (not run for `sol`); the audio-setup sampler (Windows only; its 21 crashes here are expected).
7. **Stale wording in the generated S6 block:** "subtraction deadline ON" and "residual-pass lines" belong to the classic decoder; the abandonment field reads UNKNOWN because the lean decoder writes no such lines. The decode-time table above shows no abandoned cycle. Tooling to tidy.

"""

prior = PRIOR.read_text(encoding="utf-8")
sec6 = prior[prior.index("## Section 6"):].rstrip("\n")
sec6 = sec6.replace(
    sec6[sec6.index("**HK-031"):sec6.index("**S4/κ")],
    "**HK-031:** this section is the table of `2026-10-08-0a1ff63` carried forward with this run's one row appended and footnotes 29-30 added; "
    "footnotes 1-28 are copied verbatim. `%GR&R` is AIAG %Contribution, as in the earlier rows. The classic-decoder sweeps run on `sol` since "
    "2026-10-11 are not rows of this table. S7/S8 are the \"all\"/overall decode-recovery percentages. The final column is OpenWSFZ's pooled S7+S8 "
    "matched-decode count as a percentage of WSJT-X's own.\n\n")
row = ("| **2026-12-03** | **`main@37897ef3`, LEAN decoder, v1.6 (shim 20260087), host `sol` (Linux)**²⁹ | 0.22% | 0.0% | 1.46% | 0.0% / 0.0% "
       "| 96.28% / 60.00% | 91.67% / 83.33% | 68.32%³⁰ |")
lines = sec6.split("\n")
last = max(i for i, l in enumerate(lines) if l.startswith("| **2026-10-08**"))
lines.insert(last + 1, row)
sec6 = "\n".join(lines) + (
    "\n\n²⁹ First lean-decoder sweep, on a different host, OS, audio chain and WSJT-X build from the Windows rows, at the code-default decoder "
    "settings. Not pooled with, and not directly comparable with, any row above.\n\n"
    "³⁰ Pooled S7+S8 matched decodes: 179/262 (S7: 129 vs 207 of 215; S8: 50 vs 55 of 60).\n")

head, rest = gen.split("## S1 — reported_snr_db", 1)
report = head + SECTION1 + "## S1 — reported_snr_db" + rest.rstrip("\n") + "\n\n"
report += "## S3c start-time edge guard\n" + s3c.rstrip("\n") + "\n\n" + TIMES + SECTION5 + sec6 + "\n"
(RUN / "report.md").write_text(report, encoding="utf-8")
print("report.md written:", report.count("\n"), "lines")
