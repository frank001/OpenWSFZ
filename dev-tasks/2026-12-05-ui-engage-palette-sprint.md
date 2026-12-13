# Developer task: callsign rule, restart links, leader address, two flaky tests, and the colour-palette editor

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("option 1 with #195 included and option 3 together").

## Branch

`feat/ui-engage-sprint`, from `qa/sprint-ui-engage` (local; `main` `0497775f` plus the spec, the OpenSpec changes and
this file). Commit locally. Do not push. One combined PR; QA opens it.

## Read, in this order

1. `qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`: §0 (what is
   wrong, with file and line), §1 (requirements), §2 (tests T1 to T16), **§9 (amendments K1 to K3)**.
2. `openspec/changes/ui-engage-fixes/tasks.md` and `openspec/changes/color-palette-editor/tasks.md`: your checklists.

## Order

1. `ui-engage-fixes` (parts A, B, D, C).
2. The **token clean-up alone, as its own commit** (FR-146). Report its SHA and carry on; QA compares screenshots of
   it against `0497775f` while you build the rest. A pixel difference comes back to you.
3. Palette files, API, loader, editor.

## Rules

- `config.json` gains nothing for palettes.
- No radio maker or model name; `Q`-prefix calls and documentation-range addresses only.
- **The station daemon is running.** Do not touch it, its config directory or its `palettes` folder; do not open a
  serial port or audio device. A scratch daemon for browser checks uses its own `--config` directory and port, CAT off.
- No `native/` change. No ASan/UBSan/fuzz locally. No bare delays in tests (`check_test_delay_sync.py`).
- If a requirement cannot be met as written, stop and tell QA.

## Acceptance

Tests T1 to T16 plus the K1 to K3 cases green, the full unfiltered suite green, the checks in the task files.

## Hand-back

To the QA session: commit SHAs, test counts, the named races for #337 and #338, and anything done differently.
