# Design: Hound mode UI (FR-160 to FR-164, FR-166)

Read against `main` `ae73e226`, then rebased onto `70bc92fc` (v1.16, revision row 2.02; the callsign filter FR-165 landed
there). The `web/` line numbers are re-checked at `70bc92fc`, and every `src/` file cited is unchanged. FR-159 and FR-165 are
taken on `main`, and this change uses FR-160 to FR-164 and FR-166 (FR-165 is the callsign filter). The Developer takes revision row **2.03** and **VERSION 1.17**
(unless another sprint lands first). Rows are shown through `isRowVisible` (`main.js:515, 1237`), the callsign filter's
combination with the decode filter. The Fox badge and the "worked" tag do not change visibility. Synthetic calls only (NFR-021): our call `Q1OFZ`, the Fox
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

## D2. Hound mode switches itself off, and the daemon does it

**When it switches off** (ruling on QA's question 1, extended by the Captain on 2026-12-11: "off after a successful QSO with a
Fox, however Hound mode was started"):

| How the engagement ends | Started by a click (Fox row, Hound mode off) | Ticked by hand |
|---|---|---|
| **QSO complete** (FR-157: the Fox's `RR73` after our report), including the "already logged, no second record" case | **off** | **off** |
| No answer after 4 calls (FR-155) | off | stays on |
| Reports exhausted without `RR73` (FR-156) | off | stays on |
| Abort, watchdog, transmit interlock (FR-158) | off | stays on |
| Re-pick: a new engagement replaces the running one (item 5 below) | stays on | stays on |

A manual mode stays on after an engagement that failed, so he can pick the Fox again or another one at once. A click-started
mode goes off after any end, because the click asked for exactly one call.

**"Complete" means the Fox's `RR73` (FR-157's completion), not the operator saving the record.** With QSO confirmation on,
the review dialog can stay open for minutes, or he can discard it. The QSO has still happened on air: the Fox has logged it,
and calling again would waste a slot. The switch-off therefore happens at the same moment the engagement ends, before or
regardless of the dialog. The "already logged, no second record" branch (`QsoHoundService.cs:680-684`) is also a completion
and also switches off.

**Downsides checked:**
- *A Fox that sends `RR73` twice* (it repeats it when it does not hear us go quiet): by then the engagement has ended and Hound
  mode is off. With Hound mode off, a type 0.1 text is display-only (FR-150) and no service acts on it, so nothing is
  transmitted and nothing is logged a second time. Even if Hound mode were still on, FR-156's "Late report" rule applies:
  with no engagement, nothing is answered. A test covers it.
- *Two Foxes, or the same Fox on a second band, in one evening:* after each QSO he has to start Hound mode again. A
  double-click on the next Fox row does that in one step (FR-161), so the cost is small. I see no reason against it.
- *The configured role comes back after a manual Hound QSO:* it comes back disarmed (`SetHoundModeAsync(false)` saves
  `autoAnswer = false`, `QsoControllerRouter.cs:256-259`), so it cannot answer a CQ by itself. FR-154 is unchanged. FR-157's
  "the engagement ends and nothing is transmitted" stays true. FR-158 is unchanged.
- The router has to know **why** the engagement ended (complete or not). The Hound service records the end reason when it
  ends the engagement, and the router reads it under `_houndGate`. The Developer chooses how.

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
      operator and posts again with `confirm: true` (`main.js:1348-1353`). That second POST MUST carry `houndPick: true` as
      well. Without it, a confirmed click-start arrives as a plain pick with Hound mode off and gets a 422 (QA review of
      `7628a772`).
   b. if `Prepare` accepts, it switches Hound mode on exactly as `SetHoundModeAsync(true)` does (`QsoControllerRouter.cs:226-243`,
      including aborting the answerer and caller), marks the mode **click-started**, and starts the engagement.
3. With `houndPick: true` and Hound mode already **on**, the request is handled exactly like today's Hound pick (FR-155). The
   click-started mark is not changed: a manual mode stays manual, and a click-started mode stays click-started.
4. When an engagement ends and the table above says "off", the router switches Hound mode off exactly as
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

**Ruling: it stays while Hound mode is on by hand.** (A click-started mode is different, see the third column and D3a.) FR-155 lets the operator pick the Fox from its CQ or a standard message, and
those rows cannot be told apart from anyone else's (D1). Removing the action would remove the only way to pick a Fox that has
not yet sent a type 0.1 message. The daemon's later check (`TryIdentifyFox`, refusal shown) is the right place for it.

With Hound mode **off**, `rowSheetActions` gains a Fox-row case. Precedence: the Fox case wins over `partner`, because a
type 0.1 row that names us has no answerer meaning (with Hound off, engage-decode on it is a 422 today):

| Row | Hound off | Hound on, ticked by hand | Hound on, click-started (D3a, provisional) |
|---|---|---|---|
| Fox row, callable | `[Call this Fox]` (sends `houndPick: true`) | `[Call this Fox]` (as today) | `[Call this Fox]` |
| Fox row, unresolved `<...>` | `[]` (no sheet) | `[Call this Fox]` (as today; the daemon refuses with "fox-not-identified") | `[]` |
| Fox row, first call ours (the Fox's `RR73` to us) | `[]` (no sheet) | `[Call this Fox]` (as today: Hound mode on is a deliberate choice) | `[]` |
| any other row | unchanged | `[Call this Fox]` (as today) | the Hound-off actions (`Answer` where the row has one); it ends the Fox call (D3a) |

Desktop: the row's existing double-click engage handler (`main.js:1308`) sends `houndPick: true` for a callable Fox row
while Hound mode is off. A single click on a Fox row does nothing. Every action in the decode list that starts a
transmission is a double-click today, and a single-click transmit would be a new way to key up by accident. A callable Fox
row has `cursor: pointer`. An unresolved one does not.

Signature suggestion: `rowSheetActions(rowClass, houndMode)` where `rowClass` gains `fox: boolean` and
`foxCallable: boolean` from `classifyDecodeRow`, and `houndMode` becomes `'off' | 'manual' | 'clickStarted'`. The Developer may
shape it differently. The table is the contract.

## D3a. A double-click during a running Hound engagement (Captain, 2026-12-11)

The Captain raised this edge case: during a Fox QSO, the operator double-clicks another decode. **Today** (`main` `ae73e226`), any
pick the daemon accepts aborts the running engagement and starts a new one at once, in every phase
(`QsoControllerRouter.cs:278-293`). That is true even after the Fox has sent us its report, when its `RR73` may be one period
away. The Fox has very likely logged us by then, and we lose the QSO from our own log.

The Captain decided two rules (AskUserQuestion, 2026-12-11).

**Rule M1: after the Fox's report, ask before leaving.** It applies to ANY Hound mode. While an engagement is in its report
phase (`Engagement.InReportPhase`, `QsoHoundService.cs:81`: the Fox's report has been received):
- a pick that would end or replace the engagement, whether another Fox or an ordinary row under M2, and is not `confirmed`, gets
  `RequiresConfirmation` with the reason `Q3FOX has sent you its report and its RR73 may still come. Leave this QSO? It will not
  be in your log.` If the operator confirms, the retry (with `confirm: true`, and `houndPick` as before) proceeds. If he cancels,
  nothing changes and the engagement continues. If another confirmation reason applies as well (the engagement validator,
  FR-163 "worked"), one dialog shows all the reasons.
- a pick of **the same Fox** (same base call) is accepted and **changes nothing**: no restart, the report count is kept, nothing
  extra is transmitted. Re-sending is already automatic (FR-156).
- the check runs under `_houndGate` **before** any abort, as `Prepare` does today ("a refused pick leaves a running engagement
  alone").

While the engagement is still **calling** (no report yet), a pick of another Fox replaces it at once with no question, as
today. That is the normal way to give up on a Fox that does not answer. A pick of the same Fox while calling restarts the call
count, as today.

**Rule M2 (PROVISIONAL): an ordinary row during a click-started Fox call ends Hound mode.** The Captain: "go with option 1
for now, maybe I need first to see it to understand how it works." It applies only when the mode is click-started (D2). There,
a double-click or sheet action on a row that is **not** a type 0.1 text (the daemon decides with `TrySplitDxpedition`, the
same test as D1) means the operator has moved on:
1. M1 applies first. In the report phase he is asked, and a cancel changes nothing.
2. The router ends the engagement and switches Hound mode off exactly as in D2.4 (configured role, disarmed).
3. The request then goes down the normal engage-decode path for the configured role, exactly as if Hound mode had been off
   (abort-and-re-engage, its own refusals and its own 422 for a row that is not actionable).
A Hound mode ticked by hand keeps today's rule: every row is a Fox pick (FR-155), because that is how a Fox is picked from its
CQ. The page needs no new field for M2: with `houndPick` absent and a click-started mode, the router applies M2. With
`houndPick` absent and a manual mode, today's behaviour stays byte for byte.

The click-started notice line (D5) becomes: "It switches off when this call ends. Double-clicking any other decode
ends it."

🔴 **Provisional means:** QA shows him M2 working in the after-browser look (D8 item 9) and records his verdict in the review
record **before the merge go is asked**. If he rejects it, the fallback is "pick it as a Fox" (the manual rule for click-started
mode too). That drops step 2-3 and the third column of the D3 table, and nothing else in this change depends on M2.

## D3b. The Hound's first call is a whole transmission (FR-166; Captain's question via QA, 2026-12-11)

**Evidence** (his first live engagement, as QA reported it from the daemon log, aggregates only; the stamps are log stamps, not
the time this was written): the first call keyed 5.0 s into our slot (log 22:47:50Z, slot start 22:47:45Z). Calls 2 to 4 were
on the slot grid. There was no answer.

**What happened, and why.** `QsoHoundService.Start` (`QsoHoundService.cs:304-330`) fires the first call at once when the
current slot is ours (`PostWakeUp(slot)`, `:326`). The shared late-start rule (#259, `Ft8TimeHelper.AlignLateStart`) then keys
any start before 11.25 s. It does this the way WSJT-X does: it **skips the start of the clip**, so every remaining symbol is at
its proper time. At 5.0 s that skip is 4.5 s, which is 28 of the 79 symbols: the first Costas array and 21 of the first 29
data symbols, about 63 of the 174 code bits. The Fox's decoder then has 2 of the 3 sync blocks and roughly a third of the
codeword erased. Whether a Fox decodes that is **not measured** anywhere in this project. I would expect it only for a strong
signal, and I state that as a guess, not a figure. A start of up to **2.36 s** (slot 15 s minus the 12.64 s clip) is a
**whole** clip with nothing skipped and DT at most about +1.9 s, inside WSJT-X's ±2.48 s sync search (#259 design).

**Answers to QA:**
1. *Is the late first call intended?* No. FR-155 is silent on the start, and the behaviour came from sharing the transmit
   path. For a Hound it is a poor trade. Calls are capped at 4 (`MaxCalls`, `:35`), so a partial first call can use up a
   quarter of the attempts on a transmission the Fox probably cannot decode. **Ruling: the Hound's first call is keyed only
   as a whole clip.** If the current slot is ours and the start would be more than 2.36 s into it (the whole-clip threshold
   `AlignLateStart` already uses, not a new number), the first call waits for the next own slot, 30 s later at most. Use
   the same threshold arithmetic as `AlignLateStart` (integer ticks; "whole" exactly when that function would return
   `SkipSamples == 0`), not a second constant. Calls 2 to 4 and the reports are already on the grid. The 11.25 s rule stays as
   it is for everything else.
2. *Do the answerer and the caller already avoid this?* Only on the automatic path, where a decode arrives after its slot
   ends and the reply goes out in the next slot. A **manual** double-click on a CQ keys late in the current window on purpose
   (#259: `ArmPendingTarget`, `QsoAnswererService.cs:522`; the "late start ... skipping" log line at `:1920`). That is WSJT-X
   behaviour, and a normal QSO has no 4-call budget. So the case is not new, but it costs more for the Hound. **The answerer
   and the caller are NOT changed here.** Whether a manual answer should also wait for a whole slot is a separate question for
   the Captain, if he wants it.
3. *Where:* **in this sprint.** It is a few lines in `Start`, a file the sprint already changes (D2, D3a), and it applies to
   every Hound start: manual, click-started, and a re-pick. **#356's bench test should pin it:** every Hound transmission in
   the scripted engagement is keyed whole (no late-start skip in the log), and the first call of a pick made 5 s into our slot
   goes out at the start of the next own slot.

A re-pick (D3a) that replaces a calling engagement follows the same rule. An M1 "same Fox" pick changes nothing, so it never
moves a call.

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
  `app.css`. Copy the `tr.decode-*:hover td` masking fix (`app.css:1300-1307`).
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
  turns the mode off) and `#hound-notice` are shown **whatever the setting**. The notice text stays (FR-154). It gets a
  second line that depends on how the mode was started (D2 table), so that it is never wrong:
  - click-started: "It switches off when this call ends. Double-clicking any other decode ends it." (the second sentence is
    there only while M2 stands, D3a)
  - ticked by hand: "It switches off by itself after a completed QSO with a Fox."
- The checkbox label gains a `title` that explains it the same way as the Settings help line.
- `#hound-refusal` stays visible after a refused click-start while Hound mode is off. Today it is cleared when Hound mode is
  not active (`main.js:422`), which would hide the very refusal FR-161 promises to show. Clear it on the next pick, on
  Abort, or after the next status change that is not a refusal. The Developer chooses which, and a test covers that the
  refusal is shown.

## D5a. "Worked on this band" tag on Fox rows, and a question before calling such a Fox again (FR-163)

**Why** (Captain, 2026-12-11, through QA): a Fox counts one QSO per band, so calling a Fox that is already in the log on this
band wastes its slots, and a newcomer in a pile-up will do it. Today the only guard is `RecentQsoRegister` (used at
`QsoHoundService.cs:680`). It only remembers the last ~10 minutes, it is lost at a restart, and it acts after the QSO (no
second record), not before the call.

**Source: the existing worked-before index. It needs no new endpoint or reader.** `IWorkedBeforeIndex`
(`src/OpenWSFZ.Abstractions/IWorkedBeforeIndex.cs`, implementation `WorkedBeforeIndex.cs`):
- is loaded from the whole `ADIF.log` at daemon start, and updated by `AdifLogWriter` on each successful write
  (`AdifLogWriter.cs:93`), so it survives restarts and sees a QSO the moment it is saved;
- is already resolved for every decode and sent to the page as `DecodeResult.WorkedBefore.Contact`
  (`never` / `differentBand` / `thisBand`). This is the same value the existing "Ctc" column shows (`main.js:1211-1212`);
- for a type 0.1 text it is resolved for **the Fox**, not the first call: `Ft8Decoder.ExtractPrimaryCallsignToken` takes the
  bracketed fourth token, so `<Q3FOX>` resolves `Q3FOX`, and `<...>` resolves nothing (`Ft8Decoder.cs:1885-1886`).

So the page already has the answer on each Fox row as `r.workedBefore?.contact === 'thisBand'`.

**What "worked" means:** what the index's Contact dimension already means. That is the same station by
`WorkedBeforeIndex.MatchesCallsign` (exact, or a `/`-portable variant in either direction, so `Q3FOX` matches `Q3FOX/P`),
**on the current band**. The current band is the live-CAT-aware dial frequency the decoder already uses. It covers the whole
`ADIF.log` history, with no date limit. Reasons: a "since date" setting would be a new setting with no request behind it, and
a DXpedition call that was logged in an earlier year is rare. That case gets a question, not a block (below), so a stale
match costs one click. When the current band cannot be resolved, the index answers `differentBand` at most (by its own
design), so no tag is shown and no question is asked. This fails open, which is acceptable for an advisory. Mode is not
compared: the app is FT8-only today. When the multi-mode plan (`docs/multi-mode/PLAN.md`) adds FT4, this must become band
**and mode**. That is noted in the user documentation and in the plan's open points.

**The tag:** on a Fox row with `contact === 'thisBand'`, a second badge after "Fox": `<span class="fox-worked-badge">worked</span>`.
Like the "Fox" badge it is text, not colour alone. Tooltip: `Already in your log on this band. A Fox counts one QSO per band;
calling it again takes a slot from another Hound.` It is added to the D4 tooltip. No tag on an unresolved row (no call), and
none on non-Fox rows (they already have the Ctc column). The Fox predicate (D1) is unchanged: the tag only adds to it.

**A double-click on a tagged row: allowed, but only after a question, and the DAEMON asks.** `QsoHoundService.Prepare` gets
`IWorkedBeforeIndex` injected, next to `_engagementValidator`. When the Fox's base call resolves `ThisBand` on the current
band and `confirmed` is false, Prepare answers `RequiresConfirmation` with the reason `Q3FOX is already in your log on this
band. A Fox counts one QSO per band. Call it again?`. The page shows that reason in the existing confirm dialog
(`main.js:1337-1356`), and the retry carries `confirm: true` **and** `houndPick: true` (D2.2). The daemon asks, not the page,
because then the same question also covers a manual Hound pick from the Fox's CQ or a standard message (rows the page cannot
tag) and the phone. If the engagement validator also wants a confirmation, one dialog with both reasons is enough, and
`confirmed: true` covers both.
- The band name Prepare compares must be produced by **the same function** as the band names in the index
  (`AdifLogWriter.DeriveBand`, the one used at `AdifLogWriter.cs:93`; `RecentQsoRegister.BandOf` wraps an injected one), not a
  second band table. The Developer checks this, and
  a test pins it (a 14.074 MHz dial frequency gives the band that a logged 20 m QSO is registered under).
- This is in addition to the existing `RecentQsoRegister` guard, which stays as it is.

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
- `houndMode.test.js`: the visibility rule `(houndActive, showHoundSwitch, clickStarted) → row shown, notice shown, which
  second line` for all combinations. Put it in a pure function so it can be tested.
- Worked tag (D5a): shown on a callable Fox row with `workedBefore.contact` `thisBand`. NOT shown for `differentBand`,
  `never`, a missing `workedBefore`, an unresolved Fox row, or a non-Fox row that is `thisBand`.
- `settingsLogic` / `settingsPayload` test: `showHoundSwitch` is read and posted.

**C# (xUnit):**
- Router: a click-start that is accepted turns the mode on. It turns off again after each end reason: logged, no answer,
  reports exhausted, Abort, and the watchdog (one test for each, or a theory).
- Router: a click-start that is refused (offset 700 Hz) or needs confirmation leaves Hound mode off and the configured role
  active.
- Router/endpoint: a click-start that needs confirmation, then the confirmed retry (`confirm: true`, `houndPick: true`), turns
  Hound mode on (click-started) and starts the engagement.
- Router: **re-pick while click-started** (D2.5): Hound mode stays on across the abort and the new start.
- Router, **the D2 table, one test per cell**: click-started → off after complete / no answer / reports exhausted / Abort /
  watchdog. Manual → **off after complete**, including the "already logged, no second record" completion and a completion
  with QSO confirmation on, where the mode is off before the review is saved or discarded. Manual → stays on after no
  answer / reports exhausted / Abort / watchdog. Re-pick → stays on in both. Ticking the checkbox during a click-started
  mode makes it manual.
- A second `RR73` from the Fox after a completed QSO: nothing transmitted, nothing logged, Hound mode still off.
- **D3a M1** (both modes): report phase + another Fox → `RequiresConfirmation` and the engagement is untouched. Confirmed →
  replaced. Cancelled (no retry) → the engagement continues, and a later `RR73` still logs the QSO. Report phase + the same Fox →
  accepted, no restart, `ReportsSent` unchanged, nothing extra keyed. Calling phase + another Fox → replaced with no question
  (today). One dialog when M1 and FR-163 both apply.
- **D3a M2** (provisional): click-started + `CQ Q9XYZ AB12` while calling → Hound mode off, the configured role answers the CQ.
  Click-started + that CQ in the report phase → the M1 question first; cancel → nothing changes. Manual + that CQ → a Hound pick
  of `Q9XYZ` (today).
- Prepare + worked-before (D5a): `ThisBand` and not confirmed → `RequiresConfirmation` with the reason. Confirmed → accepted.
  `DifferentBand`, `Never`, or no index → accepted with no question. The same question for a manual pick from a `CQ Q3FOX
  AB12` row. The band pin: a 14.074 MHz dial gives the band a logged 20 m QSO is registered under.
- **D3b first call:** a pick made in our own slot at 1.0 s → the first call is keyed now, as a whole clip. A pick made at
  2.36 s (the exact threshold, integer ticks) → keyed now, whole. A pick made just after the threshold, or at 5.0 s → nothing
  keyed now; the first call goes out at the start of the next own slot, and `CallsSent` counts 4 whole calls in all. A pick
  made in the Fox's slot → the first call at the start of the next slot (as today).
- **NFR-021:** every fixture, including any test `ADIF.log` content, uses `Q`-prefix calls only.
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
7. A Fox row with the "worked" tag, and the confirm dialog after double-clicking it (after only).
8. A manually ticked Hound mode: the notice with its manual second line (after only).
9. **For the Captain's verdict on D3a M2 (a browser look, not only stills):** a click-started Fox call in its report phase,
   then a double-click on an ordinary CQ row (the M1 dialog), then confirming (Hound mode off and the CQ answered normally).
   Then the same sequence in a manually ticked mode (the CQ station is picked as the Fox). He decides whether M2 stays.

🔒 **NFR-021 for screenshots:** the test daemon uses a **synthetic `ADIF.log` in the scratch folder** with `Q`-prefix calls
only (so the "worked" tag has something to match). It is **never the Captain's `ADIF.log`**, which holds real calls that the
Ctc/DXCC columns, the log page or a dialog could show in a screenshot. Every injected decode uses `Q`-prefix calls only.
Before a screenshot goes anywhere near git, scan it, including dialog text and the Ctc column.
