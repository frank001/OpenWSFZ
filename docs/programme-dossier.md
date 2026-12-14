# OpenWSFZ Programme Dossier

**Continuity record — everything needed to resume this project cold.**

| | |
|---|---|
| Compiled | 2026-08-27 21:00Z. **Fully refreshed 2026-12-12 17:40Z** (every section; decoder options in §11 Tier 1 ranked at 17:27Z). **Decoder progress: OSD-RESCUE shipped ON (PR #368) and its first live night ruled clean, 2026-12-13** (§10, §11 #1). **BIT-METRICS (§11 #2) measured and CLOSED 2026-12-13 11:35Z (11 new a night against about 150)**. **MISS-109 ruled 11:43Z: #5 closed. SEARCH-PROBE (whole night, 13:24Z): cap 256 + threshold 7 gives about +42 a night for +36 % CPU; LEAN-COUNT 13:30Z: tier B found 30 of the 43; leaning (L1) keeps 27 at about +7 % CPU. Product Owner agreed 13:32Z: defaults kept, #4 CLOSED** **§11 #3 (TB-RECHECK) measured and CLOSED 14:18Z: 90–113 a night at +23–46 % CPU, under the size line.** **§11 #9 GATE-WIDE measured 15:10Z: OSD on tier B's LLRs, gated, 244 a night at +0.14 % CPU, meets the line; built as OSD-WEAK (`decoder.osdWeak`, default OFF) and replayed 16:26Z: +151 matched, 53 false a night, CPU nil; the Product Owner set it ON by default.** **2026-12-14 14:48Z: §11 #6 (3.0.2's false-decode filter) CLOSED at the desk (FD-FILTER): already covered, and the `/R` rule would hide real rows.** **§11 #8 (CPU) unparked and CLOSED 2026-12-14 (TB-COST): no CPU target; reference S40 8.18 CPU-s per cycle. §11 #10 DEEP-OSD specced 15:33Z.** |
| Code | `main` `cfa01d63`, **VERSION 1.19**, native shim **`20260093`** (lean decoder only) |
| Last full S1–S8 sweep | 2026-12-05, build `ef214bd5` (v1.8), Linux host, the station's decoder settings: overall **MARGINAL** (§3). Nothing from v1.9 to v1.18 has been swept |
| Last live night beside WSJT-X | 2026-12-12 → 13, build `cfa01d63` (v1.19, START-CUT + OSD-RESCUE ON), 40 m, 10.1 h: matched 93.8 % of WSJT-X, OWS-only 7.2 %, clean (§11 #1). Results `qa/endurance/results/20261212_2351` |
| Open GitHub issues | **20** on 2026-12-12 17:40Z (§7) |

> **Scope and authority.** This is a navigational document. Where it and a dated report
> disagree, **the report is authoritative for its own run** and this dossier is stale.
> Nothing was run for the 2026-12-12 refresh: every figure comes from a report already on disk
> and is labelled with its run. Superseded text is in git history (the version before this
> refresh: `c84f4c69`; the last classic-era version: `5fb9dc1b`).
>
> **Standing rule (Product Owner, 2026-12-12):** this dossier is kept up to date with decoding-improvement progress.
> Every decoder ruling, result, ship, opened or closed option, or re-ranking updates §11 Tier 1 (and §1 point 8 and the
> header date when they change). The update goes in the same branch as the ruling or result it reflects.

---

## 1. Resume here

If you read nothing else, read this.

1. **The product works and is in daily use on one station.** FT8 receive and transmit, CAT rig control, a web UI,
   automated QSOs, ADIF logging, spot reporting and Hound mode. v1.0 (confirmed two-way contacts over RF) was
   released on 2026-11-24. **The Product Owner is the only user**, so a default change changes only his station.
2. **The decoder is new.** The **lean** decoder was built in November, became the default on 2026-11-26 (v1.1), and
   the classic decoder was **removed** on 2026-11-29 (PR #316, v1.3). There is one decoder.
3. **The decode gap to WSJT-X is now small.** On the latest night (2026-12-11, v1.17, 40 m) OpenWSFZ matched
   **92.8 %** of WSJT-X's decodes and 6.5 % of its own decodes were not in WSJT-X's log. On the latest synthetic
   sweep (2026-12-05, v1.8) it equalled WSJT-X on the band scene (55/60) and trailed on overlap recovery
   (87.4 % against 97.2 %). One night and one sweep: descriptive, not a trend.
4. **What still misses:** crowded neighbours, a three-signal stack on the same frequency, strong signals whose start
   is missing from our audio (START-CUT recovers part), and hashed callsigns (§5).
5. **WSJT-X is not an oracle** (Product Owner, 2026-12-12). A decode WSJT-X did not list is not therefore false.
   CALL-CHECK (every callsign seen again, plus the pair) judges it. Past rulings that counted "no trace" as false
   are open to re-reading (#362).
6. **Closures made on the classic decoder are a prior for lean, not a ban** (Product Owner, 2026-11-27). Closures
   made on lean bind until new evidence appears (§8, §9).
7. **Testing is deliberately light** (Product Owner, 2026-11-24): unit tests and code review per change, at most one
   replay for a decoder change, numbers reported, he decides.
8. **The decode options still open on lean are ranked in §11 Tier 1.** #1 (OSD-RESCUE) has shipped, ON by default
   (v1.19). #2 (extra bit metrics) was measured at the desk on 2026-12-13 (BIT-METRICS): 11 new decodes a night against a
   line of about 150, so it was **closed** by the Architect the same day (not worth a build). The study also found 151
   WSJT-X messages a night (first counted as 109, a floor; QA corrected it) that today's tier B decodes at WSJT-X's position but we do not publish, which points at the
   candidate search (#4/#5). MISS-109 (2026-12-13) split 108 of them: 85 had no candidate near the signal at all; #5 (DT
   range) closed. #4 was measured on the whole night (SEARCH-PROBE): cap 256 + threshold 7 recovers about 42 a night
   for about 36 % more decoder CPU; a leaner variant keeps about 27 at about +7 %. Both are below TB-START's second
   phase, which was not built, so the defaults stay (cap 140, threshold 10): the Product Owner agreed on 2026-12-13 and #4 is closed. #3 (TB-START's second phase and FG-LOSS's neighbour retry, re-priced on today's decoder and judged by CALL-CHECK) was measured and **closed** on 2026-12-13: their unlisted rows were mostly real, but 90–113 a night is below the size line and costs +23–46 % CPU. #9 (GATE-WIDE, 2026-12-13): a correct OSD on weak candidates' tier-B LLRs, behind the call-check gate, gives about 244 a night (half confirmed by WSJT-X) for +0.14 % CPU. It meets the line. Built as OSD-WEAK (`decoder.osdWeak`, default OFF). Its replay gave 151 more matched decodes a night, 145 likely-real unlisted rows and 53 probably false, at no measurable CPU. The Product Owner set it ON by default (2026-12-13); the first live night is the check. He then chose to make the OSD rows that pass a live pair/grid test actionable (408 of 837 a night, none of the probably-false ones) and to hide the rest by default (OSD-ACT, shipped in v1.21). v1.22 (PATH-LOG) writes each decode's path to `decode-paths.csv`; its first live night (`20261213_2133`) was read clean on 2026-12-14. #6 (3.0.2's false-decode filter) was **closed** at the desk on 2026-12-14 (FD-FILTER): lean already drops unpack failures and the `TU; ` rows, and the `/R` rule would hide real rows (59 of our 65 `/R` rows on four nights match WSJT-X). #8 (CPU, #348) was unparked and **closed** on 2026-12-14 (TB-COST): no tier B cut meets the line (nearest 24.8 % saved for 59 matched lost a night, kept as a CPU reserve); S40 measures 8.18 CPU-s per cycle on the station PC (November 18.06) and 19.81 on sol with 0 abandoned; the Product Owner dropped the CPU target. #10 (DEEP-OSD, order-3 OSD behind the shipped gate) was specced on 2026-12-14, desk only. Left otherwise: #7 (needs a contest recording). Each needs his go.

> **Before proposing any work, read §8 (closed routes) and §9 (prohibitions).**
> This programme has repeatedly re-derived conclusions that were already on disk, and has
> burned three build cycles on a remedy that was already dead. The single highest-value
> habit here is reading the existing findings before reasoning.

---

## 2. What OpenWSFZ is

A daemon-plus-web-GUI FT8 amateur-radio station: it captures receiver audio, decodes FT8
traffic, displays decodes, and can run automated QSOs including transmit, logging and spot
reporting. FT8 only in version 1.x; FT4 and then WSPR are planned but not scheduled
([`multi-mode/PLAN.md`](multi-mode/PLAN.md), starts only on the Product Owner's word).

- **Runtime** — .NET daemon (`OpenWSFZ.Daemon`) with a browser front end over WebSocket;
  audio via WASAPI on Windows, `arecord` / `sox` elsewhere.
- **Decoder** — the lean engine (`native/ftz_decoder/`, our own C) built on the vendored
  `ft8_lib` (MIT) pieces, reached by P/Invoke through the shim.
- **Reference instrument** — WSJT-X 2.7.0, run side by side on identical audio.

### Component map

| Area | Path | Notes |
|---|---|---|
| Decode orchestration | `src/OpenWSFZ.Ft8/` | Framing, interop, cross-cycle stage (C#) |
| Native decoder | `native/ftz_decoder/` | The lean engine; `#include`d by the shim, not a separate translation unit |
| Shim | `src/OpenWSFZ.Ft8/Native/` | Callsign hash table, message text, SNR helpers, version |
| Vendored library | `native/ft8_lib_vendor/`, `native/ft8_lib_build/` | ft8_lib and the patched `decode.c` |
| Audio capture | `src/OpenWSFZ.Audio/` | Capture and device selection |
| QSO automation | `src/OpenWSFZ.Daemon/` | Answerer, caller and Hound services, ADIF logging |
| Web GUI | `src/OpenWSFZ.Web/`, `web/` | Decode panel, settings, radio control, WebSocket hub |
| Measurement rig | `qa/rr-study/`, `qa/endurance/` | Gage R&R harness; unattended on-air runs |
| Decoder rebuild | `docs/decoder-rebuild/`, `qa/decoder-rebuild/` | Plan, specs, replay measurements |

**Licence posture.** The repository is AGPL-3.0. Standing policy is **permissive-only**
(MIT / BSD-2 / BSD-3 / ISC) for incoming third-party code. No GPL-derived code may be copied
in from WSJT-X or anywhere else — read for method only. Third-party attribution is not yet
shipped and is outstanding work.

---

## 3. Current state

### Synthetic sweep, 2026-12-05 (v1.8, `ef214bd5`, shim `20260088`, Linux host, station settings)

One run of each appraiser; no pass/fail gate was set for this sweep beyond the ratified rig gates.
Report: [`report.md`](../qa/rr-study/results/2026-12-05-ef214bd-LINUX-sol-STATION/report.md).

| Measure | OpenWSFZ | WSJT-X |
|---|---:|---:|
| S7 overlap recovery | **87.44 %** (188/215) | 97.21 % |
| S8 band scene | **91.67 %** (55/60) | 91.67 % |
| S4 message recovery | 96.30 % (104/108) | 94.44 % |
| S6 real recordings, decodes per WAV | 17.06 | 19.31 |
| S3c, signals 2.0 s early | 32/32 | 32/32 |
| S1 SNR bias | +1.25 dB | +0.82 dB |

| Gate | Value | Verdict |
|---|---:|---|
| %GR&R / ndc, S1 reported SNR | 5.1 % / 27 | PASS |
| %GR&R / ndc, S2 reported frequency | 0.05 % / 2837 | PASS |
| %GR&R / ndc, S3 reported DT | 10.6 % / 13 | **MARGINAL** (a fixed +0.12 s DT offset between the appraisers) |
| False positives, S5 pooled (95 % UB) | 0/480, UB 0.62 % | PASS |
| Attribute κ | 0.970 | Advisory |

**Overall verdict: MARGINAL**, as on 2026-12-03 (v1.6), when S7 was 59.07 % and S8 83.33 %. This was the first sweep
with the fit of signals only partly inside the window (#328). On this host the played signals start before the window,
so its S3c, S7 and S8 rows are not comparable with earlier builds.

### Live night, 2026-12-11 → 12 (v1.17, `2c23c002`, shim `20260091`, 40 m, 10.1 h, one night)

WSJT-X beside it on the same audio. Report in the root `qa/endurance/results/20261211_2352/` folder.

| Measure | Value |
|---|---:|
| Decodes: OpenWSFZ / WSJT-X / matched | 58,114 / 58,562 / 54,351 |
| Matched, as a share of WSJT-X's | **92.8 %** |
| In our log only, as a share of ours | 6.5 % |
| SNR gap (ours − WSJT-X, matched pairs) | −4.56 dB |

The SNR gap is 1.36 dB wider than on 2026-12-05. About 0.4 dB is the mix of signal strengths; the rest is **not
explained**. A code reading found no change to the SNR paths between the two builds; no replay was run, and the
matter is closed unless the Product Owner reopens it.

### Trend of the standardised live runs (matched share of WSJT-X's decodes)

**Descriptive only.** Different nights, builds, radio chains and band conditions; never pooled, and no "build
effect" is read from it.

| Run | Matched % | In ours only % | Build era |
|---|---:|---:|---|
| 2026-10-09 | 66.6 | 0.4 | classic |
| 2026-10-19 | 71.9 | 0.8 | classic, third pass |
| 2026-10-22 | 76.7 | 1.4 | classic, coherent fallback |
| 2026-10-28 | 84.1 | 1.7 | classic |
| 2026-11-14 | 88.2 | 4.6 | classic, cross-cycle ON |
| 2026-11-18 / 19 | 87.6 / 85.2 | 5.0 / 5.5 | classic (6 h on the 19th) |
| 2026-11-28 | 90.4 | 4.3 | lean |
| 2026-12-05 | 91.3 | 7.5 | lean |
| 2026-12-11 | 92.8 | 6.5 | lean |

The full table with shim, DLL hash and radio chain is Section 4 of each endurance report.

### Shipped since 2026-11-24, outside the decoder

- **Radio control** (#252, v1.4–v1.5): Hamlib `rigctld`, RF power and mode, power cap, optional interlock.
- **QSO handling** (#313, #314, v1.6): automatic RR73 re-send, duplicate-save guard, resend last.
- **Phone layout and every screen in step** (#309, v1.7).
- **Transmit safety** (v1.9): transmit switch, serial CAT PTT, CAT failures shown on the page; every daemon starts
  disarmed (#354, v1.15).
- **UI** (v1.10–v1.13): palette editor with shipped palettes, validator fixes.
- **DXpedition and RTTY Roundup messages, Hound mode, callsign filter** (#225, #343, v1.14–v1.17).

---

## 3a. 2026-08-27 → 09-21 (classic era, history)

| Workstream | Outcome |
|---|---|
| `NHARD40-DEFAULT` | `osdNhardMax` 60 → 40 (read on a broken OSD, see §8) |
| `PASSBAND-140` | Shipped (PRs #175, #176) |
| `LIVE-GAP-NOW`, `THRESH-A` | Live recovery `A1` = 61.09 % (20 m corpus, `nhard` 60, binary `6b2e16a6`); no candidate-stage follow-up licensed |
| False-positive regression | Closed: no supported regression, and no baseline ever existed |
| `F-001` hash misresolution (#132) | Fixed by unique-match suppression (PR #138) |
| `NBR-A`, `WIN-A` | Closed (§8) |
| `DENSITY` near-neighbour cost | ≈ 4.30 pp (same qualifiers as `A1`, before PASSBAND-140); remedy rejected on real audio; line parked |

## 3b. 2026-09-21 → 10-09 (classic era, history)

| Workstream | Outcome |
|---|---|
| OSD input sign (#215) | Found and fixed (PR #221). **The OSD was still not an OSD** (#361, §8), so no classic-era OSD figure describes OSD |
| `SUB-FEAS` subtraction | NET **+8.89 pp [8.01, 9.75]** offline, one 40 m corpus; shipped, on by default from v0.54. The first lever that moved the gap |
| Early decode (#122 step 4) | Shipped v0.56 |
| `COH-GAIN` coherent bit formation | Offline +1.37 pp [1.06, 1.67] with many wrong payloads; later shipped as COH-FALLBACK (§3c) |

## 3c. 2026-10-09 → 12-12

A status table, not a measurement. Gains are each from **one replay of one build against the build before it** unless
stated, so they do not add up and are not live figures.

### Classic era, last stretch (10-09 → 11-25; the decoder was removed, so this is history)

| Step | What it did |
|---|---|
| Plausibility filter forms (#226–#228), GUI state, Linux capture fixes | v0.57–v0.58 |
| Third pass ("Deep"), late batches usable in a QSO | #248, #249 |
| COH-FALLBACK, COH-MULTI | Coherent extraction as a fallback batch (#253, #264) |
| RF4 + L1′, CQ-AP, XC-BUILD | Residual rows and a late round on by default (#278); CQ a-priori (#280); cross-cycle templates (#285, #286) |
| v1.0 (2026-11-24) | Release milestone: confirmed two-way contacts |

### Lean era (from 2026-11-24)

| Step | Effect | Outcome |
|---|---|---|
| DR-0 … DR-3 rebuild ([`plan.md`](decoder-rebuild/plan.md)) | One native pipeline replaces six passes | Default 2026-11-26 (v1.1) |
| PAYLOAD-FIT (#300) | +3.09 / +0.97 / +2.36 pp on the three test slices (40 m, 40 m, 20 m) | kept |
| XC-ROUND (#302) | +0.47 / +0.76 / +1.26 pp | kept |
| FINE-GRID (#304) | +2.08 / +1.39 / +0.60 pp; after it, lean led classic by +4.00 to +5.89 pp | kept, on |
| QSO-AP (#310) | A-priori decoding with MyCall and HisCall | shipped |
| REMOVE-CLASSIC (#316) | Classic removed | v1.3 |
| FIT-COST (#318) | CPU per cycle 0.45 of before | kept |
| XC-TE (#320) | Cross-cycle threshold 3.076 → 2.1532: +193 detections of real templates against +1 of an impossible (shadow) one, one set | kept |
| Early decode on lean (#327) | A partial pass before the slot ends | v1.7 |
| Partial-signal subtraction (#328) | +0.81 % decodes per cycle (400 cycles) | v1.8 |
| DXpedition / RTTY Roundup decode (#225) | 200 of 212 such rows now matched (0 before) | v1.14 |
| T1-ROUND0 (#349) | Matched net +423 (+0.48 %), +153 rows WSJT-X does not list, +1.3 % decoder CPU | on by default |
| Hound mode, Hound UI | Decode and operate as a Hound | v1.14, v1.17; end-to-end bench test open (#356) |
| START-CUT (#347, #363) | Retry with the message start blanked: matched +232 / −5, +162 rows WSJT-X does not list (CALL-CHECK: about 98 % of them real), CPU unchanged, one night | **on by default, v1.18** |

### Data-era boundaries (never pool across)

- 2026-10-09 14:01:15Z: OSD sign fix, `nhard` 24.
- 2026-10-25: coherent multi-set on.
- 2026-11-26: lean is the default engine. 2026-11-29: classic removed; FIT-COST; 11-30: cross-cycle threshold.
- 2026-12-05 (v1.8), 12-06 (T1-ROUND0), 12-12 (v1.18, START-CUT).
- In general every build that changes `native/` or a decoder default starts a new era. `FT8_SHIM_VERSION` has collided
  before: **pin the DLL SHA-256**. A raw C-ABI replay is not the live path: the live `ALL.TXT` is written after the
  plausibility filter and text de-duplication.

---

## 4. Architecture essentials

### The lean pipeline (one 15 s cycle)

| Stage | What happens |
|---|---|
| Partial pass | A decode of the first 13 s (setting; 12.0–14.5 s) so rows appear before the slot ends |
| S1 spectrogram | Computed once per round |
| S2 round 0 | Candidate search (cap **140**, hard limit 256; 140–3075 Hz), thinned FINE-GRID candidates. **Tier A** (magnitude metrics) on all; **tier B** (coherent) on tier-A failures; CQ-AP and QSO-AP on failures; **START-CUT** retry for strong candidates that failed tier A |
| S3 rounds 1–3 | Fit and subtract every re-encodable result from the original audio, then search again only near what was subtracted (−50 / +100 Hz). Stops when a round adds nothing or the budget ends |
| S4 cross-cycle (C#) | Test messages heard 30, 60 and 90 s earlier as templates |
| XC-ROUND | Subtract the cross-cycle detections and run one more round |

`decoder.effort` = `fast` skips tier B and runs one round. Worker threads default to the machine's maximum (≤ 16).

### Facts that will cost you if you miss them

| Fact | Why it matters |
|---|---|
| The vendored `osd_decode` is **not an OSD** (#361) | It pivots on the most reliable columns. Lean does not use it (test hooks only). Never reuse it or its gate values |
| Round 0 publishes some tier-B rows a gate used to drop (`T1-ROUND0`) | Those rows carry the coherent SNR estimate, not the tier-A one |
| The result order is sorted before it touches the callsign table | Output does not depend on the thread count |
| `ALL.TXT` fields are `[4]` SNR, `[5]` DT, `[6]` frequency | Confusing `[5]` and `[6]` exactly inverts an on-grid/off-grid contrast |
| Reported frequency is **integer Hz** | Sub-Hz questions cannot be read from a log |
| Hashed callsigns render as `<...>` and depend on what was decoded earlier in the process | Compare outcome fields, never rendered text, across processes |
| The QA synthesiser is **encoder-only** | A round trip tests self-consistency, not alignment |
| `FT8_SHIM_VERSION` identifies nothing on its own | Pin the SHA-256 against a manifest |
| Linux and macOS libraries are built by CI from the repo's own overlay of ft8_lib files | A green Windows build says nothing about them |

---

## 5. D-001 — the decode gap

The central problem since June: OpenWSFZ recovers fewer signals than WSJT-X. **On lean the headline is small and the
old classic-era picture no longer describes it.**

### Now

| Source | Result |
|---|---|
| Live, 2026-12-11 (v1.17, one night, 40 m) | 92.8 % of WSJT-X's decodes matched; 7.2 % (4,211) WSJT-X only |
| S7 overlap, 2026-12-05 (v1.8) | 27 of 215 missed: a three-signal stack on one frequency (15), a 5 Hz co-channel pair (10), one other part (2) |
| S8 band scene, 2026-12-05 | 55/60, equal to WSJT-X |
| S6 real recordings, 2026-12-05 | 17.06 decodes per WAV against 19.31 |

### Where the live misses sat (2026-12-05 night, v1.8 era, before T1-ROUND0 and START-CUT)

Of WSJT-X's 95,635 decodes, 8.67 pp were WSJT-X only. **Ceilings, not prizes.**

| Where we missed | pp | Since then |
|---|---:|---|
| Crowded: another decode within 50 Hz | 4.73 | K2 closed (§8) |
| Isolated | 1.86 | BIT-PROFILE → START-CUT shipped, partial |
| A different signal decoded within 6 Hz | 1.21 | not addressed |
| Hashed callsign in the message | 0.87 | #60; a desk split found most are ordinary misses or the accepted display filter |
| DXpedition / contest | small in count, strong signals | decoded since v1.14 |

Detail and follow-up: [`plan.md`](decoder-rebuild/plan.md) §0.5. Note that `plan.md` §0.1–§0.4 stop at 2026-12-05.

### History (classic era)

All 46 S7 misses of the 2026-08-27 sweep sat at 5–19 Hz separation, and removing the neighbour flipped the victim from
0/100 to 100/100. That measurement is of the removed decoder: a prior for lean, not a description of it.

---

## 6. Defect register

Documents live at repository root as `DEFECT-*.md`. **State re-checked 2026-12-12**; "in code" means read in the source,
not tested.

| Defect | State |
|---|---|
| 12-bit hash misresolution | **Fixed** (PR #138, 2026-09-12); two residuals in #60 |
| Reported SNR gain error | **Open** as a document. Measured on classic; not re-measured on lean. S1 synthetic linearity was flat on 2026-12-05 (slope 0.005); the live SNR gap is in §3 |
| Decode panel latency | **Addressed**: early decode (v0.56), then the lean partial pass (v1.7); #122 closed 2026-10-17 |
| Cycle discard on restart | **Fixed in code** (`Program.cs` uses `ResolveEffectiveFrequency`); the document was never closed |
| WebSocket status omits `DecodingEnabled` | **Fixed in code** (`WebSocketHub.cs` sends it); the document was never closed |
| Cross-platform decoder | Linux and macOS libraries are built and CI-tested, and the sweeps of §3 ran on Linux; the document was never closed |
| D-003: SNR under-read below 600 Hz | Measured on classic; not re-checked on lean |
| Capture clock drift | Resolved (`be5960a`) |
| Native stack overflow | Moot (feature reverted) |
| OSD sign inversion (#215) | Fixed 2026-10-09; the classic decoder was then removed |
| Modulator positive-DT clamp | Fixed. The S3 history it contaminated has not been re-gridded (not re-verified) |

---

## 7. Open GitHub issues (20, on 2026-12-12 17:40Z)

| # | Substance |
|---|---|
| **Decoder** | |
| [#3](../../issues/3) | D-001, the decode gap. The issue body is stale; read its latest comments and §5 |
| [#362](../../issues/362) | Judge unverified decodes without WSJT-X as the oracle: standard check, and a re-read of past decisions (§11) |
| [#361](../../issues/361) | The vendored `osd_decode` is not an OSD (record only; do not reuse) |
| [#225](../../issues/225) | Contest message types still not decoded (DXpedition and RTTY Roundup are done) |
| [#348](../../issues/348) | CPU target ≤ 25 % of classic; lean was 72–84 % before FIT-COST (parked, not requested) |
| [#60](../../issues/60) | ~2–4 % genuine hash-resolution gap |
| [#111](../../issues/111) | The capture-vs-decoder attribution rests on one device, band and session |
| [#279](../../issues/279) | QA tool: false-positive floor estimator from region-lookup misses |
| **Product** | |
| [#365](../../issues/365) | Power and mode readout blank after a page reload (low) |
| [#356](../../issues/356) | Hound mode end-to-end bench test with a simulated Fox |
| [#342](../../issues/342) | Audit: cleanup that depends on `ExecuteAsync` having run |
| [#290](../../issues/290) | Thread setting: show physical cores; derive the default from them? |
| [#260](../../issues/260) | Follower relay across bands: GridTracker2 sees one connection with an alternating band |
| [#238](../../issues/238) | Lazy grid realignment may let capture windows wander up to ~1.5 s |
| [#235](../../issues/235) | Idea: share the station's USB codec over the LAN |
| [#234](../../issues/234), [#232](../../issues/232) | Linux capture: poor default resampling; raw `hw:` devices fail |
| **Measurement and CI** | |
| [#364](../../issues/364) | Flake: a capture-manager test times out on Windows CI |
| [#194](../../issues/194) | Triage the synthetic captured-audio WAVs |
| [#59](../../issues/59) | Pooled attribute-κ gate not ratifiable |

---

## 8. Investigated angles and closed routes

The most valuable section for anyone resuming. Each of these consumed real effort.

### Closed on lean (binding until new evidence)

| Arm | Question | Outcome |
|---|---|---|
| `K2` (2026-11-29) | Can candidates that were found, tried and failed be decoded? | **Closed by the Product Owner**: "not by removing the WSJT-X-listed neighbours with tier B LLRs". A perfect fit of the listed neighbours is worth about +12 decodes |
| `KNOWN-ERASURE` | Blank a decoded strong neighbour's tone bins | Dropped: +0.03 / +0.06 / +0.03 pp |
| `FIT-DEPTH` | How deeply are strong signals subtracted? | Inconclusive; no room measured |
| `FG-LOSS` | Why did FINE-GRID lose some decodes? | A neighbour-frequency retry is worth ≈ 0.12 pp for ≈ +11 % CPU. Filed, not built. Re-priced on today's decoder 2026-12-13 (§11 #3): 113 a night at +46 % CPU, closed |
| `TB-START` | Is tier B's start frequency the lever? | Near threshold the decode is a lottery over grid phase; a better estimator does not fix it. Second-phase call +0.197 pp for +5.8 % CPU, not built. Re-priced on today's decoder 2026-12-13 (§11 #3): 90 a night (0.178 pp) at +23 % CPU, false 2; closed |
| `XC-REACH` | Exact repeats the cross-cycle prior misses (0.97 pp) | No lever worth building; the DT-centre change is ≤ 0.02 pp, filed |
| `SHADOW-2` | Does the cross-cycle stage accept impossible templates? | 31 shadow against 7,018 live = 0.44 %: still low |
| `STRONG-RESCUE`, `GATE-SEP` | Can an OSD on lean recover strong misses? | A correct desk OSD finds up to 2.8× more but **no discriminator tested so far** (soft distance, GATE-SEP) keeps the false rate acceptable. Not buildable as tested. **OSD-CC (2026-12-12 19:56Z) then tested a CALL-CHECK gate:** see the next row |
| `OSD-CC` (2026-12-12) | Does a live CALL-CHECK gate (only our earlier rows, every call plus the pair) make OSD usable? | **Step B (all 1,545 positions, no-pair gate): +177 extra a night, 0 wrong text; reads C, waiting for his go to build (spec §9).** First step: on 724 real-signal positions the gate passed **no wrong text** (0 of 178 wrong two-call words; the CQ words that passed were correct text, packed differently). But it keeps only about 39 % of OSD's extras: **58–61 extra a night** on isolated strong misses, about 0.06 pp. False a night: 3.1 (optimistic) to an upper figure of about 260 (pessimistic; 0 events). Ruling: spec `qa/rr-study/2026-12-12-1755-architect-to-qa-spec-osd-call-check.md` §7 |

### Method results (they bind how to judge, not what to build)

| Item | Result |
|---|---|
| `CALL-CHECK` (2026-12-12) | Passes 97.0 % of known-real and 0.01 % of known-false words. "No trace in WSJT-X" is **not** evidence of falsehood |
| False-rate estimates from noise positions | For START-CUT more than 10× too low. Use a replay |
| AP playback (2026-11-29) | With AP on, WSJT-X confirmed 74 % of our cross-cycle extras |

### Classic-era closures (a PRIOR for lean, not a ban: Product Owner, 2026-11-27)

| Arm | Outcome on the classic decoder |
|---|---|
| `F-NBR-A` | A neighbour is causally necessary and sufficient for the S8 miss (0/100 → 100/100) |
| `X1`, `X2` | Band and crowding are first-order terms (both predate the 2026-08-22 SNR fix: never sum into a gap budget) |
| `T1`, `C.1`, `P2`, `D-009` | Frequency quantisation small; candidate cap bounded; input scale no; 45 parameter points +0.109 pp. **Lean later gained from a finer grid (FINE-GRID), so these do not transfer** |
| `NBR-A`, `WIN-A` | Calibration and analysis-window family closed (Hann stays) |
| `DENSITY-MECH`, `DENSITY-REMEDY` | Mechanism arm void; suppression-parameter family rejected on real audio |
| `NHARD-REP`, `OSD-OFF`, `OSD-FIX`, `OSD-FA-A` | All read a broken OSD (#361). Never cite any as what OSD does |

### Not decoder-specific (still closed)

| Item | Why |
|---|---|
| Hash-table eviction | Every policy was worse than doing nothing on decode-level net |
| `FP-REGRESSION` | No supported regression and no baseline (blind below about 2.25×) |
| Spectral locality | Retired: four attempts, zero readings |
| `jt9 -d 3` as reference | Void |
| `A` = 15.55, `k_50` = 13 | Uncitable |
| "17m runs 2–3 points above 20m" | Retired |

---

## 9. Standing prohibitions

- **Licence:** permissive-only for incoming code. WSJT-X is read for method, never copied or ported.
- **Privacy:** only synthetic `Q`-prefix callsigns in version control. Real-callsign text lives in logs and matched
  CSVs, which stay untracked; verify per file. Message text does not leave the function that reads `ALL.TXT`.
- **Never cite a retired figure** (the QA memory holds the list), and **never pool across data eras** (§3c).
- **Never re-read a closed gate with a better metric.** That earns a new specification. (Measuring lean is a new
  measurement, not a re-read of classic.)
- **Do not reuse the vendored OSD** or any gate value calibrated on it (#361).
- **Never treat a WSJT-X silence as a false decode** (§1 point 5).
- **Never treat a rendered-text difference across processes as a decode difference.**
- **On-air transmit** happens only by the Product Owner's own hand or explicit go.
- **Hash-table eviction is de-scoped**; only beating fill-and-freeze at equal memory reopens it.
- **No native crash risk without guards:** the subtraction history has two production access violations. New native
  code is bounds-checked; ASan and UBSan run weekly in CI.

The classic-era build prohibitions (subtract-and-resynthesise, candidate budget, input scaling, window family, density)
are a prior for lean, not a ban (Product Owner, 2026-11-27; §8). Data-aided subtraction is shipped and is central to it.

---

## 10. Open decisions

Owed by the Product Owner. None blocks the station.

| Decision | Data and choices | Cost |
|---|---|---|
| **Which decoder option, if any** | §11 Tier 1. #1 OSD-RESCUE: **shipped, ON by default** (v1.19, PR #368; replay +575 matched, 0 lost, +1.3 % CPU; first live night clean, 2026-12-13). Next open choice: #2 (not started) | B and #2: desk; C: a native build and one replay |
| **#362, judging without WSJT-X** | (a) CALL-CHECK as a standard report column; (b) re-read past "no trace = false" decisions; (c) use it as a live publish gate (= §11 #1) | (a), (b) desk; (c) a build |
| Contest message types (#225) | Needs a recording from a contest weekend | His recording |
| WSJT-X 3.0.2 offline comparison | Offered by the Architect, not asked | A run |
| CPU target (#348) | Parked. Re-measure on current `main` before deciding | A measurement |
| Multi-mode (FT4, then WSPR) | Plan agreed in outline; not scheduled | Large |
| Housekeeping | 120 stale local `arch/*` branches: delete only on his word | None |

---

## 11. Potential improvements

### Tier 1 — moves the product (lean decoder; re-ranked by the Architect 2026-12-12 17:27Z, `main` `ebbddf02`)

The Architect's ranking, by likely gain against cost. **Nothing here has started, and each item needs the Product Owner's
go.** The step shown is the first one. Each first step is desk work on data already on disk: no build, and no replay.
The figures come from the reports named, and keep their limits. None is a promised gain.

| # | Option | Why it ranks here | Size known? | First step |
|---|---|---|---|---|
| 1 | **OSD with a CALL-CHECK gate** (#362): publish an OSD word only if every callsign in it was heard recently and the pair was seen | **SHIPPED, default ON: `main` `cfa01d63` (v1.19, PR #368, 2026-12-12 23:54Z). First live night `20261212_2351` (10.1 h, 40 m, beside WSJT-X) ruled 2026-12-13 by the Architect: clean (0 restarts, 0 WRN/ERR, 0 abandoned; decode wall median 467, p95 754, max 894 ms); OSD published 468 rows = 0.92 % of our 51,077, the same share as the replay (855 of 96,418 = 0.89 %); 9,742 OSD words gated out. The night's matched 93.8 % of WSJT-X (12-11: 92.8 %) is NOT credited to OSD: different nights, and ALL.TXT does not tag OSD rows, so their WSJT-X share is not measurable live.** History: built as v1.19 build `e0af38c0` (default OFF) and replayed 2026-12-12: matched +543, decoder CPU +1.3 %, no-trace rows as real as matched (88.1 % against 84.9 %).** The first run found a flaw (728 ordinary rows took the OSD tag). **Fixed by amendment 2 (publish OSD rows last), re-run 2026-12-12 23:03Z: non-OSD rows identical (95,563 of 95,563), +575 matched with 0 lost, 280 no-trace rows 86.8 % real-looking (yardstick 85.3 %), CPU +1.3 %.** **The Product Owner set it ON by default (2026-12-12 23:06Z, "yes, on by default. proceed").** Shipped in QA's sprint PR #368 (spec `qa/rr-study/2026-12-12-2005-architect-to-qa-spec-osd-rescue-build.md` §4c). OSD rows give no spots, UDP or auto-QSO. With the "every call seen in our last 60 min, no pair" gate, across all 1,545 strong-miss positions: **+177 extra a night (about 0.19 pp), 0 wrong text** (the gate rejected all 445 wrong-text words). **Not shown by the desk:** the false rate, where 0 events has an upper figure of about 121 a night, and the **CPU cost**. CPU decided FG-LOSS and TB-START. **Recommended C:** our own correct OSD in native code (not #361's), the gate, default OFF, unit tests, one replay (CPU, matched, and no-trace judged by tests the gate did not use) | Yes: +177 a night on the desk | **Done: shipped and live** |
| 2 | **Extra bit metrics from WSJT-X 3.0.2:** a power metric (squared amplitudes), and a per-bit best of the 1-, 2- and 3-symbol metrics. Each would be one more BP attempt on a failed candidate. **STARTED 2026-12-13 on the Product Owner's "proceed": desk study BIT-METRICS, spec `qa/rr-study/2026-12-13-1039-architect-to-qa-spec-bit-metrics.md` (`arch/bit-metrics`).** ⚠️ **Correction (Architect, 2026-12-13):** most of this is already in lean. Tier B has run the 1-, 2- and 3-symbol coherent sets one by one since COH-MULTISET (MS ON era, 2026-10-25; +2.1 pp at WSJT-X's positions), and V3 and C1 already score power. What is left: J2, J3 and N1 scored on power, and the per-bit best-of-three. So the prior is small | Two independent pointers: WSJT-X adopted these in 3.0, and STRONG-RESCUE found amplitude beating dB under BP (6 against 0, SR3). One BP attempt costs about 186 µs. To be re-derived from the method only, because WSJT-X is GPL (`qa/rr-study/2026-12-12-1627-architect-wsjtx-270-vs-302-ft8-decoder-review.md` §2 #3–#4) **Measured 2026-12-13, whole night `20261212_2351`:** at our own failed candidates the four new sets add **11** new correct decodes a night (spec line about 150), 0 new non-WSJT-X rows failing CALL-CHECK, 1 output on 20,000 noise positions; at WSJT-X's positions 124, of which the new sets alone account for about 16 (`qa/rr-study/2026-12-13-1134-qa-to-architect-bit-metrics-result.md`). **CLOSED by the Architect 2026-12-13 11:35Z: not worth a build** (`qa/rr-study/2026-12-13-1135-architect-ruling-bit-metrics.md`). Side finding: **151** unpublished WSJT-X messages a night (first counted as 109, a floor; QA's correction, `qa/rr-study/2026-12-13-1153-qa-to-architect-search-probe-stage1.md` §1) are decoded by today's tier B at WSJT-X's position, so the loss there is in the candidate search (#4/#5), not the metrics | Yes: 11 a night | **Closed** | A bound in the LATE-START style: CRC passes on failed candidates, plus a noise leg |
| 3 | **Re-read FG-LOSS and TB-START's second phase** (#362 b). **SPECCED 2026-12-13 13:55Z on the Product Owner's "spec decoder item §11 #3": TB-RECHECK, `qa/rr-study/2026-12-13-1355-architect-to-qa-spec-tb-phase-recheck.md` (`arch/fg-tb-recheck`).** The November rows keep no text for their 27 unknowns, and they come from an older era. So both retries (+0.05 Hz, and ±1.5625 Hz) are re-priced on every failed round-0 candidate of the live night `20261212_2351` with today's library (the BIT-METRICS instrument), with CALL-CHECK as the judge of rows WSJT-X does not list. Build line, pre-stated: gain ≥ 0.26 pp and gain : false ≥ 2.8 : 1; CPU reported for his decision. **Run on his go 2026-12-13 (`qa/rr-study/2026-12-13-1418-qa-to-architect-tb-recheck-result.md`): +0.05 Hz retry 90 a night (0.178 pp), false 2, CPU +23 %; ∓1.5625 Hz retry 113 (0.224 pp), false 3, CPU +46 %. 62 of 67 rows WSJT-X does not list pass CALL-CHECK, so counting them false was wrong, but neither option meets the size line, and both cost far more CPU than anything shipped. CLOSED by the Architect 2026-12-13 14:18Z (spec §10). November's "+0.197 pp at +5.8 % CPU" belongs to the older, heavier decoder; on today's it is +0.178 pp at +23 %** | Both were turned down partly on false counts judged by "no trace in WSJT-X". If CALL-CHECK finds those rows real, the price changes. The ceiling is small and is already known: about 0.12 pp for about +11 % CPU, and +0.197 pp for +5.8 % CPU (`docs/decoder-rebuild/plan.md` §0.4) | Yes: 90–113 a night at +23–46 % CPU | **Closed** |
| 4 | **Candidate cap**: lean caps the first pass at 140 candidates (`ftz_decoder.c:62`; hard limit 256, `ftz_decoder.h:245`). WSJT-X uses 600 (1,000 in 3.0). **Measured 2026-12-13 (MISS-109, `qa/rr-study/2026-12-13-1143-qa-to-architect-miss-109-result.md`): lean does reach 140 (834 of 2,439 cycles). Of 108 such messages 85 had no candidate within ±10 Hz and ±0.16 s, 15 had one in tier B's window and failed, 8 one 2 to 10 Hz off; whether the cap cut the 85 is not shown.** **Ruled 2026-12-13 11:43Z (`qa/rr-study/2026-12-13-1143-architect-ruling-miss-109.md`): the loss is in the candidate search. The cap (`max_candidates`, up to 256) and the threshold (`min_score`) are run-time settings (`ftz_decoder.h:74-81`), so the next step, SEARCH-PROBE, needs no build; it is offered to the Product Owner**. **QA correction 2026-12-13: 109 (108) is a floor; tier B at WSJT-X's position decodes 151 unpublished messages a night. SEARCH-PROBE Stage 1 (105 cycles): cap 256 + threshold 7 gives 25 new matched, 0 lost, CPU +35 %; cap or threshold alone 6 and 7. **Architect 2026-12-13 11:53Z: Stage 2 runs (whole night; base, BOTH, and cap 256 + threshold 8), ruling `qa/rr-study/2026-12-13-1143-architect-ruling-miss-109.md` §5** (`qa/rr-study/2026-12-13-1153-qa-to-architect-search-probe-stage1.md`). **SEARCH-PROBE Stage 2, whole night 2026-12-13: cap 256 + threshold 7 gives +43 new matched a night (and 16 CALL-CHECK passes, 1 fail), 1 lost, CPU +36 %, no budget stop; threshold 8 the same** (`qa/rr-study/2026-12-13-1325-qa-to-architect-search-probe-stage2.md`). **Ruled by the Architect 2026-12-13 13:24Z (MISS-109 ruling §6): far short of 150; goes to the Product Owner as data, with no recommendation (leave the defaults, or cap 256 + threshold 7 for about +42 a night at about +36 % CPU). Either way #4 then closes**. **LEAN-COUNT 2026-12-13: tier B found 30 of the 43 (16 beyond rank 140); skipping tier B beyond rank 140 would be about +7 % CPU for 27 of 43 (estimate)** (`qa/rr-study/2026-12-13-1330-qa-to-architect-lean-count.md`). **Ruled 13:30Z (MISS-109 ruling §8): every variant gives less than half of TB-START's +0.197 pp at +5.8 % CPU (not built). Architect recommended: leave the defaults, close #4, no rerun for a score-barred variant. **The Product Owner agreed (2026-12-13 13:32Z, "I agree"): #4 CLOSED, defaults unchanged** | The two candidate searches differ, so the numbers cannot be compared directly. **Whether lean ever reaches 140 in a crowded cycle has not been checked.** If it never does, the item closes. **New pointer (BIT-METRICS, 2026-12-13): 151 WSJT-X messages a night (corrected from 109) that today's tier B decodes at WSJT-X's position are not published by us** | Yes: about +42 a night at +36 % CPU (cap 256, threshold 7) | **Closed** |
| 5 | **Wider DT search** (3.0.2's lag limit 10 → 13) | Fits BIT-PROFILE's 107 edge-of-square best points. The related DT-centre change was worth ≤ 0.02 pp (filed), so this is probably small. MISS-109: 104 of the 108 are at DT −0.5..+1.5 s, so these misses are not a time-range matter. **CLOSED by the Architect 2026-12-13 11:43Z (MISS-109 ruling)** | Yes: no loss found | **Closed** |
| 6 | **3.0.2's false-decode filter**: reject a standard message that fails to unpack, contains `/R` or starts with `TU; ` | Fewer false decodes, not more decodes. **Read and measured 2026-12-14 (FD-FILTER, `qa/rr-study/2026-12-14-1448-architect-ruling-fd-filter.md`):** unpack failures are already never published (`ftz_decoder.c:2029`); lean published 0 `TU; ` rows on four live nights (WSJT-X 11); the `/R` rule would hide 3–28 of our rows a night, 59 of 65 matching WSJT-X and repeating across cycles, so real. **CLOSED by the Architect 2026-12-14 14:48Z: no build** | Yes: nothing to gain | **Closed** |
| 7 | **Contest message types** (#225: 0.2, 0.3/0.4, 0.6, 5) | No effect on a normal night. Needs a recording from a contest weekend | No | Wait for a contest weekend |
| 8 | **CPU** (#348). **UNPARKED by the Product Owner 2026-12-14 ("Measure + cut tier B"); specced as TB-COST, `qa/rr-study/2026-12-14-1457-architect-to-qa-spec-tb-cost.md` (`arch/tb-cost`)** | Not a decode gain. A cheaper decoder would leave room to pay for #2–#4. Lean's figures predate FIT-COST and #328. **Live night `20261213_2133` (v1.22), from the daemon's per-cycle stats: 4.67 CPU-s per cycle; tier B is about 60 % of it (round 0 39 %, residual-round decodes 22 %); round 0 tier B makes about 459,000 attempts for about 4,400 published a night.** A quiet night, so it is not comparable with the plan's S40 figure **Stage 1 (QA, 2026-12-14 15:01Z, `qa/rr-study/2026-12-14-1501-qa-to-architect-tb-cost-stage1.md`): no tier B cut meets the line (≥ 25 % CPU saved and ≤ 51 matched lost a night); nearest, residual rounds at score ≥ 10: 24.8 % saved, 59 matched lost. The cut CLOSED by the Architect 15:02Z (spec §5); kept as a known CPU reserve (about 0.85 CPU-s per cycle for 59 matched + 24 likely-real a night)** **Stage 2 (QA, 15:15Z): S40/H40/H20 8.18 / 8.34 / 7.94 CPU-s per cycle (November 18.06 / 16.87 / 16.88, older harness), 0 abandoned, rate 92.80 / 91.64 / 90.00 %; the 6.31 target missed. sol (FX-8350), S40: 19.81 CPU-s per cycle, wall p95 3.7 s, 0 abandoned, rows identical to the station PC. The Product Owner chose no CPU target: #348 CLOSES; reference = S40 8.18 (station PC) and 19.81 (sol) at `1704c58c`, live 4.67 (spec §6)** | Yes | **Closed** |
| 9 | **GATE-WIDE: a correct OSD behind the call-check gate on WEAK failed candidates** (#362's live-gate idea; OSD-RESCUE covers only sync score ≥ 14). **SPECCED 2026-12-13 14:34Z on the Product Owner's "yes, spec GATE-WIDE for qa"**: `qa/rr-study/2026-12-13-1434-architect-to-qa-spec-gate-wide.md` (`arch/362-call-check`) | The gate helps where false decodes limit, not CPU; OSD is that stage. 190,440 weak failed round-0 positions a night (score < 14) have never had a correct OSD. Two arms (OSD-RESCUE's path with a lower floor; OSD on tier B's LLRs), gate replayed causally, judged by tests the gate does not use **Measured 2026-12-13 (`qa/rr-study/2026-12-13-1509-qa-to-architect-gate-wide-result.md`): OSD on tier B's LLRs (W-COH), gated, gives 244 a night (0.483 pp; 120 confirmed by WSJT-X, 124 by CALL-CHECK), 51 false, 4.8 : 1, CPU +0.14 %. It MEETS the line. The amplitude version (W-AMP) gives 74, under the line, and is closed. Ruled by the Architect 15:10Z (spec §11): goes to the Product Owner. Caveats: half the gain rests on CALL-CHECK; its unlisted rows pass 71 % (START-CUT 95 %, OSD-RESCUE 87 %); 51 false a night. Architect recommends a build, default OFF, plus one replay** | Yes: about 244 a night at +0.14 % CPU (a lower bound) | **BUILD ordered by the Product Owner 2026-12-13 ("Build, default OFF"): OSD-WEAK, spec `qa/rr-study/2026-12-13-1513-architect-to-qa-spec-osd-weak-build.md`, key `decoder.osdWeak`**. **Built (Developer, reviewed `e365d70a`) and replayed 2026-12-13 (`qa/rr-study/2026-12-13-1626-qa-to-architect-osd-weak-replay-result.md`): non-OSD rows 50,448 of 50,448 identical, 0 lost; +151 matched a night, +145 unlisted passing T-PAIR/T-GRID, 53 failing (5.6 : 1; matched alone 2.8 : 1); CPU median unchanged. Ruled 16:26Z (spec §8): faithful (343 of 356 are the desk's words); Architect recommended default ON. **The Product Owner chose "Default ON" (2026-12-13); it ships with the next sprint PR, and the first live night is the check**. **OSD-ACT (2026-12-13, `qa/rr-study/2026-12-13-1644-qa-to-architect-osd-act-result.md`): 408 of 837 OSD rows a night pass a live pair/grid test, and none of the 67 probably-false rows do. The Product Owner chose: those 408 get spots, UDP and double-click; the rest are hidden by default (`decoder.osdShowUnconfirmed` shows them, marked). Build specced: `qa/rr-study/2026-12-13-1649-architect-to-qa-spec-osd-act-build.md`** | **Shipped: OSD-WEAK and OSD-ACT, default ON (v1.21, PR #371); first live night `20261213_2133` (v1.22) clean** |
| 10 | **DEEP-OSD: order-3 OSD behind the shipped gate**, on OSD-RESCUE's strong path (S3) and OSD-WEAK's weak path (W3). **SPECCED 2026-12-14 15:33Z on the Product Owner's "let's look at the deeper OSD study next": `qa/rr-study/2026-12-14-1533-architect-to-qa-spec-deep-osd.md` (`arch/deep-osd`)**, desk only on GATE-WIDE's night and instruments | Order 2 reaches a word only with ≤ 2 wrong basis bits. Order 3 adds 121,485 candidates, which are cheap to screen, but chance CRC-valid words rise from about 0.26 to about 7.7 a call, so the question is whether the gate holds. OSD-CC: order 2 recovered 161 of 724 strong targets. The O0 ceiling (wrong basis bits against WSJT-X's codeword) comes first **Measured 2026-12-14 (`qa/rr-study/2026-12-14-1559-qa-to-architect-deep-osd-result.md`): neither arm meets the line (ratio met, size missed). S3 net +103 a night (0.204 pp; 76 of 111 WSJT-X-confirmed), 5 false; W3 net +123 (0.243 pp), 26 false, only 26 confirmed; CPU about 0.4 % for both. O0: at e = 3 the true word always won (97/97, 32/32); 81 % of strong targets have ≥ 5 wrong basis bits, so higher orders are closed. Ruled 16:00Z (spec §9): order 3 closes by the line. The Product Owner nevertheless chose "Build strong only": OSD-RESCUE3, default OFF, spec `qa/rr-study/2026-12-14-1602-architect-to-qa-spec-osd-rescue3-build.md`, one replay to decide** **Built (Developer `83589f17`, v1.23, shim 20260096; QA review APPROVED, V-DESK 500/500) and replayed 2026-12-14 (`qa/rr-study/2026-12-14-1707-qa-to-architect-osd-rescue3-replay-result.md`): non-OSD rows identical, matched +44 net a night (59 gained, 15 lost), 30 new unlisted rows all passing the call checks, no measurable CPU. Architect recommends default ON (spec §6). The Product Owner chose "Default ON" (2026-12-14 17:08Z)** | Yes: +44 matched a night (replay) | **Built, default ON, ships in v1.23; W3 closed** |

**Shipped on lean:** PAYLOAD-FIT, XC-ROUND, FINE-GRID, T1-ROUND0, START-CUT (default ON since v1.18; #347 closed 2026-12-12), OSD-RESCUE (`decoder.osdRescue`, default ON since v1.19, PR #368; first live night clean, 2026-12-13; #1 above).
**Closed on lean; reopen only on new evidence:** K2 (Product Owner, 2026-11-29: "not by removing the WSJT-X-listed
neighbours with tier B LLRs"), KNOWN-ERASURE, FIT-DEPTH, XC-REACH, the DT centre 0.6 → 0.7 s (filed), OSD without a
discriminator (GATE-SEP), and the TB-START lottery (no estimator fix).

*Superseded rows (classic era):* the "near-neighbour exclusion zone" and "coherent multi-symbol extraction" rows of the
2026-10-09 version. They are in git history (`5fb9dc1b`). Coherent extraction later shipped as COH-FALLBACK (#253/#264),
and the classic decoder they describe was removed.

### Tier 2 — product quality, independent of decode yield

- **Linux capture** — resampling quality costs weak signals and SNR (#234); raw devices fail (#232).
- **SNR reporting** — the open gain-error document and the unexplained live gap (§3, §6).
- **Hound mode bench test** (#356).
- **Power and mode readout after a reload** (#365).
- **Close out the fixed defect documents** (§6): three describe behaviour that is no longer in the code.

### Tier 3 — infrastructure and hygiene

Carried from 2026-08-27 and **not re-verified**:

- Pin the harness run directory once per battery (a mid-run commit splits results).
- Stop the analyser appending to the trend file on ad-hoc runs.
- File the self-contained-publish crash on real audio capture.
- S3 re-grid, to retire the modulator-defect contamination.
- Ship third-party attribution (required by the licence posture).

---

## 12. The measurement rig

Two instruments, with WSJT-X as the second appraiser in both.

**Gage R&R sweep** (synthetic, known injected truth):

| Scenario | Measures | Gated |
|---|---|---|
| S1 / S1b | Reported SNR accuracy; low-SNR threshold | Yes / No |
| S2 | Reported frequency accuracy | Yes |
| S3 / S3c | Reported time offset; early and late signals | Yes / No |
| S4 | Attribute agreement under density and QRM | Advisory |
| S5 | False positives on signal-free slots | Yes |
| S6 | Real off-air corpus replay | No |
| S7 | Per-message recovery under overlap | No |
| S8 | Realistic 12-station band scene | No |

**Endurance run** (live, unattended, over hours): matched-decode ANOVA, spectrum scan (read **before** any decode
figure), Section 4 trend. Runs longer than 2 h need the Product Owner's explicit go.

**Replay** (a decoder change): one replay of recorded audio against the previous build.

### Traps in the rig

- **The analyser appends to the trend file on every run**, including ad-hoc regenerations.
- **Run directories derive from live `HEAD` per scenario.** Never commit while a run is live.
- **Matched CSVs carry real-callsign text.** Keep them untracked.
- **An uncleared log contaminates every matched CSV.** Clear both decoders' logs before arming.
- **Pooled κ is prevalence-sensitive**; do not read trends across a battery change.
- **Observation ≠ independence.** Decodes cluster by station and cycle.
- **Population helpers may truncate in file order** rather than sample: check what `limit=` does.
- **A new committed `.so`** must be checked for its maximum `GLIBC_` version (it has broken once).

---

## 13. Working rules

| Role | Responsibility |
|---|---|
| **Architect** | Specs, rulings, rankings. Writes for QA. Commits locally; **never pushes or merges** |
| **QA** | Dev tasks, reviews, studies; may refuse a spec whose gates are not mechanical. **The only role that pushes, opens PRs and merges, and only with the Product Owner's go** |
| **Engineer** | A QA peer that never pushes |
| **Developer** | A separate session for any `src/` or `native/` change |

Each role has its own git worktree; one shared memory directory holds the standing rules (`HK-xxx`) and the board.

| Rule | What it requires |
|---|---|
| Minimal testing | Unit tests and review per change; at most one replay; numbers reported, the Product Owner decides |
| Review before any run | A committed review record with the exact commit, before an acceptance or replay run (hook-enforced) |
| Mechanical gates before a push | `pre_merge_check.py` on a clean checkout for a branch with `src/` or `native/` changes |
| One combined PR per sprint | No separate push or PR for reports and records |
| Merge needs explicit sign-off | Green CI is necessary, never sufficient |
| Check gathered data first | Open existing findings before a ruling or design |
| Verify what a green result covered | Which reference, which branch, was a leg skipped? |
| Ask what the instrument already records | A human is an actuator, not a sensor |
| Runs over 2 h | Only with an explicit go |
| Dossier tracks decoder progress | See the scope note at the top |

### Environment notes that waste hours if unknown

The station feeds OpenWSFZ and WSJT-X from the same audio device (direct USB codec, or through a virtual mixer on some
runs: record which). Capture endpoint identifiers change across a replug; the daemon re-resolves them by name. The
Windows console is `cp1252` — write ASCII or reconfigure the stream. CI runs twice per pull-request commit by design.
Only CI's macOS leg says anything about macOS.
