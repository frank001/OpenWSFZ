// Run with: node --test web/js/qsoControls.test.js
// FR-125 and FR-126 (issues #313 and #314): the QSO block helpers (T11 and the button rule).

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import {
  stateLineText, resendButtonState, shouldAppendPartnerChange, resentTranscriptText,
  duplicateDialogText, RESEND_LINGER_MS,
} from './qsoControls.js';

const base = {
  autoAnswerEnabled: true, keying: false, state: 'WaitReport', lastTxMessage: 'QAB1 Q1AA -09',
  lastCompletedAtMs: null, nowMs: 1_000_000, armedForMs: null,
};

test('FR-125: the STATE line names the partner and the step', () => {
  assert.equal(stateLineText('Idle', null), 'Idle');
  assert.equal(stateLineText('WaitReport', 'QAB1'), 'Working QAB1 — waiting for the report');
  assert.equal(stateLineText('WaitRr73', 'QAB1'), 'Working QAB1 — waiting for RR73');
  assert.equal(stateLineText('TxAnswer', 'QAB1'), 'Working QAB1 — answering');
});

test('FR-125: the Resend last button names the message and is enabled in a Wait state', () => {
  const s = resendButtonState(base);
  assert.equal(s.enabled, true);
  assert.equal(s.label, 'Resend: QAB1 Q1AA -09');
});

test('FR-125: the Resend last button is disabled when nothing has been sent, TX is disabled, or it is transmitting', () => {
  assert.equal(resendButtonState({ ...base, lastTxMessage: null }).enabled, false);
  assert.equal(resendButtonState({ ...base, autoAnswerEnabled: false }).enabled, false);
  assert.equal(resendButtonState({ ...base, keying: true }).enabled, false);
  assert.equal(resendButtonState({ ...base, state: 'TxReport' }).enabled, false);
  assert.equal(resendButtonState({ ...base, state: 'Idle' }).enabled, false, 'Idle with no recent completion');
});

test('FR-125: after a completion the button is enabled within the linger and disabled after it', () => {
  const idle = { ...base, state: 'Idle', lastTxMessage: 'QAB1 Q1AA RR73', lastCompletedAtMs: 900_000 };
  assert.equal(resendButtonState(idle).enabled, true);
  assert.equal(resendButtonState({ ...idle, nowMs: 900_000 + RESEND_LINGER_MS + 1 }).enabled, false);
});

test('FR-125: an armed resend shows "armed for hh:mm:ssZ" and the button is disabled until it fires', () => {
  const armedFor = Date.UTC(2026, 10, 30, 12, 0, 45);
  const s = resendButtonState({ ...base, nowMs: armedFor - 5000, armedForMs: armedFor });
  assert.equal(s.enabled, false);
  assert.equal(s.label, 'Resend last: armed for 12:00:45Z');
  assert.equal(resendButtonState({ ...base, nowMs: armedFor + 5000, armedForMs: armedFor }).enabled, true, 'after it fired');
});

test('FR-126: a re-engage of the partner whose QSO just ended appends no partner-change separator; a new partner does', () => {
  const ended = { partner: 'QAB1', atMs: 1_000_000 };
  assert.equal(shouldAppendPartnerChange('QAB1', null, ended, 1_030_000), false, 'same partner, 30 s later');
  assert.equal(shouldAppendPartnerChange('QXY2', null, ended, 1_030_000), true, 'a different partner');
  assert.equal(shouldAppendPartnerChange('QAB1', null, ended, 1_000_000 + 130_000), true, 'long after');
  assert.equal(shouldAppendPartnerChange('QAB1', 'QAB1', null, 0), false, 'no change at all');
  assert.equal(shouldAppendPartnerChange('QAB1', null, null, 0), true, 'a first partner');
  assert.equal(shouldAppendPartnerChange(null, 'QAB1', null, 0), false, 'back to no partner');
});

test('FR-126: the transcript line of a re-send says whether the QSO was logged', () => {
  assert.equal(resentTranscriptText(true), 'RR73 re-sent (QSO already logged)');
  assert.equal(resentTranscriptText(false), 'RR73 re-sent (QSO not yet logged)');
});

test('FR-124: the duplicate question names the time of the first record', () => {
  assert.equal(duplicateDialogText('2026-11-30T12:00:45.0000000Z'), 'Already logged at 12:00:45Z. Save another record?');
});

// FR-132: a row reply replaces an armed resend on the daemon, so the page must drop its "armed hh:mm:ss" label too. main.js has no DOM-free
// seam, so these read its source: the wiring is what can be lost.
const main = readFileSync(new URL('./main.js', import.meta.url), 'utf8').replace(/\r\n/g, '\n');

test('FR-132: dropping the armed resend clears the remembered time and redraws the button', () => {
  assert.match(main, /function clearArmedResend\(\) \{\n  resendArmedForMs = null;\n  updateResendButton\(\);\n\}/);
});

test('FR-132: an accepted responder click drops the armed label, and a refused one does not', () => {
  const click = main.slice(main.indexOf('await postTxSelectResponder('), main.indexOf('// \u2500\u2500 D-CALLER-012'));
  const [accepted, refused] = click.split('} catch (err) {');
  assert.match(accepted, /clearArmedResend\(\);/);
  assert.doesNotMatch(refused, /clearArmedResend/);
});

test('FR-132: a double-click engage drops the armed label whatever the outcome (the server aborts first)', () => {
  assert.match(main, /\} finally \{\n        clearArmedResend\(\);[^\n]*\n        engageInFlight = false;/);
});
