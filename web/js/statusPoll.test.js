/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { startStatusPoll, STATUS_POLL_MS } from './statusPoll.js';

/** Hand-driven timer and page: `tick()` runs the interval callback once and waits for it. */
function rig(getStatus) {
  const listeners = {};
  const state = { fn: null, ms: 0, seen: [] };
  const stop = startStatusPoll({
    getStatus,
    onStatus: (s) => state.seen.push(s),
    page: { addEventListener: (type, fn) => { listeners[type] = fn; } },
    timers: { setInterval: (fn, ms) => { state.fn = fn; state.ms = ms; return 1; }, clearInterval: () => { state.fn = null; } },
  });
  return { state, stop, fire: (type) => listeners[type](), tick: async () => { await state.fn?.(); } };
}

test('FR-136: each tick hands on the current status, so a dropped link is seen without reopening the page', async () => {
  const answers = [{ catConnectionStatus: 'Connected' }, { catConnectionStatus: 'Error', catReason: 'why' }];
  const r = rig(async () => answers.shift());
  assert.equal(r.state.ms, STATUS_POLL_MS);

  await r.tick();
  await r.tick();

  assert.deepEqual(r.state.seen.map((s) => s.catConnectionStatus), ['Connected', 'Error']);
});

test('FR-136: a daemon that does not answer is reported as null, not as the last state', async () => {
  const r = rig(async () => { throw new Error('down'); });
  await r.tick();
  assert.deepEqual(r.state.seen, [null]);
});

test('FR-136: one read at a time', async () => {
  let calls = 0, release;
  const r = rig(() => { calls++; return new Promise((resolve) => { release = resolve; }); });
  const first = r.tick();
  await r.tick();
  assert.equal(calls, 1);
  release({});
  await first;
});

test('FR-136: the poll stops with the page, draws nothing afterwards and resumes if the page comes back', async () => {
  let release;
  const r = rig(() => new Promise((resolve) => { release = resolve; }));
  const inFlight = r.tick();
  r.fire('pagehide');
  release({});
  await inFlight;
  assert.equal(r.state.fn, null);
  assert.deepEqual(r.state.seen, []);

  r.fire('pageshow');
  assert.notEqual(r.state.fn, null);
});

test('FR-136: settings.js polls and redraws every status-fed part of the radio tab', () => {
  const source = readFileSync(new URL('./settings.js', import.meta.url), 'utf8');
  assert.match(source, /startStatusPoll\(\{ getStatus, onStatus: applyRadioStatus, page: window \}\)/);
  const start = source.indexOf('function applyRadioStatus');
  const body = source.slice(start, source.indexOf('\n}\n', start));
  for (const call of ['updateCatStatusBadge(', 'showLaunchState(', 'showRunningPtt(', 'updatePttTestAvailability()'])
    assert.ok(body.includes(call), call);
});
