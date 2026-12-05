**User-facing:** yes (a switch that stops all transmitting; serial CAT PTT keys again on radios with a 9-digit frequency reply; CAT and PTT failures appear on the page; a configured audio device is no longer cleared by a save)

## Why

Issues #261, #312, #213, #233 and #189, and one finding without an issue: serial CAT PTT sent a command that only reads the
transmit state on radios with a 9-digit frequency reply, so it logged "PTT command sent" and never keyed.

Authority: the Captain, 2026-12-05 ("take that sprint including #312"; "all recommended"). Spec: Architect
`qa/rr-study/2026-12-05-1438-architect-to-qa-spec-sprint-tx-safety-261-213-233-312-189.md` (the **spec** below), accepted
by QA's (k) review with the additions K1 to K3 recorded in `design.md`.

🔒 **NFR-021:** tests and examples use `Q`-prefix calls only. **NFR-019:** no radio maker or model name in code,
comments or product text.

## What Changes

- `tx.transmitAllowed` (default true), "Allow transmitting" in Settings, refused at the one PTT guard (FR-134).
- Serial CAT PTT command set chosen from the frequency-reply width; confirmed by read-back for 9 digits; the unkey is
  never refused; 8 and 10 digits get no CAT PTT (FR-135).
- "CAT connected" only after a valid frequency read; a reason sentence on the page for CAT and refused-TX failures; a
  short setup note (FR-136).
- The running PTT method is shown and drives the Test button; a save posts `ptt` only when it was changed (FR-137).
- A configured audio device missing from the list is kept (FR-138).
- A TX output device with a stale id is found again by name before keying (FR-139).
- `VERSION` 1.9, `REQUIREMENTS.md` history row 1.95. No `native/` change.

## Out of scope

Automatic CAT reconnect when the port returns; a separate non-transmitting Test button; a general stale-page guard for
other settings sections; read-back for the 11-digit command set.

## Not verified live

The station antenna is disconnected and nobody keys the radio. See the spec §5 and §6.
