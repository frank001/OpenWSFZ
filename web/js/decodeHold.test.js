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

test('FR-126: nothing is held with the pointer away, and nothing is held on a touch device', () => {
  const { hold } = make();
  hold.setQsoState('WaitReport');
  assert.equal(hold.offer('b1', 4, 0), false, 'pointer not over the list');

  const touch = make(true);
  touch.hold.setQsoState('WaitReport');
  touch.hold.setPointerOver(true);
  assert.equal(touch.hold.offer('b1', 4, 0), false, 'a tap does not hover');
});
