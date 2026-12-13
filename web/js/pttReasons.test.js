/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { pttRefusalSentence, describeAbortReason } from './pttReasons.js';

test('FR-136: every refusal reason of this change has its own sentence', () => {
  const reasons = ['transmit-off', 'cat-off', 'cat-not-connected', 'cat-ptt-unsupported', 'ptt-not-confirmed', 'output-device-missing'];
  const sentences = reasons.map((r) => pttRefusalSentence(r, null));
  assert.equal(new Set(sentences).size, reasons.length);
  sentences.forEach((s) => assert.ok(s && !s.includes('refused')));
});

test('FR-136: cat-not-connected carries the CAT failure sentence when there is one', () => {
  assert.equal(pttRefusalSentence('cat-not-connected', 'The radio does not answer.'),
    'CAT is not connected. The radio does not answer.');
  assert.equal(pttRefusalSentence('cat-not-connected', null), 'CAT is not connected');
});

test('FR-136: interlock and unknown reasons keep the daemon text, as do other abort reasons', () => {
  assert.equal(pttRefusalSentence('mode-mismatch'), null);
  assert.equal(pttRefusalSentence('toString'), null);
  assert.equal(describeAbortReason('Transmit refused: mode-mismatch'), 'Transmit refused: mode-mismatch');
  assert.equal(describeAbortReason('No response from Q1TST after 3 retries'), 'No response from Q1TST after 3 retries');
  assert.equal(describeAbortReason('Transmit refused: transmit-off'), 'Transmitting is switched off in Settings');
});
