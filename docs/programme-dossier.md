# OpenWSFZ Programme Dossier

**Continuity record — everything needed to resume this project cold.**

| | |
|---|---|
| Compiled | 2026-08-27 21:00Z — refreshed 2026-09-21 (§3a) — refreshed 2026-10-08 (new §3b; §1, §6, §7, §8, §9 touched) — **OSD fix landed 2026-10-09** (§1 point 7, §3b, §6, §7, §8, §9 touched; the other gaps listed in the QA to-do remain) — **2026-12-12 17:27Z: decoder options re-ranked (§1 point 8, §11 Tier 1 only). Every other section is still as of 2026-10-09 and predates the lean decoder** |
| Native shim | `20260046` at compile; **`main` is now `20260060`** (the OSD sign fix, §3b; merged 2026-10-09, PR #221, and deployed on the station that day) |
| Last full S1–S8 sweep in this document | `22b749c` (2026-08-27) — overall **PASS**; §3, §5 and §12 are **as of that sweep and were not re-measured** |
| Open GitHub issues | 6 at compile → 8 at the first refresh → 16 at the 2026-10-08 one → **19** on 2026-10-09 (§7; #215 closed, #217 to #220 added) |

> **Scope and authority.** This is a navigational document. Where it and a dated report
> disagree, **the report is authoritative for its own run** and this dossier is stale.
> Figures in §3 and §5 were re-derived independently from the run's matched CSVs rather
> than quoted from the report. **§3a bridges that sweep to 2026-09-21 and §3b bridges 2026-09-21 to 2026-10-08**: read
> them together with §3 and §5, not instead of them.
>
> **Standing rule (Product Owner, 2026-12-12):** this dossier is kept up to date with decoding-improvement progress.
> Every decoder ruling, result, ship, opened or closed option, or re-ranking updates §11 Tier 1 (and §1 point 8 and the
> header date when they change). The update goes in the same branch as the ruling or result it reflects.

---

## 1. Resume here

If you read nothing else, read this.

1. **The product works and its measurement system is sound.** The last full S1–S8 sweep
   passed every ratified gate. Measurement repeatability is excellent — %GR&R well under
   1% on all three continuous responses.
2. **The one material product problem is decode yield against WSJT-X**, specifically on
   overlapping and near-neighbour signals. This is **D-001**, and it is the whole story of
   the last three months.
3. **Decode performance has been flat since 2026-06-20.** The large early gain came from
   the D-009 fix in June. Eight sweeps since show no trend. Effort in that window went into
   *instruments and diagnosis*, not shipped decode changes.
4. **The remaining gap is localised, not diffuse.** Every one of the 46 co-channel misses
   in the latest sweep occurs at a frequency separation between 5 and 19 Hz. That band has
   an established cause and a measured footprint.
5. **The fix space is narrow because most of it is already closed.** Three of the four
   obvious remedies are under standing prohibition after being tried and reverted.
6. **Since 2026-08-27 (see §3a):** the decoder default moved (`osdNhardMax` 60→40), the
   passband change shipped, the live decode gap was re-measured on real audio, and a
   **near-neighbour remedy was built, measured and rejected — that line is parked by the
   Product Owner, not closed.** Points 3 and 4 above are as of 2026-08-27.

7. **Since 2026-09-21 (see §3b):** the native OSD fallback was found to receive **sign-inverted input** (issue #215), so
   every OSD accept since shim `20260025` was a chance CRC hit and **no OSD-based figure may be read as evidence about a
   correct OSD** that predates the fix. **The fix was merged 2026-10-09 (PR #221, shim `20260060`) with `osdNhardMax` 24, a small
   measured gain on replay (§3b), and is deployed on the station: a new data era starts at 2026-10-09 14:01:15Z.** The
   decode-improvement programme is the Captain's priority.

8. **Since 2026-10-09 (not bridged section by section; read `docs/decoder-rebuild/plan.md` §0 and the git log):** the
   decoder was rebuilt. The **lean** decoder became the default on 2026-11-26 (v1.1), and the classic decoder was
   **removed** on 2026-11-29 (PR #316, v1.3). The Product Owner ruled on 2026-11-27 that lean is a new decoder, so
   classic-era closures in §8 and §9 are a prior for it, not a ban. **WSJT-X is not an oracle** (Product Owner,
   2026-12-12): a decode WSJT-X did not list is not therefore false; CALL-CHECK (every callsign seen again, plus the
   pair) judges it. **The decode options still open on lean are ranked in §11 Tier 1.** §3–§10 and §12 describe the
   classic decoder and its era. Treat them as history until someone refreshes them.

> **Before proposing any work, read §8 (closed routes) and §9 (prohibitions).**
> This programme has repeatedly re-derived conclusions that were already on disk, and has
> burned three build cycles on a remedy that was already dead. The single highest-value
> habit here is reading the existing findings before reasoning.

---

## 2. What OpenWSFZ is

A daemon-plus-web-GUI FT8 amateur-radio station: it captures receiver audio, decodes FT8
traffic, displays decodes, and can run automated QSOs including transmit, logging and spot
reporting.

- **Runtime** — .NET daemon (`OpenWSFZ.Daemon`) with a browser front end over WebSocket;
  audio via WASAPI on Windows.
- **Decoder** — native `libft8.dll`, a vendored fork of `kgoba/ft8_lib` v2.0, reached by
  P/Invoke through a shim.
- **Reference instrument** — WSJT-X, run side-by-side on identical audio.

### Component map

| Area | Path | Notes |
|---|---|---|
| Decode pipeline | `src/OpenWSFZ.Ft8/` | Framing, interop, decoder orchestration |
| Native decoder | `native/ft8_lib_vendor/` | Vendored ft8_lib plus `refine/` additions |
| Patched decoder TU | `native/ft8_lib_build/patched/ft8/` | **Only** `decode.c` is patch-vendored here |
| Audio capture | `src/OpenWSFZ.Audio/` | WASAPI capture, device selection |
| QSO automation | `src/OpenWSFZ.Daemon/` | Caller/answerer services, ADIF logging |
| Web GUI | `src/OpenWSFZ.Web/`, `web/js/` | Decode panel, settings, WebSocket hub |
| Measurement rig | `qa/rr-study/` | Gage R&R harness, scenarios, analyser |

**Licence posture.** The repository is AGPL-3.0. Standing policy is **permissive-only**
(MIT / BSD-2 / BSD-3 / ISC) for incoming third-party code. No GPL-derived code may be copied
in from WSJT-X or anywhere else — read for method only. Third-party attribution is not yet
shipped and is outstanding work.

---

## 3. Current state

As measured by the 2026-08-27 full sweep.

| Measure | OpenWSFZ | WSJT-X | Gap |
|---|---:|---:|---:|
| S7 co-channel recovery | **78.60%** | 97.67% | −19.1 pp |
| S8 realistic band scene | **91.67%** | 96.67% | −5.0 pp |
| S4 message recovery | **66.67%** | 64.81% | +1.9 pp |
| S1 SNR bias | +1.22 dB | +0.75 dB | both within ±2 dB |

### Ratified gate status

| Gate | Scope | Value | Verdict |
|---|---|---:|---|
| %GR&R / ndc | S1 reported SNR | 0.3% / 24 | PASS |
| %GR&R / ndc | S2 reported frequency | 0.0% / 1503 | PASS |
| %GR&R / ndc | S3 reported DT | 0.4% / 21 | PASS |
| FP event rate (95% UB) | S5, both appraisers | 0/60, UB 4.87% | PASS |
| SNR bias | S1 OpenWSFZ | +1.22 dB | PASS |
| Attribute κ | S4+S5 pooled | 0.588 | **Advisory — not evaluable**, see §12 |

**Overall verdict: PASS.**

### Recently shipped

- **F-001 R5 L1+L2 slice** — callsign-parse hardening at five of six comparison sites;
  the sixth deliberately unchanged and documented.
- **Sweep report corrections** — four review corrections landed, including two harness
  defects (an S8 station-pair collapse, and a verdict printed beside the wrong metric).
- **Tooling** — `pre_merge_check.py` gained `-h`/`--help`; a Windows console encoding
  crash fixed.

---

## 3a. Since 2026-08-27 (refreshed 2026-09-21)

A **status table, not a measurement**. Each row's evidence is in the dated report it names,
and that report is authoritative. Figures appear here only where a report sanctions them, and
always with the qualifiers that travel with them.

| Workstream | State | What to know |
|---|---|---|
| **NHARD40-DEFAULT** | Shipped, closed | `osdNhardMax` **60 → 40**, ratified by the Product Owner (`BAR_S = 0.05`); PRs #160–#162 plus a config-migration fix. **The live station has run `nhard` = 40 since 2026-09-12 11:52:18Z**, and 40 is also the code default. 🛑 Live data from before that instant is `nhard` = 60 — **never pool across it.** Report: `qa/rr-study/2026-09-12-1029-architect-nhard40-default-cc-acceptance.md` |
| **PASSBAND-140** | Shipped, on `main` | PRs #175/#176, shim `20260051`. Reports: `2026-09-14-1707-qa-to-architect-passband-140-result.md`, `2026-09-14-1716-architect-passband-140-acceptance-ruling.md` |
| **LIVE-GAP-NOW** and **THRESH-A** | Closed | The live decode gap was re-measured on real audio. **Live headline: recovery `A1` = 61.09%** (`R_wild`; `R_base` 59.39%; 91,046 reference rows; corpus C2, 20 m, reference = WSJT-X #1, binary `6b2e16a6`, `nhard` 60). **No candidate-stage follow-up is licensed.** Reports: `2026-09-12-1930-qa-to-architect-live-gap-now-result.md`, `2026-09-13-1117-architect-live-gap-now-acceptance-and-seam-diagnosis.md`, `2026-09-12-1756-qa-to-architect-thresh-a-result.md`, `2026-09-13-1117-architect-thresh-a-acceptance-and-t2-decision-note.md` |
| **OSD false-accept audit (`OSD-FA-A`) and `F-001` L3** | Audit complete; L3 closed at ROW 3 (#156); the L3 feature is **parked** | The audit's detector is blind to weak stations — read the report's own limits before citing any of its rates. Reports: `2026-09-11-2204-qa-to-architect-osd-fa-a-e3-result.md`, `2026-09-11-2210-architect-osd-fa-a-e3-acceptance.md` |
| **False-positive regression / parity** | Regression **closed**; parity **parked**, not closed | **There is no supported false-positive regression, and no baseline ever existed to regress from** (Product Owner, 2026-09-05); the two regression multiples once quoted are withdrawn and are not to be cited. FP figures may be cited only through the reports' own guards: `qa/rr-study/2026-09-05-1517-architect-to-qa-ruling-s5-standalone-adjudication.md`, `qa/rr-study/fp-parity/results/` |
| **`F-001` hash misresolution (#132)** | Fixed, closed 2026-09-12 | PR #138 (unique-match suppression). #60 tracks the two residuals it does not address. Eviction of hash-table entries is de-scoped (§9) |
| **`NBR-A`, `WIN-A`** | Closed 2026-08-29/30 | See §8 and §9 |
| **`DENSITY` — the near-neighbour cost** | Measured; remedy **tried and rejected**; **line PARKED by the Product Owner on 2026-09-21 (not closed)** | Live cost priced at **≈ 4.30 pp** of reference recovery, concentrated in the **first decode pass** — 🛑 **always with its qualifiers: corpus C2, `nhard` 60, binary `6b2e16a6`, before PASSBAND-140.** The mechanism arm (`DENSITY-MECH`) is **void**: do not attribute the loss to extraction. The remedy arm (`DENSITY-REMEDY`): a runtime read-out of the suppression parameters shipped (PR #184, on `decoding_improvement` only); the bench ranked narrowing the ±1-bin footprint; **the live replay on real audio (5,222 cycles) rejected both finalists** — the decodes they added were far more often uncorroborated by the reference decoder than what is already emitted, and the recovery gain fell short of the ratified bar. **The suppression-parameter family is closed**; nothing is armed. Reports on `main`: `2026-09-18-1348-qa-to-architect-density-live-result.md`, `2026-09-18-1433-qa-to-architect-density-mech-result.md`, `2026-09-18-1452-qa-to-architect-density-mech-a1-result.md`. The Stage 0–3 reports of the remedy arm are on branch `qa/density-remedy`, **not yet on `main`** |
| **`E4-STAGE2` — channel fading / drift** | Parked | No result to cite. Fading is **not** established as a common cause of the gap |

**Guards that travel with everything above**

- `A1` is quoted with its qualifiers or not at all. The earlier per-cause components in §8 (`X1`, `T1`, and the
  `C-GAP-D` figure in the reports) **predate the 2026-08-22 SNR-collapse fix and must not be summed into a
  gap budget.**
- **A raw C-ABI replay is not the live path.** The live `ALL.TXT` is written *after* the plausibility filter and
  text de-duplication, so a replay counts junk the application would have dropped.
- **Bench figures are never live estimates.** Bench junk emission on synthetic noise is not a live false-positive
  rate, and reported SNR on the bench saturates at +16 dB, so no bench statement covers a stronger blocker.
- **"Uncorroborated" is not "false".** It means the one reference decoder has no matching row.
- **A decoder text difference across processes is not evidence of a decode difference.** The callsign hash
  table is process-global and session-lived, so a hashed callsign's *rendering* depends on what was decoded
  earlier in the process. Compare outcome fields, never rendered text; counts are unaffected.
- The GitHub issue progress comments (in particular [#3](../../issues/3)) are kept current and are the
  fastest way to see what has moved since this table.

---

## 3b. Since 2026-09-21 (refreshed 2026-10-08)

A **status table, not a measurement**; the named report is authoritative. Every figure carries its qualifiers: replay,
one band and night unless stated, never pooled across the boundaries below.

| Workstream | State | What to know |
|---|---|---|
| **OSD sign inversion (#215)** | Found 2026-10-06 (QA), verified from source; **fixed: PR #221 merged and deployed 2026-10-09, issue closed** | `osd_decode` reads positive = bit 0; the extractor and BP produce positive = bit 1; the call sites passed the array un-negated, so **every OSD accept since shim `20260025` was a chance CRC-14 hit**. 🛑 **Never cite `NT`, `CC`, `E3`, `OSD-FA-A` or D-009 R5 as evidence about a *correct* OSD.** Removing the inverted OSD gained **+0.074 pp [+0.020, +0.146]** (OSD-OFF, ruled a gain; one 40 m night, replay). The fix (shim `20260060`: one array read by OSD and its acceptance gate, plus a replay-only switch) passed QA's sign and identity checks. `nhard` had been set on the inverted output and was re-derived on the corrected one: TRAIN (621 cycles, one 40 m night) chose **24**, the lower edge of the grid, so **`osdNhardMax` now defaults to 24** (valid range [24, 100], an existing install's 40 migrated once; FR-085). **Decision replay (TEST, 860 cycles of a different 40 m night, replay): F-GO, NET +0.208 pp [+0.117, +0.326] of WSJT-X's decodes, ΔU −0.073 [−0.090, −0.058] not-confirmed per cycle** (about one extra decode per 16 cycles; recomputed independently by the Architect). It is **a correctness fix with a small dividend, not a decode-rate lever**; never cite TRAIN's +0.158 pp (it chose the value) as the gain. SNR reporting is unchanged (the S1 bias difference between R&R runs lives in the recorded audio). Limits: replay, one band, Test B's not-confirmed count is an upper bound on false decodes; not measured live. Reports `qa/rr-study/results/2026-10-08-osd-fix/report_train.md`, `…/2026-10-09-osd-fix-test/report_test.md`; OpenSpec change `osd-sign-fix` (archived, FR-084) |
| **SUB-FEAS — residual-decode subtraction** | Merged (#196, v0.53); **ON by default since 2026-10-02 (v0.54)** | Offline, data-aided subtraction recovered a **NET +8.89 pp [8.01, 9.75]** on one 40 m corpus, one pass (cite the NET, never a raw gross). A later flag-OFF/ON replay read +11.73 pp [11.41, 12.03] on one night: 🛑 **never difference it against +8.89**, and never pool flag-ON with flag-OFF runs. Whether the extras are real is **not answered**; a band-D false-positive watch flag stands as an upper bound |
| **Early decode (#122 step 4)** | Merged (#208, v0.56), on by default | A decode of the first 13 s of each window, shown on the decode panel only, marked *early* until the final decode confirms it (FR-083, shim `20260058`). Nothing early reaches ALL.TXT, UDP, the QSO automation or the archive |
| **NHARD-REP — `nhard` 60 vs 40** | **Closed** (N-CLOSED), 2026-10-06 | NET (60 vs 40) **−0.58 pp [−0.79, −0.41]** of WSJT-X's decodes on a 1-in-10 sample (311 cycles) of one 40 m night; 40 stays. The reading is of an OSD that was sign-inverted, so it measures what `nhard` did to chance accepts |
| **COH-GAIN — coherent bit formation as a fallback (D-001 limb 2)** | Offline study complete; a build spec is written, **nothing built** | Pooled over 8 samples the fallback recovers **+1.37 pp [+1.06, +1.67]** (marginal, offline), but returns CRC-valid **wrong** payloads (3,382 correct recoveries against 1,567 wrong). The wrongs are classified (WRONG-ID); a strength gate does not meet its bar; the field-level and encoder-level identification arms gave no reading. The step-3 build spec (flag-gated, default OFF) is stacked behind the OSD fix |
| **Decode-improvement programme** | Captain's priority #1 (2026-10-05) | B (`nhard`) done; A (CQ-AP) demoted because WSJT-X's AP is OFF on this station; C (#122 latency) measured first; A′ is COH-GAIN above |

**Boundaries that travel with everything above.** **From 2026-10-09 14:01:15Z (the first decoded cycle) the station runs the OSD fix (shim `20260060`, `osdNhardMax` 24): never pool with decodes before it (`nhard` 40, sign-inverted OSD).** `nhard` = 40 held on the station from 2026-09-12 11:52:18Z to then: never pool with earlier `nhard` = 60 data. Subtraction flag-ON runs start 2026-10-02 10:23:45Z: never pool with flag-OFF. `FT8_SHIM_VERSION` identifies nothing; pin the DLL SHA-256. A raw C-ABI replay is not the live path (§3a).

---

## 4. Architecture essentials

Four facts about the decode path that took six weeks to become visible, because every early
investigation aimed downstream of them. They explain most of the programme's history.

1. **There is no sync refinement.** Candidate search feeds `ftx_decode_candidate()`
   directly — the candidate's *quantised grid position* goes straight into likelihood
   extraction.
2. **The lattice is coarse.** `K_TIME_OSR = K_FREQ_OSR = 2` over 6.25 Hz tone spacing and a
   0.16 s symbol gives a **3.125 Hz / 0.08 s** lattice; worst case ±1.5625 Hz and ±0.04 s.
3. **Extraction is non-coherent, magnitude-only, single-symbol.** `ft8_extract_symbol()` is
   a max-log over 8 magnitude bins, phase discarded. `ft8_decode_multi_symbols()` exists
   with **no call site**.
4. **This is architectural, not parametric.** It is why a 45-point parameter sweep bought
   **+0.109 pp**. Do not propose parameter sweeps against it.

### Facts that will cost you if you miss them

| Fact | Why it matters |
|---|---|
| `ALL.TXT` fields are `[4]` SNR, `[5]` DT, `[6]` frequency | Confusing `[5]` and `[6]` does not merely corrupt a result — it **exactly inverts** the on-grid/off-grid contrast |
| Reported frequency is **integer Hz** | The lattice residual has only 13 possible values; the time axis is **not identifiable** from log output at all |
| Native sources are mostly *not* in the repo | Only `decode.c` is patch-vendored; everything else compiles from the vendored upstream tree |
| Hashed callsigns resolve to `<...>`, never discarded | An unknown hash costs message *text* only — the decode is not lost |
| The QA synthesiser is **encoder-only** | A round-trip through it tests self-consistency, not alignment. It drives the real decoder unmodified |
| `FT8_SHIM_VERSION` identifies nothing | Versions have collided across branches. **Pin the SHA256** and assert it against a manifest — never infer a build from a label |

---

## 5. D-001 — the decode gap

The central product problem, and the subject of essentially all investigative work since
June: OpenWSFZ recovers fewer signals than WSJT-X when signals overlap or sit close in
frequency.

### Evidence base

| Source | Population | Result |
|---|---|---|
| S7 synthetic, co-channel | 215 messages, controlled overlap families | 78.6% vs 97.7% |
| S8 synthetic, band scene | 12 stations × 5 trials | 91.7% vs 96.7% |
| S6 off-air corpus replay | 42 real WAVs, 2,799 observations | 69.7% of WSJT-X |

### Where the deficit actually sits

Attributing every one of OpenWSFZ's 46 S7 misses to its scenario part gives an unusually
clean result: **all 46 occur at frequency separations between 5 and 19 Hz.** Every part at
ΔF ≥ 25 Hz decodes perfectly. On S8, all five misses are a single station 12 Hz from its
neighbour.

| Miss family | Misses | ΔF | Status |
|---|---:|---:|---|
| Near-neighbour, weaker signal | 15 | 7–11 Hz | Open |
| Near-neighbour, equal level | 11 | 5–6 Hz | Open |
| 3-stack co-channel | 15 | 19 Hz | Structural — waived 2026-06-22 |
| Co-channel 2-stack | 5 | 7–13 Hz | Open |
| **Everything else** | **0** | — | — |

### The exclusion zone, measured

A dedicated arm established the mechanism causally: removing the interfering neighbour —
nothing else changed — flips the victim station from **0/100 to 100/100**. The locus is
**extraction**, not candidate selection, and the level dependence is a **~3 dB knife-edge**.

| ΔF | Tone bins | Recovery |
|---:|---:|---:|
| 6.25 Hz | 1 | 0% |
| 12.00 Hz | ~2 | 0% |
| 18.75 Hz | 3 | 0% |
| 25.00 Hz | 4 | 27% |
| 31.25 Hz | 5 | 98% |
| 50.00 Hz | 8 | 100% |

**The newest and least expected datum:** at *exactly* co-frequency (ΔF = 0) a 6 dB weaker
signal survives 5/5, while at 9 Hz the same deficit dies 0/5. Partial bin overlap appears to
be the hazard, not overlap as such. **That point rests on N = 5 — it is a lead, not a
result.**

### What closing this family would be worth

| Scenario | Now | If closed |
|---|---:|---:|
| S7 | 78.60% | ≈ 90.7% (+12.1 pp) |
| S8 | 91.67% | 100% (+8.3 pp) |

That would take S8 **past the reference decoder** and close roughly two-thirds of the S7
gap. It is an upper bound, and assumes one mechanism and one fix for the whole family —
which is exactly what is not established.

---

## 6. Defect register

Documents live at repository root as `DEFECT-*.md`. The **State** column is **as of 2026-08-27**
except where a row says *updated 2026-09-21*; verify a row against its issue before relying on it.

| Defect | Severity | Locus | State |
|---|---|---|---|
| **12-bit hash misresolution** — the hashed-callsign lookup named the *wrong* station | High, product-facing | `ft8_shim.c` | **Fixed** *(updated 2026-09-21)* — PR #138, unique-match suppression; #132 closed 2026-09-12. Two residuals are tracked in #60 |
| **Reported SNR carries a gain error**, not an offset — `ours ≈ 0.6865 × ref − 4.742 dB` | Moderate–high, product-facing | `ft8_shim.c` | **Open** |
| **Decode panel latency** — app consumes ~24% of the actionable QSO window | Moderate | `Ft8Decoder` / web | Filed, not pursued |
| **Cycle discard on restart** — valid cycles dropped for up to 15 s after restart | High | `Daemon/Program.cs` | **Open** |
| **WebSocket status omits `DecodingEnabled`** — GUI misreports state after restart | High | `WebSocketHub.cs` | **Open** |
| **Cross-platform decoder** — decoder Windows-only per its own document (NFR-001) | High | `Ft8LibInterop.cs` | Document never formally closed; Linux/macOS binaries are built and CI-tested — **verify current status before citing** |
| **Capture clock drift** — silent total decode loss after ~13 h | High | `CycleFramer` | Resolved (`be5960a`) |
| **Native stack overflow** on PCM residual | High | `ft8_shim.c` | Moot — feature reverted |
| **OSD fallback receives sign-inverted LLRs (#215)** *(added 2026-10-08)* | High, correctness; small in decode-rate terms | `native/.../decode.c` | **Fixed** (shim `20260060`; PR #221 merged and deployed 2026-10-09); see §3b |
| **Modulator positive-DT clamp** — mislabelled synthetic truth for 2 of 10 parts | High, measurement integrity | `qa/.../modulator.py` | Fixed — see below |

> **Outstanding consequence of the modulator defect.** Because synthetic truth was wrong for
> 2 of 10 S3 parts from 2026-06-06 onward, **every S3 bias, linearity and GR&R figure since
> that date was scored against wrong truth for those parts.** An S3 re-grid and a follow-up
> pre-registration remain open. Separately, the WSJT-X DT convention offset (`0.55 s`) is an
> *unknown-accuracy correction, not a stable constant* — measured between 0.531 and 0.674
> across three builds.

---

## 7. Open GitHub issues

| # | Title | Substance |
|---|---|---|
| [#3](../../issues/3) | D-001 co-channel and weak-signal decode gap | The central issue. **Its stated fix path is now closed** — it proposes successive interference cancellation, which is prohibited. **The issue body's headline figures are stale (quotes ~46%; the 2026-08-27 sweep read 78.6%); its progress comments, the latest dated 2026-09-21, carry the current state — see §3a.** |
| ~~[#132](../../issues/132)~~ | 12-bit hash collisions resolve to the wrong callsign | **Closed 2026-09-12** by PR #138 (unique-match suppression). The figures below are the **pre-fix** measurements, kept as the record of why it mattered: 16,320 distinct callsigns seen against a 4,096-entry table; 50.9% of resolved queries had ≥2 entries sharing a code; callsign-level disagreement 51.3% on the measurable subset, decode-level 37.9%. A wrong name is loggable — worse than an honest `<...>`. |
| ~~[#215](../../issues/215)~~ | Native OSD fallback receives sign-inverted LLRs | **Closed 2026-10-09** by PR #221 (shim `20260060`, `osdNhardMax` 24); see §3b |
| #217, #218, #219, #220 *(added 2026-10-09)* | Two CI test flakes (#217 remote-daemon-restart 3.5(a), #218 A-01 2.2; fixes are in PR #221, awaiting CI evidence); a GUI request (#219: early decode rows get a dark tint and bold); early rows marked *unconfirmed* although the same text is in the same cycle's final rows (#220: the S4 stimulus repeats texts on purpose and both decode paths drop duplicates separately; not planned) | Not decode-rate issues; see each issue |
| #213, #212, #209, #195, #194, #192, #189 *(added 2026-10-08)* | PTT config vs running daemon (#213); GUI loses state on resize and on Settings (#212); config absent-key defaults (#209); external-reporting follower URL (#195); R&R captured-audio WAVs (#194); QSO caller RR73 parse (#192); TX endpoint stale-ID class (#189) | Not decode-rate issues; see each issue |
| [#122](../../issues/122) | Decode panel latency consumes ~24% of the QSO window | A budget problem, not a stall. TX occupies 12.64 s of the 15 s slot leaving ~2.36 s; decodes land at p50 ~15.56 s. No work authorised. |
| [#111](../../issues/111) | D-001 attribution rests on a single session | The "98.5% decoder-side" split — load-bearing for closing the whole capture thread — comes from *one* 21-minute session, one device, one band. Risk is asymmetric. |
| [#60](../../issues/60) | F-001 ~2–4% genuine hash-resolution gap | Structural cold-start explains 92–95%; a genuine residual of 3.68% / 2.12% persists across two independent nights. Root cause undetermined. |
| [#59](../../issues/59) | Pooled attribute-κ gate not ratifiable | Its original blocker (a matcher ceiling effect) **is fixed**. A second, independent blocker was raised 2026-08-27: κ is sensitive to the S5 negative count, which has since changed. |
| [#180](../../issues/180) | Flake: `QsoAnswererServiceTests.TransmitAsync_CancelledMidKeyDown_StillCallsKeyUpAsync` (macOS CI) | Label `flake`. One failure on the macOS leg, not reproduced on the other platforms; the merged diff did not touch the code under test. A CI-reliability issue, not a product defect |
| [#181](../../issues/181) | Race: `CatPollingService.StopAsync` `NullReferenceException` on `_cts` under concurrent `DisposeAsync` | Label `flake`. Seen once on Ubuntu; the sibling run of the same code passed. Filed as a race in the service's shutdown path |
| [#185](../../issues/185) | Flake: `BackgroundColdStartE2ETests.ColdStartBackground_CreatesExactlyOneLogFile…` (macOS CI) | Label `flake`. The test asserts the `logs` directory immediately after the orchestrator exits, without waiting for the detached worker that creates it — a check-then-act race read from the test source, **not reproduced**; one red then green on the same commit. Fix proposed in the issue (poll, do not assert once) |

---

## 8. Investigated angles and closed routes

The most valuable section for anyone resuming. Each of these consumed real effort;
re-proposing one wastes it twice.

### Closed with a real finding

| Arm | Question | Outcome |
|---|---|---|
| `F-NBR-A` | Why does one S8 station never decode? | **Neighbour is causally necessary and sufficient** (0/100 → 100/100 on ablation). Zone 3–5 tone bins; ~3 dB knife-edge; locus = extraction |
| `X1` | Is band a first-order term in the gap? | **Yes** — +5.70 pp standardised, falling only to +4.83 pp under the finest SNR stratification the corpus supports. *(Predates the 2026-08-22 SNR-collapse fix — do not sum with other components into a gap budget; §3a.)* |
| `X2` | Does crowding drive recovery? | **Yes** — +17.22 pp at the density floor vs the crowded regime, and *not* an SNR-composition artefact |
| `T1` | Does frequency quantisation cost decodes? | Real but small — 3.16 pp, **a floor not a point estimate**. Never publish a "corrected" version of this figure. *(Predates the 2026-08-22 SNR-collapse fix — do not sum into a gap budget; §3a.)* |
| `C.1` | Does the candidate cap bind? | Swept 140/300/600 → +0.93% at 300, byte-identical at 600. The family is **bounded** |
| `P2` | Does PCM input scale cost decodes? | **No** (≤0.5 pp across ±18 dB). Closes input scaling permanently |
| `D-009` | Can parameters close the gap? | 45 parameter points bought **+0.109 pp**. This established the gap as architectural |
| `NBR-A` *(2026-08-29/30)* | Can the neighbour-exclusion mechanism be calibrated on the bench? | **No — calibration closed, not to be re-specified a third time.** No level sustained a readable run of five contiguous points, so the mechanism question (tone-set contention vs tile artefact) stays **unresolved**; this closes a calibration question, not the mechanism question. Report: `qa/rr-study/2026-08-30-0056-qa-to-architect-nbr-a-amendment-2-result-row0c-prime-fires-hard-close.md` |
| `WIN-A` *(2026-08-29)* | Would a different analysis window (Hamming, Blackman) help? | **Closed by the Product Owner — Hann stays.** Closed on a failed pre-registered precondition, **not** on a decode verdict, so none is quoted. Hamming helps only near one geometry and *hurts* outside it. Blackman was never built. Reopening needs a fresh pre-registration with the leakage metric shipped as code |
| Eviction from the hash table *(2026-08-30)* | Would clearing the oldest entries when the table fills recover callsigns? | **De-scoped.** Every eviction policy measured was worse than doing nothing on decode-level net, although a callsign-level view looked better (the population was selected on the outcome). A named bar remains: beat fill-and-freeze at equal memory on decode-level net |
| `LIVE-GAP-NOW`, `THRESH-A` *(2026-09-12/13)* | What is the live gap now, and does a candidate-stage threshold close it? | **Closed; no candidate-stage follow-up licensed** (§3a) |
| `FP-REGRESSION` *(2026-09-05)* | Did the false-positive rate regress? | **Closed: no supported regression, and no baseline ever existed.** This is *not* a finding that no small regression exists — the study was nearly blind below about 2.25×. Read the ruling's guards before describing it |
| `DENSITY-MECH` *(2026-09-18)* | Which mechanism causes the near-neighbour loss? | **Void** — the oracle it used is not the production path. Do not attribute the loss to extraction. Reports under `qa/rr-study/2026-09-18-14*` |
| `NHARD-REP` *(2026-10-06)* | Is `nhard` 60 better than 40? | **Closed: no** (−0.58 pp, §3b). Read on an OSD that was sign-inverted |
| `OSD-OFF` *(2026-10-06/07)* | Does removing the inverted OSD change anything? | Small gain, +0.074 pp [+0.020, +0.146]; led to the sign fix (#215), not to a default change |
| `OSD-FIX` *(2026-10-07 → 09)* | Does a corrected OSD help, and at which `nhard`? | **Closed: F-GO, a small gain** (§3b): calibration chose `nhard` 24; decision replay on a different night NET +0.208 pp [+0.117, +0.326], ΔU −0.073 [−0.090, −0.058]; replay, one band, not measured live. SNR reporting unchanged (`S1-SNR-REPLAY`). Merged and deployed 2026-10-09 |
| `DENSITY-REMEDY` *(2026-09-19 → 21)* | Can a suppression-parameter change remove the near-neighbour cost? | **Tried and rejected on real audio; parameter family closed; line parked (§3a).** On real audio the bench effect does appear where a strong neighbour is visible, but it is small, and the variants' added decodes were far less often corroborated by the reference decoder than existing output |

### Void, retracted or abandoned — read before re-deriving

| Item | Why it died |
|---|---|
| **Spectral locality** — *retired* | Four attempts, **zero readings**. Local-vs-diffuse is permanently unanswered and the route is decided without it. Do not re-propose under any name. X1/X2 are unaffected and remain citable |
| **`jt9 -d 3` as a reference decoder** — *void* | +93.8% vs OpenWSFZ and duplicate output pairs. Replacement: fresh WSJT-X on identically replayed audio |
| **The M-series** (proxy measurement of the refiner) — *abandoned* | The study design introduced a confound the real integration would never have had. Much of five rounds chased it |
| **Phase B kill gate** — *void, not failed* | The instrument-gain precondition still fires. The route **must not be called dead** — no verdict may be read from it |
| **`A` = 15.55, `k_50` = 13** — *uncitable* | Computed but voided at an instrument check. Never cite in any form |
| **"17m runs 2–3 points above 20m"** — *retired* | Under exact density × SNR standardisation it is +0.76 to +1.34 pp. Do not carry the old figure forward |

---

## 9. Standing prohibitions

Binding on all work. Each was earned by a failed attempt, and several were re-proposed after
closure — which is why they are stated this bluntly.

- **Subtract-and-resynthesise is DEAD.** Built three times, reverted three times, plus two
  production access violations. Best hypothesis: *you cannot subtract a signal you cannot
  locate* — templates sit on a coarse lattice.
- **The candidate-budget family is CLOSED TWICE.** No caps, no extra passes.
- **Input scaling is CLOSED** — normalisation, AGC, softmax/temperature, equalisation.
- **Oversampling ratio 2 → 4 is not closed**, but earns its own pre-registration *with
  false positives as the primary metric*, not recall.
- **The analysis-window family is CLOSED — Hann stays** (Product Owner, 2026-08-29). Covers Hamming and
  Blackman together.
- **Hash-table eviction is DE-SCOPED** (2026-08-30). Only a named bar reopens it: beat fill-and-freeze at
  equal memory, on decode-level net.
- **`NBR-A` calibration is CLOSED.** Do not re-specify it a third time.
- **The `DENSITY-REMEDY` suppression-parameter family is CLOSED, and the density line is PARKED by the
  Product Owner (2026-09-21).** Do not arm a variant run, a new family or a diagnostic on it without the
  Product Owner reopening it.
- **No OSD-based evidence is evidence about a correct OSD** (#215, §3b): do not cite `NT`, `CC`, `E3`, `OSD-FA-A` or D-009 R5 for one. The corrected OSD has its own measurement now (`OSD-FIX` TEST, §3b): cite that, with its limits, and nothing from before it.
- **Never pool across the `nhard` 60 → 40 boundary (2026-09-12 11:52:18Z), the subtraction flag-ON boundary (2026-10-02 10:23:45Z) or the OSD-fix boundary (2026-10-09 14:01:15Z: `nhard` 24, corrected OSD).**
- **Never re-read a closed gate with a better metric.** That earns a new pre-registration.
- **Never treat a rendered-text difference across processes as a decode difference** (§3a) — compare outcome
  fields.
- **Privacy:** only synthetic `Q`-prefix callsigns in version control. Real-callsign text
  appears in matched CSVs and raw logs — all gitignored; verify per file, never assume.

---

## 10. Open decisions

Owed by the Product Owner. Work is blocked or ambiguous until each is answered.

| Decision | Options / recommendation | Blocks |
|---|---|---|
| **Near-neighbour route** *(updated 2026-09-21)* | **Answered for now: PARKED by the Product Owner.** The bounded arm was run (`DENSITY-REMEDY`) and its candidate was rejected on real audio (§3a). Still open, and the Product Owner's alone to reopen: a new family starting from a bench mechanism, or a diagnostic of the decodes lost where no stronger neighbour exists | Nothing is armed |
| **Fixed κ negative count** | Ratify a fixed S5 negative count, or accept that pooled κ stays non-comparable across the battery change | #59; any κ-based gate |
| ~~**Hash misresolution remedy**~~ *(resolved 2026-09-12)* | Chosen and shipped: unique-match suppression (PR #138) — a wrong name is worse than `<...>`. Two residuals remain, tracked in #60 | — |
| **SNR gain-error correction shape** | The correction form is itself the open question — recalibrate the formula vs. correct downstream | Product-facing SNR, spots |
| **Shim version renumbering** | Versions collide across unmerged branches; a renumbering proposal awaits sign-off | Branch merges |
| **Git history purge** | ~96 MB of per-row JSON dumps. Explicitly *not urgent*; must not pre-empt decode work. A rewrite invalidates every commit SHA cited in reports | Nothing — deferred |

---

## 11. Potential improvements

### Tier 1 — moves the product (lean decoder; re-ranked by the Architect 2026-12-12 17:27Z, `main` `ebbddf02`)

The Architect's ranking, by likely gain against cost. **Nothing here has started, and each item needs the Product Owner's
go.** The step shown is the first one. Each first step is desk work on data already on disk: no build, and no replay.
The figures come from the reports named, and keep their limits. None is a promised gain.

| # | Option | Why it ranks here | Size known? | First step |
|---|---|---|---|---|
| 1 | **OSD with a CALL-CHECK gate** (#362): publish an OSD word only if every callsign in it was heard recently and the pair was seen | It is the only route that could make OSD usable. On the strong misses OSD finds up to 2.8× more, but on its own it gives about 347 false decodes a night (GATE-SEP ruling, `qa/rr-study/2026-12-12-1306-architect-ruling-gate-sep.md`). CALL-CHECK passed 0.01 % of known-false words and 97.0 % of known-real ones (`qa/rr-study/2026-12-12-1535-architect-to-qa-spec-call-check-and-shadow.md` §2a). **Limits:** the known-false words came from noise positions, and for START-CUT that kind of estimate was more than 10× too low. The gate also cannot pass a station on its first appearance | No | About 1 h: run CALL-CHECK over the kept STRONG-RESCUE and GATE-SEP words |
| 2 | **Extra bit metrics from WSJT-X 3.0.2:** a power metric (squared amplitudes), and a per-bit best of the 1-, 2- and 3-symbol metrics. Each would be one more BP attempt on a failed candidate | Two independent pointers: WSJT-X adopted these in 3.0, and STRONG-RESCUE found amplitude beating dB under BP (6 against 0, SR3). One BP attempt costs about 186 µs. To be re-derived from the method only, because WSJT-X is GPL (`qa/rr-study/2026-12-12-1627-architect-wsjtx-270-vs-302-ft8-decoder-review.md` §2 #3–#4) | No | A bound in the LATE-START style: CRC passes on failed candidates, plus a noise leg |
| 3 | **Re-read FG-LOSS and TB-START's second phase** (#362 b) | Both were turned down partly on false counts judged by "no trace in WSJT-X". If CALL-CHECK finds those rows real, the price changes. The ceiling is small and is already known: about 0.12 pp for about +11 % CPU, and +0.197 pp for +5.8 % CPU (`docs/decoder-rebuild/plan.md` §0.4) | Yes, small | CALL-CHECK on the rows on disk |
| 4 | **Candidate cap**: lean caps the first pass at 140 candidates (`ftz_decoder.c:62`; hard limit 256, `ftz_decoder.h:245`). WSJT-X uses 600 (1,000 in 3.0) | The two candidate searches differ, so the numbers cannot be compared directly. **Whether lean ever reaches 140 in a crowded cycle has not been checked.** If it never does, the item closes | No | Count capped cycles in replay logs |
| 5 | **Wider DT search** (3.0.2's lag limit 10 → 13) | Fits BIT-PROFILE's 107 edge-of-square best points. The related DT-centre change was worth ≤ 0.02 pp (filed), so this is probably small | Probably small | Fold into #4's check |
| 6 | **3.0.2's false-decode filter**: reject a standard message that fails to unpack, contains `/R` or starts with `TU; ` | Fewer false decodes, not more decodes. Lean's `IsPlausibleMessage` may already cover it (not checked) | No | 15 min code read |
| 7 | **Contest message types** (#225: 0.2, 0.3/0.4, 0.6, 5) | No effect on a normal night. Needs a recording from a contest weekend | No | Wait for a contest weekend |
| 8 | **CPU** (#348, parked, not requested) | Not a decode gain. A cheaper decoder would leave room to pay for #2–#4. Lean's figures predate FIT-COST and #328 | — | Re-measure on current `main` |

**Shipped on lean:** PAYLOAD-FIT, XC-ROUND, FINE-GRID, T1-ROUND0, START-CUT (default ON since v1.18; #347 closed 2026-12-12).
**Closed on lean; reopen only on new evidence:** K2 (Product Owner, 2026-11-29: "not by removing the WSJT-X-listed
neighbours with tier B LLRs"), KNOWN-ERASURE, FIT-DEPTH, XC-REACH, the DT centre 0.6 → 0.7 s (filed), OSD without a
discriminator (GATE-SEP), and the TB-START lottery (no estimator fix).

*Superseded rows (classic era):* the "near-neighbour exclusion zone" and "coherent multi-symbol extraction" rows of the
2026-10-09 version. They are in git history (`5fb9dc1b`). Coherent extraction later shipped as COH-FALLBACK (#253/#264),
and the classic decoder they describe was removed.

### Tier 2 — product quality, independent of decode yield

- ~~**Hash misresolution** — stop emitting confidently wrong callsigns.~~ **Done 2026-09-12** (PR #138,
  unique-match suppression); two residuals remain in #60.
- **SNR gain error** — reported SNR is systematically compressed; affects logs, display and
  outbound spots. Also interacts with a suppression threshold that assumes absolute dB.
- **Restart correctness** — cycle discard and the WebSocket state mismatch are both
  straightforward, both user-visible, and both open.
- **Cross-platform decoder** — a stated requirement whose defect document has never been
  formally closed.

### Tier 3 — infrastructure and hygiene

- **Pin the harness run directory once per battery.** A mid-run commit currently splits
  results across two directories and crashes the analyser. Cheap, and it has already bitten.
- **Stop the analyser appending to the trend file on ad-hoc runs** — an unguarded side
  effect that silently pollutes the historical series.
- **File the self-contained-publish crash** — the ahead-of-time build produces a daemon that
  crashes on real audio capture. Currently recorded only inside a report section.
- **S3 re-grid** — required to retire the modulator-defect contamination of historical S3.
- **Third-party attribution** — not yet shipped, and required by the licence posture.

---

## 12. The measurement rig

A Gage R&R study treating the two decoders as *appraisers* measuring known injected truth.
It is the programme's instrument, it is trustworthy — and it has traps.

| Scenario | Measures | Gated |
|---|---|---|
| S1 / S1b | Reported SNR accuracy; low-SNR decode threshold | Yes / No |
| S2 | Reported frequency accuracy | Yes |
| S3 | Reported time-offset accuracy | Yes |
| S4 | Attribute agreement under density / QRM | Advisory |
| S5 | False positives on signal-free slots | Yes |
| S6 | Real off-air corpus replay — external validity | No |
| S7 | Per-message recovery under overlap | No |
| S8 | Realistic 12-station band scene | No |

### Traps in the rig

- **The analyser appends to the trend file on every run**, including ad-hoc regenerations.
  Check and revert afterwards.
- **Run directories derive from live `HEAD` per scenario.** Any commit landing mid-battery
  splits the results and crashes the matcher. **Never commit while a run is live.**
- **Matched CSVs carry real-callsign text** from unmatched decodes — hundreds of rows per
  file. Gitignored, but verify per file.
- **An uncleared log contaminates every matched CSV.** Clear both decoders' logs before
  arming.
- **Pooled κ is prevalence-sensitive** — it moves when the negative battery is resized, with
  no change in decoder behaviour. Do not read trends across a battery change.
- **Population helpers may truncate in file order rather than sample.** Check what a
  `limit=` argument actually does before reusing one, and report cluster counts, not just
  row counts.
- **Observation ≠ independence.** Decodes cluster by station and by cycle; naive confidence
  intervals have been off by ~3.5–4×.

---

## 13. Working rules

The project runs a role separation and a housekeeping register (`HK-xxx`).

| Role | Responsibility |
|---|---|
| **Architect** | Specs, rulings, reviews. Writes *for* QA. Commits locally and stops — **never pushes or merges** |
| **QA** | Authors dev-tasks, runs studies, may **refuse** a spec whose gates are not mechanical. Never declares "ready to merge" unprompted |
| **Developer** | Separate session for any `src/` change. Docs and QA tooling are exempt |

### Rules with teeth

| Rule | What it requires |
|---|---|
| **Check gathered data first** | Open existing findings before any ruling or design. Prefer a five-minute measurement to a paragraph of reasoning. Has fired repeatedly — every time on a file that already existed |
| **Verify what a green result covered** | Which reference? Was the branch current? Could a leg have been skipped? A round-trip against your own generator tests self-consistency, not correctness |
| **Pre-registered checks must be mechanical** | Hard thresholds, consequence stated as an assertion, rows mutually exclusive in strict order, metric identifiable from its data |
| **An instrument cannot bound its own blind spot** | Before deriving a boundary, ask whether the instrument's response is flat where the boundary sits |
| **Byte-identical must be diffed** | Never asserted from a version label. Pin and assert SHA256 against a manifest |
| **Ask what the instrument already records** | A human is an actuator, not a sensor. Ask them to cause events; read consequences off the machine |
| **Merge needs explicit sign-off** | Green CI is necessary, never sufficient |

### Environment notes that waste hours if unknown

Audio routing runs through a virtual mixer input, not the previously used cable device —
several harness defaults still point at the old one and must be overridden explicitly.
Capture endpoint identifiers go stale silently across replug while the daemon keeps
reporting healthy. The Windows console is `cp1252` — write ASCII or reconfigure the stream.
CI runs twice per pull-request commit by design; the obvious de-duplication is blacklisted
because it kills the leg a release gate depends on.
