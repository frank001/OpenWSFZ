# Architect to QA: the next sprint. Restart links that are live only when a restart is due (#340), the engagement validator and the CQ caller (#230), two flaky tests (#337, #338), a non-absolute `leaderUrl` (#195), and a colour-palette editor for the whole web UI, kept in its own palette files (#308)

**Stamped:** 2026-12-05 19:51Z (`date -u` 19:51:58Z, when drafting began). **To: QA.** QA writes the OpenSpec change(s),
`tasks.md` and the Developer handoff (HK-015, HK-000); the Developer implements in a separate session (HK-011); QA does
the HK-039 review and the push. Branch `arch/sprint-validator-palette`, off `origin/main` `0497775f` (v1.9; local,
docs only). It already carries `7af12c0c` (the decoder-plan table fix), which rides in this PR as agreed. **ONE
combined PR** (sprint rule, 2026-11-26).

**The Captain, 2026-12-05:**
- ~19:46Z, to QA: *"option 1 with #195 included and option 3 together"* = #340, #230, #337, #338, #195 and #308.
- To the Architect, on #308's storage: *"option 1 but only referring to a separate pallette config file that can be
  edited, renamed, deleted, etc. no need to contaminate the config file itself."* So palettes live on the daemon side,
  in their own files; `config.json` gets nothing.
- §7 lists the Architect's calls on #308's other open questions, open to his veto.

