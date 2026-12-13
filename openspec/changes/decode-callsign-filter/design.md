# Design: callsign text filter in the waterfall bar (FR-165)

Read against `main` `ae73e226`; rebased onto `3f4f80ca` (v1.15), where every cited file is unchanged. FR-165 is free on `main`
(FR-160 to FR-164 are reserved by `hound-mode-ui`). Synthetic calls only (NFR-021): our call `Q1OFZ`, other stations `Q3FOX`, `Q9ABC`, `Q9XYZ`.

## D1. Display only, separate from the existing decode filter

The existing filter (`decode-panel-filtering`) is owned by the daemon (`IDecodeFilterStore`, `/api/v1/decode-filter`) and
**gates automation**: the answerer and the caller skip decodes it hides (`QsoAnswererService.cs:485, 985, 1435`,
`QsoCallerService.cs:365, 528, 970, 1219`). The callsign box does NOT join that filter, for three reasons:

1. It is a quick viewing tool. If a forgotten box also restricted auto-answer, the station would silently stop answering
   everyone else, and nothing on the decode list would say why.
2. The Captain asked for something simple. Keeping it in the browser needs no API, no daemon state and no `src/` change.
3. Changing the `decode-panel-filtering` capability needs the live 9-axis hardware verification (standing policy of
   2026-07-10). Staying outside it keeps this a small web change.

The row is shown when `isDecodeVisible(decode, currentDecodeFilter) && callsignFilterMatches(decode.message, text, ownCall)`.
Both places that set `hidden` use it: rendering a new row (`main.js:1182`) and `reapplyDecodeFilterToRenderedRows`
(`main.js:507-514`). Typing re-applies it to the rows already shown, so earlier rows appear and disappear too, not just new
ones.

Not affected: the QSO transcript (it is captured before any filter, `main.js:1176-1180`), the waterfall, auto-answer, the caller,
Hound mode, decode logging, PSK Reporter.

## D2. What matches

New DOM-free module `web/js/callsignFilter.js`:

```
normaliseFilterText(raw)              -> the trimmed, upper-cased text; '' means "no filter"
callsignFilterMatches(message, text, ownCall) -> boolean
```

- Empty text: everything matches.
- The message is split on spaces. Each word is cleaned of `<` `>` brackets and a trailing `;`. The row matches when **any**
  word **contains** the text. The comparison ignores case.
  - It matches on part of a word, so `Q3F` and `FOX/P` work, and a prefix (`KH7`-style) shows a whole DXpedition or country
    prefix.
  - Every word is included, not only the callsign positions. Then `Q3FOX` matches its CQ, its reports, messages **to** it,
    and DXpedition rows where it is the hashed `<Q3FOX>`. That is the whole conversation, not just what the station sends.
    The side effect is that a grid (`AB12`) or `73` can match too. That is accepted (typing a grid shows that grid) and
    documented.
- **Rows that name our own call always stay visible** (`tokenMatchesCallsign` from `decodeRowClasses.js`, the same test as
  the `partner` highlight). A station calling us must never be hidden by a box we forgot about. This exception is shown in
  the box's tooltip.
- Only letters, digits and `/` count. Other characters are dropped while typing (`maxlength` 13). Spaces are not allowed, so
  there is one search word.

## D3. The box

- Markup in `#waterfall-controls`, after the `#waterfall-scale` select and before `.freq-readout-hint`:
  `<span class="callsign-filter"><input type="search" id="callsign-filter" placeholder="Filter callsign" aria-label="Filter
  decodes by callsign" autocomplete="off" spellcheck="false" maxlength="13"><button type="button" id="callsign-filter-clear"
  aria-label="Clear the callsign filter" hidden>×</button></span>`.
  A plain `text` input with its own `×` is also acceptable. A `search` input adds a browser clear icon on some browsers, so
  if it does, hide that one (`::-webkit-search-cancel-button`) so there is one `×`, the one the Captain asked for.
