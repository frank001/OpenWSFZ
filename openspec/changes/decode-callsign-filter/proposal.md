**User-facing:** yes
**To:** QA (a later sprint; independent of `hound-mode-ui`, either can land first)
**Asked for by:** the Captain, 2026-12-11: "a simple text box in the middle bar where callsign can be typed and used as a
filter. including a small x to clear it." (It came up while discussing Fox hunting, but it is a general feature.)

## Why

A busy band shows dozens of decodes each period. When the operator is watching one station (a DXpedition Fox, a friend, a
QSO partner) there is no quick way to see only its traffic. The existing decode filter (`decode-panel-filtering`) works by
country, continent, zone and worked-before state, not by callsign. It also restricts what auto-answer acts on, so it is not
a casual "just show me this one" tool.

## What Changes

- **FR-165:** A text box in the bar under the waterfall (`#waterfall-controls`), between "Time scale" and the click hint
  (the place the Captain marked). Typing a callsign, or part of one, shows only the decodes that contain it. A small "×"
  inside the box clears it, and so does Esc. It applies as you type.
- It **only changes what you see**: auto-answer, the caller, Hound mode and the QSO transcript behave exactly as without it.
  It is separate from, and combined with, the existing filter (a row must pass both).
- It is kept for the browser tab (it survives a reload, not a new tab or another device). When it is active you can always see
  that it is, also on a phone with the waterfall collapsed.

## Capabilities

### New Capabilities

- `decode-callsign-filter`: FR-165.

The `decode-panel-filtering` capability is **not** modified. None of `DecodeFilterState`, `DecodeFilterEvaluator`,
`IDecodeFilterStore` or the answerer/caller filter hooks change, so the live 9-axis verification policy for that
capability does not apply (design D1).

## Impact

Web UI only: `web/index.html`, `web/js/main.js`, a new DOM-free `web/js/callsignFilter.js` with tests, `web/css/app.css`.
**No `src/` change and no native change.** `REQUIREMENTS.md` FR-165; the user documentation (decode list section); `VERSION`
minor bump.

## Out of scope

Several callsigns at once; wildcards or regular expressions; filtering the waterfall or the transcript; saving the text in the
daemon config; letting the box restrict auto-answer (design D1 says why).
