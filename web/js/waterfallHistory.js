/**
 * Waterfall history (#212, FR-086): the spectrum lines the renderer has
 * received, kept as raw bins so a resize can repaint them exactly instead of
 * losing them with the pixel buffer.
 *
 * DOM-free by design (same precedent as qsoTranscript.js): inputs are lines, a
 * width and a height; output is RGBA bytes. This is what lets Node's test
 * runner exercise it without a browser.
 *
 * @module waterfallHistory
 */

/** Physical pixel rows of the tallest canvas the history must repaint in full (FR-086). */
export const MAX_ROWS = 2048;

/** The largest time scale offered (lines per pixel row). */
export const MAX_LINES_PER_ROW = 6;

/**
 * Number of spectrum lines kept: 12,288 = 2,048 x 6. FR-086's rule, "covers a
 * canvas up to 2,048 physical pixels tall", then holds at the largest scale.
 * 12,288 is divisible by every offered scale (2, 3, 4, 6). It is a design
 * constant that comes from the layout, not a pass bar.
 */
export const HISTORY_LINES = MAX_ROWS * MAX_LINES_PER_ROW;

/** The offered time scales: spectrum lines combined into one pixel row (FR-110). */
export const VALID_LINES_PER_ROW = Object.freeze([1, 2, 3, 4, 6]);

/** The default scale: one line per row, today's page. */
export const DEFAULT_LINES_PER_ROW = 1;

/**
 * One spectrum line spans 2,048 samples at 12 kHz = 0.170666... s. Rounded to
 * 0.1707 s for the hover text only; nothing is computed from it but a label.
 */
export const LINE_PERIOD_S = 0.1707;

/** FT8 cycle length: 15 s, in milliseconds. Cycle slots are floor(t / CYCLE_MS) (UTC, as the epoch is). */
export const CYCLE_MS = 15000;

/**
 * Returns `value` as a valid scale, or 1 for anything outside {1, 2, 3, 4, 6}.
 * A number is accepted, and so is the exact decimal string of one (what
 * `localStorage` and a `<select>` hand back: "4"); "", " 4", "4.0", "abc" are not.
 * @param {unknown} value
 * @returns {number}
 */
export function normaliseLinesPerRow(value) {
  const k = typeof value === 'string'
    ? VALID_LINES_PER_ROW.find((v) => String(v) === value)
    : value;
  return typeof k === 'number' && VALID_LINES_PER_ROW.includes(k) ? k : DEFAULT_LINES_PER_ROW;
}

const LUT_SIZE       = 256;
const RGB_STRIDE     = 3;
const RGBA_STRIDE    = 4;
const OPAQUE         = 255;
// Colour-map stop boundaries (see colormap()).
const STOP_BLUE      = 64;
const STOP_CYAN      = 128;
const STOP_YELLOW    = 192;
const MAX_INTENSITY  = 255;

/** The five colours of the map, at 0, 64, 128, 192 and 255: black through green to a pale green. */
export const DEFAULT_STOPS = Object.freeze([
  Object.freeze([0, 0, 0]),         // #000000
  Object.freeze([0, 70, 30]),       // #00461e
  Object.freeze([0, 150, 70]),      // #009646
  Object.freeze([80, 230, 80]),     // #50e650
  Object.freeze([230, 255, 230]),   // #e6ffe6
]);

/**
 * Maps an intensity value [0, 255] to an RGB triple: straight lines between five stops placed at
 * 0, 64, 128, 192 and 255 (FR-146: the colours of the stops can be changed, their places not).
 *
 * @param {number} v  Integer in [0, 255]
 * @param {ReadonlyArray<ReadonlyArray<number>>} [stops]
 * @returns {[number, number, number]}  [R, G, B] each in [0, 255]
 */
export function colormap(v, stops = DEFAULT_STOPS) {
  const segment = v < STOP_BLUE ? 0 : v < STOP_CYAN ? 1 : v < STOP_YELLOW ? 2 : 3;
  const start = segment * STOP_BLUE;
  const width = segment === 3 ? MAX_INTENSITY - STOP_YELLOW : STOP_BLUE;
  const t = (v - start) / width;
  const from = stops[segment];
  const to = stops[segment + 1];
  return /** @type {[number, number, number]} */ (
    [0, 1, 2].map((c) => Math.round(from[c] + (to[c] - from[c]) * t)));
}

