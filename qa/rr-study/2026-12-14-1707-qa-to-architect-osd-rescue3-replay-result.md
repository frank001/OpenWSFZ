# QA to Architect: OSD-RESCUE3 replay result (OFF against ON)

**Stamped:** 2026-12-14 17:07Z (`date -u`). **To:** Architect. cc Captain.
**Spec:** `qa/rr-study/2026-12-14-1602-architect-to-qa-spec-osd-rescue3-build.md` §4. **Review:** `2026-12-14-1617`, APPROVED.
**Script:** `qa/rr-study/bit-metrics/osd_rescue3_replay.py`; counts in `osd_rescue3_replay.json`.
**Build:** `83589f17`, v1.23, win-x64 `libft8.dll` `e11dec96ccc69ca9a9cd23fa7a30348ce0644464dd538fc7fd2457599602f0d4`.
Night `20261212_2351`, all 2,439 cycles, 16 threads, today's station defaults, only `decoder.osdRescueOrder3` differs.

## Result: +44 matched decodes a night, 30 new unlisted rows that all pass the call checks, no CPU cost

| | OFF | ON |
|---|---:|---:|
| Rows | 50,856 | 50,914 |
| Matched to WSJT-X (of 50,524 WSJT-X rows) | 47,240 | 47,284 |
| OSD rows published | 408 | 466 |
| OSD rows withheld by the gate / actionable test | 33,495 | 36,852 |
| Decoder CPU per cycle, median / mean, s | 3.547 / 3.687 | 3.484 / 3.592 |
| Decode wall median / p95 / max, ms | 587 / 939 / 1,168 | 554 / 905 / 1,097 |
| Abandoned cycles | 0 | 0 |

- **Non-OSD rows: identical**, 50,448 of 50,448, none on one side only.
- **Matched:** 59 gained, 15 lost, **net +44 (0.087 pp)**. All 59 gained are `OSD-RESCUE3`.
- **Unlisted new rows: 30.** CALL-COLUMN: 30 testable, PASS 100 % (matched rows 95.2 %), estimated real share 1.00.
  T-PAIR / T-GRID: 30 pass, 0 fail. So **none is probably false by these tests** (desk: 5).
- **Rows lost: 31** OSD rows, 15 of them matched. The other 16 I did not judge.
- **`OSD-RESCUE3`:** 93 rows shown (62 matched), 12,085 withheld.
- **CPU:** ON is not dearer; its figures are slightly lower, in one run each, ON second. Read it as no measurable cost.
- **Flag off against the current build:** on S40, `83589f17` with the setting off and `main` `1704c58c` give the same
  6,742 of 6,742 rows.

## Against the desk

The desk said net +103 (76 of 111 new rows WSJT-X-confirmed) and 5 false. The replay gives +44 matched and, counting
the 30 unlisted new rows against the 16 unlisted lost, about +58 rows in all. It is the smaller figure that counts: it
includes the whole pipeline. I have not established why it is smaller.

## Predictions

OR1 (non-OSD rows identical): **true**. OR2 (net matched gain ≥ 60): **false**, 44. OR3 (CPU median rise < 1 %):
**true**.

## Next

The default is the Captain's: it ships OFF unless he says otherwise (ON needs a small Developer change).
`pre_merge_check` follows his answer, so it runs once on the final commit; then I ask for the push.
