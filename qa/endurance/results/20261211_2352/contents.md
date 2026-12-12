# Live run contents — 2026-12-11 (session 23:52:16 → 09:59:57 UTC)

Gathered automatically by `tools/gather_live_run_artefacts.py` (HK-016). Not committed to VCS (git-ignored, `artefacts/` — NFR-021/GDPR: these files contain real third-party callsigns).

**TODO (QA/Developer to fill in before closing out the run):** link the analysis this run supports and fill in the "Headline result" section below.

## Contents

- `owsfz/ALL.TXT` — OpenWSFZ's decoded-message log, filtered to the session window (58114 lines).
- `owsfz/` daemon log file(s): (none found in window).
- `owsfz/wav/` — 2434 WAV file(s) from the cycle-audio-archive feature (0 is normal if the feature was off this session — the folder is kept for future use regardless).
- `wsjt-x/ALL.TXT` — WSJT-X's decoded-message log, filtered to the session window
  (58562 lines).
- `wsjt-x/wav/` — 2431 WAV recordings from WSJT-X's own `save/` directory.

## WSJT-X / OpenWSFZ provenance (G1)

- **OpenWSFZ side**: read live and filtered, from `D:\Projects\claude\OpenWSFZ\artefacts\20261211_2352_endurance_run\ALL.TXT`. Gathered `owsfz/ALL.TXT`: 58114 lines, SHA-256 `b2b014711b05b9f01e29f5b174be1aed07aa222be0dead95cb532201652883c7`.
- **WSJT-X side**: read live and filtered, from `C:\Users\frans\AppData\Local\WSJT-X - FT991A\ALL.TXT`. Gathered `wsjt-x/ALL.TXT`: 58562 lines, SHA-256 `4192a003f65e4872af0918bd82a3533762f3b9bc7a37f798b48eb6109b29b716`. WAVs: 2431 total (copied from the live `save/` directory).
- **Shared-install assertion**: not asserted -- the §3.3 guard was active for this gather (refuses if more than one WSJT-X instance had in-window decodes and this flag was not passed).

## Build under test

**NOT RECORDED**: no readable `--arm-config` (the daemon's own `arm_config.json`) was given, so the build under test is unknown to this gather. For information only, the gatherer's own checkout is `qa/base` at `86dd31af` (**uncommitted changes present** — run `git status`/`git diff` to record what was actually in play). That is the tooling worktree, not necessarily the daemon build (the 2026-09-23 R&R gather recorded `345e75ff` while the daemon ran `84cac119`).

## Device / session metadata

Audio device: Microphone (2- USB Audio CODEC ). Dial frequency at time of gathering: 7.074 MHz
(a run parameter, may have changed during the session — check the ALL.TXT frequency column
for the actual per-line value, not this single snapshot).
Decoder settings: `kMinScorePass2=5`,
`osdCorrThreshold=0.05`,
`osdNhardMax=24`.
Session duration: 10:07:41 (23:52:16 → 09:59:57).

## Headline result

TODO — one-line pointer to wherever the actual analysis/report for this run lives.
