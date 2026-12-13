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

## 8b. Amendment 2 (2026-12-13 17:01Z, `date -u` 17:01:53Z): OSD rows from the current QSO partner go to the QSO controller

**The Product Owner:** *"why is this requirement there? If we have engaged with a partner then any decode with that partner must be real and not an FP, right?"* I answered: right for **continuing** a QSO, not for **starting** one. Then I offered this change, and he said **"yes"**.

**Why the old rule was too blunt:**
- "Automatic answering ignores every OSD row" was my conservative default, not a measured need.
- A random false word carrying both our call and the engaged partner's is negligible.
- Ignoring a real partner message stalls the QSO. A weak partner is exactly where OSD helps.

**The remaining risk, stated:** a corrupted OSD copy of the partner's real transmission. It keeps both calls (well received) and garbles the rest, for example a report read as RR73. The controller's own "expected next message" check limits it. It is unmeasured: the recorded nights were receive-only.

**The rule (replaces "automatic answering: no" in §3 for this one case):**
- An OSD row is **given to the QSO controller** only when all of these hold:
  - (1) a QSO is **in progress** (engaged) with station P;
  - (2) the message carries **our call and P's call**;
  - (3) the controller treats it as it treats any decode, **accepting only a message it expects next**. No new acceptance logic.
- **Such a row is actionable whatever L-PAIR / L-GRID say.** The engagement is the evidence that the pair is real. This matters when the partner's **first** reply to our CQ or call arrives only through OSD. L-PAIR would fail it, because the pair was never heard together before, and the QSO would stall. It is therefore **published** (not suppressed) and unmarked.
- **Starting stays closed:** no OSD row, actionable or not, may start a QSO automatically. That means auto-answering a CQ, replying to a new caller, or any engagement the controller makes on its own. Manual double-click on an actionable row is as in §3.
- **Plumbing:** today an OSD-only batch never reaches the answerer or caller channels (`DecodePump.cs:366`), and `WithoutOsd` strips OSD rows from them (`:340`). The build delivers OSD rows that meet (1)–(2) to the channel that serves the engaged QSO, through the existing late-batch path ("late-batches-in-qso", `DecodePump.cs:68`). Every other OSD row stays out. The Developer states where the engaged partner is known (controller or pump) and where the filter sits; QA checks it against this rule. **FR-173 / FR-175 are amended accordingly** (QA's FR text).
- **Log:** `osd_qso=` counts OSD rows delivered to a QSO, so the first nights with QSOs show how often it happens.

**Unit tests added (to §6):**
- 9: engaged with P, an OSD row "OURCALL P R-12" reaches the controller, which advances.
- 10: the same row while **not** engaged does not reach it.
- 11: an OSD row with P's call but **not** ours does not reach it.
- 12: an OSD CQ from P while idle does not start anything.
- 13: engaged with P, an OSD row "OURCALL P" with a message the controller does not expect next is ignored by the controller as for any decode.

## 8c. Amendment 3 (2026-12-13 17:03Z, `date -u` 17:03:02Z; QA's readings of amendment 2, all accepted)

1. **§8b contradicted itself, and that is corrected.** A first reply to **our CQ** has no engaged partner yet. Taking it would be a **start**, so it stays closed: CQ replies never come from OSD. A first reply from P to **our call to P** (we engaged P, by double-click or the controller) **does** qualify. Strike "to our CQ or" from §8b.
2. **Hound (DXpedition) mode gets no OSD row** in the QSO controller.
3. **"Carries our call and P's call" means addressed to us from P:** first call field ours, second P. Not either order.
4. **Design gap closed: the engagement test runs in the DECODER, not in `DecodePump`.** Non-actionable rows are dropped in `Ft8Decoder` before publication (default suppression), so the pump would never see a partner row that fails L-PAIR / L-GRID.
   - The decoder already holds the engaged partner each cycle: the QSO services' AP constraints `_apConstraints`, with `MycallBits` / `HiscallBits` read once per cycle (`Ft8Decoder.cs:678-680`), which QSO-AP uses.
   - The live-test step treats an OSD row as **actionable by engagement** when it is "OURCALL P …" with P the current `HiscallBits` partner, and marks it so (for example `OsdInQso`).
   - `DecodePump` then delivers only rows so marked to the engaged QSO's channel.
   - The Developer confirms that `_apConstraints` is set exactly while a QSO is engaged (not while merely calling CQ), and says so. If it is also set while calling CQ with no partner, the partner test must use the controller's engaged state instead.

## 8d. Amendment 4 (2026-12-13 17:07Z, `date -u` 17:07:16Z): an engaged-partner OSD row skips the OSD-SEEN gate

**Found by the Developer, routed by QA.** The OSD-SEEN gate (`Ft8Decoder.cs:884`) runs first and needs **every** call heard in an earlier cycle, **ours included**. We never decode ourselves, so "OURCALL P R-12" was refused unless someone else's ordinary decode had carried our call within 60 min. P's first reply via OSD would mostly be lost, quietly defeating amendment 2.

**The Product Owner chose B** (via QA: *"tell him to switch to B"*; the Architect agreed):
- An OSD row that is **actionable by engagement** (§8c 4: "OURCALL P …", with P the engaged `_apConstraints` partner, not hound mode) **skips the OSD-SEEN gate**.
- **`IsPlausibleMessage` still applies**, and the QSO controller's expected-next check still decides whether it acts.
- Why it is safe enough: a random false word matching both exact calls is negligible. The residual risk, a corrupted copy of P's real message, is the one already accepted, and it would pass the gate anyway once the calls are heard.
- **Unit test 14:** engaged with P, with our call never heard by anyone, an OSD row "OURCALL P R-12" reaches the controller.

## 9. Predictions

None. The split is already measured; §7 checks it.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
