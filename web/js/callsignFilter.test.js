/**

 * Unit tests for the callsign text filter (FR-165, design D5). Own call Q1OFZ; NFR-021: Q-prefix calls only.
 *
 * Run with: node --test web/js/callsignFilter.test.js  (or: node --test web/js/*.test.js)
 */

import { test } from 'node:test';
import assert    from 'node:assert/strict';
import {
  normaliseFilterText, callsignFilterMatches, isRowVisible,
  readCallsignFilter, writeCallsignFilter, callsignFilterTooltip,
  CALLSIGN_FILTER_KEY, CALLSIGN_FILTER_MAX_LENGTH,
} from './callsignFilter.js';
import { UNFILTERED_DECODE_FILTER } from './decodeFilter.js';

const OWN = 'Q1OFZ';
const m = (message, text) => callsignFilterMatches(message, text, OWN);

test('FR-165: normaliseFilterText: trims, upper-cases, keeps letters digits and /', () => {
  assert.equal(normaliseFilterText(' q3fox '), 'Q3FOX');
  assert.equal(normaliseFilterText('q3 fox!'), 'Q3FOX');
  assert.equal(normaliseFilterText('q3fox/p'), 'Q3FOX/P');
  assert.equal(normaliseFilterText(null), '');
  assert.equal(normaliseFilterText(undefined), '');
  assert.equal(normaliseFilterText('a'.repeat(40)).length, CALLSIGN_FILTER_MAX_LENGTH);
});

test('FR-165: empty or whitespace text: everything matches', () => {
  for (const text of ['', '   ', null, undefined]) {
    assert.equal(m('CQ Q9ABC AB12', text), true);
    assert.equal(m('Q9ABC Q9XYZ -12', text), true);
  }
});

test('FR-165: Q3FOX matches its CQ, messages from and to it, and the hashed form', () => {
  for (const msg of [
    'CQ Q3FOX AB12',
    'Q9ABC Q3FOX -12',
    'Q3FOX Q9ABC R-05',
    'Q9ABC RR73; Q9XYZ <Q3FOX> -12',
    'Q9ABC Q3FOX/P RR73',
  ]) assert.equal(m(msg, 'Q3FOX'), true, msg);
});

test('FR-165: part of a word matches: 3FO and /P', () => {
  assert.equal(m('CQ Q3FOX AB12', '3FO'), true);
  assert.equal(m('Q9ABC Q3FOX/P RR73', '/P'), true);
});

test('FR-165: no match', () => {
  assert.equal(m('CQ Q9ABC AB12', 'Q3FOX'), false);
  assert.equal(m('Q9ABC Q9XYZ -12', 'Q3FOX'), false);
});

test('FR-165: a row naming our own call is always shown, with or without /suffix', () => {
  assert.equal(m('Q1OFZ Q9ABC -10', 'Q3FOX'), true);
  assert.equal(m('Q1OFZ/P Q9ABC -10', 'Q3FOX'), true);
  assert.equal(m('Q9ABC Q1OFZ R-05', 'Q3FOX'), true);
});

test('FR-165: own call exception needs an own call: unset means none', () => {
  assert.equal(callsignFilterMatches('Q1OFZ Q9ABC -10', 'Q3FOX', ''), false);
});

test('FR-165: case is ignored on both sides', () => {
  assert.equal(m('CQ Q3FOX AB12', 'q3fox'), true);
  assert.equal(m('cq q3fox ab12', 'Q3FOX'), true);
});

test('FR-165: the stated side effect: a grid or 73 can match', () => {
  assert.equal(m('CQ Q3FOX AB12', 'AB12'), true);
  assert.equal(m('Q9ABC Q9XYZ 73', '73'), true);
});

test('FR-165: brackets and a trailing ; do not hide a word from the filter', () => {
  assert.equal(m('Q9ABC RR73; Q9XYZ -12', 'RR73'), true);
  assert.equal(m('Q9ABC RR73; Q9XYZ <Q3FOX> -12', 'Q3FOX'), true);
  assert.equal(m('Q9ABC RR73; Q9XYZ <Q3FOX> -12', 'Q9XYZ'), true);
  assert.equal(m('Q9ABC RR73; Q9XYZ <Q3FOX> -12', 'Q3FOX>'), true, 'brackets typed into the box are dropped');
});

test('FR-165: isRowVisible: a row hidden by the existing filter stays hidden whatever the box says', () => {
  const decode = { message: 'CQ Q3FOX AB12', region: { entity: 'Elsewhere', continent: 'EU', cqZone: 14, ituZone: 27 }, workedBefore: null };
  const hiding = { ...UNFILTERED_DECODE_FILTER, allowedEntities: ['Nowhere'] };
  assert.equal(isRowVisible(decode, hiding, 'Q3FOX', OWN), false);
  assert.equal(isRowVisible(decode, hiding, '', OWN), false);
  assert.equal(isRowVisible(decode, UNFILTERED_DECODE_FILTER, 'Q3FOX', OWN), true);
  assert.equal(isRowVisible(decode, UNFILTERED_DECODE_FILTER, 'Q9ABC', OWN), false);
});

test('FR-165: storage round trip, empty removes the key, blocked storage never throws', () => {
  const data = new Map();
  const storage = {
    getItem: k => data.get(k) ?? null,
    setItem: (k, v) => data.set(k, v),
    removeItem: k => data.delete(k),
  };
  writeCallsignFilter(storage, ' q3fox ');
  assert.equal(data.get(CALLSIGN_FILTER_KEY), 'Q3FOX');
  assert.equal(readCallsignFilter(storage), 'Q3FOX');
  writeCallsignFilter(storage, '');
  assert.equal(data.has(CALLSIGN_FILTER_KEY), false);
  assert.equal(readCallsignFilter(storage), '');

  const blocked = {
    getItem: () => { throw new Error('blocked'); },
    setItem: () => { throw new Error('blocked'); },
    removeItem: () => { throw new Error('blocked'); },
  };
  assert.equal(readCallsignFilter(blocked), '');
  assert.doesNotThrow(() => writeCallsignFilter(blocked, 'Q3FOX'));
  assert.equal(readCallsignFilter(null), '');
  assert.doesNotThrow(() => writeCallsignFilter(undefined, 'Q3FOX'));
});

test('FR-165: tooltip names the text and the always-shown exception', () => {
  const t = callsignFilterTooltip('Q3FOX');
  assert.match(t, /"Q3FOX"/);
  assert.match(t, /name you are always shown/);
  assert.match(t, /Esc or ×/);
});
