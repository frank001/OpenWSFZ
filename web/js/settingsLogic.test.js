/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { changedSetting } from './settingsLogic.js';

test('FR-134: an unchanged setting is not posted, a changed one is', () => {
  assert.deepEqual(changedSetting('transmitAllowed', true, true), {});
  assert.deepEqual(changedSetting('transmitAllowed', false, false), {});
  assert.deepEqual(changedSetting('transmitAllowed', true, false), { transmitAllowed: false });
  assert.deepEqual(changedSetting('transmitAllowed', false, true), { transmitAllowed: true });
});