/**
 * Builds the 256-entry colour look-up table: entry v is bytes [3v, 3v+3) = R, G, B.
 * @param {ReadonlyArray<ReadonlyArray<number>>} [stops]
 * @returns {Uint8Array}
 */
export function createColormapLut(stops = DEFAULT_STOPS) {
  const lut = new Uint8Array(LUT_SIZE * RGB_STRIDE);
  for (let v = 0; v < LUT_SIZE; v++) {
    const [r, g, b] = colormap(v, stops);
    lut[v * RGB_STRIDE]     = r;
    lut[v * RGB_STRIDE + 1] = g;
    lut[v * RGB_STRIDE + 2] = b;
  }
  return lut;
}

const DEFAULT_LUT = createColormapLut();

/**
 * Paints one spectrum line into an RGBA buffer. Both the incremental
 * `render()` and the repaint go through this one function, so the two cannot
 * drift. Each line maps to x by ITS OWN length.
 *
 * @param {ArrayLike<number>} bins     Intensities in [0, 255].
 * @param {number}            width    Pixels in the row.
 * @param {Uint8ClampedArray|Uint8Array} out  RGBA destination.
 * @param {number}            rowOffset  Byte offset of the row's first pixel in `out`.
 * @param {Uint8Array}        [lut]    Colour table (defaults to the shared one).
 */
export function paintRow(bins, width, out, rowOffset, lut = DEFAULT_LUT) {
  const binCount = bins.length;
  if (binCount === 0) return;
  for (let x = 0; x < width; x++) {
    const binIdx    = Math.min(Math.floor(x * binCount / width), binCount - 1);
    const lutIdx    = bins[binIdx] * RGB_STRIDE;
    const px        = rowOffset + x * RGBA_STRIDE;
    out[px]     = lut[lutIdx];
    out[px + 1] = lut[lutIdx + 1];
    out[px + 2] = lut[lutIdx + 2];
    out[px + 3] = OPAQUE;
  }
}

/**
 * Per-bin maximum of `bins` folded into `acc` (D2). Order-independent and
 * length-tolerant: `acc` grows to the longest line, shorter lines count as 0
 * beyond their end. Real lines are all the same length; this only keeps the
 * result deterministic if they ever are not.
 *
 * @param {number[]} acc   Accumulator (mutated).
 * @param {ArrayLike<number>} bins
 */
function foldMax(acc, bins) {
  for (let i = 0; i < bins.length; i++) {
    if (i >= acc.length) acc.push(bins[i]);
    else if (bins[i] > acc[i]) acc[i] = bins[i];
  }
}

/**
 * Ring buffer of the newest `capacity` spectrum lines, each a private copy,
 * with the arrival time of each and the absolute count of lines ever pushed.
 *
 * Time scale (FR-110): at `k` lines per row, absolute line `n` (0-based)
 * belongs to row group `floor(n / k)`; the newest group is row 0. Both the
 * incremental path (`paintNewest`) and the repaint (`paint`) combine a group
 * with the same `groupBins` and paint it with the same `paintRow`, so they
 * cannot drift. They agree for every canvas with `height * k <= capacity`
 * (the design limit: 2,048 rows at k = 6); beyond it a repaint cannot know
 * what an eviction already took out of a scrolled row.
 */
export class WaterfallHistory {
  /** @param {number} [capacity=HISTORY_LINES] */
  constructor(capacity = HISTORY_LINES) {
    this._capacity = capacity;
    /** @type {(Uint8Array|undefined)[]} */
    this._lines    = new Array(capacity);
    this._times    = new Float64Array(capacity);  // arrival time (ms) of the line in the same slot
    this._next     = 0;   // slot the next push writes
    this._count    = 0;   // stored lines, <= capacity
    this._total    = 0;   // absolute count of lines ever pushed (never wraps)
    this._lut      = DEFAULT_LUT;
  }

  /** The colours of the map changed (FR-146); the next paint uses them. */
  setStops(stops) {
    this._lut = createColormapLut(stops);
  }

  /** Number of lines currently stored. */
  get length() { return this._count; }

  /** Absolute number of lines pushed so far; the newest line is number `total - 1`. */
  get total() { return this._total; }

