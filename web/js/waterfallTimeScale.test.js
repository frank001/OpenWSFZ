/**
 * Tests for the waterfall time scale (FR-110, spec waterfall-time-scale), DOM-free.
 * Run with: node --test web/js/waterfallTimeScale.test.js
 * No dependencies, no clock, no sleeps: arrival times are fed in as numbers (TESTING_STRATEGY.md section 11).
 */

import { test } from 'node:test';
import assert    from 'node:assert/strict';
import {
  HISTORY_LINES, MAX_ROWS, MAX_LINES_PER_ROW, VALID_LINES_PER_ROW, CYCLE_MS,
  colormap, normaliseLinesPerRow, WaterfallHistory,
} from './waterfallHistory.js';
import { STORAGE_KEY, readStoredLinesPerRow, writeStoredLinesPerRow, historySpanText } from './waterfallScale.js';

const OPAQUE  = 255;
const LINE_MS = 171;   // one line period for the synthetic arrival times (rounded; only slot changes matter)

/** Small deterministic PRNG (mulberry32): seeded, never reads the clock. */
function rng(seed) {
  let a = seed >>> 0;
  return () => {
    a = (a + 0x6D2B79F5) >>> 0;
    let t = a;
    t = Math.imul(t ^ (t >>> 15), t | 1);
    t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
    return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
  };
}

function pixelAt(rgba, w, x, row) {
  const o = (row * w + x) * 4;
  return [rgba[o], rgba[o + 1], rgba[o + 2], rgba[o + 3]];
}
const colourOf  = (v) => [...colormap(v), OPAQUE];
const sameBytes = (a, b) => a.length === b.length
  && Buffer.compare(Buffer.from(a.buffer, a.byteOffset, a.length), Buffer.from(b.buffer, b.byteOffset, b.length)) === 0;

/** A line of `len` bins all equal to `v` (bin identity is irrelevant where only the maximum matters). */
const flat = (v, len = 4) => new Array(len).fill(v);

// ── 3.1 The property test ───────────────────────────────────────────────────────────────────────────────

/**
 * Drives one history and one incremental pixel buffer with a seeded random sequence of lines, scale
 * changes and canvas sizes, and requires the incremental buffer to equal `paint()` byte for byte after
 * every step. Canvas heights keep `height x k <= capacity` (the design limit, see WaterfallHistory).
 * Returns what it covered, so the caller can state it (HK-022).
 */
function runProperty({ seed, capacity, steps, widthMax, binsMax, heightFor }) {
  const rand = rng(seed);
  const hist = new WaterfallHistory(capacity);
  let k = 1;
  let w = 1 + Math.floor(rand() * widthMax);
  let h = heightFor(k, rand);
  let buf = hist.paint(w, h, k);
  let wraps = 0, scaleChanges = 0, resizes = 0, compared = 0;
  let timeMs = 1_000_000;

  for (let step = 0; step < steps; step++) {
    const r = rand();
    if (r < 0.02) {                                   // change of scale: repaint from the raw lines
      k = VALID_LINES_PER_ROW[Math.floor(rand() * VALID_LINES_PER_ROW.length)];
      h = Math.min(h, Math.floor(capacity / k));
      buf = hist.paint(w, h, k);
      scaleChanges++;
    } else if (r < 0.04) {                            // change of size: repaint from the raw lines
      w = 1 + Math.floor(rand() * widthMax);
      h = Math.min(heightFor(k, rand), Math.floor(capacity / k));
      buf = hist.paint(w, h, k);
      resizes++;
    } else {                                          // a line arrives: the incremental path
      const len  = 1 + Math.floor(rand() * binsMax);
      const bins = Array.from({ length: len }, () => Math.floor(rand() * 256));
      const evicts = hist.length === capacity;
      timeMs += LINE_MS + Math.floor(rand() * 3);
      hist.push(bins, timeMs);
      if (evicts) wraps++;                            // this push evicted a line: the ring has wrapped
      hist.paintNewest(buf, w, k);
    }
    const expected = hist.paint(w, h, k);
    assert.ok(sameBytes(buf, expected),
      `seed ${seed}: incremental differs from paint at step ${step} (k=${k}, ${w}x${h}, total=${hist.total})`);
    compared++;
  }
  return { compared, wraps, scaleChanges, resizes, total: hist.total };
}

