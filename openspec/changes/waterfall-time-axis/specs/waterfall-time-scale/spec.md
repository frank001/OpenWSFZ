## ADDED Requirements

### Requirement: Selectable waterfall time scale

The waterfall SHALL offer a time scale of 1, 2, 3, 4 or 6 spectrum lines per physical pixel row. At scale 1 the waterfall SHALL look and behave exactly as before this change: one line per row, and no cycle markers. Rows SHALL be groups of lines anchored to the absolute count of lines received since the page loaded: line `n` (0-based) belongs to row group `floor(n / k)` at scale `k`, and the newest group is the top row.

#### Scenario: Default scale is today's behaviour

- **WHEN** the page loads with no stored scale
- **THEN** the scale SHALL be 1
- **AND** each received line SHALL scroll the waterfall down by one row and appear as the new top row, as before this change

#### Scenario: Compressed scale fills the top row before scrolling

- **WHEN** the scale is 6 and six lines arrive whose absolute numbers are 600 to 605
- **THEN** the waterfall SHALL scroll by one row when line 600 arrives, and not again for lines 601 to 605
- **AND** after each of those lines the top row SHALL show the per-bin maximum of the lines of group 100 received so far

### Requirement: Rows combine their lines by per-bin maximum

At scale `k`, the value of bin `b` in a row SHALL be the maximum of bin `b` over the lines of that row's group that are stored. The combined value SHALL go through the existing colour map unchanged.

#### Scenario: A brief weak signal stays visible

- **WHEN** the scale is 4 and, within one group, bin 300 is 200 in one line and 10 in the other three
- **THEN** that row's bin 300 SHALL be painted with the colour of 200

### Requirement: Incremental render and repaint agree

For any sequence of received lines, scale changes and size changes, the pixel buffer after an incremental render SHALL be byte-identical to a repaint from the stored history at the same width, height and scale. This includes after the history ring has wrapped, where the oldest stored group may be partial and SHALL be painted from the lines it holds.

#### Scenario: Resize after a compressed run changes nothing visible

- **WHEN** 5,000 lines have arrived at scale 3 and the canvas is then resized to the same size it had
- **THEN** no repaint SHALL happen (unchanged size, as FR-086)
- **AND WHEN** the canvas is resized to a different size and back
- **THEN** the pixel buffer SHALL equal the one before the first resize

#### Scenario: Property test over random sequences

- **WHEN** the DOM-free history module is fed a random sequence of lines (seeded), with random scale changes among {1, 2, 3, 4, 6}, including more lines than the history capacity
- **THEN** the incremental result and `paint(width, height, k)` SHALL be byte-identical after every step

### Requirement: Changing the scale repaints without loss

A change of scale SHALL take effect immediately, without a page reload, by repainting the pixel buffer from the stored raw lines at the new scale. The frequency axis and the RX/TX cursor overlays SHALL then be redrawn as after a resize. Changing the scale back SHALL restore the previous picture exactly, for the lines still stored.

#### Scenario: Round trip through a compressed scale

- **WHEN** the scale goes from 1 to 6 and back to 1 with no new lines in between
- **THEN** the pixel buffer SHALL equal the one before the change to 6

#### Scenario: Cursors and click tuning unchanged at every scale

- **WHEN** the scale is 6 and the operator clicks, Ctrl-clicks or Shift-clicks the waterfall
- **THEN** the RX/TX cursors, readouts and tuning SHALL behave exactly as specified in `waterfall-cursors`

### Requirement: Cycle markers on a compressed waterfall

When the scale is above 1, the waterfall SHALL draw a cycle marker at each 15 s UTC cycle boundary within the visible rows: a 1 CSS-pixel horizontal line across the canvas, white at 35 % opacity, at the top edge of the row holding the first line of the new cycle. A boundary SHALL lie between two consecutive stored lines whose arrival times fall in different 15 s slots (`floor(t_ms / 15000)` differs). The arrival time is the viewing browser's clock when the line was received. Markers SHALL be drawn after the waterfall pixels and before the frequency axis and cursors, so the cursors stay on top. At scale 1 no marker SHALL be drawn.

#### Scenario: One marker per cycle at scale 6

- **WHEN** the scale is 6 and lines have arrived continuously for 60 s
- **THEN** the visible waterfall SHALL show one marker per 15 s UTC boundary crossed, i.e. 4 or 5 markers, roughly 15 rows apart

#### Scenario: No markers at scale 1

- **WHEN** the scale is 1
- **THEN** no cycle marker SHALL be drawn

#### Scenario: Marker accuracy is stated, not exact

- **WHEN** the viewing machine's clock is correct
- **THEN** a marker SHALL sit in the row holding the first line that arrived after the boundary. That row can be the one after the audio boundary, because a line trails its audio by up to one line period plus network delay.

### Requirement: Scale control and persistence in the browser

The waterfall controls row SHALL hold a control labelled "Time scale" offering ×1, ×2, ×3, ×4 and ×6. Its hover text SHALL state how much history each choice shows at the current canvas height. The chosen scale SHALL be stored in the browser's `localStorage` under `owsfz.waterfall.linesPerRow`, and every read and write SHALL be guarded so that unavailable storage never breaks the page. A missing, unreadable or invalid stored value (anything outside {1, 2, 3, 4, 6}) SHALL mean scale 1. The scale SHALL NOT be written to the daemon's configuration.

#### Scenario: The choice survives a reload

- **WHEN** the operator chooses ×4 and reloads the page
- **THEN** the waterfall SHALL start at scale 4 and the control SHALL show ×4

#### Scenario: Storage unavailable

- **WHEN** `localStorage` throws on access
- **THEN** the page SHALL load at scale 1, the control SHALL still change the scale for the session, and no error SHALL reach the operator

#### Scenario: Invalid stored value

- **WHEN** the stored value is "5"
- **THEN** the scale SHALL be 1

### Requirement: History sized for the largest scale

The raw-line history SHALL hold `HISTORY_LINES` = 12,288 lines (2,048 physical rows × the largest scale, 6), each with its arrival time. A canvas up to 2,048 physical pixels tall SHALL therefore be fully repaintable at every scale once the history is full. Rows below the stored history SHALL be black, as at start-up.

#### Scenario: A tall canvas at ×6 is filled from history

- **WHEN** 12,288 lines have arrived and the canvas is 2,048 physical pixels tall at scale 6
- **THEN** every row SHALL be painted from stored lines, and none SHALL be black
