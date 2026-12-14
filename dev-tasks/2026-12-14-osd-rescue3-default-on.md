# Developer task: `decoder.osdRescueOrder3` ships default ON

**From:** QA, 2026-12-14. **Authorised by:** the Captain ("Default ON", recorded by the Architect, spec `2026-12-14-1602` §6, `566dcf60`).

## Branch

`feat/osd-rescue3`: first take `qa/deep-osd` into it (it holds your `83589f17`, the review and the replay result). Commit locally. Do not push.

## Change

The default of `decoder.osdRescueOrder3` becomes **`true`**: an absent key and a missing `decoder` section read `true`; an explicit `false` is kept.

- `src/OpenWSFZ.Abstractions/DecoderConfig.cs`: the constructor parameter, the property and its doc comment. Follow `OsdWeak`, which is default `true`.
- The decoder's own field stays `false` until the daemon sets the configured value, as `_osdWeak` does.
- Tests: the config and web tests now expect `true` by default, and an explicit `false` survives a load, a save and a Settings-shaped POST.
- Text that says "default off": `REQUIREMENTS.md` FR-185 and history row, `README.md`, the OpenSpec change `osd-rescue3` (proposal, design D5, spec), and the shim history comment if it says so.

No native change: no rebuild, shim and `VERSION` unchanged (20260096, 1.23).

## Rules and acceptance

As `dev-tasks/2026-12-14-osd-rescue3.md`: full unfiltered suite green, the three version checks OK, no daemon start, no local ASan/fuzz, no replay.

## Hand-back

Commit SHA and test counts to the QA session.
