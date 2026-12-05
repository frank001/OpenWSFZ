# Developer task: the Colours tab redesigned

**From:** QA, 2026-12-05. **Authorised by:** the Captain, who tried the tab and rejected it ("this is not manageable by
a human"), then said of QA's sketch: "yes, go with this now. we'll see where we can improve after."

**Spec:** Architect, **section 11** of
`qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`.
**The layout is the sketch:** `D:\Projects\claude\_qa-scratch\palette\mockup.png`, built by `mockup.js` beside it
(a picture to match, not code to copy). `openspec/specs/color-palette/spec.md` is already updated by QA.

## Branch

`feat/ui-engage-sprint`: fast-forward to `qa/sprint-ui-engage` (the commit holding this file). Commit locally. Do not
push.

## Do

A11.1 to A11.7 with tests T17 to T21. Files, API and colour syntax do not change. Update `docs/colour-palettes.md` and
the FR-145 text in `REQUIREMENTS.md`.

## Rules

As before: **the station daemon is running; do not touch it, its config directory or its `palettes` folder.** Scratch
daemon with its own `--config` and port for browser checks. No bare delays in tests. Check the AOT publish if you touch
C#.

## Hand-back

To QA: the SHA, test counts, one screenshot of the tab at 1280 px and one at the phone layout (paths), and anything
done differently from the sketch.
