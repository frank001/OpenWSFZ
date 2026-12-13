# Architect to QA: OSD-ACT build. OSD rows that pass a live pair / grid test become actionable; the rest are hidden by default (or shown, clearly marked, by a setting)

**Stamped:** 2026-12-13 16:49Z (`date -u` 16:49:01Z, when drafting began). **To: QA**, who writes the Developer task (HK-015).
- 🔴 **`src/` change, including the web UI (amendment 1; no `native/`): a separate Developer session (HK-011).** `pre_merge_check` before any push (HK-006).
- Branch `arch/362-call-check` (docs only).

**The Product Owner, 2026-12-13**, on OSD-ACT's counts (QA `2026-12-13-1644-qa-to-architect-osd-act-result.md`):
> *"go with option 1. but it should also be clear to the operator which rows are not actionable, I'm actually in doubt if we should show rows that are not actionable at all. I lean to suppressing them."*

Option 1 was: OSD rows that pass the live test get **spots, UDP and double-click** like any decode; the rest stay display-only. **His lean is built as the default (non-actionable rows suppressed), with one setting to show them clearly marked instead**, so he can switch without a build.

🟢 **Minimal-test rule:** unit tests + QA's code review. **No replay:** the counts are on file (OSD-ACT), and the first live night is the check.

## 1. What the counts say (night `20261212_2351`, OSD-WEAK replay ON, so both OSD steps)

| | rows a night |
|---|---:|
| OSD rows published today | 837 |
| **actionable (pass the live test)** | **408** (249 in WSJT-X, 159 unlisted passing; **0** of the 67 probably-false) |
| not actionable | 429 (233 in WSJT-X, 119 unlisted passing, **67 probably false**, 10 not judgeable) |

**With the default (suppressed), the visible OSD rows drop from 837 to 408 a night.** That removes all 67 probably-false rows, but also 352 real or likely-real ones. Those are not lost decodes in any usable sense, since they could never be acted on, but they leave the screen and `ALL.TXT`, and so our matched figures. OSD's matched contribution goes from about 482 to about 249 a night.

## 2. The live test (exactly OSD-ACT's, `bit-metrics/osd_act.py`)

