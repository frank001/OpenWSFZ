/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { changedSetting, unlistedDevice, deviceFriendlyName, remoteAccessWarningNeeded } from './settingsLogic.js';

test('FR-138: T18: a configured id not in a non-empty list gets an option and keeps the stored name', () => {
  const unlisted = unlistedDevice('{id-9}', 'Speaker Q', ['', '{id-1}', '{id-2}']);
  assert.equal(unlisted.label, '{id-9} (not in the current device list)');
  assert.equal(unlisted.id, '{id-9}');
  // K3: the posted name is the stored one, never the option's label.
  assert.equal(deviceFriendlyName('{id-9}', unlisted.label, unlisted), 'Speaker Q');
  assert.equal(deviceFriendlyName('{id-9}', unlisted.label, unlistedDevice('{id-9}', null, [''])), null);
});

test('FR-138: T18: a listed or absent id needs no option; "(none)" posts null; another device posts its label', () => {
  assert.equal(unlistedDevice('{id-1}', 'x', ['', '{id-1}']), null);
  assert.equal(unlistedDevice(null, null, ['']), null);
  const unlisted = unlistedDevice('{id-9}', 'Speaker Q', ['', '{id-1}']);
  assert.equal(deviceFriendlyName('', '(none)', unlisted), null);
  assert.equal(deviceFriendlyName('{id-1}', ' Microphone Q ', unlisted), 'Microphone Q');
});

test('FR-138: T18: settings.js uses the rule for the capture and the output device', () => {
  const source = readFileSync(new URL('./settings.js', import.meta.url), 'utf8');
  assert.match(source, /addUnlistedOption\(deviceSelect, config\.audioDeviceId, config\.audioDeviceFriendlyName\)/);
  assert.match(source, /addUnlistedOption\(\s*outputDeviceSelect, config\.audioOutputDeviceId, config\.audioOutputFriendlyName\)/);
  assert.match(source, /deviceFriendlyName\(deviceSelectValue, selectedOption\?\.textContent, _unlistedCapture\)/);
  assert.match(source, /deviceFriendlyName\(\s*audioOutputDeviceId \?\? '', selectedOutputOption\?\.textContent, _unlistedOutput\)/);
});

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

test('FR-141: T1: the remote-access warning only when a restart is due or the form differs', () => {
  const loaded = { enabled: true, passphrase: 'Q-pass' };
  assert.equal(remoteAccessWarningNeeded(false, loaded, { ...loaded }), false);
  assert.equal(remoteAccessWarningNeeded(true, loaded, { ...loaded }), true);
  assert.equal(remoteAccessWarningNeeded(false, loaded, { ...loaded, enabled: false }), true);
  assert.equal(remoteAccessWarningNeeded(false, loaded, { ...loaded, passphrase: 'Q-other' }), true);
  assert.equal(remoteAccessWarningNeeded(true, null, loaded), false);
});

test('FR-141: T1: no restart link in the PTT hint; both notice links say "Go to Restart Daemon"', () => {
  const html = readFileSync(new URL('../settings.html', import.meta.url), 'utf8');
  assert.doesNotMatch(html, /ptt-method-restart-link/);
  assert.match(html, /then a daemon restart \(Advanced tab\)/);
  for (const id of ['ptt-restart-notice-link', 'remote-access-restart-link'])
    assert.match(html, new RegExp(`id="${id}">Go to Restart Daemon</a>`), id);
});
