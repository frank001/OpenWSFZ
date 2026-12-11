## 0. Before the Developer starts (QA)

- [ ] 0.1 Take the HK-005 **before** screenshots from `main` (design D8, items 1, 4, 5).

## 1. Implementation (Developer; managed code and web, NO native change)

🛑 Do NOT run ASan/UBSan/fuzz locally (Captain, 2026-11-27).

- [ ] 1.1 `decodeRowClasses.js`: `isFoxRowTokens` (mirrors `QsoMessageParsing.TrySplitDxpedition`, D1); `classifyDecodeRow`
      returns `fox` and `foxCallable`; `applyDecodeRowClasses` adds `decode-fox`. `isContestFormTokens` unchanged.
- [ ] 1.2 Decode row rendering in `main.js`: the "Fox" badge, the tooltip, the cursor, and a double-click on a callable Fox row
      with Hound mode off sends `houndPick: true` (D3, D4).
- [ ] 1.3 `phoneLayout.js` `rowSheetActions`: the D3 table.
- [ ] 1.4 `app.css`, `palette-tokens.json`, and all four `web/palettes/*.json`: `--color-row-fox-bg`, `--color-row-fox-hover-bg`
      (D4).
- [ ] 1.5 Daemon: `houndPick` on engage-decode; the click-started mode in `QsoControllerRouter` (Prepare first, then mode on,
      then switch off when the engagement ends, the re-pick race, the checkbox clearing the mark); `houndClickStarted` in the TX
      status (D2).
- [ ] 1.6 `TxConfig.ShowHoundSwitch`; the Settings checkbox and help line; the main-page visibility rule as a pure function in
      `houndMode.js`; the notice's extra line; the refusal stays visible after a refused click-start (D5).
- [ ] 1.7 `REQUIREMENTS.md` FR-160 to FR-162 with traceability; the Hound section of the user documentation (marked rows, the
      double-click, the setting, how to call a Fox seen only by its CQ); `VERSION` minor bump over whatever `main` holds then.
- [ ] 1.8 The tests in design D7. The existing engage-decode, Hound, answerer and caller tests must pass unchanged.

## 2. Not the Developer's (QA)

- [ ] 2.1 HK-039 review record; `pre_merge_check` once (the branch has `src/` changes).
- [ ] 2.2 The HK-005 **after** screenshots (design D8, all six items) against a test daemon with no radio or audio device in
      use; show the Captain the before/after pairs and the four palettes.
- [ ] 2.3 After merge: archive `ft8-hound-mode` and this change together, or this one after it (it modifies the same capability).
