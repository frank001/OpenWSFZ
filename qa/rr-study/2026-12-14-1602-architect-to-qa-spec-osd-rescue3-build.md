# Architect to QA: build spec OSD-RESCUE3, order-3 OSD on OSD-RESCUE's strong path

**Stamped:** 2026-12-14 16:02Z (`date -u` 16:01:58Z). **To:** QA, for a Developer task. cc Captain.
**Ordered by:** the Captain, 2026-12-14, after DEEP-OSD (spec `2026-12-14-1533` §9): option **"Build strong only"**.
**Branch:** `arch/deep-osd`. This spec is docs only. The build itself is a `src/` + `native/` change, so it needs a
Developer session (HK-011).

## 0. What the desk showed (DEEP-OSD, `qa/rr-study/2026-12-14-1559-qa-to-architect-deep-osd-result.md`)

Arm S3 on night `20261212_2351`, after the shipped OSD-SEEN gate, against today's order 2: **net +103 real rows a night
(0.204 pp; 76 of 111 new rows confirmed by WSJT-X), 5 false**, CPU about 0.002 CPU-s a cycle (modelled). It is **under**
the pre-stated size line (0.26 pp); the Captain chose to build it anyway, default OFF, with one replay to decide.

## 1. Behaviour (exactly the desk arm S3, nothing more)

- **New flag** `FTZ_FLAG_OSD_RESCUE_ORDER3 = 8192` (the next free bit; `ftz_decoder.h:41-55` use 1–4096). It acts
  only when `FTZ_FLAG_OSD_RESCUE` (`ftz_decoder.h:52`) is also set.
- With it, **OSD-RESCUE's OSD searches order ≤ 3 instead of ≤ 2**: every flip of 0 to 3 of the 91 basis bits
  (1 + 91 + 4,095 + 121,485 = 125,672 candidates), screened by CRC syndrome as now (`ftz_osd.c:15`). The returned word
  is the CRC-valid, non-zero candidate with the **smallest soft distance**, the same rule as order 2 (`ftz_osd.c:13-14`).
- **Everything else in OSD-RESCUE stays as it is:** the amp likelihoods, the start variants in their order, BP before
  OSD, eligibility (score ≥ `FTZ_START_RETRY_MIN_SCORE`), and the first variant that yields a word ends the search.
  QA's DEEP-OSD note: with order 3 the first variant nearly always yields a word, so the later variants rarely run.
  That is what the desk measured, and the build must do the same.
- **OSD-WEAK is unchanged** (order 2). **The gate is unchanged:** OSD-SEEN, then OSD-ACT, then `IsPlausibleMessage`,
  as shipped.
- **PATH-LOG:** a new origin `FTZ_ORIGIN_OSD_RESCUE3 = 4` (`ftz_decoder.h:63-67` define 0–3) for a rescue word that
  needed exactly 3 flipped basis bits. `decode-paths.csv` writes it as path `OSD-RESCUE3`. Words with 0–2 flips keep
  `OSD-RESCUE`. This makes the live share of order-3 rows a lookup, not a rerun.
- **Config key** `decoder.osdRescueOrder3`, bool, **default `false`** (beside `OsdRescue`,
  `src/OpenWSFZ.Abstractions/DecoderConfig.cs:246`). No UI control, as for `osdWeak`.
- **Versions** (QA to confirm the next free numbers): app **v1.23**, shim **20260096**, and `FTZ_PARAMS_VERSION` stays
  9 unless the struct changes (a new flag bit does not change it). FR-185 (order-3 rescue) and FR-186 (the path label)
  are proposed.

## 2. Unit tests (the Developer; no ASan/UBSan/fuzz locally)

1. **Order 3 reaches 3 errors:** a known codeword's LLRs with exactly 3 wrong hard decisions in the most reliable basis:
   order 2 does not return the codeword, and order 3 does.
2. **Order 2 is untouched:** with the flag off, `ftz_test_osd` and the rescue return the same as today on the existing
   OSD test vectors.
