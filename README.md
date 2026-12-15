# OpenWSFZ

An open-source, cross-platform, AGPL-3.0-licensed weak-signal amateur-radio
application for amateur radio operators. Version 1.x covers FT8 only; the other
WSJT-X family modes (FT4, JT9, JT65, WSPR, and related) are goals for later
versions, not features of the current release. The plan, with FT4 and then WSPR
first, is in [`docs/multi-mode/PLAN.md`](docs/multi-mode/PLAN.md).

## Project intent

- **For amateur radio operators**, as a flexible alternative for existing software.
- **Cross-platform** (Windows, Linux, macOS).
- **AGPL-3.0-licensed.** Clean-room implementation derived from public protocol
  specifications. No code, algorithms, or assets are taken from the GPL-3.0
  WSJT-X or JS8Call source trees — this engineering rule is independent of, and
  unaffected by, the project's own licence.
- **Spec-driven and incrementally delivered**: every behavioural change goes
  through a written proposal ([OpenSpec](openspec/)) before implementation.

## Status

> **Pre-release — source only.** No binaries are distributed yet.
> The current release is **v1.24**. v1.0 marks the project's first milestone:
> the software completes confirmed two-way contacts end-to-end over RF
> (RX + CAT rig control + TX on-air), and has done so routinely on the
> author's station since mid-2026. v1.0 scope: FT8 receive and transmit,
> CAT rig control, a web UI (loopback or passphrase-protected LAN),
> single operator. Internet-facing operation and the wider mode menu
> remain deferred beyond v1.0.
>
> <sub>The version above is sourced from the root [`VERSION`](VERSION) file and
> CI-checked (gate G9) — do not hand-edit it here; edit `VERSION` instead.</sub>

### 📡 Start here: the [Programme Dossier](docs/programme-dossier.md)

**[`docs/programme-dossier.md`](docs/programme-dossier.md) is the single continuity record for
this project** — current state, the full defect register, every investigated angle and *why it
closed*, standing prohibitions, open decisions and the ranked improvement set. If you are picking
this project up, resuming after a break, or about to propose decoder work, read it first: several
of the obvious avenues are already closed by measurement, and the dossier says which.

