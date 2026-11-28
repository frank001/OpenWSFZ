# QSO-AP: restore a-priori decoding of MyCall and HisCall in lean

**To:** QA, who turns §2 into one Developer task (HK-015) and runs §3
**From:** Architect, 2026-11-28
**Approved:** Product Owner, 2026-11-28 ("write the spec for restoring a-priori decoding of your own callsign and your QSO partner's in lean").
**Why:** this is a **regression**, and an omission in the Architect's DR-2 spec. Classic decodes the partner's replies with both callsigns known in advance. Lean, the default engine since DR-3 (2026-11-26), does not. The plan listed "AP constraints" as **kept** (`plan.md` §4.4, line 183), but `spec-dr2-lean-decoder.md` carried only CQ-AP. No rate figure shows the loss, because the WSJT-X reference runs AP off and the endurance nights do not transmit. It bites only in the one place that matters most to the station: **a weak reply to the Captain during his own QSO.**

---

## 0. What the code does today (Architect, code read at `main` `53abb056`)

1. **Who arms it.** Only the daemon's own QSO automation does. `QsoAnswererService.ApplyApConstraints` (`:1883`, called at `:1003` and `:1076`) and `QsoCallerService.ApplyApConstraints` (`:1551`, called at `:940`) pack `mycall` and `hiscall` with `Ft8CallsignPacker.Pack28` and call `IApConstraintSink.SetApConstraints`. On return to Idle they clear it (`QsoAnswererService.cs:1817`, `QsoCallerService.cs:1493`). If either callsign does not pack (a non-standard call), they log a warning and AP stays off. **No config key; nothing changes here.**
2. **Classic uses it.** `Ft8Decoder` keeps it in `_apConstraints` (`Ft8Decoder.cs:145`) and calls `SetApBits` before the primary pass (`:912–919`) and before every subtraction pass (`SubtractionPass.cs:454`). `ft8_decode_all` builds `ap_log174` (`ft8_shim.c:1895–1950`): mycall c28 at payload bits **0–27**, hiscall c28 at **29–56** (the 20260021 offset fix). The ipa/ipb flags (28, 57) and i3 are **not** forced. That is **56 positions** at ±40.
3. **How classic applies it** (`ft8_shim.c:2008–2013`, `decode.c:1132`):
   - In pass 0, **instead of** the normal attempt, not as well. So while AP is armed, a candidate that is *not* addressed to MyCall from HisCall has its first 56 bits forced wrong. Classic then loses its normal pass-0 decode, and only CQ-AP or pass 1 can recover it. **Lean must not copy this.**
   - The forced values (±40) are written **before** `ftx_normalize_logl`. They inflate the variance and shrink the other 118 LLRs (the CQ-AP spec's Amendment 1, A1.2, is why FR-103 writes them after normalisation instead).
   - **OSD depth 2 runs on the forced vector.** That is the false-decode exposure: OSD with 56 bits pinned can hand back a CRC-valid "MyCall HisCall <report>" that nobody sent.
   - **Not tagged.** Classic's decodes made this way carry `apKind = none` and go to PSK Reporter.
4. **Lean ignores it.** `ftz_decoder.c` has no reference to AP bits. `DecodeLeanAsync` (`Ft8Decoder.cs:1686`) never reads `_apConstraints`. The lean tiers are A, B and CQ-AP (step 4, `ftz_decoder.c:1482–1501`), ordered A → B → CQ in the hit list (`:1522–1524`).
5. **How much classic gained from it: not on record.** `apKind` tags only CQ, and no replay has armed AP. §3 measures the cost and the false-decode rate. The gain is shown by a unit test (§2, test c), not by a replay.

## 1. The design

**A fourth lean tier, QSO-AP: an extra attempt, never instead of one.** It is CQ-AP's mechanics with classic's bit positions.

1. **When it runs.** Only when the managed side passes constraints (armed by the QSO services as today). It runs in **every lean round**: round 0, the residual rounds 1–3, and the XC round (`ftz_xc_round`). Classic applied it on every buffer.
2. **Which candidates.** Exactly CQ-AP's eligible set: failed tier A, and no CRC-valid tier-B output (the condition at `ftz_decoder.c:1487`). **QSO-AP runs first.** CQ-AP then runs only on candidates where QSO-AP did not decode. A message cannot be both, and a reply to the Captain is worth more than a CQ.
3. **The force pattern.** Payload bits 0–27 = Pack28(mycall), and 29–56 = Pack28(hiscall), MSB-first. That is the same 56 positions and values as classic's `ap_log174`. ipa, ipb and i3 stay unforced, as in classic.
4. **How it is applied.** Exactly as FR-103's CQ-AP:
   - The LLRs are extracted and normalised (`ftx_normalize_logl`).
   - The forced positions are then written at **1.01 × the largest |LLR| of the normalised non-forced entries** (positive = bit 1).
   - The attempt is **belief propagation only, never OSD**, with the same degenerate-candidate skip.
   - Reuse the CQ-AP core (`cq_ap_core` / `ftx_cq_ap_inject`, `decode.c:1269–1320`) with a second force array. Do not add a second copy.
5. **Consistency guard (new, mechanical).** A CRC-valid QSO-AP result is kept only if its decoded payload bits 0–27 and 29–56 **equal the forced values**. BP may flip a forced bit, because the forced magnitude is only 1.01 × the largest other one. Any other result is dropped and counted (`qso_mismatch`). Then the normal accept path follows: payload and text dedup, unpack, the plausibility filter, as for any tier.
6. **Tag.** New tier `FTZ_TIER_QSO` and new `ApKind.Qso = 2`. The numbers are the native ↔ managed contract; `None = 0` and `Cq = 1` are unchanged. A QSO-AP row has `Path` as a tier-A row has. The tag is internal metadata, as `Cq` is: not serialised, and the panel, `ALL.TXT` and UDP are unchanged.
7. **PSK Reporter: uploaded, as classic does** (Product Owner, 2026-11-28: "I don't see the issue with uploading them"). The `ap=` exclusion (`PskReporterEngine.cs:172`) stays `ApKind.Cq` only.
   - **Why the CQ rule does not carry over.** CQ-AP forces only "CQ", so a false CQ-AP decode takes its callsign from weak bits and can spot a station that does not exist. QSO-AP forces the callsigns themselves: a false decode can only name the partner, who is in QSO with the station at that moment and so really on air and reaching it.
   - **The worst case** is a spot with a slightly wrong report or time.
8. **QSO automation is unchanged.** The answerer and caller read the decode as they do today. The tag is there if a later change wants to treat it differently.
9. **Ordering and determinism.** The hit precedence becomes A → B → QSO → CQ. The sort by (frequency, time, payload) before the callsign table is touched is unchanged, so output stays byte-identical across thread counts.
10. **Budget.** QSO-AP stops between candidates when the budget is gone, sets `abandoned`, and makes a residual round all-or-nothing, exactly as CQ-AP does.

**Cost, priced before the run.** QSO-AP adds one BP attempt per CQ-AP-eligible candidate, and only while a QSO is in progress (minutes per hour at most). CQ-AP's own share of the cycle's CPU (the `cq_ap_cpu_us` stat) is the measure: QSO-AP should cost about the same again while armed, and nothing while not.

## 2. The change (Developer)

**Lean only. Classic stays bit-identical** (`ft8_decode_all`, `ftx_decode_candidate_ap`, `SubtractionPass` untouched).

1. **`ftz_params_t`, params version 8:** a flag `FTZ_FLAG_QSO_AP` (the next free bit, 256) and two fields `uint8_t ap_mycall[4]`, `ap_hiscall[4]` (Pack28's bytes, MSB-first, 28 bits used). A caller built against version 7 reads the flag as off, which is today's behaviour. The same fields reach `ftz_xc_round` (through the params it already takes).
2. **Native:**
   - The force array is built from those bytes once per call.
   - The QSO-AP job runs on the worker pool before CQ-AP in step 4.
   - Add the guard of §1.5, `FTZ_TIER_QSO`, and the counters `n_qso_attempts`, `n_qso_decodes`, `n_qso_mismatch`, `qso_ap_wall_us`, `qso_ap_cpu_us` (stats struct; `total_cpu_us` includes it).
   - Probe: outcome codes `FTZ_PO_QSO_OK` (16) and `FTZ_PO_QSO_FAIL` (17). The row layout is unchanged; a candidate that went on to CQ-AP keeps CQ's outcome.
   - Add a test export in the manner of `ft8_cq_ap_probe_llrs`, so that test (e) can feed a raw LLR vector.
3. **Managed:**
   - `DecodeLeanAsync` snapshots `_apConstraints` **once per cycle** (it is volatile; one read), as classic does at `:915`, and passes it through `LeanCycleParams` to the lean call and to the XC round of the same cycle.
   - With `null` the flag is off.
   - Map `LeanTier.Qso` to `ApKind.Qso` at both mapping sites (`Ft8Decoder.cs:1784`, `Ft8LibInterop.cs:1079`).
   - PSK Reporter: no change (§1.7). The `ap=` exclusion stays `Cq` only.
4. **Log:** the `lean:` line gains `qso-ap attempts=N decodes=M mismatch=K`, **counts only, never a callsign** (HK-037 / NFR-021). It is present only on cycles where AP was armed, so an unarmed cycle's line is unchanged.
5. **REQUIREMENTS.md:** FR-108 gains one sentence for QSO-AP (as worded in §1). FR-103's ApKind enumeration gains `qso`. QA words it in the task.
6. Shim / version bump as usual (`FT8_SHIM_VERSION` 20260084 unless taken). **Do NOT run ASan/UBSan/fuzz locally** (CI's `native-asan` job runs them on the PR).

**Unit tests** (calls in tests are `Q`-prefix only, NFR-021):
- **(a) Unarmed changes nothing.** With no constraints, published output and probe rows are byte-identical to `main` on the committed `synth-qso-*.wav`. Classic is untouched (its existing tests pass).
- **(b) The pattern is right.** For mycall `Q1ABC` and hiscall `Q2XYZ`, the 56 forced positions and values equal the bits of ft8_lib's own encoding of `Q1ABC Q2XYZ -10` at 0–27 and 29–56, and equal classic's `ap_log174` signs. That is one source of truth checked against the other.
- **(c) It recovers what it is for.** A synthetic directed message `Q1ABC Q2XYZ -15` alone in a cycle, at an SNR sweep (−24 to −16 dB in 1 dB steps, 20 noise seeds each), decoded unarmed and armed (`Q1ABC`, `Q2XYZ`).
  - Armed decodes ≥ unarmed decodes at every SNR, and strictly more at one SNR at least.
  - **The counts per SNR are reported in the task's result** (they are the gain evidence §0.5 lacks).
- **(d) Extra, never instead.** On the `synth-qso-*.wav` files armed with a pair that is **not** present (`Q9AAA`, `Q9BBB`): every unarmed decode is still published, and the QSO-AP decode count is reported (expected 0).
- **(e) The guard.** A crafted LLR vector on which BP converges to a CRC-valid codeword with a forced bit flipped is dropped and counted as mismatch. If no such vector can be built, the Developer says so and tests the guard's predicate directly.
- **(f) Managed.**
  - With a fake interop: constraints set are passed to the lean call and to the XC round, and `null` clears them.
  - `LeanTier.Qso` maps to `ApKind.Qso`.
  - A `Qso` decode IS uploaded and is not counted under `ap=` (a `Cq` decode still is excluded).
- **(g) Determinism.** Armed output is byte-identical at 1, 4 and 16 threads.

## 3. The replay (QA): ONE run, the false-decode control

The gain cannot be measured on the archived nights: they carry no QSO of the Captain's (no TX). What a replay **can** measure mechanically is the **false-decode rate**. QA arms a partner who never transmits, so **every QSO-AP decode in that arm is false by construction.**

- **Build:** `main` + this change. Harness as for the FINE-GRID held-out replay (today's lean defaults). Add a harness option `--qso-ap MYCALL,HISCALL` (QA's side). `libft8.dll` SHA pinned and stated.
- **Cycles:** the two held-out blocks already used, NB (busy, 400 cycles) and NQ (quiet, 400 cycles) of `20261128_0038`.
- **Baseline:** today's default on disk (`nf_NB`, `nf_NQ`). Unit test (a) covers byte-identity, so there is no re-run.
- **Arm Q:** armed with mycall = the Captain's callsign (NFR-021-exempt; it is what the station would arm) and hiscall = `Q9ZZZ` (never on air).
- **First check, before anything else is read:** `qso-ap attempts` > 0 on every cycle the probe shows eligible candidates. Otherwise the change did not run: stop and tell the Architect.
- Run time ≈ the FINE-GRID held-out replay's, well under 2 h (no go needed, rule of 2026-11-18).

**Reported (aggregates only; HK-037: any per-message working file stays in `_qa-scratch`):**
1. **False QSO-AP decodes:** total, and per 1,000 cycles, per block. Every one is false. Any that reached the published list is a row that would have shown "<Captain> Q9ZZZ …" to the QSO automation.
2. `qso_mismatch` count (what the guard caught).
3. **Extra, never instead:** baseline decodes missing from arm Q, per block (expected 0 apart from budget timing). Any non-zero count is listed by cause (budget / dedup / other).
4. **Cost:** QSO-AP attempts per cycle, CPU-s per cycle against the baseline, `last_p95`, abandoned cycles.

**No bars** (minimal test requirements, 2026-11-24). The Product Owner reads the false-decode count. The Architect's reading of it (§4, QAP-2) is that a few per thousand armed cycles is the practical floor for a 56-bit prior with CRC-14 and BP only. That would be minutes of exposure per QSO hour.

## 4. The Architect's expectations (priced before the run; scored in the ledger)

| # | Prediction | P | Class |
|---|---|---:|---|
| QAP-1 | Unit test (c): armed decodes exceed unarmed by ≥ 5 of 20 at some SNR in −24 to −16 dB | 0.80 | C |
| QAP-2 | Arm Q: published false QSO-AP decodes ≤ 2 per 1,000 cycles on each block | 0.70 | C |
| QAP-3 | Arm Q: 0 baseline decodes missing on both blocks | 0.75 | C |
| QAP-4 | Arm Q: CPU-s per cycle ≤ 1.08 × baseline on both blocks | 0.75 | C |
| QAP-5 | `qso_mismatch` > 0 on at least one block (the guard is not dead code) | 0.35 | H |
| QAP-6 | The first check passes | 0.90 | C |

## 5. Not in this change (named so it is not mistaken for forgotten)

- **MyCall-only AP** (replies to the Captain's CQ from callers not yet known: WSJT-X's "MyCall ??? ???"). Classic never had it, because the services arm only with a partner. It is a separate change on the Product Owner's word.
- **Full-message AP** (MyCall HisCall RRR / RR73 / 73, forcing all 77 bits). WSJT-X's later AP types. A larger prior and a larger false-decode exposure; separate, if ever.
- **Classic.** It keeps its instead-of, pre-normalisation, OSD-on behaviour until DR-4 deletes it.
