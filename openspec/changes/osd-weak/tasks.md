## 1. Native

- [x] 1.1 Flag 4096; per-candidate V3 LLR buffer through `cf_process_one`'s `llr_out` (D1).
- [x] 1.2 Eligibility, job, CRC handling, result path, position (D2 to D5, D8).
- [x] 1.3 New 32-byte stats block (D7); shim 20260094 and its version files; win-x64 and linux-x64 binaries built locally, osx-arm64 by CI on push.

## 2. Managed

- [x] 2.1 `decoder.osdWeak`, default false, wired as `decoder.osdRescue` is (D6).
- [x] 2.2 Interop flag and stats; log line `osdw attempts= crc=` and `osdw=` ms (FR-177).
- [x] 2.3 `REQUIREMENTS.md` FR-176 to FR-178 and history row; `README.md`; `VERSION` 1.20.

## 3. Tests

- [x] 3.1 Sign and wiring: V3's own word back, none with flipped signs.
- [x] 3.2 CRC-failing codeword and all-zero refused.
- [x] 3.3 Not eligible: score 14 or more, another tier decoded, V3 not run, key off.
- [x] 3.4 Key off: byte-identical published decodes (old DLL against new on synthetic cycles; off/on compared in the tests).
- [x] 3.5 Key on: every key-off row is there with the same tier.
- [x] 3.6 A word with an unheard call is refused and counted in `osd_gated_out`.
- [x] 3.7 **Positive:** a cycle where key on publishes a row that key off does not, also with `osdRescue` off.

## 4. QA

- [x] 4.1 Code review record (HK-039).
- [x] 4.2 The one replay (spec `2026-12-13-1513` §4), plus the share of new rows that are among the desk's W-COH words.
- [ ] 4.3 `pre_merge_check` before the push.

## 5. Default ON (the Captain, 2026-12-13)

- [ ] 5.1 `decoder.osdWeak` defaults true; absent key and missing section read true; explicit false stays off.
- [ ] 5.2 Tests, doc comments, FR-177 and the change's own texts updated.
