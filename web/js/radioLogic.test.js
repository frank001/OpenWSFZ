// Run with: node --test web/js/radioLogic.test.js
// FR-122 (issue #252 step 2): the pure logic of the Radio window and its button (T-S9).

import { test } from 'node:test';
import assert from 'node:assert/strict';
import {
  radioButtonState, strengthToSUnits, powerLimits, visibleTabs, bannerText,
  RADIO_BUTTON_DISABLED_REASON,
} from './radioLogic.js';

test('FR-122: the S-unit conversion reads -54 as S0, -6 as S8, 0 as S9 and 20 as S9+20', () => {
  assert.equal(strengthToSUnits(-54), 'S0');
  assert.equal(strengthToSUnits(-6), 'S8');
  assert.equal(strengthToSUnits(0), 'S9');
  assert.equal(strengthToSUnits(20), 'S9+20');
});

test('FR-122: a value below -54 is S0, a missing reading is empty, and nothing is range-checked', () => {
  assert.equal(strengthToSUnits(-80), 'S0');
  assert.equal(strengthToSUnits(-300), 'S0');
  assert.equal(strengthToSUnits(null), '');
  assert.equal(strengthToSUnits(undefined), '');
  assert.equal(strengthToSUnits(Number.NaN), '');
  assert.equal(strengthToSUnits(-32), 'S3');
});

test('FR-122: the Radio button is enabled only for CAT enabled with the RigCtld link (all four combinations)', () => {
  for (const [enabled, rigModel, expected] of [
    [true, 'RigCtld', true],
    [true, 'SerialCat', false],
    [false, 'RigCtld', false],
    [false, 'SerialCat', false],
  ]) {
    const s = radioButtonState({ enabled, rigModel });
    assert.equal(s.enabled, expected, `${enabled}/${rigModel}`);
    assert.equal(s.reason, expected ? '' : RADIO_BUTTON_DISABLED_REASON);
  }
  assert.equal(radioButtonState(null).enabled, false);
  assert.equal(radioButtonState(undefined).enabled, false);
});

test('FR-122: the power range is [min, min(max, cap)] and unknown until the daemon converted it', () => {
  assert.equal(powerLimits({ minWatts: null, maxWatts: null }, null), null);
  assert.equal(powerLimits(null, 50), null);
  assert.deepEqual(powerLimits({ minWatts: 5, maxWatts: 100 }, null), { min: 5, max: 100 });
  assert.deepEqual(powerLimits({ minWatts: 5, maxWatts: 100 }, 50), { min: 5, max: 50 });
  assert.deepEqual(powerLimits({ minWatts: 5, maxWatts: 100 }, 200), { min: 5, max: 100 });
  assert.equal(powerLimits({ minWatts: 5, maxWatts: 100 }, 2), null, 'a cap below the minimum leaves no range');
});

test('FR-122: a tab with nothing supported is hidden', () => {
  const full = {
    canReport: true, power: { watts: 30 }, modes: ['USB'],
    receiver: { preampOptions: [10], attOptions: null, nb: null, nr: null, afRange: { min: 0, max: 1 }, rfRange: null },
    meters: {},
  };
  assert.deepEqual(visibleTabs(full), { transmit: true, receiver: true });

  const noReceiver = { ...full, receiver: { preampOptions: null, attOptions: null, nb: null, nr: null, afRange: null, rfRange: null } };
  assert.deepEqual(visibleTabs(noReceiver), { transmit: true, receiver: false });

  assert.deepEqual(visibleTabs({ canReport: false }), { transmit: false, receiver: false });
  assert.deepEqual(visibleTabs(null), { transmit: false, receiver: false });
});

test('FR-122: the banner names the problem and is empty when the controls can be used', () => {
  assert.match(bannerText(null), /Waiting/);
  assert.match(bannerText({ connected: false, canReport: false }), /not connected/);
  assert.match(bannerText({ connected: true, canReport: false }), /cannot report/);
  assert.equal(bannerText({ connected: true, canReport: true }), '');
});
