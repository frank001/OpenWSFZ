/** Run with: node --test web/js/*.test.js */
import { test } from 'node:test';
import assert    from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { waitForNewInstance, catStillSettling, followCatUntilSettled, CAT_SETTLE_ATTEMPTS } from './restartLogic.js';

const noDelay = async () => {};
/** A getStatus that answers (or throws) from a script, in order. */
function script(...answers) {
  const calls = { n: 0 };
  const getStatus = async () => {
    const a = answers[Math.min(calls.n++, answers.length - 1)];
    if (a instanceof Error) throw a;
    return a;
  };
  return { getStatus, calls };
}

test('FR-137: answers of the OLD instance are not taken for the restart; the new one is', async () => {
  const old = { instanceId: 'a', pttMethodRunning: 'SerialRtsDtr' };
  const fresh = { instanceId: 'b', pttMethodRunning: 'CatCommand' };
  const { getStatus, calls } = script(old, old, new Error('down'), new Error('down'), {}, fresh);

  const status = await waitForNewInstance({ getStatus, previousInstanceId: 'a', delay: noDelay });

  assert.equal(status, fresh);
  assert.equal(calls.n, 6);
});

test('FR-137: a restart that is faster than the first poll is still seen', async () => {
  const { getStatus } = script({ instanceId: 'b' });
  assert.equal((await waitForNewInstance({ getStatus, previousInstanceId: 'a', delay: noDelay })).instanceId, 'b');
});

test('FR-137: without the old instance id nothing is claimed', async () => {
  const { getStatus, calls } = script({ instanceId: 'b' });
  await assert.rejects(waitForNewInstance({ getStatus, previousInstanceId: '', delay: noDelay }));
  assert.equal(calls.n, 0);
});

test('FR-137: CAT is still settling while connecting, or not started yet although enabled', () => {
  assert.ok(catStillSettling({ catConnectionStatus: 'Connecting' }, true));
  assert.ok(catStillSettling({ catConnectionStatus: 'Disabled' }, true));
  assert.ok(!catStillSettling({ catConnectionStatus: 'Disabled' }, false));
  assert.ok(!catStillSettling({ catConnectionStatus: 'Connected' }, true));
  assert.ok(!catStillSettling({ catConnectionStatus: 'Error' }, true));
});

test('FR-137: the CAT badge follows the new instance until it has a result', async () => {
  const seen = [];
  const { getStatus } = script(new Error('busy'), { catConnectionStatus: 'Connecting' }, { catConnectionStatus: 'Connected' });

  await followCatUntilSettled({
    status: { catConnectionStatus: 'Disabled' }, catEnabled: true, getStatus, delay: noDelay,
    onStatus: (s) => seen.push(s.catConnectionStatus),
  });

  assert.deepEqual(seen, ['Disabled', 'Connecting', 'Connected']);
});

test('FR-137: following the CAT link gives up after a bounded number of reads', async () => {
  const { getStatus, calls } = script({ catConnectionStatus: 'Connecting' });
  await followCatUntilSettled({
    status: { catConnectionStatus: 'Connecting' }, catEnabled: true, getStatus, delay: noDelay, onStatus: () => {},
  });
  assert.equal(calls.n, CAT_SETTLE_ATTEMPTS);
});

test('FR-137: settings.js reads the old id before the restart and redraws from the new instance', () => {
  const source = readFileSync(new URL('./settings.js', import.meta.url), 'utf8');
  const handler = source.slice(source.indexOf("restartDaemonBtn.addEventListener('click'"));
  const idRead = handler.indexOf('const previousInstanceId = (await getStatus())?.instanceId;');
  assert.ok(idRead > 0 && idRead < handler.indexOf('await postSystemRestart()'), 'the old id must be read first');
  assert.match(handler, /await waitForNewInstance\(\{ getStatus, previousInstanceId, delay \}\)/);
  assert.match(handler, /await showRestartedDaemon\(status\)/);
  const redraw = source.slice(source.indexOf('async function showRestartedDaemon'));
  for (const call of ['showRunningPtt(', 'updatePttTestAvailability()', 'resetPttTestBadge()', 'updateCatStatusBadge('])
    assert.ok(redraw.includes(call), call);
});