🔴 **NFR-021:** examples and tests use `Q`-prefix calls only. 🔴 **NFR-019:** no radio maker or model names.
🔴 **Minimal-test rule (Captain, 2026-11-24):** unit tests plus QA's review. **No replay.** #308's before/after screenshot
comparison (QA's note) is the one mechanical check beyond unit tests, because ~60 colour literals move.

## 0. Evidence this rests on (code on `origin/main` `0497775f`)

- **#340.** `web/settings.html:310` has an always-live link "Settings → Advanced → Restart Daemon" in the PTT hint.
  `:317` shows a notice link "Restart Daemon" that only jumps to the button. Both are wired at `settings.js:1307-1308`
  to `goToRestartDaemonAction`. The sprint just merged added `pttMethodRunning` to the status, so "a restart is due"
  can now be known.
  - **The same defect, found here:** the remote-access warning `settings.html:755-759` is shown whenever the checkbox
    is ticked (`settings.js:1388-1391`, `display = enabled ? '' : 'none'`), not only when a restart is due.
- **#230.**
  - `EngagementTargetValidator.cs:33` takes the base call with `StripPortableSuffix` (the left half), so `QA4/Q1ABC` is
    judged as `QA4` and refused.
  - `:36` allows any token that matches no prefix, `123` included.
  - The filter's own rule already takes the half that parses: `Ft8Decoder.IsParsedCallsign` (`Ft8Decoder.cs:1552`,
    #226: the right half of a single-slash token).
  - `Ft8Decoder.ExtractPrimaryCallsignToken` (`:1720`) takes token 1 of a 3-token CQ, so `CQ POTA Q1ABC` gives `POTA`.
    `QsoAnswererService.TryParseCq` (`:2198`) already has the right modifier rule, but calls `IsParsedCallsign` with no
    grammar store.
  - The web twin `extractCqCallsign` (`main.js:458-463`) has the same 3-token error.
  - `IsCqModifier`, `IsParsedCallsign` and `IsAcknowledgedGrid` are `public` (`Ft8Decoder.cs:1409/1552/1428`);
    `AssemblyAttributes.cs` grants `InternalsVisibleTo` to the tests and tools, not to the daemon.
- **#195.**
  - `ExternalReportingService.cs:841-842` builds the relay URI by concatenation and posts it.
  - `:855` catches only `HttpRequestException or OperationCanceledException`, so the `InvalidOperationException` from
    a non-absolute URI escapes the fallback.
  - `:305` (`StopAsync`) rethrows it at shutdown.
  - `WebApp.cs:667-676` checks only that `leaderUrl` is non-empty.
- **#337.** `QsoCallerServiceTests.TryEngageExternalResponder_FilteredOutResponder_DefaultEngagesAnyway`
  (~`QsoCallerServiceTests.cs:2660-2702`) waits for `WaitRr73` with a 5 s wall-clock `Poll.WaitForEqualAsync`; seen
  twice (local Windows, CI Windows). Cause not investigated.
- **#338.** `QueuedReplyTests.cs:139`: after `rig.DisposeAsync()` one timer is still armed (due at the next slot); seen
  once (WSL). Cause not investigated. It may be a product race (a timer armed after stop), not only a test race.
- **#308.**
  - `web/css/app.css` `:root` holds the tokens (19 colour tokens plus `--radius` and `--font-mono`).
  - The file has 66 colour literals (37 distinct), the token definitions included.
  - `web/js/spectrum.js` has 6 canvas colours.
  - The waterfall map is `colormap()` in `web/js/waterfallHistory.js`: 5 stops at 0/64/128/192/255.
  - `web/login.html` has its own inline style.
  - Settings opens in an iframe over the main page (`index.html:270-272`, FR-087).
  - Pages: `index`, `settings`, `logs`, `radio`, `login`.

## 1. Requirements (for the Developer, via QA)

New FR numbers after FR-140 (QA confirms on `main`). `VERSION` 1.9 → 1.10 (user-facing). REQUIREMENTS history row 1.96.

### Part A: restart links (#340)

- **A1.** The PTT hint (`settings.html:310`) becomes plain text: "…requires Save, then a daemon restart
  (Advanced tab)…". No link.
- **A2.** The orange notice (shown only when the saved method differs from `pttMethodRunning`) keeps its link,
  renamed **"Go to Restart Daemon"**. It still only scrolls to and focuses the button; it restarts nothing.
- **A3.** Remote access follows the same rule. `GET /api/v1/status` gains `remoteAccessRunning` (enabled as read at
  startup, plus the bound address it is listening on). The warning is shown only when the form or the saved value
  differs from the running one. Its link is renamed "Go to Restart Daemon".

### Part B: the engagement validator and the CQ caller (#230)

- **B1. One base-call rule.** A new `Ft8Decoder.BaseCallsign(token, grammarStore)`:
  - no `/`: the token itself;
  - one `/`: the left half if it parses as a callsign, otherwise the right half if it parses (#226), otherwise the left
    half (today's result);
  - two or more `/`: the left half (today's result).

  The validator, `ExtractPrimaryCallsignToken` and the base-call step in `IsParsedCallsign` all use it. There is no
  second copy. `CallsignTokenHelpers.StripPortableSuffix` stays for its other callers (`WorkedBeforeIndex` has its own
  copy; leave it).
- **B2. A token with no letter is never a callsign.** `Validate` refuses a token with no A–Z letter ("'123' has no
  letter"). This check runs **before** the seed-data shortcut: it needs no region data and is always true.
- **B3. CQ caller.** `ExtractPrimaryCallsignToken` uses `TryParseCq`'s rule: modifier (`IsCqModifier`) followed by a
  token that parses gives token 2; otherwise token 1. Then B1. `extractCqCallsign` in `main.js` mirrors it with no
  parser:
  - 3 tokens: token 2 when token 1 matches `^([A-Z]{1,4}|[0-9]{3})$` and token 2 is not a 4-character grid
    (`^[A-R]{2}[0-9]{2}$`), otherwise token 1;
  - 4 or more tokens: token 2, as today.
- **B4. Visibility and the grammar store (issue §4).** The three helpers become `internal` with
  `[assembly: InternalsVisibleTo("OpenWSFZ.Daemon")]`. If another assembly calls them, keep them public and say why.
  `TryParseCq` gets the grammar store injected, as `IsPlausibleMessage` does.

### Part C: the two flaky tests (#337, #338)

- **C1.** For each: read the test and the code it drives, and **name the race** with FILE:LINE in the commit message
  and in a comment on the issue.
- **C2.** Fix the race at its cause:
  - a test that waits on wall-clock time for something a fake clock or an event can signal is changed to wait on that
    signal;
  - **a product race is fixed in the product.** For example, for #338: no queued-reply timer may be armed after the
    service has stopped; `StopAsync`/`DisposeAsync` cancel and clear under the same lock that arms it.
  - Widening a timeout is not a fix, unless the reading shows the work really needs longer.
- **C3.** No repeat-run loop is required. If the reading cannot name the race, say so on the issue, leave the test as
  it is, and the flake label stays (the flake-tally rule).

### Part D: a non-absolute `leaderUrl` (#195)

- **D1.** `POST /api/v1/config`: a follower's `leaderUrl` must be an absolute `http`/`https` URI. Otherwise 400 with
  "leaderUrl must be an absolute http(s) address, for example http://192.0.2.10:8080". `192.0.2.x` is a documentation
  range; use it in tests and text.
- **D2.** At load and before each relay: a non-absolute value is treated as not configured. Log one Warning per
  distinct bad value and take the existing "leaderUrl is not configured" path (degrade, send direct).
- **D3.** The relay's catch (`:855`) covers any exception from the send, `OperationCanceledException` at shutdown
  excepted, and takes the fallback with the reason logged. `StopAsync` no longer rethrows a faulted loop.

### Part E: the colour-palette editor (#308)

**E1. Where palettes live: in their own files (Captain).**
- A folder `palettes/` next to `config.json` (the directory `ConfigPathResolver` resolves). One file per palette,
  `<name>.json`, plus `palettes/active.json` holding `{ "name": "<palette>" }`. `config.json` gets nothing.
- An operator may edit, copy, rename or delete these files by hand. The daemon reads the folder on each palette
  request (no cache that can go stale), so hand edits show on the next page load.
- **File shape:** `{ "name": "...", "tokens": { "--color-bg": "#0d1117", ... }, "waterfall": ["#000000", ...5 stops] }`.
  A missing token or stop means "built-in value". Unknown tokens are ignored.
- **Values accepted:** `#rgb`, `#rrggbb`, `#rrggbbaa` and `rgba(r, g, b, a)`. Anything else is ignored with one
  Warning naming the file and the token (never its value).
- **A file that does not parse** is listed as invalid, is not applied (built-in values), and logs one Warning. It is
  never rewritten by the daemon.

**E2. The built-in default.**
- Today's colours, compiled into the web assets as today. It is listed as **"Default"** and can be edited.
- Edits to Default are saved to `palettes/Default.json` holding only the changed entries.
- **"Reset to built-in"** deletes that file.
- Default cannot be renamed or deleted.
- **With no palette files at all, every page renders pixel-identical to `0497775f`.**
- No `active.json`, or an active name with no file, means Default.

**E3. How a palette reaches the pages.**
- `GET /api/v1/palette/active.css` returns `:root { … }` with only the active palette's entries, plus
  `--wf-stop-0` … `--wf-stop-4` if set. With Default unedited it returns an empty body.
- Each page except `login.html` loads it after `app.css` through a small loader script in `<head>`.
- **The loader skips it when the page address carries `?palette=default`.** That is the blind way back if a palette
  makes a page unreadable; Settings shows this tip under Reset.
- `login.html` keeps its built-in colours (it is shown before sign-in). Say so in the editor's help line.
- The endpoint uses the same authentication as the rest of `/api/v1`.

**E4. API** (JSON; all under the existing authentication):

| method and path | does |
|---|---|
| `GET /api/v1/palettes` | names, which one is active, which are invalid, and the built-in token list with default values and groups |
| `GET /api/v1/palettes/{name}` | one palette's entries |
| `PUT /api/v1/palettes/{name}` | create or replace (a new name creates a file) |
| `POST /api/v1/palettes/{name}/copy` `{ "newName" }` | copy, including Default's effective values |
| `POST /api/v1/palettes/{name}/rename` `{ "newName" }` | rename the file; `active.json` follows if it was the active one |
| `DELETE /api/v1/palettes/{name}` | delete (not Default); deleting the active palette makes Default active |
| `PUT /api/v1/palettes/active` `{ "name" }` | choose the active palette |
| `POST /api/v1/palettes/Default/reset` | delete `Default.json` |

- **Names:** 1-40 characters of `A-Z a-z 0-9 space _ -`, compared case-insensitively. `active` is reserved, and
  `Default` is reserved for the built-in.
- **Filename safety:** the file name is built from the validated name only; no path from the request ever reaches the
  file system.
- **Writes:** to a temporary file in the same folder, then renamed into place.
- **Errors:** 409 on a name clash, 400 on a bad name or value, 404 on an unknown palette.

**E5. The token clean-up (before the editor, same PR).**
- Every colour literal in `app.css` outside `:root` becomes a `var(--…)` token. Each new token's default value is
  **exactly** the literal it replaces.
- Tokens are named by **role, not by value** (two places with the same colour but different roles get two tokens, so
  they can be edited apart).
- `spectrum.js` reads its 6 colours from the computed tokens.
- `waterfallHistory.js` builds its 256-entry LUT from `--wf-stop-0..4`, falling back to today's 5 stops. The LUT built
  from the default stops is **identical, entry for entry**, to today's. The LUT is rebuilt when the palette changes.
- Every token gets a group (for example Base, Status, Transmit, Decode rows, Waterfall and spectrum, Sheets and bars)
  and a short label, which `GET /api/v1/palettes` returns.

**E6. The editor: a new Settings tab "Colours"** (Architect's call, §7).
- Contents:
  - palette selector (the active one);
  - Copy / Rename / Delete (not on Default);
  - Reset to built-in (only on Default);
  - one row per token, by group: a colour picker, plus a text field for the alpha forms (`#rrggbbaa`, `rgba()`).
- **Live preview:** changes apply at once, as CSS custom properties, to the Settings page and to the main page behind
  it (the parent of the Settings iframe), and the waterfall LUT is rebuilt.
  - **Save** writes the palette (`PUT`).
  - Closing Settings or switching palette without saving reverts the preview. The existing dirty-guard (FR-040/041)
    covers the tab.
- **Contrast warning** (Architect's call): for the pairs text/background, text/surface, muted/background and
  accent/background, a WCAG contrast ratio below 4.5 shows a warning next to the pair, without blocking Save.

## 2. Tests (unit only; the Developer writes them; `Q`-calls only; documentation-range IPs)

| id | arrange | assert |
|---|---|---|
| T1 restart links | method saved = running; saved ≠ running; remote access saved = running; ≠ running | no link in the hint; notice shown with "Go to Restart Daemon" only when ≠; same for remote access |
| T2 base call | `Q1ABC/P`, `QA4/Q1ABC`, `Q1ABC/QA4`, `XX/YY`, `A/B/C` | `Q1ABC`, `Q1ABC`, `Q1ABC`, `XX`, `A` |
| T3 validator | `123`, `0/1`; `QA4/Q1ABC` with real region data; the seed-data case with `123` | refused (no letter); allowed; refused even on seed data; existing real-prefix cases unchanged |
| T4 CQ caller (C#) | `CQ POTA Q1ABC`, `CQ 123 Q1ABC`, `CQ Q1ABC FN42`, `CQ DX Q1ABC`, `CQ POTA Q1ABC FN42`, `CQ QA4/Q1ABC` | `Q1ABC` in all six |
| T5 CQ caller (JS) | the same six messages | the same callsign tokens, before B1's base step (JS has none) |
| T6 TryParseCq store | a grammar store that refuses `Q1ABC` | the modifier branch is not taken |
| T7 flakes | the fixed test(s) | deterministic: no wall-clock wait for a fake-clock event; for #338, no timer armed after stop |
| T8 leaderUrl POST | follower with `192.0.2.10:8080`, `-nd`, `http://192.0.2.10:8080` | 400, 400, 200 |
| T9 leaderUrl relay | follower loaded with a bad value; a send that throws `InvalidOperationException` | keeps running, direct send, one Warning; `StopAsync` completes without throwing |
| T10 palette store | create, copy, rename (active follows), delete (active → Default), reset Default; names `..\x`, `active`, `default`, 41 characters; a clash | files as expected; 400/409 as specified; nothing written outside `palettes/` |
| T11 palette read | invalid JSON file; a bad value; a hand-edited file between two requests; no folder at all | listed invalid, not applied, one Warning; that token ignored; the edit shows; Default, empty CSS |
| T12 CSS endpoint | Default unedited; Default with one token; another active palette | empty body; one declaration; its declarations |
| T13 LUT | default stops | LUT equal entry for entry to today's `colormap()` |
| T14 contrast (JS) | known pairs (#000/#fff, #777/#888) | 21.0 and below 4.5, warned |
| T15 no stray literals | `app.css` outside `:root`; `spectrum.js` | no colour literal left |
| T16 regression | the existing web, settings payload, validator, decoder-filter, external-reporting and QSO suites | green |

**The one check beyond unit tests (QA, mechanical):** Playwright screenshots of every page and every Settings tab, at
the 1280 px layout and #309's mobile layout, on `0497775f` and on the PR head with no palette files. **Pass = pixel-
identical** (difference 0). Any difference is listed and must be explained before merge. HK-005 ordering: "before"
shots are taken first, from a clean checkout of `0497775f`.

## 3. QA steps

- **(k) review:** grep every FILE:LINE in §0 on `0497775f`. Confirm the remote-access warning behaves as §0 says. Check
  that `palettes/` beside the config directory is writable in the background-worker setup (where `config.json` is
  written today).
- **P1:** the OpenSpec change(s) (QA's choice: one for the palette, one for the small fixes is fine), `tasks.md`, the
  handoff (no local ASan/UBSan/fuzz). The order inside the PR: E5's token clean-up and the screenshot check before
  the editor.
- **P2:** HK-039 review, NFR-021 and NFR-019 greps of the diff, the unfiltered suite, `pre_merge_check.py` in a NEW
  worktree. One combined PR, carrying `7af12c0c` and the `sol` sweep report folder.

## 4. What stays as it is

- `config.json`'s schema, the config overlay and every existing setting.
- The validator's seed-data shortcut, apart from B2. The filter's own plausibility rules. `TryParseCq`'s result for
  every message it parses today.
- The external-reporting protocol and its leader/follower roles.
- The waterfall time and frequency axes (#306), fonts and layout.
- The decoder: no `native/` change, no shim bump, no new era.

## 5. Limits, stated in the report

- **The login page does not follow the palette** (it is shown before sign-in).
- **Hand-edited palette files are trusted as far as E1's value check goes.** A palette that is valid but unreadable is
  answered by the contrast warning and `?palette=default`, not prevented.
- **The flake fixes are readings.** A flake whose race could not be named stays open.
- **The contrast pairs are a short fixed list**; other combinations are not checked.

## 6. No live check

Everything here can be shown by unit tests and the screenshot comparison. If he wants to try the editor on his station
after the merge, that is his use of the product, not a gate.

## 7. Decisions

- **Scope, one sprint, one PR:** the Captain, ~19:46Z (via QA).
- **#308 storage:** the Captain, to the Architect: separate palette files that can be edited, renamed and deleted;
  nothing in `config.json` (E1).
- **The Architect's calls, open to his veto** (put to him as options; he answered the first only):
  - **"Edit the default" = editable, with "Reset to built-in"** (E2). Only the changes are stored, so with no edits the
    pages are pixel-identical to today. The alternative, a read-only built-in that you must copy first, is safer but is
    not what he asked for.
  - **The editor is a Settings tab** (E6). It reuses Settings' save and dirty-guard, and the preview shows live on the
    main page behind the Settings window. The alternative is a separate page: more room, more to build.
  - **A contrast warning plus `?palette=default`** (E3, E6). The alternatives were the blind reset only, or no
    protection (fix by hand in the palette file).
  - **The active palette is recorded in `palettes/active.json`**, not in `config.json`, so the config file is
    untouched.
  - **The waterfall map has 5 fixed stops with editable colours**, in the same palette, in this same change.
  - The token clean-up, with tokens named by role, goes in the same PR, gated by the pixel-identical screenshot check.
  - The link-free PTT hint; `remoteAccessRunning`; the letterless rule ahead of the seed shortcut; flakes fixed at
    their cause or left open.

## 8. Predictions (blind; scored at the rulings)

| # | prediction | P | class |
|---|---|---:|:---:|
| VP1 | QA's (k) finds every §0 FILE:LINE holds on `0497775f` | 0.80 | C |
| VP2 | The screenshot comparison is pixel-identical on the first build with the token clean-up | 0.50 | C |
| VP3 | At least one of #337 / #338 turns out to be a product race, not a test-only race | 0.55 | H |

## 9. QA's (k) review: accepted, three additions accepted by the Architect

VP1 HIT: the §0 refs hold on `0497775f` (66 literals, 37 distinct, 21 root tokens, 6 spectrum colours). The
remote-access warning behaves as §0 says. `palettes/` resolves to the config directory in every launch mode and is
writable.

- **K1 (replaces A3's `remoteAccessRunning`).** The passphrase is also read only at startup (`Program.cs:521`). So
  the daemon computes `status.remoteAccessRestartDue`, true when the saved `enabled` or passphrase differs from the
  startup values. The comparison happens server-side, and no address or passphrase is exposed. The page shows the
  warning when that is true, or when the form differs from its loaded values.
- **K2 (E3).** A browser that is not on the same machine needs `X-Api-Key` (or `?key=`, which would put the
  passphrase in a URL). So the loader **fetches** the CSS with the header (`api.js` `getApiKey`) and injects a
  `<style>`. A 401 or a failed fetch applies nothing and does not redirect.
  - The loader also honours the parent window's `?palette=default` (same origin), because `main.js:2614` builds the
    Settings iframe address from the link and would drop it there.
  - Limit added to §5: the page may show the built-in colours for a moment before the fetched palette applies.
- **K3 (E4 names).** Windows device names are reserved, case-insensitively, with a 400: `CON`, `PRN`, `AUX`, `NUL`,
  `COM1`-`COM9` and `LPT1`-`LPT9`. Names are trimmed, so leading and trailing spaces do not make a new name. T10 gains
  `NUL`, `com1` and `" Night "` against an existing "Night".

## 10. Amendment: the default waterfall map becomes green (Captain, 2026-12-05, via QA)

**The Captain:** *"I really dislike the blue color of the waterfall right now. I want the default move to green
instead."* Shown three green ramps, he chose *"I like 3 (B) the best"*. Only the waterfall map changes; every other
colour stays as it is.

| stop | 0 | 64 | 128 | 192 | 255 |
|---|---|---|---|---|---|
| today | black | blue | cyan | yellow | white |
| new built-in default | `#000000` | `#00461e` | `#009646` | `#50e650` | `#e6ffe6` |

**Amendment (QA's proposal, accepted):**
- **A10.1 Two commits, in this order.**
  1. The token clean-up (E5) stays exactly identical to today: the pixel-identical screenshot check and T13 (LUT equal
     to today's `colormap()`) are run against **its parent**.
  2. The default stops then change in **a separate commit on top**, touching only the 5 built-in stop values.
- **A10.2 What E2 and E5 now promise.** At the PR head, with no palette files, every page is pixel-identical to
  `0497775f` **except the waterfall canvas**. The screenshot check of the second commit masks the waterfall canvas
  region (and any element that draws from the same LUT, if one exists; the Developer names it) and must be
  pixel-identical outside it. The spectrum colours do not change.
- **A10.3 T13 splits:**
  - **T13a** (first commit): the LUT is equal to today's.
  - **T13b** (second commit): the LUT is built from the new stops with the same interpolation as today, so entries
    0/64/128/192/255 equal the five values above exactly, and entries between them are interpolated as before.
- **A10.4** "Reset to built-in" restores the green map. A palette file that sets `waterfall` keeps whatever it sets.
- No era, decoder or `native/` effect; the waterfall's intensity scale and the time and frequency axes are unchanged.

## 11. Amendment: the Colours tab redesigned (replaces E6's layout; Captain, 2026-12-05, via QA)

**The Captain, having tried it on the station** (`qa/sprint-ui-engage` `32a7fbb3`): *"this is not manageable by a
human. there needs to be some select boxes with the color palletes and buttons to manage them. the color bars need to
be simplified, smaller and with a rgb inputbox etc."* Shown QA's sketch (`D:\Projects\claude\_qa-scratch\palette\
mockup.png`, built from the real token list by `mockup.js`), he said: *"yes, go with this now. we'll see where we can
improve after."* **The sketch is the layout.** The palette files, the API and the colour syntax (E1-E4) do not change.

**A11.1 Layout, as drawn.**
- **Left:**
  - a list box of palettes, marking the one in use as "(in use)";
  - under it, the buttons **Use, Copy, Rename, Delete, Reset to built-in**;
  - short help text: the picker and R G B (0-255); A is opacity (0-1) and is shown only where used; the
    `?palette=default` tip;
  - the contrast warnings at the bottom.
- **Right top:** the waterfall as one gradient bar (quiet to strong) and its five stops.
- **Right below:** a drop-down **Show group** listing each group with its count. Only that group's colours are shown.
- **Each colour row:** a small swatch that opens the native colour picker, the label, and R G B boxes. An A box
  appears only where the colour has alpha. Two colours per row.
- **Footer:** **Undo changes** and **Save**.
- **The whole tab fits on one screen at the 1280 px layout.**

**A11.2 Selecting is not using.**
- Clicking a palette in the list **selects it for editing**. It does not change the palette in use; **Use** does.
- **Preview** shows the palette being edited, with any unsaved changes, on the Settings page and on the main page
  behind it, **while the Colours tab is open**. Leaving the tab or closing Settings restores the palette in use.
- **Save** writes the selected palette's file and **does not change which palette is in use**. If the selected one is
  in use, the saved colours stay live.

**A11.3 Copy, Rename, Delete, Reset.**
- **Copy** asks for a name (proposed: "<name> copy"), creates the copy and **selects it, without using it** (a change
  from today, where the copy also became active).
- **Rename** and **Delete** are disabled on Default.
- **Reset to built-in** is enabled only on Default and asks for confirmation.
- **Delete** asks for confirmation. Deleting the palette in use makes Default the one in use (E4, unchanged).

**A11.4 Unsaved changes are never dropped silently.**
- With unsaved edits, selecting another palette, Use, Copy, Rename, Delete, Reset, leaving the tab or closing Settings
  asks: **Save / Discard / Cancel**.
- Changing **Show group** keeps the edits (it only filters the view).
- **Undo changes** returns the selected palette to its last saved state.
- The existing Settings dirty-guard (FR-040/041) counts unsaved palette edits.

**A11.5 Typed values.**
- R, G and B are whole numbers from 0 to 255; A is a number from 0 to 1 with at most 2 decimals.
- An empty, non-numeric or out-of-range box gets a red border and a short reason. The value is **not clamped** and
  not applied to the preview, and **Save is disabled** while any box is invalid.
- The picker writes the three boxes. Typing in the boxes updates the swatch.
- **Storage format:** an opaque colour is saved as `#rrggbb`; a colour with alpha as `rgba(r, g, b, a)`.

**A11.6 The tab bar is one row.**
- Labels are the shortest clear words: "External" for "External Programs"; the others stay as they are if they fit.
- When the window is still too narrow, the tab bar **scrolls sideways** rather than wrapping.

**A11.7 Phone layout (#309): stacked, in this order.**
1. The palette list as a **select box**, with the buttons in two rows.
2. The waterfall bar and its five stops.
3. Show group.
4. The colours, **one per row**.
5. The warnings.
6. Undo and Save.

**Tests added (unit, JS):**
- **T17:** selecting a palette does not change which one is in use; Use does; Save does not.
- **T18:** Copy selects the copy and leaves the one in use unchanged.
- **T19:** with unsaved edits, each action in A11.4 asks; Cancel keeps everything; Discard drops; Save writes. A
  group change keeps the edits.
- **T20:** typed values 256, -1, 1.5 (in R), empty, `abc`, and A of 1.01: invalid, not applied, Save disabled.
  Valid values update the swatch and the preview.
- **T21:** storage format: opaque → `#rrggbb`, alpha → `rgba()`.
- **The screenshot check of §10 is unaffected** (it compares the pages, not the Colours tab). QA adds one screenshot of
  the new tab at each layout for the review. It is reviewed, not compared.

## 12. Amendment: every open page follows a palette change without a reload (Captain, 2026-12-05, via QA)

**The Captain** changed the station's palette from another page and had to refresh. Asked whether the daemon should
tell every screen, as in the phone work (FR-130), and add it to this sprint, he said *"yes"*.

**Today (QA, `qa/sprint-ui-engage` `57fb75ef`):**
- Only the page that owns the Settings window updates.
- Only the main page has a WebSocket (`ws.js`, used by `main.js`). `logs.html`, `radio.html` and a Settings page
  opened in its own tab have none; they load `paletteBoot.js`.
- FR-130's `stateChanged` notice makes the main page re-read its configuration and status.

**A12.1 Push to the main page: a new content-free notice `paletteChanged`** on the existing WebSocket. It is not
`stateChanged`, so a colour change does not make pages re-read their configuration, and FR-130's handler stays as it
is. The palette endpoints send it after any action that changes the palette in use or which one is in use:
- **Use**;
- **Save** of the palette in use;
- **Delete** of the palette in use (Default takes over);
- **Reset** of Default while Default is in use;
- **Rename** of the palette in use.

Nothing is sent for Copy, or for a save, rename or delete of a palette that is not in use. The notice carries no
palette content. The main page re-fetches `active.css` through the authenticated path (K2), applies it, rebuilds the
waterfall LUT, and passes it to its Settings iframe.

**A12.2 Pages without a WebSocket, and hand-edited files: a cheap re-check.**
- `active.css` gets an `ETag` (a hash of the generated CSS) and answers a conditional `GET` with **304** when
  unchanged.
- `paletteBoot.js` re-checks **every 10 s and whenever the page becomes visible or gains focus**, on every page
  including the main page.
- So `logs`, `radio`, a stand-alone Settings tab, and **a palette file edited by hand** are followed within about 10 s,
  without a file watcher. **E1's "on the next page load" becomes "within about 10 s".**
- 10 s is a decision value; a 304 is a few hundred bytes.

**A12.3 A Colours tab with unsaved changes when a change arrives.**
- The operator's work is never overwritten. The preview of the palette being edited stays, and the palette list
  refreshes (names, the "(in use)" mark).
- If **the palette being edited** was changed, renamed or deleted elsewhere, the tab shows: "This palette was changed
  on another screen." It offers **Load theirs** (drops the local edits) and **Keep mine**. With Keep mine, Save
  overwrites; after a delete it creates the palette again under the same name; after a rename it saves under the name
  the tab still shows.
- On leaving the tab, A11.2's restore uses the palette in use **now**, not the one in use when the tab opened.

**A12.4 `?palette=default` pages** ignore the notice and the re-check: they keep the built-in colours, which is the
point of the escape.

**Tests added:**
- **T22 (C#):** the notice is sent on each of the five actions in A12.1, and not on Copy or on any change to a palette
  not in use.
- **T23 (JS):** on the notice the main page re-fetches, applies, rebuilds the LUT and passes it to the iframe.
- **T24:** `ETag` and 304 when unchanged; 200 after a change, a hand edit included. A re-check runs on focus and
  visibility, and at the 10 s interval with a fake timer.
- **T25 (JS):** Colours tab with unsaved edits plus an arriving change: the preview is kept, the list is refreshed, and
  the notice is shown only when the edited palette itself changed. Load theirs and Keep mine behave as specified.
- **T26 (JS):** with `?palette=default`, nothing is fetched or applied on the notice or the re-check.

## 13. Amendment: palettes shipped with the application (Captain, 2026-12-05, via QA)

**The Captain,** about the palettes QA made on his station: *"these palettes will be part of the application as
published."* The files, as he approved them, are in `D:\Projects\claude\_qa-scratch\palette\ship\`: `Crimson red.json`
and `Navy blue.json` (certain), and `Pastel.json` (he dislikes it because it is light; QA is asking him whether it
ships). **The list is data:** a palette ships if and only if its file is in the shipped folder. Default (green B, §10)
does not change.

**A13.1 One rule for all built-ins: they behave like Default.**
- The **built-in palettes** are Default plus every file in the shipped folder, a folder of the web assets (for example
  `web/palettes/`, the Developer's choice). Each is copied there **byte for byte** from QA's `ship\` folder.
- Missing tokens in a shipped file mean Default's built-in value.
- Built-ins are editable. Edits are stored in the user folder as `palettes/<name>.json`, holding **only the entries
  that differ from that built-in**; a save that leaves no difference deletes the file.
- **Reset to built-in** is available on **every** built-in that has such a file: it deletes the file and restores
  that palette's shipped values (Default: green B; Navy blue: its shipped file).
- Built-ins **cannot be renamed or deleted**. To get your own variant, Copy it.

**A13.2 A user file with a built-in's name is that built-in's edits, never a clash.**
- A file in the user folder whose name matches a built-in (case-insensitively) is read as **that built-in's edits**.
  It is not a second palette, is not hidden, and is not refused.
- **His station already has full files named "Crimson red", "Navy blue" and "Pastel"** (made today, before they
  shipped). Their values equal the shipped ones, so after the upgrade each appears **once**, as the built-in, with the
  same colours and no "changed" mark. Nothing on his disk is renamed, moved or rewritten by the upgrade; the first save
  of that palette rewrites the file as differences only.
- **If Pastel does not ship**, his `Pastel.json` simply stays a user palette, as today.
- An unreadable file with a built-in's name: the built-in's own values apply, and one Warning is logged (E1's rule).

**A13.3 Names.**
- Built-in names are reserved, case-insensitively and after trimming, for **new** user palettes: Copy to that name and
  Rename to that name answer **409**.
- `PUT /api/v1/palettes/{built-in}` saves edits to that built-in (A13.1). Rename and Delete of a built-in answer **409**.
- `POST /api/v1/palettes/{built-in}/reset` replaces `Default/reset` and works for every built-in (Default's path still
  works).
- The reserved-name rules of E4 and K3 stand.

**A13.4 The list.**
- Order: Default first, then the shipped palettes alphabetically, then the user's palettes alphabetically.
- Built-ins carry the mark **"(built-in)"**, plus **"(changed)"** when edits are stored. The "(in use)" mark is
  unchanged.
- The buttons follow A11.3, with "Default" read as "any built-in": Rename and Delete are disabled on built-ins, and
  Reset is enabled on a built-in with edits.
- `GET /api/v1/palettes` gains `builtIn` and `changed` per palette.

**Tests added:**
- **T27:** the built-in list comes from the shipped folder: with two files there are two shipped palettes, with three
  there are three.
- **T28:** a full user file named `Navy blue.json` with the shipped values appears once, built-in, not "(changed)",
  same CSS. The same file with one value changed: "(changed)", that value applied. An unreadable one: shipped values
  and one Warning.
- **T29:** Rename and Delete of a built-in → 409; Copy or Rename *to* a built-in name → 409, trimmed and
  case-insensitive; `PUT` to a built-in stores only the differences; a save with none deletes the file.
- **T30:** Reset on a changed built-in restores its shipped values and deletes the file; Reset on Default is unchanged.
- **T31:** the shipped files in the repository are byte-identical to QA's approved copies; QA compares them by SHA-256
  at review.
- **The §10 screenshot check is unaffected:** with no user files, Default is in use.

*Architect. Docs only; `src/`/`native/` diff empty.*