Applied to **tier-OSD rows only**, after the existing OSD-SEEN gate and `IsPlausibleMessage` (`Ft8Decoder.cs:884`), using only earlier cycles:
- **L-PAIR** (two-call rows): both calls appeared **together** in one earlier published row within **60 min**.
- **L-GRID** (rows with a grid): the same call sent the **same grid** in an earlier published row (any earlier time since daemon start; entries older than 24 h may be dropped).
- **Actionable** = every test that applies passes. **A row to which no test applies is not actionable.** A grid the call never sent before **fails** L-GRID (QA's reading in OSD-ACT, kept).
- **The store** is fed exactly as `OsdSeenGate` is today: from the cycle's published rows that are **not** tier OSD and **not** cross-cycle (batches 3 and 4), at the same point (`Ft8Decoder.cs:894`). It is extended with a **pair → last-seen** map and a **call → grids** map (`OsdSeenGate.cs:17` holds call → last-seen today). OSD rows never enter it, actionable or not.

## 3. What each kind of row does

| | panel / `ALL.TXT` | PSK Reporter spot | external UDP | double-click (manual QSO) | automatic answering / auto-QSO |
|---|---|---|---|---|---|
| *(today, v1.19: every OSD row)* | *shown, unmarked* | *no* | *no* | ***yes** (amendment 1)* | *no* |
| ordinary row | as today | yes | yes | yes | yes |
| **OSD, actionable** | shown, **unmarked** | **yes** | **yes** | **yes** | **no** (unchanged) |
| **OSD, not actionable, default** | **not published** (counted only) | no | no | no | no |
| OSD, not actionable, setting on | shown, **clearly marked** (a visible tag on the row, for example "?" or "unconf", plus a tooltip; the Developer proposes, QA checks it is visible at a glance) | no | no | **no** (the row does not respond) | no |

- **Automatic answering stays off for every OSD row.** He named spots, UDP and double-click. Extending it is his call later.
- **Today's plumbing:** `DecodePump.WithoutOsd` drops every OSD row from the reporting and QSO channels (`DecodePump.cs:340`), and an all-OSD batch never reaches them (`:366`). The build lets **actionable** OSD rows through to the PSK Reporter and external-reporting channels and to the double-click path, and keeps them out of the answerer / caller automation. The Developer maps which channel serves double-click and states it; QA checks it against this table.
- **`DecodeResult`** carries the flag (for example `OsdActionable`, beside `OsdRescued`, `DecodeResult.cs:77`).

## 4. The setting

- **`decoder.osdShowUnconfirmed`**, bool, **default false**: non-actionable OSD rows are not published. When true they are shown, marked as in §3, and still never actionable. An absent key reads false.
- It is wired like the other decoder keys (`DecoderConfig.cs`; read once per cycle, as `OsdRescue`, `Program.cs:917, :1008`). It shows on the settings page beside the OSD keys, if those are shown there.

## 5. Log

The per-cycle line (`Ft8Decoder.cs:907`) gains `osd_act=` and `osd_unconfirmed=` (rows past the gate that failed the live test). `published=` counts rows actually published.

## 6. Unit tests

1. L-PAIR: the pair seen together earlier within 60 min passes; seen only separately fails; together but 61 min ago fails; only in the same cycle fails.
2. L-GRID: the same grid earlier passes; a different or never-sent grid fails.
3. No applicable test (a one-call row without a grid) means not actionable.
4. An OSD row never enters the pair or grid store.
5. An actionable OSD row reaches the PSK Reporter and external-reporting channels and is double-clickable; it does **not** reach automatic answering.
6. Default: a non-actionable OSD row is not in the panel, `ALL.TXT` or any channel, and is counted in `osd_unconfirmed`.
7. Setting on: a non-actionable OSD row is in the panel and `ALL.TXT` with the mark, is in no channel, and does not respond to double-click.
8. Every OSD key off (`osdRescue` and `osdWeak` false): byte-identical output on the OSD-RESCUE test fixtures.

🛑 **Do NOT run ASan / UBSan / fuzz locally.**

## 7. QA's check beyond review (desk, minutes, no replay)

Run the build's classifier (the managed method, through a test hook) over the OSD-WEAK replay ON rows and compare it with `osd_act.py`: **the same 408 / 429 split, row for row.** This confirms the build does what was counted.

## 8. The first live night

Read it like OSD-RESCUE's: `osd_act` and `osd_unconfirmed` against 408 / 429; spots from OSD rows on PSK Reporter; no restarts or abandoned cycles.

## 8a. Amendment 1 (2026-12-13, QA's (k) review; a wrong premise corrected)

🔴 **My premise "no OSD row can be acted on" was WRONG**, and I repeated it to the Captain.
- **Today (v1.19, live since 2026-12-12) every OSD row can be double-clicked in the panel and will transmit.** `DecodeResult.OsdRescued` is `[JsonIgnore]` (`DecodeResult.cs:76-77`), nothing in the web UI knows it, and the manual `engage-decode` call never looks at OSD.
- Only the automatic services, PSK Reporter and UDP are filtered (`DecodePump.WithoutOsd`, `DecodePump.cs:340`). The operator is in the loop for every such transmission, but a probably-false row can start one.
- QA verified this; I confirmed the `JsonIgnore`.

**Changes to this spec:**
1. **Scope:** `src/` **including the web UI.** Marking and blocking unconfirmed rows needs the OSD flags **serialised** into the panel feed, plus a web change. The double-click block is **UI-only**: the `engage-decode` API accepts any call, as it does today for every decode. Stated, not changed.
2. **Double-click for actionable OSD rows needs no work** (it already works). What is new is blocking it for unconfirmed rows shown under `decoder.osdShowUnconfirmed`. **With the default (suppressed), unconfirmed rows are never in the panel, so there is nothing to double-click.** That is what closes today's gap.
3. **FR-173 and FR-175 are amended:** PSK Reporter and external UDP now receive actionable OSD rows (and a batch of them). The answerer and caller channels still receive **no** OSD row, and no OSD-only batch, not even an empty one.
4. **A UDP Reply (for example a GridTracker click) on an actionable OSD row is ignored.** `TryEngageExternal` only accepts a CQ in the answerer's own batch, which excludes OSD rows. That is the safe side; it is stated, not changed.
5. **L-GRID is `call_check_grid.sender_grid` ported exactly** (QA's harness rule), so that §7 matches row for row.

## 9. Predictions

None. The split is already measured; §7 checks it.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
