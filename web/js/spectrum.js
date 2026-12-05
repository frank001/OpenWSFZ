/**
 * Live scrolling waterfall renderer for the spectrum display.
 *
 * Data flow: WebSocket "spectrum" event → WaterfallRenderer.render(bins)
 *
 * Canvas layout:
 *   - X axis: frequency, left (0 Hz) to right (~3000 Hz)
 *   - Y axis: time, top (most recent) to bottom (oldest)
 *   - Pixel intensity: signal strength (0 = noise floor, 255 = peak)
 *
 * @module spectrum
 */

import { WaterfallHistory, normaliseLinesPerRow, DEFAULT_LINES_PER_ROW } from './waterfallHistory.js';
import { createTokenReader, readWaterfallStops } from './paletteTokens.js';

const MAX_FREQ_HZ = 3000;
const TICK_FREQS  = [500, 1000, 1500, 2000, 2500, 3000];


/**
 * Scrolling waterfall renderer backed by a raw ImageData pixel buffer.
 *
 * Designed to be instantiated once and reused across resize events.
 * Call `resize()` whenever the canvas dimensions change.
 */
export class WaterfallRenderer {
  /** @param {HTMLCanvasElement} canvas */
  constructor(canvas) {
    this._canvas    = canvas;
    this._ctx       = canvas.getContext('2d');
    this._imageData = null;
    // Raw spectrum lines (FR-086): the pixel buffer is derived from these, so a resize repaints
    // them exactly instead of losing them with the buffer.
    this._history   = new WaterfallHistory();
    // The canvas colours are CSS tokens (FR-146), so a palette changes them too.
    this._token     = createTokenReader();
    this._history.setStops(readWaterfallStops(this._token));
    // Back buffer — all compositing happens here; visible canvas receives one
    // atomic drawImage() per logical frame, eliminating intermediate states.
    this._offscreen = null;
    this._offCtx    = null;
    // Task 5.1 — RX and TX cursor positions in Hz; initialised to 1500 each.
    this._rxHz = 1500;
    this._txHz = 1500;
    // Time scale (FR-110): spectrum lines combined into one pixel row.
    this._linesPerRow = DEFAULT_LINES_PER_ROW;
    this._resize();
  }

  // ── Public cursor API (Tasks 5.2) ────────────────────────────────────────

  /**
   * Set the RX audio frequency cursor position and redraw immediately.
   * @param {number} hz  Target frequency in Hz (0–3000).
   */
  setRxHz(hz) {
    this._rxHz = hz;
    // Re-composite from the clean pixel buffer so no ghost lines accumulate.
    this._flushToCanvas();
  }

  /**
   * Set the TX audio frequency cursor position and redraw immediately.
   * @param {number} hz  Target frequency in Hz (0–3000).
   */
  setTxHz(hz) {
    this._txHz = hz;
    // Re-composite from the clean pixel buffer so no ghost lines accumulate.
    this._flushToCanvas();
  }

  /**
   * The palette changed (FR-146): read the tokens again, rebuild the colour table and repaint.
   */
  refreshPalette() {
    this._token = createTokenReader();
    this._history.setStops(readWaterfallStops(this._token));
    this._resize();
  }

  /**
   * Rebuild the internal pixel buffer to match the current canvas size.
   * Must be called after any change to canvas CSS dimensions.
   */
  resize() {
    this._resize();
  }

  /** The current time scale: spectrum lines per pixel row. */
  get linesPerRow() { return this._linesPerRow; }

  /** Physical pixel rows of the waterfall canvas (0 while the panel is collapsed). */
  get rows() { return this._imageData ? this._canvas.height : 0; }

  /**
   * Change the time scale (FR-110) and repaint from the stored raw lines, as a
   * resize does. An invalid value is taken as 1.
   * @param {number} k  One of 1, 2, 3, 4, 6.
   */
  setLinesPerRow(k) {
    const next = normaliseLinesPerRow(k);
    if (next === this._linesPerRow) return;
    this._linesPerRow = next;
    if (!this._imageData) return;
    this._imageData.data.set(this._history.paint(this._canvas.width, this._canvas.height, next));
    this._flushToCanvas();
  }

  /**
   * Render one spectrum line (FR-110): at the current scale it scrolls the
   * waterfall one row only when it starts a new group of lines, otherwise it
   * folds into the top row's per-bin maximum.
   *
   * @param {number[]} bins  Array of OutputBinCount integers, each in [0, 255].
   * @param {number} [nowMs=Date.now()]  Arrival time of the line, for the cycle markers.
   */
  render(bins, nowMs = Date.now()) {
    // Remember the line first, even while the pixel buffer is unavailable (zero-size panel).
    this._history.push(bins, nowMs);
    if (!this._imageData) return;

    // Scroll when the line starts a group, then paint row 0: the same code the property test checks
    // against a repaint (waterfallHistory.js).
    this._history.paintNewest(this._imageData.data, this._canvas.width, this._linesPerRow);

    // Composite onto back buffer then blit — single write to the visible canvas.
    this._flushToCanvas();
  }

  // ── Private ──────────────────────────────────────────────────────────────

