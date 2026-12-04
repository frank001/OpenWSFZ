// Run with: node --test web/js/phoneLayout.test.js
// FR-127 (issue #309): the phone layout and touch logic, no browser (tests 1.1 to 1.3, 1.5, 1.6).

import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  PORTRAIT_QUERY, LANDSCAPE_QUERY, phoneLayout, isTouchPointer, isTap, tapToHz,
  waterfallSheetActions, rowSheetActions, readCollapsed, writeCollapsed, waterfallToggleAnchor,
  backdropShouldClose, SHEET_OPEN_GRACE_MS,
  WATERFALL_COLLAPSED_KEY, defaultWaterfallCollapsed, defaultTranscriptCollapsed,
} from './phoneLayout.js';

/** A matchMedia stub that answers from a set of matching queries. */
const mm = (...matching) => (q) => ({ matches: matching.includes(q) });

test('FR-127: the landscape query needs a coarse pointer, so a short desktop window stays desktop (D1)', () => {
  assert.match(LANDSCAPE_QUERY, /\(pointer: coarse\)/);
  assert.match(LANDSCAPE_QUERY, /\(max-height: 500px\)/);
  assert.match(LANDSCAPE_QUERY, /\(orientation: landscape\)/);
  assert.equal(PORTRAIT_QUERY, '(max-width: 600px)');
});

test('FR-127: the phone layout helper answers portrait, landscape or none', () => {
  assert.equal(phoneLayout(mm(PORTRAIT_QUERY)), 'portrait');
  assert.equal(phoneLayout(mm(LANDSCAPE_QUERY)), 'landscape');
  assert.equal(phoneLayout(mm()), null, 'a desktop window (also a short one with a mouse: the landscape query did not match)');
  assert.equal(phoneLayout(() => { throw new Error('no matchMedia'); }), null);
});

test('FR-127: touch follows the pointer type, never the width (D2)', () => {
  assert.equal(isTouchPointer('touch'), true);
  assert.equal(isTouchPointer('mouse'), false);
  assert.equal(isTouchPointer('pen'), false);
  assert.equal(isTouchPointer(undefined), false);
});

test('FR-127: a touch under 10 px and under 500 ms is a tap; a drag, a long press and a mouse click are not (D3)', () => {
  const touch = { pointerType: 'touch', dx: 2, dy: 3, ms: 120 };
  assert.equal(isTap(touch), true);
  assert.equal(isTap({ ...touch, dx: 10, dy: 0 }), false, 'a drag of 10 px');
  assert.equal(isTap({ ...touch, dx: 0, dy: -30 }), false, 'a scroll');
  assert.equal(isTap({ ...touch, ms: 500 }), false, 'a long press');
  assert.equal(isTap({ ...touch, pointerType: 'mouse' }), false, 'a mouse click is the desktop no-op');
});

test('FR-127: the tap converts to the audio frequency like the desktop, clamped to 0..3000 Hz', () => {
  assert.equal(tapToHz(0, 400), 0);
  assert.equal(tapToHz(200, 400), 1500);
  assert.equal(tapToHz(400, 400), 3000);
  assert.equal(tapToHz(900, 400), 3000);
  assert.equal(tapToHz(-5, 400), 0);
  assert.equal(tapToHz(10, 0), 0);
});

test('FR-127: the waterfall sheet sets RX, TX or both and passes Hold TX Freq through, on and off', () => {
  for (const hold of [false, true]) {
    const [rx, tx, both] = waterfallSheetActions(1800, 1500, 1200, hold);
    assert.deepEqual([rx.rxHz, rx.txHz, rx.holdTxFreq], [1800, 1200, hold]);
    assert.deepEqual([tx.rxHz, tx.txHz, tx.holdTxFreq], [1500, 1800, hold]);
    assert.deepEqual([both.rxHz, both.txHz, both.holdTxFreq], [1800, 1800, hold]);
  }
  assert.deepEqual(waterfallSheetActions(1, 2, 3, false).map(a => a.label), ['Set RX', 'Set TX', 'Set both']);
});

test('FR-127: the row sheet has only the actions the row has on desktop; a row with none gets no sheet', () => {
  assert.deepEqual(rowSheetActions({ cq: true, partner: false, responder: false }).map(a => a.id), ['answer'], 'a CQ row');
  assert.deepEqual(rowSheetActions({ cq: false, partner: true, responder: false }).map(a => a.id), ['answer'], 'a row to us');
  assert.deepEqual(rowSheetActions({ cq: false, partner: true, responder: true }).map(a => a.id), ['answer', 'select'], 'a responder row');
  assert.deepEqual(rowSheetActions({ cq: false, partner: false, responder: false }), [], 'a row with no action');
});

test('FR-127: the waterfall collapse state is stored and restored, and works when storage throws', () => {
  const store = new Map();
  const storage = { getItem: (k) => store.get(k) ?? null, setItem: (k, v) => store.set(k, v) };
  assert.equal(readCollapsed(storage, WATERFALL_COLLAPSED_KEY, true), true, 'the default when nothing is stored');
  writeCollapsed(storage, WATERFALL_COLLAPSED_KEY, false);
  assert.equal(readCollapsed(storage, WATERFALL_COLLAPSED_KEY, true), false);
  writeCollapsed(storage, WATERFALL_COLLAPSED_KEY, true);
  assert.equal(readCollapsed(storage, WATERFALL_COLLAPSED_KEY, false), true);

  const throwing = { getItem() { throw new Error('blocked'); }, setItem() { throw new Error('blocked'); } };
  assert.equal(readCollapsed(throwing, WATERFALL_COLLAPSED_KEY, true), true);
  assert.doesNotThrow(() => writeCollapsed(throwing, WATERFALL_COLLAPSED_KEY, false));
  assert.equal(readCollapsed(undefined, WATERFALL_COLLAPSED_KEY, false), false);
});

test('FR-127: the waterfall starts open in portrait and closed in landscape; the transcript starts closed', () => {
  assert.equal(defaultWaterfallCollapsed('portrait'), false);
  assert.equal(defaultWaterfallCollapsed('landscape'), true);
  assert.equal(defaultTranscriptCollapsed(), true);
});

test('FR-127: the sheet survives the compatibility click that follows the tap that opened it, and a later backdrop click closes it', () => {
  // A real touch tap: pointerup opens the sheet, then the browser delivers a click at the same spot,
  // which lands on the new backdrop. Model the page's backdrop handler with the pure rule it uses.
  let open = false;
  const openedAt = 10_000;
  open = true;                                                      // pointerup: the sheet opens
  const clickOnBackdrop = (nowMs) => { if (backdropShouldClose(openedAt, nowMs)) open = false; };

  clickOnBackdrop(openedAt + 5);                                    // the compatibility click, milliseconds later
  assert.equal(open, true, 'the sheet is still open after the click of the opening tap');

  clickOnBackdrop(openedAt + SHEET_OPEN_GRACE_MS - 1);
  assert.equal(open, true);
  clickOnBackdrop(openedAt + SHEET_OPEN_GRACE_MS);                  // a deliberate tap outside, later
  assert.equal(open, false, 'a later tap on the backdrop cancels');
});

test('FR-127: the waterfall toggle sits in the header in landscape and above the waterfall in portrait (D6)', () => {
  assert.equal(waterfallToggleAnchor('landscape'), '#status-bar nav');
  assert.equal(waterfallToggleAnchor('portrait'), '#waterfall-panel');
});
