/**
 * #219: the highlight classification of the decode panel's rows (decodeRowClasses.js), and its
 * wiring in main.js (pinned as text: main.js touches the DOM at import).
 *
 * Run with: node --test web/js/decodeRowClasses.test.js
 */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { classifyDecodeRow, applyDecodeRowClasses, tokenMatchesCallsign } from './decodeRowClasses.js';

const CALLER_WAIT = { txCallsign: 'Q1OFZ/P', role: 'caller', state: 'WaitAnswer', partnerSelect: 'None' };
const IDLE        = { txCallsign: 'Q1OFZ',   role: 'answerer', state: 'Idle',     partnerSelect: 'None' };

test('CQ: message starting with "CQ " only', () => {
  assert.equal(classifyDecodeRow('CQ Q2AAA AA11', IDLE).cq, true);
  assert.equal(classifyDecodeRow('CQ DX Q2AAA AA11', IDLE).cq, true);
  assert.equal(classifyDecodeRow('Q2AAA CQ AA11', IDLE).cq, false);
  assert.equal(classifyDecodeRow('CQX Q2AAA', IDLE).cq, false);
});

test('partner: any token is our callsign or its portable form; never with no callsign', () => {
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD -09', IDLE).partner, true);
  assert.equal(classifyDecodeRow('Q2DDD Q1OFZ/P R-03', IDLE).partner, true);
  assert.equal(classifyDecodeRow('Q2DDD Q2EEE -09', IDLE).partner, false);
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD -09', { ...IDLE, txCallsign: '' }).partner, false);
});

test('FR-150: a DXpedition or RTTY Roundup text naming us is highlighted as partner but is never a responder to select', () => {
  const forms = [
    'Q1OFZ RR73; Q2DDD <...> -12',          // type 0.1, first call is us
    'Q2DDD RR73; Q1OFZ <Q3FOX> +04',        // type 0.1, second call is us
    'TU; Q1OFZ Q2DDD R 579 0123',           // type 3 with TU; and R
    'Q1OFZ Q2DDD 529 0007',                 // type 3, four tokens, no TU;/R
    'Q1OFZ Q2DDD R 599 7999',
    'Q1OFZ Q2DDD 579 MA',                   // type 3 with a state/province in place of the serial (#343)
    'TU; Q1OFZ Q2DDD R 559 NWT',
    'Q1OFZ Q2DDD R 599 PEI',
  ];
  for (const f of forms) {
    const cls = classifyDecodeRow(f, { ...CALLER_WAIT, txCallsign: 'Q1OFZ' });
    assert.equal(cls.responder, false, f);
    assert.equal(cls.partner, true, f);
  }
  // an ordinary message is unchanged (positive control): the first token is us, three tokens
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD JO22', CALLER_WAIT).responder, true);
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD R FN42', CALLER_WAIT).responder, true);
});

test('responder: only Caller + WaitAnswer + None + first token is us (or the base call)', () => {
  assert.equal(classifyDecodeRow('Q1OFZ/P Q2DDD JO22', CALLER_WAIT).responder, true);
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD JO22', CALLER_WAIT).responder, true);        // decoder dropped /P
  assert.equal(classifyDecodeRow('Q2DDD Q1OFZ/P -09', CALLER_WAIT).responder, false);      // not first token
  assert.equal(classifyDecodeRow('Q1OFZ Q2DDD', CALLER_WAIT).responder, false);            // fewer than 3 tokens
  assert.equal(classifyDecodeRow('Q1OFZ/P Q2DDD JO22', { ...CALLER_WAIT, state: 'Idle' }).responder, false);
  assert.equal(classifyDecodeRow('Q1OFZ/P Q2DDD JO22', { ...CALLER_WAIT, role: 'answerer' }).responder, false);
  assert.equal(classifyDecodeRow('Q1OFZ/P Q2DDD JO22', { ...CALLER_WAIT, partnerSelect: 'First' }).responder, false);
});

test('tokenMatchesCallsign: exact or "/suffix"', () => {
  assert.equal(tokenMatchesCallsign('Q1OFZ', 'Q1OFZ'), true);
  assert.equal(tokenMatchesCallsign('Q1OFZ/P', 'Q1OFZ'), true);
  assert.equal(tokenMatchesCallsign('Q1OFZX', 'Q1OFZ'), false);
});

test('applyDecodeRowClasses adds exactly the chosen classes', () => {
  const added = [];
  const tr = { classList: { add: (...c) => added.push(...c) } };
  applyDecodeRowClasses(tr, { cq: true, partner: false, responder: true });
  assert.deepEqual(added, ['decode-cq', 'decode-responder']);
});

// ── wiring, pinned as text ────────────────────────────────────────────────────────────────────────────────
const source = readFileSync(join(dirname(fileURLToPath(import.meta.url)), 'main.js'), 'utf8')
  .replace(/\r\n/g, '\n');   // a Windows checkout (core.autocrlf) has CRLF; the pins below look for a bare LF
function functionBody(name) {
  const start = source.indexOf(`function ${name}(`);
  assert.ok(start >= 0, `main.js: function ${name} not found`);
  const next = source.indexOf('\n}\n', start);
  return source.slice(start, next);
}

test('handleDecodes classifies through the shared helper', () => {
  const body = functionBody('handleDecodes');
  assert.match(body, /classifyDecodeRow\(\s*r\.message,\s*decodeRowContext\(\)\s*\)/);
  assert.match(body, /applyDecodeRowClasses\(/);
});

test('main.js no longer carries its own copy of the classification', () => {
  assert.doesNotMatch(source, /function tokenMatchesCallsign\(/);
  assert.doesNotMatch(source, /startsWith\('CQ '\)/);
});