  _resize() {
    const { width, height } = this._canvas.getBoundingClientRect();
    const dpr = devicePixelRatio;
    const w   = Math.round(width  * dpr);
    const h   = Math.round(height * dpr);

    // A collapsed panel (zero width or height) is ignored: assigning canvas.width/height clears the
    // canvas, so touching anything here would lose the history. The buffers stay as they are and the
    // next real size repaints (FR-086).
    if (w === 0 || h === 0) return;

    // Unchanged size: nothing to rebuild.
    if (this._imageData && w === this._canvas.width && h === this._canvas.height) return;

    this._canvas.width  = w;
    this._canvas.height = h;

    // Rebuild the pixel buffer from the stored lines (newest at the top, black below them).
    this._imageData = this._ctx.createImageData(w, h);
    this._imageData.data.set(this._history.paint(w, h, this._linesPerRow));

    // Back buffer — always matches visible canvas dimensions.
    this._offscreen = new OffscreenCanvas(w, h);
    this._offCtx    = this._offscreen.getContext('2d');

    // Task 5.5 — flush the repainted canvas (with cursors) immediately after resize
    // so the correct state appears before the next spectrum render() call arrives.
    this._flushToCanvas();
  }

  /**
   * Composite waterfall pixels, frequency axis, and cursor lines onto the
   * off-screen back buffer, then blit to the visible canvas in a single
   * drawImage() call.  This is the only place that writes to this._ctx,
   * ensuring the visible canvas never shows a partially-composited frame.
   */
  _flushToCanvas() {
    if (!this._offCtx) return;

    // 1. Waterfall pixels → back buffer.
    this._offCtx.putImageData(this._imageData, 0, 0);

    // 2. Cycle markers (compressed scales only) → back buffer, under the axis and the cursors.
    this._drawCycleMarkers(this._offCtx);

    // 3. Frequency axis → back buffer.
    this._drawFrequencyAxis(this._offCtx);

    // 4. Cursor lines → back buffer.
    // Task 5.4 — drawn on top of waterfall and axis ticks.
    this._drawCursors(this._offCtx);

    // 5. Single atomic blit to the visible canvas — no intermediate states.
    this._ctx.drawImage(this._offscreen, 0, 0);
  }

  /**
   * FR-110 — one horizontal line at the top edge of each row that holds the first line of a new
   * 15 s slot (by arrival time). None at scale 1.
   * @param {CanvasRenderingContext2D|OffscreenCanvasRenderingContext2D} ctx
   */
  _drawCycleMarkers(ctx) {
    if (this._linesPerRow <= 1) return;
    const rows = this._history.markerRows(this._canvas.height, this._linesPerRow);
    if (rows.length === 0) return;
    const thickness = Math.max(1, Math.round(devicePixelRatio));   // 1 CSS pixel
    ctx.save();
    ctx.fillStyle = this._token('--color-wf-cycle-marker');
    for (const row of rows) ctx.fillRect(0, row, this._canvas.width, thickness);
    ctx.restore();
  }

  /**
   * Task 5.3 — Draw RX and TX cursor lines onto the supplied rendering context.
   *
   * Visual encoding:
   *   - RX ≠ TX → green line at RX position, red line at TX position
   *   - RX = TX → single yellow line at that position
   *
   * Lines span the full canvas height, are 1.5 px wide at 80% opacity so the
   * underlying waterfall remains readable through them.
   *
   * @param {CanvasRenderingContext2D|OffscreenCanvasRenderingContext2D} ctx
   */
  _drawCursors(ctx) {
    const w = this._canvas.width;
    const h = this._canvas.height;

    ctx.save();
    ctx.lineWidth = 1.5;

    if (this._rxHz === this._txHz) {
      // Single yellow line when RX and TX are at the same frequency.
      const x = Math.round(this._rxHz / MAX_FREQ_HZ * w);
      ctx.strokeStyle = this._token('--color-wf-cursor-both');
      ctx.beginPath();
      ctx.moveTo(x + 0.5, 0);
      ctx.lineTo(x + 0.5, h);
      ctx.stroke();
    } else {
      // Green line for RX.
      const xRx = Math.round(this._rxHz / MAX_FREQ_HZ * w);
      ctx.strokeStyle = this._token('--color-wf-cursor-rx');
      ctx.beginPath();
      ctx.moveTo(xRx + 0.5, 0);
      ctx.lineTo(xRx + 0.5, h);
      ctx.stroke();

      // Red line for TX.
      const xTx = Math.round(this._txHz / MAX_FREQ_HZ * w);
      ctx.strokeStyle = this._token('--color-wf-cursor-tx');
      ctx.beginPath();
      ctx.moveTo(xTx + 0.5, 0);
      ctx.lineTo(xTx + 0.5, h);
      ctx.stroke();
    }

    ctx.restore();
  }

  /**
   * @param {CanvasRenderingContext2D|OffscreenCanvasRenderingContext2D} ctx
   */
  _drawFrequencyAxis(ctx) {
    const w   = this._canvas.width;
    const h   = this._canvas.height;
    const dpr = devicePixelRatio;

    ctx.save();
    ctx.strokeStyle = this._token('--color-wf-axis-tick');
    ctx.fillStyle   = this._token('--color-wf-axis-label');
    ctx.font        = `${Math.round(9 * dpr)}px ui-monospace, monospace`;
    ctx.textAlign   = 'center';
    ctx.lineWidth   = 1;

    const labelY  = h - 4 * dpr;
    const tickTop = h - 14 * dpr;

    for (const freq of TICK_FREQS) {
      const x = Math.round(freq / MAX_FREQ_HZ * w);

      // Vertical tick.
      ctx.beginPath();
      ctx.moveTo(x + 0.5, tickTop);
      ctx.lineTo(x + 0.5, h);
      ctx.stroke();

      // Frequency label: "1k", "1.5k", "2k", etc.
      const label = freq % 1000 === 0
        ? `${freq / 1000}k`
        : `${freq / 1000}`;
      ctx.fillText(label, x, labelY);
    }

    ctx.restore();
  }
}
