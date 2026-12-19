# Development history

The phases and OpenSpec changes delivered so far, oldest first. The README links here so the project
overview stays short. For the current state of the work, open the [Programme Dossier](programme-dossier.md)
and the GitHub issues, not this table.

**The *Merged* column** is the date the change's OpenSpec folder was archived, which follows the merge by
hours to days, except where noted: `tx-ux-improvements` is its merge-commit date, `sub-feas` is the merge of
PR #196, `early decode` the merge of PR #208, `osd-sign-fix` the merge of PR #221, and `p17` is approximate (not
separately archived). Rows below `osd-sign-fix` give the merge date of the pull request.

| Phase | Deliverable | Merged | State |
|---|---|---|---|
| p0 — Foundation | Build pipeline, CI quality gates, tooling | 2026-05-19 | ✅ merged |
| p1 — Walking skeleton | Daemon, embedded web server, WebSocket | 2026-05-20 | ✅ merged |
| p2 — Audio config | Device enumeration, JSON config, Settings REST round-trip | 2026-05-20 | ✅ merged |
| p3 — Web frontend | Dark-theme UI, Settings page, real-time waterfall | 2026-05-20 | ✅ merged |
| p4 — Audio pipeline | PCM capture (WASAPI / arecord / sox), STA threading fix | 2026-05-21 | ✅ merged |
| p5 — FT8 decoder | Cycle framer, spectrum analyser, initial decode pipeline | 2026-05-29 | ✅ merged |
| p6 — File logging | Per-session log files, retention, log-level config | 2026-05-28 | ✅ merged |
| p7 — Device display name | Friendly device names; legacy config migration | 2026-05-28 | ✅ merged |
| p8 — FT8 decode performance | kgoba/ft8_lib (a submodule at the time; since vendored), P/Invoke shim, SNR calibration | 2026-05-28 | ✅ merged |
| p9 — Decode logging | all.txt-style per-cycle decode log | 2026-05-31 | ✅ merged |
| p10 — Ground truth | Replay harness; G6 gate; WSJT-X corpus recovery-rate test | 2026-05-31 | ✅ merged |
| p12 — ft8_lib port | Production P/Invoke decoder; full UAT-01 sign-off | 2026-05-30 | ✅ merged |
| p13 — Cross-platform decoder | libft8.so (Linux x64) + libft8.dylib (macOS ARM64) | 2026-05-30 | ✅ merged |
| p14 — Decode start/stop | FR-017: controlled decode lifecycle; CancellationToken wiring | 2026-05-31 | ✅ merged |
| p15 — Iterative subtraction | Spectrogram-domain second-pass decoder; 69.1% recovery rate | 2026-05-31 | ✅ merged |
| p16 — CAT control | `IRadioConnection` abstraction; `SerialCatConnection`; `RigctldConnection`; `CatPollingService`; CAT config section; Settings CAT UI and status-bar indicator | 2026-06-03 | ✅ merged |
| p17 — Settings UX & freq persistence | Tabbed Settings page; serial port enumeration; three-tier effective-frequency resolution; dial frequency persisted across restarts (FR-035–FR-039) | ≈ 2026-06-04 | ✅ merged |
| p18 — Settings dirty state | "Unsaved changes" badge and breadcrumb/browser navigation guard (FR-040, FR-041) | 2026-06-03 | ✅ merged |
| p19 — Frequency management | Configurable FT8 frequency list; `FrequencyStore`; REST tune endpoint; dial-frequency selector on main page (FR-042–FR-045) | 2026-06-05 | ✅ merged |
| p20 — FA digit width | Self-calibrating digit-width computation in `SerialCatConnection` FA tune command | 2026-06-05 | ✅ merged |
| ft8-qso-answerer-v1 — FT8 TX & QSO answerer | FT8 TX pipeline (native encode, GFSK synthesis, WASAPI playback); `IPttController` abstraction; QSO answerer state machine (auto-answer CQ, 6-message exchange, retry, watchdog, operator abort); ADIF 3.x log writer; `tx` config section; Settings TX fields | 2026-06-15 | ✅ merged |
| tx-ux-improvements — TX UX & config hardening | D-TX-002: config bounds enforced at four layers (HTML, JS, API, config-load) with `Math.Clamp` backstop; `RetryCount = 0` means unlimited retries; FR-UX-002: abort reasons surfaced in scrolling TX history panel; UI-001: obsolete "Enable auto-answer" toggle removed; `ITxEventBus` interface extracted for daemon-level unit testing | 2026-06-24 | ✅ merged |
| gui-tx-panel — main-page TX control | TX enable/disable and live state moved onto the primary page; no longer activated by a Settings toggle or confirmed only via logs | 2026-06-25 | ✅ merged |
| qso-caller — Call CQ origination | `QsoCallerService`: the station can now originate CQ calls, not only answer them — completing both FT8 TX roles | 2026-06-26 | ✅ merged |
| qso-log-dialog — pre-log confirmation | WSJT-X-style confirmation dialog at final transmission; enrich (name, TX power, comments) or discard before the ADIF record is written | 2026-06-27 | ✅ merged |
| decoder-settings-page — live OSD tuning | The three D-009 OSD gate parameters (`K_MIN_SCORE_PASS2`, `OSD_CORR_THRESHOLD`, `OSD_NHARD_MAX`) exposed as live-configurable settings — false-positive/sensitivity trade-off tunable without a native rebuild | 2026-07-02 | ✅ merged |
| lan-remote-access — LAN + passphrase auth | Kestrel bind-address selectable via config; `LanBindPolicy` + `PassphraseAuthPolicy` (`X-Api-Key` / `?key=`); login page; Remote Access settings section. Loopback always trusted; internet exposure out of scope | 2026-07-02 | ✅ merged |
| f-002 — callsign-structure region lookup | Shape-aware callsign parsing and region/entity lookup surfaced to the operator | 2026-07-04 | ✅ merged |
| f-001 — hashed-callsign resolution | Session-scoped 22-bit hash table resolves nonstandard/compound callsigns (`PJ4/Q1ABC`, special-event calls) announced once via a Type 4 message and later referenced by hash | 2026-07-05 | ✅ merged |
| f-003 — AP-assist for nonstandard callsigns | AP-assisted decode of nonstandard callsigns (Gap B) building on the f-001 hash table | 2026-07-05 | ✅ merged |
| f-004 — operator visibility | Native shim ABI version exposed in the UI; TX/Call-CQ button visual states (armed vs transmitting); log viewer (Settings Logs tab + standalone full-log page); waterfall display modifiers | 2026-07-05 | ✅ merged |
| gridtracker-udp-reporting — external reporting | Speaks the WSJT-X UDP network protocol so GridTracker2, JTAlert and similar tools can plot spots and log QSOs; inbound Reply is opt-in, while Halt Tx is always honoured as a safety path; multiple simultaneous targets; off by default. Later: a leader/follower role lets two running instances present as a single connection | 2026-07-12 | ✅ merged |
| remote-daemon-restart — restart from the UI | `POST /api/v1/system/restart` restarts the daemon in place, so settings that only apply after a restart (PTT method, LAN bind) can be applied from a remote browser | 2026-07-15 | ✅ merged |
| daemon-background-mode — detached daemon | `--background` starts the daemon detached from its console so the terminal can be closed | 2026-07-16 | ✅ merged |
| cat-tx-ptt — transmitter keying | Operator-selectable PTT method (`AudioVox` default, `CatCommand`, `SerialRtsDtr`) with a hard watchdog ceiling and guaranteed release on exception, dispose and shutdown paths | 2026-07-18 | ✅ merged |
| engage-window — late-click engage | A manual engage fires whenever the cycle phase is right and stops at the window boundary if the click was late, instead of deferring a whole cycle | 2026-07-15 | ✅ merged |
| engagement-target-validation — TX target gate | A decoded token that is not a plausible callsign is refused as a TX target (checked against the region prefix table when real region data is loaded) | 2026-07-18 | ✅ merged |
| qso-transcript-panel — QSO transcript | The TX panel shows the actual messages of the live QSO, so the thread is not lost when a decode-panel filter hides the rows | 2026-07-18 | ✅ merged |
| cycle-audio-archive — per-cycle recordings | Optional `.wav` capture of each 15-second receive window (`Off` default, `All`, `Decoded`, `NoDecodes`), in WSJT-X-compatible 12 kHz mono 16-bit PCM | 2026-07-26 | ✅ merged |
| capture-stall-detection-unattended — unattended capture watchdog | Capture health is evaluated by one daemon-lifetime loop, independent of any connected browser, so a silent capture stall on an unattended run is noticed; `GET /api/v1/status` and the WebSocket status carry live, non-latching data-flow fields, and `audioActive` means the same thing on every surface (FR-067 to FR-069) | 2026-09-27 | ✅ merged |
| capture-device-reresolution — a stale audio device heals itself | A Windows endpoint ID that changed after a replug or driver reset is re-resolved by its friendly name before every automatic capture start; automatic restarts use a bounded backoff and never give up; the status endpoint reports the recovery state; enumerated devices report whether they are available (FR-070 to FR-073) | 2026-09-27 | ✅ merged |
| config-save-preserves-unsent-settings — a save never resets a setting | `POST /api/v1/config` applies the request as an overlay on the stored configuration: a key the request does not send keeps its value at any depth, so an unrelated Settings save cannot silently reset, for example, the cycle audio archive; every save logs the paths it changed (FR-074, FR-076) | 2026-10-01 | ✅ merged |
| sub-feas — residual-decode subtraction | An additional decode pass that subtracts the decoded signals and decodes what they were hiding, with a configurable worker count; the normal decode is shown first and the pass's extra decodes follow as a second batch. Built behind a flag, then **on by default since v0.54** with a one-time migration of existing installs (FR-077, FR-082) | 2026-10-01 | ✅ merged |
| early decode (#122 step 4) | A decode of the first part of each window that runs about 2 s before the window ends, so rows reach the decode panel sooner. Early rows are marked *early* and are replaced by the final row when the full decode agrees, or stay marked *unconfirmed* when it does not. **Panel only**: nothing early is written to ALL.TXT, sent over UDP, used by the QSO automation or archived. **On by default** (the Captain's decision of 2026-10-04); to turn it off untick *Show early decodes* in Settings, Advanced Decoder Settings, or set `decoder.earlyDecodeEnabled` to `false` (FR-083) | 2026-10-04 | ✅ built, on by default |
| third decode pass, *Deep* (#240 step 1) | One more subtract-and-decode round after the residual pass, published as a third batch of decodes and sharing the 13 s cycle budget. **On by default** (the Captain's decision of 2026-10-19): `decoder.decodingDepth` is `Deep` unless the key says `Normal`, which is the decoder as it was before the third pass existed. Config file or API only, no Settings-page control yet | 2026-10-19 | ✅ built, on by default |
| coherent fallback (COH-FALLBACK, A' step 4) | After the ordinary passes, a coherent-extraction fallback tries to decode weak signals the ordinary decode missed; its decodes appear as an extra batch (batch 4 on Deep, batch 3 on Normal). **On by default** (the Captain's decision of 2026-10-22): `decoder.coherentFallbackEnabled` is `true` unless the key says `false`, which is the decoder as it was before the fallback existed. It has an effect only while subtraction is enabled. Turn it off with the *Coherent fallback* box in Settings, Advanced Decoder Settings, or set `decoder.coherentFallbackEnabled` to `false` | 2026-10-22 | ✅ built, on by default |
| late decodes used in a QSO (answerer and caller) | A station heard only in the residual or third decode pass (batch 2 or 3) now counts as heard by the QSO automation: it can answer a late CQ, advance a QSO on a late report or RR73, and abort when the partner is heard working someone else. A late decode is never counted as a missed response. Its reply goes out at once if it can still start whole (within 2.36 s of the slot start); otherwise it is held and sent in the next slot of the same parity, about one FT8 round later. An external reply can name a late-pass station too (the Captain's requirement of 2026-10-19) | 2026-10-19 | ✅ built |
| osd-sign-fix (#215) — correct the OSD fallback's input sign | The ordered-statistics fallback read its soft decisions with the opposite sign to the extractor and belief propagation, so every OSD accept since shim 20260025 was a chance CRC hit. The fix gives OSD and its acceptance gate the same corrected array; a process-global switch (replay use only, not configurable) restores the old behaviour for A/B measurement. A correctness fix, **not** a decode-rate lever. The OSD gate cap (`nhard`) had been set on the inverted output, so it was re-derived on the corrected one: calibration chose 24, and **`decoder.osdNhardMax` now defaults to 24** (valid range [24, 100], an existing install's 40 migrated once, FR-085). Decision replay on 860 cycles of a different 40 m night: **F-GO, +0.208 pp [+0.117, +0.326]** of WSJT-X's decodes (about one extra decode per 16 cycles), SNR reporting unchanged; replay, one band, not measured live (FR-084, FR-085; shim 20260060; deployed on the station 2026-10-09 14:01:15Z, which starts a new data era) | 2026-10-09 | ✅ merged (PR #221) |
| plausibility filter forms (#226-#228) | `PREFIX/CALL`, `CQ <mod> <call>` and `CALL CALL R GRID` messages are no longer rejected (v0.57) | 2026-10-10 | ✅ merged |
| GUI state kept (#212) | The main page keeps its state through a window resize and a visit to Settings (v0.58) | 2026-10-16 | ✅ merged |
| Linux capture hardening | Lost capture audio made visible; a larger `arecord` pipe and a pinned period (#239, #241) | 2026-10-17 | ✅ merged |
| external reporting fixes | One OS-assigned UDP socket; the inbound Reply parsed with the real wire layout (v0.60, v0.61) | 2026-10-23 | ✅ merged |
| late-start time alignment (#259) | A late transmission skips the start of the clip so it stays time-aligned (v0.62) | 2026-10-24 | ✅ merged |
| coherent multi-set | The coherent fallback tries more bit-metric sets (v0.63) | 2026-10-25 | ✅ merged |
| PSK Reporter upload (#262) | Opt-in upload of the station's own decodes (v0.64) | 2026-10-26 | ✅ merged |
| one pipeline owner (#266) | One owner for the capture pipeline; decoding off means off (v0.65) | 2026-10-26 | ✅ merged |
| coherent fallback tuning | Audio-source key; gated-out residual rows; late subtraction round (v0.66 to v0.68) | 2026-10-31 | ✅ merged |
| RF4 and L1' default on | Ungated residual rows and the late round on by default (v0.69) | 2026-11-09 | ✅ merged |
| CQ-AP, residual candidates | CQ a-priori decoding and a third coherent run, both default off (v0.70, v0.71) | 2026-11-12 | ✅ merged |
| cross-cycle templates (XC-BUILD) | Messages heard earlier are tested as templates; shipped default off | 2026-11-14 | ✅ merged |
| v1.0 | First milestone: confirmed two-way contacts over RF | 2026-11-24 | ✅ merged |
| lean decoder (DR-2, DR-3) | A new single-pipeline decoder, the default from v1.1 | 2026-11-26 | ✅ merged |
| lean decode-rate levers | Fit from payload, a round after the cross-cycle stage, a finer candidate grid (#300, #302, #304) | 2026-11-28 | ✅ merged |
| QSO-AP and waterfall time axis | A-priori decoding with the two calls of a QSO; selectable waterfall time scale (#306, #310; v1.2) | 2026-11-28 | ✅ merged |
| classic decoder removed | Lean is the only decoder (v1.3); cheaper signal fit and a new cross-cycle threshold follow | 2026-11-29 | ✅ merged |
| radio control (#252) | Optional Hamlib `rigctld`: RF power and mode, power cap, interlock, Radio control window (v1.4, v1.5) | 2026-11-30 | ✅ merged |
| QSO repeat and controls (#313, #314) | Automatic RR73 re-send, duplicate-save guard, resend last (v1.6) | 2026-11-30 | ✅ merged |
| early decode on lean, phone layout (#327, #309) | Decodes before the slot ends; a phone layout with every screen in step (v1.7) | 2026-12-05 | ✅ merged |
| partial-signal subtraction (#328) | Signals only partly inside the window are subtracted too (v1.8) | 2026-12-05 | ✅ merged |
| transmit safety | Transmit switch, serial CAT PTT, CAT failures shown on the page (v1.9) | 2026-12-05 | ✅ merged |
| palettes and UI | Colour palette editor with shipped palettes; validator and restart-link fixes (v1.10) | 2026-12-06 | ✅ merged |
| DXpedition and RTTY Roundup decode (#225) | Message types 0.1 and 3 are decoded | 2026-12-06 | ✅ merged |
| T1-ROUND0 | Round 0 publishes the rows a gate used to drop, on by default | 2026-12-06 | ✅ merged |
| Hound mode (#225), RTTY multipliers (#343) | Operate as a Hound (v1.14) | 2026-12-07 | ✅ merged |
| start disarmed (#354) | Every daemon starts with transmit disarmed; a rig set/poll race fixed (v1.15) | 2026-12-11 | ✅ merged |
| decode callsign filter | A text filter in the waterfall bar (v1.16) | 2026-12-11 | ✅ merged |
| Hound mode UI | Fox rows, click to call, worked tag (v1.17) | 2026-12-12 | ✅ merged |
| START-CUT retry (#347) | A second attempt for strong signals whose start is missing, on by default (v1.18) | 2026-12-12 | ✅ merged |
| OSD-RESCUE (#347) | A second-order OSD for strong candidates that fail, published only for calls already heard, on by default (v1.19) | 2026-12-13 | ✅ merged |
| OSD-WEAK (#362) | One order-2 OSD for weak candidates that fail, behind the same gate, on by default (v1.20) | 2026-12-13 | ✅ merged |
| OSD-ACT | Only ordered-statistics rows that pass a live pair or grid test act; the rest are hidden by default (v1.21) | 2026-12-13 | ✅ merged |
| decode path log | `decode-paths.csv` records which part of the decoder delivered each row (v1.22) | 2026-12-13 | ✅ merged |
| OSD-RESCUE3 | An order-3 OSD on the rescue of strong candidates, on by default (v1.23) | 2026-12-14 | ✅ merged |
| NOISE-HUM (#375) | Live capture level and mains-hum read-out with a hum alert, and `noise-levels.csv` beside ALL.TXT (v1.24) | 2026-12-16 | ✅ merged |
