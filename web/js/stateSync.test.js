// Tests for stateSync.js (FR-130). Q-prefix calls only (NFR-021). No timers: every wait is on a promise.

import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createCoalescer, createEpoch, applyIfCurrent, isSameQso } from './stateSync.js';

function gate() {
  let open;
  const promise = new Promise((resolve) => { open = resolve; });
  return { promise, open };
}

test('FR-130: requests during a re-read fold into exactly one more, and never overlap', async () => {
  const gates = [gate(), gate()];
  let started = 0, running = 0, maxRunning = 0;
  const request = createCoalescer(async () => {
    const mine = gates[started++];
    maxRunning = Math.max(maxRunning, ++running);
    await mine.promise;
    running -= 1;
  });
  const done = request();
  request();
  request();
  assert.equal(started, 1);
  gates[0].open();
  gates[1].open();
  await done;
  assert.equal(started, 2);
  assert.equal(maxRunning, 1);
});

test('FR-130: after a finished or failed re-read the next request runs again', async () => {
  let runs = 0;
  const request = createCoalescer(async () => { if (++runs === 1) throw new Error('daemon away'); });
  await assert.rejects(request());
  await request();
  assert.equal(runs, 2);
});

test('FR-130: an answer overtaken by a newer change is dropped and read again', async () => {
  const epoch = createEpoch();
  const answer = gate();
  const applied = [];
  let stale = 0;
  const reading = applyIfCurrent(epoch, () => answer.promise, (v) => applied.push(v), () => { stale += 1; });
  epoch.bump();                 // a newer frame arrived while the GET was out
  answer.open('old');
  await reading;
  assert.deepEqual(applied, []);
  assert.equal(stale, 1);

  await applyIfCurrent(epoch, async () => 'new', (v) => applied.push(v), () => { stale += 1; });
  assert.deepEqual(applied, ['new']);
  assert.equal(stale, 1);
});

test('FR-130: only the log dialog of the QSO that was logged elsewhere closes', () => {
  const shown = { callsign: 'Q1ABC', startUtc: '2026-12-04T12:00:00.0000000+00:00' };
  assert.equal(isSameQso(shown, { callsign: 'Q1ABC', startUtc: '2026-12-04T12:00:00Z' }), true);
  assert.equal(isSameQso(shown, { callsign: 'Q1DEF', startUtc: shown.startUtc }), false);
  assert.equal(isSameQso(shown, { callsign: 'Q1ABC', startUtc: '2026-12-04T12:15:00Z' }), false);
  assert.equal(isSameQso(null, shown), false);
});
