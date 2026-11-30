**User-facing:** yes (a new optional rigctld launch, a read-only radio power and mode display, a power cap, an optional transmit interlock and a new source for the ADIF `TX_PWR` field; everything is off or empty by default, so the station behaves as before until the Captain turns it on)

## Why

Issue #252 (Captain, 2026-10-22; comment 2026-10-26). On 2026-10-22 he changed the transmit power by hand three times (25 W, 50 W, 5 W). The daemon could neither read the power back nor refuse to transmit at an unexpected one, and the ADIF `TX_PWR` of those QSOs was the text he had typed. His comment changed the design: the core gets a generic interface and each radio gets its own driver. **Hamlib `rigctld` is the driver** (Captain, 2026-11-13: "lets go with hamlib as an external driver"), so a new radio is one that Hamlib supports and the core does not change. This replaces the old acceptance line "add a rig by adding a data profile".

Authority: the Captain, 2026-11-13 (safety first; the daemon starts `rigctld` when it is configured and enabled, an operator setting; an option, not a switch-over) and 2026-11-30 ("go with your recommendations ... normal way. you spec it for QA. QA writes the change for the developer using Openspec. The developer implements."). Decisions D1 = (a) and D2 = (b) are his. Spec: Architect `qa/rr-study/2026-11-13-2238-architect-to-qa-spec-252-radio-control-safety.md` (`arch/radio-control-252`, `72aa7ef9`), with QA's (k) review amendments in `qa/rr-study/2026-11-30-1620-qa-k-review-252-radio-control.md`.

🔴 **NFR-019 binds every artefact of this change.** No transceiver maker or model name in code, identifiers, comments, UI text, tests, OpenSpec files or docs. Hamlib, its command tokens and its mode tokens may be named. The model is "the transceiver"; Hamlib's model **number** is an operator config value.

## What Changes

- **Launch (an option, off by default).** New block `cat.rigctldLaunch` (`enabled`, `executablePath`, `modelNumber`, `rigPort`, `baudRate`, `extraArguments`); a new hosted supervisor starts `rigctld` as a child process, restarts it with back-off, never kills a process it did not start, and the child never outlives the daemon.
- **PTT safety.** After every (re)connect with PTT method `CatCommand` the first command is `\set_ptt 0`; a transmission that was running is aborted to idle. The operator guide recommends a daemon-owned RTS/DTR line and the transceiver's own transmit time-out timer.
- **Contract.** An optional interface `IRigControl`, beside `IRadioConnection`, implemented by `RigctldConnection` only: capabilities, RF power (fraction and watts), mode. The doc comment of `IRadioConnection` is amended.
- **Polling.** Each poll also reads power and mode, one lock acquisition per command (PTT waits for at most one command); a failed extra read is a null field, never a connection failure.
- **API.** `GET /api/v1/status` and the CAT status event gain the rig fields; `POST /api/v1/rig/power` and `POST /api/v1/rig/mode` set and read back. A power cap `cat.maxRfPowerWatts` rejects before any command is sent. D1: a mode set is refused while keyed (409), a power set is allowed up to the cap.
- **Change log.** One UTC Information line per set and per observed change.
- **Interlock (optional, off).** Block `tx.rigInterlock`, a decorator around the selected PTT controller; refuses every `KeyDownAsync` (all three call sites) when the rig state is stale or unknown, the power is above the cap, or the mode is not the required one.
- **UI (read-only).** Power and mode beside the dial; Settings → Radio Hardware gets the launch fields, the cap, the interlock and the launch state. No control window (step 2).
- **ADIF.** D2: `TX_PWR` is the rig's read-back (whole watts, state at most 5 s old) only when the typed field is empty; a typed value always wins.
- `VERSION` bumped (G9b); `REQUIREMENTS.md` FR-111 to FR-118 and a changelog row; the operator guide.

## Out of scope

The control window and any new button; output-power and SWR meters (step 2); a rig profile or data-driven rig definitions; any Hamlib source, header, library or binary in the repo or in a package (the operator installs Hamlib); changes to `SerialCat`; `native/` and the decoder (no shim bump); WSJT-X settings (never touched).

## Era

Not a decoder change. With every new setting at its default the daemon behaves as the build before this change (T11, T13).
