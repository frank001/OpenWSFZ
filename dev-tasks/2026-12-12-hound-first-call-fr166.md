# Developer task: the Hound's first call is a whole transmission (FR-166), added to the Hound UI sprint

**From:** QA, 2026-12-12 (stamps from `date -u`: 2026-12-11 23:02Z). **Authorised by:** the Captain ("add the first call rule", in answer to
QA's question, after the Architect's ruling).

## Branch

`feat/hound-first-call`, from `qa/sprint-hound-ui` (local; tip `d01ac973` = your three commits, the integration with `main`, QA's review record,
the violet Fox colours, the FR-160 .NET test, and the Architect's FR-166 spec `3fe24ed0`). Commit locally. Do not push. It is the SAME
sprint and the same PR: `VERSION` stays 1.17; add FR-166 to `REQUIREMENTS.md` and extend revision row 2.03 to name it (no new row, no bump).

## What to build

**Read first:** `openspec/changes/hound-mode-ui/design.md` section **D3b**, `specs/hound-mode/spec.md` FR-166, `tasks.md` 1.7b.

The fault, from the Captain's first live engagement: the Hound's first call keyed 5.0 s into its slot, so `AlignLateStart` skipped 4.5 s of
the clip (28 of 79 symbols, about 63 of 174 code bits); whether a Fox decodes that is not measured, and calls are capped at four.
`QsoHoundService.Start` (`src/OpenWSFZ.Daemon/QsoHoundService.cs`, around `:350-366`) fires the first call at once when the current slot is ours
(`PostWakeUp(slot)`), whatever the offset into the slot.

**The rule (Architect's ruling):** the Hound's FIRST call is keyed only as a WHOLE clip. If the current slot is ours and now is more than the
whole-clip threshold into it, do NOT fire at once: arm the first call for the next own slot (30 s later at most; the existing
`_firstCallTimer.Arm(...)` for the other case is the model). The threshold is `AlignLateStart`'s own arithmetic (integer ticks;
"whole" exactly when that function would return `SkipSamples == 0`; about 2.36 s = 15 s slot minus the 12.64 s clip). **Use that arithmetic
(reuse or extract it in `Ft8TimeHelper`), not a second constant.** Applies to every Hound start: manual tick then pick, click-started, and a
re-pick that replaces a calling engagement (D3a). An M1 "same Fox" pick changes nothing and never moves a call. Calls 2 to 4 and the reports are
already on the slot grid; the 11.25 s last-start rule stays as it is for everything else; **the answerer and the caller are NOT changed.**

## Points QA will check in review

- No new numeric literal for the threshold: it comes from `AlignLateStart`'s arithmetic (a named constant or a call into `Ft8TimeHelper`).
- Boundary cases: a start at exactly the threshold (whole: fires at once) and one tick past it (waits); a start in the OTHER phase (waits for
  our slot, as today); a start very early in our slot (fires at once, as today).
- The wait is cancelled by an abort and by Hound mode switching off (no call fires after either); the watchdog still covers the wait.
- A pick made 5 s into our slot sends its first call at the START of the next own slot, and the log has no "late start ... skipping" line for
  any Hound transmission.
- The existing Hound tests that assumed an immediate first call (if any) are updated, with the reason in the commit message.

## Tests

Per D7 and tasks 1.7b: the boundary cases above, the 5 s case, abort during the wait, re-pick, and a time-provider based test (no bare delays;
`OpenWSFZ.TestSupport.Poll.*`, `ObservedDecodeChannel`, TESTING_STRATEGY section 11). 🔴 **At least one .NET test must carry the DisplayName
prefix `FR-166:`**, or Gate G3 (traceability) fails the PR: two PRs in a row failed G3 for exactly this reason (a requirement covered only by
JS tests, or only named in prose). Minimal-test rule: unit tests and review, no replay.

## Rules

- **Do NOT run ASan/UBSan/fuzz locally.** `Q`-prefix calls only. Do not start the station daemon or touch its config or any audio or serial device.
- No `native/` change, no shim bump (stop and tell QA otherwise). Run the traceability tool on the built assemblies before you hand back:
  `dotnet run --project tools/TraceabilityCheck -c Release -- --requirements REQUIREMENTS.md --assemblies <all *.Tests.dll> --report <file> --debt-file traceability-debt.md`.
- Do not touch the Fox colours or the palette pins (QA changed them; `PaletteTests` T31 pins the new files).

## Acceptance

Tests green, the full unfiltered suite green (JS and `dotnet test OpenWSFZ.slnx`; check each assembly prints a Passed line), traceability tool OK.

## Hand-back

To the QA session: commit SHAs, test counts, where the threshold comes from, anything done differently. QA re-reviews the delta (HK-039 addendum),
re-runs the focused tests and the traceability tool (not the whole gate again), republishes `_run-main`, and continues with the screenshots and
the M2 look.
