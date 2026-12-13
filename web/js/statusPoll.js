/**
 * Keeps what the Settings page shows from the daemon status true while the page is open (FR-136,
 * FR-137): the page has no push channel, so it asks. No DOM; tested in statusPoll.test.js.
 *
 * @module statusPoll
 */

export const STATUS_POLL_MS = 2000;

/**
 * Reads the status every `intervalMs` and hands it to `onStatus` (`null` when the daemon does not
 * answer, so the page never keeps showing the last good state). One read at a time. Stops on the
 * page's `pagehide` and starts again on `pageshow` (back/forward cache).
 *
 * @param {{getStatus: () => Promise<any>, onStatus: (status: any) => void, intervalMs?: number,
 *          page: {addEventListener: (type: string, fn: () => void) => void},
 *          timers?: {setInterval: Function, clearInterval: Function}}} deps
 * @returns {() => void} stop
 */
export function startStatusPoll({ getStatus, onStatus, page, intervalMs = STATUS_POLL_MS, timers = globalThis }) {
  let timer = null;
  let reading = false;

  async function tick() {
    if (reading) return;
    reading = true;
    let status = null;
    try {
      status = await getStatus();
    } catch {
      // Not answering: say so rather than keep the old state.
    } finally {
      reading = false;
    }
    if (timer !== null) onStatus(status);   // nothing is drawn after a stop
  }

  function start() { if (timer === null) timer = timers.setInterval(tick, intervalMs); }
  function stop()  { if (timer !== null) { timers.clearInterval(timer); timer = null; } }

  page.addEventListener('pagehide', stop);
  page.addEventListener('pageshow', start);
  start();
  return stop;
}
