/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { changedSetting } from './settingsLogic.js';

test('FR-137: T15: no ptt key when the PTT fields are unchanged; the key when one changed', () => {
  const loaded = { method: 'CatCommand', serialPort: 'COM7', serialLine: 'Rts', leadTimeMs: 50, tailTimeMs: 50, watchdogTimeoutMs: 20000 };
  assert.ok(!('ptt' in changedSetting('ptt', loaded, { ...loaded })));
  for (const key of Object.keys(loaded)) {
    const current = { ...loaded, [key]: typeof loaded[key] === 'number' ? loaded[key] + 1 : 'x' };
    assert.deepEqual(changedSetting('ptt', loaded, current), { ptt: current }, key);
  }
});

test('FR-134: an unchanged setting is not posted, a changed one is', () => {
  assert.deepEqual(changedSetting('transmitAllowed', true, true), {});
  assert.deepEqual(changedSetting('transmitAllowed', false, false), {});
  assert.deepEqual(changedSetting('transmitAllowed', true, false), { transmitAllowed: false });
  assert.deepEqual(changedSetting('transmitAllowed', false, true), { transmitAllowed: true });
});
