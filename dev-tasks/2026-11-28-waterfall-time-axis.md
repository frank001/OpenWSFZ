# Developer task: waterfall time axis (issue #306): 1/2/3/4/6 lines per row, cycle markers, 12,288-line history

**Date:** 2026-11-28
**Prepared by:** QA, from the Architect's OpenSpec change
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-28 ("write it. raise the history").
**Status:** Proposed. Hand back the commit; QA reviews it (HK-039). **Do not push, open a PR or merge**; QA pushes (once per sprint).
**Branch:** `feat/waterfall-time-axis` from `qa/waterfall-time-axis` (it carries the OpenSpec change and `tasks.md`; `git fetch`, and rebase onto `main` if QA says it moved).
**Spec:** `openspec/changes/waterfall-time-axis/` (proposal, design D1 to D6, spec, `tasks.md`). **Read the design first; the tasks list is the checklist.**
**Test requirement (the Captain's rule, 2026-11-24):** Node unit tests, one Playwright acceptance, QA's review. No replay. Do NOT run ASan, UBSan or the fuzz (nothing native changes).

---

## 0. What and why

The waterfall shows about 51 s of history (one line = one pixel row). The Captain wants a selectable compression (1, 2, 3, 4, 6 lines per row, per-bin maximum), cycle markers at each 15 s UTC boundary when compressed, a "Time scale" select kept in `localStorage`, and the raw-line history raised to 12,288 lines. **Frontend only.**

## 1. The change

Everything in `tasks.md` sections 1 to 4. The points that carry the risk:

1. **Anchoring (D1):** line `n` belongs to group `floor(n / k)`, `n` the ABSOLUTE count. The incremental render and `paint()` must produce the same bytes; both go through the same combining and the same `paintRow`.
2. **The property test (tasks 3.1)** is the acceptance of that claim: seeded random lines, scale changes and sizes, past ring wrap-around, byte-identical after every step. It must count the wrap-arounds it exercised.
3. **No clock in the DOM-free module:** the arrival time is passed in; tests feed fixed times.
4. **`localStorage` guarded on every access;** invalid means 1.
5. **Scale 1 is today's page, pixel for pixel,** with no markers.
6. **Magic numbers:** 0.1707 s, 15 000 ms, 2,048 and 6 are named constants with their derivation in a comment.

## 2. Out of scope

The panel height, a timestamp from the daemon, any `src/` or `native/` change, scales other than 1/2/3/4/6, the cursors, click tuning and the frequency axis (the Playwright regression only proves they still hold).

## 3. Report back

The commit SHA; the `node --test` result with each "Passed: N" (HK-022: also the exact command); the property test's seed, step count and wrap-around count; the Playwright result (checks passed); the list of existing test assertions you edited and why; `git diff --stat <base> -- src native` (empty); the `VERSION` bump and G9a/G9b; a screenshot at ×1 and at ×6 if you can take one; anything that differs from the neighbouring tests' pattern.
