# Architect to QA: STRONG-MISS (lean). Decode DXpedition and RTTY-Roundup messages (#225), replay the strong misses on both captures, and a desk check of the strong hashed misses

**Stamped:** 2026-12-06 12:56Z (`date -u` 12:56:24Z, when drafting began). **To: QA.**
- **Part A** is a Developer change. QA writes the OpenSpec change, `tasks.md` and the Developer handoff (HK-015, HK-000). The Developer implements in a separate session (HK-011). QA does the HK-039 review and the push.
- **Parts B and C** are QA tooling only. There is no `src/` or `native/` change.

Branch `arch/strong-miss-lean`, off `origin/main` `370129c8` (local, docs only). It also carries the plan.md §0.5 correction (§9). **ONE combined PR** at the end (sprint rule, 2026-11-26).

**The Captain, 2026-12-06:**
- To the Architect, ~12:45Z: *"let's take a look at the strong decodes that the decoder missed in the last endurance run. It strikes me odd that we are missing strong decodes. unpause the decoder work"*.
- After the breakdown below, ~12:55Z: *"go with your recommendations, A+B and C alongside. Don't do it yourself. spec it for QA."*
- And: *"I have no issues reopening the crowded-signal and looking at it again with an improved decoder."* So B covers the crowded groups too (§2, G3/G4). This reopens K2 for **measurement** only. No lever is specced until B's numbers are read.

