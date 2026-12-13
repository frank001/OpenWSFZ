## 1. Native

- [ ] 1.1 Flag 4096; per-candidate V3 LLR buffer through `cf_process_one`'s `llr_out` (D1).
- [ ] 1.2 Eligibility, job, CRC handling, result path, position (D2 to D5, D8).
- [ ] 1.3 New 32-byte stats block (D7); shim 20260094 and its version files; binaries through CI for the three systems.

## 2. Managed

- [ ] 2.1 `decoder.osdWeak`, default false, wired as `decoder.osdRescue` is (D6).
- [ ] 2.2 Interop flag and stats; log line `osdw attempts= crc=` and `osdw=` ms (FR-177).
- [ ] 2.3 `REQUIREMENTS.md` FR-176 to FR-178 and history row; `README.md`; `VERSION` 1.20.

## 3. Tests

- [ ] 3.1 Sign and wiring: V3's own word back, none with flipped signs.
- [ ] 3.2 CRC-failing codeword and all-zero refused.
- [ ] 3.3 Not eligible: score 14 or more, another tier decoded, V3 not run, key off.
- [ ] 3.4 Key off: byte-identical published decodes on the OSD-RESCUE fixtures.
- [ ] 3.5 Key on: every key-off row is there with the same tier.
- [ ] 3.6 A word with an unheard call is refused and counted in `osd_gated_out`.
- [ ] 3.7 **Positive:** a cycle where key on publishes a row that key off does not, also with `osdRescue` off.

## 4. QA

- [ ] 4.1 Code review record (HK-039).
- [ ] 4.2 The one replay (spec `2026-12-13-1513` §4), plus the share of new rows that are among the desk's W-COH words.
- [ ] 4.3 `pre_merge_check` before the push.
