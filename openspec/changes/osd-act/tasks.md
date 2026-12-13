## 1. Decoder

- [x] 1.1 Pair and grid stores beside `OsdSeenGate`, fed at the same point (D3).
- [x] 1.2 The test and `sender_grid` port (D1, D2); hide or flag before mapping (D4, D5).
- [x] 1.3 `decoder.osdShowUnconfirmed` (D8); log line `osd_act=` and `osd_unconfirmed=`.

## 2. Daemon and web

- [x] 2.1 Channels in `DecodePump` (D6).
- [x] 2.2 Panel mark, tooltip, and the block on double-click, responder click and action sheet (D7).
- [x] 2.3 `REQUIREMENTS.md`: FR-179 to FR-181, FR-173 and FR-175 amended, history row; `README.md`; `VERSION` 1.21.

## 3. Tests

- [x] 3.1 Pair: within 60 min passes; separately, 61 min ago, same cycle only: fail.
- [x] 3.2 Grid: same grid passes; different or never sent fails.
- [x] 3.3 No applicable test is not actionable.
- [x] 3.4 An OSD row never enters either store.
- [x] 3.5 Actionable row reaches PSK and external reporting, not the automatic services (no OSD-only batch either).
- [x] 3.6 Default: a failing row is nowhere and is counted.
- [x] 3.7 Setting on: marked in the panel, in ALL.TXT, in no channel, double-click, responder click and sheet do nothing (web test).
- [x] 3.8 Both OSD keys off: byte-identical published output on the OSD-RESCUE fixtures.

## 3a. The engaged partner (amendment 2)

- [x] 3a.1 D9 in the decoder and `DecodePump`; `osd_qso=`; FR-182 in `REQUIREMENTS.md`.
- [x] 3a.2 Engaged with P, "ours P R-12" as an OSD row advances the QSO.
- [x] 3a.3 The same row while not engaged does not reach a service; nor does one with P's call but not ours.
- [x] 3a.4 An OSD CQ from P while idle starts nothing; a CQ reply while calling CQ with no partner reaches nothing.
- [x] 3a.5 A partner row the controller does not expect next changes nothing.
- [x] 3a.6 The engaged-partner row advances the QSO when our call was never heard; any other never-heard row is still refused.

## 4. QA

- [ ] 4.1 Code review record (HK-039).
- [ ] 4.2 Row-for-row check against `osd_act.py` on the replay's rows (spec §7).
- [ ] 4.3 `pre_merge_check` before the push.