🔴 **NFR-021 / HK-037:** message text never leaves the function that reads `ALL.TXT`. Aggregates only. Per-message working files go only under `D:\Projects\claude\_qa-scratch\strong-miss-lean\`, are read by code only, and are **kept**. Examples and tests use `Q`-prefix calls only.
🔴 **NFR-019:** no radio maker or model names.
🔴 **Minimal-test rule (Captain, 2026-11-24):**
- A is unit tests plus QA's review, with **one** check replay (§1.6).
- B is **one** replay (§2).
- C is desk only.
- Numbers are reported; he decides.

## 0. Evidence this rests on

**Data:** night `20261205_2153` (40 m, 12.1 h, build `b9ac3af1`, shim 20260088), gathered at `D:\Projects\claude\OpenWSFZ\artefacts\20261205_2153_endurance_run-gathered\`:
- `owsfz\ALL.TXT` and `owsfz\wav\` (2,911 WAVs);
- `wsjt-x\ALL.TXT` and **`wsjt-x\wav\` (2,910 WAVs, WSJT-X's own capture of the same radio and device)**.

**Code:** `git diff --stat b9ac3af1 370129c8 -- native/ src/OpenWSFZ.Ft8/` is **empty**, so `main` decodes exactly as the night's build did.

**The Architect's desk breakdown** (scratch scripts, aggregates only; the match key is `anova_common.match_pairs`' key, `(ts, normalize_hash_tokens(message))`, consumed as a multiset in WSJT-X file order):

| | rows | missed | miss rate |
|---|---:|---:|---:|
| WSJT-X decodes with SNR > −10 dB | 60,531 | 2,547 | 4.2 % |
| G1: text contains `;` | 184 | 184 | **100 %** |
| G2: text contains `<` (and no `;`) | 3,656 | 242 | 6.6 % |
| G3: neither; a WSJT-X row in the same cycle with SNR ≥ target + 15 dB lies within < 50 Hz | — | 527 | 15–27 % |
| G4: as G3, nearest such row at 50 to < 250 Hz | — | 510 | 4–6 % |
| G5: neither; no such row within 250 Hz | — | 1,084 | ≈ 1–5 %, falling with SNR (≈ 1 % above +10 dB) |

- No miss falls in a cycle where we decoded under half of WSJT-X's count.
- Of WSJT-X's 212 `;` rows that night, 184 are above −10 dB. They are 210 five-token and 2 six-token rows.
- We wrote **0** `;` rows all night.
- An apparent whole-band effect ("the loudest signal in the cycle") largely disappears when stratified by target SNR. It is not a separate group.

**Code facts (`origin/main` `370129c8`)** for QA's (k) review:
1. **The unpacker.** `native/ft8_lib_vendor/ft8/message.c:307-332`: `ftx_message_decode` renders only STANDARD, NONSTD_CALL, FREE_TEXT and TELEMETRY. Every other type returns `FTX_MESSAGE_RC_ERROR_TYPE` ("not handled yet").
   - `ftx_message_get_type` (`:70-112`) does recognise the other types.
   - Their field layouts are in `message.h:41-52`, ft8_lib, MIT:
     - 0.1 DXpedition `K1ABC RR73; W9XYZ <KH1/KH7Z> -12` (28 28 10 5);
     - 3 ARRL RTTY Roundup `TU; W9XYZ K1ABC R 579 MA` (1 28 28 1 3 13).
   - These match the 5- and 6-token shapes in WSJT-X's log.
2. **Where the decoder drops them.** `native/ftz_decoder/ftz_decoder.c:1708-1712`: a payload that does not unpack is `continue`d with probe code `FTZ_PO_GATE / FTZ_PG_UNPACK` **before** "remember it" (`:1715`).
   - **Architect's reading, to verify in (k):** such a payload is therefore never handed to the fit, so it is **never subtracted**.
   - A strong Fox signal that is not subtracted would also mask its neighbours. That ties A to G3/G4.
3. **The plausibility filter.** `src/OpenWSFZ.Ft8/Ft8Decoder.cs:1353-1356` (R5 Rule B): "5+ tokens: no valid FT8 message type has 5 or more tokens". It rejects every DXpedition and RTTY-Roundup text, even after the unpacker renders them.
4. **The 10-bit hash** used by 0.1 is in the hash interface (`message.h:60`, `FTX_CALLSIGN_HASH_10_BITS`; `lookup_hash` `:66`).

**Prior evidence (classic era, prior only; the Captain, 2026-11-27, says classic closures do not bind lean):**
- STRONG-MISS 2026-10-10 (`arch/strong-miss` `708a48a9`): uncrowded strong misses were 93.5 % reproducible decoder misses.
- The signal was in place, but its bits were damaged in a bunched mid-cycle stretch (W-DEGRADED 91.3 %).
- K2 (lean, closed 2026-11-29, `spec-k2-llr-lab.md` §6c) found that a perfect fit of the WSJT-X-listed neighbours is worth about +12 decodes over all bands. Since then FIT-COST (`8f304942`) and #328 edge fit (`f0d5f6bc`, 2026-12-05) have changed the fit.

## 1. Part A: decode DXpedition (0.1) and ARRL RTTY Roundup (i3 = 3) messages (#225). Developer, via QA

### 1.1 Requirements

- **A1. Unpack.** `ftx_message_decode` renders type 0.1 and type 3 (with and without the `TU;` bit) **exactly as WSJT-X prints them**: token order, the `;`, `R`, the report and exchange formats, and `<...>` for an unresolved hash.
  - The test of "exactly" is mechanical. Every G1 row in the night's WSJT-X log must, when re-encoded from its own text and unpacked, come back byte-identical (§1.5 T3).
  - The 0.1 hashed call uses the existing hash table's 10-bit lookup. It is unresolved → `<...>`.
  - Every call field the message carries is saved to the hash table as the existing types do, so later hashed messages can resolve it.
- **A2. Remember and subtract.** A payload of these types goes through the same remember → fit → subtract path as any other decoded payload. After A, no CRC-valid payload of a supported type is dropped at `FTZ_PG_UNPACK`.
  - If (k) finds the §0 item 2 reading wrong (the payload *is* already fitted), A2 is void and is reported as such.
- **A3. Plausibility.** R5 Rule B no longer rejects these two forms.
  - Each call field still goes through the existing callsign-shape check. A `<...>` field is exempt, as today.
  - Any other 5+ token text is still rejected.
  - The rule is form-specific, not a raised token limit.
- **A4. Consumers.** ALL.TXT, the decode panel, the WebSocket feed and PSK Reporter receive these decodes as text. Nothing new may be done with them:
  - no auto-answer, no QSO step, no Hound mode, no ADIF;
  - PSK Reporter as today for a decode it cannot attribute. **QA states in (k) what the current code does** with a 5/6-token text and whether that is safe.
  - Every parser that splits decode text (QSO engine, region filter, engagement target extraction) must not throw and must not mistake either form for a message to `MyCall`.
  - **One exception:** a 0.1 message that names `MyCall` is displayed and highlighted as any message to `MyCall` is, but it triggers nothing.
- **A5. Licence.** The implementation follows ft8_lib's own field table (`message.h`, MIT) and the published FT8/FT4 protocol description. **No WSJT-X source is read or copied** (licence policy: permissive only; WSJT-X is GPL). The Developer states this in the commit message.

### 1.2 Out of scope (named so nobody widens it)

- 0.2 EU VHF, 0.3/0.4 ARRL Field Day, 5 WWROF and 0.6 contesting. They are not seen in this night's log as `;` forms. A follow-up is possible if wanted.
- Transmitting either form, and Fox/Hound operation.
- Any change to AP (CQ-AP and QSO-AP force standard-type bits only).

### 1.3 Expected effect (a ceiling, not a bar)

- **At most 184 strong G1 rows matched on this night, and at most 212 at all SNRs** (0.22 % of WSJT-X's decodes).
- There may be a secondary gain in G3/G4 if A2 holds. That is not predicted as a number.

### 1.4 Shim / version

A native change bumps the shim (next after 20260088) and the version per `check_version_bump.py`. The Developer commits before G9b reads it.

### 1.5 Tests (unit only; the Developer writes them; `Q`-calls only)

- **T1.** Round trip, for each new form × {hash resolved, unresolved} × {`TU;` set, clear} × {`R` set, clear}: build the 77-bit payload from the field table, unpack it, and compare against the expected text.
- **T2.** 0.1's 10-bit hash: resolved after a prior message saved the call; `<...>` before.
- **T3 (QA tooling, not a Developer test).** QA re-encodes every G1 row of the night's WSJT-X log (Python, from `message.h`'s layout), unpacks it with the new DLL, and counts byte-identical returns.
  - **Bar: 212 / 212.** Source: the requirement is exact rendering, so any mismatch is a rendering defect.
  - QA reports the count and the mismatch shapes (token positions only, no text).
- **T4.** Plausibility: both forms accepted; a 5-token text of any other shape rejected; a malformed call field in a new form rejected.
- **T5.** Consumers (A4): each parser named in (k) gets both forms, with `MyCall` absent and present. No throw, no QSO action.
- **T6.** A2: a synthetic 0.1 signal at +10 dB with a standard-type signal 20 Hz away at −12 dB. After A, the weak one is decoded in the subtract round. Before A, `FTZ_PG_UNPACK` is recorded for the strong one.
  - This needs a synthesis encoder for 0.1 in the test. If the tooling cannot do that cheaply, the Developer says so and T6 drops to a probe-code unit test.

🛑 **Developer: do NOT run ASan/UBSan/fuzz locally** (Captain, 2026-11-27).

### 1.6 QA steps for A

1. Run (k) on §0 items 1–4 and A4 before the handoff.
2. HK-039 review record.
3. `pre_merge_check` once, in a new scratch worktree.
4. **One check replay:** the A build on our capture, **G1 cycles only** (the cycles holding a G1 row, plus the 4 cycles before each one for cross-cycle state). This takes minutes. Report:
   - **matched G1 rows of 184 (strong) and 212 (all);**
   - **new 0.1/3-type rows we write that WSJT-X did not decode in that cycle (FALSE_NEW).**
     - Reported, not gated. 0 is expected, because a CRC-14-valid payload of a recognised type is already a decode, merely unrendered.
     - **If it is above 2,** QA reports the rows' cycle/frequency/form, with no text, and stops for the Captain's call.
   - the change in non-G1 matched rows in those cycles (A2's side effect), reported as a count, no bar.

## 2. Part B: replay the strong misses on both captures. QA tooling only

### 2.1 Populations

G1–G5 as §0, recomputed **independently** by QA from the two ALL.TXT files.

**C0 (reproduces the desk count):** 60,531 / 2,547 / 184 / 242 / 527 / 510 / 1,084 exactly. Same predicates, so the source of the bar is identity. If not, QA reports the difference and its cause before running.

The predicates, as code:
- `strong = wsx.snr > -10`
- `missed`: no match under the key above (multiset, WSJT-X file order)
- `G1 = ';' in text`
- `G2 = (not G1) and '<' in text`
- `d15 = min(|f_o - f| for o in wsx rows, same ts, o != row, o.snr >= row.snr + 15)`, else infinite
- `G3 = plain and d15 < 50`; `G4 = plain and 50 <= d15 < 250`; `G5 = plain and d15 >= 250`

**Controls (CTL):** a seeded random 2,000 of the 57,984 strong **matched** plain rows (seed 20261206), stratified by G3/G4/G5 in proportion.

### 2.2 Arms

The decoder is `main` `370129c8` with the night's decoder configuration, read from the night's `arm_config.json` / config:
- lean, FINE-GRID default;
- partial pass as in the harness's final-pass equivalent;
- cross-cycle prior ON;
- CQ-AP;
- nhard 24, K 5, OSD 0.05;
- threads auto.

Cycles are replayed **in order** so the cross-cycle state builds as live. QA's existing night harness (`qa/decoder-rebuild/fg_night_run.py`) or its successor is used; QA names it in the protocol.

- **R-OWS:** our WAVs, the whole night.
- **R-WSX:** WSJT-X's WAVs, the whole night, same settings.
  - The WAVs are matched by file name (cycle stamp). Cycles present on only one side (1 at most) are dropped from both and counted.
  - **WSJT-X's WAV level and format may differ from ours.** QA states the sample format and the RMS level of each capture on 20 seeded cycles before the run.
  - If WSJT-X's WAVs are not 12 kHz mono 16-bit, QA states how they are fed (resampling = a deviation the Architect must accept before the run).

### 2.3 Checks, before any class is read (validity readings, reported; they decide only how the classes may be read)

- **V1 (the replay reproduces live):** on R-OWS, at least **99 %** of the night's live rows are reproduced (same key), and extra rows are ≤ **1 %** of the live count.
  - Source: the 10-10 SM-V2 bar (99 %/1 %, basis replay-vs-live 0.42 %) and plan.md §0.3 ("replay reproduces the live daemon within 0.1–0.4 pp").
  - If V1 fails, the LIVE class is not interpretable and is reported as such. CAPTURE and DECODER are still read.
- **V2 (CTL is decodable):** on R-OWS, at least 97 % of CTL decoded.
  - Source: CTL rows were decoded live, and V1 allows 1 % loss. 97 % leaves room for the cross-cycle-state differences V1 averages away.

### 2.4 Classes (per target, exclusive, in this order)

| class | predicate |
|---|---|
| **B-LIVE** | decoded in R-OWS (same key, same cycle) |
| **B-CAPTURE** | not in R-OWS, decoded in R-WSX |
| **B-DECODER** | in neither |

Reported as counts per group G1–G5 and for CTL (where the matching cells are the control's reproduction rates). No confidence intervals (minimal-test rule).

### 2.5 The second level, B-DECODER rows only (R-OWS, diagnostic, no bars)

QA uses the lean probe classes as K2-LLR-LAB / SUB-PROBE last implemented them (tool named in the protocol):
- **NO-CAND:** no candidate within ±6.25 Hz × ±0.16 s of WSJT-X's position.
- **TRIED-FAILED:** a candidate; tier A and B, no CRC-valid payload.
- **UNPACK:** CRC-valid, `FTZ_PG_UNPACK`. Expected to be ≈ all of G1.
- **GATED:** CRC-valid, unpacked, dropped by a later gate. QA names which gate: dedupe, plausibility, region, tier-B T1.

**For G3/G4 also (the reopened crowded question):**
1. Was the ≥ 15 dB neighbour decoded by us in that cycle in R-OWS?
2. Was it fitted and subtracted (probe or fit record), and in which round?
3. **Was the neighbour itself a G1 row (an unsubtracted Fox)?** This tests A2's premise on data.

### 2.6 Duration and the go

- QA pilots 50 cycles per capture first and projects the wall time.
- The Architect's estimate is **about 2–3 h for both captures** (lean `last_p95` ≈ 2.5 s at 16 threads × 2,910 cycles × 2). That is **over 2 h, so it needs the Captain's explicit go** (rule 2026-11-18). The Architect asks him in the same message that delivers this spec.
- The run does not start before that go, and HK-039 applies (review record of the replayed commit first).

## 3. Part C: the strong hashed misses (G2, 242 rows). Desk, QA tooling only

All inside one function per HK-037. For each G2 row:

- **C-FILTER:** the product's `IsPlausibleMessage` (by reflection, as follow-up A of 2026-10-10 did, with no grammar store, which is an accepted deviation) rejects WSJT-X's text.
- **C-SAME-NEAR:** we wrote a row in the same cycle within ±6 Hz whose **non-hash tokens are identical** to WSJT-X's in the same positions. The same message is decoded, but the hash renders differently and survives `normalize_hash_tokens`. QA states what the difference is, as a shape (e.g. our `<...>` vs their resolved call collapsed differently), never as text.
- **C-OTHER-NEAR:** we wrote a different row within ±6 Hz.
- **C-NONE:** nothing of ours within ±6 Hz. These are left to B's G2 classes.

These are exclusive, in this order. Report counts, plus the share of each class above 0 dB.

**C0-C:** the same G2 count (242) as §2.1.

If C-SAME-NEAR is large, QA says whether `normalize_hash_tokens` (`qa/endurance/anova_common.py:84`) is the cause (a matching artefact, not a decoder miss). That would also correct the §0 table.

## 4. What stays as it is

- Decoder settings, AP, the cross-cycle prior, and the live station config. Nothing changes on the station for B or C.
- K2's closure stands as a ruling on its own question. B's G3/G4 answer is a fresh measurement on today's decoder. A lever, if one shows, gets its own spec.

## 5. Limits, stated in the report

- One night, one band, one chain. Descriptive. Never pool with another night or era.
- The replay is the final-pass equivalent, not the live early/partial path; B-LIVE therefore includes "live timing" and "live-path-only" causes together.
- WSJT-X's capture shares the radio and device; B-CAPTURE separates our capture *software* from the shared audio chain, not the chain itself.
- The G3–G5 split uses WSJT-X's own SNR estimate for both the target and the neighbour.

## 6. No live check

Part A's display is checked by T5 and the check replay. **No** live on-air check is required (A4 adds no action).

## 7. Decisions (Architect's calls, open to the Captain's veto)

1. **A's scope is 0.1 and 3 only** (§1.2). These are the two forms the night shows. The other contest types have no evidence and add false-decode surface.
2. **A4: decode and display only.** No auto-answer, no Hound mode. A DXpedition QSO needs Hound mode, which is a feature, not a fix.
3. **B replays the whole night on both captures** rather than target cycles only, so the cross-cycle state is the live one and V1 can be tested. A cheaper target-cycles-only variant would lose V1.
4. **One PR** for A + the reports of B and C.

## 8. Predictions (blind; scored at the rulings; ledger section "STRONG-MISS (lean)")

| # | prediction | P | class |
|---|---|---:|:---:|
| SL1 | QA's (k) confirms §0 items 1–4 (A2's "never subtracted" included) | 0.70 | C |
| SL2 | T3 = 212 / 212 on the Developer's first build | 0.55 | C |
| SL3 | A's check replay matches ≥ 90 % of the 184 strong G1 rows | 0.65 | H |
| SL4 | B: V1 passes | 0.80 | C |
| SL5 | B: B-DECODER is the largest class in G5 (≥ 50 %) | 0.70 | H |
| SL6 | B: B-CAPTURE < 15 % of G5 | 0.70 | H |
| SL7 | B: in G3, the ≥ 15 dB neighbour was decoded by us in ≥ 80 % of B-DECODER rows | 0.60 | H |
| SL8 | C: C-FILTER + C-SAME-NEAR together ≥ 30 % of G2 | 0.40 | H |

## 9. Also on this branch

`docs/decoder-rebuild/plan.md` §0.5:
- The "`;` 1 row" figure is corrected. It was the residual after earlier buckets. The count is 212 (184 above −10 dB, all missed).
- Angle 1 is marked STARTED with a pointer to this spec.

## 10. QA's (k) review: accepted, with three additions (2026-12-06, `date -u` 13:00:22Z)

QA read §0 items 1–4 and A4 on `370129c8`, code only. **All four items are CONFIRMED.**
- Item 1: `ftz_decoder.c:1705-1712` drops the payload before `seen_payloads` (`:1717`). The subtraction (`:1255-1263`) fits published results only.
- Item 4: `unpack28` saves every 28-bit call it renders (`message.c:838`) through `cb_save_hash`. The 10-bit lookup exists (`ft8_shim.c:710`, `sh = 12`).
- PSK Reporter is already safe: `PskSenderExtractor.cs:53` rejects any text containing `;`.

The Architect checked addition 2 in the code (`src/OpenWSFZ.Ft8/Native/ft8_shim.c:871-898`). These three are written into the spec:

1. **Tier-B `known` (§1.6 step 4).** The same drop keeps the payload out of tier B's known-payload set (`ftz_decoder.c:1493`). A's check replay therefore also reports, in those cycles, tier-B outcomes that change between `main` and A, counted by `FTZ_B_*` code. No bar.
2. **A1 extended: "no name beats a wrong name" for 10-bit hashes too.**
   - `cb_lookup_hash` applies the multiplicity suppression (≥ 2 candidates on the probe chain → not found → `<...>`) to the **12-bit type only** (`ft8_shim.c:876-893`).
   - A 10-bit lookup returns the first probe-chain match unchecked. With 1,024 values against a table of up to 4,096 entries, a wrong resolved call in a 0.1 message would show at a visible rate.
   - **In scope (Architect's call):** the Developer applies the same rule to 10-bit lookups, with a unit test (two table entries sharing a 10-bit hash → `<...>`; one → resolved).
   - The 12-bit path's counters (`tls_h12_*`, SUP-B) stay as they are. The 10-bit path gets no counters unless they come for free.
3. **T3 redefined.** WSJT-X resolves the hash from its own table, which we cannot reproduce. So T3 compares:
   - the **non-hash tokens byte-identically** (bar 212 / 212, unchanged reasoning);
   - **the hash field's form** (`<...>` vs a bracketed call) as a category only.
   - The count of rows where our resolved name differs from WSJT-X's is reported separately, as a shape count, with no text and no bar.

**A4 (QA, into the handoff as T5 tasks):** every text splitter that T5 covers, with both forms, `MyCall` absent and present:
- `QsoAnswererService.cs:1822`, `:2218`, `:2272`;
- `QsoCallerService.cs:1820`, `:1870`;
- `ExternalReportingService.cs:1166`;
- `Ft8Decoder.ExtractPrimaryCallsignToken` (`:1734`, called at `:863`/`:878` for the region filter).

**Ledger:** SL1 ✅ HIT.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
