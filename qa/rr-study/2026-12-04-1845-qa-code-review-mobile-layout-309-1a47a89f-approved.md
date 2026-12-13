# QA code review (HK-039): #309, compact header, transcript bar and one-line desktop header, Developer head `1a47a89f`

Reviewed-commit: 1a47a89f8a7a4a76a037a35440dbd7089b150dd0
Verdict: APPROVED

Covers `22b90fdd`, `340b7f01` and `1a47a89f` (base `708bc308`; `e7bc9599` is QA's own spec commit, cherry-picked). Merged into `feat/mobile-309` as `8904f091`. Frontend only: `web/css/app.css`, `web/js/main.js`, `web/js/phoneLayout.js` and its test, `REQUIREMENTS.md` FR-127 and row 1.91.

## Read

- **Phone header:** every new rule is inside a phone media query. Labels, device name and rig readout are clipped, not `display: none`, so screen readers keep them; the connection dot keeps its colour.
- **Landscape toggle in the header:** the same button element is moved, not recreated, so its handler survives rotation; it is removed with its bar on the way back to desktop.
- **Transcript bar:** `#app` is padded by the QSO bar's measured height (`ResizeObserver` to `--phone-bar-height`); outside a phone layout the property is removed.
- **One-line desktop header:** two rules under `(min-width: 900px) and (pointer: fine)`; a small setter in `main.js` puts the full device name in the tooltip (not gated; part of the Captain's exception). `#audio-device` has no other writer.
- `node --test web/js/*.test.js`: 153 of 153 (QA, on `8904f091`). Other results as the Developer reported: Web tests 471, TraceabilityCheck PASS, G9a/G9b OK, VERSION 1.7.

## Rulings on the Developer's two questions

1. With a long frequency description the dial selector may be cut too, after the device name: accepted.
2. Where `main` itself wraps the header at 1280 and wider, one line is kept: accepted.

Both are written into the spec delta.

## QA's own errors found in this round

- The half-width desktop wrap is `main`'s own behaviour, not this change's (design D7). QA's "main" measurement was taken on a page without live data.
- The transcript bar lay under the QSO bar from `f124fda3`, which QA approved. The earlier layout check measured box sizes and did not test whether a control was covered.

## Not covered

Real-device behaviour (the Captain's second phone look). The layout measurement on the live daemon is recorded in the board, not here.