3. **The smallest soft distance wins** when two CRC-valid candidates exist (a constructed case).
4. **Origin tag:** a word needing 3 flips gets origin 4, and one needing ≤ 2 gets origin 2.
5. **Config:** the key defaults to `false`, round-trips, and reaches the native flag only when `osdRescue` is on.
6. **Both native binaries rebuilt** after the export change (standing rule, 2026-12-13).

## 3. QA review check (one, mechanical)

**V-DESK:** native order 3 (a test export, e.g. `ftz_test_osd3`) against QA's desk order 3
(`qa/rr-study/bit-metrics/deep_osd.py`) on **500 P-STRONG positions** from DEEP-OSD: the same word in **500 / 500**.
The bar comes from DEEP-OSD's V-O2: the same method must agree exactly.

## 4. The one replay (reported, not gated; the Captain decides the default)

Night `20261212_2351`, as the OSD-WEAK replay was run (`qa/rr-study/2026-12-13-1626-qa-to-architect-osd-weak-replay-result.md`),
**OFF against ON** (`decoder.osdRescueOrder3`), everything else at today's station defaults:
- **non-OSD rows** identical OFF and ON (expected: all);
- **matched** rows gained and lost (desk: +103 net, of which 76 WSJT-X-confirmed);
- **unlisted** new rows with the CALL-COLUMN line (real share), and the probably-false count (desk: 5);
- the `OSD-RESCUE3` count in `decode-paths.csv`, against the gained rows;
- **CPU per cycle**, median and mean (desk: about 0.002 CPU-s).

The Architect reads it; the Captain decides OFF or ON.

## 5. Predictions (scored when the replay is read)

| # | Prediction | P | class |
|---|---|---:|:---:|
| OR1 | non-OSD rows identical OFF vs ON | 0.90 | C |
| OR2 | net matched gain ≥ 60 a night | 0.55 | C |
| OR3 | decoder CPU median rises by < 1 % | 0.85 | C |

OR2 is below the desk's 76 confirmed: OSD-WEAK's replay found more than its desk did (151 against 120), but this time
the rescue's later variants are pre-empted, and some of what they find today could be lost. I give the two directions
about equal weight.

## 6. Reading the replay (Architect, 2026-12-14 17:08Z, `date -u` 17:07:45Z)

**Reads:** QA's `qa/rr-study/2026-12-14-1707-qa-to-architect-osd-rescue3-replay-result.md` (build `83589f17`, review
APPROVED, V-DESK 500/500).

1. **Faithful and harmless:** the non-OSD rows are identical (50,448 / 50,448). With the setting off, the build equals
   `main` on S40 (6,742 / 6,742). There are 0 abandoned cycles and no measurable CPU cost.
2. **Small but clean gain:** matched **+44 net a night** (59 gained, all `OSD-RESCUE3`; 15 lost), 0.087 pp. **30**
   new unlisted rows, all passing CALL-COLUMN and T-PAIR/T-GRID, so none is probably false. 16 unlisted OSD rows lost,
   not judged.
3. **About 40 % of the desk's +103.** The likely cause is the one §5 named: order 3 nearly always finds a word at the
   first start variant, so the later variants no longer run, and their own finds are lost (the 15). Not established.
4. **Recommendation to the Captain: default ON.** It is all gain, no false rows by the tests we have, no CPU cost, and
   nothing else in the decode changes. It is small (about +44 to +58 rows a night). The live share is a lookup in
   `decode-paths.csv` (`OSD-RESCUE3`) on the first night.
5. **Ledger:** OR1 ✅, OR2 ❌ (44, under 60), OR3 ✅.
6. **The Captain chose "Default ON"** (2026-12-14, `date -u` 17:08:42Z). `decoder.osdRescueOrder3` defaults to `true`
   in v1.23 (a small Developer change: the default value, its unit test and the config docs). It rides QA's sprint PR.
   The first live night on v1.23 reads the `OSD-RESCUE3` rows in `decode-paths.csv`.
