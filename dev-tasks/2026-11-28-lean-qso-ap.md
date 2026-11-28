# Developer task: QSO-AP in lean (a-priori decoding of MyCall and HisCall), a regression since DR-3

**Date:** 2026-11-28
**Prepared by:** QA, from the Architect's spec `docs/decoder-rebuild/spec-qso-ap.md` (branch `arch/lean-qso-ap`, `cc708d54`)
**Audience:** Developer (to execute)
**Authorised by:** the Captain, 2026-11-28 ("write the spec for restoring a-priori decoding of your own callsign and your QSO partner's in lean").
**Status:** Proposed. HK-011: `src/`/`native/` changes for a separate Developer session. Hand back the commit; QA reviews it (HK-039). **Do not push, open a PR or merge**; QA pushes (once per sprint).
**Branch:** `feat/lean-qso-ap` from `qa/sprint-qso-ap` (it carries the spec `docs/decoder-rebuild/spec-qso-ap.md` and this task; based on `main` `0e6c4b1e`, which already has the weekly ASan workflow and FR-110).
**Test requirement (the Captain's rule, 2026-11-24):** unit tests and QA's review. QA runs ONE replay afterwards (spec §3); you run none. Read the per-assembly "Passed: N" lines (HK-022). **Do NOT run ASan, UBSan or the fuzz locally** (since 2026-11-28 they run in the weekly workflow `.github/workflows/native-asan-weekly.yml`, not on every push; QA starts it by hand on this branch before the merge).
**Calls in tests are `Q`-prefix only (NFR-021).**

---

## 0. Why

Classic decodes the partner's replies with both callsigns known in advance (`ft8_shim.c:1895-1950`). Lean, the default engine since DR-3, ignores `_apConstraints`. It bites only during the Captain's own QSO: a weak reply to him goes undecoded. **Read the spec first** (`docs/decoder-rebuild/spec-qso-ap.md`, sections 0 and 1); this file is the checklist and the wording QA owes you for `REQUIREMENTS.md`.

## 1. The change (lean only; classic stays bit-identical)

Everything in the spec's section 2. The points that carry the risk:

1. **An extra attempt, never instead of one.** Classic's AP replaces the normal pass-0 attempt; lean must NOT copy that. QSO-AP runs on candidates that failed tier A and have no CRC-valid tier-B output (the CQ-AP eligibility, `ftz_decoder.c:1487`), in **every lean round** (0, residual 1-3, and `ftz_xc_round`), **before CQ-AP**; CQ-AP then runs only where QSO-AP did not decode.
2. **Force pattern:** payload bits 0-27 = Pack28(mycall), 29-56 = Pack28(hiscall), MSB-first, the same 56 positions and values as classic's `ap_log174`. ipa, ipb and i3 stay unforced.
3. **Applied exactly as FR-103's CQ-AP:** extract and normalise first, then write the forced positions at 1.01 x the largest |LLR| of the normalised non-forced entries; **belief propagation only, never OSD**; same degenerate-candidate skip. Reuse the CQ-AP core (`cq_ap_core` / `ftx_cq_ap_inject`, `decode.c:1269-1320`) with a second force array: **no second copy.**
4. **Consistency guard:** a CRC-valid QSO-AP result is kept only if its payload bits 0-27 and 29-56 equal the forced values; otherwise it is dropped and counted (`qso_mismatch`). Then the normal accept path (dedup, unpack, plausibility filter).
5. **Contract:** `ftz_params_t` params **version 8**: flag `FTZ_FLAG_QSO_AP` (256), `uint8_t ap_mycall[4]`, `ap_hiscall[4]`. A version-7 caller reads the flag as off. New tier `FTZ_TIER_QSO` and `ApKind.Qso = 2` (`None = 0`, `Cq = 1` unchanged). Hit precedence A, B, QSO, CQ. Counters `n_qso_attempts`, `n_qso_decodes`, `n_qso_mismatch`, `qso_ap_wall_us`, `qso_ap_cpu_us` (`total_cpu_us` includes it). Probe outcome codes `FTZ_PO_QSO_OK` 16 and `FTZ_PO_QSO_FAIL` 17; the row layout is unchanged.
6. **Managed:** `DecodeLeanAsync` reads `_apConstraints` ONCE per cycle (one volatile read, as classic at `Ft8Decoder.cs:915`) and passes it through `LeanCycleParams` to the lean call and the XC round of that cycle; `null` = flag off. Map `LeanTier.Qso` to `ApKind.Qso` at both mapping sites (`Ft8Decoder.cs:1784`, `Ft8LibInterop.cs:1079`). **PSK Reporter: no change**; the `ap=` exclusion (`PskReporterEngine.cs:172`) stays `ApKind.Cq` only, and a `Qso` decode IS uploaded (the Captain's decision).
7. **Log:** the `lean:` line gains `qso-ap attempts=N decodes=M mismatch=K` on cycles where AP was armed only; **counts, never a callsign** (HK-037 / NFR-021). An unarmed cycle's line is unchanged.
8. **Budget:** QSO-AP stops between candidates when the budget is gone, sets `abandoned`, and makes a residual round all-or-nothing, as CQ-AP does.
9. A test export in the manner of `ft8_cq_ap_probe_llrs`, so test (e) can feed a raw LLR vector.
10. **Output determinism:** armed output is byte-identical at 1, 4 and 16 threads.
11. `FT8_SHIM_VERSION` 20260084 unless taken; native binaries for all three platforms current (the CI native recipes overlay `monitor.c` only, **not `monitor.h`**: if you touch `monitor.h`, say so to QA).

## 2. Tests

The spec's (a) to (g), one each, quoting counts:

- **(a)** unarmed: published output and probe rows byte-identical to `main` on the committed `synth-qso-*.wav`; classic's existing tests pass unchanged.
- **(b)** the pattern: forced positions and values for `Q1ABC` / `Q2XYZ` equal ft8_lib's encoding of `Q1ABC Q2XYZ -10` at bits 0-27 and 29-56, and equal classic's `ap_log174` signs.
- **(c)** recovery: synthetic `Q1ABC Q2XYZ -15` alone in a cycle, SNR -24 to -16 dB in 1 dB steps, 20 noise seeds each, unarmed against armed. Armed >= unarmed at every SNR and strictly more at one at least. **Report the 9 x 2 counts in your result** (the gain evidence).
- **(d)** extra, never instead: armed with an absent pair (`Q9AAA`, `Q9BBB`) on the `synth-qso-*.wav` files, every unarmed decode is still published; report the QSO-AP decode count (expected 0).
- **(e)** the guard: a crafted LLR vector with BP converging to a CRC-valid codeword with a forced bit flipped is dropped and counted. If none can be built, say so and test the guard's predicate directly.
- **(f)** managed, fake interop: constraints set are passed to the lean call and the XC round; `null` clears them; `LeanTier.Qso` maps to `ApKind.Qso`; a `Qso` decode is uploaded and not counted under `ap=`; a `Cq` decode still is excluded.
- **(g)** determinism at 1, 4 and 16 threads.

No sleeps; no fixed-delay waits (TESTING_STRATEGY section 11). **Run each project separately** and quote each "Passed: N": Config, Web, Daemon, Ft8 (also at `DOTNET_PROCESSOR_COUNT=4`), the native test runner, and the JS runner. Quote the exact command lines (HK-022).

## 3. REQUIREMENTS.md (QA's wording; amend in the same commit)

- **FR-108**, append: "When the QSO services have armed AP constraints (`IApConstraintSink`, both callsigns packable), the lean engine SHALL make one additional attempt per eligible candidate, in every round including the cross-cycle round, before CQ-AP: belief propagation only, with the 56 payload bits of MyCall (bits 0-27) and HisCall (bits 29-56) forced after LLR normalisation as in FR-103; a CRC-valid result whose decoded bits at those positions differ from the forced values SHALL be dropped and counted; the attempt never replaces tier A or B; with no constraints armed every published row, counter and log line is as before; the decode is tagged `ApKind.Qso`, published and uploaded to PSK Reporter like any decode."
- **FR-103**: the `ApKind` enumeration gains `qso` (2); the `ap=` exclusion stays `cq` only.
- A revision row; `FT8_SHIM_VERSION` 20260084 where the doc names it; `VERSION` per `tools/check_version_bump.py` (a `src/` change); G9a/G9b run AFTER committing.

## 4. Out of scope

MyCall-only AP; full-message AP (RRR/RR73/73); classic (it keeps its behaviour until DR-4); any change to the QSO services; a config key or Settings control; the harness (`qa/`, QA's side: `--qso-ap`).

## 5. Report back

The commit SHA; per-project "Passed: N" lines with the exact commands (Ft8 also at 4 processors); the native runner and JS results; the (c) counts per SNR; the (d) count; whether (e) used a crafted vector or the predicate; `libft8` shim version and the three binaries' SHA-256; every `qa/` file that no longer compiles (QA fixes the harness; do not edit `qa/`); anything that differs from the neighbouring tests' pattern.
