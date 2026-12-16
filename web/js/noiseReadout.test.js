/**
 * Unit tests for the level and mains-hum read-out (NOISE-HUM, FR-187; spec section 7 item 7): the format, the alert mark,
 * the 240-row history and the trend scaling. The page computes no alert, so none is tested here beyond "drawn iff the row says so".
 *
 * Run with: node --test web/js/noiseReadout.test.js  (or: node --test web/js/*.test.js)
 */

import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { HISTORY_MAX, STALE_AFTER_MS, TREND_WIDTH, TREND_HEIGHT, TREND_LEVEL_FLOOR_DBFS,
         pushRow, normaliseHistory, formatSigned, parseUtcStamp, isStale, trendPoints, tooltipText,
         describeReadout } from './noiseReadout.js';

const START_MS = Date.UTC(2026, 11, 15, 20, 15, 0);   // 261215_201500
const NOW_MS   = START_MS + 16_000;                   // just after the window closed

function row(i, over = {}) {
  return { utc: '261215_201500', dialMhz: 7.074, levelDbfs: -46.3, floorDb: 12.4, ft8BandDb: 41.0, hum50Db: 9.8, hum100Db: 18.2,
           tx: false, alert: false, baseline: null, humDb: 18.2, ...over, _i: i };
}

test('format: whole dB, an explicit sign, a true minus', () => {
  assert.equal(formatSigned(-46.3), '−46');
  assert.equal(formatSigned(18.2), '+18');
  assert.equal(formatSigned(18.5), '+19');
  assert.equal(formatSigned(0.2), '+0');
  assert.equal(formatSigned(-0.2), '+0');   // rounds to zero: no sign of its own
  assert.equal(formatSigned(-999), '−999');
});

test('read-out text: Level and Hum with their units', () => {
  const v = describeReadout([row(0)], NOW_MS);
  assert.equal(v.levelText, '−46 dBFS');
  assert.equal(v.humText, '+18 dB');
  assert.equal(v.hasData, true);
});

test('alert mark is present if and only if the row says alert', () => {
  const on  = describeReadout([row(0, { alert: true,  humDb: 31 })], NOW_MS);
  const off = describeReadout([row(0, { alert: false, humDb: 31 })], NOW_MS);
  assert.equal(on.alert, true);
  assert.equal(on.humText, '+31 dB ▲');
  assert.equal(off.alert, false);
  assert.equal(off.humText, '+31 dB');
  assert.ok(!off.humText.includes('▲'));
});

test('no data, or a reading whose window closed long ago: dashes, no line, no alert', () => {
  const none = describeReadout([], NOW_MS);
  assert.deepEqual([none.levelText, none.humText, none.alert, none.levelPoints, none.humPoints], ['—', '—', false, '', '']);
  const stale = describeReadout([row(0, { alert: true })], START_MS + 15_000 + STALE_AFTER_MS + 1);
  assert.equal(stale.levelText, '—');
  assert.equal(stale.humText, '—');
  assert.equal(stale.alert, false, 'a stale alert is not drawn');
  const fresh = describeReadout([row(0)], START_MS + 15_000 + STALE_AFTER_MS);
  assert.equal(fresh.hasData, true, 'exactly at the limit is still shown');
});

test('stamp parsing and staleness', () => {
  assert.equal(parseUtcStamp('261215_201500'), START_MS);
  assert.ok(Number.isNaN(parseUtcStamp('nonsense')));
  assert.equal(isStale(undefined, NOW_MS), true);
  assert.equal(isStale({ utc: 'bad' }, NOW_MS), true);
});

test('history: 240 kept, the oldest trimmed, the input untouched', () => {
  let h = [];
  const first = h;
  for (let i = 0; i < HISTORY_MAX + 10; i++) h = pushRow(h, row(i));
  assert.equal(h.length, HISTORY_MAX);
  assert.equal(h[0]._i, 10, 'the oldest ten were dropped');
  assert.equal(h[h.length - 1]._i, HISTORY_MAX + 9);
  assert.equal(first.length, 0, 'pushRow does not mutate its argument');
  const n = normaliseHistory(Array.from({ length: 300 }, (_, i) => row(i)));
  assert.equal(n.length, HISTORY_MAX);
  assert.equal(n[0]._i, 60);
  assert.deepEqual(normaliseHistory(null), []);
  assert.deepEqual(normaliseHistory([{ utc: 'x' }, row(1)]).length, 1, 'a row without numbers is dropped');
});

test('trend: newest at the right edge, scaled to the series, high values near the top', () => {
  const pts = trendPoints([0, 10, 20]).split(' ').map((p) => p.split(',').map(Number));
  assert.equal(pts.length, 3);
  assert.equal(pts[2][0], TREND_WIDTH, 'the newest point is on the right edge');
  assert.ok(pts[0][0] > 0, 'a short history is drawn on the right, not stretched');
  assert.ok(pts[2][1] < pts[0][1], 'a higher value has a smaller y');
  assert.equal(pts[0][1], TREND_HEIGHT - 1);
  assert.equal(pts[2][1], 1);
});

test('trend: a full hour spans the whole width; a flat series is centred; one value has no line', () => {
  const full = trendPoints(Array.from({ length: HISTORY_MAX }, (_, i) => i)).split(' ');
  assert.equal(full.length, HISTORY_MAX);
  assert.equal(full[0].split(',')[0], '0.0');
  assert.equal(full[HISTORY_MAX - 1].split(',')[0], TREND_WIDTH.toFixed(1));
  const flat = trendPoints([5, 5, 5]).split(' ').map((p) => Number(p.split(',')[1]));
  assert.deepEqual(flat, [TREND_HEIGHT / 2, TREND_HEIGHT / 2, TREND_HEIGHT / 2]);
  assert.equal(trendPoints([5]), '');
  assert.equal(trendPoints([]), '');
});

test('trend: a silent capture (-999) does not flatten the rest of the level line', () => {
  const v = describeReadout([row(0, { levelDbfs: -46 }), row(1, { levelDbfs: -999 }), row(2, { levelDbfs: -46 })], NOW_MS);
  const ys = v.levelPoints.split(' ').map((p) => Number(p.split(',')[1]));
  assert.ok(ys[1] > ys[0], 'the dip is drawn lower');
  assert.ok(TREND_LEVEL_FLOOR_DBFS > -999);
});

test('tooltip: the cycle time and every number; the baseline only when there is one', () => {
  const plain = tooltipText(row(0));
  for (const part of ['20:15:00 UTC', '-46.3 dBFS', '9.8', '18.2', '12.4', '41.0']) assert.ok(plain.includes(part), part);
  assert.ok(!plain.includes('baseline'));
  const withBase = tooltipText(row(0, { baseline: 5.04, alert: true }));
  assert.ok(withBase.includes('baseline'));
  assert.ok(withBase.includes('5.0'));
  assert.ok(withBase.includes('Hum alert'));
  assert.ok(tooltipText(row(0, { tx: true })).includes('transmitted'));
  assert.ok(tooltipText(undefined).length > 0);
});
