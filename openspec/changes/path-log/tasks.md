## 1. Native

- [ ] 1.1 Per-result origin byte buffer (none / start-cut / OSD rescue / OSD weak), params version 9, NULL allowed; `out_tiers` untouched (D6).
- [ ] 1.2 Shim 20260095 and its version files; rebuild **both** win-x64 and linux-x64 from the final source and check the exports of every committed binary; osx-arm64 by CI on push.

## 2. Managed

- [ ] 2.1 Interop for the origin buffer; path, round, pass and OSD flags carried on non-serialised members (D5).
- [ ] 2.2 Withheld records out of the decoder on their own route (D1, D7).
- [ ] 2.3 The writer, sharing ALL.TXT's formats (D3, D8), fed from ALL.TXT's own list (D2).
- [ ] 2.4 `decodeLog.pathLog`, default true; settings page carries it through, no control (D4).
- [ ] 2.5 `REQUIREMENTS.md` FR-183, FR-184 and history row; `README.md`; `VERSION` 1.22.

## 3. Tests (spec §6, numbered as there)

- [ ] 3.1 Setting on vs off: decode rows, ALL.TXT bytes, panel and every channel identical.
- [ ] 3.2 No message content in any field, hidden and gated rows included.
- [ ] 3.3 `shown` count and join columns equal ALL.TXT per cycle.
- [ ] 3.4 Every path name produced by a fixture that makes it; none `UNKNOWN`.
- [ ] 3.5 `hidden`, `gated`, and `shown` + `unconf` with the show setting on; a cycle whose only OSD row is withheld still writes it.
- [ ] 3.6 `act`, `unconf`, `qso` flags.
- [ ] 3.7 Partial pass: `pass=partial`; no second `shown` row unless ALL.TXT gets a second line.
- [ ] 3.8 `pathLog` false, or `enabled` false: no file.
- [ ] 3.9 Header once; CRLF, ASCII.
- [ ] 3.10 Origin buffer NULL: output byte for byte; with it: tags match, `out_tiers` unchanged.
- [ ] 3.11 A write failure: one warning, ALL.TXT written.
- [ ] 3.12 A settings-shaped POST without the key, or the page's payload, keeps an explicit false.
