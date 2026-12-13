# Architect to QA: CALL-COLUMN, a standard "how many of our extra rows are real" line in every endurance and replay report (#362 a)

**Stamped:** 2026-12-13 14:23Z (`date -u` 14:23:30Z, when drafting began). **To: QA.**
- **QA tooling only:** `qa/` scripts and their unit tests. **No `src/` or `native/` change, no build, no replay, no run.**
- Branch `arch/362-call-check` (renamed from `arch/fg-tb-recheck`: both pieces of work are #362). Docs only.

**The Captain, 2026-12-13:** asked to look at #362, then chose *"Do (a), then close"*. #362 closes when this lands. Its (b) was answered by TB-RECHECK today (spec `2026-12-13-1355` §10), and its comment's live-gate idea shipped as OSD-RESCUE (v1.19, PR #368).

🔴 **NFR-021 / HK-037:** message text and callsigns stay inside the function that reads the logs. Only counts leave it. Nothing per message is written into a report.
🟢 **Minimal-test rule:** unit tests + QA's code review. No bar, no gate: the line is reported, and the Captain reads it.

## 1. Why

Every live night reports **OWS-only %** (our rows WSJT-X does not list): 7.2 % on `20261212_2351` (`endurance_anova_wsjtx.py:296`, shown by `compose_final_report.py:247-256`). Since 2026-12-12 we know such rows are mostly real (CALL-CHECK, `2026-12-12-1628`: 94 % of lean's ordinary no-trace rows). Yet the report still prints the raw share, and a reader takes it for "false". One more line fixes that for every future report.

## 2. What it measures

**Population U:** the OWS-only rows of the run, exactly as `ows_only_pct` counts them (same matching key, `anova_common.match_pairs`, `anova_common.py:258`).

**Tests, per row, on its callsign fields** (field rules as `qa/decoder-rebuild/call_check.py:44` `fields()`; `<...>` is not testable):
- **T-SEEN:** every call appears in another decode of the **pool** that night, at any time and any frequency.
- **T-PAIR:** for a two-call row, both calls together in another decode of the pool.
- **PASS** = T-SEEN, plus T-PAIR where the row has two calls.
- **T-SHAPE is dropped.** It passed 100 % in every U population on 12-12, so it does not tell rows apart, and it needs the C# grammar tool (`Ft8.FitProbe.exe`). That is a build dependency for no information.

**The pool (the one design choice; QA's (k) welcome):** **WSJT-X's `ALL.TXT` of the same run**, with the row's own cycle and same-text copies excluded.
- **Why not our own rows:** live `ALL.TXT` carries no batch marker (QA, TB-RECHECK (k) point 3), so our cross-cycle rows cannot be kept out, and a false seed would vouch for itself through its copy.
- **Why this is not the oracle mistake:** WSJT-X is asked only whether it heard **the station** at some time that night, not whether it decoded **this message**. That is a witness, not a judge.
- **What it costs:** a real station that WSJT-X never decoded all night fails. The K-REAL anchor below is measured against the same pool, which absorbs part of that, but not all (K-REAL's stations are by construction ones WSJT-X heard). The report states this under the line.
- **If** QA finds a reliable batch marker for our rows on disk (for example in a replay's output), QA may add our batch 1 + 2 rows to the pool **for that report type only**, and says so in the line.

**Anchors, per run:**
- **K-REAL:** a seeded 2,000 of the run's matched rows (seed fixed in the code), tested against the same pool. Fewer than 2,000 matched rows means all of them.
- **K-FALSE:** the constant **0.01 %** from `2026-12-12-1628` §2 (random words from noise positions). Cited, not re-measured: it is a property of random 28-bit calls, not of the night. Its caution travels with it: it understates a false word found beside a real signal.

**Estimate:** real share = (PASS(U) − K-FALSE) / (PASS(K-REAL) − K-FALSE), capped to [0, 1]. U-rows with no testable field are counted and left out of the rates.

**Amendment 1 (2026-12-13, from QA's note on the build `ee57c581`): estimate per stratum.** A single K-REAL rate biases the share whenever U and K-REAL hold different mixes of one-call and two-call rows, because two-call rows must also pass T-PAIR. On 12-12 the strata did differ (U-REST: one-call 1.00, two-call 0.89; `2026-12-12-1628` §2). So:
- compute the estimate separately for **one-call** and **two-call** rows, each against K-REAL's rate in the same stratum;
- the headline share is the two estimates weighted by U's testable counts in each stratum;
- the JSON carries both strata. The report line stays one figure.

## 3. Where it shows

1. **Endurance:** one line under the OWS-only figure in the final report (`compose_final_report.py`), for example:
   `OWS-only 7.2 % (3,667 rows): 3,410 testable, PASS 88.1 % (matched rows 95.8 %), estimated real share 0.92. Pool: WSJT-X's log; a station WSJT-X never heard counts as not seen.`
   The figures in the example are invented for layout. The JSON beside the report carries the same counts.
2. **Replays:** one importable function (for example `qa/endurance/call_column.py`: `call_column(ours_rows, ref_rows) -> dict of counts`). Replay harnesses call it on their no-trace rows and paste the same line. It is not retro-fitted into old harnesses.
3. **Old nights:** not recomputed. The first night with the line is the next one.

## 4. Unit tests (the minimal set)

- `fields()` on: CQ with and without a modifier, a two-call row, a hashed `<...>` field, `<CALL>`, a DXpedition text.
- Self-exclusion: a row whose only "sighting" is itself, or a same-text copy in the same cycle, fails T-SEEN.
- T-PAIR: two calls seen only separately fail; together they pass.
- Estimate: the formula, the cap, and the "no testable field" count.
- HK-037: the returned dict holds numbers only (a test asserts that no value is a string longer than a field name).

## 5. Done when

QA's code review record is committed, the tests pass, and the function and the report line are on QA's sprint branch. QA then posts the closing comment on #362 (what (a), (b) and the comment's idea came to, with the file and spec names) and closes it. QA, not the Architect, posts, because QA handles the remote.

## 6. Predictions

None. This is tooling with nothing to forecast.

🤖 Generated with [Claude Code](https://claude.com/claude-code)
