# color-palette Specification

## Purpose
TBD - created by archiving change color-palette-editor. Update Purpose after archive.
## Requirements
### Requirement: Palettes are kept in their own files beside the configuration file

Colour palettes SHALL be stored as `palettes/<name>.json`, with `palettes/active.json` naming the active one, in the directory of `config.json`. `config.json` SHALL NOT gain any palette setting. The folder SHALL be read on each palette request. Colour values SHALL be accepted only as `#rgb`, `#rrggbb`, `#rrggbbaa` or `rgba(r, g, b, a)`; another value SHALL be ignored with one Warning that names the file and token but not the value. A file that does not parse SHALL be listed as invalid, not applied, and never rewritten by the daemon. Writes SHALL go to a temporary file that is then renamed into place.

Names SHALL be 1 to 40 characters of letters, digits, space, `_` and `-`, trimmed, compared case-insensitively. `active`, `Default` and the Windows device names `CON`, `PRN`, `AUX`, `NUL`, `COM1` to `COM9`, `LPT1` to `LPT9` SHALL be reserved. A file name SHALL be built from a validated name only.

#### Scenario: A hand-edited file

- **WHEN** an operator edits a palette file between two requests
- **THEN** the second request SHALL show the edit

#### Scenario: A reserved or unsafe name

- **WHEN** a palette is created as `NUL`, `com1`, `..\x` or `" Night "` beside an existing `Night`
- **THEN** the request SHALL be refused and nothing SHALL be written outside `palettes/`

### Requirement: The built-in Default is editable and resettable

The built-in colours SHALL be listed as `Default`. Edits to it SHALL be saved as only the changed entries; "Reset to built-in" SHALL delete that file. `Default` SHALL NOT be renamed or deleted. Deleting the active palette SHALL make `Default` active. With no palette files every page SHALL render as before this change, except for the waterfall, whose built-in map is green.

#### Scenario: No palette files

- **WHEN** no `palettes` folder exists
- **THEN** the CSS endpoint SHALL return an empty body and the pages SHALL show the built-in colours

### Requirement: Palette API and loading

The daemon SHALL offer list, read, create or replace, copy, rename, delete, set-active and reset-Default operations under `/api/v1/palettes`, and `GET /api/v1/palette/active.css`, all under the existing authentication, answering 409 on a name clash, 400 on a bad name or value and 404 on an unknown palette. Every page except the login page SHALL fetch the active CSS with the API key and inject it; a failed or unauthorised fetch SHALL apply nothing and SHALL NOT redirect. With `?palette=default` in the page's address, or in the same-origin parent's address, nothing SHALL be applied.

#### Scenario: The way back from an unreadable palette

- **WHEN** the main page is opened with `?palette=default` and Settings is opened from it
- **THEN** both SHALL show the built-in colours

### Requirement: Shipped palettes are built-ins like Default

The built-in palettes SHALL be `Default` and every file in the application's shipped palette folder. A built-in SHALL be editable; its edits SHALL be stored in the user folder under its name as only the differing entries, a save with no difference deleting the file; "Reset to built-in" SHALL restore any changed built-in. A built-in SHALL NOT be renamed or deleted, and Copy or Rename to its name SHALL answer 409. A user file bearing a built-in's name SHALL be read as that built-in's edits, never listed twice, hidden or refused, and the upgrade SHALL change nothing on disk. The list SHALL show `Default`, then shipped palettes, then the user's, each group alphabetical, marked "(built-in)", "(changed)" and "(in use)". Wherever this specification says `Default` may not be renamed or deleted, or may be reset, it applies to every built-in.

#### Scenario: A user file that equals a shipped palette

- **WHEN** the user folder holds a full file with a shipped palette's name and values
- **THEN** the list SHALL show that palette once, built-in and not changed

#### Scenario: Reset a changed shipped palette

- **WHEN** a shipped palette with stored edits is reset
- **THEN** its shipped values SHALL apply and the user file SHALL be deleted

### Requirement: Every open page follows a palette change without a reload

