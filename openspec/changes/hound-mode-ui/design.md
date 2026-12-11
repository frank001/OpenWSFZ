# Design: Hound mode UI (FR-160 to FR-162)

Read against `main` `ae73e226`. Line numbers are from that commit. Synthetic calls only (NFR-021): our call `Q1OFZ`, the Fox
`Q3FOX`, other Hounds `Q9ABC`, `Q9XYZ`.

## D1. What a "Fox row" is, and why it is narrower than `isContestFormTokens`

A Fox row is a row whose text is a DXpedition (type 0.1) message, using **exactly the same test the daemon uses**,
`QsoMessageParsing.TrySplitDxpedition` (`src/OpenWSFZ.Daemon/QsoMessageParsing.cs:83-95`):

- exactly 5 space-separated tokens,
- token 2 is exactly `RR73;`,
- token 4 is at least 3 characters long, starts with `<` and ends with `>` (the Fox's hashed call).

The browser test (new `isFoxRowTokens(tokens)` in `decodeRowClasses.js`) MUST match the daemon's test. If they differed,
the page would mark rows the daemon refuses, or the other way round. The predicate's doc comment names the C# method, and the
JS tests copy the C# test cases for that method.

A Fox row is **callable** when the text between the brackets is a call (`<Q3FOX>`, `<Q3FOX/P>`). It is **not callable**
when the hash is unresolved (`<...>`): the daemon's `TryIdentifyFox` returns false for that (`QsoHoundService.cs:291`),
so offering a click would only produce "fox-not-identified". An unresolved Fox row is still marked (it is a Fox), but its
tooltip says the call has not been received in full yet and it has no click action.

A Fox row is also **not callable** when its **first** call is ours or our base call (`Q1OFZ RR73; Q9ABC <Q3FOX> -09`): that is the
Fox signing us off (FR-157), and a double-click on it after the QSO is logged would call the same Fox again. It is marked (Fox
and partner) and has no click action (QA review of `7628a772`). A row whose **second** call is ours
(`Q9ABC RR73; Q1OFZ <Q3FOX> -12`, a report to us) stays callable: picking it starts calling that Fox, as FR-155 already allows.

**Not marked**, and why (QA's brief; Captain 2026-12-11):

- RTTY Roundup rows (`TU; Q9XYZ Q1ABC R 579 MA`, `Q9XYZ Q1ABC 579 MA`, `Q9XYZ Q1ABC 559 0013`). `isContestFormTokens`
  flags these as display-only, and it **stays unchanged**: it still guards the `responder` class. The new predicate is a
  separate function.
- A Fox's plain CQ (`CQ Q3FOX AB12`) and its standard reports (`Q9ABC Q3FOX -12`). On the air these look exactly like any
  other station's messages, and there is no DXpedition call list. Fox messages that are addressed to us are already marked
  `partner`.
- Rejected alternative: remembering in the browser each call seen in a resolved Fox row and marking that call's later CQs.
  It is cheap, but the Captain said these rows need no marking. Not done.

## D2. A click-started Hound mode switches itself off, and the daemon does it

**Ruling on QA's question 1:** yes. Hound mode that was started by double-clicking a Fox row while Hound mode was off
switches itself off when that engagement ends, **whatever the reason**: the QSO is logged (FR-157), no answer after 4
calls (FR-155), the reports run out (FR-156), Abort, the watchdog, or a transmit interlock (FR-158). Hound mode switched on
by hand (the checkbox) stays on until it is switched off by hand, as today.

**Why the daemon does it, not the page.** A web-only version would have to watch the TX status and post `hound-mode off`
itself. It would leave Hound mode stuck on when the tab is closed or reloaded, or when the pick was made on the phone and
the desktop tab is the one watching. Only the daemon knows reliably when an engagement has ended. The cost is a small
managed-code change. It needs no native change.

**Mechanism (the contract; the Developer chooses the code):**

1. `POST /api/v1/tx/engage-decode` takes a new optional boolean `houndPick` (default `false`). The page sends `true` only
   for a double-click or sheet action on a Fox row while Hound mode is off.
2. With `houndPick: true` and Hound mode **off**, the router (`QsoControllerRouter`, under `_houndGate`):
   a. runs `_hound.Prepare(...)` **first**. A refusal or a needs-confirmation answer returns exactly as today (409
      `houndRefusal` / `requiresConfirmation`) with **Hound mode left off and the configured role untouched**. This works
      because `Prepare` reads only the config and the message, not the mode (`QsoHoundService.cs:228-265`).
      🔴 **The confirmation retry.** When `Prepare` asks for confirmation (`QsoHoundService.cs:252-257`), the page asks the
      operator and posts again with `confirm: true` (`main.js:1296-1301`). That second POST MUST carry `houndPick: true` as
      well. Without it, a confirmed click-start arrives as a plain pick with Hound mode off and gets a 422 (QA review of
      `7628a772`).
   b. if `Prepare` accepts, it switches Hound mode on exactly as `SetHoundModeAsync(true)` does (`QsoControllerRouter.cs:226-243`,
      including aborting the answerer and caller), marks the mode **click-started**, and starts the engagement.
3. With `houndPick: true` and Hound mode already **on**, the request is handled exactly like today's Hound pick (FR-155). The
   click-started mark is not changed: a manual mode stays manual, and a click-started mode stays click-started.
4. When a click-started Hound mode's engagement ends, the router switches Hound mode off exactly as
   `SetHoundModeAsync(false)` does: back to the configured role, `autoAnswer` saved `false`, Idle published.
5. 🔴 **Re-pick race.** `EngageFoxAsync` aborts the running engagement before starting the new one
   (`QsoControllerRouter.cs:285-290`). That abort MUST NOT count as "the engagement ended" for step 4. Otherwise double-clicking
   a second Fox row while the first is calling would switch Hound mode off between the two. The switch-off decision is made
   under `_houndGate`, or by some other means that is just as watertight. A test covers it.
6. Ticking the checkbox while the mode is click-started clears the mark (the mode becomes manual). Unticking switches it off,
   as today.
7. `GET /api/v1/tx/status` (and the WS status push, where the role is published) carries `houndClickStarted: bool`, so the
   page can show the notice's extra line (D5). Name the field as you like, but it must be added to `AppJsonContext`.
8. Not persisted. FR-154's "off at every daemon start" and FR-158's "never saves tx.autoAnswer" stay as they are.

**Ruling on QA's question 2 (a click on a Fox CQ):** a Fox's CQ is not marked (D1), so a click on it does exactly what it
does today in the current mode. With Hound mode **off**, a double-click on any CQ is a normal answer (the answerer path).
With Hound mode **on**, it picks that station as the Fox (FR-155, `TryIdentifyFox`'s CQ branch). That is how the Captain
works a Fox he can only see calling CQ: tick the switch (FR-162: it is shown while on, or always with the setting), then
double-click its CQ. The user documentation says so in one sentence.

## D3. Row actions (QA's question 3: "Call this Fox" on every row in Hound mode)

**Ruling: it stays while Hound mode is on.** FR-155 lets the operator pick the Fox from its CQ or a standard message, and
those rows cannot be told apart from anyone else's (D1). Removing the action would remove the only way to pick a Fox that has
not yet sent a type 0.1 message. The daemon's later check (`TryIdentifyFox`, refusal shown) is the right place for it.

With Hound mode **off**, `rowSheetActions` gains a Fox-row case. Precedence: the Fox case wins over `partner`, because a
type 0.1 row that names us has no answerer meaning (with Hound off, engage-decode on it is a 422 today):

| Row | Hound off | Hound on |
|---|---|---|
| Fox row, callable | `[Call this Fox]` (sends `houndPick: true`) | `[Call this Fox]` (as today) |
| Fox row, unresolved `<...>` | `[]` (no sheet) | `[Call this Fox]` (as today; the daemon refuses with "fox-not-identified") |
| Fox row, first call ours (the Fox's `RR73` to us) | `[]` (no sheet) | `[Call this Fox]` (as today: Hound mode on is a deliberate choice) |
| any other row | unchanged | `[Call this Fox]` (as today) |

Desktop: the row's existing double-click engage handler (`main.js:1253`) sends `houndPick: true` for a callable Fox row
while Hound mode is off. A single click on a Fox row does nothing. Every action in the decode list that starts a
transmission is a double-click today, and a single-click transmit would be a new way to key up by accident. A callable Fox
row has `cursor: pointer`. An unresolved one does not.

Signature suggestion: `rowSheetActions(rowClass, houndMode)` where `rowClass` gains `fox: boolean` and
`foxCallable: boolean` from `classifyDecodeRow`. The Developer may shape it differently. The table is the contract.

## D4. The marking: label and tooltip first, colour second

- In the message cell, before the text, a small badge `<span class="fox-badge">Fox</span>`. It is text, so it is visible
  without colour (the brief: "not colour alone").
- The row's `title`:
  - callable: `DXpedition Fox (FT8 DXpedition mode). Double-click to call it; Hound mode switches on for this call and off
    again when it ends.` (On a touch pointer the phone sheet's title says `Fox` instead; a tooltip does not exist there.)
  - unresolved: `DXpedition Fox; its call has not been received in full yet.`
  - first call ours: `DXpedition Fox, signing off with you.`
- New row class `decode-fox` with a background from a new palette token `--color-row-fox-bg` (group "Decode rows", label "Fox
  row", default an amber that is distinct from the CQ green, partner red and responder teal, e.g. `rgba(210, 150, 30, 0.20)`)
  and `--color-row-fox-hover-bg`. A row that is both Fox and partner keeps the **partner** background (it is addressed to us,
  which matters more), and the badge still shows that it is a Fox. Put the `.decode-partner` rule after `.decode-fox` in
  `app.css`. Copy the `tr.decode-*:hover td` masking fix (`app.css:1274-1281`).
- 🎨 The new tokens go into `web/palette-tokens.json` **and into all four shipped palettes** in `web/palettes/` (the
  Captain's palettes ship with the app and must stay complete). Pick a value in each palette's own style. QA shows him the
  four in the after-screenshots.

## D5. The Hound switch row and the notice (FR-162)

- New config field `TxConfig.ShowHoundSwitch` (`tx.showHoundSwitch`, bool, default `false`). It is stored in the daemon config, not
  `localStorage`, so the phone and the desktop agree. Config POST is an overlay (HK-035), so the Settings page posts only
  that field's change through its usual path.
- Settings page, TX section: a checkbox "Show the Hound mode switch on the main page", with one line of help underneath:
  "Hound mode is for calling a DXpedition that uses FT8 DXpedition mode (Fox and Hounds). You do not need the switch for
  that: double-click a decode marked Fox." That line is the newcomer explanation the Captain asked for.
- Main page: `#hound-mode-row.hidden = !(houndActive || showHoundSwitch)`. While Hound mode is on, the row (its checkbox
  turns the mode off) and `#hound-notice` are shown **whatever the setting**. The notice text stays (FR-154). When the mode is
  click-started, the notice gets a second line: "It switches off when this call ends."
- The checkbox label gains a `title` that explains it the same way as the Settings help line.
- `#hound-refusal` stays visible after a refused click-start while Hound mode is off. Today it is cleared when Hound mode is
  not active (`main.js:418`), which would hide the very refusal FR-161 promises to show. Clear it on the next pick, on
  Abort, or after the next status change that is not a refusal. The Developer chooses which, and a test covers that the
  refusal is shown.

## D6. Phone layout

- Portrait and landscape: the badge must not wrap the message onto a second line on a 360 px wide portrait screen. Make it
  short ("Fox"), small, with no margin larger than the gap between the existing cells.
- The sheet for a Fox row: title `Fox`, detail = the message, buttons as in D3.
- The Hound row and the notice live in the TX panel. Wherever the phone layout puts the TX panel, the rule in D5 applies
  unchanged. No phone-only rule is needed.

## D7. Tests (the Captain's minimal-test rule of 2026-11-24: unit tests and review; no replay)

**JS (`node --test`):**
- `decodeRowClasses.test.js`, `isFoxRowTokens` / `classifyDecodeRow` returning `fox` and `foxCallable`:
  - marked, callable: `Q9ABC RR73; Q1OFZ <Q3FOX> -12`, `Q9ABC RR73; Q9XYZ <Q3FOX/P> +03`
  - marked, not callable: `Q9ABC RR73; Q1OFZ <...> -12`, `Q1OFZ RR73; Q9ABC <Q3FOX> -09` (first call ours), and the same
    with our call set to `Q1OFZ/P`
  - **not marked:** `TU; Q9XYZ Q1ABC R 579 MA`, `Q9XYZ Q1ABC 579 MA`, `Q9XYZ Q1ABC 559 0013`, `CQ Q3FOX AB12`,
    `Q1OFZ Q3FOX -12`, `Q1OFZ Q3FOX RR73`, `Q9ABC RR73 Q1OFZ <Q3FOX> -12` (no `;`), `Q9ABC RR73; Q1OFZ Q3FOX -12` (no
    brackets), `Q9ABC RR73; Q1OFZ -12` (4 tokens)
  - `isContestFormTokens` cases unchanged and still passing (the RTTY rows stay display-only for `responder`)
  - a Fox row naming `Q1OFZ` is both `fox` and `partner`
- `phoneLayout.test.js`: every cell of the D3 table.
- `houndMode.test.js`: the visibility rule `(houndActive, showHoundSwitch) → row shown, notice shown, extra line shown` for
  all combinations. Put it in a pure function so it can be tested.
- `settingsLogic` / `settingsPayload` test: `showHoundSwitch` is read and posted.

**C# (xUnit):**
- Router: a click-start that is accepted turns the mode on. It turns off again after each end reason: logged, no answer,
  reports exhausted, Abort, and the watchdog (one test for each, or a theory).
- Router: a click-start that is refused (offset 700 Hz) or needs confirmation leaves Hound mode off and the configured role
  active.
- Router/endpoint: a click-start that needs confirmation, then the confirmed retry (`confirm: true`, `houndPick: true`), turns
  Hound mode on (click-started) and starts the engagement.
- Router: **re-pick while click-started** (D2.5): Hound mode stays on across the abort and the new start.
- Router: a manual mode with `houndPick: true` stays on after the engagement ends. Ticking the checkbox during a
  click-started mode makes it manual.
- Endpoint: `houndPick` absent means today's behaviour, byte for byte (the existing engage-decode tests still pass
  unchanged).
- Config: `ShowHoundSwitch` defaults to `false` and round-trips.

## D8. Before/after screenshots (HK-005)

QA takes the **before** set from `main` before the Developer's branch exists, and the **after** set from the branch, both
against a test daemon with no radio and no audio device (never the station daemon). Fox rows need a decode feed: QA chooses
the way to inject one (a Playwright WebSocket stub, or the existing UI test harness). Set:

1. Desktop, Hound off, setting off: the TX panel (before: checkbox visible; after: no Hound row) and a decode list with a
   callable Fox row, an unresolved Fox row, a Fox row naming us, and an RTTY Roundup row (after: the first three marked, the
   RTTY row not).
2. Desktop, a click-started Hound mode: the notice with its extra line.
3. Desktop, a refused click-start (offset 700 Hz): the refusal is shown and the mode is off.
4. Settings page with the new option, and the main page with it ticked.
5. Portrait phone (360 x 740): the decode list from 1 and the Fox row's sheet.
6. The Fox row in each of the four shipped palettes (after only).
