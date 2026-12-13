# Developer task: palettes shipped with the application

**From:** QA, 2026-12-05. **Authorised by:** the Captain ("these palettes will be part of the application as
published").
**Spec:** Architect, **section 13** (A13.1 to A13.4, tests T27 to T31) of
`qa/rr-study/2026-12-05-1951-architect-to-qa-spec-sprint-validator-palette-340-230-337-338-195-308.md`.
`openspec/specs/color-palette/spec.md` is already updated by QA.

## Files to ship

From `D:\Projects\claude\_qa-scratch\palette\ship\`, into `web/palettes/`:

- `Crimson red.json` (SHA-256 `8055c98b9680534f08bb683b6f76d1ee515df632bd9797f819990f3e22e8bfb8`)
- `Navy blue.json` (SHA-256 `3c462bffe939daa7305f2e433fcbff3df938584b142bf61332420d740a422f18`)

- `Pastel.json` (SHA-256 `4d77a7c677d1ff5e2d777fca5cc21d915ea54098656106d3985a6680acd20e10`). The Captain,
  2026-12-05: "yes, pastel too. and any other one I come up with." Later palettes of his are added the same way, one
  file each, so keep the list purely a matter of what is in the folder.

Add a `.gitattributes` rule (`web/palettes/*.json -text`) **before** adding them, so git does not rewrite their line
endings; check the committed blobs' SHA-256 against the two above.

## Branch

`feat/ui-engage-sprint`. Merge `qa/sprint-ui-engage` (the commit holding this file). After the Colours tab redesign and
the every-screen task. Commit locally. Do not push.

## Do

A13.1 to A13.4 with T27 to T31. Make sure the shipped folder is in the publish output. Update
`docs/colour-palettes.md`.

## Rules

As before: the station daemon is running; **do not touch its `palettes` folder** (it holds the operator's own files of
these names). Check the AOT publish. Full unfiltered suite.

## Hand-back

One report for all three items.
