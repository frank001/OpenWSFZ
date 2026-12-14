## 1. Native

- [ ] 1.1 Order parameter in `ftz_osd.c` (D1); flag 8192 (D4); origin 4 (D3); export `ftz_test_osd3` (D6).
- [ ] 1.2 Shim 20260096 and its version files (params version stays 9); rebuild **both** win-x64 and linux-x64 from the final source and check the exports of every committed binary; osx-arm64 by CI on push.

## 2. Managed

- [ ] 2.1 `decoder.osdRescueOrder3` in `DecoderConfig`, default false; wiring in the decoder and daemon (D5).
- [ ] 2.2 New origin and `DecodePath` value; `OSD-RESCUE3` in the path writer; every rescue-origin test covers it (D3).
- [ ] 2.3 `REQUIREMENTS.md` FR-185, FR-186 and history row; `README.md`; `VERSION` 1.23.

## 3. Tests (spec section 2)

- [ ] 3.1 A constructed vector with exactly 3 wrong basis decisions: order 2 does not return the codeword, order 3 does, with `flips` = 3.
- [ ] 3.2 Flag off: `ftz_test_osd` and the rescue give the same results as today on the existing vectors; flag 8192 without the rescue flag changes nothing.
- [ ] 3.3 Two CRC-valid candidates in reach: the smaller soft distance wins.
- [ ] 3.4 Origin 4 for a 3-flip word, 2 for one with <= 2 flips; path `OSD-RESCUE3` / `OSD-RESCUE`.
- [ ] 3.5 An origin-4 row is gated, hidden and excluded from the QSO controller and feeds exactly as an origin-2 row.
- [ ] 3.6 Config: default false, round-trip, explicit true kept by a settings-shaped POST, reaches native only with `osdRescue` on.
