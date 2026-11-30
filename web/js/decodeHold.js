/**
 * The decode list's hold (issue #314, FR-126): while a QSO is in progress and the pointer is over the
 * list, new batches are held (not dropped) so the rows do not slide away under a double-click. Pure
 * logic with an injected clock; main.js owns the DOM. Tested in decodeHold.test.js.
 *
 * @module decodeHold
 */

/** Longest a batch is held: one FT8 cycle, so nothing waits longer than one cycle. */
export const HOLD_CAP_MS = 15000;

/**
 * @template T
 * @param {{isTouch?: boolean, onRelease: (batches: T[]) => void, onChange?: (heldRows: number) => void}} opts
 *   `onRelease` receives the held batches OLDEST FIRST, so inserting each in turn leaves the newest on top.
 */
export function createDecodeHold(opts) {
  /** @type {T[]} */
  let held = [];
  let heldRows = 0;
  /** @type {number|null} */
  let firstHeldAtMs = null;
  let qsoState = 'Idle';
  let pointerOver = false;
  let fingerDown = false;   // issue #309 (M5): a finger is down on the list
  let sheetOpen = false;    // issue #309 (M5): a decode-row sheet is open

  function release() {
    if (held.length === 0) return;
    const batches = held;
    held = [];
    heldRows = 0;
    firstHeldAtMs = null;
    opts.onChange?.(0);
    opts.onRelease(batches);
  }

  // The hold applies while the pointer hovers (a mouse), a finger is down, or a row sheet is open.
  const active = () => pointerOver || fingerDown || sheetOpen;

  return {
    /** Rows currently held (for the "n new" badge). */
    get count() { return heldRows; },

    /** The QSO state changed; returning to Idle releases the held rows. */
    setQsoState(state) {
      qsoState = state ?? 'Idle';
      if (qsoState === 'Idle') release();
    },

    /** The pointer entered or left the list; leaving releases. A touch device never "hovers". */
    setPointerOver(over) {
      pointerOver = !!over && !opts.isTouch;
      if (!active()) release();
    },

    /** Touch (M5): a finger went down on, or lifted from, the list. Lifting releases unless a sheet is open. */
    setFingerDown(down) {
      fingerDown = !!down;
      if (!active()) release();
    },

    /** Touch (M5): a decode-row sheet opened or closed. Closing releases unless a finger is down. */
    setSheetOpen(open) {
      sheetOpen = !!open;
      if (!active()) release();
    },

    /**
     * Offers a new batch. Returns `true` when it is held (the caller must not render it now).
     * @param {T} batch @param {number} rows @param {number} nowMs
     */
    offer(batch, rows, nowMs) {
      if (qsoState === 'Idle' || !active()) return false;
      if (held.length === 0) firstHeldAtMs = nowMs;
      held.push(batch);
      heldRows += rows;
      opts.onChange?.(heldRows);
      return true;
    },

    /** Called about once a second: releases when 15 s have passed since the first held batch. */
    tick(nowMs) {
      if (firstHeldAtMs !== null && nowMs - firstHeldAtMs >= HOLD_CAP_MS) release();
    },
  };
}