test('3.1a property: incremental == paint after every step, small ring, many wrap-arounds', () => {
  for (const seed of [20261128, 7, 99]) {
    const cap = 6 * 40;                                // 240 lines = 40 rows at the largest scale
    const res = runProperty({
      seed, capacity: cap, steps: 6000, widthMax: 17, binsMax: 24,
      heightFor: (k, rand) => 1 + Math.floor(rand() * Math.floor(cap / k)),
    });
    assert.ok(res.wraps >= 10, `only ${res.wraps} wrap-arounds`);
    assert.ok(res.scaleChanges > 20 && res.resizes > 20, 'scale/size changes not exercised');
    console.log(`  property small ring seed=${seed}: steps=${res.compared} wraps=${res.wraps} scaleChanges=${res.scaleChanges} resizes=${res.resizes} lines=${res.total}`);
  }
});

test('3.1b property: incremental == paint after every step, the real HISTORY_LINES ring, past wrap-around, tall canvas', () => {
  const seed = 20261128;
  const res = runProperty({
    seed, capacity: HISTORY_LINES, steps: HISTORY_LINES + 3000, widthMax: 5, binsMax: 6,
    // mostly short canvases, sometimes the full 2,048 rows (limited to capacity / k at the larger scales)
    heightFor: (k, rand) => rand() < 0.15 ? MAX_ROWS : 1 + Math.floor(rand() * 100),
  });
  assert.ok(res.wraps >= 1, 'the ring never wrapped');
  assert.ok(res.total > HISTORY_LINES, 'fewer lines than HISTORY_LINES');
  console.log(`  property real ring seed=${seed}: steps=${res.compared} wraps=${res.wraps} scaleChanges=${res.scaleChanges} resizes=${res.resizes} lines=${res.total}`);
});

// ── 3.2 Scenarios ───────────────────────────────────────────────────────────────────────────────────────

test('3.2a the top row fills before scrolling: lines 600..605 at k=6, scroll only at 600', () => {
  const w = 2, h = 4, k = 6;
  const hist = new WaterfallHistory();
  const buf = new Uint8ClampedArray(w * h * 4);
  for (let i = 0; i < 600; i++) { hist.push(flat(1, w), 0); hist.paintNewest(buf, w, k); }
  assert.equal(hist.total, 600);
  // Line 600 starts group 100: the old top row must move down one row, and row 0 is the line alone.
  hist.push(flat(50, w), 0);
  assert.equal(hist.newestStartsGroup(k), true);
  const oldTop = pixelAt(buf, w, 0, 0);
  hist.paintNewest(buf, w, k);
  assert.deepEqual(pixelAt(buf, w, 0, 1), oldTop, 'the old top row moved down at line 600');
  assert.deepEqual(pixelAt(buf, w, 0, 0), colourOf(50));
  let max = 50;
  for (const [i, v] of [[601, 20], [602, 90], [603, 10], [604, 70], [605, 5]]) {
    hist.push(flat(v, w), 0);
    assert.equal(hist.newestStartsGroup(k), false, `line ${i} must not scroll`);
    const keep = pixelAt(buf, w, 0, 1);
    hist.paintNewest(buf, w, k);
    max = Math.max(max, v);
    assert.deepEqual(pixelAt(buf, w, 0, 1), keep, `row 1 untouched at line ${i}`);
    assert.deepEqual(pixelAt(buf, w, 0, 0), colourOf(max), `top row is the max so far at line ${i}`);
  }
  hist.push(flat(3, w), 0);                            // line 606 starts group 101: scroll again
  assert.equal(hist.newestStartsGroup(k), true);
});

