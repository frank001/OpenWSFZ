/**
 * Keeping several open pages in step (issue #309, FR-130): the daemon says that shared state changed,
 * the page re-reads it. Pure logic, no DOM; tested in stateSync.test.js.
 *
 * @module stateSync
 */

/**
 * Runs `run` for every request, never twice at once. Requests made while a run is in progress are
 * folded into one more run after it, so the last answer applied is always the newest.
 * @param {() => Promise<unknown>} run
 * @returns {() => Promise<void>} request a run; resolves when no run is pending any more
 */
export function createCoalescer(run) {
  let running = null;
  let again = false;
  async function loop() {
    try {
      do {
        again = false;
        await run();
      } while (again);
    } finally {
      running = null;
    }
  }
  return () => {
    if (running) again = true;
    else running = loop();
    return running;
  };
}

/**
 * Counts the changes of one piece of state, so an answer fetched before a newer change can be told
 * apart and dropped (a late re-read must not undo a newer state).
 */
export function createEpoch() {
  let n = 0;
  return {
    bump() { n += 1; },
    /** @returns {() => boolean} true while nothing changed since this call */
    snapshot() {
      const at = n;
      return () => at === n;
    },
  };
}

/**
 * Fetches and applies, unless the state moved on while fetching; then `onStale` asks for another read.
 * @template T
 * @param {{snapshot: () => () => boolean}} epoch
 * @param {() => Promise<T>} get @param {(value: T) => void} apply @param {() => void} onStale
 */
export async function applyIfCurrent(epoch, get, apply, onStale) {
  const current = epoch.snapshot();
  const value = await get();
  if (current()) apply(value);
  else onStale();
}

/**
 * Whether a `qsoLogged` notice is about the QSO an open log dialog shows.
 * @param {{callsign?: string, startUtc?: string}|null|undefined} shown  the dialog's qsoReview event
 * @param {{callsign?: string, startUtc?: string}|null|undefined} logged the qsoLogged notice
 */
export function isSameQso(shown, logged) {
  if (!shown?.callsign || !logged?.callsign) return false;
  return shown.callsign === logged.callsign && Date.parse(shown.startUtc ?? '') === Date.parse(logged.startUtc ?? '');
}
