# Live run contents — 2026-12-13 (session 21:33:18 → 07:00:00 UTC)

Gathered automatically by `tools/gather_live_run_artefacts.py` (HK-016). Not committed to VCS (git-ignored, `artefacts/` — NFR-021/GDPR: these files contain real third-party callsigns).

**TODO (QA/Developer to fill in before closing out the run):** link the analysis this run supports and fill in the "Headline result" section below.

## Contents

- `owsfz/ALL.TXT` — OpenWSFZ's decoded-message log, filtered to the session window (31085 lines).
- `owsfz/` daemon log file(s): (none found in window).
- `owsfz/wav/` — 2271 WAV file(s) from the cycle-audio-archive feature (0 is normal if the feature was off this session — the folder is kept for future use regardless).
- `wsjt-x/ALL.TXT` — WSJT-X's decoded-message log, filtered to the session window
  (30306 lines).
- `wsjt-x/wav/` — 2270 WAV recordings from WSJT-X's own `save/` directory.

## WSJT-X / OpenWSFZ provenance (G1)

- **OpenWSFZ side**: read live and filtered, from `D:\Projects\claude\OpenWSFZ\artefacts\20261213_2133_endurance_run\ALL.TXT`. Gathered `owsfz/ALL.TXT`: 31085 lines, SHA-256 `58bd625e965808da19f619bf817ec6cbea290ffadbee03004e19f97f78c20683`.
- **WSJT-X side**: read live and filtered, from `C:\Users\frans\AppData\Local\WSJT-X - FT991A\ALL.TXT`. Gathered `wsjt-x/ALL.TXT`: 30306 lines, SHA-256 `12f33f80dd41cf97b30f2eaefa8d077b7e6ea2d97e83a533ad5aeb9ef5fa8d0c`. WAVs: 2270 total (copied from the live `save/` directory).
- **Shared-install assertion**: not asserted -- the §3.3 guard was active for this gather (refuses if more than one WSJT-X instance had in-window decodes and this flag was not passed).

## Build under test

**NOT RECORDED**: no readable `--arm-config` (the daemon's own `arm_config.json`) was given, so the build under test is unknown to this gather. For information only, the gatherer's own checkout is `qa/path-log` at `a2e56bf8` (**uncommitted changes present** — run `git status`/`git diff` to record what was actually in play). That is the tooling worktree, not necessarily the daemon build (the 2026-09-23 R&R gather recorded `345e75ff` while the daemon ran `84cac119`).

## Device / session metadata

Audio device: Microphone (2- USB Audio CODEC ). Dial frequency at time of gathering: 7.074 MHz
(a run parameter, may have changed during the session — check the ALL.TXT frequency column
for the actual per-line value, not this single snapshot).
Decoder settings: `kMinScorePass2=5`,
`osdCorrThreshold=0.05`,
`osdNhardMax=24`.
Session duration: 9:26:42 (21:33:18 → 07:00:00).

## Headline result

TODO — one-line pointer to wherever the actual analysis/report for this run lives.
