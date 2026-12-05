**User-facing:** yes (a "Colours" tab in Settings to edit, copy, rename and delete colour palettes for the web pages)

## Why

Issue #308. The Captain, 2026-12-05: the sprint includes it; palettes live in their own files, not in `config.json`.

Spec: Architect `qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`
(the **spec**), Part E, with §9 (K2, K3).

## What Changes

- Every colour literal becomes a role-named token, with no change of appearance in that step (FR-146).
- Then the default waterfall map changes from blue to green (the Captain, 2026-12-05; spec §10).
- Palette files `palettes/<name>.json` and `palettes/active.json` beside `config.json`, an API for them, and a CSS
  endpoint the pages load (FR-144).
- A Settings tab "Colours" with live preview, a contrast warning and `?palette=default` as the way back (FR-145).
- `config.json` is unchanged.

## Out of scope

The login page's colours; the waterfall axes; fonts and layout.