test('3.2b a brief weak signal stays visible: 200 against 10 at k=4 paints as 200', () => {
  const hist = new WaterfallHistory();
  const withBin300 = (v) => { const a = new Array(512).fill(10); a[300] = v; return a; };
  for (const v of [10, 200, 10, 10]) hist.push(withBin300(v), 0);
  const rgba = hist.paint(512, 1, 4);
  assert.deepEqual(pixelAt(rgba, 512, 300, 0), colourOf(200));
  assert.deepEqual(pixelAt(rgba, 512, 299, 0), colourOf(10));
});

test('3.2c round trip between scales restores the buffer; a resize away and back too; same size is the same buffer', () => {
  const rand = rng(5);
  const hist = new WaterfallHistory();
  for (let i = 0; i < 5000; i++) hist.push(Array.from({ length: 16 }, () => Math.floor(rand() * 256)), i * LINE_MS);
  const before = hist.paint(30, 100, 3);
  hist.paint(30, 100, 6);                              // to another scale ...
  assert.ok(sameBytes(hist.paint(30, 100, 3), before), 'back at k=3 equals the buffer before');
  hist.paint(17, 40, 3);                               // a different size ...
  assert.ok(sameBytes(hist.paint(30, 100, 3), before), 'back at the same size equals the buffer before');
  const atOne = hist.paint(30, 100, 1);
  hist.paint(30, 100, 6);
  assert.ok(sameBytes(hist.paint(30, 100, 1), atOne), '1 -> 6 -> 1');
});

// ── 3.3 Markers ─────────────────────────────────────────────────────────────────────────────────────────

/** Pushes `seconds` of lines at a steady interval starting at `startMs`; returns the history. */
function steadyHistory(startMs, seconds, intervalMs = 170) {
  const hist = new WaterfallHistory();
  const end = startMs + seconds * 1000;
  for (let t = startMs; t < end; t += intervalMs) hist.push(flat(5), t);
  return hist;
}

test('3.3a one marker per 15 s boundary over 60 s at k=6: 4 or 5, about 15 rows apart', () => {
  const hist = steadyHistory(10 * CYCLE_MS + 4000, 60);     // starts 4 s into a slot
  const rows = hist.markerRows(2048, 6);
  assert.ok(rows.length === 4 || rows.length === 5, `markers: ${rows.length}`);
  for (let i = 1; i < rows.length; i++) {
    const gap = rows[i] - rows[i - 1];
    assert.ok(gap >= 14 && gap <= 16, `gap ${gap} (15 s / (6 x 0.17 s) is about 14.7 rows)`);
  }
});

test('3.3b no markers at k=1, and none below the canvas', () => {
  const hist = steadyHistory(10 * CYCLE_MS + 4000, 60);
  assert.deepEqual(hist.markerRows(2048, 1), []);
  const rows = hist.markerRows(20, 6);
  assert.ok(rows.length > 0 && rows.every((r) => r < 20));
});

test('3.3c the marker sits in the row of the first line of the new slot', () => {
  const hist = new WaterfallHistory();
  const boundary = 100 * CYCLE_MS;
  // 14 lines before the boundary, then absolute line 14 is the first of the new slot, then 9 more.
  for (let i = 0; i < 14; i++) hist.push(flat(5), boundary - (14 - i) * 170);
  for (let i = 0; i < 10; i++) hist.push(flat(5), boundary + i * 170);
  assert.equal(hist.total, 24);
  const k = 4;
  const newestGroup = Math.floor(23 / k);                   // 5
  const expectedRow = newestGroup - Math.floor(14 / k);     // line 14 is in group 3 -> row 2
  assert.deepEqual(hist.markerRows(100, k), [expectedRow]);
});

test('3.3d a stall in arrivals gives one marker, not one per missed slot', () => {
  const hist = new WaterfallHistory();
  const t0 = 50 * CYCLE_MS + 1000;
  for (let i = 0; i < 12; i++) hist.push(flat(5), t0 + i * 170);
  const resume = t0 + 5 * CYCLE_MS;                         // five slots later
  for (let i = 0; i < 12; i++) hist.push(flat(5), resume + i * 170);
  assert.equal(hist.markerRows(100, 2).length, 1);
});

