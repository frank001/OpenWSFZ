## 0. Before the Developer starts (QA)

- [ ] 0.1 Take the HK-005 **before** screenshots from `main` (design D6, items 1 and 4), with a synthetic `ADIF.log` and
      `Q`-prefix decodes only.

## 1. Implementation (Developer; web only, NO `src/` and NO native change)

🛑 Do NOT run ASan/UBSan/fuzz locally (Captain, 2026-11-27).

- [ ] 1.1 `web/js/callsignFilter.js` (DOM-free): `normaliseFilterText`, `callsignFilterMatches`, and the `sessionStorage`
      read/write helpers (design D2, D3).
- [ ] 1.2 `index.html` + `app.css`: the box and its `×` in `#waterfall-controls`, the active-state border (an existing token,
      no new palette token), and the portrait and landscape rules (D3, D4).
- [ ] 1.3 `main.js`: combine with `isDecodeVisible` at both `hidden` sites; re-apply on input; Esc and `×` clear it; restore it
      from `sessionStorage`; global key handlers ignore the box; the `Filter: … ×` chip when the bar is hidden (D1, D3, D4).
- [ ] 1.4 `REQUIREMENTS.md` FR-165 with traceability; the decode-list section of the user documentation (what matches,
      including the grid side effect; rows naming you always show; display only; kept per tab); `VERSION` minor bump over
      whatever `main` holds then.
- [ ] 1.5 `callsignFilter.test.js` (design D5). The existing JS tests pass unchanged.

## 2. Not the Developer's (QA)

- [ ] 2.1 HK-039 review record. Confirm `git diff --stat -- src/ native/` is empty, so `pre_merge_check` is the Captain's
      call (HK-006). Confirm no file of the `decode-panel-filtering` capability changed, so the 9-axis live verification
      does not apply.
- [ ] 2.2 The HK-005 **after** screenshots (design D6, all five items); NFR-021 scan of every image; show the Captain the pairs.
