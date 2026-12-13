// Run with: node --test web/js/decodeHold.test.js
// FR-126 (issue #314): the decode list holds new rows while pointed at during a QSO (T10).

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createDecodeHold, HOLD_CAP_MS } from './decodeHold.js';

function make(isTouch = false) {
  const released = [];
  const hold = createDecodeHold({ isTouch, onRelease: (b) => released.push(...b) });
  return { hold, released };
}

test('FR-126: during a QSO with the pointer over the list, batches are held with a count and inserted in order on leave', () => {
  const { hold, released } = make();
  hold.setQsoState('WaitReport');
  hold.setPointerOver(true);

  assert.equal(hold.offer('b1', 5, 1000), true);
  assert.equal(hold.offer('b2', 7, 2000), true);
  assert.equal(hold.offer('b3', 3, 3000), true);
  assert.equal(hold.count, 15, 'the badge counts rows');
  assert.deepEqual(released, []);

  hold.setPointerOver(false);
  assert.deepEqual(released, ['b1', 'b2', 'b3'], 'oldest first, so the newest ends on top');
  assert.equal(hold.count, 0);
});

test('FR-126: 15 s after the first held batch the rows are inserted even with the pointer still over the list', () => {
  const { hold, released } = make();
  hold.setQsoState('WaitRr73');
  hold.setPointerOver(true);
  hold.offer('b1', 2, 10000);
  hold.offer('b2', 2, 20000);

  hold.tick(10000 + HOLD_CAP_MS - 1);
  assert.deepEqual(released, []);
  hold.tick(10000 + HOLD_CAP_MS);
  assert.deepEqual(released, ['b1', 'b2']);
});

test('FR-126: the QSO returning to Idle releases the held rows', () => {
  const { hold, released } = make();
  hold.setQsoState('WaitReport');
  hold.setPointerOver(true);
  hold.offer('b1', 4, 0);

  hold.setQsoState('Idle');

  assert.deepEqual(released, ['b1']);
});

test('FR-126: nothing is held in Idle, with or without the pointer', () => {
  const { hold, released } = make();
  hold.setPointerOver(true);
  assert.equal(hold.offer('b1', 4, 0), false);
  hold.setPointerOver(false);
  assert.equal(hold.offer('b2', 4, 0), false);
  assert.deepEqual(released, []);
});

test('FR-126: nothing is held with the pointer away and no finger or sheet, and a touch device never holds on hover', () => {
  const { hold } = make();
  hold.setQsoState('WaitReport');
  assert.equal(hold.offer('b1', 4, 0), false, 'pointer not over the list');

  const touch = make(true);
  touch.hold.setQsoState('WaitReport');
  touch.hold.setPointerOver(true);
  assert.equal(touch.hold.offer('b1', 4, 0), false, 'a tap does not hover');
});

test('FR-127: on touch, rows are held while a finger is down on the list or a row sheet is open (M5)', () => {
  const { hold, released } = make(true);
  hold.setQsoState('WaitReport');
  hold.setFingerDown(true);
  assert.equal(hold.offer('b1', 3, 1000), true);
  assert.equal(hold.count, 3);

  hold.setSheetOpen(true);
  hold.setFingerDown(false);   // the tap that opened the sheet ends: the sheet keeps the hold
  assert.deepEqual(released, []);
  assert.equal(hold.offer('b2', 2, 2000), true);

  hold.setSheetOpen(false);     // the sheet closes with no finger down: released, in order
  assert.deepEqual(released, ['b1', 'b2']);
});

test('FR-127: the touch hold has the same 15 s cap and the same release at Idle', () => {
  const a = make(true);
  a.hold.setQsoState('WaitRr73');
  a.hold.setFingerDown(true);
  a.hold.offer('b1', 1, 5000);
  a.hold.tick(5000 + HOLD_CAP_MS);
  assert.deepEqual(a.released, ['b1']);

  const b = make(true);
  b.hold.setQsoState('WaitRr73');
  b.hold.setSheetOpen(true);
  b.hold.offer('b1', 1, 0);
  b.hold.setQsoState('Idle');
  assert.deepEqual(b.released, ['b1']);
  assert.equal(b.hold.offer('b2', 1, 0), false, 'nothing is held in Idle even with a sheet open');
});
