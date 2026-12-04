# QA code review (HK-039): #327, `018fd0a3` + `497a6356`

**Stamped:** 2026-12-03 20:30Z (`date -u`, review begun 20:28:15Z). **Branch:** `feat/decodes-before-slot-end-327`, off `9f2e0bf5`.

Reviewed-commit: 497a635660617b235b9c7614ad14bc08cb1bbb49
Verdict: RETURNED

Method: reading of the production diff (`9f2e0bf5..497a6356`, `src/` and `web/`) and a spot check of the new tests. I did not run the tests; the Developer reports the full suite green.

## Required changes

### RC1. An external reply on an early row transmits in the partner's own slot (caller)

`QsoCallerService.TryEngageExternalResponder` assumes the row is from the last completed slot: `responseCycleStart = RoundDownTo15s(now) - 15 s`. Before #327 that held, because no row existed before its slot ended. A partial row exists from about 13.3 s **inside** its slot N. Traced by reading, not run, for a reply at N + 13.5 s:

1. `responseCycleStart` = N−1, so the armed reply phase is slot N's phase: the **partner's** phase.
2. The current slot has that phase, so no timer is armed; the wake-up is rejected by the 11.25 s rule and the reply is kept.
3. Batch 1 of N: wrong phase, kept (and no CQ repeat, since a reply is pending).
4. Batch 1 of N+1 (≈ 30.4 s): phase matches, and the report goes out in slot **N+2**, on top of the partner.

This is the contest case #327 exists for, reached from an external program (UDP Reply). The HTTP click paths are right (the page sends the row's own time), and the answerer is right (it uses the snapshot's `CycleStart`).

**Wanted:** take the slot from the recorded decode itself (store its cycle start with it, or parse `DecodeResult.Time` with the midnight case), not from the clock. **Test:** a responder known only from a partial batch, external reply at 13.5 s into slot N: exactly one transmission, starting at slot N+1; and the same external reply at 2 s into N+1 sends in N+1.

### RC2. The Resend last button keeps saying "armed" after a row click cancelled it

The daemon cancels the armed resend (C6); the page keeps its local `armed HH:MM:SS` label until that time passes (up to about 30 s). The operator is told a transmission is coming when none is. The Developer's two-line fix in `main.js`, with a JS test.

## Checked and found right

- Pump: gate held around the whole staged decode; the partial pass takes it with `Wait(0)`, publishes and records before releasing; dedupe in the pump only; QSO channels unfiltered; archive count full.
- Partial entry: round 0 only; level from the captured samples; state saved and restored in `finally`; nothing persistent written.
- C1: the rule is applied in both services after the wake-up exemption; the framer's cycle start is an exact grid value, so the `<=` comparison holds.
- C2: the timer names its slot, re-arms when early, and is cancelled on abort, send, replace and stop.
- C4: four lean statics listed as scratch; no image change, no shim bump.
- Framer: exact trigger length, one write per window, full window untouched.
- UDP: no Clear per batch, so the extra batch is harmless; an empty filtered batch is harmless.
- `PartialBatch = 0` is tested before the `> 1` dispatch in both services.

## The Developer's choices

1 (clamp in the property, no POST warning), 2, 3, 4 and 5: accepted.

## Notes, no change asked

- A right-phase click at or after 11.25 s arms no timer and waits for a decode batch, as before this change.
- `ft8_shim.c`'s older HSM RESET/NOWRITE line numbers are stale and unchecked since REMOVE-CLASSIC (pre-existing).
- The Developer's two other limits (partial-only rows refused by an external reply after batch 1; the external-reporting diagnostic log line) stand as stated limits.
- `VERSION` 1.7 is also claimed by the unpushed #309 branch; whichever lands second takes 1.8.
