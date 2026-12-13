## 0. Before the Developer starts (QA)

- [ ] 0.1 Take the HK-005 **before** screenshots from `main` (design D8, items 1, 4, 5), with a synthetic `ADIF.log` (D8 NFR-021
      note).

## 1. Implementation (Developer; managed code and web, NO native change)

🛑 Do NOT run ASan/UBSan/fuzz locally (Captain, 2026-11-27).

- [ ] 1.1 `decodeRowClasses.js`: `isFoxRowTokens` (mirrors `QsoMessageParsing.TrySplitDxpedition`, D1); `classifyDecodeRow`
      returns `fox` and `foxCallable`; `applyDecodeRowClasses` adds `decode-fox`. `isContestFormTokens` unchanged.
- [ ] 1.2 Decode row rendering in `main.js`: the "Fox" badge, the "worked" badge (D5a), the tooltips, the cursor, and a
      double-click on a callable Fox row with Hound mode off sends `houndPick: true`, also on the confirmation retry (D2.2, D3, D4).
- [ ] 1.3 `phoneLayout.js` `rowSheetActions`: the D3 table.
- [ ] 1.4 `app.css`, `palette-tokens.json`, and all four `web/palettes/*.json`: `--color-row-fox-bg`, `--color-row-fox-hover-bg`
      (D4).
- [ ] 1.5 Daemon: `houndPick` on engage-decode; the click-started mode in `QsoControllerRouter` (Prepare first, then mode on,
      the re-pick race, the checkbox clearing the mark); the end reason from the Hound service and the D2 switch-off table (a
      completed QSO switches off ANY Hound mode); `houndClickStarted` in the TX status (D2).
- [ ] 1.6 `TxConfig.ShowHoundSwitch`; the Settings checkbox and help line; the main-page visibility rule as a pure function in
      `houndMode.js`; the notice's second line (click-started or manual); the refusal stays visible after a refused
      click-start (D5).
- [ ] 1.7 `IWorkedBeforeIndex` into `QsoHoundService.Prepare`: the "already in your log on this band" confirmation, with the same
      band function as the index (D5a).
- [ ] 1.7b `QsoHoundService.Start`: the first call only as a whole clip; past the whole-clip threshold it waits for the next own
      slot (D3b, FR-166), using `AlignLateStart`'s own threshold arithmetic.
- [ ] 1.7a The D3a rules in the router, under `_houndGate` and before any abort: M1 (the report-phase question; the same Fox
      changes nothing) and M2 (provisional: an ordinary row during a click-started call ends Hound mode and goes down the
      normal engage path); the D3 table's third column in `rowSheetActions`; the notice's M2 sentence.
- [ ] 1.8 `REQUIREMENTS.md` FR-160 to FR-164 and FR-166 with traceability. The Hound section of the user documentation covers: marked
      rows, the "worked" tag and its question, the double-click, the setting, how to call a Fox seen only by its CQ, and that
      Hound mode switches off after a completed QSO, however it was started. `VERSION`: minor bump over whatever `main` holds then.
- [ ] 1.9 The tests in design D7 (`Q`-prefix calls only, NFR-021). The existing engage-decode, Hound, answerer, caller and
      worked-before tests must pass unchanged.

## 2. Not the Developer's (QA)

- [ ] 2.1 HK-039 review record; `pre_merge_check` once (the branch has `src/` changes).
- [ ] 2.1a 🔴 **Before asking for the merge go:** show the Captain D8 item 9 in a browser and record his verdict on D3a M2 in the
      review record. If he rejects it, cut the fallback (D3a last paragraph) as a fix on the same branch.
- [ ] 2.2 The HK-005 **after** screenshots (design D8, all nine items) against a test daemon with no radio or audio device in
      use and a synthetic `ADIF.log`; NFR-021 scan of every image; show the Captain the before/after pairs and the four palettes.
- [ ] 2.3 Add "worked-before must compare band AND mode" to the open points of `docs/multi-mode/PLAN.md` when FT4 work starts
      (D5a).
- [ ] 2.4 After merge: archive `ft8-hound-mode` and this change together, or this one after it (it modifies the same capability).
