## Context

Source for behaviour: the User Guide named in `proposal.md` ("guide" below). Code references are at `1fc5fefb`.

## Decisions

**D1. Fox identity without a native change.** A type 0.1 message carries only a 10-bit hash of the Fox. The shim renders `<CALL>` when
exactly one remembered call matches and `<...>` otherwise (`ft8_shim.c:767-778`; FR-148). In Hound mode, a 0.1 message naming our call
counts when its third field is `<chosen Fox>` **or** `<...>`, and is ignored when it names a different call. It must also be in the
Fox's period.
*Why it is safe:* the message already carries our own callsign, and we call one Fox at a time.
*Alternative:* give the shim a preferred call, so a matching hash renders the chosen Fox. Exact, but a native change and shim bump.
This replaces the phase 2 idea of verifying the hash itself (amendment 1, 2026-10-20), which the current text output cannot do.

**D2. Never transmit without a live engagement.** The guide (step 12) says WSJT-X sends `R+rpt` even with Enable Tx off, long after
the last call. We do not copy that. A report from the Fox is answered only while the engagement is running.

**D3. Operator presence.** Calling stops after 4 transmissions (one every 30 s, so 2 minutes) without an answer; the operator clicks again. The guide
(step 11) requires re-enabling at least every two minutes. `tx.RetryCount = 0` ("unlimited") does not apply in Hound mode.

**D4. Limits after the report.** `R+rpt` is repeated in each own period until `RR73` arrives, at most 3 times in all (guide, Hound
step 14: the Hound repeats Tx 3 when it fails to copy `RR73`; Fox step 19: "3 strikes"). A fresh Fox report does not reset the
count. Repeats move 300 Hz: up if the Fox called below 600 Hz, otherwise down (guide, p. 1).

**D5. No split operation.** The guide asks for CAT split so the transmit audio stays at 1500 to 2000 Hz. OpenWSFZ has no split, so
`R+rpt` goes out at 300 to 900 Hz audio, whose harmonics fall inside the transmit filter. The guide's FAQ 5 allows working without
split. Clean transmit audio (no ALC drive) is the operator's care. Initial calls are limited to 1000 to 3000 Hz, the application's
existing ceiling (`WebApp.cs:1470`).

**D6. The switch is not persisted.** It is off after every daemon start, so a forgotten Hound mode cannot meet normal FT8 traffic.

**D7. Fox's two calls.** A compound Fox (`KH1/KH7Z` style) is addressed by its base call in our messages and appears with the full
call in its hash field (guide, p. 2). The engagement keeps both. ADIF records the full call.

## Risks

- A `<...>` message to our call from a second Fox in the same period would be accepted. Accepted: it needs a second station running
  Fox on our dial frequency and calling us unasked.
- If the Fox's full compound call was never heard, a colliding remembered call can be shown in its place and the message is ignored.
  It resolves itself once the Fox's CQ is heard.
- No on-air test is possible without a DXpedition and the Product Owner at the radio. Verification is by unit tests with a scripted Fox.

## Architect's ruling (2026-12-07, `f623a960`, `qa/rr-study/2026-12-07-1542-architect-to-qa-ruling-hound-mode-review.md`)

Accepted with five edits, now made. D1 as drafted, no shim change. **D8:** a separate `QsoHoundService`, a third role in
`QsoControllerRouter`, with three conditions:

1. One transmit path: the same `IPttController`, `PttWatchdog`, transmit interlocks, `ITxEventBus` and `IAdifLogWriter` as the other
   roles, never a copy. FR-158 depends on it.
2. Splitting a 0.1 message and matching its third field live in `QsoMessageParsing`, reusing `IsUnresolvedHashMarker` and
   `DestMatchesOwnCallsign`.
3. The router owns the switch: while Hound mode is on, events go to the Hound service only, `SwitchToCallerAsync` and automatic
   answers are refused, and switching off aborts the engagement and returns control to the configured role.
