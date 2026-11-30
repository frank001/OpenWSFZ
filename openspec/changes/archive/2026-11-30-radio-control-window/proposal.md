**User-facing:** yes (a new "Radio" window with Transmit and Receiver tabs; nothing changes on the wire or on screen until a window is open, and the button is enabled only with CAT enabled and the `rigctld` link)

## Why

Issue #252, step 2. Step 1 (PR #321, v1.4, FR-111 to FR-118) put the radio's power and mode on the page, a power cap and an optional interlock behind `rigctld`, and the set endpoints behind the API only. The Captain's comment of 2026-10-25: "radio control should be a button on the main gui that opens a new iframe with the controls, tabulated, just like the settings page ... only enabled when a valid radio configuration is specified in the settings page for Radio Hardware." Step 2 builds that window.

Authority: the Captain, 2026-10-25 (the comment), and 2026-11-30 ("spec step 2"; in the Architect's window, answering which tabs: **Transmit and Receiver**; Tuner and VFO/split/band stay out). Spec: Architect `qa/rr-study/2026-11-30-1802-architect-to-qa-spec-252-step2-radio-control-window.md` (`arch/radio-control-252-step2`, `ee35e225`), with QA's (k) review amendments in `qa/rr-study/2026-11-30-1810-qa-k-review-252-step2.md`.

🔴 **NFR-019 binds every artefact of this change** (`REQUIREMENTS.md:342`): no transceiver maker or model name anywhere (code, identifiers, comments, UI text, tests, test data, OpenSpec, docs). Hamlib and its tokens (`STRENGTH`, `PREAMP`, `RFPOWER_METER`) may be named.

## What Changes

- **Capabilities.** The `\dump_caps` parser also reads every level name with its range (whole tokens), the function names, and the `Preamp:` and `Attenuator:` lists.
- **A core allow-list of controls.** Transmit: RF power and mode (step 1's endpoints), the keyed state, output power, SWR, ALC (meters, read only while keyed). Receiver: S-meter (read only while not keyed), preamp, attenuator, noise blanker, noise reduction, AF gain, RF gain. Every other Hamlib level or function is ignored even when the radio lists it.
- **Reads only while a window is open.** `GET /api/v1/rig/controls` renews a 5 s lease; with no lease the polling is exactly step 1's.
- **API.** `GET /api/v1/rig/controls`, `POST /api/v1/rig/level`, `POST /api/v1/rig/func`; every set is validated by the daemon and read back.
- **The window.** `web/radio.html` + `web/js/radio.js`, opened in a modal dialog from a "Radio" link beside Settings, copying the Settings iframe pattern; tabs Transmit and Receiver; every value shown is one the radio read back.
- `VERSION` bumped (G9b); `REQUIREMENTS.md` FR-119 to FR-122 and a changelog row; the operator guide.

## Out of scope

The Tuner tab (a tune start transmits a carrier) and VFO/split/band; mic gain, compressor, VOX, monitor and any other control outside the allow-list; sharing the radio with other programs through `rigctld`; calibration of the meters against a wattmeter; a non-modal panel; `native/` and the decoder (no shim bump); changes to the cap, the interlock, D1 and D2 of step 1.

## Era

Not a decoder change. With no window open the daemon's CAT traffic is byte-for-byte step 1's (T-S3).
