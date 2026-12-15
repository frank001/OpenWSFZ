## 1. Measurement and alert

- [ ] 1.1 The measurement, a line-by-line port of `analyse_file` (D1, D2); a test hook that takes int16-scale samples for V-SCAN.
- [ ] 1.2 The alert class, constants named with the spec §3 reasoning (D5).
- [ ] 1.3 Pump hook: after the dial discard, own task, one in flight, skip counter, copy if the array can be mutated (D3).
- [ ] 1.4 `tx` latch; report which source you used (D4).

## 2. Delivery

- [ ] 2.1 `noise` WebSocket event and 240-row history (REST or connect snapshot), types in `AppJsonContext` (D6).
- [ ] 2.2 `noise-levels.csv` writer (D8, D9); `decodeLog.noiseLog`, default true; settings page carries it through (D7).

## 3. Page

- [ ] 3.1 Status-bar read-out, trend lines, alert colour and mark, tooltip, no-data state, phone layout (D10).

## 4. Requirements

- [ ] 4.1 `REQUIREMENTS.md` FR-187, FR-188 and history row; `README.md`; `VERSION` 1.24.

## 5. Tests (spec §7, numbered as there)

- [ ] 5.1 Known tones: 100 Hz moves `hum100_db`, 50 Hz `hum50_db`, 1000 Hz neither; within 0.5 dB of the formula.
- [ ] 5.2 Level of a known sine within 0.05 dB; silence `-999.0`.
- [ ] 5.3 Alert rule: flat; +10.0 held 4 (on at the 4th, not the 3rd); +9.9; held 3; `tx` skipped; fewer than 124; dial change resets.
- [ ] 5.4 Off the decode path: slow measurement, decode rows, ALL.TXT bytes and every batch identical, skip counter rises.
- [ ] 5.5 File: header once, column order, CRLF, `F1`; setting off; `enabled` false; I/O failure one warning.
- [ ] 5.6 Numbers only: format check on every written row.
- [ ] 5.7 Web: read-out format, alert mark iff `alert`, 240 kept and trimmed, trend scaling.
- [ ] 5.8 Config: default true, round-trip, survives a partial save and the page's own payload.
