# QA code review: OSD-RESCUE3 (order-3 OSD on the OSD rescue, default off)

**Date:** 2026-12-14 16:17Z (`date -u`). **Reviewer:** QA.
**Spec:** `qa/rr-study/2026-12-14-1602-architect-to-qa-spec-osd-rescue3-build.md`; OpenSpec `osd-rescue3`.

Reviewed-commit: 83589f17cc89aa281804d8773a3d3f06be0a57e2

Verdict: APPROVED (for the replay; `pre_merge_check` follows it, before any push)

## Read

The whole diff `146379e3..83589f17`: native, managed, tests, documents.

- **Order 3 search** (`ftz_osd.c`): the third row's syndrome must equal `syn[i] ^ syn[j] ^ s0`; consideration order
  0, 1, 2, 3, each ascending, strict `<`, so order 2's word stays unless an order-3 word is strictly nearer (D1).
- **First variant wins** unchanged (D2). **Origin 4** only for an OSD word with three flips; BP words keep 2.
- **`o_ok` now holds the origin.** Its other uses are boolean. The new one indexes it by `ohits[k].index`, the candidate
  of the sorted hit, within the rescue block: correct.
- **Flag:** read only by the rescue; OSD-WEAK passes order 2; the cross-cycle request clears it.
- **Gate and exclusions** follow the tier, not the origin, so origin-4 rows are treated as rescue rows (tested: equal
  rows and withheld rows, path name aside).
- **Config:** default false; both `Program.cs` calls (start-up and `OnSaved`) are present. No unit test covers those two
  lines; read and correct. All existing `new DecoderConfig(` calls use named arguments, so the new parameter shifts none.
- **Shim** 20260096, params version 9, exports added to `rebuild_shim.bat`.

## Checks run by QA

- **V-DESK** (`qa/rr-study/bit-metrics/vdesk_osd3.py`), committed win-x64 library `e11dec96…0f4d4`, 500 P-STRONG
  positions: same word 500, same flip count 500 (451 of them three flips), rescue payload and start 500, origin 500.
- Committed `libft8.so` hashes to `162526d4…81e5ee`, as handed back.

## Not covered here

Flag-off output against the previous build (checked beside the replay, on S40); the full suite and gates
(`pre_merge_check`, after the replay); `libft8.dylib` (CI).

## Minor, no change asked

README calls the rescue of strong candidates a "weak-signal rescue".
