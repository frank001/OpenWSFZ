# QA code review (HK-039): #252 step 2, the Radio control window, Developer commits `5b061c18` + `ede08cd2`

Reviewed-commit: ede08cd29e340504d23f2e03e6aef0d55184d149
Verdict: APPROVED (notes only, no required change)

**Base:** `70b4b8d2` (QA's change and task). **Branch:** `feat/radio-control-252-step2-dev` (dev worktree), 29 files, +2095/-65, no `native/` diff.
## What I read

`CatPollingService.RigWindow.cs` (the lease, the poll plan, `GetControls`, `SetLevelAsync`, `SetFuncAsync`) in full; the diffs of `CatPollingService.cs`, `CatPollingService.RigControl.cs`, `RigEndpoints.cs`, `main.js` and `index.html`; `radio.js` (every DOM write is `textContent`, no `innerHTML`; the poll is a `setTimeout` chain, so ticks never overlap and it stops with the iframe) and `radioLogic.js` in full.

## Checked against the change

- **Lease / B1:** the lease is a monotonic timestamp (`TimeProvider`), renewed by `GET /rig/controls`, which sends no command; with no lease `PollWindowAsync` returns before any command and resets the first-poll flag. The `power2mW` range conversion sits inside the lease branch (first poll, mode change, whole-MHz band change, or while the range is still unknown), never in a lease-less poll. Receiver settings: first poll, then every 5th, and after a set.
- **Meters:** read only while keyed (output power with the fraction fallback, SWR, ALC), `STRENGTH` only while not keyed, never range-checked; each through `ReadExtraAsync` (own lock, 500 ms, late-reply discard, a failed read nulls only its own field).
- **Sets:** allow-list miss is `not-allowed` 422 before anything else; then 400 for a NaN, 409, then `not-a-step` (0 or a listed dB step, whole numbers only) and `out-of-range` (the set-level range), none sending a command; read-back through the same lock discipline; one log line, source `api` (B2). Receiver sets are not blocked while keyed; D1, the cap and the interlock are untouched. `rigctld` validates nothing, so the daemon does.
- **Window:** the Settings panel code was generalised into `initEmbeddedPanel` and both panels use it (no fork; Settings' dirty-guard and `afterClose` are passed in); the Radio link has no `href` while disabled, so a middle click cannot reach the page; the S-unit function is right at the four spec values (-54 S0, -6 S8, 0 S9, 20 S9+20) and below -54.
- **My own run:** a clean `pre_merge_check` on the exact merged commit follows this record; its result is on the board.

## Notes (accepted)

1. **Meter support is not carried in the reply.** The keyed-only meters are null when not keyed and `STRENGTH` null while keyed, so a radio that lacks SWR would show it greyed instead of hidden (the spec says an unsupported control is hidden). It makes no difference on the Captain's radio (the static table lists all of them); a `supported` set in the reply would be the fix if another radio ever lacks one. Not worth a round now.
2. A failed range conversion is retried on every poll while the lease is held (2 commands per poll); guarded by `WattsConversion`, so it can only happen on a radio that claims the conversion and then errors. Harmless.
3. The window JS has no browser test (the Developer says so); the pure logic is unit-tested and QA's walkthrough V1 to V4 is the browser check.
4. One small production seam (`PollDelayAsync`, virtual) lets the lease tests step polls on a fake clock with no sleeps: accepted.
