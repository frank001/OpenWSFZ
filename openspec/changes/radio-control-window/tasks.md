## 1. Tests first (Developer; the scripted fake `rigctld` of step 1, no radio and no Hamlib needed; no sleeps or fixed delays, TESTING_STRATEGY §11; test names `FR-nnn: Tx ...` with the colon right after the ID, Gate G3 reads nothing else)

- [ ] 1.1 T-S1 caps parse: a dump with `RF(`, `RFPOWER(`, `RFPOWER_METER(`, `RFPOWER_METER_WATTS(`, `Preamp: 10dB 20dB`, `Attenuator: 12dB`, `Get functions: NB NR`; and one with a malformed level line.
- [ ] 1.2 T-S2 allow-list: caps also list `MICGAIN`, `COMP`, `VOX`, `TUNER`; none is exposed by `/rig/controls`; `POST /rig/level {MICGAIN}` gives 422 `not-allowed` and the fake received no command.
- [ ] 1.3 T-S3 no lease: no `/rig/controls` call for 10 polls; the fake receives exactly step 1's per-poll commands in step 1's order (compare with step 1's recorded command list, not a re-typed one); no `power2mW` range conversion is sent.
- [ ] 1.4 T-S4 lease reads: the sequence of the spec scenario on a fake clock (a lease, 6 polls not keyed, 2 keyed, the lapse).
- [ ] 1.5 T-S4b range conversion (QA amendment B1): `minWatts`/`maxWatts` null on the first `GET`, set after the first lease poll, converted again after a mode change and after a band change, never converted with no lease.
- [ ] 1.6 T-S5 PTT latency with meters: keyed, lease held, each meter read parked 400 ms on a gate; key-up requested mid-poll; `\set_ptt 0` reaches the fake within one command time plus 100 ms.
- [ ] 1.7 T-S6 sets: `PREAMP 10`, `PREAMP 15` (`not-a-step`), `ATT 12`, `AF 1.5` (`out-of-range`), `NB on`, and `PREAMP 10` while keyed; each 4xx sends no command; each 200 carries the read-back; a wrong-typed `on` is 400.
- [ ] 1.8 T-S7 read failure: the fake errors on `STRENGTH`; the field is null for that poll, counted, the link stays up, no failure-path line.
- [ ] 1.9 T-S8 `SerialCat`: `/rig/controls` is `canReport: false`; no extra command; the button rule disables it.
- [ ] 1.10 T-S9 JS (the repo's `node --test web/js/*.test.js`): the S-unit conversion (-54, -6, 0, 20, and a value below -54), the button enable rule over the four combinations, hiding a tab with nothing supported.
- [ ] 1.11 T-S11 the log (QA amendment B2): a level set and a func set each write one UTC `Z` line with source `api`, the name, the requested value, the read-back and the outcome; the extra poll reads write no line.
- [ ] 1.12 T-S10 regression: the step-1 rig suites (T1 to T19) and the existing CAT, PTT, WebApp and web suites unchanged and green (state each "Passed: N").

## 2. Implementation (Developer)

- [ ] 2.1 `RigCapabilities` extension and parser (`RigctldConnection.RigControl.cs`); the allow-list table in one place; `IRigControl` gains the generic level and func read and set.
- [ ] 2.2 The lease, the lease-gated poll plan (meters by keyed state, S-meter, the receiver set cadence, the range conversion under B1), the per-control store, `GET /api/v1/rig/controls`.
- [ ] 2.3 `POST /api/v1/rig/level` and `/rig/func` with validation, read-back and the B2 log line.
- [ ] 2.4 `web/radio.html`, `web/js/radio.js` (+ its `*.test.js`), the "Radio" link in `web/index.html`, the dialog and the enable rule in `web/js/main.js` (copy the Settings pattern, do not fork its logic), styles.
- [ ] 2.5 Docs: `docs/cat-control-operator-guide.md` (a short brand-neutral section on the window: what greys out and why; no maker or model); `REQUIREMENTS.md` FR-119 to FR-122 and a changelog row (FR-119 capabilities and allow-list; FR-120 lease and polling; FR-121 API; FR-122 the window); `VERSION`; traceability anchors.
- [ ] 2.6 No `native/` change and no shim bump.

## 3. Verification

- [ ] 3.1 Full unfiltered `dotnet test OpenWSFZ.slnx`; `node --test web/js/*.test.js`; `openspec validate --all --strict`; `python tools/check_version_bump.py origin/main`; TraceabilityCheck over all test assemblies.
- [ ] 3.2 QA: HK-039 review record before any acceptance run; an NFR-019 grep of the whole diff (and the guide) for maker and model names.
- [ ] 3.3 QA: P0-station (read-only, the radio on in receive, daemon stopped, no set, no PTT): the reply of each receive read and of the three transmit meters in receive, on his radio.
- [ ] 3.4 QA: `python tools/pre_merge_check.py` from a clean checkout of the exact commit before any push (HK-006); the macOS result from the CI.
- [ ] 3.5 QA, on the Captain's go: the walkthrough V1 to V4 of the spec §5 (V4, the transmit meters, only with an antenna connected and his go; otherwise deferred like step 1's W4).
