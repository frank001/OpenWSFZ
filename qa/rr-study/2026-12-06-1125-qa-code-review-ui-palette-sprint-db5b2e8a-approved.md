# QA code review (HK-039): palette sprint, Developer head `db5b2e8a` (spec sections 11, 12, 13 and the idle TX token)

Reviewed-commit: db5b2e8a9d215f6c6fc564e8651c33aa155dc7a7
Verdict: APPROVED, with two nits (not blocking) and the acceptance checks still to run

**Delta over `3d341f3b`** (QA head, which already held the approved `737fe431` and the AOT fix `32a7fbb3`): four Developer commits, 26 files, +2310/-317: `f2b5130d` Colours tab (spec 11, T17-T21), `90fc5614` palette change reaches every page (spec 12, T22-T26), `ec87ecd0` shipped palettes (spec 13, T27-T31), `db5b2e8a` `--color-tx-idle-text`. `git diff --stat -- native/` is empty; `src/` changes are `src/OpenWSFZ.Web` only (9 files incl. tests).

## What was read (stated, so the gaps are visible)

Read in full: every `src/OpenWSFZ.Web` change (`PaletteStore.cs`, `PaletteEndpoints.cs`, `WebApp.cs`, `WebSocketHub.cs`, `AppJsonContext.cs`); `web/js/paletteLoader.js`, `paletteModel.js`, `paletteBoot.js`, the `main.js` hunk, `paletteEditorLogic.js`, the `settings.js` hunks; `web/palette-tokens.json`, `.gitattributes`, the idle-text CSS hunk in `app.css`; spec sections 12 and 13 against all of it; the list of C# and JS test names against T22-T31.
Skimmed by search only: `paletteEditor.js` (DOM wiring: labels, button states, `textContent` everywhere, no `innerHTML`), `settings.html`, `docs/colour-palettes.md`, `REQUIREMENTS.md`, the test bodies. The Developer's own results (full unfiltered solution tests green, 241 JS tests, AOT publish clean) were taken as reported; `pre_merge_check` re-runs them.

## Spec compliance

- **A12.1** the notice goes through `Changing(...)`, which compares (name in use, CSS in use) before and after, so it fires exactly on Use, Save, Delete, Reset and Rename of what is in use, and not on Copy or on anything not in use (T22). The frame is content-free (`WsPaletteChangedMessage`, in `AppJsonContext`, so AOT-safe).
- **A12.2** ETag = first 8 bytes of SHA-256 of the generated CSS; `If-None-Match` answered with 304; the loader keeps the ETag per window, sends it, and applies nothing on 304 (T24, fake timer, focus and visibility covered). An unsaved preview is inline properties and is not overwritten by a 304.
- **A12.3 / A12.4** conflict states `changed` and `gone`, Keep mine / Load theirs / Undo, the restore uses the palette in use now; `?palette=default` fetches nothing (T25, T26).
- **A13.1-A13.4** built-ins = Default + the shipped folder; a user file with a built-in's name is that built-in's edits and never a clash; saves store only the differences (compared as colours: `SameColour` handles `#fff` / `#ffffff` / `rgba(..., 1)`); a save with none deletes the file; Reset works on every built-in; reserved names are trimmed and case-insensitive. Rename or Delete of a built-in **including Default** answers 409: the spec says "built-ins" and defines them as Default plus the shipped files, so the Developer's reading is the literal one (it was 400 before). Accepted.
- **Shipped files (T31)**: committed blobs match the approved copies by SHA-256 (QA compared, `git show` against `_qa-scratch\palette\ship\`): Crimson red `8055c98b9680`, Navy blue `3c462bffe939`, Neon `4b52f90fd556` (final, the Captain's word), Pastel `f5420cae6f51` (the later copy that carries `--color-tx-idle-text`; the older hash in the shipped-palettes task is superseded, as the idle-text task says). `.gitattributes` keeps the files byte-for-byte (`-text`).
- **Idle TX token**: `derived` entry (from `--color-text`, alpha 0.4); never written unless the operator changes it, so a copy follows its own text colour; Default keeps the look it had. The old `opacity: 0.4` on a plain `<span>` with no children is replaced by a colour of the same 40 %, and the muted-and-active line keeps its accent at 40 %; the two are equivalent for a text-only span. Pastel stores the token explicitly, so it is not "derived" there.
- **List answer**: `names` kept, `palettes: [{name, builtIn, changed}]` added (the older shape still reads in `takeList`). Accepted as the Developer's call 2.

## Nits (do not block)

1. **Transient notice after an own Save (not reproduced, from reading):** Save of the palette in use makes the daemon broadcast `paletteChanged`; the page re-fetches and the tab's `refresh()` can run before `load()` has set the new baseline, so "This palette was changed on another screen" may flash for a moment. `load()` clears the conflict when it finishes, so it cannot stick. No test covers it. To look for at the Captain's look; a fix, if wanted, is to set the baseline right after the PUT.
2. **`ShippedPalettes()` re-enumerates and parses the shipped folder on every `BuiltInName` call** (once per user file in `List()`, again in `Read`/`ActiveCss`). With four small files and a 10 s poll it is negligible; a cache keyed on the folder's write time would remove it. Not worth a round trip now.

## Still to run (the acceptance side, not review)

Colours tab screenshots at 1280 px and on the phone layout (the Developer took none); the section-10 screenshot comparison against `f7acde0c` (identical outside the Colours tab and the one-row Settings tab bar, which are the intended changes; the idle lines are checked by a state with TX disarmed); `pre_merge_check` once in a new worktree; `_run-main` published for the Captain's look; then the push go.
