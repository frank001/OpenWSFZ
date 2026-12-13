# Live run contents — 2026-12-12 (session 23:51:18 → 10:00:00 UTC)

Gathered automatically by `tools/gather_live_run_artefacts.py` (HK-016). Not committed to VCS (git-ignored, `artefacts/` — NFR-021/GDPR: these files contain real third-party callsigns).

**TODO (QA/Developer to fill in before closing out the run):** link the analysis this run supports and fill in the "Headline result" section below.

## Contents

- `owsfz/ALL.TXT` — OpenWSFZ's decoded-message log, filtered to the session window (51077 lines).
- `owsfz/` daemon log file(s): (none found in window).
- `owsfz/wav/` — 2439 WAV file(s) from the cycle-audio-archive feature (0 is normal if the feature was off this session — the folder is kept for future use regardless).
- `wsjt-x/ALL.TXT` — WSJT-X's decoded-message log, filtered to the session window
  (50524 lines).
- `wsjt-x/wav/` — 2439 WAV recordings from WSJT-X's own `save/` directory.

## WSJT-X / OpenWSFZ provenance (G1)

- **OpenWSFZ side**: read live and filtered, from `D:\Projects\claude\OpenWSFZ\artefacts\20261212_2351_endurance_run\ALL.TXT`. Gathered `owsfz/ALL.TXT`: 51077 lines, SHA-256 `b5ad490ddd6889b45ccf1650313e6121200db14e5e881b0ef8e68399c153e7f1`.
- **WSJT-X side**: read live and filtered, from `C:\Users\frans\AppData\Local\WSJT-X - FT991A\ALL.TXT`. Gathered `wsjt-x/ALL.TXT`: 50524 lines, SHA-256 `cdda21afdcea556bbd71063ca68ef9fcd92229c860e4f9aaaddb8a425b5d71df`. WAVs: 2439 total (copied from the live `save/` directory).
- **Shared-install assertion**: not asserted -- the §3.3 guard was active for this gather (refuses if more than one WSJT-X instance had in-window decodes and this flag was not passed).

## Build under test

**NOT RECORDED**: no readable `--arm-config` (the daemon's own `arm_config.json`) was given, so the build under test is unknown to this gather. For information only, the gatherer's own checkout is `qa/base` at `cfa01d63` (**uncommitted changes present** — run `git status`/`git diff` to record what was actually in play). That is the tooling worktree, not necessarily the daemon build (the 2026-09-23 R&R gather recorded `345e75ff` while the daemon ran `84cac119`).

## Device / session metadata

Audio device: Microphone (2- USB Audio CODEC ). Dial frequency at time of gathering: 7.074 MHz
(a run parameter, may have changed during the session — check the ALL.TXT frequency column
for the actual per-line value, not this single snapshot).
Decoder settings: `kMinScorePass2=5`,
`osdCorrThreshold=0.05`,
`osdNhardMax=24`.
Session duration: 10:08:42 (23:51:18 → 10:00:00).

## Headline result

TODO — one-line pointer to wherever the actual analysis/report for this run lives.