// ── 3.4 Normalisation, storage, hover text ──────────────────────────────────────────────────────────────

test('3.4 normaliseLinesPerRow: the five scales pass, everything else is 1', () => {
  for (const k of VALID_LINES_PER_ROW) {
    assert.equal(normaliseLinesPerRow(k), k);
    assert.equal(normaliseLinesPerRow(String(k)), k);       // what storage and a <select> return
  }
  for (const bad of ['5', '0', '', null, undefined, 'abc', 7, -1, NaN, 5, 0, ' 4', '4.0', [4], {}, true]) {
    assert.equal(normaliseLinesPerRow(bad), 1, `value ${String(bad)}`);
  }
});

test('3.4b storage: a throwing storage reads as 1 and writes nothing; invalid stored values read as 1', () => {
  const store = new Map();
  const ok = () => ({ getItem: (key) => (store.has(key) ? store.get(key) : null), setItem: (key, v) => store.set(key, v) });
  const boom = () => { throw new Error('SecurityError'); };
  const throwsOnUse = () => ({ getItem: boom, setItem: boom });

  assert.equal(readStoredLinesPerRow(ok), 1, 'missing');
  assert.equal(store.size, 0, 'nothing written back by a read');
  assert.equal(writeStoredLinesPerRow(ok, 4), true);
  assert.equal(store.get(STORAGE_KEY), '4');
  assert.equal(readStoredLinesPerRow(ok), 4);
  store.set(STORAGE_KEY, '5');
  assert.equal(readStoredLinesPerRow(ok), 1, 'invalid');
  assert.equal(readStoredLinesPerRow(boom), 1, 'the accessor throws');
  assert.equal(readStoredLinesPerRow(throwsOnUse), 1, 'the methods throw');
  assert.equal(writeStoredLinesPerRow(boom, 4), false);
  assert.equal(writeStoredLinesPerRow(throwsOnUse, 4), false);
  assert.equal(STORAGE_KEY, 'owsfz.waterfall.linesPerRow');
});

test('3.4c hover text: rows x k x 0.1707 s as minutes and seconds', () => {
  assert.equal(historySpanText(300, 1), '51 s');            // 300 x 0.1707 = 51.2
  assert.equal(historySpanText(300, 6), '5 min 7 s');       // 307.3 s
  assert.equal(historySpanText(0, 6), '0 s');
});

// ── 3.5 Capacity ────────────────────────────────────────────────────────────────────────────────────────

test('3.5 history capacity: 12,288 lines fill 2,048 rows at k=6; one fewer leaves the oldest row partial; below it black', () => {
  assert.equal(HISTORY_LINES, MAX_ROWS * MAX_LINES_PER_ROW);
  assert.equal(HISTORY_LINES, 12288);
  const w = 1, k = 6;
  const make = (n) => {
    const hist = new WaterfallHistory();
    for (let i = 0; i < n; i++) hist.push([1 + (i % 250)], 0);   // never 0, so a painted row is never black
    return hist;
  };
  const isBlack = (rgba, row) => { const p = pixelAt(rgba, w, 0, row); return p[0] === 0 && p[1] === 0 && p[2] === 0; };

  const full = make(HISTORY_LINES).paint(w, MAX_ROWS, k);
  for (let row = 0; row < MAX_ROWS; row++) assert.equal(isBlack(full, row), false, `row ${row}`);

  const short = make(HISTORY_LINES - 1).paint(w, MAX_ROWS, k);   // the oldest row holds 5 of its 6 lines (or the newest is partial)
  assert.equal(isBlack(short, MAX_ROWS - 1), false, 'the oldest row is partly painted, not black');

  const tall = make(HISTORY_LINES).paint(w, MAX_ROWS + 5, k);
  assert.equal(isBlack(tall, MAX_ROWS - 1), false);
  for (let row = MAX_ROWS; row < MAX_ROWS + 5; row++) assert.equal(isBlack(tall, row), true, `row ${row} below the history`);
});
