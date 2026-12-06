/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { extractCqCallsign } from './cqCaller.js';

test('FR-142: T5: the caller of a CQ is the callsign, not the modifier', () => {
  const cases = [
    ['CQ POTA Q1ABC', 'Q1ABC'],
    ['CQ 123 Q1ABC', 'Q1ABC'],
    ['CQ Q1ABC FN42', 'Q1ABC'],
    ['CQ DX Q1ABC', 'Q1ABC'],
    ['CQ POTA Q1ABC FN42', 'Q1ABC'],
    ['CQ QA4/Q1ABC', null],   // two tokens: not a CQ this page engages (unchanged)
  ];
  for (const [message, expected] of cases) assert.equal(extractCqCallsign(message), expected, message);
  assert.equal(extractCqCallsign('CQ QA4/Q1ABC JO22'), 'QA4/Q1ABC');
});

test('FR-142: main.js uses this rule and has no second copy', () => {
  const source = readFileSync(new URL('./main.js', import.meta.url), 'utf8');
  assert.match(source, /import \{ extractCqCallsign \} from '\.\/cqCaller\.js';/);
  assert.doesNotMatch(source, /function extractCqCallsign/);
});
