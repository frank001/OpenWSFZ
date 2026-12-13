## 1. Tests first (each able to fail; `Q`-prefix calls only; test names start with their FR id for gate G3)

Confirm FR-170 to FR-174 are free in `origin/main`'s `REQUIREMENTS.md`; otherwise use the next five and tell QA.

- [x] 1.1 **(FR-170) OSD K-matrix.** Synthetic codewords with K = 0, 1, 2, 5, 10 weak wrong bits, all others right and confident: all solved. Plus parity with `qa/decoder-rebuild/osd_desk.py` on a few fixed vectors (expected words written into the test).
- [x] 1.2 **(FR-170) flag off.** Byte-identical published decodes on the recorded-cycle fixtures the START-CUT tests use; partial-pass request never carries the flag.
- [x] 1.3 **(FR-172) gate passes.** A constructed cycle where tier A and START-CUT fail and the OSD recovers the word, calls heard in an earlier cycle: published, tier OSD.
- [x] 1.4 **(FR-172) gate refuses.** Never heard; heard more than 60 min ago; heard only in the same cycle; a hashed field. None published; the refused count rises.
- [x] 1.5 **(FR-171, FR-172) no trace left.** A published or refused OSD row adds nothing to the seen store, the cross-cycle prior store, the native de-duplication, the hash table or the subtraction list; a later non-OSD row of a refused word's text is published.
- [x] 1.6 **(FR-173) auto-QSO.** An OSD row does not reach the answerer, caller or Hound services.
- [x] 1.7 **(FR-173) outbound.** An OSD row is not handed to the PSK Reporter channel or the external reporting channel.

## 2. Implementation

- [x] 2.1 Native: flag, tier, the amp-metric likelihoods, the OSD, the last-in-round-0 job (design D1 to D4), counters and `cpu_ms osd`.
- [x] 2.2 Managed: `LeanTier.Osd`, wire flag, setter and read-back, config key (default false), `Program.cs` wiring, gate and seen store (D5 to D7), marker and fan-out (D8, D9), log line.
- [x] 2.3 Shim bump (next after the one on `main`), rebuild the Windows DLL and the Linux `.so` (glibc floor check), `VERSION` 1.18 to 1.19 (commit before G9b reads it), the version sentence in `README.md` and `REQUIREMENTS.md` (G9a).
- [x] 2.4 `REQUIREMENTS.md`: FR-170 to FR-174 and the traceability rows.
- [x] 2.5 Commit locally; do not push. Do NOT run ASan/UBSan/fuzz locally.

## 3. Not the Developer's (QA)

- [x] 3.1 HK-039 review record; `pre_merge_check` once in a new scratch worktree.
- [x] 3.2 The one replay (spec §3): night `20261205_2153`, whole night, OFF against ON, one binary.
- [x] 3.3 One combined PR with the study records; the Captain's go before any push.

## 4. Amendment 2 (spec §4b, design D10; D7 is void)

- [x] 4.1 **(FR-175) test:** on the recorded-cycle fixtures, the setting-on run's non-OSD rows equal the setting-off run's, by batch.
- [x] 4.2 **(FR-175) test:** an OSD text later published by another tier is not published as OSD (replaces the two D7 tests).
- [x] 4.3 **(FR-175) test:** a last batch holding only OSD rows reaches the panel and ALL.TXT and no QSO service or feed.
- [x] 4.4 Implement; `REQUIREMENTS.md`: FR-175 and its traceability row, and correct FR-171/FR-172 where they describe the old publish point. Same VERSION 1.19 and shim 20260093 if native is untouched; if native changes, say so and bump the shim.

## 5. Default ON (the Captain, 2026-12-13: "yes, on by default. proceed")

- [x] 5.1 `decoder.osdRescue` defaults to **true** (constructor and property; absent key and missing `decoder` section read true; explicit false stays off). Tests and `REQUIREMENTS.md` FR-174 follow. Native unchanged.