- The `×` is shown only while the box has text. Clicking it or pressing Esc clears the box and gives the focus back to the box.
- It applies on every `input` event, with no debounce: re-checking a few hundred rows is cheap. If the Developer measures a
  visible lag with a full list, a debounce of 150 ms or less is allowed.
- **Active state is obvious:** while text is present, the box gets an accent border (an existing palette token such as the
  focus/accent colour, so **no new palette token** and no palette file changes) and the tooltip
  `Showing only decodes containing "Q3FOX". Decodes that name you are always shown. Esc or × clears.`
- Typing in the box MUST NOT trigger any page keyboard shortcut. If `main.js` has a global key handler, it ignores events
  whose target is this input.
- Kept in `sessionStorage` (`owsfz.callsignFilter`): it survives a reload of the tab and is gone in a new tab, on another
  device, and after the browser is closed. Reads and writes are wrapped, like `readCollapsed`/`writeCollapsed` in
  `phoneLayout.js`, so blocked storage never breaks the page.

## D4. Phone layout

- Portrait (`max-width: 600px`): the bar already wraps (`app.css:1711`), and the box takes its own line at full width.
- Landscape phone: the bar does not wrap (`app.css:1734`). The box gets `min-width: 5.5rem` and may shrink, and the bar
  stays on one line on a 740 x 360 screen.
- 🔴 **Waterfall collapsed** (`#app.waterfall-collapsed #waterfall-controls { display: none; }`, `app.css:1705`): the box is
  hidden with it. While the filter is **active and** the bar is hidden, a chip is shown at the top of the decode list:
  `Filter: Q3FOX ×`. Tapping its `×` clears the filter. This way an active filter is never invisible. When the filter is empty,
  no chip is shown.
- The box is an ordinary input, so the touch gate (`isTouchPointer`) and the row sheets are not involved.

## D5. Tests (the Captain's minimal-test rule of 2026-11-24: unit tests and review; no replay)

`callsignFilter.test.js` (`node --test`), own call `Q1OFZ`:
- empty or whitespace text: everything matches; `normaliseFilterText(' q3fox ')` is `Q3FOX`
- `Q3FOX` matches: `CQ Q3FOX AB12`, `Q9ABC Q3FOX -12`, `Q3FOX Q9ABC R-05`, `Q9ABC RR73; Q9XYZ <Q3FOX> -12`, `Q9ABC Q3FOX/P RR73`
- part of a word: `3FO` matches `CQ Q3FOX AB12`, and `/P` matches `Q9ABC Q3FOX/P RR73`
- no match: `Q3FOX` against `CQ Q9ABC AB12` and `Q9ABC Q9XYZ -12`
- own call always visible: `Q1OFZ Q9ABC -10` and `Q1OFZ/P Q9ABC -10` match when the text is `Q3FOX`
- case: `q3fox` matches `CQ Q3FOX AB12`
- the stated side effect: `AB12` matches `CQ Q3FOX AB12`
- the combination with `isDecodeVisible`: a row hidden by the existing filter stays hidden whatever the box says (a test of
  the combining function, if the Developer puts it in the module; otherwise review only)

The existing `decodeFilter`, `decodeRowClasses` and `phoneLayout` tests must pass unchanged.

## D6. Before/after screenshots (HK-005)

QA takes the **before** set from `main` before the Developer's branch exists, and the **after** set from the branch, against a
test daemon with no radio or audio device (never the station daemon), with a synthetic `ADIF.log` and injected decodes that
use `Q`-prefix calls only (NFR-021; the Ctc/DXCC columns must not show real calls):

1. Desktop: the waterfall bar (before: no box; after: an empty box between Time scale and the hint).
2. Desktop: the box holding `Q3FOX`, the accent border, the list showing only Q3FOX rows plus a row naming `Q1OFZ`.
3. Desktop: after the `×`, the full list is back.
4. Portrait phone (360 x 740): the bar with the box, then the waterfall collapsed with the `Filter: Q3FOX ×` chip.
5. Landscape phone (740 x 360): the bar on one line.
