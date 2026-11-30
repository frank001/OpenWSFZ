# HK-039 review: XC-TE, T_E 3.076041980658299 → 2.1532 (`feat/xc-te` `44c7f538`, one commit on `qa/sprint-ap-playback` `90ae4a2f`)

Reviewed-commit: 44c7f53893a48f131eb23d2d6083b41c440483c5
Verdict: APPROVED

Task: `dev-tasks/2026-11-30-xc-te.md`; spec `docs/decoder-rebuild/spec-xc-te.md`. The Captain's word: "send it to the developer" (2026-11-30, read as ship x0.7).

## What was reviewed

`git diff 90ae4a2f 44c7f538 -- src tests`: three files, +13 / −11. `native/` diff is empty; shim stays 20260087.

- **`Ft8Decoder.cs:241`** `CrossCyclePriorThresholdDefault = 2.1532` (exactly the value `te70` ran, not 0.7 × the old value). The comment at `:238-239` names the spec, the sweep and `te70`, the note section, the shadow counts and the old value's origin (TRAIN 2026-11-14, FA* = 0.021 / K, K = 36). T_P, the veto and the prior store are untouched. The only other reader of the constant is `:633` (`xcThreshold` when XC is off, and the setter's start value at `:217`), which follows the constant.
- **`CrossCyclePriorTests`**: `ShippedThresholds_AreTheRatifiedValues` (renamed from `…AreTheFrozenTr2Values`) expects T_E 2.1532 in both places and T_P 2.2220253019230114 unchanged; its comment records the ratification, keeps "do not re-point to make a check pass" and "a new value needs a new measurement and a ruling". `:104` only had "the frozen value" trimmed from its message.
- **`CrossCycleParityDetectorTests.cs:107`**: the literal 3.076 became `Ft8Decoder.CrossCyclePriorThresholdDefault` (the stale fixture's S_E* 5.08 still clears it); the display name says "from 2 to 3". Not a moved value; it is the better assertion (it now follows the product).
- No golden or expected value outside these two files moved (Ft8 582, Daemon 939, 0 failed, reported by the Developer; QA re-runs in CI and in `pre_merge_check`).
- `git grep 3.076` at the commit: only the two comments and the one test comment name the old value; the openspec design and proposal documents of `xc-template-prior` still cite it as the original design (left, as history: the Developer's note 7; no amendment asked).
- VERSION unchanged (G9a and G9b OK, per the Developer; `pre_merge_check` repeats them).

## Notes (none blocks)

1. **T_E (2.1532) is now below T_P (2.2220).** With S_P ≈ S_E* for a true repeat, T_P is the gate that binds for most templates, which fits the sweep's flat curve below x0.7 (212 new live at x0.6 against 193 at x0.7): lowering T_E further changes little until T_P moves. Not a defect; worth stating in the era note.
2. The old pin was TR2's frozen value; replacing it rests on the Captain's ship word, which the test comment cites. Correct.
3. Two untracked scripts in the Developer's worktree (`.both.sh`, `.repro.sh`) are not staged: correct.

## Next (QA)

X2 `pre_merge_check` on a clean checkout of the tip; X3 identity (harness on the built tip with the shipped defaults, NB first 40 cycles, published rows byte-identical to `te70` on those cycles); then the sprint PR and the Captain's push/merge go.
