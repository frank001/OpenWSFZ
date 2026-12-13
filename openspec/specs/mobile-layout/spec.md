# mobile-layout Specification

## Purpose
TBD - created by archiving change mobile-layout. Update Purpose after archive.
## Requirements
### Requirement: The desktop layout and the mouse behaviour are unchanged

Every new CSS rule SHALL sit inside a phone media query: portrait `(max-width: 600px)`, or landscape `(max-height: 500px) and (orientation: landscape) and (pointer: coarse)`. Every new JavaScript behaviour SHALL be gated on a pointer event whose `pointerType` is `"touch"` or on the phone media query. Above the phone queries, and for a mouse on any screen size, the layout, the double-click on a decode row, the click on a responder row and the waterfall modifier clicks SHALL be exactly as before this change. There is ONE exception (the Captain, 2026-12-04): with a mouse the main page's header SHALL stay on one line at window widths from 900 px up (no taller than at 1280 px), the audio device name being cut with an ellipsis (its full text in the tooltip) rather than wrapping, and no header item wrapping; at 1280 px and wider the page SHALL be as before, except that where `main` itself wraps the header there (a long device name with the rig readout) it SHALL stay on one line. Only when the name is at its floor and a long frequency description still does not fit MAY the dial selector be cut too (never a sideways scroll).

#### Scenario: The header at half screen width

- **WHEN** the main page is laid out with a mouse at 900 x 985 and 944 x 985, with a long audio device name, the rig readout shown, the CAT badge and the longest decode-button text
- **THEN** the header SHALL be one line, as tall as at 1280 px, with no item wrapped or cut off except the device name (and, with a long frequency description, the dial selector), and nothing SHALL scroll sideways

#### Scenario: Desktop identity

- **WHEN** the main page and the Settings window are laid out at 1280 × 800 and at 1280 × 450 with a mouse, on this change and on `main`
- **THEN** the bounding boxes of `header`, `#waterfall-panel`, `#decodes-panel`, `#tx-panel`, the Settings tab list and its form SHALL be identical

### Requirement: Phone layouts have tap targets of at least 44 px, no page scroll sideways and zoom allowed

In both phone layouts every visible `button`, `a`, `input`, `select` and `[role=tab]` SHALL be at least 44 × 44 CSS px with 8 px between neighbouring buttons, no page SHALL scroll horizontally (`document.documentElement.scrollWidth <= innerWidth`; a wide table SHALL scroll inside its own container), `user-scalable=no` SHALL NOT be used, and interactive regions SHALL carry `touch-action: manipulation`. Any new colour SHALL be a new custom property defined beside the existing ones, with no literal colour in a new rule.

#### Scenario: Reachable targets

- **WHEN** each page and window is opened in the portrait and the landscape phone layout
- **THEN** no page SHALL scroll sideways and every interactive element SHALL be at least 44 × 44 CSS px, any exception being listed by id in the report

### Requirement: The main page in portrait is one column with a collapsible waterfall and a sticky QSO bar

In the portrait layout the main page SHALL be one column: a compact header of at most two rows and at most 105 CSS px (first row: the application name, the connection and audio status dots, and the Radio and Settings icon buttons with labels for screen readers; second row: the dial-frequency selector, the CAT badge, the decode toggle and the cycle countdown); in both phone layouts the audio device name, the rig readout and the words of the connection, audio and cycle labels SHALL NOT be shown (they stay available to screen readers, and the dots keep their colours); with the waterfall open, RX, TX, Hold TX Freq and the time scale SHALL sit on one row; a collapsible waterfall (a header bar with a toggle, open at about 20 % of the screen height, closed to its bar, the state kept in `localStorage` inside try/catch so it works without it); the decode list filling the middle and scrolling on its own; and a collapsible transcript, closed by default. A sticky bar at the bottom SHALL hold the STATE and the partner on one line and the buttons Enable TX, Call CQ, Resend last and Abort, Abort being visually distinct and the rightmost. The page SHALL have bottom padding equal to the bar's height and the bar SHALL respect the bottom safe-area inset. The TX 1 to 3 rows SHALL move into the transcript section and be shown when it is open.

#### Scenario: The bar is always reachable

- **WHEN** the decode list is scrolled and a QSO is running
- **THEN** the sticky bar SHALL stay visible with Abort at its right end, and the last decode row SHALL not be hidden behind it

### Requirement: The main page in landscape has two columns

In the landscape layout the header SHALL be one row of at most 53 CSS px, holding the waterfall toggle as a button (no separate waterfall bar); the decode list SHALL take about 60 % on the left and the QSO block (state, buttons, transcript) the right; the waterfall SHALL be collapsible as in portrait and closed by default; nothing SHALL be cut off at the right edge.

#### Scenario: Landscape

- **WHEN** the page is opened at 915 × 412 with a touch pointer
- **THEN** the decode list and the QSO block SHALL be side by side and the waterfall SHALL be closed

