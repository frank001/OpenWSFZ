# QA code review: callsign text filter in the waterfall bar (FR-165)

`feat/callsign-filter`, reviewed 2026-12-11 21:48Z, full diff against `qa/sprint-callsign-filter` (8 files, +341 / -7). Task:
`dev-tasks/2026-12-11-callsign-filter-fr165.md`; spec `openspec/changes/decode-callsign-filter/` (`ddd520c9`).

Reviewed-commit: 06114a91d73654a5ee884a585c8977b60791dcc6

Verdict: APPROVED. No required changes; notes below.

## Checks done by QA

- `git diff --stat origin/main HEAD -- src/ native/`: empty. No file of the `decode-panel-filtering` capability changed (name search of
  the diff for the filter store and decode-filter files: none), so the 9-axis live verification does not apply; `pre_merge_check`
  is the Captain's call (HK-006).
- `node --test` over the 26 `web/js/*.test.js` files: 260 tests, 260 pass, 0 fail (the Developer's count). The 12 new tests are in
  `callsignFilter.test.js`, names prefixed `FR-165:`. Developer's full unfiltered `dotnet test OpenWSFZ.slnx`: 0 failed (regression run).
- `check_version_docs.py` OK (v1.16 in README and REQUIREMENTS); `check_version_bump.py origin/main` OK.
- Code read in full. Both `hidden` sites now call `isRowVisible` (`reapplyDecodeFilterToRenderedRows`, `handleDecodes`); typing re-applies
  to rows already shown; the own-call exception reuses `tokenMatchesCallsign` (same test as the `partner` highlight) and follows a
  callsign change in the config (`applyConfig`); storage failures are swallowed; display only, nothing reaches the daemon.

## Browser look (HK-005), scratch daemon on port 8099

No audio device, no CAT, synthetic `ADIF.log`, eight decodes injected over a mocked WebSocket, `Q`-prefix calls only. Before from
`main` `3f4f80ca`, after from this commit. Folders `_qa-scratch/shots/out/cs-before` and `cs-after`.

- Desktop: one empty box between Time scale and the hint; with `Q3FOX` typed there is the accent border and a single `x`, and four
  rows remain: the two that name `Q1OFZ`, `Q9ABC Q3FOX -12`, `CQ Q3FOX AB12`. The `x` brings the full list back.
- Portrait 360 x 740: RX, TX, Hold and Time scale still fit on one row (the Developer's open point 3); the box is on its own
  full-width line; with the waterfall collapsed the `Filter: Q3FOX x` chip shows above the filtered list.
- Landscape 740 x 360: the bar is collapsed by default there, so the box is reachable after opening Waterfall; opened, the box shares the
  row and fills it; collapsed again with an active filter, the chip shows.
- NFR-021: every image shows only the injected `Q` calls and the empty region column; no real call can appear (the scratch ADIF holds
  two `Q` calls).

## Notes (not required)

1. In landscape the box is a tap away (open Waterfall), because the bar is collapsed by default there. By design (D4); say so if the
   Captain finds it surprising.
2. The box drops spaces and every character but letters, digits and `/`, so a `;` can never be typed; `RR73` still finds `RR73;` (the
   trailing `;` is stripped from the message words).
3. The Developer did not open the page in a browser; the screenshots above are the first look. Nothing found.

## Not yet done

The Captain's look at the before/after pairs and his push go (HK-033); merge needs a second go.
