# Live run contents — 2026-12-05 (session 21:53:18 → 10:00:01 UTC)

Gathered automatically by `tools/gather_live_run_artefacts.py` (HK-016). Not committed to VCS (git-ignored, `artefacts/` — NFR-021/GDPR: these files contain real third-party callsigns).

**TODO (QA/Developer to fill in before closing out the run):** link the analysis this run supports and fill in the "Headline result" section below.

## Contents

- `owsfz/ALL.TXT` — OpenWSFZ's decoded-message log, filtered to the session window (94420 lines).
- `owsfz/` daemon log file(s): `openswfz-20261205T203334Z.log`.
- `owsfz/wav/` — 2911 WAV file(s) from the cycle-audio-archive feature (0 is normal if the feature was off this session — the folder is kept for future use regardless).
- `wsjt-x/ALL.TXT` — WSJT-X's decoded-message log, filtered to the session window
  (95635 lines).
- `wsjt-x/wav/` — 2910 WAV recordings from WSJT-X's own `save/` directory.

## WSJT-X / OpenWSFZ provenance (G1)

- **OpenWSFZ side**: read live and filtered, from `D:\Projects\claude\OpenWSFZ\artefacts\20261205_2153_endurance_run\ALL.TXT`. Gathered `owsfz/ALL.TXT`: 94420 lines, SHA-256 `7894cd2b5ed8b3eb05f17933065f191f9bcd4d2324a3c138916707dd20f47e3b`.
- **WSJT-X side**: read live and filtered, from `C:\Users\frans\AppData\Local\WSJT-X - FT991A\ALL.TXT`. Gathered `wsjt-x/ALL.TXT`: 95635 lines, SHA-256 `046eb8bbdf1dd166b136a9c7133d403be76092a62347e500458676754fa5aac7`. WAVs: 2910 total (copied from the live `save/` directory).
- **Shared-install assertion**: not asserted -- the §3.3 guard was active for this gather (refuses if more than one WSJT-X instance had in-window decodes and this flag was not passed).

## Build under test

**NOT RECORDED**: no readable `--arm-config` (the daemon's own `arm_config.json`) was given, so the build under test is unknown to this gather. For information only, the gatherer's own checkout is `qa/sprint-ui-engage` at `3d341f3b` (**uncommitted changes present** — run `git status`/`git diff` to record what was actually in play). That is the tooling worktree, not necessarily the daemon build (the 2026-09-23 R&R gather recorded `345e75ff` while the daemon ran `84cac119`).

## Device / session metadata

Audio device: Microphone (2- USB Audio CODEC ). Dial frequency at time of gathering: 7.074 MHz
(a run parameter, may have changed during the session — check the ALL.TXT frequency column
for the actual per-line value, not this single snapshot).
Decoder settings: `kMinScorePass2=5`,
`osdCorrThreshold=0.05`,
`osdNhardMax=24`.
Session duration: 12:06:43 (21:53:18 → 10:00:01).

## Headline result

TODO — one-line pointer to wherever the actual analysis/report for this run lives.