> **Currency.** The dossier was compiled **2026-08-27** and **fully refreshed 2026-12-12**; its decoder sections are
> updated with every decoder ruling, result or release. Its measured figures are labelled with their run and are not
> re-measured on each update. It is a navigational document: where a dated report under [`qa/`](qa/) disagrees with it,
> the report is authoritative for its own run. For anything newer, follow the open GitHub issues (in particular
> [#3](https://github.com/frank001/OpenWSFZ/issues/3)) and the dated reports under `qa/`.

The development phases to date are merged (the latest release is v1.18, 2026-12-12).
FT8 decoding **and transmitting** are fully functional against live audio and recorded fixtures, and a complete
automated six-message FT8 QSO exchange has been validated via VoiceMeeter software loopback.

The phase-by-phase delivery table, with merge dates, is in [`docs/development-history.md`](docs/development-history.md).

## Decoder Measurement System Analysis (Gage R&R)

> **Note.** Results are not tabulated here: they change every sweep. For the current standing of
> the study — and of the decode gap it measures — see the [Programme Dossier](docs/programme-dossier.md).

OpenWSFZ runs a continuous **Gage R&R / Measurement System Analysis** against WSJT-X to
quantify decoder quality across four dimensions:

| Scenario | What is measured | Method |
|---|---|---|
| **S1** SNR ladder | How accurately and consistently does each app report signal-to-noise ratio? | Crossed two-way ANOVA; %GR&R and ndc vs defined tolerance |
| **S1b** Low-SNR threshold | At what SNR does each app stop decoding? | Attribute decode-rate study at −24 to −15 dB |
| **S2** Frequency sweep | Reported audio frequency accuracy and consistency | %GR&R vs ±50 Hz tolerance |
| **S3** DT offset | Reported timing accuracy and consistency | %GR&R vs ±1.5 s tolerance; DT convention correction applied |
| **S4/S5** Density & noise | Decode detection and false-positive rate | Attribute Agreement Analysis; Cohen's κ |
| **S7** Compounding | Co-channel / pileup recovery | Informational; per-overlap-family recovery rates |

The harness is fully decoupled from OpenWSFZ source: it shares no assemblies and interacts
only with a shared virtual or loopback audio device (**VB-CABLE** on Windows, an ALSA loopback
on Linux) and the two applications' `ALL.TXT` log files. Signals are synthesised by an independent clean-room FT8 encoder (text → tones
→ PCM) so that truth is exactly known for every trial. Each trial draws a fresh seeded
noise realisation, giving non-zero repeatability variance.

The full batteries are under
[`qa/rr-study/results/`](qa/rr-study/results/); the most recent is
[`2026-09-23-5f17b43`](qa/rr-study/results/2026-09-23-5f17b43/report.md) (a `decoding_improvement` build, not `main`: its report header says so). Read that report and the
[Programme Dossier](docs/programme-dossier.md) for the current standing.

See [`qa/rr-study/STUDY-SPEC.md`](qa/rr-study/STUDY-SPEC.md) for the full study design
and [`qa/rr-study/RUNBOOK.md`](qa/rr-study/RUNBOOK.md) for the operating procedure.

**Linux.** The S1–S8 battery also runs unattended on Linux (first run 2026-10-11): see
[`qa/rr-study/linux/README.md`](qa/rr-study/linux/README.md) for the host requirements, the
launcher, and the WSJT-X 2.7.0 build used as the appraiser (the install is checked by decoding a
canary signal before any battery starts). A Linux run is a **separate series** from the Windows
sweeps, never pooled with them, and its report states which audio chain it ran on: ALSA's
default rate converter lowers the SNR OpenWSFZ reports by about 4.5 dB (issue
[#234](https://github.com/frank001/OpenWSFZ/issues/234)), so a run on the default chain and a run on a
corrected chain are different readings.

**Off-air reference set (in preparation).** A frozen corpus of recorded 15-second cycles with both
applications' recordings and live `ALL.TXT` files, drawn by band and time of day, is replayed
through the decoder to give build-to-build numbers on real signals. It is built and verified
(`qa/rr-study/refset/`); the replay harness lives in
[`qa/rr-study/refset/harness/`](qa/rr-study/refset/harness/README.md). No results are published
here: the first run has not been made.

---

## Decode rate versus WSJT-X

The old v0.10–v0.21 comparison table was removed: it was a June snapshot, and its OSD-attributed figures predate
the correction in issue [#215](https://github.com/frank001/OpenWSFZ/issues/215). The current standing is in issue
[#3](https://github.com/frank001/OpenWSFZ/issues/3) and the [Programme Dossier](docs/programme-dossier.md) (mind its compile date).

## What works today

- **Daemon** starts, emits a welcome banner, and serves the UI at
  `http://127.0.0.1:8080` (port is configurable).
- **FT8 decoding** is fully operational: the daemon decodes received signals
  each 15-second cycle and logs messages in WSJT-X all.txt format.
- **FT8 transmit** — the daemon can encode and transmit FT8 messages via
  any WASAPI output device. Audio is synthesised in managed C# from native
  FT8 tone sequences (continuous-phase GFSK, 48 kHz, ±0.5 peak amplitude).
- **QSO answerer** — an automated state machine listens for decoded CQs and
  conducts the full six-message FT8 exchange (answer → signal report →
  roger report → RR73/RRR → 73). Configurable retry count (default 3; set to 0
  for unlimited) and watchdog timer (default 4 minutes). Operator abort is
  available via `POST /api/v1/tx/abort`. State is exposed via
  `GET /api/v1/tx/status` and pushed in real time over WebSocket. Abort reasons
  (watchdog timeout, operator abort, retry exhaustion, partner busy, internal
  error) are surfaced in a scrolling TX history panel in the UI. Validated via
  VoiceMeeter software loopback against WSJT-X (three complete QSOs logged).
- **QSO caller (Call CQ)** — beyond answering, the station can originate CQ
  calls via `QsoCallerService`, completing both FT8 TX roles. TX is enabled,
  disabled, and monitored directly from the main page, with button visual
  states distinguishing "armed but idle" from "transmitting now".
- **Hound mode (working a DXpedition Fox), v1.17** — a decode that is a DXpedition (FT8
  DXpedition mode, type 0.1) message is **marked "Fox"** in the decode list (a badge, a
  tooltip and an amber row, in all four shipped palettes; RTTY Roundup rows, plain CQs
  and ordinary messages are not marked). Set the TX offset to 1000 Hz or higher and
  **double-click a marked Fox row** (on a phone: tap it and choose "Call this Fox"): that
  starts Hound mode and the call in one step, and Hound mode **switches itself off when
  that call ends**, however it ends. A refused click (an offset below 1000 Hz, for
  example) shows its reason and leaves Hound mode off. A Fox row with the badge "worked"
  is already in your log on this band; a Fox counts one QSO per band, so the daemon asks
  before calling it again (FT8 only: FT4 will need band and mode). Hound mode, however it
  was started, also switches off after a **completed QSO** with a Fox (the Fox's `RR73`),
  without waiting for the log dialog. After the Fox has sent its report, a double-click
  that would leave the QSO asks first, and a double-click on the same Fox changes
  nothing. While a click-started call is still on, double-clicking an ordinary decode
  (for example a CQ) ends Hound mode and answers it as usual (provisional rule). To call a
  Fox that you see only as a CQ, tick the Hound mode switch and double-click its CQ. The
  switch itself is hidden on the main page while Hound mode is off, unless **Settings →
  General → "Show the Hound mode switch on the main page"** is ticked (stored in the daemon
  config); while Hound mode is on the switch and a notice are always shown. Hound mode is
  off after every daemon start. The **first call is always a whole transmission**: picked
  later than 2.36 s into one of your slots, it waits for the start of your next slot
  (up to 30 s) instead of going out with its beginning cut off. The station calls the Fox up to 4 times in the
  opposite period; when the Fox reports, it answers on the Fox's audio frequency
  (at most 3 times, repeats moved 300 Hz), and logs the QSO when the Fox's `RR73`
  arrives. No `73` is sent. **Abort TX** or switching Hound mode off stops it.
  There is no rig split, so the report goes out low in the audio passband: keep
  ALC at zero. A Fox that uses **SuperFox** (WSJT-X 2.7 and later, a different
  waveform) is **not** decoded, so a Hound does not see it at all. Running as the
  Fox is not supported, and your own callsign must be a standard one.
- **ADIF logging with pre-log dialog** — at the final transmission a WSJT-X-style
  confirmation dialog opens, allowing the operator to enrich the entry (name,
  TX power, comments) or discard an unintended QSO before the record is written.
  A confirmed QSO appends one ADIF 3.x record to `ADIF.log` (beside `ALL.TXT`),
  with correct `TIME_ON`/`TIME_OFF` in `HHMMSS` format, ITU band derivation
  from dial frequency, and graceful handling of write failures.
- **Nonstandard-callsign resolution** — a session-scoped 22-bit hash table
  resolves nonstandard/compound callsigns (`PJ4/Q1ABC`, special-event calls)
  announced once via a Type 4 message and later referenced by hash, with
  AP-assisted decode and shape-aware callsign/region lookup surfaced to the
  operator.
- **LAN remote access** — the web UI can bind to the local network behind a
  shared passphrase (`X-Api-Key` header for REST, `?key=` for WebSocket), with
  a login page and a Remote Access settings section. Loopback origins are always
  trusted; internet exposure is out of scope for v0.x.
- **Callsign filter for the decode list (v1.16, FR-165)** — a text box in the bar under the waterfall.
  Type a callsign, or part of one (`Q3FOX`, `3FO`, `/P`, a prefix), and the list shows only the decodes in
  which a word contains it (case ignored; `<` `>` and a trailing `;` do not count). Every word counts, so a
  station's CQ, the messages to it and the hashed `<Q3FOX>` form all show, and a grid (`AB12`) or `73` typed
  into the box matches too. Decodes that name **your own call** are always shown. The `×` in the box and the Esc
  key clear it; with the waterfall collapsed on a phone a `Filter: … ×` chip above the list shows that it is
  on. It is combined with the column filter (a row must pass both), applies to rows already on screen, and
  **only changes what you see**: auto-answer, the caller, Hound mode, the QSO transcript and logging do not
  change. The text is kept per browser tab (a reload keeps it; a new tab or another device does not).
- **Log viewer** — decode and daemon logs are viewable in-app via a Settings
  Logs tab (newest-first tail) and a standalone full-log page; the native shim
  ABI version is surfaced in the UI for diagnostics.
- **Live decoder tuning** — the three OSD gate parameters
  (`K_MIN_SCORE_PASS2`, `OSD_CORR_THRESHOLD`, `OSD_NHARD_MAX`) are configurable
  at runtime from the Decoder settings page, so the false-positive/sensitivity
  trade-off can be adjusted without a native rebuild.
- **Corrected OSD fallback (#215)** — since shim `20260060` (merged 2026-10-09) the ordered-statistics fallback
  receives its input in its own sign convention; before, every OSD accept was a chance CRC hit. With it,
  `decoder.osdNhardMax` defaults to **24** (valid range [24, 100]); an existing install that stored 40 is
  migrated to 24 once the first time this version starts (one line is logged). To use another value, set it
  in the Decoder settings and save; the choice then persists. Validated on replay of one 40 m night (a small
  gain, about one extra decode per 16 cycles, and unchanged SNR reporting); not measured live.
- **The classic decoder was removed (v1.3)** — the lean decoder (one native call per cycle, then
  subtract-and-retry rounds) is the only decoder, as it has been the default since v1.1. The settings of the
  classic decoder (`engine`, `subtractionEnabled`, `subtractionMaxThreads`, `decodingDepth`,
  `coherentFallbackEnabled`, `coherentFallbackMultiSet`, `lateSubtractionRound`, `earlyDecodeEnabled`,
  `earlyDecodeCutSeconds`) and the Settings page's engine select and early-decode controls no longer exist.
  A config file that still holds them starts normally: the keys are ignored, one start-up line names them,
  and the next save writes none of them. The only way back to the classic decoder is an older build.
- **Decodes before the slot ends (v1.7)** — at 13 s of audio one extra first-round decode shows rows about 2 s
  before the slot ends. They are ordinary decodes (panel, `ALL.TXT`, UDP, PSK Reporter); the full decode at the end
  of the slot is unchanged and does not repeat them. A clicked row's reply is queued for your next transmit window,
  and the latest click wins. Settings: `decoder.partialPassEnabled` (default `true`) and
  `decoder.partialPassAtSeconds` (default `13.0`, range 12.0 to 14.5), also on the Settings page under Advanced
  Decoder Settings.
- **Weak-signal rescue rows act only when confirmed (v1.21)** — a decode from the ordered-statistics rescue is
  spotted and sent to external programs only if something heard earlier backs it up (the same two calls together
  within an hour, or the same grid from that station). The others are not shown; set
  `decoder.osdShowUnconfirmed` to `true` to see them, marked "unconf" and not clickable. Automatic QSOs take such
  a row only from the station they are already working.
- **Decode path log (v1.22)** — with `ALL.TXT` logging on, `decode-paths.csv` beside it says which part of the
  decoder delivered each row (and which weak-signal rows were held back), with no message text or callsigns.
  On by default; set `decodeLog.pathLog` to `false` to turn it off.
- **A deeper weak-signal rescue (v1.23)** — the ordered-statistics rescue of strong signals that failed now tries
  more alternatives. On by default; set `decoder.osdRescueOrder3` to `false` to turn it off. Its rows pass the same checks as
  the other rescue rows; `decode-paths.csv` labels those it alone could reach `OSD-RESCUE3`.
- **Level and mains hum in the status bar (v1.24)** — after the audio dot, `Level −46 dBFS · Hum +18 dB` for the last cycle, each with a
  60-minute trend line. The hum value turns the warning colour and gains a ▲ when each of the last four cycles is 10 dB or more
  above the median of the 30 minutes before them (no sound, no pop-up; no alert until 124 cycles are known on a band, and cycles
  in which you transmitted are left out). The numbers are the night report's, per cycle. With `ALL.TXT` logging on, `noise-levels.csv`
  beside it gains one row per cycle (numbers only; set `decodeLog.noiseLog` to `false` to turn the file off).
- **Signals at the edge of the slot (v1.8)** — a signal that starts before the 15 s window or ends after it is now
  subtracted too, so a weaker signal under it can be decoded, and the search starts about 2 s early instead of 1.6 s.
  In one replay of 400 busy cycles this gave 0.8 % more decodes. No setting.
- **Colours (v1.10)** — Settings has a Colours tab: edit the built-in palette or keep palettes of your own,
  with a live preview. The waterfall is green by default. See [docs/colour-palettes.md](docs/colour-palettes.md).
- **Transmit safety (v1.9)** — "Allow transmitting" in Settings stops every transmit path. CAT and PTT failures
  are said on the page, a refused transmission in words. A configured audio device that is unplugged is no longer
  cleared by a save, and a TX output device whose id changed is found again by name.
- **Self-healing audio capture** — capture health is watched by the daemon itself (no browser needed);
  a device whose Windows endpoint ID changed after a replug is re-resolved by its friendly name, and
  automatic restarts back off but never stop. `GET /api/v1/status` reports `dataFlowing`,
  `captureState` and the restart counters, so an unattended run can be checked from outside.
- **Settings saves never reset a setting** — a save changes only the keys it sends; each save logs
  the paths it changed.
- **External reporting** — optional and **off by default**: the daemon speaks the WSJT-X UDP
  network protocol (heartbeat, status, decodes, logged QSOs) to GridTracker2 and similar tools,
  to one or more configured targets. An inbound *Halt Tx* is always honoured as a safety path;
  an inbound *Reply* is acted on only if `honourInboundCommands` is enabled.
- **PTT methods** — `AudioVox` (default), `CatCommand` (over the CAT link; on a serial CAT link only for radios
  whose frequency reply has 9 digits, confirmed by read-back, or 11 digits, not confirmed) or `SerialRtsDtr`
  (a control line on a separate serial port), each with a hard watchdog ceiling so a stuck
  key-down cannot leave the rig transmitting.
- **Detached operation and remote restart** — `--background` runs the daemon detached from its
  console; `POST /api/v1/system/restart` restarts it in place (also available from Settings →
  Advanced), which is how restart-only settings such as the PTT method or LAN bind are applied
  remotely.
- **Cycle audio archive** — optionally saves each 15-second receive window as a WSJT-X-compatible
  12 kHz mono 16-bit `.wav` (`Off` by default; `All`, `Decoded`, or `NoDecodes` — the cycles
  where nothing was decoded, useful for diagnosing a quiet receiver).
- **Audio device enumeration** returns real devices on Windows (WASAPI),
  Linux (ALSA via `arecord`), and macOS (sox).
- **PCM audio capture** streams 32-bit float mono at 12 000 Hz from the
  selected device into the decode pipeline.
- **FT8 decode start/stop** — the decode pipeline can be started and stopped
  at runtime without restarting the daemon.
- **Settings page** loads and saves configuration across four tabs — Radio
  hardware, Logging, Advanced, and Frequencies — with a REST round-trip;
  changes are persisted to a JSON config file. Available serial ports are
  enumerated automatically and presented as a dropdown. An "Unsaved changes"
  badge appears when the form is dirty, and a navigation guard prevents
  accidental loss of edits. TX fields (callsign, grid, watchdog minutes, and
  retry count) are pre-populated from the loaded config.
- **CAT rig control** — live dial frequency readout via two selectable
  transports: `SerialCatConnection` (direct serial, `FA;` command) and
  `RigctldConnection` (TCP client to a running `rigctld` daemon). CAT status
  (Connected / Disabled / Error) is shown in the status bar. The last
  successfully-polled frequency is persisted and restored at next startup.
- **Frequency management** — a configurable list of FT8 working frequencies
  (15 defaults covering common bands) is stored in `frequencies.json` and
  managed via the Frequencies tab CRUD table. When CAT is active the
  dial-frequency indicator on the main page becomes a selector; choosing a
  frequency tunes the rig. When CAT is disabled the selection updates the
  config directly.
- **File logging** — per-session log files are written to a configurable
  directory with automatic retention enforcement.
- **WebSocket** pushes live status events (including `audioActive`,
  `catStatus`, and `txState`) to connected browser tabs.
- **Dark-theme UI** with a real-time waterfall displaying live spectrogram
  data from the active audio device (visual polish is ongoing).
- **Cross-platform native decoder**: pre-built `libft8` binaries are bundled
  for Windows x64, Linux x64, and macOS ARM64. No native toolchain is required
  to build or run on Windows or Linux. On macOS the committed dylib is a local-
  development reference; CI always rebuilds it from source using Clang so that
  shim changes are picked up automatically.

## Prerequisites

| Requirement | Version |
|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) | 10.0 (pinned in `global.json`) |
| Windows | WASAPI audio capture (full support) |
| Linux | `arecord` (`alsa-utils`) for audio capture. A card that cannot deliver 12 kHz natively needs an ALSA `plug` device (`plughw:` ids, issue [#232](https://github.com/frank001/OpenWSFZ/issues/232)); the default `plug` rate converter has no anti-alias filter and costs weak-signal decodes and about 4.5 dB of reported SNR ([#234](https://github.com/frank001/OpenWSFZ/issues/234)) |
| macOS | `sox` for audio capture |

## Build & run

```bash
# Clone (the ft8_lib source is vendored in the repository; no submodules to fetch)
git clone https://github.com/frank001/OpenWSFZ.git
cd OpenWSFZ

# Build everything (daemon + web + tools + tests)
dotnet build -c Release

# Run the unit and integration tests
dotnet test -c Release --no-build

# Start the daemon
dotnet run --project src/OpenWSFZ.Daemon

# Then open http://127.0.0.1:8080 in your browser
```

Optional flags:

```
--port <n>        Override the HTTP port (default: 8080)
--config <path>   Override the config file path
--background      Run detached: spawn a background worker, report its PID, and
                  return — the terminal can then be closed without stopping the daemon
```

The config file is created automatically on first run at the platform default
location (`%APPDATA%\OpenWSFZ\config.json` on Windows,
`~/.config/OpenWSFZ/config.json` on Linux,
`~/Library/Application Support/OpenWSFZ/config.json` on macOS).

### Running the E2E tests

The end-to-end tests launch the daemon as a real subprocess and require a
published binary. `dotnet test` on the E2E project publishes it itself (via `python3`) when it is missing;
to publish by hand, run this before `dotnet test`,
substituting your target runtime identifier — this publishes to the default
`bin/Release/net10.0/<rid>/publish/` and is the one standalone binary this
project actually ships and expects people to run:

```bash
python3 tools/publish_selfcontained.py --rid win-x64    # or linux-x64 / osx-arm64
```

This overrides `PublishAot=false` at the command line (global properties beat
the project file's conditional `<PublishAot Condition="'$(RuntimeIdentifier)'!=''">
true</PublishAot>`), because NAudio's `[ComImport]` WASAPI COM activation does
not work under Native AOT — it throws `"Common Language Runtime detected an
invalid program"` the instant real WASAPI code runs. **Do not** run
`dotnet publish src/OpenWSFZ.Daemon -c Release -r <rid> --self-contained`
directly without this override and expect a working standalone `.exe` on
Windows — that produces an AOT binary with broken audio. Consumed by
`DaemonE2ETests`, `BackgroundColdStartE2ETests` (`FR-002`, `FR-007`), and
`SelfContainedNonAotE2ETests`.

`dotnet test` without a prior publish is fine: the E2E project's `EnsurePublishedDaemonForE2E`
target runs `python3 tools/publish_selfcontained.py` first when the binary is missing (so `python3`
must be on PATH).

Native AOT itself remains deferred (see
`dev-tasks/2026-07-18-aot-comwrappers-audio-migration.md`). A separate,
secondary publish exists purely as a toolchain compile-check, to a
deliberately out-of-the-way output directory so it can never clobber the
binary above:

```bash
dotnet publish src/OpenWSFZ.Daemon -c Release -r win-x64 --self-contained \
  -p:PublishAot=true -o src/OpenWSFZ.Daemon/bin/Release/net10.0/win-x64/publish-aot/
```

A PASS from this command proves only that the AOT toolchain compiled the
binary — it says nothing about whether the binary works. No E2E test launches
it; nothing needs it unless you're specifically working on the deferred
ComWrappers migration.

## Cross-platform verification

The build and test suite has been verified on all three target platforms:

| Platform | Build | Tests | CI |
|---|---|---|---|
| Windows x64 | ✅ 0 warnings | ✅ all green | ✅ GitHub Actions |
| Linux x64 (Debian 13, WSL2, .NET 10.0.300) | ✅ 0 warnings | ✅ all green | ✅ GitHub Actions |
| macOS ARM64 | ✅ | ✅ | ✅ GitHub Actions |

Linux has also run on real hardware (Gentoo, AMD FX-8350, onboard codec through ALSA, 2026-10-11): the
daemon captured, decoded the synthetic fixtures and ran full R&R batteries. Three Linux issues came out of
it ([#232](https://github.com/frank001/OpenWSFZ/issues/232), [#233](https://github.com/frank001/OpenWSFZ/issues/233),
[#234](https://github.com/frank001/OpenWSFZ/issues/234)); none is fixed yet.

Eight CI gates are active. The build-and-test gate (G1) and the real-signal gate (G6) run
on all three platforms; the pure text-scan gates (G3, G5, G8, G10) run once, on Linux, since
repeating them per platform would prove nothing new; G9 runs on pull requests targeting
`main` only:

- **G1** — `dotnet build` with zero warnings
- **G3** — Requirement traceability (every FR/NFR ID mapped to a test)
- **G5** — Dependency licence inventory (permissive licences only — MIT / Apache-2.0 / BSD /
  CC0 / 0BSD / ISC — no copyleft dependencies, a clean-room-provenance rule kept independently
  of the project's own licence)
- **G6** — Real off-air signal recovery: three committed 40 m band fixture WAVs decoded against WSJT-X answer keys on Windows x64, Linux x64, and macOS ARM64
- **G7** — Secrets scan (gitleaks over full commit history; any credential finding fails the build)
- **G8** — OpenSpec validation (`openspec validate --strict --all` across every spec and active change)
- **G9** — Version governance: the version cited in this README and in `REQUIREMENTS.md` must match
  the root `VERSION` file, and a pull request that first introduces a `**User-facing:** yes`
  OpenSpec change must also bump `VERSION`
- **G10** — Test-synchronisation lint: a bare `Task.Delay(<numeric literal>)` used as a
  synchronisation barrier in test code fails the build unless it is already tracked as
  pre-existing debt (`test-delay-debt.md`)

(G2 performance and G4 UI-visibility are inert placeholders, awaiting the tests they will gate.)

## Architecture

OpenWSFZ v0.x is a single native executable with four concurrent roles:

1. **Audio capture & decode pipeline** — captures PCM from a USB audio device,
   frames it for FT8's 15-second cycle, decodes once per cycle via the bundled
   `ft8_lib` native library, and publishes decoded messages.
2. **FT8 TX pipeline** — encodes FT8 messages via the native shim, synthesises
   GFSK audio at 48 kHz, and plays it through the configured WASAPI output device.
   The `QsoAnswererService` drives a six-state FSM (Idle → TxAnswer → WaitReport
   → TxReport → WaitRr73 → Tx73 → QsoComplete) and writes ADIF records on
   completion.
3. **Embedded web server** — serves the browser UI (Kestrel; loopback by
   default, optionally the LAN behind a passphrase), REST for config and TX
   control, WebSocket for live events.
4. **Configuration manager** — reads and writes a JSON config file; propagates
   changes to the running daemon without a restart.

The FT8 decode engine is derived from [kgoba/ft8_lib](https://github.com/kgoba/ft8_lib)
(MIT). Its source is **vendored** in the repository under
[`native/ft8_lib_vendor/`](native/ft8_lib_vendor/) — it is not a git submodule — with
the upstream commit, the fork it comes from and the content-identity check recorded in
[`PROVENANCE.md`](native/ft8_lib_vendor/PROVENANCE.md). It is accessed via P/Invoke
through a thin C shim ([`src/OpenWSFZ.Ft8/Native/ft8_shim.c`](src/OpenWSFZ.Ft8/Native/ft8_shim.c)). Pre-built shared libraries for
Windows, Linux, and macOS are committed to the repository so that building from source
requires no native toolchain.

See [`TECHNICAL_SPEC.md`](TECHNICAL_SPEC.md) for the full architecture and
[`REQUIREMENTS.md`](REQUIREMENTS.md) for the v0.x scope and versioning scheme.

## Contributing

This project follows the [OpenSpec workflow](openspec/): every behavioural
change is proposed and reviewed before implementation begins. Please open an
issue to discuss any contribution before raising a pull request.

All code is reviewed against the spec before merge. The CI pipeline enforces
build cleanliness, test coverage, and requirement traceability on every PR.

## License

GNU Affero General Public License v3.0 (AGPL-3.0) — see [LICENSE](LICENSE).
