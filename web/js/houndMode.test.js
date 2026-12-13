// FR-154, FR-155, FR-158: the Hound mode parts of the TX panel that need no DOM.
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { houndRefusalText, houndRowTexts } from './houndMode.js';
import { resendButtonState } from './qsoControls.js';
import { rowSheetActions } from './phoneLayout.js';

test('FR-155: every refusal code has its own text, and an unknown one is still shown', () => {
  const codes = ['callsign-not-configured', 'own-call-not-standard', 'offset-below-1000-hz', 'offset-above-3000-hz',
    'fox-not-identified', 'hound-mode-off', 'busy'];
  for (const c of codes) assert.doesNotMatch(houndRefusalText(c), /^Not started/, c);
  assert.equal(new Set(codes.map(houndRefusalText)).size, codes.length);
  assert.equal(houndRefusalText('something-new'), 'Not started: something-new');
});

test('FR-157: the message rows show the call and the report, and no 73', () => {
  assert.deepEqual(houndRowTexts('Q3FOX', 'Q1OFZ', 'JO33ab'),
    ['Q3FOX Q1OFZ JO33', 'Q3FOX Q1OFZ R+00', '(a Hound sends no 73)']);
});

test('FR-158: Resend last is disabled in Hound mode, and unchanged otherwise', () => {
  const s = { autoAnswerEnabled: true, keying: false, state: 'WaitRr73', lastTxMessage: 'Q3FOX Q1OFZ R-07',
    lastCompletedAtMs: null, nowMs: 0, armedForMs: null };
  assert.equal(resendButtonState({ ...s, role: 'hound' }).enabled, false);
  assert.equal(resendButtonState({ ...s, role: 'answerer' }).enabled, true);
});

test('FR-155: in Hound mode the phone sheet offers the call on any decode row', () => {
  const plain = { cq: false, partner: false, responder: false };
  assert.deepEqual(rowSheetActions(plain, true), [{ id: 'answer', label: 'Call this Fox' }]);
  assert.deepEqual(rowSheetActions(plain), []);
});

test('FR-154: the page shows the switch and the required active-mode text', () => {
  const html = readFileSync(new URL('../index.html', import.meta.url), 'utf8');
  assert.match(html, /id="hound-mode"/);
  assert.match(html, /id="hound-notice"[^>]*hidden/);
  assert.ok(html.replace(/\s+/g, ' ').includes('keep ALC at zero; transmit audio is low in the passband'));
});
