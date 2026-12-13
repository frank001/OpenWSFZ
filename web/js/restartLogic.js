/**
 * What the Settings page does after "Restart Daemon" (FR-058, FR-137). No DOM; tested in
 * restartLogic.test.js.
 *
 * @module restartLogic
 */

/** How long between two status reads while waiting. */
export const RESTART_POLL_MS = 500;

/** How many extra reads the new instance's CAT link gets to leave its start-up state. */
export const CAT_SETTLE_ATTEMPTS = 20;

/**
 * Waits for a status answered by ANOTHER daemon process than the one that was asked to restart.
 * The old instance can still answer for a while after the restart request, so "any answer" is not
 * enough. There is no timeout here: the daemon's own bind-retry budget bounds a restart.
 *
 * @param {{getStatus: () => Promise<any>, previousInstanceId: string, delay: (ms: number) => Promise<unknown>}} deps
 * @returns {Promise<any>} the first status of the new instance
 */
export async function waitForNewInstance({ getStatus, previousInstanceId, delay }) {
  if (!previousInstanceId) throw new Error('the running daemon did not identify itself');

  for (;;) {
    await delay(RESTART_POLL_MS);
    try {
      const status = await getStatus();
      if (status?.instanceId && status.instanceId !== previousInstanceId) return status;
    } catch {
      // Down between the two instances: expected.
    }
  }
}

/**
 * A just-started daemon has not tried its CAT link yet ("Disabled" with CAT enabled) or is still
 * trying ("Connecting").
 *
 * @param {any} status @param {boolean} catEnabled
 */
export function catStillSettling(status, catEnabled) {
  const state = status?.catConnectionStatus;
  return state === 'Connecting' || (catEnabled && state === 'Disabled');
}

/**
 * Re-reads the status until the CAT link has a result, or the attempts run out.
 *
 * @param {{status: any, catEnabled: boolean, getStatus: () => Promise<any>,
 *          delay: (ms: number) => Promise<unknown>, onStatus: (status: any) => void}} deps
 *        `onStatus` receives the first status and every later one.
 */
export async function followCatUntilSettled({ status, catEnabled, getStatus, delay, onStatus }) {
  onStatus(status);
  for (let i = 0; i < CAT_SETTLE_ATTEMPTS && catStillSettling(status, catEnabled); i++) {
    await delay(RESTART_POLL_MS);
    try {
      status = await getStatus();
    } catch {
      continue;
    }
    onStatus(status);
  }
}