  /**
   * Stores a copy of `bins` as the newest line.
   * @param {ArrayLike<number>} bins
   * @param {number} [timeMs=0]  Arrival time, ms since the epoch; the caller's clock, never read here.
   */
  push(bins, timeMs = 0) {
    this._lines[this._next] = Uint8Array.from(bins);
    this._times[this._next] = timeMs;
    this._next = (this._next + 1) % this._capacity;
    if (this._count < this._capacity) this._count++;
    this._total++;
  }

  /** Ring slot of the line `back` places before the newest (0 = newest). */
  _slotBack(back) {
    return (this._next - 1 - back + this._capacity * 2) % this._capacity;
  }

  /**
   * Per-bin maximum of the stored lines of group `group` at scale `k`.
   * Empty when none of the group's lines are stored.
   *
   * @param {number} group  Absolute group number, floor(n / k).
   * @param {number} k
   * @returns {number[]}
   */
  groupBins(group, k) {
    const oldest = this._total - this._count;                 // absolute number of the oldest stored line
    const first  = Math.max(group * k, oldest);
    const last   = Math.min(group * k + k - 1, this._total - 1);
    const acc    = [];
    for (let n = first; n <= last; n++) foldMax(acc, this._lines[this._slotBack(this._total - 1 - n)]);
    return acc;
  }

  /**
   * True when the newest line is the first of its group at scale `k`
   * (n mod k == 0): the renderer scrolls only then.
   * @param {number} k
   */
  newestStartsGroup(k) {
    return this._total > 0 && (this._total - 1) % k === 0;
  }

  /**
   * The incremental render of the newest line into an existing RGBA buffer
   * (call after `push`): scroll one row down when the line starts a group,
   * then paint row 0 from the group's lines so far.
   *
   * @param {Uint8ClampedArray|Uint8Array} out  RGBA buffer, `width` pixels per row.
   * @param {number} width
   * @param {number} k
   */
  paintNewest(out, width, k) {
    if (this._total === 0) return;
    if (this.newestStartsGroup(k)) out.copyWithin(width * RGBA_STRIDE, 0);
    paintRow(this.groupBins(Math.floor((this._total - 1) / k), k), width, out, 0, this._lut);
  }

  /**
   * Repaints the stored lines, newest group at row 0, into a fresh RGBA buffer.
   * Rows below the stored history are black and opaque (as at start-up).
   * A zero width or height returns an empty buffer and touches nothing.
   *
   * @param {number} width
   * @param {number} height
   * @param {number} [k=1]  Lines per row, one of VALID_LINES_PER_ROW.
   * @returns {Uint8ClampedArray}
   */
  paint(width, height, k = DEFAULT_LINES_PER_ROW) {
    if (width <= 0 || height <= 0) return new Uint8ClampedArray(0);
    const out = new Uint8ClampedArray(width * height * RGBA_STRIDE);
    // Black, fully opaque everywhere; stored rows overwrite below.
    for (let i = RGBA_STRIDE - 1; i < out.length; i += RGBA_STRIDE) out[i] = OPAQUE;
    if (this._count === 0) return out;

    const newestGroup = Math.floor((this._total - 1) / k);
    const oldestGroup = Math.floor((this._total - this._count) / k);
    const rows = Math.min(height, newestGroup - oldestGroup + 1);
    for (let row = 0; row < rows; row++) {
      paintRow(this.groupBins(newestGroup - row, k), width, out, row * width * RGBA_STRIDE, this._lut);
    }
    return out;
  }

  /**
   * Row indices (0 = newest) of the cycle markers within `height` rows (D4):
   * the row holding the first line that arrived in a new 15 s slot, for each
   * pair of consecutive stored lines whose slots differ. Ascending. Empty at
   * scale 1. A stall in arrivals gives one marker, not one per missed slot.
   *
   * @param {number} height
   * @param {number} k
   * @returns {number[]}
   */
  markerRows(height, k) {
    const rows = [];
    if (k <= 1 || height <= 0 || this._count < 2) return rows;
    const newestGroup = Math.floor((this._total - 1) / k);
    const slotOf = (back) => Math.floor(this._times[this._slotBack(back)] / CYCLE_MS);
    for (let back = 0; back < this._count - 1; back++) {
      const n   = this._total - 1 - back;                     // absolute number of the newer line
      const row = newestGroup - Math.floor(n / k);
      if (row >= height) break;
      if (slotOf(back) !== slotOf(back + 1) && rows[rows.length - 1] !== row) rows.push(row);
    }
    return rows;
  }
}
