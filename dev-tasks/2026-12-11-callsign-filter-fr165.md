# Developer task: the callsign text filter in the waterfall bar (FR-165)

**From:** QA, 2026-12-11. **Authorised by:** the Captain ("go with arch/callsign-filter first", 2026-12-11 21:3x).

## Branch

`feat/callsign-filter`, from `qa/sprint-callsign-filter` (local; `main` `3f4f80ca`, v1.15, plus the Architect's spec `ddd520c9` and this
file). Commit locally. Do not push. One combined PR; QA opens it.

## What to build

**Read first:** `openspec/changes/decode-callsign-filter/` (`proposal.md`, `design.md` D1 to D6, `specs/`, `tasks.md`). The design is the
contract; the Developer chooses the code. Tasks 1.1 to 1.5 of `tasks.md` are yours; section 0 and section 2 are QA's.

In one paragraph: a text box with a small `x` in `#waterfall-controls` (`web/index.html:57`). A decode row is shown only when it passes the
existing decode filter AND the callsign text (`isDecodeVisible(...) && callsignFilterMatches(...)`) at both `hidden` sites
(`web/js/main.js:507-514` and `:1182`); any word of the message (without `<` `>` and a trailing `;`) containing the text, case
ignored; a row naming our own call is always shown. `x` and Esc clear it; the text is kept in `sessionStorage`; while the waterfall bar is
collapsed an active filter shows a `Filter: Q3FOX x` chip above the decode list. Display only: **no API, no daemon state, no `src/`, no
`native/`.** Do not touch the `decode-panel-filtering` capability.

## Points QA will check in review

- `git diff --stat -- src/ native/` empty.
- Typing re-applies the filter to rows already on screen (not only new rows).
- The QSO transcript, auto-answer, the caller, Hound mode, decode logging and PSK Reporter are unaffected.
- The box is not captured by the page's global key handlers (typing a letter in it must not trigger a shortcut).
- One `x` only (hide the browser's own search-cancel icon if the input type adds one).
- Phone portrait and landscape rules; the chip when the bar is hidden.
- A `Q`-prefix call everywhere in tests and fixtures (NFR-021).

## Tests

`web/js/callsignFilter.test.js` per design D5 (node `--test`). Minimal-test rule: unit tests and review, no replay. The existing JS tests
pass unchanged.

## Rules

- **Do NOT run ASan/UBSan/fuzz locally.** No bare delays in committed tests.
- `Q`-prefix calls only; no radio maker or model name.
- Do not start the station daemon or touch its config directory or any serial or audio device. If you want to look at the page, use a test
  daemon with its own config and port, no audio device and no CAT, and never the station's `ADIF.log`.
- `REQUIREMENTS.md`: FR-165 and the next revision row after 2.01. `VERSION` 1.15 to 1.16 (user-facing, no native change, so no shim bump).
  Commit before `check_version_bump.py` reads it. Update the version anchor sentences in `README.md` and `REQUIREMENTS.md` too, or G9a fails
  (it did on the last sprint).
- The decode-list section of the user documentation: what matches (including the grid and `73` side effect), that rows naming you always
  show, that it is display only, that it is kept per browser tab.

## Acceptance

The tests above green and the full unfiltered suite green (JS and `dotnet test OpenWSFZ.slnx`; nothing in `src/` changes, so the .NET
suite is a regression run). No replay.

## Hand-back

To the QA session: commit SHAs, test counts, anything done differently. QA then does the HK-039 review, the HK-005 after screenshots
(a test daemon with a synthetic ADIF.log, every image scanned for non-`Q` calls), shows the Captain the pairs, and asks for the push go.
