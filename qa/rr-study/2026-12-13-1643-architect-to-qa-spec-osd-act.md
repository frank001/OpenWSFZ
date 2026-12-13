# Architect to QA: OSD-ACT, how many OSD rows pass a stricter LIVE test (could they be made actionable?)

**Stamped:** 2026-12-13 16:43Z (`date -u` 16:43:47Z, when drafting began). **To: QA.**
- **Desk only**, on the OSD-WEAK replay rows already on disk. **No `src/` or `native/` change, no build, no replay.** About 30 minutes.
- Branch `arch/362-call-check` (docs only).

**The Product Owner, 2026-12-13:**
- *"why show the 53 decodes that fail the tests and can't be acted upon?"*
- Then, after my answer that **no** OSD row can be acted on (no spots, UDP or auto-QSO, by design), and that the night-wide tests cannot be run live: *"have qa count how many OSD rows pass a stricter live test"*.

🔴 **NFR-021 / HK-037:** aggregates only. Text and calls stay in the reading function.
🟢 **Counts, no line.** The Captain decides whether a build follows.

## 1. The question

If OSD rows were allowed to act (spots, UDP, double-click and auto-QSO) **only when they pass a live test**, meaning one that uses only what the decoder knows at that moment, how many real and how many false would act, a night?

## 2. Rows

The **ON arm** of the OSD-WEAK replay (`results/2026-12-13-osd-weak/`, night `20261212_2351`, binary from `e365d70a`), every **tier-OSD** row, split into **OSD-RESCUE** (score ≥ 14) and **OSD-WEAK** (score < 14). Each already carries its class from the replay report:
- **REAL-W:** in WSJT-X (±10 Hz);
- **U-PASS / U-FAIL:** unlisted, passing or failing the night-wide T-PAIR / T-GRID;
- **NJ:** not judgeable.

QA states the tier counts (expected about 481 + 356 on this night).

## 3. Live tests (causal: earlier cycles only, never the row's own cycle, never later)

**Store:** our published **non-OSD** rows of earlier cycles. Leave out cross-cycle rows if the replay output marks them; if it does not, say so. The store starts empty at the night's start, as live.

| test | applies to | passes when |
|---|---|---|
| **L-PAIR** | two-call rows | both calls appeared **together** in one earlier row within **60 min** (the shipped seen window, spec `2026-12-12-2005` §2.2) |
| **L-PAIR-ANY** | two-call rows | the same, at any earlier time that night |
| **L-GRID** | rows with a grid | the same call sent the **same grid** in an earlier row that night |

**Actionable (ACT):** the row passes **every** test that applies to it (L-PAIR with the 60-minute window, and L-GRID where there is a grid). A row to which no test applies (for example a one-call row with no grid, or a signal report with a hashed call) is **not** actionable.

## 4. Report, per tier and pooled, a night

1. A table: **rows × {REAL-W, U-PASS, U-FAIL, NJ}** against **{ACT, not ACT}**, plus L-PAIR, L-PAIR-ANY and L-GRID each alone.
2. **The yardstick:** the same live tests on a seeded 2,000 of the night's **ordinary** matched rows (non-OSD, in WSJT-X). It shows how many **real** decodes the test would also block, for example a station's first call to a new partner.
3. **The half-real window** among ACT rows: within ±10 Hz / ±0.16 s of a WSJT-X decode with different text.

## 5. A limit to state, not to fix

U-FAIL was judged by the **night-wide** T-PAIR / T-GRID, and L-PAIR / L-GRID are their causal halves. So a row in **ACT** that is also **U-FAIL** is close to impossible by construction. A low "ACT ∩ U-FAIL" does **not** show that actionable rows are clean. The independent figures are:
- the share of ACT rows that WSJT-X confirms (REAL-W), set beside the same share for all OSD rows;
- the half-real window (§4.3).

The remaining risk is the one CALL-CHECK cannot see: **a right pair with a wrong report.** For an actionable row that matters, because a wrong report could be logged. Say so in the report.

## 6. Output

One report To: Architect in `qa/rr-study/`, aggregates under `qa/rr-study/results/2026-12-13-osd-act/`. No predictions (a count for a decision).

🤖 Generated with [Claude Code](https://claude.com/claude-code)
