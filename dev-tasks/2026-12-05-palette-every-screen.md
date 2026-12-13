# Developer task: a palette change reaches every open page

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("yes", to adding it to this sprint).
**Spec:** Architect, **section 12** (A12.1 to A12.4, tests T22 to T26) of
`qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`.
`openspec/specs/color-palette/spec.md` is already updated by QA.

## Branch

`feat/ui-engage-sprint`. Merge `qa/sprint-ui-engage` (the commit holding this file) into it, after the Colours tab
redesign. Commit locally. Do not push.

## Do

A12.1 to A12.4 with T22 to T26 (fake timer for the 10 s re-check). Update `docs/colour-palettes.md` (a hand edit now
shows within about 10 s) and the FR-144/FR-145 text in `REQUIREMENTS.md`.

## Rules

As before: the station daemon is running; do not touch it, its config directory or its `palettes` folder. Check the AOT
publish (a new notice and an ETag are C#). Full unfiltered suite.

## Hand-back

One report for both pieces of work: SHAs, test counts, the two tab screenshots, anything done differently.