### Requirement: A touch on a row or on the waterfall opens a sheet and only a button in the sheet acts

For a touch pointer, a tap on a decode row SHALL open a bottom sheet showing the row's message text and only the actions that row has on desktop today: **Answer** (the engage-decode of a double-click), **Select** (select-responder) and **Cancel**; a row with no action SHALL get no sheet, and on touch the single tap on a responder row SHALL open the sheet and SHALL NOT transmit. A tap on the waterfall, a touch that moved less than 10 px and lasted less than 500 ms, SHALL open a sheet showing the tapped audio frequency in Hz and the buttons **Set RX**, **Set TX**, **Set both** and **Cancel**, which SHALL call the same functions as the desktop modifier clicks and honour Hold TX Freq; a drag or a long press SHALL do nothing. Labelled buttons (Enable TX, Call CQ, Resend last, Abort and the sheet buttons) SHALL act on one tap, as on desktop.

#### Scenario: A tap sends nothing

- **WHEN** a decode row is tapped, and the waterfall is tapped, with a touch pointer
- **THEN** each SHALL open its sheet and no network request SHALL be sent; pressing Set RX SHALL send exactly one request that sets the audio offset

#### Scenario: A row with no action

- **WHEN** a row that has no action on desktop is tapped
- **THEN** no sheet SHALL open

### Requirement: The decode-list hold also works for touch

During a QSO (the state is not Idle), new decode rows SHALL be held while a finger is down on the list or a decode-row sheet is open, with the same badge, the same 15 s cap and the same release when the QSO returns to Idle as the pointer hold; on desktop nothing SHALL change.

#### Scenario: Finger down

- **WHEN** the state is not Idle, a finger is down on the list and a batch arrives, and then the finger lifts with no sheet open
- **THEN** the batch SHALL be held with the badge and inserted when the finger lifts (or after 15 s, or at Idle)

### Requirement: Settings, Radio, the log-QSO dialog and the filter popup are full screen on a phone

In both phone layouts Settings, Radio, the log-QSO dialog and the decode filter popup SHALL open full screen with a close button at the top right of at least 44 px; the Settings and Radio tab rows SHALL scroll horizontally and not wrap. Settings SHALL be one column with labels above fields, full-width inputs, number and select inputs at least 44 px tall, the tables (frequencies, region data, external programs) scrolling inside their own container and the Save and Close bar sticking to the bottom. Radio sliders SHALL be full width with a thumb of at least 44 px. The log-QSO dialog SHALL show one field per row with Log QSO and Cancel in a sticky bottom bar. A full-screen dialog SHALL scroll its own content so the on-screen keyboard does not cover the field being edited.

#### Scenario: Settings on a phone

- **WHEN** Settings is opened in portrait and each tab is visited
- **THEN** no tab SHALL scroll sideways, each input SHALL be at least 44 px tall and the Save bar SHALL be visible

### Requirement: Logs and login fit a phone

On a phone the log lines SHALL wrap and the logs controls SHALL stack; the login page SHALL be centred and full width with a 16 px gutter, its own inline style carrying its media query.

#### Scenario: No sideways scroll

- **WHEN** the logs page and the login page are opened in both phone layouts
- **THEN** neither SHALL scroll horizontally

### Requirement: An action on one screen shows on every open screen

When anything that one screen can change in the daemon changes (decoding started or stopped; any saved configuration, including the Settings window, Enable TX and disable TX, abort, the caller partner selection, the audio offsets and the dial frequency without CAT; the frequency list; the propagation modes; the region data; a Resend last armed, fired or cancelled; a QSO logged), every connected page SHALL show the new state without a reload and without waiting for a reconnect. The daemon SHALL tell the pages over the existing WebSocket. The notice SHALL carry no configuration content (the pages fetch what they need through the existing authenticated endpoints). A save that changes only the daemon's own bookkeeping (the last polled dial frequency) SHALL NOT make the pages re-read. A page SHALL NOT overwrite a field the operator is editing: an open Settings window keeps its unsaved values, and a focused control is not changed under the operator's hand. A log-QSO dialog open for a QSO that another screen has logged SHALL close; closing or cancelling a dialog or a window on one screen is not a change and SHALL NOT affect the others. View choices held by the page itself (collapsed waterfall or transcript, waterfall time scale) stay per screen.

#### Scenario: Decoding stopped on the phone

- **WHEN** two pages are connected and one stops decoding
- **THEN** the other SHALL show "Start decoding" without a reload

#### Scenario: Transmit enabled on the phone

- **WHEN** two pages are connected and one enables or disables TX, or aborts
- **THEN** the other SHALL show the same TX state

#### Scenario: No configuration in the notice

- **WHEN** a configuration holding a remote-access passphrase is saved
- **THEN** no WebSocket frame SHALL contain it