After Use, and after Save, Delete, Rename or Reset of the palette in use, the daemon SHALL send a `paletteChanged` notice without content on the existing WebSocket; it SHALL NOT send it for other changes. The main page SHALL then fetch and apply the CSS, rebuild the waterfall table and pass it to its Settings frame. `active.css` SHALL carry an `ETag` and answer 304 when unchanged, and every page SHALL re-check it every 10 s and when it becomes visible or gains focus, so that pages without a WebSocket and hand-edited files are followed. Pages with `?palette=default` SHALL ignore both. A Colours tab with unsaved edits SHALL keep them and its preview when a change arrives, SHALL refresh its list, and, only if the palette being edited was changed, renamed or deleted elsewhere, SHALL offer "Load theirs" or "Keep mine". Leaving the tab SHALL restore the palette in use at that moment.

#### Scenario: Changed from another screen

- **WHEN** one screen presses Use
- **THEN** every other open page SHALL show that palette without a reload

#### Scenario: Unsaved edits meet a change

- **WHEN** the palette being edited is saved from another screen while this tab has unsaved edits
- **THEN** the edits SHALL be kept and the page SHALL offer to load theirs or keep its own

### Requirement: A "Colours" tab in Settings edits palettes with a live preview

Settings SHALL have a "Colours" tab with: a list of palettes marking the one in use, with Use, Copy, Rename, Delete, Reset to built-in; the waterfall as one gradient bar with its five stops; a "Show group" choice listing each group with its count; and for each colour of that group a swatch that opens the picker, its label, boxes for R, G and B, and an A box only where the colour has alpha, two per row (one per row, stacked, on a phone, with the list as a select box); Undo changes and Save. At the 1280 px layout the tab SHALL fit on one screen, and the Settings tab bar SHALL be one row, scrolling sideways when narrow. Rename and Delete SHALL be disabled on `Default`; Reset SHALL be enabled only on `Default`; Delete and Reset SHALL ask for confirmation.

Selecting a palette SHALL edit it without using it; only Use SHALL change the palette in use. The palette being edited SHALL be previewed on Settings and the main page while the tab is open, and leaving the tab or closing Settings SHALL restore the palette in use. Save SHALL write the selected palette only. Copy SHALL ask for a name and select the copy without using it. With unsaved edits, selecting another palette, Use, Copy, Rename, Delete, Reset, leaving the tab or closing Settings SHALL ask Save, Discard or Cancel; changing the group SHALL keep the edits; the Settings dirty guard SHALL count them.

R, G and B SHALL be whole numbers 0 to 255 and A a number 0 to 1 with at most two decimals. An invalid box SHALL be marked with a reason, SHALL NOT be clamped or previewed, and SHALL disable Save. An opaque colour SHALL be stored as `#rrggbb`, one with alpha as `rgba()`. A WCAG contrast ratio below 4.5 for text/background, text/surface, muted/background or accent/background SHALL show a warning without blocking Save. The help text SHALL give the `?palette=default` tip.

#### Scenario: Selecting is not using

- **WHEN** another palette is selected in the list and then saved
- **THEN** the palette in use SHALL be unchanged until Use

#### Scenario: Unsaved edits

- **WHEN** a colour is changed and another palette is selected
- **THEN** the page SHALL ask Save, Discard or Cancel, and Cancel SHALL keep everything

#### Scenario: A value out of range

- **WHEN** 256 is typed in an R box
- **THEN** the box SHALL be marked, the preview unchanged and Save disabled

### Requirement: Every colour is a token, and the waterfall map follows the palette

No colour literal SHALL remain in `app.css` outside `:root` or in the spectrum drawing code; each new token's default SHALL equal the literal it replaces, and tokens SHALL be named by role. The waterfall look-up table SHALL be built from `--wf-stop-0` to `--wf-stop-4`, at entries 0, 64, 128, 192 and 255 with the same linear interpolation as before. The built-in stops SHALL be `#000000`, `#00461e`, `#009646`, `#50e650`, `#e6ffe6`.

#### Scenario: Default waterfall

- **WHEN** no stop is overridden, also after "Reset to built-in"
- **THEN** entries 0, 64, 128, 192 and 255 SHALL equal the five built-in stops

